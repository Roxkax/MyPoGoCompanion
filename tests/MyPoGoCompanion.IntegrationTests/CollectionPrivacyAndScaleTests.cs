using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Api.LiveData;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Seed;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.IntegrationTests;

public sealed class CollectionPrivacyAndScaleTests(PostgresFixture postgres, ITestOutputHelper output)
{
    private const string Imports = "/collection/imports";
    private const string Header = "Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min,Catch Date,Nickname\n";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CollectionReadsAreOwnerScopedAndDeletingOneAccountCascadesItsCollectionHistory()
    {
        var database = await postgres.CreateDatabaseAsync(Ct);
        await using var db = PostgresFixture.CreateContext(database);
        await DevSeed.SeedAsync(db, DateTimeOffset.UtcNow, Ct);
        await using var api = new ApiFactory(database, new FakeGoogle()
            .Add("privacy-owner", "collection-owner@example.test", "Collection Owner")
            .Add("privacy-other", "collection-other@example.test", "Other Collector"));
        using var owner = api.CreateClient();
        using var other = api.CreateClient();
        using var guest = api.CreateClient();
        var ownerSession = await SignInAsync(owner, "privacy-owner");
        var ownerId = ownerSession.User.Id;
        var otherId = (await SignInAsync(other, "privacy-other")).User.Id;

        const string originalFile = Header
            + "Gible,,443,540,15,15,15,20,2026-10-24,Owner specimen\n"
            + "Unknown synthetic row,,9999,100,1,2,3,5,,\n";
        var original = await ImportAsync(owner, Imports, originalFile);
        Assert.Equal((ImportStatus.Done, 1, 1), (original.Status, original.ImportedCount, original.UnrecognisedCount));
        var recovery = await ImportAsync(owner, $"{Imports}/{original.Id}/retry", originalFile);
        Assert.Equal(original.Id, recovery.RetryOfId);

        const string replacementFile = Header + "Gible,,443,779,15,15,15,29,2026-10-24,Owner specimen\n";
        var preview = await ImportAsync(owner, $"{Imports}/replacement", replacementFile);
        Assert.Equal(ImportStatus.ReadyToReplace, preview.Status);
        var replacement = await ImportAsync(owner, $"{Imports}/{preview.Id}/replace", replacementFile);
        Assert.Equal((ImportStatus.Done, original.Id, 1), (replacement.Status, replacement.ReplacesId, replacement.ChangedCount));
        var otherImport = await ImportAsync(other, Imports, Header + "Gible,,443,390,1,2,3,10,2026-10-25,Other specimen\n");
        Assert.Equal(ImportStatus.Done, otherImport.Status);

        var copy = Assert.Single((await ReadAsync<CollectionListResponse>(owner, "/collection")).Copies);
        var paths = new[] { $"/collection/{copy.Id}", $"{Imports}/{original.Id}", $"{Imports}/{recovery.Id}",
            $"{Imports}/{replacement.Id}", $"{Imports}/{replacement.Id}/changes" };
        foreach (var path in paths)
        {
            using var saved = await owner.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.True(saved.Headers.CacheControl?.NoStore);
            await AssertStatusAsync(other, path, HttpStatusCode.NotFound);
            await AssertStatusAsync(guest, path, HttpStatusCode.Unauthorized);
        }

        await AssertStatusAsync(guest, "/collection", HttpStatusCode.Unauthorized);
        await AssertStatusAsync(guest, $"{Imports}/latest", HttpStatusCode.Unauthorized);
        var otherList = await ReadAsync<CollectionListResponse>(other, "/collection?sort=rank");
        var otherCopy = Assert.Single(otherList.Copies);
        Assert.Equal((1, "Other specimen"), (otherList.Total, otherCopy.Nickname));
        Assert.Equal(0, (await ReadAsync<CollectionListResponse>(other, "/collection?q=Owner%20specimen")).Matches);
        Assert.Equal(otherImport.Id, (await ReadAsync<ImportReportResponse>(other, $"{Imports}/latest")).Id);
        var eventId = await db.Events.Where(entry => entry.Key == "event/community-day-gible-2026-11").Select(entry => entry.Id).SingleAsync(Ct);
        var eventCopies = $"/events/{eventId}/copies";
        await AssertStatusAsync(guest, eventCopies, HttpStatusCode.Unauthorized);
        Assert.Equal(copy.Id, Assert.Single(await ReadAsync<EventCopy[]>(owner, eventCopies)).Id);
        Assert.Equal(otherCopy.Id, Assert.Single(await ReadAsync<EventCopy[]>(other, eventCopies)).Id);

        // Account deletion is a database operation here. The public account-deletion entry point is planned in E24-F05.
        var ownedReports = new[] { original.Id, recovery.Id, replacement.Id };
        Assert.True(await db.UnrecognisedRows.AnyAsync(row => row.ImportId == original.Id, Ct));
        Assert.True(await db.CollectionChanges.AnyAsync(change => change.ImportId == replacement.Id, Ct));
        Assert.Equal(1, await db.Users.Where(user => user.Id == ownerId).ExecuteDeleteAsync(Ct));
        Assert.False(await db.CollectionImports.AnyAsync(import => import.UserId == ownerId, Ct));
        Assert.False(await db.CollectionPokemon.AnyAsync(pokemon => pokemon.UserId == ownerId, Ct));
        Assert.False(await db.UnrecognisedRows.AnyAsync(row => ownedReports.Contains(row.ImportId), Ct));
        Assert.False(await db.CollectionChanges.AnyAsync(change => ownedReports.Contains(change.ImportId), Ct));
        Assert.False(await db.RefreshTokens.AnyAsync(token => token.UserId == ownerId, Ct));
        Assert.Equal(0, (await ReadAsync<CollectionListResponse>(owner, "/collection")).Total);
        Assert.Empty(await ReadAsync<EventCopy[]>(owner, eventCopies));
        foreach (var path in paths)
        {
            await AssertStatusAsync(owner, path, HttpStatusCode.NotFound);
        }

        await AssertStatusAsync(owner, $"{Imports}/latest", HttpStatusCode.NotFound);
        using var revoked = await guest.PostAsJsonAsync("/auth/refresh", new { refreshToken = ownerSession.RefreshToken }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

        var recreated = await SignInAsync(owner, "privacy-owner");
        Assert.NotEqual(ownerId, recreated.User.Id);
        Assert.Empty((await ReadAsync<CollectionListResponse>(owner, "/collection")).Copies);
        await AssertStatusAsync(owner, $"{Imports}/latest", HttpStatusCode.NotFound);
        Assert.True(await db.Users.AnyAsync(user => user.Id == otherId, Ct));
        Assert.Equal(otherCopy.Id, Assert.Single((await ReadAsync<CollectionListResponse>(other, "/collection")).Copies).Id);
        Assert.Equal(otherImport.Id, (await ReadAsync<ImportReportResponse>(other, $"{Imports}/latest")).Id);
    }

    [Fact]
    public async Task ImportsFiveThousandCopiesAndPagesDefaultAndRankSort()
    {
        const int rows = 5_000;
        var database = await postgres.CreateDatabaseAsync(Ct);
        await using var db = PostgresFixture.CreateContext(database);
        await DevSeed.SeedAsync(db, DateTimeOffset.UtcNow, Ct);
        var forms = await db.Forms.Where(form => form.IsDefault && form.Released).OrderBy(form => form.Dex)
            .Select(form => new
            {
                form.Dex,
                form.NameEn,
                Fast = form.Moves.Where(move => move.Move.Kind == MoveKind.Fast).OrderBy(move => move.MoveId)
                    .Select(move => move.MoveId).FirstOrDefault(),
                Charged = form.Moves.Where(move => move.Move.Kind == MoveKind.Charged).OrderBy(move => move.MoveId)
                    .Select(move => move.MoveId).FirstOrDefault(),
                SecondCharged = form.Moves.Where(move => move.Move.Kind == MoveKind.Charged).OrderBy(move => move.MoveId)
                    .Select(move => move.MoveId).Skip(1).FirstOrDefault(),
            }).ToArrayAsync(Ct);
        Assert.NotEmpty(forms);
        var file = new StringBuilder(Header.TrimEnd('\n')).Append(",Quick Move,Charge Move,Charge Move 2\n");
        for (var row = 0; row < rows; row++)
        {
            var form = forms[row % forms.Length];
            var name = form.NameEn.Replace("\"", "\"\"", StringComparison.Ordinal);
            var variant = row / forms.Length;
            var cp = 300 + row % 3000;
            var level = 20 + row % 21;
            var attack = 15 - variant % 16;
            var defense = 15 - variant / 16;
            var stamina = 15 - (variant + 3) % 7;
            file.Append(CultureInfo.InvariantCulture, $"\"{name}\",,{form.Dex},{cp},{attack},{defense},{stamina},{level},2026-10-24,")
                .Append(CultureInfo.InvariantCulture, $"Synthetic {row},{form.Fast},{form.Charged},{form.SecondCharged}\n");
        }

        var csv = file.ToString();
        var bytes = Encoding.UTF8.GetByteCount(csv);
        Assert.InRange(bytes, 1, 5 * 1024 * 1024);
        await using var api = new ApiFactory(database, new FakeGoogle().Add("scale", "collection-scale@example.test", "Scale Test"));
        using var owner = api.CreateClient();
        var ownerId = (await SignInAsync(owner, "scale")).User.Id;
        var timer = Stopwatch.StartNew();
        var report = await ImportAsync(owner, Imports, csv);
        output.WriteLine($"Import {rows:N0} rows from {forms.Length} forms ({bytes:N0} bytes) to Done: {timer.Elapsed.TotalMilliseconds:F0} ms");
        Assert.Equal((ImportStatus.Done, rows, rows, 0), (report.Status, report.RowCount, report.ImportedCount, report.UnrecognisedCount));
        Assert.Equal(rows, await db.CollectionPokemon.CountAsync(copy => copy.UserId == ownerId, Ct));

        var first = await TimedListAsync(owner, "/collection");
        var last = await TimedListAsync(owner, "/collection?page=100");
        var ranked = await TimedListAsync(owner, "/collection?sort=rank");
        var rankedNext = await TimedListAsync(owner, "/collection?sort=rank&page=2");
        var rankedAgain = await TimedListAsync(owner, "/collection?sort=rank");
        foreach (var page in new[] { first, last, ranked, rankedNext, rankedAgain })
        {
            Assert.Equal((rows, rows, 50), (page.Total, page.Matches, page.Copies.Count));
        }

        Assert.Contains(first.Copies, copy => copy.Moves.Count == 3);
        var rankedWithMoves = ranked.Copies.First(copy => copy.Moves.Count == 3);
        var details = await ReadAsync<CollectionCopy>(owner, $"/collection/{rankedWithMoves.Id}");
        Assert.Equal(details.Moves, rankedWithMoves.Moves);
        Assert.Equal(details.Raid, rankedWithMoves.Raid);
        Assert.Empty(first.Copies.Select(copy => copy.Id).Intersect(last.Copies.Select(copy => copy.Id)));
        Assert.Empty(ranked.Copies.Select(copy => copy.Id).Intersect(rankedNext.Copies.Select(copy => copy.Id)));
        Assert.Equal(ranked.Copies.Select(copy => copy.Id), rankedAgain.Copies.Select(copy => copy.Id));
        var ranks = ranked.Copies.Concat(rankedNext.Copies).Select(copy =>
            copy.Leagues.Select(rating => rating.Rank).DefaultIfEmpty(int.MaxValue).Min()).ToArray();
        Assert.Contains(ranks, rank => rank < int.MaxValue);
        Assert.Equal(ranks.Order(), ranks);
        Assert.Empty((await ReadAsync<CollectionListResponse>(owner, "/collection?sort=rank&page=101")).Copies);
    }

    private async Task<CollectionListResponse> TimedListAsync(HttpClient owner, string path)
    {
        var timer = Stopwatch.StartNew();
        var result = await ReadAsync<CollectionListResponse>(owner, path);
        output.WriteLine($"{path}: {timer.Elapsed.TotalMilliseconds:F0} ms");
        return result;
    }

    private static async Task<SessionResponse> SignInAsync(HttpClient client, string code)
    {
        using var reply = await client.PostAsJsonAsync("/auth/google",
            new { code, codeVerifier = new string('v', 64), redirectUri = ApiFactory.WebOrigin + "/auth/callback" }, Ct);
        reply.EnsureSuccessStatusCode();
        var session = (await reply.Content.ReadFromJsonAsync<SessionResponse>(_json, Ct))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return session;
    }

    private static async Task<ImportReportResponse> ImportAsync(HttpClient client, string path, string csv)
    {
        using var content = new StringContent(csv, Encoding.UTF8, "text/csv");
        using var queued = await client.PostAsync(path, content, Ct);
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        while (true)
        {
            var report = (await client.GetFromJsonAsync<ImportReportResponse>(queued.Headers.Location!, _json, deadline.Token))!;
            if (report.Status is ImportStatus.Done or ImportStatus.Failed or ImportStatus.ReadyToReplace)
            {
                return report;
            }

            await Task.Delay(25, deadline.Token);
        }
    }

    private static async Task<T> ReadAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<T>(_json, Ct))!;
    }

    private static async Task AssertStatusAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.Equal(status, response.StatusCode);
    }
}
