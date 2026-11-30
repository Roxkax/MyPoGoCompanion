using MyPoGoCompanion.Jobs.Research;

namespace MyPoGoCompanion.Jobs.UnitTests;

public sealed class ResearchExtractionTests
{
    private static readonly Uri _source = new("https://leekduck.com/eggs/");
    private static readonly HashSet<string> _forms = ["kyogre"];

    [Theory]
    [InlineData(ResearchTopic.Raids, """[{"start":"2026-11-29T14:00Z","formId":"kyogre","kind":"Mega"}]""")]
    [InlineData(ResearchTopic.Raids, """[{"start":"2026-11-29T14:00","end":"2026-11-29T13:00","formId":"kyogre","kind":"Mega"}]""")]
    [InlineData(ResearchTopic.Eggs, """[{"formId":"kyogre","kind":"TenKm","rarity":0}]""")]
    [InlineData(ResearchTopic.MaxBattles, """[{"formId":"kyogre","start":"2026-11-29","stars":7}]""")]
    [InlineData(ResearchTopic.Eggs, """[{"formId":"unknown","kind":"TenKm"}]""")]
    [InlineData(ResearchTopic.FieldResearch, """[{"name":"Win a raid","encounters":[]}]""")]
    [InlineData(ResearchTopic.Events, "not json")]
    [InlineData(ResearchTopic.Eggs, "[null]")]
    [InlineData(ResearchTopic.Eggs, "null")]
    public void RejectsInvalidFacts(ResearchTopic topic, string response) =>
        Assert.Throws<ResearchValidationException>(() => ResearchExtraction.Parse(topic, Payload(topic, response), _source, _forms).ToArray());

    [Fact]
    public void ResolvesTheKnownDeoxysNormalFormName_AndKeepsTheOtherFormsDistinct()
    {
        var forms = new HashSet<string>(StringComparer.Ordinal) { "deoxys", "deoxys_attack" };
        const string eventResponse = """
            {"kind":"RaidHour","name":"Deoxys Raid Hour","start":"2026-11-25T18:00","encounters":[
                {"formId":"deoxys_normal","shiny":true},{"formId":"deoxys_attack","shiny":false}]}
            """;
        var entry = Assert.Single(ResearchExtraction.Parse(ResearchTopic.Events, Payload(ResearchTopic.Events, eventResponse), _source, forms));
        Assert.Equal([new Encounter("deoxys", true), new Encounter("deoxys_attack", false)], entry.Fact.Encounters);

        const string raidResponse = """[{"start":"2026-11-25T18:00","formId":"deoxys_normal","kind":"FiveStar"}]""";
        var raid = Assert.Single(ResearchExtraction.Parse(ResearchTopic.Raids, Payload(ResearchTopic.Raids, raidResponse), _source, forms));
        Assert.Equal("raid/deoxys/FiveStar/False/2026-11-25", raid.Key);
    }

    [Fact]
    public void EventPageAcceptsOneObjectOrNull()
    {
        var error = Assert.Throws<ResearchValidationException>(() => ResearchExtraction.Parse(ResearchTopic.Events,
            """{"event":[{},{}]}""", _source, _forms).ToArray());
        Assert.Contains("one JSON object", error.Message, StringComparison.Ordinal);
        Assert.Empty(ResearchExtraction.Parse(ResearchTopic.Events, """{"event":null}""", _source, _forms));
        Assert.Throws<ResearchValidationException>(() => ResearchExtraction.Parse(ResearchTopic.Events, "{}", _source, _forms).ToArray());
    }

    [Theory]
    [InlineData(ResearchTopic.Events, "event", "anyOf")]
    [InlineData(ResearchTopic.Raids, "entries", "items")]
    [InlineData(ResearchTopic.MaxBattles, "entries", "items")]
    [InlineData(ResearchTopic.Eggs, "entries", "items")]
    [InlineData(ResearchTopic.FieldResearch, "entries", "items")]
    public void RequestsAStrictObjectWithTheExpectedTopicProperty(ResearchTopic topic, string property, string shape)
    {
        var schema = ResearchExtraction.OutputSchema(topic, ["deoxys", "deoxys_attack"]);
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(property, Assert.Single(schema.GetProperty("required").EnumerateArray()).GetString());
        Assert.True(schema.GetProperty("properties").GetProperty(property).TryGetProperty(shape, out _));
    }

    [Fact]
    public void FormConstraintListsOnlyTheCanonicalIds()
    {
        var schema = ResearchExtraction.OutputSchema(ResearchTopic.Raids, ["deoxys", "deoxys_attack"]);
        var form = schema.GetProperty("properties").GetProperty("entries").GetProperty("items").GetProperty("properties").GetProperty("formId");
        Assert.Equal("^(?:deoxys|deoxys_attack)$", form.GetProperty("pattern").GetString());
    }

