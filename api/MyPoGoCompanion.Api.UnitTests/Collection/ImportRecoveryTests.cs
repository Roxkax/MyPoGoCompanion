using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.UnitTests.Collection;

public sealed class ImportRecoveryTests
{
    private static readonly Form _source = new()
    {
        Id = "zacian_hero",
        Dex = 888,
        IsDefault = true,
        NameEn = "Zacian (Hero)",
        Type1Id = "fairy",
        Species = new Species { Dex = 888, NameEn = "Zacian", FamilyId = "zacian" },
    };

    [Theory]
    [InlineData("same", true)]
    [InlineData("saved-values", false)]
    [InlineData("duplicate-count", false)]
    [InlineData("row-identity", false)]
    [InlineData("row-position", false)]
    [InlineData("row-count", false)]
    [InlineData("report-count", false)]
    [InlineData("species-name", false)]
    [InlineData("digest-matches", true)]
    [InlineData("digest-differs", false)]
    public void ValidatesTheStoredEvidence(string scenario, bool expected)
    {
        var matcher = new GenieMatcher([_source], [], []);
        var csvRow = new GeniePokemon(888, "Hero", null, 2000, 12, 12, 12, 20, null, null, null,
            Alignment.Normal, false, false, false, null, null, null);
        var report = new CollectionImport
        {
            RowCount = scenario == "row-count" ? 4 : 3,
            ImportedCount = 2,
            UnrecognisedCount = scenario == "report-count" ? 2 : 1,
            SourceFingerprint = scenario.StartsWith("digest", StringComparison.Ordinal) ? ImportRecovery.Fingerprint("original") : null,
        };
        var skip = new UnrecognisedRow
        {
            RowNumber = scenario == "row-position" ? 0 : 3,
            Name = scenario == "species-name" ? "Zamazenta" : "Zacian",
            Form = "Hero",
            Cp = scenario == "row-identity" ? 2100 : 2000,
            Reason = "UnknownForm",
        };
        report.UnrecognisedRows.Add(skip);
        var rows = Enumerable.Range(1, 3).Select(number => new GenieRow(number, skip.Name, "Hero", 2000, csvRow, null)).ToArray();
        var saved = Enumerable.Range(0, scenario == "duplicate-count" ? 1 : 2)
            .Select(_ => matcher.Match(csvRow, default, default).Pokemon!).ToArray();
        if (scenario == "saved-values")
        {
            saved[0].AttackIv++;
        }

        var matched = rows.ToDictionary(row => row.Number, row => matcher.Match(row.Pokemon!, default, default).Pokemon!);
        var fingerprint = ImportRecovery.Fingerprint(scenario == "digest-differs" ? "modified" : "original");
        Assert.Equal(expected, ImportRecovery.IsSameExport(report, fingerprint, rows, matched, saved, matcher));
    }

    [Fact]
    public void RecoveryKeepsOnlyOriginallySkippedPositions()
    {
        var source = new CollectionImport();
        source.UnrecognisedRows.Add(new UnrecognisedRow { RowNumber = 2, Name = "Zacian", Reason = "UnknownForm" });
        var samePokemon = new CollectionPokemon { FormId = "zacian_hero" };
        var matches = new Dictionary<int, CollectionPokemon> { [1] = samePokemon, [2] = samePokemon };
        var unresolved = new List<UnrecognisedRow> { new() { RowNumber = 1, Name = "Zacian", Reason = "UnknownForm" } };

        ImportRecovery.KeepPreviouslySkipped(source, matches, unresolved);

        Assert.Equal(2, Assert.Single(matches).Key);
        Assert.Empty(unresolved);
    }
}
