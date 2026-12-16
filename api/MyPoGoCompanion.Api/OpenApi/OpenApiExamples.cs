using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MyPoGoCompanion.Ai;
using MyPoGoCompanion.Api.Account;
using MyPoGoCompanion.Api.Admin;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Api.Diagnostics;
using MyPoGoCompanion.Api.Filters;
using MyPoGoCompanion.Api.Freshness;
using MyPoGoCompanion.Api.Health;
using MyPoGoCompanion.Api.LiveData;
using MyPoGoCompanion.Api.Moves;
using MyPoGoCompanion.Api.Pokedex;
using MyPoGoCompanion.Api.Raids;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.LiveData;
using MyPoGoCompanion.Data.Rankings;
using MyPoGoCompanion.Data.Users;
using MyPoGoCompanion.Engine.Search;

namespace MyPoGoCompanion.Api.OpenApi;

/// <summary>
/// Examples shown in the OpenAPI document and the docs page, written as the real C# types so they can't drift from
/// the shape the API sends. They use the design's sample trainer (Ash_PT) and made-up tokens. Every request and
/// response type needs one (an integration test checks the document).
/// </summary>
internal static class OpenApiExamples
{
    private static readonly Guid _ashId = Guid.Parse("0f8c2d1e-5b7a-4c39-9e61-2a4d8b3f7c10");
    private static readonly DateTimeOffset _now = new(2026, 10, 27, 18, 30, 0, TimeSpan.Zero);

    private static readonly MeResponse _ash = new(
        _ashId, "ash.pt@example.com", "Ash_PT", "https://lh3.googleusercontent.com/a/ash-pt", EffectiveRole.User, Languages.Portuguese, Theme.Device);

    // Game data imported this morning; raids and events last updated 12 days ago (over the 9-day limit).
    private static readonly DataFreshness _gameDataUpToDate = new(new DateTimeOffset(2026, 10, 27, 6, 4, 0, TimeSpan.Zero), 0, OutOfDate: false, 3);
    private static readonly DataFreshness _liveDataOutOfDate = new(new DateTimeOffset(2026, 10, 15, 18, 0, 0, TimeSpan.Zero), 12, OutOfDate: true, 9);

    // Charizard with one of its versions, and two of its moves.
    private static readonly PokedexForm _megaCharizardY = new(
        "charizard_mega_y", FormKind.Mega, IsDefault: false, "Mega Charizard Y", "Mega Charizard Y", "Mega Y", "Mega Y", ["fire", "flying"],
        319, 212, 186, 5037, Released: true, Shadow: false, Dynamax: false, Gigantamax: false, "pm6.fMEGA_Y", null, LooksOnly: false,
        ["AIR_SLASH", "DRAGON_BREATH", "EMBER", "FIRE_SPIN", "WING_ATTACK"], ["BLAST_BURN", "DRAGON_CLAW", "FIRE_BLAST", "FLAMETHROWER", "OVERHEAT"]);

    private static readonly PokedexSpecies _charizard = new(
        6, "Charizard", "Charizard", 1, SpeciesCategory.None, "FAMILY_CHARMANDER", ["zard"],
        [
            new PokedexForm(
                "charizard", FormKind.Base, IsDefault: true, "Charizard", "Charizard", null, null, ["fire", "flying"],
                223, 173, 186, 3266, Released: true, Shadow: true, Dynamax: true, Gigantamax: true, "pm6", "pm6.fGIGANTAMAX", LooksOnly: false,
                ["AIR_SLASH", "DRAGON_BREATH", "EMBER", "FIRE_SPIN", "WING_ATTACK"], ["BLAST_BURN", "DRAGON_CLAW", "FIRE_BLAST", "FLAMETHROWER", "OVERHEAT"]),
            _megaCharizardY,
        ]);

    private static readonly PokedexMove _blastBurn = new("BLAST_BURN", "Blast Burn", "Queimadura Explosiva", "fire", MoveKind.Charged);

