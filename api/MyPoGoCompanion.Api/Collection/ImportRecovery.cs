using System.Security.Cryptography;
using System.Text;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

internal static class ImportRecovery
{
    internal static string Fingerprint(string csv) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv)));

    internal static bool IsSameExport(
        CollectionImport previous, string fingerprint, IReadOnlyList<GenieRow> rows,
        IReadOnlyDictionary<int, CollectionPokemon> matched, IReadOnlyList<CollectionPokemon> saved, GenieMatcher matcher)
    {
        if (rows.Count != previous.RowCount || previous.ImportedCount + previous.UnrecognisedCount != rows.Count
            || previous.UnrecognisedRows.Count != previous.UnrecognisedCount)
        {
            return false;
        }

        foreach (var skipped in previous.UnrecognisedRows)
        {
            if (skipped.RowNumber < 1 || skipped.RowNumber > rows.Count)
            {
                return false;
            }

            var row = rows[skipped.RowNumber - 1];
            if (row.Name != skipped.Name || row.Form != skipped.Form || row.Cp != skipped.Cp)
            {
                return false;
            }
        }

        if (previous.SourceFingerprint is { } expected)
        {
            return fingerprint == expected;
        }

        // Legacy imports have no file digest. Their skipped rows identify the candidate positions,
        // and all other positions must reproduce the saved copies, including duplicate multiplicity.
        foreach (var skipped in previous.UnrecognisedRows)
        {
            if (matched.TryGetValue(skipped.RowNumber, out var copy)
                && (skipped.Form?.Length >= 120 || !matcher.MatchesSpeciesName(rows[skipped.RowNumber - 1], copy)))
            {
                return false;
            }
        }

        var skippedNumbers = previous.UnrecognisedRows.Select(row => row.RowNumber).ToHashSet();
        var previousMatches = matched.Where(pair => !skippedNumbers.Contains(pair.Key)).Select(pair => CopyValues.Of(pair.Value));
        return saved.Count == previous.ImportedCount && CountsEqual(previousMatches, saved.Select(CopyValues.Of));
    }

    internal static void KeepPreviouslySkipped(
        CollectionImport previous, Dictionary<int, CollectionPokemon> matched, List<UnrecognisedRow> unrecognised)
    {
        var skipped = previous.UnrecognisedRows.Select(row => row.RowNumber).ToHashSet();
        foreach (var row in matched.Keys.Where(row => !skipped.Contains(row)).ToArray())
        {
            matched.Remove(row);
        }

        unrecognised.RemoveAll(row => !skipped.Contains(row.RowNumber));
    }

    private static bool CountsEqual(IEnumerable<CopyValues> candidates, IEnumerable<CopyValues> saved)
    {
        var counts = saved.GroupBy(values => values).ToDictionary(group => group.Key, group => group.Count());
        foreach (var candidate in candidates)
        {
            if (!counts.TryGetValue(candidate, out var remaining))
            {
                return false;
            }

            if (remaining == 1)
            {
                counts.Remove(candidate);
            }
            else
            {
                counts[candidate] = remaining - 1;
            }
        }

        return counts.Count == 0;
    }

    private sealed record CopyValues(
        string Form, string? Costume, Alignment Alignment, string? Nickname, int Cp, int Attack, int Defense, int Stamina,
        decimal Level, string? Fast, string? Charged, string? SecondCharged, bool Shiny, bool Lucky, bool Favourite,
        string? Gender, DateOnly? CaughtOn)
    {
        internal static CopyValues Of(CollectionPokemon pokemon) =>
            new(pokemon.FormId, pokemon.CostumeSprite, pokemon.Alignment, pokemon.Nickname, pokemon.Cp, pokemon.AttackIv,
                pokemon.DefenseIv, pokemon.StaminaIv, pokemon.Level, pokemon.FastMoveId, pokemon.ChargedMove1Id,
                pokemon.ChargedMove2Id, pokemon.IsShiny, pokemon.IsLucky, pokemon.IsFavourite, pokemon.Gender, pokemon.CaughtOn);
    }
}
