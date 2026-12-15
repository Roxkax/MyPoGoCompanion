using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.UnitTests.Collection;

public sealed class PokeGenieTests
{
    [Fact]
    public void ParsesExportRowsAndReportsMissingStats()
    {
        using var csv = new PokeGenieCsv(Fixture("first-import.csv"));
        var rows = csv.ReadRows(TestContext.Current.CancellationToken).ToArray();
        Assert.Equal(6, rows.Length);
        Assert.Equal(rows[0].Pokemon, rows[1].Pokemon);

        var regional = Assert.IsType<GeniePokemon>(rows[2].Pokemon);
        Assert.Equal((37, 1002, 32.5m, "female"), (regional.Dex, regional.Cp, regional.Level, regional.Gender));
        Assert.Equal(new DateOnly(2026, 10, 22), regional.CaughtOn);
        Assert.True(regional.Lucky && regional.Favourite && regional.Shiny);
        Assert.Equal(Alignment.Purified, rows[3].Pokemon?.Alignment);
        Assert.Equal(ImportIssue.InvalidStats, rows[5].Issue);
        Assert.Equal(6, rows[5].Number);
    }

    [Fact]
    public void ParsesSemicolonDecimalCommaAndQuotedCell()
    {
        using var csv = new PokeGenieCsv(Fixture("decimal-comma.csv"));
        var row = Assert.Single(csv.ReadRows(TestContext.Current.CancellationToken));
        var pokemon = Assert.IsType<GeniePokemon>(row.Pokemon);
        Assert.Equal((1005, 28.5m, "Synthetic; \"nickname\""), (pokemon.Cp, pokemon.Level, pokemon.Nickname));
    }

    [Fact]
    public void RejectsAnUnrelatedHeader()
    {
        Assert.Throws<InvalidDataException>(() => new PokeGenieCsv(Fixture("invalid-header.csv")));
    }

    [Fact]
    public void HandlesMalformedRowsAndValidatesStatsAndDetails()
    {
        const string header = "Name,Form,Pokemon,CP,Atk IV,Def IV,Sta IV,Level Min,Level Max,Shadow/Purified";
        using var csv = new PokeGenieCsv(header + "\n" + """
            "Gible"x,,443,9,0,15,15,1,1,0
            Gible,,443,9,0,15,15,1,1,0
            Gible,,443,10,0,15,15,1.25,1.5,0
            Gible,,443,10,0,15,15,2.5,2,0
            Gible,,443,10,0,15,15,1,1,unknown
            Gible,,443,10,0,15,15,1,1,1
            """);
        var rows = csv.ReadRows(TestContext.Current.CancellationToken).ToArray();
        Assert.Equal([ImportIssue.InvalidRow, ImportIssue.InvalidStats, ImportIssue.InvalidStats,
            ImportIssue.InvalidStats, ImportIssue.InvalidDetails, null], rows.Select(row => row.Issue));
        Assert.Equal(Alignment.Shadow, rows[^1].Pokemon?.Alignment);
    }

    [Fact]
    public void StopsAtTheRowLimit()
    {
        var header = "Name,Form,Pokemon,CP,Atk IV,Def IV,Sta IV,Level Min\n";
        using var csv = new PokeGenieCsv(header + string.Concat(Enumerable.Repeat(
            "Gible,,443,10,0,15,15,1\n", PokeGenieCsv.MaxRows + 1)));
        Assert.Throws<InvalidDataException>(() => csv.ReadRows(TestContext.Current.CancellationToken).ToArray());
    }