    // Garchomp's page (B2), trimmed to a few of each list.
    private static readonly LevelCpRow _garchompL40 = new(40m, 3962);
    private static readonly PageFormMove _dragonTail = new("DRAGON_TAIL", MoveAvailability.Normal);
    private static readonly TypeMultiplier _ice = new("ice", 2.56);
    private static readonly MoveUses _dragonTailUses = new("DRAGON_TAIL", 71250);
    private static readonly PagePvpRanking _garchompMaster = new(
        League.Master, IsShadow: false, 31, 88.4, "DRAGON_TAIL", "EARTH_POWER", "OUTRAGE", [_dragonTailUses, new MoveUses("EARTH_POWER", 48211)]);
    private static readonly PageBestIvs _garchompGreat = new(League.Great, 0, 15, 14, 14m, 1495);
    private static readonly PageKeeperBox _gibleGreatBox = new(League.Great, 0, 1, 3, 4, 2, 4);
    private static readonly PageFamilySearch _gibleGreatSearch = new(League.Great, "443-445&0-1attack&3-4defense&2-4hp&cp-1500");
    private static readonly PageRaidRank _groundRank = new("ground", IsShadow: false, 12, "MUD_SHOT", "EARTH_POWER");
    private static readonly PageRaidMoveset _mudShotEarthPower = new(IsShadow: false, "MUD_SHOT", "EARTH_POWER", 1, 17.82, 612.5, 41.3);
    private static readonly PageForm _garchomp = new(
        "garchomp", FormKind.Base, IsDefault: true, "Garchomp", "Garchomp", null, null, ["dragon", "ground"], 261, 193, 239,
        [_garchompL40, new LevelCpRow(50m, 4479), new LevelCpRow(51m, 4532)],
        [new LevelCpRow(15m, 1698), new LevelCpRow(20m, 2264), new LevelCpRow(25m, 2830), new LevelCpRow(30m, 3396), new LevelCpRow(35m, 3679)],
        Released: true, Shadow: true, Shiny: true, Dynamax: false, Gigantamax: false, "pm445", "pm445.s", null, LooksOnly: false, 5, 75000,
        [_dragonTail, new PageFormMove("EARTH_POWER", MoveAvailability.EliteTm)],
        [_ice, new TypeMultiplier("electric", 0.244)],
        [_garchompMaster], [_garchompGreat], [_groundRank], [_mudShotEarthPower]);
    private static readonly PageMove _dragonTailMove = new(
        "DRAGON_TAIL", "Dragon Tail", "Cauda do Dragão", "dragon", MoveKind.Fast, 14, 1000, 8, 9, 12, 3, null, 0, 0, 0, 0);
    private static readonly FamilyMember _gible = new(443, "gible", FormKind.Base, IsDefault: true, "Gible", "Gible", "Gible", ["dragon", "ground"], 124, 84, 151, Released: true, "pm443");
    private static readonly PageEvolution _gibleToGabite = new("gible", "gabite", 25, null, null, null, null, null, null, null, null);
    private static readonly PageCostume _costume = new("pm445.cHOLIDAY_2025", "Holiday 2025", null);
    private static readonly KeeperFilterPart _maxKeepers = new(KeeperFilterKind.MaxBattle, "", 1, null, null, "maxmove1-&3-4attack");
    private static readonly PageAppearance _communityDay = new(
        AppearanceKind.Event, "garchomp", IsShadow: false, null, null, Gigantamax: false, null, null, null, "Community Day: Gible",
        "Dia Comunitário: Gible", EventKind.CommunityDay, new DateTime(2026, 11, 7, 14, 0, 0), new DateTime(2026, 11, 7, 17, 0, 0), Shiny: true);

