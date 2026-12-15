using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

internal sealed record ImportWork(Guid Id, DateTimeOffset UploadedAt, string Csv);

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

        var matcher = new GenieMatcher(
            await db.Forms.AsNoTracking().Include(form => form.Species).ToListAsync(cancellationToken),
            await db.Costumes.AsNoTracking().ToListAsync(cancellationToken),
            await db.Moves.AsNoTracking().ToListAsync(cancellationToken));
        var matched = new List<CollectionPokemon>();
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
                matched.Add(pokemon);
            }
        }

        import.Status = ImportStatus.Saving;
        await db.SaveChangesAsync(cancellationToken);

        // Use the same account lock as the upload endpoint before publishing rows and the terminal report together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAccountAsync(db, import.UserId, cancellationToken)
            || clock.GetUtcNow() >= work.UploadedAt + Lifetime)
        {
            return;
        }

        db.CollectionPokemon.AddRange(matched);
        db.UnrecognisedRows.AddRange(unrecognised);
        import.ImportedCount = matched.Count;
        import.UnrecognisedCount = unrecognised.Count;
        import.Status = matched.Count > 0 ? ImportStatus.Done : ImportStatus.Failed;
        import.Error = matched.Count > 0 ? null : "noMatches";
        import.FinishedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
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
