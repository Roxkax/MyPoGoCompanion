using System.Buffers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Microsoft.VisualBasic.FileIO;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

public sealed record ImportRowResponse(int Row, string Name, string? Form, int? Cp, string Reason);

public sealed record ImportReportResponse(
    Guid Id, ImportStatus Status, DateTimeOffset UploadedAt, int RowCount, int ImportedCount, int UnrecognisedCount,
    string? Error, IReadOnlyList<ImportRowResponse> UnrecognisedRows, Guid? RetryOfId = null,
    Guid? ReplacesId = null, int NewCount = 0, int GoneCount = 0, int ChangedCount = 0);

internal static class CollectionImportEndpoints
{
    private enum UploadAction { First, Recover, Preview, Confirm }

    internal static readonly TimeSpan PreviewLifetime = TimeSpan.FromHours(1);
    internal const int MaxBytes = 5 * 1024 * 1024;
    private static readonly UTF8Encoding _utf8 = new(false, true);

    internal static IEndpointRouteBuilder MapCollectionImportEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/collection/imports").RequireAuthorization().WithTags("Collection")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .AddEndpointFilter(async (context, next) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(context);
            });

        Upload(group.MapPost("", StartAsync).WithName("StartCollectionImport")
            .WithSummary("Queues a UTF-8 Poke Genie CSV, up to 5 MiB, for a first collection import."));
        Upload(group.MapPost("/{id:guid}/retry", RetryAsync).WithName("RetryCollectionImport")
            .WithSummary("Queues recovery of skipped rows from the same export for the latest partial report."));
        Upload(group.MapPost("/replacement", PreviewAsync).WithName("PreviewCollectionReplacement")
            .WithSummary("Validates a complete Poke Genie export and previews changes without writing to the collection."));
        Upload(group.MapPost("/{id:guid}/replace", ConfirmAsync).WithName("ConfirmCollectionReplacement")
            .WithSummary("Confirms a replacement preview with the same export."));
        group.MapGet("/{id:guid}/changes", CollectionChangeEndpoints.GetAsync).WithName("GetCollectionChanges")
            .WithSummary("Reads the confirmed changes for an import owned by the signed-in account.")
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/latest", GetLatestAsync).WithName("GetLatestCollectionImport")
            .WithSummary("Reads the signed-in account's latest import progress or report.")
            .ProducesProblem(StatusCodes.Status404NotFound);
        group.MapGet("/{id:guid}", GetAsync).WithName("GetCollectionImport")
            .WithSummary("Reads one import owned by the signed-in account.")
            .ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    private static void Upload(RouteHandlerBuilder route) =>
        route.Accepts<string>("text/csv")
            .WithMetadata(new RequestSizeLimitAttribute(MaxBytes + 1))
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(422)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    internal static Task<Results<Accepted<ImportReportResponse>, ProblemHttpResult, UnauthorizedHttpResult>> StartAsync(
        HttpRequest request, ClaimsPrincipal user, AppDbContext db, ImportQueue queue, TimeProvider clock,
        CancellationToken cancellationToken) =>
        QueueAsync(UploadAction.First, null, request, user, db, queue, clock, cancellationToken);

    internal static Task<Results<Accepted<ImportReportResponse>, ProblemHttpResult, UnauthorizedHttpResult>> RetryAsync(
        Guid id, HttpRequest request, ClaimsPrincipal user, AppDbContext db, ImportQueue queue, TimeProvider clock,
        CancellationToken cancellationToken) =>
        QueueAsync(UploadAction.Recover, id, request, user, db, queue, clock, cancellationToken);

    internal static Task<Results<Accepted<ImportReportResponse>, ProblemHttpResult, UnauthorizedHttpResult>> PreviewAsync(
        HttpRequest request, ClaimsPrincipal user, AppDbContext db, ImportQueue queue, TimeProvider clock,
        CancellationToken cancellationToken) =>
        QueueAsync(UploadAction.Preview, null, request, user, db, queue, clock, cancellationToken);

    internal static Task<Results<Accepted<ImportReportResponse>, ProblemHttpResult, UnauthorizedHttpResult>> ConfirmAsync(
        Guid id, HttpRequest request, ClaimsPrincipal user, AppDbContext db, ImportQueue queue, TimeProvider clock,
        CancellationToken cancellationToken) =>
        QueueAsync(UploadAction.Confirm, id, request, user, db, queue, clock, cancellationToken);

    private static async Task<Results<Accepted<ImportReportResponse>, ProblemHttpResult, UnauthorizedHttpResult>> QueueAsync(
        UploadAction action, Guid? id, HttpRequest request, ClaimsPrincipal user, AppDbContext db, ImportQueue queue, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (AccessTokens.UserId(user) is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("text/csv", StringComparison.OrdinalIgnoreCase))
        {
            return Problem(415, "invalidCsv");
        }

        if (!queue.TryReserve())
        {
            return Problem(503, "busy");
        }

        var handedOff = false;
        try
        {
            var csv = await ReadCsvAsync(request.Body, cancellationToken);
            if (csv is null)
            {
                return Problem(413, "tooLarge");
            }

            if (csv.AsSpan().Contains('\0'))
            {
                return Problem(400, "invalidCsv");
            }

            using var header = new PokeGenieCsv(csv);

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await ImportQueue.LockAccountAsync(db, userId, cancellationToken))
            {
                return TypedResults.Unauthorized();
            }

            var now = clock.GetUtcNow();
            var cutoff = now - ImportQueue.Lifetime;
            var owned = db.CollectionImports.AsNoTracking().Where(import => import.UserId == userId);
            if (await owned.AnyAsync(import => import.FinishedAt == null && import.UploadedAt > cutoff, cancellationToken))
            {
                return Problem(409, "existingImport");
            }

            var latest = await LatestCompleted(owned).FirstOrDefaultAsync(cancellationToken);
            var fingerprint = ImportRecovery.Fingerprint(csv);
            CollectionImport import;
            if (action == UploadAction.Confirm)
            {
                var preview = await db.CollectionImports.SingleOrDefaultAsync(candidate => candidate.Id == id
                    && candidate.UserId == userId, cancellationToken);
                if (latest is null || !CanConfirm(preview, latest.Id, now))
                {
                    return Problem(409, "previewUnavailable");
                }

                import = preview!;
                if (import.SourceFingerprint != fingerprint)
                {
                    return Problem(422, "sourceMismatch");
                }

                import.Status = ImportStatus.Queued;
                import.UploadedAt = now;
                import.FinishedAt = null;
            }
            else
            {
                var canQueue = action switch
                {
                    UploadAction.First => latest is null,
                    UploadAction.Recover => latest is { UnrecognisedCount: > 0 } && latest.Id == id,
                    _ => latest is not null,
                };
                if (!canQueue)
                {
                    return Problem(409, "existingImport");
                }

                if (action == UploadAction.Recover && latest?.SourceFingerprint is { } expected && expected != fingerprint)
                {
                    return Problem(422, "sourceMismatch");
                }

                import = new CollectionImport
                {
                    UserId = userId,
                    UploadedAt = now,
                    Status = ImportStatus.Queued,
                    RetryOfId = action == UploadAction.Recover ? id : null,
                    ReplacesId = action == UploadAction.Preview ? latest?.Id : null,
                };
                db.CollectionImports.Add(import);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            handedOff = queue.Enqueue(new(import.Id, now, csv, fingerprint));
            if (!handedOff)
            {
                import.Status = ImportStatus.Failed;
                import.Error = "processingFailed";
                import.FinishedAt = now;
                await db.SaveChangesAsync(CancellationToken.None);
                return Problem(503, "busy");
            }

            return TypedResults.Accepted($"/collection/imports/{import.Id}", Response(import, now));
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Problem(413, "tooLarge");
        }
        catch (Exception exception) when (exception is InvalidDataException or MalformedLineException or DecoderFallbackException)
        {
            return Problem(400, "invalidCsv");
        }
        finally
        {
            if (!handedOff)
            {
                queue.Release();
            }
        }
    }

    private static async Task<string?> ReadCsvAsync(Stream body, CancellationToken cancellationToken)
    {
        // Check the actual bytes read for uploads with or without a Content-Length header.
        var buffer = ArrayPool<byte>.Shared.Rent(MaxBytes + 1);
        try
        {
            var length = await body.ReadAtLeastAsync(buffer.AsMemory(0, MaxBytes + 1), MaxBytes + 1, false, cancellationToken);
            return length <= MaxBytes ? _utf8.GetString(buffer, 0, length) : null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    internal static Task<Results<Ok<ImportReportResponse>, NotFound>> GetLatestAsync(
        ClaimsPrincipal user, AppDbContext db, TimeProvider clock, CancellationToken cancellationToken) =>
        GetLatestVisibleAsync(Owned(db, user), clock, cancellationToken);

    private static Task<Results<Ok<ImportReportResponse>, NotFound>> GetLatestVisibleAsync(
        IQueryable<CollectionImport> owned, TimeProvider clock, CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow() - ImportQueue.Lifetime;
        return GetReportAsync(owned.Where(import => import.RetryOfId == null || import.Status == ImportStatus.Done
            || (import.FinishedAt == null && import.UploadedAt > cutoff)), clock, cancellationToken);
    }

    internal static IOrderedQueryable<CollectionImport> LatestCompleted(IQueryable<CollectionImport> imports) =>
        imports.Where(import => import.Status == ImportStatus.Done)
            .OrderByDescending(import => import.UploadedAt).ThenByDescending(import => import.Id);

    internal static Task<Results<Ok<ImportReportResponse>, NotFound>> GetAsync(
        Guid id, ClaimsPrincipal user, AppDbContext db, TimeProvider clock, CancellationToken cancellationToken) =>
        GetReportAsync(Owned(db, user).Where(import => import.Id == id), clock, cancellationToken);

    private static IQueryable<CollectionImport> Owned(AppDbContext db, ClaimsPrincipal user)
    {
        var userId = AccessTokens.UserId(user);
        return db.CollectionImports.AsNoTracking().Where(import => import.UserId == userId);
    }

    private static async Task<Results<Ok<ImportReportResponse>, NotFound>> GetReportAsync(
        IQueryable<CollectionImport> imports, TimeProvider clock, CancellationToken cancellationToken)
    {
        var import = await imports.OrderByDescending(import => import.UploadedAt).ThenByDescending(import => import.Id)
            .Include(import => import.UnrecognisedRows).FirstOrDefaultAsync(cancellationToken);
        return import is null ? TypedResults.NotFound() : TypedResults.Ok(Response(import, clock.GetUtcNow()));
    }

    internal static bool CanConfirm(CollectionImport? preview, Guid latestId, DateTimeOffset now) =>
        preview is { Status: ImportStatus.ReadyToReplace, PreviewFingerprint: not null } && preview.ReplacesId == latestId
        && preview.FinishedAt > now - PreviewLifetime;

    private static ImportReportResponse Response(CollectionImport import, DateTimeOffset now)
    {
        var previewExpired = import.Status == ImportStatus.ReadyToReplace && import.FinishedAt <= now - PreviewLifetime;
        var expired = import.FinishedAt == null && import.Status is not (ImportStatus.Done or ImportStatus.Failed)
            && now - import.UploadedAt >= ImportQueue.Lifetime;
        return new(import.Id, expired || previewExpired ? ImportStatus.Failed : import.Status, import.UploadedAt, import.RowCount,
            import.ImportedCount, import.UnrecognisedCount, previewExpired ? "previewUnavailable" : expired ? "processingFailed" : import.Error,
            [.. import.UnrecognisedRows.OrderBy(row => row.RowNumber)
                .Select(row => new ImportRowResponse(row.RowNumber, row.Name, row.Form, row.Cp, row.Reason))], import.RetryOfId, import.ReplacesId, import.NewCount, import.GoneCount, import.ChangedCount);
    }

    private static ProblemHttpResult Problem(int status, string code) =>
        TypedResults.Problem(statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });
}