    private static readonly LivePokemon _liveGible = new(443, "gible", "Gible", "Gible", ["dragon", "ground"], "pm443", "pm443.s", null);
    private static readonly LivePokemon _liveGarchomp = new(445, "garchomp", "Garchomp", "Garchomp", ["dragon", "ground"], "pm445", "pm445.s", null);
    private static readonly LivePokemon _liveCharmander = new(4, "charmander", "Charmander", "Charmander", ["fire"], "pm4", "pm4.s", null);
    private static readonly LiveSchedule _liveRotation = new(_now.AddHours(-8), _now.AddDays(7).AddHours(-8));
    private static readonly LiveEventReference _liveCommunityDay = new(Guid.Parse("33a31054-321a-4bd8-a15a-eb7d7ad3e18c"), "Community Day: Gible", "Dia Comunitário: Gible");
    private static readonly LiveRaidBoss _liveRaid = new(Guid.Parse("d0158b99-68e9-49aa-96d0-af09b2cba788"),
        _liveGible, RaidTier.OneStar, IsShadow: false, ShinyAvailable: true, _liveRotation, null, "gible", 635, 794);
    private static readonly RaidPageMove _raidMudShot = new("MUD_SHOT", "Mud Shot", null, "ground", MoveKind.Fast);
    private static readonly RaidPageMove _raidEarthPower = new("EARTH_POWER", "Earth Power", "Poder da Terra", "ground", MoveKind.Charged);
    private static readonly RaidPageMove _raidDig = new("DIG", "Dig", null, "ground", MoveKind.Charged);
    private static readonly RaidPageCounter _bossCounter = new(_liveGarchomp, false, false, _raidMudShot, _raidEarthPower,
        MoveAvailability.Normal, MoveAvailability.EliteTm, 17.2, 38, 42.7, 1);
    private static readonly RaidStats _raidCatchStats = new(124, 84, 151);
    private static readonly RaidCatchLevel _raidNormal = new(20, 0.5974, 588, 635);
    private static readonly RaidCatch _raidCatch = new(_liveGible, _raidCatchStats, 10, _raidNormal, new RaidCatchLevel(25, 0.667934, 735, 794));
    private static readonly RaidOwnedCopy _ownedCounter = new(_ashId, 2680, 31.5m, new RaidStats(12, 13, 14), null,
        null, false, _bossCounter with { Score = 35.2, Dps = 14.8, Seconds = 32 });
    private static readonly LiveMaxBoss _liveMax = new(Guid.Parse("f714508c-cc07-43ee-a827-5677e30f7e2f"),
        _liveCharmander, 1, IsGigantamax: false, ShinyAvailable: true, _liveRotation, null);
    private static readonly LiveEventPokemon _liveFeatured = new(_liveGible, Shiny: true);
    private static readonly LiveEventMove _liveMove = new(_liveGarchomp, "EARTH_POWER", "Earth Power", "Poder da Terra", "Evolve Gabite", "Evolui Gabite");
    private static readonly LiveEventBonus _liveBonus = new("3× catch Stardust", "3× Poeira Estelar por captura");
    private static readonly LiveResearchReward _liveReward = new(_liveGible, ShinyAvailable: true, 477);

    private static readonly LiveCalendarEvent _liveEvent = new LiveCalendarEvent(_liveCommunityDay.Id, EventKind.CommunityDay, _liveCommunityDay.NameEn, _liveCommunityDay.NamePt,
            "Evolve Gabite for Garchomp with Earth Power", "Evolui Gabite para ter Garchomp com Poder da Terra",
            new LiveSchedule(new DateTimeOffset(2026, 11, 7, 14, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 7, 17, 0, 0, TimeSpan.Zero)),
            [_liveFeatured], [_liveMove], [_liveBonus]);
    private static readonly EventCatchCp _eventCatchCp = new(_liveGible, 954, 1033);
    private static readonly EventMoveStats _eventMoveStats = new("garchomp", "EARTH_POWER", "ground", 100, 3500, -50, 90, -50, 12);
    private static readonly LiveResearchTask _eventResearch = new(Guid.Parse("39298b53-4d15-43b7-89bb-3d35dc20c7e1"),
        "Catch 15 Gible", "Apanha 15 Gible", _liveCommunityDay, [_liveReward]);

    private static readonly CollectionLeagueRating _collectionRank = new(League.Great, 4, 14.5m, 1497, "Garchomp", "Garchomp");
    private static readonly CollectionRaidRating _collectionRaid = new("ground", 59.3, null, null);
    private static readonly CollectionMove _collectionMove = new("Mud Shot", null);
    private static readonly CollectionCopy _collectionCopy = new(_ashId, 443, "gible", "Gible", "Gible", null,
        "pm443", "pm443.s", 540, 20, 0, 15, 15, Alignment.Normal, false, false, false,
        new DateOnly(2026, 10, 24), [_collectionMove], [_collectionRank], _collectionRaid);

