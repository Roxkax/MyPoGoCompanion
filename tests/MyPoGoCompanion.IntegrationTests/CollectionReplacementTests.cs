using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Data.Seed;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.IntegrationTests;

public sealed class CollectionReplacementTests(PostgresFixture postgres)
{
    private const string Imports = "/collection/imports";
    private const string Header = "Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min,Catch Date\n";
    private const string Gible = "Gible,,443,100,11,15,15,5,2026-10-12\n";
    private const string Evolving = "Gible,,443,150,14,15,15,6,2026-10-12\n";
    private const string Gabite = "Gabite,,444,600,14,15,15,10,2026-10-12\n";
    private const string Charmander = "Charmander,,4,140,12,15,15,6,2026-10-12\n";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OnlyAnExplicitMatchingConfirmationAtomicallyReplacesCopiesAndPersistsHistory()
    {
        var database = await postgres.CreateDatabaseAsync(Ct);
        await using var db = PostgresFixture.CreateContext(database);
        await DevSeed.SeedAsync(db, DateTimeOffset.UtcNow, Ct);
        var clock = new MovingClock();
        await using var api = new ApiFactory(database, new FakeGoogle().Add("collect", "replacement@example.test", "Collector"), clock: clock);
        using var client = api.CreateClient();
        using var signIn = await client.PostAsJsonAsync("/auth/google",
            new { code = "collect", codeVerifier = new string('v', 64), redirectUri = ApiFactory.WebOrigin + "/auth/callback" }, Ct);
        signIn.EnsureSuccessStatusCode();
        var session = (await signIn.Content.ReadFromJsonAsync<SessionResponse>(_json, Ct))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        var initial = await SubmitAsync(client, Imports, Header + Gible + Gible + Evolving);
        Assert.Equal((ImportStatus.Done, 3), (initial.Status, initial.ImportedCount));
        var original = await db.CollectionPokemon.AsNoTracking().Where(copy => copy.UserId == session.User.Id).ToListAsync(Ct);

        using var invalid = await UploadAsync(client, $"{Imports}/replacement", "invalid header");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var partial = await SubmitAsync(client, $"{Imports}/replacement", Header + Gible + "Unknown,,9999,100,12,12,12,5,2026-10-12\n");
        Assert.Equal((ImportStatus.Failed, "incompleteReplacement"), (partial.Status, partial.Error));
        Assert.Equal(3, await db.CollectionPokemon.CountAsync(copy => copy.UserId == session.User.Id, Ct));

        const string replacement = Header + Gible + Gabite + Charmander;
        var expired = await SubmitAsync(client, $"{Imports}/replacement", replacement);
        Assert.Equal((ImportStatus.ReadyToReplace, 1, 1, 1), (expired.Status, expired.NewCount, expired.GoneCount, expired.ChangedCount));
        clock.Advance(TimeSpan.FromMinutes(61));
        using var tooLate = await UploadAsync(client, $"{Imports}/{expired.Id}/replace", replacement);
        Assert.Equal(HttpStatusCode.Conflict, tooLate.StatusCode);
        Assert.Equal(3, await db.CollectionPokemon.CountAsync(copy => copy.UserId == session.User.Id, Ct));

        var interrupted = await SubmitAsync(client, $"{Imports}/replacement", replacement);
        await db.CollectionImports.Where(report => report.Id == interrupted.Id).ExecuteUpdateAsync(update => update
            .SetProperty(report => report.Status, ImportStatus.Queued)
            .SetProperty(report => report.UploadedAt, clock.GetUtcNow())
            .SetProperty(report => report.FinishedAt, (DateTimeOffset?)null), Ct);
        clock.Advance(TimeSpan.FromMinutes(11));
        var interruptedReport = await WaitAsync(client, new Uri($"{Imports}/{interrupted.Id}", UriKind.Relative));
        Assert.Equal((ImportStatus.Failed, "processingFailed"), (interruptedReport.Status, interruptedReport.Error));
        Assert.Equal(original.Select(copy => copy.Id).Order(), (await db.CollectionPokemon.AsNoTracking()
            .Where(copy => copy.UserId == session.User.Id).Select(copy => copy.Id).ToListAsync(Ct)).Order());

        var preview = await SubmitAsync(client, $"{Imports}/replacement", replacement);
        var confirmPath = $"{Imports}/{preview.Id}/replace";
        using var wrong = await UploadAsync(client, confirmPath, Header + Gible + Charmander);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Equal(3, await db.CollectionPokemon.CountAsync(copy => copy.UserId == session.User.Id, Ct));

        var confirmations = await Task.WhenAll(UploadAsync(client, confirmPath, replacement), UploadAsync(client, confirmPath, replacement));
        using var accepted = Assert.Single(confirmations, reply => reply.StatusCode == HttpStatusCode.Accepted);
        using var conflict = Assert.Single(confirmations, reply => reply.StatusCode == HttpStatusCode.Conflict);
        var updated = await WaitAsync(client, accepted.Headers.Location!);
        Assert.Equal(ImportStatus.Done, updated.Status);
        var current = await db.CollectionPokemon.AsNoTracking().Where(copy => copy.UserId == session.User.Id).ToListAsync(Ct);
        Assert.Equal(3, current.Count);
        Assert.Equal(original.Single(copy => copy.AttackIv == 14).Id, current.Single(copy => copy.FormId == "gabite").Id);
        var changesUri = new Uri($"{Imports}/{updated.Id}/changes", UriKind.Relative);
        var history = (await client.GetFromJsonAsync<CollectionChangeResponse[]>(changesUri, _json, Ct))!;
        Assert.Equal([ChangeKind.Changed, ChangeKind.New, ChangeKind.Gone], history.Select(change => change.Kind));
        Assert.Equal("gible", history[0].Before!.FormId);
        Assert.Equal("gabite", history[0].After!.FormId);
        Assert.Equal(["evolved", "powered-up"], history[0].What);

        var next = await SubmitAsync(client, $"{Imports}/replacement", Header + Charmander);
        await SubmitAsync(client, $"{Imports}/{next.Id}/replace", Header + Charmander);
        var historyAfter = (await client.GetFromJsonAsync<CollectionChangeResponse[]>(changesUri, _json, Ct))!;
        Assert.Equal(history[0].After!.FormId, historyAfter[0].After!.FormId);
        Assert.Null(await db.CollectionChanges.Where(change => change.Id == history[0].Id)
            .Select(change => change.CollectionPokemonId).SingleAsync(Ct));
    }

    private static async Task<ImportReportResponse> SubmitAsync(HttpClient client, string path, string csv)
    {
        using var response = await UploadAsync(client, path, csv);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return await WaitAsync(client, response.Headers.Location!);
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string path, string csv)
    {
        using var payload = new StringContent(csv, Encoding.UTF8, "text/csv");
        return await client.PostAsync(new Uri(path, UriKind.Relative), payload, Ct);
    }

    private static async Task<ImportReportResponse> WaitAsync(HttpClient client, Uri path)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var report = (await client.GetFromJsonAsync<ImportReportResponse>(path, _json, Ct))!;
            if (report.Status is ImportStatus.Done or ImportStatus.Failed or ImportStatus.ReadyToReplace)
            {
                return report;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("The collection request did not finish.");
    }

    private sealed class MovingClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan interval) => _now += interval;
    }
}
