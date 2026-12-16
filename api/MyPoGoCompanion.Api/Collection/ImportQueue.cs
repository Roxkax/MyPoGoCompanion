using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

internal sealed record ImportWork(Guid Id, DateTimeOffset UploadedAt, string Csv, string Fingerprint);

internal sealed partial class ImportQueue(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ImportQueue> logger)
    : BackgroundService
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int Capacity = 4;
    private readonly SemaphoreSlim _slots = new(Capacity);
    private readonly Channel<ImportWork> _jobs = Channel.CreateBounded<ImportWork>(
        new BoundedChannelOptions(Capacity) { SingleReader = true });

    internal bool TryReserve() => _slots.Wait(0);

    internal void Release() => _slots.Release();

    internal bool Enqueue(ImportWork work) => _jobs.Writer.TryWrite(work);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var work in _jobs.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    var remaining = work.UploadedAt + Lifetime - clock.GetUtcNow();
                    if (remaining > TimeSpan.Zero)
                    {
                        using var deadline = new CancellationTokenSource(remaining, clock);
                        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, deadline.Token);
                        await ProcessAsync(work, cancellation.Token);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    // The exception message may include part of the original export, so log its type only.
                    LogImportFailed(logger, work.Id, exception.GetType().Name);
                    var error = exception is InvalidDataException ? "invalidCsv" : "processingFailed";
                    await TryMarkFailedAsync(work.Id, error, stoppingToken);
                }
                finally
                {
                    Release();
                }
            }
        }
        finally
        {
            _jobs.Writer.TryComplete();
            while (_jobs.Reader.TryRead(out _))
            {
                Release();
            }
        }
    }

    private async Task ProcessAsync(ImportWork work, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var import = await db.CollectionImports.SingleAsync(entry => entry.Id == work.Id, cancellationToken);
        import.Status = ImportStatus.Reading;
        await db.SaveChangesAsync(cancellationToken);

        using var export = new PokeGenieCsv(work.Csv);
        var rows = export.ReadRows(cancellationToken).ToArray();
        if (rows.Length == 0)
        {
            throw new InvalidDataException();
        }

        import.RowCount = rows.Length;
        import.Status = ImportStatus.Matching;
        await db.SaveChangesAsync(cancellationToken);

        var forms = await db.Forms.AsNoTracking().Include(form => form.Species).ToListAsync(cancellationToken);
        var matcher = new GenieMatcher(
            forms,
            await db.Costumes.AsNoTracking().ToListAsync(cancellationToken),
            await db.Moves.AsNoTracking().ToListAsync(cancellationToken));
        var matched = new Dictionary<int, CollectionPokemon>();
        var unrecognised = new List<UnrecognisedRow>();
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (pokemon, issue) = row.Pokemon is { } valid
                ? matcher.Match(valid, import.UserId, import.Id)
                : (null, row.Issue);
            if (pokemon is null)
            {
                unrecognised.Add(new UnrecognisedRow
                {
                    ImportId = import.Id,
                    RowNumber = row.Number,
                    Name = row.Name,
                    Form = row.Form,
                    Cp = row.Cp,
                    Reason = issue!.Value.ToString(),
                });
            }
            else
            {
                matched.Add(row.Number, pokemon);
            }
        }

        import.Status = import.ReplacesId is null ? ImportStatus.Saving : ImportStatus.Comparing;
        await db.SaveChangesAsync(cancellationToken);

        // Use the same account lock as the upload endpoint before publishing rows and the terminal report together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAccountAsync(db, import.UserId, cancellationToken)
            || clock.GetUtcNow() >= work.UploadedAt + Lifetime)
        {
            return;
        }

        if (import.ReplacesId is not null)
        {
            var outcome = await CollectionReplacement.ProcessAsync(db, import, work, matched.Values, unrecognised, forms, cancellationToken);
            Complete(import, outcome.Status, outcome.Error);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var importedBefore = 0;
        if (import.RetryOfId is { } previousId)
        {
            var previous = await CollectionImportEndpoints.LatestCompleted(db.CollectionImports.AsNoTracking()
                    .Where(candidate => candidate.UserId == import.UserId))
                .Include(candidate => candidate.UnrecognisedRows).FirstOrDefaultAsync(cancellationToken);
            var error = previous?.Id == previousId
                ? await PrepareRecoveryAsync(db, previous, work.Fingerprint, rows, matched, unrecognised, matcher, cancellationToken)
                : "existingImport";
            if (error is not null)
            {
                Complete(import, ImportStatus.Failed, error);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return;
            }

            importedBefore = previous!.ImportedCount;
        }

        db.CollectionPokemon.AddRange(matched.Values);
        db.UnrecognisedRows.AddRange(unrecognised);
        import.ImportedCount = importedBefore + matched.Count;
        import.UnrecognisedCount = unrecognised.Count;
        import.SourceFingerprint = matched.Count > 0 ? work.Fingerprint : null;
        Complete(import, matched.Count > 0 ? ImportStatus.Done : ImportStatus.Failed,
            matched.Count > 0 ? null : "noMatches");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private void Complete(CollectionImport import, ImportStatus status, string? error)
    {
        import.Status = status;
        import.Error = error;
        import.FinishedAt = clock.GetUtcNow();
    }

    private static async Task<string?> PrepareRecoveryAsync(
        AppDbContext db, CollectionImport previous, string fingerprint, GenieRow[] rows,
        Dictionary<int, CollectionPokemon> matched, List<UnrecognisedRow> unrecognised, GenieMatcher matcher,
        CancellationToken cancellationToken)
    {
        var saved = previous.SourceFingerprint is null
            ? await db.CollectionPokemon.AsNoTracking()
                .Where(pokemon => pokemon.UserId == previous.UserId && pokemon.ImportId == previous.Id)
                .ToListAsync(cancellationToken)
            : [];
        if (!ImportRecovery.IsSameExport(previous, fingerprint, rows, matched, saved, matcher))
        {
            return "sourceMismatch";
        }

        ImportRecovery.KeepPreviouslySkipped(previous, matched, unrecognised);
        return matched.Count == 0 ? "nothingRecovered" : null;
    }

    internal static async Task<bool> LockAccountAsync(AppDbContext db, Guid userId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<int>($"SELECT 1 FROM users WHERE id = {userId} FOR UPDATE")
            .ToListAsync(cancellationToken)).Count == 1;

    private async Task TryMarkFailedAsync(Guid id, string error, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.CollectionImports.Where(import => import.Id == id && import.FinishedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(import => import.Status, ImportStatus.Failed)
                    .SetProperty(import => import.Error, error)
                    .SetProperty(import => import.FinishedAt, clock.GetUtcNow()), stoppingToken);
        }
        catch (Exception exception)
        {
            LogImportFailed(logger, id, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Collection import {ImportId} encountered {ErrorType}.")]
    private static partial void LogImportFailed(ILogger logger, Guid importId, string errorType);
}
