using System.Data;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.LiveData;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.LiveData;
using MyPoGoCompanion.Data.Users;
using MyPoGoCompanion.Engine;
using MyPoGoCompanion.Engine.Raids;

namespace MyPoGoCompanion.Api.Raids;

public sealed record RaidPageMove(string Id, string NameEn, string? NamePt, string Type, MoveKind Kind);
public sealed record RaidPageCounter(
    LivePokemon Pokemon, bool IsShadow, bool IsMega, RaidPageMove Fast, RaidPageMove Charged,
    MoveAvailability FastAvailability, MoveAvailability ChargedAvailability,
    double Dps, double Seconds, double Score, double ShareOfBest);
public sealed record RaidStats(int Attack, int Defense, int Stamina);
public sealed record RaidOwnedCopy(
    Guid Id, int Cp, decimal Level, RaidStats Ivs, string? Nickname, string? CostumeSprite, bool IsShiny, RaidPageCounter Counter);
public sealed record RaidOwnedCounters(int TotalCopies, IReadOnlyList<RaidOwnedCopy> Counters);
public sealed record RaidCatchLevel(int Level, double Multiplier, int? MinimumCp, int PerfectCp);
/// <param name="Pokemon">The encounter form, which can differ from the boss fought.</param>
/// <param name="Stats">The encounter form's base stats.</param>
/// <param name="IvFloor">Verified minimum for each encounter IV, or null when the floor is unknown.</param>
/// <param name="Normal">The unboosted encounter's CP reference.</param>
/// <param name="Boosted">The weather-boosted encounter's CP reference.</param>
public sealed record RaidCatch(LivePokemon Pokemon, RaidStats Stats, int? IvFloor, RaidCatchLevel Normal, RaidCatchLevel Boosted);
/// <param name="Id">The selected rotation's ID.</param>
/// <param name="Pokemon">The fought form.</param>
/// <param name="Tier">The selected rotation's tier.</param>
/// <param name="IsShadow">Whether the boss is Shadow.</param>
/// <param name="ShinyAvailable">Whether a shiny encounter is available.</param>
/// <param name="Schedule">The rotation's schedule in the player's time zone.</param>
/// <param name="Event">The rotation's associated event, if available.</param>
/// <param name="EstimatedMoves">Regular catalogue moves with raid stats, used to estimate the matchup.</param>
/// <param name="Counters">Best counters against the estimated or selected moves.</param>
/// <param name="Catch">Encounter form and CP information, when available.</param>
public sealed record RaidBossPage(
    Guid Id, LivePokemon Pokemon, RaidTier Tier, bool IsShadow, bool ShinyAvailable,
    LiveSchedule Schedule, LiveEventReference? Event, IReadOnlyList<RaidPageMove> EstimatedMoves,
    IReadOnlyList<RaidPageCounter> Counters, RaidCatch? Catch);

internal static class RaidBossPageEndpoints
{
    private const string ShadowSuffix = "_shadow";
    private const int StandardRaidIvFloor = 10;

    public static void MapRaidBossPageEndpoints(this IEndpointRouteBuilder app)
    {
        var raids = app.MapGroup("/raids/bosses/{boss}").WithTags("Raids");
        raids.MapGet("", GetPageAsync).WithName("GetRaidBossPage")
            .WithSummary("Fought form, estimated boss moves, best counters and catch form for one rotation.")
            .Produces<RaidBossPage>().ProducesProblem(400).ProducesProblem(404);
        raids.MapGet("/owned", GetOwnedAsync).WithName("GetOwnedRaidCounters")
            .WithSummary("Rank the signed-in player's saved Pokémon against this raid boss.")
            .RequireAuthorization()
            .Produces<RaidOwnedCounters>().ProducesProblem(400).ProducesProblem(401).ProducesProblem(404);
    }

