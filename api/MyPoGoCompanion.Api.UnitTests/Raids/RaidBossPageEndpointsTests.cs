using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MyPoGoCompanion.Api.Raids;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.LiveData;
using MyPoGoCompanion.Data.Seed;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.UnitTests.Raids;

public sealed class RaidBossPageEndpointsTests
{
    private const string BossRoute = "/raids/bosses/{boss}";
    private static readonly DateTimeOffset _now = new(DevSeed.SampleNow, TimeSpan.Zero);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PublicPage_UsesFoughtFormForMatchups_AndEncounterFormForCp()
    {
        await using var db = await SampleAsync();
        await using var app = BuildApi(db);
        var page = Read<RaidBossPage>(await CallAsync(app, "gengar_mega", "?timeZone=Asia%2FTokyo"));

        Assert.Equal(("gengar_mega", RaidTier.Mega), (page.Pokemon.FormId, page.Tier));
        Assert.Equal(TimeSpan.FromHours(9), page.Schedule.StartsAt.Offset);
        Assert.NotNull(page.Event);
        Assert.NotNull(page.Catch);
        Assert.Equal("gengar", page.Catch.Pokemon.FormId);
        Assert.Equal(10, page.Catch.IvFloor);
        Assert.Equal((1566, 1644), (page.Catch.Normal.MinimumCp, page.Catch.Normal.PerfectCp));
        Assert.Equal((1958, 2055), (page.Catch.Boosted.MinimumCp, page.Catch.Boosted.PerfectCp));

        Assert.Equal(9, page.Counters.Count);
        Assert.Single(page.Counters, row => row.IsMega);
        Assert.Contains(page.Counters, row => row.IsShadow);
        Assert.Equal(1, page.Counters[0].ShareOfBest);
        Assert.All(page.Counters, row => Assert.True(row.Dps > 0 && row.Seconds > 0));
        Assert.Contains(page.EstimatedMoves, row => row.Id == "FOCUS_BLAST");
        Assert.DoesNotContain(page.EstimatedMoves, row => row.Id == "LICK");

        var picked = Read<RaidBossPage>(await CallAsync(app, "gengar_mega", "?fast=SHADOW_CLAW&charged=FOCUS_BLAST"));
        Assert.NotEqual(page.Counters[0].Score, picked.Counters[0].Score);
        Assert.Equal(page.Catch.Normal, picked.Catch!.Normal);
    }

    [Fact]
    public async Task ShadowPage_HasPerfectCpWithoutClaimingAnEncounterIvFloor()
    {
        await using var db = await SampleAsync();
        await using var app = BuildApi(db);

        var page = Read<RaidBossPage>(await CallAsync(app, "absol_shadow"));

        Assert.True(page.IsShadow);
        Assert.Equal(RaidTier.ThreeStar, page.Tier);
        Assert.NotNull(page.Catch);
        Assert.Equal("absol", page.Catch.Pokemon.FormId);
        Assert.Equal(1443, page.Catch.Normal.PerfectCp);
        Assert.Equal(1805, page.Catch.Boosted.PerfectCp);
        Assert.Null(page.Catch.IvFloor);
        Assert.Null(page.Catch.Normal.MinimumCp);
        Assert.Null(page.Catch.Boosted.MinimumCp);
    }

    [Fact]
    public async Task RotationSelection_PrefersCurrentThenNearestUpcomingThenMostRecentPast()
    {
        await using var db = await SampleAsync();
        var active = Rotation("active", -3, 1, RaidTier.FiveStar);
        var near = Rotation("near", 2, 3, RaidTier.LegendaryMega);
        var far = Rotation("far", 4, 8, RaidTier.Elite);
        var recent = Rotation("recent", -2, -1, RaidTier.OneStar);
        var old = Rotation("old", -6, -4, RaidTier.ThreeStar);
        var malformed = Rotation("malformed", -1, 1, RaidTier.Mega);
        malformed.TimeZone = "Mars/Colony";
        db.RaidBosses.AddRange(old, far, near, recent, active, malformed);
        await db.SaveChangesAsync(Ct);
        await using var app = BuildApi(db);

        async Task<Guid> SelectedAsync() => Read<RaidBossPage>(await CallAsync(app, "garchomp")).Id;

        Assert.Equal(active.Id, await SelectedAsync());
        var explicitRotation = Read<RaidBossPage>(await CallAsync(app, "garchomp", $"?rotation={far.Id}"));
        Assert.Equal(far.Id, explicitRotation.Id);
        Assert.Equal(RaidTier.Elite, explicitRotation.Tier);
        active.RemovedAt = _now;
        await db.SaveChangesAsync(Ct);
        Assert.Equal(near.Id, await SelectedAsync());
        near.RemovedAt = far.RemovedAt = _now;
        await db.SaveChangesAsync(Ct);
        Assert.Equal(recent.Id, await SelectedAsync());
        Assert.Equal(404, (await CallAsync(app, "garchomp", $"?rotation={active.Id}")).Status);
    }