    private static readonly Dictionary<Type, object> _examples = new()
    {
        [typeof(HealthResponse)] = new HealthResponse(
            HealthStatus.Healthy, "3cd4b0c", new Dictionary<string, HealthStatus>(StringComparer.Ordinal) { ["database"] = HealthStatus.Healthy }),
        [typeof(GoogleClientResponse)] = new GoogleClientResponse("123456789012-abc123def456.apps.googleusercontent.com"),
        [typeof(GoogleSignInRequest)] = new GoogleSignInRequest(
            "4/0AeanS0a1b2c3d4e5f6g7h8i9j0", "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk", "https://app.example/auth/callback", Languages.Portuguese),
        [typeof(RefreshRequest)] = new RefreshRequest("pX7k2Qm9vB4nR8sT1wY6zA3cF5hJ0lN2dG4eK7oU9iE"),
        [typeof(SessionResponse)] = new SessionResponse(
            "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIwZjhjMmQxZSJ9.c2lnbmF0dXJl", _now.AddMinutes(15),
            "Hq3vN8xW2bL5mK9tR4yC7fJ1dS6gZ0aE8uP3iO5nT2w", _ash),
        [typeof(MeResponse)] = _ash,
        [typeof(CollectionLeagueRating)] = _collectionRank,
        [typeof(CollectionRaidRating)] = _collectionRaid,
        [typeof(CollectionMove)] = _collectionMove,
        [typeof(CollectionCopy)] = _collectionCopy,
        [typeof(CollectionListResponse)] = new CollectionListResponse(1, 1, 1, CollectionListEndpoints.PageSize, [_collectionCopy]),
        [typeof(CollectionChangeCopy)] = new CollectionChangeCopy("gible", "Gible", "Gible", "Gible", "Gible",
            540, 20, [12, 13, 14], "MUD_SHOT", ["DIG"]),
        [typeof(CollectionChangeResponse)] = new CollectionChangeResponse(_ashId, ChangeKind.New, [], null,
            new CollectionChangeCopy("gible", "Gible", "Gible", "Gible", "Gible", 540, 20, [12, 13, 14], "MUD_SHOT", ["DIG"])),
        [typeof(ImportRowResponse)] = new ImportRowResponse(2, "Gible", "Unknown costume", 540, "UnknownForm"),
        [typeof(ImportReportResponse)] = new ImportReportResponse(_ashId, ImportStatus.Done, _now, 2, 1, 1, null,
            [new ImportRowResponse(2, "Gible", "Unknown costume", 540, "UnknownForm")]),
        [typeof(LanguageRequest)] = new LanguageRequest(Languages.Portuguese),
        [typeof(AdminUserResponse)] = new AdminUserResponse(
            _ashId, "Ash_PT", "ash.pt@example.com", "https://lh3.googleusercontent.com/a/ash-pt", EffectiveRole.Admin, _now.AddHours(-2)),
        [typeof(SetRoleRequest)] = new SetRoleRequest(UserRole.Admin),
        [typeof(RunImportRequest)] = new RunImportRequest(PublishMissing: false),
        [typeof(RunImportResponse)] = new RunImportResponse("job-import-prod-k3x9q2m", PublishMissing: false, _now),
        [typeof(AiBudgetStatus)] = new AiBudgetStatus(5m, 0.46m, 0.10m, new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            SimpleRequestsPaused: false, StandardRequestsPaused: false, ProviderConfigured: true),
        [typeof(FreshnessResponse)] = new FreshnessResponse(_gameDataUpToDate, _liveDataOutOfDate),
        [typeof(DataFreshness)] = _liveDataOutOfDate,
        [typeof(PokedexResponse)] = new PokedexResponse([_charizard], [_blastBurn, new PokedexMove("FIRE_SPIN", "Fire Spin", "Chama Furacão", "fire", MoveKind.Fast)]),
        [typeof(PokedexSpecies)] = _charizard,
        [typeof(PokedexForm)] = _megaCharizardY,
        [typeof(PokedexMove)] = _blastBurn,
        [typeof(PokemonPageResponse)] = new PokemonPageResponse(
            445, "Garchomp", "Garchomp", 4, SpeciesCategory.None, "FAMILY_GIBLE", [_garchomp], [_gibleGreatBox],
            [_gibleGreatSearch], [_dragonTailMove],
            [_gible], [_gibleToGabite], [_costume], [_communityDay], [0.094, 0.1351374318, 0.16639787]),
        [typeof(PageForm)] = _garchomp,
        [typeof(LevelCpRow)] = _garchompL40,
        [typeof(PageFormMove)] = _dragonTail,
        [typeof(TypeMultiplier)] = _ice,
        [typeof(PagePvpRanking)] = _garchompMaster,
        [typeof(MoveUses)] = _dragonTailUses,
        [typeof(PageBestIvs)] = _garchompGreat,
        [typeof(PageKeeperBox)] = _gibleGreatBox,
        [typeof(PageFamilySearch)] = _gibleGreatSearch,
        [typeof(PageRaidRank)] = _groundRank,
        [typeof(PageRaidMoveset)] = _mudShotEarthPower,
        [typeof(PageMove)] = _dragonTailMove,
        [typeof(MoveLearner)] = new MoveLearner(445, "garchomp", "Garchomp", null, ["dragon", "ground"], 261, "pm445", MoveAvailability.Normal, true, false),
        [typeof(MoveEvent)] = new MoveEvent(Guid.Parse("4e04dbf4-d498-42af-bc61-57ed3b864567"), "garchomp",
            "Community Day: Gible", null, "Garchomp", null, "Evolve Gabite before 22:00", null, new DateTime(2026, 11, 7, 14, 0, 0), new DateTime(2026, 11, 7, 17, 0, 0), null),
        [typeof(MovePageResponse)] = new MovePageResponse(_dragonTailMove, [], []),
        [typeof(MovesResponse)] = new MovesResponse([_dragonTailMove]),
        [typeof(KeeperFiltersResponse)] = new KeeperFiltersResponse([_maxKeepers]),
        [typeof(KeeperFilterPart)] = _maxKeepers,
        [typeof(SaveFilterRequest)] = new SaveFilterRequest("Gible family", "+gible&!shiny"),
        [typeof(NameFilterRequest)] = new NameFilterRequest("Gible for Community Day"),
        [typeof(SavedFilterResponse)] = new SavedFilterResponse(
            Guid.Parse("956739dc-3460-4abe-9639-366c53cf141e"), "Gible family", "+gible&!shiny", _now, _now),
        [typeof(FilterBuilderRequest)] = new FilterBuilderRequest("443&age0&3-4attack&!shiny"),
        [typeof(BuilderSearch.SearchCheckResult)] = new BuilderSearch.SearchCheckResult(BuilderSearch.SearchCheckStatus.Valid, ["443&age0&3-4attack&!shiny"]),
        [typeof(FamilyMember)] = _gible,
        [typeof(PageEvolution)] = _gibleToGabite,
        [typeof(PageCostume)] = _costume,
        [typeof(PageAppearance)] = _communityDay,
        [typeof(LivePokemon)] = _liveGible,
        [typeof(LiveSchedule)] = _liveRotation,
        [typeof(LiveEventReference)] = _liveCommunityDay,
        [typeof(RaidRotations)] = new RaidRotations([_liveRaid], []),
        [typeof(LiveRaidBoss)] = _liveRaid,
        [typeof(RaidBossPage)] = new RaidBossPage(_liveRaid.Id, _liveGible, RaidTier.OneStar, false, true,
            _liveRotation, null, [_raidMudShot, _raidDig], [_bossCounter], _raidCatch),
        [typeof(RaidCatch)] = _raidCatch,
        [typeof(RaidStats)] = _raidCatchStats,
        [typeof(RaidCatchLevel)] = _raidNormal,
        [typeof(RaidPageMove)] = _raidEarthPower,
        [typeof(RaidPageCounter)] = _bossCounter,
        [typeof(RaidOwnedCopy)] = _ownedCounter,
        [typeof(RaidOwnedCounters)] = new RaidOwnedCounters(1, [_ownedCounter]),
        [typeof(MaxBattleRotations)] = new MaxBattleRotations([_liveMax], []),
        [typeof(LiveMaxBoss)] = _liveMax,
        [typeof(LiveCalendarEvent)] = _liveEvent,
        [typeof(EventDetails)] = new EventDetails(_liveEvent, [_eventCatchCp], [_eventMoveStats], [_eventResearch]),
        [typeof(EventCatchCp)] = _eventCatchCp,
        [typeof(EventMoveStats)] = _eventMoveStats,
        [typeof(EventCopy)] = new EventCopy(Guid.Parse("a05851a0-75b2-45cf-b2c9-222febcc32ce"),
            _liveGible, null, 559, 0, 15, 14, EventAdvice.Evolve, _liveGarchomp, true),
        [typeof(LiveEventPokemon)] = _liveFeatured,
        [typeof(LiveEventMove)] = _liveMove,
        [typeof(LiveEventBonus)] = _liveBonus,
        [typeof(LiveEgg)] = new LiveEgg(EggKind.TenKm, _liveGible, ShinyAvailable: true, 2, null, 635),
        [typeof(LiveResearchTask)] = new LiveResearchTask(Guid.Parse("7cb920d3-822c-4a88-8de9-408a1108db03"),
            "Win 3 raids", "Vence 3 reides", null, [_liveReward]),
        [typeof(LiveResearchReward)] = _liveReward,
        [typeof(ClientErrorRequest)] = new ClientErrorRequest(
            "7f3a2c91", ClientErrorKind.Screen, "Cannot read properties of undefined (reading 'cp')",
            "TypeError: Cannot read properties of undefined (reading 'cp')\n    at RaidCounters (assets/index-3cd4b0c.js:1:23456)",
            "/battle/raids/mewtwo", "3cd4b0c"),
        [typeof(ProblemDetails)] = Problem("rfc9110#section-15.5.1", "Bad Request", 400, "The language must be one of: en, pt-PT."),
    };

