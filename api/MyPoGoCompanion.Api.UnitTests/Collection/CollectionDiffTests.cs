using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Api.UnitTests.Auth;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.UnitTests.Collection;

public sealed class CollectionDiffTests
{
    private static readonly DateOnly _date = new(2026, 10, 12);
    private static readonly Dictionary<string, string> _families = new(StringComparer.Ordinal)
    {
        ["gible"] = "gible",
        ["gabite"] = "gible",
        ["garchomp"] = "gible",
        ["charmander"] = "charmander",
    };
    private static readonly Evolution[] _evolutions =
    [
        new() { FromFormId = "gible", ToFormId = "gabite" },
        new() { FromFormId = "gabite", ToFormId = "garchomp" },
        new() { FromFormId = "gabite", ToFormId = "gible" },
    ];

    [Fact]
    public void ExactDuplicatesCountIndividuallyAndOnlyUniqueCopiesEvolve()
    {
        var exact = Copy("gible", 5, _date, 11);
        var duplicate = Copy("gible", 5, _date, 11);
        var evolving = Copy("gible", 12, _date, 14);
        var evolved = Copy("garchomp", 18, _date, 14);
        evolved.ChargedMove1Id = "OUTRAGE";
        var incoming = new[] { Copy("gible", 5, _date, 11), evolved, Copy("charmander", 10, _date, 12) };
        var plan = CollectionDiff.Compare([exact, duplicate, evolving], incoming, _families, _evolutions);

        Assert.Single(plan, item => item.Kind is null);
        Assert.Single(plan, item => item.Kind == ChangeKind.Gone);
        Assert.Single(plan, item => item.Kind == ChangeKind.New);
        var changed = Assert.Single(plan, item => item.Kind == ChangeKind.Changed);
        Assert.Equal(evolving.Id, changed.Before!.Id);
        Assert.Equal(["evolved", "powered-up", "new-moves"], changed.What);
        var history = CollectionReplacement.ToHistory(Guid.NewGuid(), changed)!;
        Assert.Equal(evolving.Id, history.CollectionPokemonId);
        Assert.Equal("gible", CollectionChangeEndpoints.Read(history.Before, history.FormId)!.FormId);
        Assert.Equal("OUTRAGE", Assert.Single(CollectionChangeEndpoints.Read(history.After, history.FormId)!.ChargedMoves));
        Assert.Null(CollectionReplacement.ToHistory(Guid.NewGuid(), Assert.Single(plan, item => item.Kind is null)));
        Assert.Null(CollectionReplacement.ToHistory(Guid.NewGuid(), Assert.Single(plan, item => item.Kind == ChangeKind.Gone))!.After);
        Assert.Null(CollectionReplacement.ToHistory(Guid.NewGuid(), Assert.Single(plan, item => item.Kind == ChangeKind.New))!.Before);
    }

    [Fact]
    public void DuplicateIdentityMissingDatesAndReverseEvolutionDoNotGuessChanges()
    {
        var exact = Copy("gible", 5, _date, 11);
        var plan = CollectionDiff.Compare(
            [exact, Copy("gible", 6, _date, 11), Copy("gible", 5, null, 12), Copy("garchomp", 10, _date, 13)],
            [Copy("gible", 5, _date, 11), Copy("gabite", 20, _date, 11), Copy("gible", 10, null, 12), Copy("gible", 5, _date, 13)],
            _families, _evolutions);
        Assert.DoesNotContain(plan, item => item.Kind == ChangeKind.Changed);
        Assert.Equal(3, plan.Count(item => item.Kind == ChangeKind.New));
        Assert.Equal(3, plan.Count(item => item.Kind == ChangeKind.Gone));
    }

    [Fact]
    public void FingerprintIgnoresGeneratedNewIdsAndIncludesChangedValues()
    {
        var before = Copy("gible", 5, _date, 12);
        var after = Copy("gible", 5, _date, 12);
        after.IsLucky = true;
        var plan = CollectionDiff.Compare([before], [after], _families, _evolutions);
        Assert.Equal(["details-changed"], Assert.Single(plan).What);
        var digest = CollectionDiff.Fingerprint(plan);
        after.Id = Guid.NewGuid();
        Assert.Equal(digest, CollectionDiff.Fingerprint(plan));
        after.IsFavourite = true;
        Assert.NotEqual(digest, CollectionDiff.Fingerprint(plan));
    }

    [Fact]
    public void ReadsLegacyHistoryAndOrdersGroups()
    {
        var state = CollectionChangeEndpoints.Read("""{"cp":500,"level":20,"ivs":[12,13,14],"charged":["DIG"]}""", "gible")!;
        var form = new Form
        {
            Id = "gible",
            NameEn = "Gible",
            NamePt = "Gible",
            Type1Id = "dragon",
            Species = new Species { NameEn = "Gible", FamilyId = "gible" }
        };
        Assert.Equal([12, 13, 14], Assert.IsType<int[]>(state.Ivs));
        Assert.Equal("Gible", CollectionChangeEndpoints.Name(state, new Dictionary<string, Form> { ["gible"] = form })!.NameEn);
        Assert.Equal(state, CollectionChangeEndpoints.Name(state, new Dictionary<string, Form>()));
        Assert.Equal(ChangeKind.Changed, Enum.GetValues<ChangeKind>().OrderBy(CollectionChangeEndpoints.DisplayOrder).First());
    }