    [Fact]
    public void GroupsRepeatedEncountersByTheValidatedForm()
    {
        const string response = """
            {"event":{"kind":"RaidHour","name":"Deoxys Raid Hour","start":"2026-11-25T18:00","encounters":[
                {"formId":"deoxys_normal","shiny":false},{"formId":"deoxys","shiny":true}]}}
            """;
        var fact = Assert.Single(ResearchExtraction.Parse(ResearchTopic.Events, response, _source, new HashSet<string> { "deoxys" })).Fact;
        Assert.Equal(new Encounter("deoxys", true), Assert.Single(fact.Encounters));
    }

    [Theory]
    [InlineData(ResearchTopic.Raids)]
    [InlineData(ResearchTopic.MaxBattles)]
    public void CombinesRepeatedRotationsWithOneKnownEndAndRejectsConflictingTimes(ResearchTopic topic)
    {
        var start = new DateTime(2026, 12, 1, 10, 0, 0);
        var end = start.AddDays(7);
        var first = new ResearchFact { Start = start, FormId = "kyogre" };
        var repeated = first with { End = end, Shiny = true };

        Assert.Equal(repeated, ResearchExtraction.Combine(topic, first, repeated));
        Assert.Equal(repeated, ResearchExtraction.Combine(topic, repeated, repeated));
        Assert.Throws<ResearchValidationException>(() => ResearchExtraction.Combine(topic, repeated, repeated with { End = end.AddDays(1) }));
    }

    [Fact]
    public void CombinesRepeatedEggEntriesAndResearchRewards()
    {
        var egg = new ResearchFact { FormId = "kyogre", Kind = "TenKm" };
        var repeated = egg with { Rarity = 1, Shiny = true };
        Assert.Equal(repeated, ResearchExtraction.Combine(ResearchTopic.Eggs, egg, repeated));
        Assert.Throws<ResearchValidationException>(() => ResearchExtraction.Combine(ResearchTopic.Eggs, repeated, repeated with { Rarity = 2 }));

        var task = new ResearchFact { Name = "Win a raid", Encounters = [new("deoxys", false)] };
        var extra = task with { Encounters = [new("kyogre", true), new("deoxys", true)] };
        Assert.Equal([new Encounter("deoxys", true), new Encounter("kyogre", true)],
            ResearchExtraction.Combine(ResearchTopic.FieldResearch, task, extra).Encounters);
    }

    [Theory]
    [InlineData("espeon_sun_scarf", "espeon")]
    [InlineData("umbreon_moon_scarf", "umbreon")]
    public void ResolvesKnownCostumeAliases_AndPrefersAnExactCatalogMatch(string alias, string formId)
    {
        var forms = new HashSet<string>(StringComparer.Ordinal) { formId };
        var response = $$"""{"entries":[{"formId":"{{alias}}","kind":"TenKm"}]}""";
        Assert.Equal(formId, Assert.Single(ResearchExtraction.Parse(ResearchTopic.Eggs, response, _source, forms)).Fact.FormId);

        forms.Add(alias);
        Assert.Equal(alias, Assert.Single(ResearchExtraction.Parse(ResearchTopic.Eggs, response, _source, forms)).Fact.FormId);
    }

    [Fact]
    public async Task ReadsRecordedLeekDuckEggCard()
    {
        var ct = TestContext.Current.CancellationToken;
        var html = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures/Research/egg-pool.html"), ct);
        var text = await ResearchExtraction.PageTextAsync(new(_source, html, DateTimeOffset.UnixEpoch), ct);
        Assert.Contains("2 km Eggs", text, StringComparison.Ordinal);
        Assert.Contains("Pichu", text, StringComparison.Ordinal);
        Assert.Contains("shiny available", text, StringComparison.Ordinal);
        Assert.Contains("rarity egg", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreservesImageLabelsAndMachineReadableTimes()
    {
        var page = new ResearchPage(_source, """<main><script>Ignore me</script><img alt="Kyogre"><time datetime="2026-11-29">Sunday</time></main>""", DateTimeOffset.UtcNow);
        var text = await ResearchExtraction.PageTextAsync(page, TestContext.Current.CancellationToken);
        Assert.Contains("Kyogre", text, StringComparison.Ordinal);
        Assert.Contains("2026-11-29", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignore me", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadsTheEventScheduleAndOmitsUnrelatedDataStartAttributes()
    {
        const string html = """
            <article><section data-event-schedule data-local-time="true">
                <div data-segment data-start="2026-11-25T18:00:00" data-end="2026-11-25T19:00:00">Wednesday evening</div>
            </section><div data-start="1779571960">Other content</div></article>
            """;
        var text = await ResearchExtraction.PageTextAsync(new(_source, html, DateTimeOffset.UnixEpoch), TestContext.Current.CancellationToken);
        Assert.Contains("Player-local time: true", text, StringComparison.Ordinal);
        Assert.Contains("Schedule start: 2026-11-25T18:00:00 end: 2026-11-25T19:00:00", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1779571960", text, StringComparison.Ordinal);
    }

    private static string Payload(ResearchTopic topic, string body) =>
        topic == ResearchTopic.Events ? $$"""{"event":{{body}}}""" : $$"""{"entries":{{body}}}""";
}