    private static async Task<IResult> GetPageAsync(
        string boss, Guid? rotation, string? timeZone, string? fast, string? charged,
        AppDbContext db, TimeProvider time, CancellationToken token)
    {
        var (data, error) = await FindMatchupAsync(db, time, boss, rotation, timeZone, fast, charged, token);
        if (data is null)
        {
            return error!;
        }

        IReadOnlyList<Counter> ranked = [];
        if (data.CanRank && data.Multipliers is { MaxLevel: >= RaidFormula.Level } multipliers)
        {
            var entries = data.Forms.Values.Where(form => form.Released).SelectMany(form =>
                form.ShadowReleased && !IsMega(form) ? new[] { data.Entry(form), data.Entry(form, shadow: true) } : [data.Entry(form)]);
            var engine = new BossCounters(entries, data.MoveBook, multipliers);
            ranked = BossCounters.WithOneMega(engine.Rank(data.Setup, fast, charged));
        }

        var fought = data.Rotation;
        var catchId = LiveDataEndpoints.CatchFormId(fought.Form);
        var caught = catchId is null ? null : data.Forms.GetValueOrDefault(catchId);
        return Results.Ok(new RaidBossPage(fought.Id, LiveDataEndpoints.Pokemon(fought.Form), fought.Tier,
            fought.IsShadow, fought.ShinyAvailable, data.Schedule, LiveDataEndpoints.EventReference(fought.Event),
            [.. data.EstimatedMoves.Select(DescribeMove)], [.. ranked.Select(data.Describe)], Catch(caught, fought.IsShadow, data.Multipliers)));
    }

    private static async Task<IResult> GetOwnedAsync(
        string boss, Guid? rotation, string? timeZone, string? fast, string? charged,
        ClaimsPrincipal user, HttpContext context, AppDbContext db, TimeProvider time, CancellationToken token)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var (data, error) = await FindMatchupAsync(db, time, boss, rotation, timeZone, fast, charged, token);
        if (data is null)
        {
            return error!;
        }

        var userId = AccessTokens.UserId(user);
        var copies = await db.CollectionPokemon.AsNoTracking().Where(copy => copy.UserId == userId)
            .OrderBy(copy => copy.Id).ToListAsync(token);
        if (!data.CanRank || data.Multipliers is null || copies.Count == 0)
        {
            return Results.Ok(new RaidOwnedCounters(copies.Count, []));
        }

