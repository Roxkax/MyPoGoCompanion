using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Api.UnitTests.Auth;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Rankings;
using MyPoGoCompanion.Data.Users;
using MyPoGoCompanion.Engine;
using MyPoGoCompanion.Engine.Pvp;

namespace MyPoGoCompanion.Api.UnitTests.Collection;

public sealed class CollectionListTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void RatesFinalEvolutionAndSuppressesNonKeeperIvs()
    {
        var gible = Form("gible", 443, 124, 84, 151);
        var garchomp = Form("garchomp", 445, 261, 193, 239);
        var cp = new CpMultipliers(Enumerable.Range(0, 101).Select(i => 0.1 + (i * 0.007)));
        var scores = Ratings(cp, [gible, garchomp], [new() { FromFormId = gible.Id, ToFormId = garchomp.Id }]);
        var copy = Copy(gible, 300);
        var ivs = new Ivs(copy.AttackIv, copy.DefenseIv, copy.StaminaIv);
        var rank = LeagueStats.Calculate(new BaseStats(261, 193, 239), Leagues.Master, cp).RankOf(ivs);

        var master = Assert.Single(scores.LeaguesFor(copy), entry => entry.League == League.Master);
        Assert.Equal((rank, 50m, garchomp.NameEn), (master.Rank, master.Level, master.FormEn));
        Assert.Same(scores.LeaguesFor(copy), scores.LeaguesFor(copy));
        copy.AttackIv = copy.DefenseIv = copy.StaminaIv = 0;
        Assert.DoesNotContain(scores.LeaguesFor(copy), entry => entry.League == League.Master);
    }

    [Fact]
    public void RatesActualMovesAtActualLevelAndUsesMegaOnlyWhenReady()
    {
        var form = Form("garchomp", 445, 261, 193, 239);
        var mega = Form("garchomp_mega", 445, 339, 222, 239);
        mega.BaseFormId = form.Id;
        mega.Kind = FormKind.Mega;
        var scores = Ratings(new CpMultipliers(Enumerable.Range(0, 101).Select(i => 0.1 + (i * 0.007))), [form, mega], []);
        var copy = Copy(form, 900);
        Assert.Null(scores.RaidFor(copy));
        copy.FastMove = Move("MUD_SHOT", MoveKind.Fast, "ground", 5, 7);
        copy.ChargedMove1 = Move("OUTRAGE", MoveKind.Charged, "dragon", 110, -50);
        Assert.Null(scores.RaidFor(copy));
        copy.ChargedMove2 = Move("EARTH_POWER", MoveKind.Charged, "ground", 100, -50);
        var original = Assert.IsType<CollectionRaidRating>(scores.RaidFor(copy));
        Assert.Equal("ground", original.Type);
        Assert.Null(original.MegaEn);
        copy.Level = 35;
        Assert.True(scores.RaidFor(copy)!.Percent > original.Percent);
        copy.MegaReady = true;
        var ready = Assert.IsType<CollectionRaidRating>(scores.RaidFor(copy));
        Assert.Equal(mega.NameEn, ready.MegaEn);
        copy.Alignment = Alignment.Shadow;
        Assert.Null(scores.RaidFor(copy)!.MegaEn);
        copy.Level = 51.5m;
        Assert.Null(scores.RaidFor(copy));
    }

    [Fact]
    public async Task FiltersSortsAndReturnsOnlyTheOwnersCopies()
    {
        using var kit = new AuthTestKit();
        var owner = await kit.AddUserAsync("collector@example.test");
        var other = await kit.AddUserAsync("other@example.test");
        var form = Form("gible", 443, 124, 84, 151);
        var first = Copy(form, 500);
        first.UserId = owner.Id;
        first.IsShiny = true;
        first.IsLucky = true;
        first.Nickname = "Rare one";
        first.CaughtOn = new DateOnly(2026, 10, 15);
        first.Alignment = Alignment.Shadow;
        first.FastMove = Move("MUD_SHOT", MoveKind.Fast, "ground", 5, 7);
        var second = Copy(form, 800);
        second.UserId = owner.Id;
        second.AttackIv = 0;
        second.Level = 35;
        var hidden = Copy(form, 1000);
        hidden.UserId = other.Id;
        kit.Db.AddRange(first, second, hidden);
        await kit.Db.SaveChangesAsync(Ct);

        var invalid = await CollectionListEndpoints.ListAsync(null, "unknown", null, null, null, 1, Signed(owner.Id), kit.Db, Ct);
        Assert.IsType<ProblemHttpResult>(invalid.Result);
        var filtered = await CollectionListEndpoints.ListAsync(" RARE ", "cp", true, true, true, 1, Signed(owner.Id), kit.Db, Ct);
        var result = Assert.IsType<Ok<CollectionListResponse>>(filtered.Result).Value!;
        Assert.Equal((2, 1), (result.Total, result.Matches));
        Assert.Equal(first.Id, Assert.Single(result.Copies).Id);
        Assert.Equal("MUD_SHOT", Assert.Single(result.Copies[0].Moves).NameEn);

        foreach (var (sort, expected) in new[] { ("caught", first.Id), ("cp", second.Id), ("ivs", first.Id), ("level", second.Id), ("rank", second.Id) })
        {
            var page = await CollectionListEndpoints.ListAsync("#443", sort, null, null, null, null, Signed(owner.Id), kit.Db, Ct);
            Assert.Equal(expected, Assert.IsType<Ok<CollectionListResponse>>(page.Result).Value!.Copies[0].Id);
        }

        var pastEnd = await CollectionListEndpoints.ListAsync(null, null, null, null, null, 2, Signed(owner.Id), kit.Db, Ct);
        Assert.Empty(Assert.IsType<Ok<CollectionListResponse>>(pastEnd.Result).Value!.Copies);
        var owned = await CollectionListEndpoints.CopyAsync(first.Id, Signed(owner.Id), kit.Db, Ct);
        Assert.Equal(first.Id, Assert.IsType<Ok<CollectionCopy>>(owned.Result).Value!.Id);
        var denied = await CollectionListEndpoints.CopyAsync(first.Id, Signed(other.Id), kit.Db, Ct);
        Assert.IsType<NotFound>(denied.Result);
    }

    [Fact]
    public async Task WithholdsCollectionResponsesFromCaches()
    {
        using var kit = new AuthTestKit();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(kit.Db);
        await using var app = builder.Build();
        app.MapCollectionListEndpoints();
        var endpoint = Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>(), candidate => candidate.RoutePattern.RawText == "/collection/{id:guid}");
        var context = new DefaultHttpContext { RequestServices = app.Services, User = Signed(Guid.NewGuid()), RequestAborted = Ct };
        context.Request.Method = HttpMethods.Get;
        context.Request.RouteValues["id"] = Guid.NewGuid().ToString();
        await endpoint.RequestDelegate!(context);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
    }

    private static ClaimsPrincipal Signed(Guid id) => new(new ClaimsIdentity([new Claim("sub", id.ToString())], "test"));

    private static CollectionRatings Ratings(CpMultipliers cp, Form[] forms, Evolution[] steps) =>
        new(cp, forms.ToDictionary(form => form.Id), steps.ToLookup(step => step.FromFormId),
            forms.Where(CollectionRatings.Temporary).ToLookup(form => form.BaseFormId!), new Dictionary<string, double> { ["ground"] = 24 });

    private static CollectionPokemon Copy(Form form, int cp) =>
        new() { FormId = form.Id, Form = form, Cp = cp, Level = 20, AttackIv = 15, DefenseIv = 15, StaminaIv = 15 };

    private static Form Form(string id, int dex, int atk, int def, int sta) =>
        new()
        {
            Id = id,
            Dex = dex,
            NameEn = id,
            Type1Id = "ground",
            Attack = atk,
            Defense = def,
            Stamina = sta,
            Released = true,
            Species = new Species { Dex = dex, NameEn = id, FamilyId = "gible" },
        };

    private static Move Move(string id, MoveKind kind, string type, double power, int energy) =>
        new() { Id = id, NameEn = id, Kind = kind, TypeId = type, RaidPower = power, RaidDurationMs = 1000, RaidEnergyDelta = energy };
}
