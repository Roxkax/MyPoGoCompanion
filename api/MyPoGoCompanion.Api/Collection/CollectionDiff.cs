using System.Text.Json;
using System.Text.Json.Serialization;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

public sealed record CollectionCopySnapshot(
    string FormId, string? CostumeSprite, Alignment Alignment, string? Nickname, int Cp, int AttackIv, int DefenseIv,
    int StaminaIv, decimal Level, string? FastMoveId, string? ChargedMove1Id, string? ChargedMove2Id,
    bool IsShiny, bool IsLucky, bool IsFavourite, string? Gender, DateOnly? CaughtOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool MegaReady = false)
{
    internal static CollectionCopySnapshot From(CollectionPokemon copy) =>
        new(copy.FormId, copy.CostumeSprite, copy.Alignment, copy.Nickname, copy.Cp, copy.AttackIv, copy.DefenseIv,
            copy.StaminaIv, copy.Level, copy.FastMoveId, copy.ChargedMove1Id, copy.ChargedMove2Id,
            copy.IsShiny, copy.IsLucky, copy.IsFavourite, copy.Gender, copy.CaughtOn, copy.MegaReady);
}

internal sealed record CopyComparison(CollectionPokemon? Before, CollectionPokemon? After, string[] What)
{
    internal ChangeKind? Kind => Before is null ? ChangeKind.New
        : After is null ? ChangeKind.Gone : What.Length > 0 ? ChangeKind.Changed : null;
}

internal static class CollectionDiff
{
    internal static IReadOnlyList<CopyComparison> Compare(
        IReadOnlyList<CollectionPokemon> current, IReadOnlyList<CollectionPokemon> incoming,
        IReadOnlyDictionary<string, string> families, IEnumerable<Evolution> evolutions)
    {
        var oldCopies = current.ToLookup(CollectionCopySnapshot.From);
        var newCopies = incoming.ToLookup(CollectionCopySnapshot.From);
        var result = new List<CopyComparison>();
        var unmatchedOld = new List<CollectionPokemon>();
        var unmatchedNew = new List<CollectionPokemon>();

        // Pair exact values one-for-one first. An intentionally identical copy still occupies its own row.
        foreach (var values in oldCopies.Select(group => group.Key).Union(newCopies.Select(group => group.Key)))
        {
            var before = oldCopies[values].OrderBy(copy => copy.Id).ToArray();
            var after = newCopies[values].ToArray();
            var shared = Math.Min(before.Length, after.Length);
            for (var index = 0; index < shared; index++)
            {
                result.Add(new(before[index], after[index], []));
            }

            unmatchedOld.AddRange(before.Skip(shared));
            unmatchedNew.AddRange(after.Skip(shared));
        }

        (string Family, DateOnly? Date, int Attack, int Defense, int Stamina) Identity(CollectionPokemon copy) =>
            (families[copy.FormId], copy.CaughtOn, copy.AttackIv, copy.DefenseIv, copy.StaminaIv);

        var totalOld = current.ToLookup(Identity);
        var totalNew = incoming.ToLookup(Identity);
        var oldByIdentity = unmatchedOld.ToLookup(Identity);
        var newByIdentity = unmatchedNew.ToLookup(Identity);
        var paths = evolutions.ToLookup(step => step.FromFormId, step => step.ToFormId);
        foreach (var identity in oldByIdentity.Select(group => group.Key).Union(newByIdentity.Select(group => group.Key)))
        {
            var before = oldByIdentity[identity].ToArray();
            var after = newByIdentity[identity].ToArray();
            if (identity.Date is not null && totalOld[identity].Count() == 1 && totalNew[identity].Count() == 1
                && before is [var oldCopy] && after is [var newCopy]
                && (oldCopy.FormId == newCopy.FormId || CanEvolve(oldCopy.FormId, newCopy.FormId, paths)))
            {
                result.Add(new(oldCopy, newCopy, Describe(oldCopy, newCopy)));
            }
            else
            {
                // A missing date or multiple candidates cannot establish which copy changed.
                result.AddRange(before.Select(copy => new CopyComparison(copy, null, [])));
                result.AddRange(after.Select(copy => new CopyComparison(null, copy, [])));
            }
        }

        return result;
    }

    private static bool CanEvolve(string from, string to, ILookup<string, string> paths)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(from);
        while (pending.TryPop(out var form))
        {
            if (form == to)
            {
                return true;
            }

            if (visited.Add(form))
            {
                foreach (var next in paths[form])
                {
                    pending.Push(next);
                }
            }
        }

        return false;
    }

    private static string[] Describe(CollectionPokemon before, CollectionPokemon after)
    {
        var what = new List<string>();
        if (before.FormId != after.FormId)
        {
            what.Add("evolved");
        }

        if (after.Level > before.Level)
        {
            what.Add("powered-up");
        }

        if (before.FastMoveId != after.FastMoveId || before.ChargedMove1Id != after.ChargedMove1Id
            || before.ChargedMove2Id != after.ChargedMove2Id)
        {
            what.Add("new-moves");
        }

        return what.Count == 0 ? ["details-changed"] : [.. what];
    }

    internal static string Fingerprint(IReadOnlyList<CopyComparison> plan) => ImportRecovery.Fingerprint(
        JsonSerializer.Serialize(plan.Select(change => new
        {
            Id = change.Before?.Id,
            Before = change.Before is { } before ? CollectionCopySnapshot.From(before) : null,
            After = change.After is { } after ? CollectionCopySnapshot.From(after) : null,
            change.What,
        })));
}
