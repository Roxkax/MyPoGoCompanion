using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

internal static class CollectionReplacement
{
    internal static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    internal static async Task<(ImportStatus Status, string? Error)> ProcessAsync(
        AppDbContext db, CollectionImport import, ImportWork work, IReadOnlyCollection<CollectionPokemon> matched,
        List<UnrecognisedRow> unrecognised, IReadOnlyList<Form> forms, CancellationToken cancellationToken)
    {
        if (unrecognised.Count > 0)
        {
            db.UnrecognisedRows.AddRange(unrecognised);
            import.UnrecognisedCount = unrecognised.Count;
            return (ImportStatus.Failed, "incompleteReplacement");
        }

        var owned = db.CollectionImports.AsNoTracking().Where(candidate => candidate.UserId == import.UserId);
        var currentId = await CollectionImportEndpoints.LatestCompleted(owned).Select(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (currentId != import.ReplacesId)
        {
            return (ImportStatus.Failed, "previewUnavailable");
        }

        var current = await db.CollectionPokemon.Where(copy => copy.UserId == import.UserId)
            .OrderBy(copy => copy.Id).ToListAsync(cancellationToken);
        var plan = CollectionDiff.Compare(current, matched.ToArray(),
            forms.ToDictionary(form => form.Id, form => form.Species.FamilyId, StringComparer.Ordinal),
            await db.Evolutions.AsNoTracking().ToListAsync(cancellationToken));
        var fingerprint = CollectionDiff.Fingerprint(plan);

        if (import.PreviewFingerprint is null)
        {
            import.SourceFingerprint = work.Fingerprint;
            import.PreviewFingerprint = fingerprint;
            import.ImportedCount = matched.Count;
            import.NewCount = plan.Count(change => change.Kind == ChangeKind.New);
            import.GoneCount = plan.Count(change => change.Kind == ChangeKind.Gone);
            import.ChangedCount = plan.Count(change => change.Kind == ChangeKind.Changed);
            return (ImportStatus.ReadyToReplace, null);
        }

        if (fingerprint != import.PreviewFingerprint || import.SourceFingerprint != work.Fingerprint)
        {
            return (ImportStatus.Failed, "previewUnavailable");
        }

        foreach (var change in plan)
        {
            // Snapshot before updating a retained entity. The change survives removal of the copy on future uploads.
            if (ToHistory(import.Id, change) is { } history)
            {
                db.CollectionChanges.Add(history);
            }

            if (change is { Before: { } before, After: { } after })
            {
                after.Id = before.Id;
                db.Entry(before).CurrentValues.SetValues(after);
            }
            else if (change.After is { } added)
            {
                db.CollectionPokemon.Add(added);
            }
            else if (change.Before is { } removed)
            {
                db.CollectionPokemon.Remove(removed);
            }
        }

        return (ImportStatus.Done, null);
    }

    internal static CollectionChange? ToHistory(Guid importId, CopyComparison change)
    {
        if (change.Kind is not { } kind)
        {
            return null;
        }

        return new CollectionChange
        {
            ImportId = importId,
            Kind = kind,
            CollectionPokemonId = change.After is null ? null : change.Before?.Id ?? change.After.Id,
            FormId = (change.After ?? change.Before!).FormId,
            What = [.. change.What],
            Before = Serialize(change.Before),
            After = Serialize(change.After),
        };
    }

    private static string? Serialize(CollectionPokemon? copy) =>
        copy is null ? null : JsonSerializer.Serialize(CollectionCopySnapshot.From(copy), SnapshotJson);
}