    /// <summary>What the API answers for each error status (title and type as ASP.NET Core writes them).</summary>
    private static readonly Dictionary<int, ProblemDetails> _problems = new()
    {
        [StatusCodes.Status400BadRequest] = Problem("rfc9110#section-15.5.1", "Bad Request", 400, "What was wrong with the request, written for people."),
        [StatusCodes.Status401Unauthorized] = Problem("rfc9110#section-15.5.2", "Unauthorized", 401, null),
        [StatusCodes.Status403Forbidden] = Problem("rfc9110#section-15.5.4", "Forbidden", 403, null),
        [StatusCodes.Status404NotFound] = Problem("rfc9110#section-15.5.5", "Not Found", 404, null),
        [StatusCodes.Status409Conflict] = Problem("rfc9110#section-15.5.10", "Conflict", 409, "A daily import is already running (started 2 minutes ago)."),
        [StatusCodes.Status429TooManyRequests] = Problem("rfc6585#section-4", "Too Many Requests", 429, null),
        [StatusCodes.Status502BadGateway] = Problem("rfc9110#section-15.6.3", "Bad Gateway", 502, "Couldn't start the job: Azure answered 500 Internal Server Error."),
        [StatusCodes.Status503ServiceUnavailable] = Problem("rfc9110#section-15.6.4", "Service Unavailable", 503, "Sign-in isn't set up on this server yet."),
    };

    private static ProblemDetails Problem(string section, string title, int status, string? detail) =>
        new() { Type = "https://tools.ietf.org/html/" + section, Title = title, Status = status, Detail = detail };

    /// <summary>The example error for this status, or null for a status without one.</summary>
    public static ProblemDetails? ForProblem(int status) => _problems.GetValueOrDefault(status);

    /// <summary>The example for this type, or null when it has none (simple values, enums, collections).</summary>
    public static object? For(Type type) => _examples.GetValueOrDefault(type);

    /// <summary>Every type that has an example.</summary>
    public static IEnumerable<Type> Types => _examples.Keys;
}
