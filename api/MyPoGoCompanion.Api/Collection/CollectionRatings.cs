using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Rankings;
using MyPoGoCompanion.Data.Users;
using MyPoGoCompanion.Engine;
using MyPoGoCompanion.Engine.Pvp;
using MyPoGoCompanion.Engine.Raids;

namespace MyPoGoCompanion.Api.Collection;

internal sealed class CollectionRatings(
    CpMultipliers multipliers, IReadOnlyDictionary<string, Form> forms,
    ILookup<string, Evolution> evolutions, ILookup<string, Form> megas,
    IReadOnlyDictionary<string, double> benchmarks)
{
    private const int MaxLeagueTables = 96;

    private static readonly (League League, int Cap)[] _leagues =
        [(League.Great, Leagues.Great), (League.Ultra, Leagues.Ultra), (League.Master, Leagues.Master)];

    private readonly Dictionary<(string Form, int Cap), LeagueStats> _tables = [];
    private readonly Dictionary<(string Form, string? Gender), Form[]> _finals = [];
    private readonly Dictionary<(string Form, string? Gender, Ivs Ivs), CollectionLeagueRating[]> _leagueRatings = [];

    internal CollectionLeagueRating[] LeaguesFor(CollectionPokemon copy)
    {
        var ivs = new Ivs(copy.AttackIv, copy.DefenseIv, copy.StaminaIv);
        var key = (copy.FormId, copy.Gender, ivs);
        if (_leagueRatings.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var finalKey = (copy.FormId, copy.Gender);
        if (!_finals.TryGetValue(finalKey, out var finals))
        {
            finals = Finals(copy.Form, copy.Gender);
            _finals.Add(finalKey, finals);
        }

        var ratings = new List<CollectionLeagueRating>();
        foreach (var (league, cap) in _leagues)
        {
            var best = finals.Select(form => (Form: form, Stats: LeagueTable(form, cap)))
                .Select(entry => (entry.Form, entry.Stats, Share: entry.Stats.ShareOfBest(ivs)))
                .Where(entry => entry.Share >= KeeperBoxes.KeepShare && entry.Stats[ivs].Cp <= cap)
                .OrderByDescending(entry => entry.Share)
                .ThenBy(entry => entry.Stats.RankOf(ivs))
                .ThenBy(entry => entry.Form.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (best.Form is { } form)
            {
                var spread = best.Stats[ivs];
                ratings.Add(new(league, best.Stats.RankOf(ivs), spread.Level, spread.Cp, form.NameEn, form.NamePt));
            }
        }

        return _leagueRatings[key] = [.. ratings];
    }

    private LeagueStats LeagueTable(Form form, int cap)
    {
        var key = (form.Id, cap);
        if (!_tables.TryGetValue(key, out var stats))
        {
            // Rank sorting may visit many species in one request. Keep only a bounded set of spread tables.
            if (_tables.Count >= MaxLeagueTables)
            {
                _tables.Clear();
            }

            stats = LeagueStats.Calculate(Stats(form), cap, multipliers, Math.Min(multipliers.MaxLevel, Leagues.MaxLevel));
            _tables.Add(key, stats);
        }

        return stats;
    }

    private Form[] Finals(Form root, string? gender)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<Form>();
        var finals = new List<Form>();
        pending.Push(root);
        while (pending.TryPop(out var form))
        {
            if (!visited.Add(form.Id))
            {
                continue;
            }

            var next = evolutions[form.Id]
                .Where(step => step.Gender == null || gender == null || step.Gender == gender)
                .Select(step => forms.GetValueOrDefault(step.ToFormId))
                .OfType<Form>().Where(candidate => candidate.Released && !Temporary(candidate)
                    && !PokemonEntry.BattleOnly.Contains(candidate.Id))
                .ToArray();
            if (next.Length == 0)
            {
                finals.Add(form);
            }

            foreach (var evolution in next)
            {
                pending.Push(evolution);
            }
        }

        return finals.Count > 0 ? [.. finals] : [root];
    }

    internal CollectionRaidRating? RaidFor(CollectionPokemon copy)
    {
        if (copy.Level < 1 || copy.Level > multipliers.MaxLevel || copy.Level * 2 != decimal.Truncate(copy.Level * 2)
            || copy.FastMove is not { Kind: MoveKind.Fast, RaidDurationMs: > 0, RaidEnergyDelta: > 0 } fast
            || !benchmarks.TryGetValue(fast.TypeId, out var benchmark) || benchmark <= 0)
        {
            return null;
        }

        var charged = new[] { copy.ChargedMove1, copy.ChargedMove2 }.OfType<Move>()
            .Where(move => move.Kind == MoveKind.Charged && move.TypeId == fast.TypeId
                && move.RaidDurationMs > 0 && move.RaidEnergyDelta < 0).ToArray();
        var ready = copy.MegaReady && copy.Alignment != Alignment.Shadow ? megas[copy.FormId].ToArray() : [];
        var attackers = ready.Length > 0 ? ready : [copy.Form];
        var cpm = multipliers.At(copy.Level);
        CollectionRaidRating? best = null;
        var fastMove = RaidMoveOf(fast);
        foreach (var form in attackers)
        {
            var shadow = copy.Alignment == Alignment.Shadow;
            var attacker = new PokemonEntry
            {
                Id = form.Id,
                Dex = form.Dex,
                Name = form.NameEn,
                Types = form.Type2Id is { } second ? [form.Type1Id, second] : [form.Type1Id],
                Stats = Stats(form),
                IsMega = Temporary(form),
                IsShadow = shadow,
            };
            var stats = new BattleStats(
                (form.Attack + copy.AttackIv) * cpm * (shadow ? RaidFormula.ShadowAttack : 1),
                (form.Defense + copy.DefenseIv) * cpm * (shadow ? RaidFormula.ShadowDefense : 1),
                (int)Math.Floor((form.Stamina + copy.StaminaIv) * cpm));
            foreach (var move in charged)
            {
                var percent = RaidFormula.Neutral(attacker, stats, fastMove, RaidMoveOf(move)).Score / benchmark * 100;
                if (double.IsFinite(percent) && percent > 0 && (best is null || percent > best.Percent))
                {
                    best = new(fast.TypeId, percent, attacker.IsMega ? form.NameEn : null, attacker.IsMega ? form.NamePt : null);
                }
            }
        }

        return best is null ? null : best with { Percent = Math.Round(best.Percent, 1) };
    }

    internal static bool Temporary(Form form) => form.Kind is FormKind.Mega or FormKind.Primal;

    private static BaseStats Stats(Form form) => new(form.Attack, form.Defense, form.Stamina);

    private static RaidMove RaidMoveOf(Move move) => RaidMove.FromMilliseconds(
        move.Id, move.TypeId, move.RaidPower, move.RaidDurationMs, move.RaidDamageWindowStartMs, move.RaidEnergyDelta);
}
