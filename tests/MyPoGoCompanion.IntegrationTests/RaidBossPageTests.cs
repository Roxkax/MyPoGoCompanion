using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Raids;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.LiveData;
using MyPoGoCompanion.Data.Seed;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.IntegrationTests;

public sealed class RaidBossPageTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset _now = new(2026, 10, 27, 18, 30, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Bosses = "/raids/bosses/";

    [Fact]
    public async Task Page_UsesExactRotationAndCatchForm_ReranksForChosenMoves()
    {
        var database = await SeedAsync();
        Guid firstId;
        Guid secondId;
        await using (var db = PostgresFixture.CreateContext(database))
        {
            firstId = await db.RaidBosses.Where(row => row.FormId == "gengar_mega").Select(row => row.Id).SingleAsync(Ct);
            var second = new RaidBoss
            {
                FormId = "gengar_mega",
                Key = "c2-future-legendary",
                Tier = RaidTier.LegendaryMega,
                StartsAt = DateTime.SpecifyKind(_now.UtcDateTime.AddDays(10), DateTimeKind.Unspecified),
                TimeZone = "UTC",
            };
            var legacy = await db.FormMoves.SingleAsync(row => row.FormId == "kyogre" && row.MoveId == "AVALANCHE", Ct);
            legacy.Availability = MoveAvailability.Legacy;
            db.RaidBosses.Add(second);
            await db.SaveChangesAsync(Ct);
            secondId = second.Id;
        }

        await using var api = new ApiFactory(database, clock: new FixedClock());
        using var client = api.CreateClient();
        var explicitRotation = await GetAsync<RaidBossPage>(client, $"{Bosses}gengar_mega?rotation={secondId}&timeZone=Asia%2FTokyo");
        Assert.Equal(secondId, explicitRotation.Id);
        Assert.Equal(RaidTier.LegendaryMega, explicitRotation.Tier);
        Assert.Equal(TimeSpan.FromHours(9), explicitRotation.Schedule.StartsAt.Offset);

        var page = await GetAsync<RaidBossPage>(client, Bosses + "gengar_mega");
        Assert.Equal(firstId, page.Id);
        Assert.Equal("gengar_mega", page.Pokemon.FormId);
        Assert.Equal("gengar", page.Catch?.Pokemon.FormId);
        Assert.NotNull(page.Catch);
        Assert.Equal(10, page.Catch.IvFloor);
        Assert.Equal((20, 1566, 1644), (page.Catch.Normal.Level, page.Catch.Normal.MinimumCp, page.Catch.Normal.PerfectCp));
        Assert.Equal((25, 1958, 2055), (page.Catch.Boosted.Level, page.Catch.Boosted.MinimumCp, page.Catch.Boosted.PerfectCp));
        Assert.Equal(9, page.Counters.Count);
        Assert.Single(page.Counters, counter => counter.IsMega);
        Assert.Equal(1, page.Counters[0].ShareOfBest);
        Assert.All(page.Counters, row => Assert.True(row.Dps > 0 && row.Seconds > 0));
        Assert.Contains(page.EstimatedMoves, move => move.Id == "FOCUS_BLAST");
        var picked = await GetAsync<RaidBossPage>(client, $"{Bosses}gengar_mega?rotation={firstId}&fast=SHADOW_CLAW&charged=FOCUS_BLAST");
        Assert.NotEqual(page.Counters.Select(row => (row.Pokemon.FormId, row.Score)), picked.Counters.Select(row => (row.Pokemon.FormId, row.Score)));
        Assert.Equal(page.Catch.Normal, picked.Catch?.Normal);
        Assert.Equal(page.Catch.Boosted, picked.Catch?.Boosted);

        var shadow = await GetAsync<RaidBossPage>(client, Bosses + "absol_shadow");
        Assert.True(shadow.IsShadow);
        Assert.NotNull(shadow.Catch);
        Assert.Equal("absol", shadow.Catch.Pokemon.FormId);
        Assert.Null(shadow.Catch.IvFloor);
        Assert.Null(shadow.Catch.Normal.MinimumCp);
        Assert.Null(shadow.Catch.Boosted.MinimumCp);
        Assert.Equal(1443, shadow.Catch.Normal.PerfectCp);
        Assert.Equal(1805, shadow.Catch.Boosted.PerfectCp);
        Assert.Equal(RaidTier.ThreeStar, shadow.Tier);
        var kyogre = await GetAsync<RaidBossPage>(client, Bosses + "kyogre");
        Assert.Contains(kyogre.EstimatedMoves, move => move.Id == "SURF");
        Assert.DoesNotContain(kyogre.EstimatedMoves, move => move.Id is "ORIGIN_PULSE" or "AVALANCHE");
        using var eliteMove = await client.GetAsync(new Uri(Bosses + "kyogre?charged=ORIGIN_PULSE", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, eliteMove.StatusCode);
        using var legacyMove = await client.GetAsync(new Uri(Bosses + "kyogre?charged=AVALANCHE", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, legacyMove.StatusCode);
        using var wrongRotation = await client.GetAsync(new Uri($"{Bosses}absol_shadow?rotation={firstId}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.NotFound, wrongRotation.StatusCode);
        using var invalidMove = await client.GetAsync(new Uri(Bosses + "gengar_mega?fast=FOCUS_BLAST", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidMove.StatusCode);
        using var invalidZone = await client.GetAsync(new Uri(Bosses + "gengar_mega?timeZone=wrong", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidZone.StatusCode);
    }

    [Fact]
    public async Task Owned_UsesOnlyRealCopies_ChoosesAnEquippedCharge_AndUsesOneMegaSlot()
    {
        var database = await SeedAsync();
        var google = new FakeGoogle().Add("raid-owner", "raid-owner@example.test", "Raid owner")
            .Add("raid-other", "raid-other@example.test", "Other player");
        await using var api = new ApiFactory(database, google);
        using var client = api.CreateClient();
        var path = new Uri(Bosses + "gengar_mega/owned?fast=SHADOW_CLAW&charged=SHADOW_BALL", UriKind.Relative);
        using var anonymous = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var owner = await SignInAsync(client, "raid-owner");
        Guid absolId;
        await using (var db = PostgresFixture.CreateContext(database))
        {
            var import = new CollectionImport { UserId = owner, Status = ImportStatus.Done, UploadedAt = _now };
            CollectionPokemon Copy(string form, Alignment alignment, string? fast, string charge, string? second = null) =>
                new()
                {
                    UserId = owner,
                    Import = import,
                    FormId = form,
                    Level = 31.5m,
                    AttackIv = 12,
                    DefenseIv = 13,
                    StaminaIv = 15,
                    Cp = 2114,
                    FastMoveId = fast,
                    ChargedMove1Id = charge,
                    ChargedMove2Id = second,
                    MegaReady = true,
                    Alignment = alignment,
                };
            var absol = Copy("absol", Alignment.Shadow, "SNARL", "MEGAHORN", "DARK_PULSE");
            absolId = absol.Id;
            db.CollectionPokemon.AddRange(absol, Copy("absol", Alignment.Normal, "SNARL", "DARK_PULSE"),
                Copy("absol", Alignment.Normal, "SNARL", "DARK_PULSE"),
                Copy("gengar", Alignment.Normal, "HEX", "SHADOW_BALL"), Copy("absol", Alignment.Normal, null, "DARK_PULSE"));
            await db.SaveChangesAsync(Ct);
        }

        using var response = await client.GetAsync(path, Ct);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var data = (await response.Content.ReadFromJsonAsync<RaidOwnedCounters>(_json, Ct))!;
        Assert.Equal(5, data.TotalCopies);
        Assert.Equal(4, data.Counters.Count);
        Assert.Equal(4, data.Counters.Select(row => row.Id).Distinct().Count());
        Assert.Single(data.Counters, row => row.Counter.IsMega);
        Assert.Contains(data.Counters, row => row.Counter.Pokemon.FormId == "absol" && !row.Counter.IsShadow);
        var saved = Assert.Single(data.Counters, row => row.Id == absolId);
        Assert.Equal((31.5m, 2114, new RaidStats(12, 13, 15)), (saved.Level, saved.Cp, saved.Ivs));
        Assert.True(saved.Counter.IsShadow);
        Assert.False(saved.Counter.IsMega);
        Assert.Equal(("SNARL", "DARK_PULSE"), (saved.Counter.Fast.Id, saved.Counter.Charged.Id));
        var otherMoves = await GetAsync<RaidOwnedCounters>(client, Bosses + "gengar_mega/owned?charged=FOCUS_BLAST");
        Assert.NotEqual(saved.Counter.Score, Assert.Single(otherMoves.Counters, row => row.Id == absolId).Counter.Score);

        await SignInAsync(client, "raid-other");
        var other = await GetAsync<RaidOwnedCounters>(client, path.OriginalString);
        Assert.Equal(0, other.TotalCopies);
        Assert.Empty(other.Counters);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private async Task<string> SeedAsync()
    {
        var database = await postgres.CreateDatabaseAsync(Ct);
        await using var db = PostgresFixture.CreateContext(database);
        await DevSeed.SeedAsync(db, _now, Ct);
        return database;
    }

    private static async Task<Guid> SignInAsync(HttpClient client, string code)
    {
        using var login = await client.PostAsJsonAsync("/auth/google",
            new { code, codeVerifier = new string('v', 64), redirectUri = ApiFactory.WebOrigin + "/auth/callback" }, Ct);
        login.EnsureSuccessStatusCode();
        var session = (await login.Content.ReadFromJsonAsync<SessionResponse>(_json, Ct))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return session.User.Id;
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<T>(new Uri(path, UriKind.Relative), _json, Ct))!;
}