    [Fact]
    public void RequiresAFreshPreviewOfTheCurrentImport()
    {
        var now = DateTimeOffset.UtcNow;
        var latest = Guid.NewGuid();
        var preview = new CollectionImport
        {
            Status = ImportStatus.ReadyToReplace,
            ReplacesId = latest,
            PreviewFingerprint = "digest",
            FinishedAt = now,
        };
        Assert.True(CollectionImportEndpoints.CanConfirm(preview, latest, now));
        Assert.False(CollectionImportEndpoints.CanConfirm(preview, Guid.NewGuid(), now));
        Assert.False(CollectionImportEndpoints.CanConfirm(preview, latest, now + CollectionImportEndpoints.PreviewLifetime));
        Assert.False(CollectionImportEndpoints.CanConfirm(null, latest, now));
        preview.Status = ImportStatus.Done;
        Assert.False(CollectionImportEndpoints.CanConfirm(preview, latest, now));
    }

    [Fact]
    public async Task PreviewAndRejectedApplicationLeaveCopiesUnchangedAndHistoryIsOwnerScoped()
    {
        using var kit = new AuthTestKit();
        var ct = TestContext.Current.CancellationToken;
        var user = await kit.AddUserAsync("collector@example.test");
        var original = new CollectionImport { UserId = user.Id, Status = ImportStatus.Done };
        var preview = new CollectionImport { UserId = user.Id, ReplacesId = original.Id };
        var stored = Copy("gible", 5, _date, 11);
        stored.UserId = user.Id;
        stored.ImportId = original.Id;
        var removed = Copy("gible", 6, _date, 12);
        removed.UserId = user.Id;
        removed.ImportId = original.Id;
        kit.Db.AddRange(original, preview, stored, removed);
        await kit.Db.SaveChangesAsync(ct);

        var forms = _families.Select(entry => new Form
        {
            Id = entry.Key,
            NameEn = entry.Key,
            Type1Id = "dragon",
            Species = new Species { NameEn = entry.Key, FamilyId = entry.Value },
        }).ToArray();
        var incoming = Copy("gible", 7, _date, 11);
        incoming.UserId = user.Id;
        incoming.ImportId = preview.Id;
        var added = Copy("charmander", 6, _date, 12);
        added.UserId = user.Id;
        added.ImportId = preview.Id;
        var work = new ImportWork(preview.Id, kit.Clock.Now, string.Empty, "file");
        var matches = new[] { incoming, added };

        Assert.Equal((ImportStatus.Failed, "incompleteReplacement"),
            await CollectionReplacement.ProcessAsync(kit.Db, preview, work, matches,
                [new UnrecognisedRow { ImportId = preview.Id, Name = "Unknown", Reason = "UnknownForm", RowNumber = 3 }], forms, ct));
        preview.ReplacesId = Guid.NewGuid();
        Assert.Equal((ImportStatus.Failed, "previewUnavailable"),
            await CollectionReplacement.ProcessAsync(kit.Db, preview, work, matches, [], forms, ct));
        preview.ReplacesId = original.Id;
        Assert.Equal((ImportStatus.ReadyToReplace, (string?)null),
            await CollectionReplacement.ProcessAsync(kit.Db, preview, work, matches, [], forms, ct));
        Assert.Equal((1, 1, 1), (preview.NewCount, preview.GoneCount, preview.ChangedCount));
        Assert.Equal(5, stored.Level);
        Assert.Equal((ImportStatus.Failed, "previewUnavailable"),
            await CollectionReplacement.ProcessAsync(kit.Db, preview, work with { Fingerprint = "other" }, matches, [], forms, ct));

        Assert.Equal((ImportStatus.Done, (string?)null),
            await CollectionReplacement.ProcessAsync(kit.Db, preview, work, matches, [], forms, ct));
        preview.Status = ImportStatus.Done;
        await kit.Db.SaveChangesAsync(ct);
        Assert.Equal(7, stored.Level);
        Assert.Equal(stored.Id, incoming.Id);
        Assert.DoesNotContain(kit.Db.CollectionPokemon, copy => copy.Id == removed.Id);
        Assert.Contains(kit.Db.CollectionPokemon, copy => copy.Id == added.Id);
        static ClaimsPrincipal Signed(Guid id) => new(new ClaimsIdentity([new Claim("sub", id.ToString())], "test"));
        var response = await CollectionChangeEndpoints.GetAsync(preview.Id, Signed(user.Id), kit.Db, ct);
        var changes = Assert.IsType<Ok<IReadOnlyList<CollectionChangeResponse>>>(response.Result).Value!;
        Assert.Equal([ChangeKind.Changed, ChangeKind.New, ChangeKind.Gone], changes.Select(change => change.Kind));
        Assert.IsType<NotFound>((await CollectionChangeEndpoints.GetAsync(preview.Id, Signed(Guid.NewGuid()), kit.Db, ct)).Result);
    }

    private static CollectionPokemon Copy(string form, decimal level, DateOnly? date, int attack) =>
        new() { FormId = form, Cp = 100, Level = level, CaughtOn = date, AttackIv = attack, DefenseIv = 15, StaminaIv = 15 };
}