        var megas = data.Forms.Values.Where(form => IsMega(form) && form.Released && form.BaseFormId != null)
            .ToLookup(form => form.BaseFormId!, StringComparer.Ordinal);
        var engine = new BossCounters([], data.MoveBook, data.Multipliers);
        var byId = copies.ToDictionary(copy => copy.Id);
        var ranked = engine.RankOwned(data.Setup, copies.SelectMany(copy => OwnedEntries(data, copy, megas)), fast, charged);
        return Results.Ok(new RaidOwnedCounters(copies.Count, [.. ranked.Select(row =>
        {
            var copy = byId[row.CopyId];
            return new RaidOwnedCopy(copy.Id, copy.Cp, copy.Level, new RaidStats(copy.AttackIv, copy.DefenseIv, copy.StaminaIv), copy.Nickname, copy.CostumeSprite,
                copy.IsShiny, data.Describe(row.Counter));
        })]));
    }

    private static IEnumerable<OwnedAttacker> OwnedEntries(RaidMatchup data, CollectionPokemon copy, ILookup<string, Form> megas)
    {
        if (!data.Forms.TryGetValue(copy.FormId, out var form) || copy.FastMoveId is null ||
            copy.ChargedMove1Id is null && copy.ChargedMove2Id is null || PokemonEntry.BattleOnly.Contains(form.Id))
        {
            yield break;
        }

        var shadow = copy.Alignment == Alignment.Shadow;
        var ivs = IvsOf(copy);
        var moves = new[] { copy.ChargedMove1Id, copy.ChargedMove2Id }.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        PokemonEntry Equipped(Form attacker) => data.Entry(attacker, shadow) with
        {
            FastMoves = [copy.FastMoveId],
            ChargedMoves = moves,
        };

        yield return new OwnedAttacker(copy.Id, Equipped(form), copy.Level, ivs);
        if (copy.MegaReady && !shadow)
        {
            foreach (var mega in megas[form.BaseFormId ?? form.Id])
            {
                yield return new OwnedAttacker(copy.Id, Equipped(mega), copy.Level, ivs);
            }
        }
    }

    private static async Task<(RaidMatchup? Data, IResult? Error)> FindMatchupAsync(
        AppDbContext db, TimeProvider time, string boss, Guid? rotation, string? timeZone,
        string? fast, string? charged, CancellationToken token)
    {
        if (!LiveDataEndpoints.TryGetClock(timeZone, out var clock))
        {
            return (null, Results.Problem("Pass a valid time zone.", statusCode: 400));
        }

        // A daily publication can replace forms, moves and CP multipliers together. Read one version throughout.
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var shadow = boss.EndsWith(ShadowSuffix, StringComparison.Ordinal);
        var formId = shadow ? boss[..^ShadowSuffix.Length] : boss;
        var rotations = await db.RaidBosses.AsNoTracking().Include(row => row.Event)
            .Where(row => row.RemovedAt == null && row.FormId == formId && row.IsShadow == shadow
                && (rotation == null || row.Id == rotation)).ToListAsync(token);
        var now = time.GetUtcNow();
        var selected = rotations.Select(row => (Row: row, Schedule: clock.Resolve(row)))
            .Where(row => row.Schedule is not null)
            .OrderBy(row => LiveScheduleClock.IsCurrent(row.Schedule!, now) ? 0 : row.Schedule!.StartsAt > now ? 1 : 2)
            .ThenBy(row => row.Schedule!.StartsAt > now ? row.Schedule.StartsAt.UtcTicks : -row.Schedule.StartsAt.UtcTicks)
            .ThenByDescending(row => row.Row.FetchedAt).ThenBy(row => row.Row.Id).FirstOrDefault();
        if (selected.Row is not { } raid || selected.Schedule is not { } schedule)
        {
            return (null, Results.Problem("This raid boss is unavailable.", statusCode: 404));
        }

        var forms = await db.Forms.AsNoTracking().Include(form => form.Species)
            .OrderBy(form => form.Id).ToDictionaryAsync(form => form.Id, token);
        raid.Form = forms[formId];
        var pools = (await db.FormMoves.AsNoTracking().OrderBy(move => move.MoveId).ToListAsync(token))
            .ToLookup(move => move.FormId, StringComparer.Ordinal);
        var moves = await db.Moves.AsNoTracking().ToDictionaryAsync(move => move.Id, token);
        var levels = await db.CpMultipliers.AsNoTracking().OrderBy(row => row.Level).ToListAsync(token);
        await snapshot.CommitAsync(token);
        var multipliers = levels.Count > 0 && levels.Select((row, i) => row.Level == CpMultipliers.LevelAt(i)).All(valid => valid)
            ? new CpMultipliers(levels.Select(row => row.Value)) : null;
        var data = new RaidMatchup(raid, schedule, forms, pools, moves, multipliers);

        if (fast is not null && !data.Setup.FastMoves.Any(move => move.Id == fast) ||
            charged is not null && !data.Setup.ChargedMoves.Any(move => move.Id == charged))
        {
            return (null, Results.Problem("Pick a fast or charged move from the estimated boss moves.", statusCode: 400));
        }

        return (data, null);
    }

    private static RaidCatch? Catch(Form? caught, bool shadow, CpMultipliers? multipliers)
    {
        if (caught is null || multipliers is not { MaxLevel: >= 25 })
        {
            return null;
        }

        var stats = Stats(caught);
        int? floor = shadow ? null : StandardRaidIvFloor;
        RaidCatchLevel At(int level)
        {
            var cpm = multipliers.At(level);
            int? minimumCp = floor is int iv ? Cp.Of(stats, new Ivs(iv, iv, iv), cpm) : null;
            return new(level, cpm, minimumCp, Cp.Of(stats, Ivs.Perfect, cpm));
        }

        return new RaidCatch(LiveDataEndpoints.Pokemon(caught), new RaidStats(stats.Attack, stats.Defense, stats.Stamina), floor, At(20), At(25));
    }

    private static bool IsMega(Form form) => form.Kind is FormKind.Mega or FormKind.Primal;
    private static BaseStats Stats(Form form) => new(form.Attack, form.Defense, form.Stamina);
    private static Ivs IvsOf(CollectionPokemon copy) => new(copy.AttackIv, copy.DefenseIv, copy.StaminaIv);

    private static bool IsRaidMove(Move move) => move.RaidDurationMs > 0
        && (move.Kind == MoveKind.Fast || move.RaidEnergyDelta < 0);
    private static RaidMove ToRaidMove(Move move) => RaidMove.FromMilliseconds(
        move.Id, move.TypeId, move.RaidPower, move.RaidDurationMs, move.RaidDamageWindowStartMs, move.RaidEnergyDelta);
    private static RaidPageMove DescribeMove(Move move) => new(move.Id, move.NameEn, move.NamePt, move.TypeId, move.Kind);

    private sealed class RaidMatchup
    {
        private readonly ILookup<string, FormMove> _pools;
        private readonly IReadOnlyDictionary<string, Move> _moves;

        public RaidMatchup(RaidBoss rotation, LiveSchedule schedule, IReadOnlyDictionary<string, Form> forms,
            ILookup<string, FormMove> pools, IReadOnlyDictionary<string, Move> moves, CpMultipliers? multipliers)
        {
            Rotation = rotation;
            Schedule = schedule;
            Forms = forms;
            _pools = pools;
            _moves = moves;
            Multipliers = multipliers;
            MoveBook = new RaidMoveBook(moves.Values.Where(IsRaidMove)
                .Select(move => (move.Id, move.Kind == MoveKind.Fast, ToRaidMove(move))));

            // Rotation data has no boss moveset. The regular catalogue is an estimate and excludes special rewards.
            EstimatedMoves = [.. pools[rotation.FormId]
                .Where(entry => entry.Availability == MoveAvailability.Normal)
                .Select(entry => moves[entry.MoveId])
                .Where(move => IsRaidMove(move) && !RaidRanker.ExcludedMoves.Contains(move.Id))];
            var tier = rotation.Tier switch
            {
                RaidTier.OneStar => BossTier.OneStar,
                RaidTier.ThreeStar => BossTier.ThreeStar,
                RaidTier.FiveStar => BossTier.FiveStar,
                RaidTier.Mega => BossTier.Mega,
                RaidTier.LegendaryMega => BossTier.LegendaryMega,
                RaidTier.Elite => BossTier.Elite,
                _ => throw new InvalidOperationException("Unknown raid tier."),
            };
            Setup = new RaidBossSetup(Entry(rotation.Form, rotation.IsShadow), tier,
                [.. EstimatedMoves.Where(move => move.Kind == MoveKind.Fast).Select(ToRaidMove)],
                [.. EstimatedMoves.Where(move => move.Kind == MoveKind.Charged).Select(ToRaidMove)]);
        }

        public RaidBoss Rotation { get; }
        public LiveSchedule Schedule { get; }
        public IReadOnlyDictionary<string, Form> Forms { get; }
        public CpMultipliers? Multipliers { get; }
        public RaidMoveBook MoveBook { get; }
        public RaidBossSetup Setup { get; }
        public Move[] EstimatedMoves { get; }
        public bool CanRank => Setup.FastMoves.Count > 0 && Setup.ChargedMoves.Count > 0;

        public PokemonEntry Entry(Form form, bool shadow = false)
        {
            var pool = _pools[form.Id];
            return new PokemonEntry
            {
                Id = shadow ? form.Id + ShadowSuffix : form.Id,
                Dex = form.Dex,
                Name = form.NameEn,
                Types = form.Type2Id is { } second ? [form.Type1Id, second] : [form.Type1Id],
                Stats = Stats(form),
                IsMega = IsMega(form),
                IsShadow = shadow,
                Released = form.Released,
                FastMoves = [.. pool.Where(move => _moves[move.MoveId].Kind == MoveKind.Fast).Select(move => move.MoveId)],
                ChargedMoves = [.. pool.Where(move => _moves[move.MoveId].Kind == MoveKind.Charged).Select(move => move.MoveId)],
                EliteMoves = [.. pool.Where(move => move.Availability != MoveAvailability.Normal).Select(move => move.MoveId)],
            };
        }

        public RaidPageCounter Describe(Counter counter)
        {
            var form = Forms[counter.Pokemon.FormId];
            MoveAvailability Availability(string id) => _pools[form.Id].FirstOrDefault(move => move.MoveId == id)?.Availability
                ?? (form.BaseFormId is { } baseId ? _pools[baseId].FirstOrDefault(move => move.MoveId == id)?.Availability : null)
                ?? MoveAvailability.Normal;
            return new RaidPageCounter(LiveDataEndpoints.Pokemon(form), counter.Pokemon.IsShadow, counter.Pokemon.IsMega,
                DescribeMove(_moves[counter.FastMoveId]), DescribeMove(_moves[counter.ChargedMoveId]), Availability(counter.FastMoveId),
                Availability(counter.ChargedMoveId), counter.Dps, counter.Seconds, counter.Score, counter.ShareOfBest);
        }
    }
}
