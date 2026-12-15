using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Api.UnitTests.Auth;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.UnitTests.Collection;

public sealed class CollectionImportEndpointsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RejectsAnInvalidSessionBeforeReadingTheBody()
    {
        using var kit = new AuthTestKit();
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var queue = new ImportQueue(provider.GetRequiredService<IServiceScopeFactory>(), kit.Clock, NullLogger<ImportQueue>.Instance);
        var request = new DefaultHttpContext().Request;

        var result = await CollectionImportEndpoints.StartAsync(request, new ClaimsPrincipal(), kit.Db, queue, kit.Clock, Ct);

        Assert.IsType<UnauthorizedHttpResult>(result.Result);
        var retry = await CollectionImportEndpoints.RetryAsync(Guid.NewGuid(), request, new ClaimsPrincipal(), kit.Db, queue, kit.Clock, Ct);
        Assert.IsType<UnauthorizedHttpResult>(retry.Result);
        var preview = await CollectionImportEndpoints.PreviewAsync(request, new ClaimsPrincipal(), kit.Db, queue, kit.Clock, Ct);
        Assert.IsType<UnauthorizedHttpResult>(preview.Result);
        var confirm = await CollectionImportEndpoints.ConfirmAsync(Guid.NewGuid(), request, new ClaimsPrincipal(), kit.Db, queue, kit.Clock, Ct);
        Assert.IsType<UnauthorizedHttpResult>(confirm.Result);
    }

    [Fact]
    public async Task ReplacementRoutesRequireAnAccountAndHistoryResponsesArePrivate()
    {
        using var kit = new AuthTestKit();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(kit.Db);
        builder.Services.AddSingleton<TimeProvider>(kit.Clock);
        builder.Services.AddSingleton<ImportQueue>();
        await using var app = builder.Build();
        app.MapCollectionImportEndpoints();
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToArray();

        foreach (var name in new[] { "PreviewCollectionReplacement", "ConfirmCollectionReplacement", "GetCollectionChanges" })
        {
            var endpoint = Assert.Single(routes, route => route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
            Assert.NotNull(endpoint.Metadata.GetMetadata<IAuthorizeData>());
        }

        var changes = Assert.Single(routes, route => route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "GetCollectionChanges");
        var context = new DefaultHttpContext { RequestServices = app.Services, RequestAborted = Ct, User = Signed(Guid.NewGuid()) };
        context.Request.Method = HttpMethods.Get;
        context.Request.RouteValues["id"] = Guid.NewGuid().ToString();
        await changes.RequestDelegate!(context);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task ExpiredPreviewShowsTheReportItWouldHaveReplaced()
    {
        using var kit = new AuthTestKit();
        var user = await kit.AddUserAsync("preview@example.test");
        var previous = new CollectionImport { UserId = user.Id, Status = ImportStatus.Done };
        var preview = new CollectionImport
        {
            UserId = user.Id,
            ReplacesId = previous.Id,
            UploadedAt = kit.Clock.Now,
            FinishedAt = kit.Clock.Now,
            Status = ImportStatus.ReadyToReplace,
            NewCount = 2,
        };
        kit.Db.AddRange(previous, preview);
        await kit.Db.SaveChangesAsync(Ct);

        var ready = await CollectionImportEndpoints.GetAsync(preview.Id, Signed(user.Id), kit.Db, kit.Clock, Ct);
        var readyReport = Assert.IsType<Ok<ImportReportResponse>>(ready.Result).Value!;
        Assert.Equal((ImportStatus.ReadyToReplace, 2), (readyReport.Status, readyReport.NewCount));

        kit.Clock.Advance(CollectionImportEndpoints.PreviewLifetime);
        var report = await CollectionImportEndpoints.GetAsync(preview.Id, Signed(user.Id), kit.Db, kit.Clock, Ct);
        var expired = Assert.IsType<Ok<ImportReportResponse>>(report.Result).Value!;
        Assert.Equal((ImportStatus.Failed, "previewUnavailable", previous.Id), (expired.Status, expired.Error, expired.ReplacesId));
    }

    [Theory]
    [InlineData("application/json", null, 415)]
    [InlineData("text/csv", CollectionImportEndpoints.MaxBytes + 1, 413)]
    [InlineData("text/csv", null, 413)]
    [InlineData("text/csv", 1, 400)]
    [InlineData("text/csv", 2, 400)]
    public async Task RejectsUnsupportedOversizeAndMalformedUploads(string mediaType, int? length, int status)
    {
        using var kit = new AuthTestKit();
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var queue = new ImportQueue(provider.GetRequiredService<IServiceScopeFactory>(), kit.Clock, NullLogger<ImportQueue>.Instance);
        var request = new DefaultHttpContext().Request;
        request.ContentType = mediaType;
        request.ContentLength = length;
        await using var body = new MemoryStream(length switch
        {
            _ when status == 413 => new byte[CollectionImportEndpoints.MaxBytes + 1],
            1 => [0xFF],
            2 => "No"u8.ToArray(),
            _ => [],
        });
        request.Body = body;

        var result = await CollectionImportEndpoints.StartAsync(request, Signed(Guid.NewGuid()), kit.Db, queue, kit.Clock, Ct);

        Assert.Equal(status, Assert.IsType<ProblemHttpResult>(result.Result).StatusCode);
        Assert.True(queue.TryReserve());
        queue.Release();
    }

    [Fact]
    public async Task ReturnsBusyWhenEveryUploadSlotIsReserved()
    {
        using var kit = new AuthTestKit();
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var queue = new ImportQueue(provider.GetRequiredService<IServiceScopeFactory>(), kit.Clock, NullLogger<ImportQueue>.Instance);
        for (var index = 0; index < 4; index++)
        {
            Assert.True(queue.TryReserve());
        }

        var request = new DefaultHttpContext().Request;
        request.ContentType = "text/csv";
        var result = await CollectionImportEndpoints.StartAsync(request, Signed(Guid.NewGuid()), kit.Db, queue, kit.Clock, Ct);

        Assert.Equal(503, Assert.IsType<ProblemHttpResult>(result.Result).StatusCode);
        for (var index = 0; index < 4; index++)
        {
            queue.Release();
        }
    }

    [Fact]
    public async Task ReadsOnlyOwnedReportsAndShowsInterruptedImportsAsRetryable()
    {
        using var kit = new AuthTestKit();
        var user = await kit.AddUserAsync("trainer@example.test");
        var other = await kit.AddUserAsync("other@example.test");
        var earlier = new CollectionImport
        {
            UserId = user.Id,
            UploadedAt = kit.Clock.Now.AddMinutes(-5),
            FinishedAt = kit.Clock.Now,
            Status = ImportStatus.Failed,
            Error = "noMatches",
            UnrecognisedCount = 2,
        };
        earlier.UnrecognisedRows.AddRange(
        [
            new UnrecognisedRow { RowNumber = 2, Name = "Vulpix", Reason = "UnknownForm" },
            new UnrecognisedRow { RowNumber = 1, Name = "Gible", Reason = "InvalidStats" },
        ]);
        var latest = new CollectionImport { UserId = user.Id, UploadedAt = kit.Clock.Now, Status = ImportStatus.Reading };
        kit.Db.AddRange(earlier, latest);
        await kit.Db.SaveChangesAsync(Ct);

        var current = await CollectionImportEndpoints.GetLatestAsync(Signed(user.Id), kit.Db, kit.Clock, Ct);
        Assert.Equal(latest.Id, Assert.IsType<Ok<ImportReportResponse>>(current.Result).Value!.Id);

        var report = await CollectionImportEndpoints.GetAsync(earlier.Id, Signed(user.Id), kit.Db, kit.Clock, Ct);
        Assert.Equal([1, 2], Assert.IsType<Ok<ImportReportResponse>>(report.Result).Value!.UnrecognisedRows.Select(row => row.Row));

        var denied = await CollectionImportEndpoints.GetAsync(latest.Id, Signed(other.Id), kit.Db, kit.Clock, Ct);
        Assert.IsType<NotFound>(denied.Result);

        kit.Clock.Advance(ImportQueue.Lifetime);
        var expired = await CollectionImportEndpoints.GetLatestAsync(Signed(user.Id), kit.Db, kit.Clock, Ct);
        var failed = Assert.IsType<Ok<ImportReportResponse>>(expired.Result).Value!;
        Assert.Equal(ImportStatus.Failed, failed.Status);
        Assert.Equal("processingFailed", failed.Error);
    }

    [Fact]
    public async Task ExpiredRetryLeavesItsPartialSourceReachableFromCollection()
    {
        using var kit = new AuthTestKit();
        var user = await kit.AddUserAsync("retry@example.test");
        var previous = new CollectionImport
        {
            UserId = user.Id,
            UploadedAt = kit.Clock.Now.AddMinutes(-5),
            FinishedAt = kit.Clock.Now.AddMinutes(-4),
            Status = ImportStatus.Done,
            ImportedCount = 2,
            UnrecognisedCount = 1,
        };
        var attempt = new CollectionImport
        {
            UserId = user.Id,
            RetryOfId = previous.Id,
            UploadedAt = kit.Clock.Now,
            Status = ImportStatus.Reading,
        };
        kit.Db.AddRange(previous, attempt);
        await kit.Db.SaveChangesAsync(Ct);

        var active = await CollectionImportEndpoints.GetLatestAsync(Signed(user.Id), kit.Db, kit.Clock, Ct);
        Assert.Equal(attempt.Id, Assert.IsType<Ok<ImportReportResponse>>(active.Result).Value!.Id);

        kit.Clock.Advance(ImportQueue.Lifetime);
        var latest = await CollectionImportEndpoints.GetLatestAsync(Signed(user.Id), kit.Db, kit.Clock, Ct);
        Assert.Equal(previous.Id, Assert.IsType<Ok<ImportReportResponse>>(latest.Result).Value!.Id);

        var report = await CollectionImportEndpoints.GetAsync(attempt.Id, Signed(user.Id), kit.Db, kit.Clock, Ct);
        var expired = Assert.IsType<Ok<ImportReportResponse>>(report.Result).Value!;
        Assert.Equal((ImportStatus.Failed, previous.Id), (expired.Status, expired.RetryOfId));
    }

    private static ClaimsPrincipal Signed(Guid id) => new(new ClaimsIdentity([new Claim("sub", id.ToString())], "test"));
}