    [Theory]
    [InlineData("gengar_mega", "?timeZone=Mars%2FColony", 400, "valid time zone")]
    [InlineData("gengar_mega", "?fast=FOCUS_BLAST", 400, "estimated boss moves")]
    [InlineData("kyogre", "?charged=ORIGIN_PULSE", 400, "estimated boss moves")]
    [InlineData("absol", "", 404, "unavailable")]
    public async Task InvalidMatchups_ReturnProblemDetailsOnBothRoutes(string boss, string query, int status, string detail)
    {
        await using var db = await SampleAsync();
        await using var app = BuildApi(db);
        foreach (var owned in new[] { false, true })
        {
            var response = await CallAsync(app, boss, query, owned ? Guid.NewGuid() : null);
            Assert.Equal(status, response.Status);
            using var problem = JsonDocument.Parse(response.Body);
            Assert.Contains(detail, problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task IncompleteCatalogue_OnlyPublishesCalculationsWithEnoughInputs()
    {
        await using var db = await SampleAsync();
        await using var app = BuildApi(db);
        db.CpMultipliers.RemoveRange(await db.CpMultipliers.Where(row => row.Level >= 40).ToListAsync(Ct));
        await db.SaveChangesAsync(Ct);

        var withoutLevel40 = Read<RaidBossPage>(await CallAsync(app, "gengar_mega"));
        Assert.Empty(withoutLevel40.Counters);
        Assert.NotNull(withoutLevel40.Catch);
        Assert.Equal(1644, withoutLevel40.Catch.Normal.PerfectCp);

        db.CpMultipliers.Remove(await db.CpMultipliers.SingleAsync(row => row.Level == 20, Ct));
        await db.SaveChangesAsync(Ct);
        var withGap = Read<RaidBossPage>(await CallAsync(app, "gengar_mega"));
        Assert.Null(withGap.Catch);
        Assert.Empty(withGap.Counters);
        Assert.NotEmpty(withGap.EstimatedMoves);
    }

    [Fact]
    public async Task MissingUsableChargedMoves_LeavesCatchAndOwnedCountAvailable()
    {
        await using var db = await SampleAsync();
        var owner = Guid.NewGuid();
        db.CollectionPokemon.Add(Copy(owner, "absol", Alignment.Normal, "SNARL", "DARK_PULSE"));
        var regularCharges = await db.FormMoves
            .Include(row => row.Move)
            .Where(row => row.FormId == "kyogre" && row.Availability == MoveAvailability.Normal
                && row.Move.Kind == MoveKind.Charged).ToListAsync(Ct);
        foreach (var charge in regularCharges)
        {
            // A catalogue entry with no raid duration cannot be used to estimate incoming damage.
            charge.Move.RaidDurationMs = 0;
        }
        await db.SaveChangesAsync(Ct);
        await using var app = BuildApi(db);

        var page = Read<RaidBossPage>(await CallAsync(app, "kyogre"));
        var move = Assert.Single(page.EstimatedMoves);
        Assert.Equal("WATERFALL", move.Id);
        Assert.Empty(page.Counters);
        Assert.Equal(2351, page.Catch?.Normal.PerfectCp);

        var owned = Read<RaidOwnedCounters>(await CallAsync(app, "kyogre", owner: owner));
        Assert.Equal(1, owned.TotalCopies);
        Assert.Empty(owned.Counters);
    }

    [Fact]
    public async Task OwnedPage_ScoresEquippedMovesAndKeepsCopyIdentityPrivate()
    {
        await using var db = await SampleAsync();
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var shadow = Copy(owner, "absol", Alignment.Shadow, "SNARL", "MEGAHORN");
        shadow.ChargedMove2Id = "DARK_PULSE";
        shadow.Nickname = "My Absol";
        var ready = Copy(owner, "absol", Alignment.Normal, "SNARL", "DARK_PULSE");
        var duplicate = Copy(owner, "absol", Alignment.Normal, "SNARL", "DARK_PULSE");
        // Lick is an Elite TM move for Gengar, and remains valid when equipped on an owned attacker.
        var gengar = Copy(owner, "gengar", Alignment.Normal, "LICK", "SHADOW_BALL");
        var unequipped = Copy(owner, "absol", Alignment.Normal, null, "DARK_PULSE");
        var otherTrainerCopy = Copy(other, "absol", Alignment.Normal, "SNARL", "DARK_PULSE");
        db.CollectionPokemon.AddRange(shadow, ready, duplicate, gengar, unequipped, otherTrainerCopy);
        await db.SaveChangesAsync(Ct);
        await using var app = BuildApi(db);

        var response = await CallAsync(app, "gengar_mega", "?fast=SHADOW_CLAW&charged=SHADOW_BALL", owner);
        Assert.Equal("private, no-store", response.Cache);
        var data = Read<RaidOwnedCounters>(response);
        Assert.Equal(5, data.TotalCopies);
        Assert.Equal(4, data.Counters.Count);
        Assert.Single(data.Counters, row => row.Counter.IsMega);
        Assert.Contains(data.Counters, row => row.Id == ready.Id);
        Assert.Contains(data.Counters, row => row.Id == duplicate.Id);
        Assert.DoesNotContain(data.Counters, row => row.Id == otherTrainerCopy.Id || row.Id == unequipped.Id);
        var owned = Assert.Single(data.Counters, row => row.Id == shadow.Id);
        Assert.Equal(("My Absol", 2114, 31.5m, new RaidStats(12, 13, 15)), (owned.Nickname, owned.Cp, owned.Level, owned.Ivs));
        Assert.True(owned.Counter.IsShadow);
        Assert.False(owned.Counter.IsMega);
        Assert.Equal("DARK_PULSE", owned.Counter.Charged.Id);
        Assert.Equal(MoveAvailability.EliteTm, Assert.Single(data.Counters, row => row.Id == gengar.Id).Counter.FastAvailability);

        var empty = Read<RaidOwnedCounters>(await CallAsync(app, "gengar_mega", owner: Guid.NewGuid()));
        Assert.Equal(0, empty.TotalCopies);
        Assert.Empty(empty.Counters);
    }

    private static RaidBoss Rotation(string key, int start, int end, RaidTier tier) => new()
    {
        Key = key,
        FormId = "garchomp",
        Tier = tier,
        StartsAt = _now.UtcDateTime.AddHours(start),
        EndsAt = _now.UtcDateTime.AddHours(end),
        TimeZone = "UTC",
    };

    private static CollectionPokemon Copy(Guid owner, string form, Alignment alignment, string? fast, string charged) => new()
    {
        UserId = owner,
        FormId = form,
        Alignment = alignment,
        Level = 31.5m,
        Cp = 2114,
        AttackIv = 12,
        DefenseIv = 13,
        StaminaIv = 15,
        FastMoveId = fast,
        ChargedMove1Id = charged,
        MegaReady = true,
    };

    private static async Task<AppDbContext> SampleAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            // These tests exercise response decisions. PostgreSQL transaction behavior is covered in integration tests.
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await DevSeed.SeedAsync(db, _now, Ct);
        return db;
    }

    private static WebApplication BuildApi(AppDbContext db)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton<TimeProvider, SampleClock>();
        builder.Services.AddAuthorization();
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var app = builder.Build();
        app.MapRaidBossPageEndpoints();
        return app;
    }

    private static T Read<T>((int Status, byte[] Body, string Cache) response)
    {
        Assert.Equal(200, response.Status);
        return Assert.IsType<T>(JsonSerializer.Deserialize<T>(response.Body, _json));
    }

    private static async Task<(int Status, byte[] Body, string Cache)> CallAsync(
        WebApplication app, string boss, string query = "", Guid? owner = null)
    {
        var path = owner is null ? BossRoute : BossRoute + "/owned";
        var route = Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>(),
            endpoint => endpoint.RoutePattern.RawText?.TrimEnd('/') == path);
        await using var scope = app.Services.CreateAsyncScope();
        using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = Ct };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path.Replace("{boss}", boss, StringComparison.Ordinal);
        context.Request.RouteValues["boss"] = boss;
        context.Request.QueryString = new QueryString(query);
        context.Response.Body = body;
        if (owner is { } id)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", id.ToString())], "Test"));
        }

        await route.RequestDelegate!(context);
        return (context.Response.StatusCode, body.ToArray(), context.Response.Headers.CacheControl.ToString());
    }

    private sealed class SampleClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
