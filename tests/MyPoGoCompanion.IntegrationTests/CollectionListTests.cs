using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Data.Rankings;
using MyPoGoCompanion.Data.Seed;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.IntegrationTests;

public sealed class CollectionListTests(PostgresFixture postgres)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ImportsThenListsAndReadsOwnedCopiesIncludingCombinationsAndPaging()
    {
        var database = await postgres.CreateDatabaseAsync(Ct);
        await using var db = PostgresFixture.CreateContext(database);
        await DevSeed.SeedAsync(db, DateTimeOffset.UtcNow, Ct);
        await using var server = new ApiFactory(database, new FakeGoogle()
            .Add("collector", "collector@example.test", "Collector").Add("other", "other@example.test", "Other"));
        using var owner = server.CreateClient();
        using var other = server.CreateClient();
        using var anonymous = server.CreateClient();
        await SignInAsync(owner, "collector");
        await SignInAsync(other, "other");
        using var privateList = await anonymous.GetAsync("/collection", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, privateList.StatusCode);
        Assert.Equal(0, (await ReadAsync(other, "/collection")).Total);

        const string header = "Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min,Quick Move,Charge Move,Shiny,Lucky,Shadow/Purified,Catch Date,Nickname,Mega Level\n";
        const string gible = "Gible,,443,540,0,15,15,20,Mud Shot,Dig,0,0,0,2026-10-24,Dune,\n";
        const string garchomp = "Garchomp,,445,3370,15,15,15,40,Mud Shot,Earth Power,1,1,0,2026-10-28,Sandstorm,1\n";
        const string shadow = "Charmander,,4,200,4,5,6,7,,,0,0,1,,Ember,\n";
        var csv = header + string.Concat(Enumerable.Repeat(gible, 50)) + garchomp + shadow;
        using var content = new StringContent(csv, Encoding.UTF8, "text/csv");
        using var accepted = await owner.PostAsync("/collection/imports", content, Ct);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var report = (await owner.GetFromJsonAsync<ImportReportResponse>(accepted.Headers.Location!, _json, Ct))!;
            if (report.Status is ImportStatus.Done or ImportStatus.Failed)
            {
                Assert.Equal((ImportStatus.Done, 52), (report.Status, report.ImportedCount));
                break;
            }

            await Task.Delay(100, Ct);
        }

        var first = await ReadAsync(owner, "/collection");
        Assert.Equal((52, 52, 50), (first.Total, first.Matches, first.Copies.Count));
        Assert.Equal("garchomp", first.Copies[0].FormId);
        var pageTwo = await ReadAsync(owner, "/collection?page=2");
        Assert.Equal(["gible", "charmander"], pageTwo.Copies.Select(copy => copy.FormId));
        Assert.Empty(first.Copies.Select(copy => copy.Id).Intersect(pageTwo.Copies.Select(copy => copy.Id)));

        var filtered = await ReadAsync(owner, "/collection?q=SandStorm&shiny=true&lucky=true&sort=cp");
        var chosen = Assert.Single(filtered.Copies);
        Assert.True(chosen.MegaReady);
        Assert.Contains(chosen.Leagues, rating => rating.League == League.Master && rating.Rank == 1);
        Assert.Equal("ground", chosen.Raid?.Type);
        Assert.Contains("Mega", chosen.Raid?.MegaEn ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, (await ReadAsync(owner, "/collection?shadow=true")).Matches);
        Assert.Equal(50, (await ReadAsync(owner, "/collection?q=%23443&sort=ivs")).Matches);
        Assert.Equal(0, (await ReadAsync(owner, "/collection?q=%25")).Matches);
        Assert.Equal(chosen.Id, (await ReadAsync(owner, "/collection?sort=rank")).Copies[0].Id);

        using var response = await owner.GetAsync($"/collection/{chosen.Id}", Ct);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("Sandstorm", (await response.Content.ReadFromJsonAsync<CollectionCopy>(_json, Ct))?.Nickname);
        using var denied = await other.GetAsync($"/collection/{chosen.Id}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal(0, (await ReadAsync(other, "/collection")).Total);
    }

    private static async Task<CollectionListResponse> ReadAsync(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<CollectionListResponse>(path, _json, Ct))!;

    private static async Task SignInAsync(HttpClient client, string code)
    {
        using var reply = await client.PostAsJsonAsync("/auth/google",
            new { code, codeVerifier = new string('v', 64), redirectUri = ApiFactory.WebOrigin + "/auth/callback" }, Ct);
        reply.EnsureSuccessStatusCode();
        var session = (await reply.Content.ReadFromJsonAsync<SessionResponse>(_json, Ct))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
    }
}