    [Fact]
    public void MatchesCopiesRegionalFormsAndCostumesAndExplainsOtherRows()
    {
        using var csv = new PokeGenieCsv(Fixture("first-import.csv"));
        var rows = csv.ReadRows(TestContext.Current.CancellationToken).Where(row => row.Pokemon != null).ToArray();
        var matcher = new GenieMatcher(
            [Form("gible", 443, "Gible"), Form("vulpix", 37, "Vulpix"), Form("vulpix_alolan", 37, "Vulpix (Alolan)", false),
                Form("pikachu", 25, "Pikachu")],
            [new Costume { Dex = 25, Sprite = "pm25.cFALL_2018", Code = "FALL_2018", NameEn = "Fall 2018" }],
            [new Move { Id = "MUD_SHOT", NameEn = "Mud Shot", NamePt = "Tiro de Lama", TypeId = "ground", Kind = MoveKind.Fast },
                new Move { Id = "DRAGON_CLAW", NameEn = "Dragon Claw", TypeId = "dragon", Kind = MoveKind.Charged }]);

        var matches = rows.Select(row => matcher.Match(row.Pokemon!, Guid.Empty, Guid.Empty)).ToArray();
        Assert.Equal("MUD_SHOT", matches[0].Pokemon?.FastMoveId);
        Assert.Equal("DRAGON_CLAW", matches[0].Pokemon?.ChargedMove2Id);
        Assert.NotEqual(matches[0].Pokemon?.Id, matches[1].Pokemon?.Id);
        Assert.Equal("vulpix_alolan", matches[2].Pokemon?.FormId);
        Assert.Equal("pm25.cFALL_2018", matches[3].Pokemon?.CostumeSprite);
        Assert.Equal(ImportIssue.UnknownSpecies, matches[4].Issue);

        var pikachu = rows[3].Pokemon!;
        Assert.Equal(ImportIssue.UnknownCostume, matcher.Match(pikachu with { Costume = "??? unknown" }, default, default).Issue);
        Assert.Equal(ImportIssue.UnknownForm, matcher.Match(pikachu with { Costume = null, Form = "New form" }, default, default).Issue);
        Assert.Equal(ImportIssue.UnknownMove, matcher.Match(pikachu with { FastMove = "Dragon Claw" }, default, default).Issue);
        Assert.Equal("pm25.cFALL_2018", matcher.Match(pikachu with { Costume = null, Form = "Fall 2018" }, default, default).Pokemon?.CostumeSprite);
    }

    [Theory]
    [InlineData(888, "zacian_hero", "Zacian (Hero)", "Hero")]
    [InlineData(889, "zamazenta_hero", "Zamazenta (Hero)", "Hero")]
    [InlineData(710, "pumpkaboo_small", "Pumpkaboo (Small)", "Small")]
    [InlineData(648, "meloetta_aria", "Meloetta (Aria)", "Aria")]
    [InlineData(916, "oinkologne", "Oinkologne", "Male")]
    public void MatchesExplicitDefaultForm(int dex, string id, string name, string token)
    {
        var matcher = new GenieMatcher([Form(id, dex, name)], [], []);
        var row = new GeniePokemon(dex, token, null, 100, 12, 12, 12, 5, null, null, null,
            Alignment.Normal, false, false, false, null, null, null);
        Assert.Equal(id, matcher.Match(row, default, default).Pokemon?.FormId);
    }

    [Theory]
    [InlineData("Dynamic Punch", "DYNAMIC_PUNCH")]
    [InlineData("Dynamic Punch+", "DYNAMIC_PUNCH_PLUS")]
    [InlineData("DYNAMIC_PUNCH_PLUS", "DYNAMIC_PUNCH_PLUS")]
    [InlineData("Dynamic-Punch", "DYNAMIC_PUNCH")]
    [InlineData("Dynamic Punch +", "DYNAMIC_PUNCH_PLUS")]
    [InlineData("Dynamic Punch++", null)]
    public void PrefersExactChargedMoveAndKeepsPlusDistinct(string token, string? expected)
    {
        var matcher = new GenieMatcher([Form("dusknoir", 477, "Dusknoir")], [],
            [
                new Move { Id = "DYNAMIC_PUNCH", NameEn = "Dynamic Punch", TypeId = "fighting", Kind = MoveKind.Charged },
                new Move { Id = "DYNAMIC_PUNCH_PLUS", NameEn = "Dynamic Punch+", TypeId = "fighting", Kind = MoveKind.Charged },
            ]);
        var row = new GeniePokemon(477, null, null, 100, 12, 12, 12, 5, null, token, null,
            Alignment.Normal, false, false, false, null, null, null);
        var (pokemon, issue) = matcher.Match(row, default, default);
        Assert.Equal(expected, pokemon?.ChargedMove1Id);
        Assert.Equal(expected is null ? ImportIssue.UnknownMove : (ImportIssue?)null, issue);
    }

    private static Form Form(string id, int dex, string name, bool isDefault = true) =>
        new() { Id = id, Dex = dex, NameEn = name, IsDefault = isDefault, Type1Id = "normal" };

    private static string Fixture(string file) =>
        System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", file)));
}
