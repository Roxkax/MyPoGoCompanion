using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

public sealed record CollectionChangeCopy(
    string FormId, string NameEn, string? NamePt, string SpeciesEn, string? SpeciesPt,
    int Cp, decimal Level, int[]? Ivs, string? FastMoveId, IReadOnlyList<string> ChargedMoves);

public sealed record CollectionChangeResponse(
    Guid Id, ChangeKind Kind, IReadOnlyList<string> What, CollectionChangeCopy? Before, CollectionChangeCopy? After);

internal static class CollectionChangeEndpoints
{
    internal static async Task<Results<Ok<IReadOnlyList<CollectionChangeResponse>>, NotFound>> GetAsync(
        Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken)
    {
        var userId = AccessTokens.UserId(user);
        var report = await db.CollectionImports.AsNoTracking().Include(import => import.Changes)
            .SingleOrDefaultAsync(import => import.Id == id && import.UserId == userId && import.Status == ImportStatus.Done,
                cancellationToken);
        if (report is null)
        {
            return TypedResults.NotFound();
        }

        var states = report.Changes.Select(change => (Change: change, Before: Read(change.Before, change.FormId),
            After: Read(change.After, change.FormId))).ToArray();
        var ids = states.SelectMany(change => new[] { change.Before?.FormId, change.After?.FormId }).Distinct().ToArray();
        var forms = await db.Forms.AsNoTracking().Include(form => form.Species).Where(form => ids.Contains(form.Id))
            .ToDictionaryAsync(form => form.Id, cancellationToken);
        return TypedResults.Ok<IReadOnlyList<CollectionChangeResponse>>(
            [.. states.OrderBy(value => DisplayOrder(value.Change.Kind))
                .ThenBy(value => value.Change.FormId, StringComparer.Ordinal)
                .ThenBy(value => value.Change.Id)
                .Select(value => new CollectionChangeResponse(value.Change.Id, value.Change.Kind, value.Change.What,
                    Name(value.Before, forms), Name(value.After, forms)))]);
    }

    internal static int DisplayOrder(ChangeKind kind) => kind switch
    {
        ChangeKind.Changed => 0,
        ChangeKind.New => 1,
        _ => 2,
    };

    internal static CollectionChangeCopy? Name(CollectionChangeCopy? copy, IReadOnlyDictionary<string, Form> forms) =>
        copy is not null && forms.TryGetValue(copy.FormId, out var form)
            ? copy with { NameEn = form.NameEn, NamePt = form.NamePt, SpeciesEn = form.Species.NameEn, SpeciesPt = form.Species.NamePt }
            : copy;

    internal static CollectionChangeCopy? Read(string? json, string fallbackForm)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        var stored = document.RootElement;
        if (stored.TryGetProperty("formId", out _))
        {
            var copy = stored.Deserialize<CollectionCopySnapshot>(CollectionReplacement.SnapshotJson)!;
            return new(copy.FormId, Title(copy.FormId), null, Title(copy.FormId), null, copy.Cp, copy.Level,
                [copy.AttackIv, copy.DefenseIv, copy.StaminaIv], copy.FastMoveId,
                [.. new[] { copy.ChargedMove1Id, copy.ChargedMove2Id }.OfType<string>()]);
        }

        // The seed and early test databases wrote shorter JSON snapshots.
        var ivs = stored.TryGetProperty("ivs", out var ivArray) ? ivArray.Deserialize<int[]>() : null;
        var charged = stored.TryGetProperty("charged", out var moves) ? moves.Deserialize<string[]>() ?? [] : [];
        return new(fallbackForm, Title(fallbackForm), null, Title(fallbackForm), null,
            stored.GetProperty("cp").GetInt32(), stored.GetProperty("level").GetDecimal(), ivs, null, charged);
    }

    private static string Title(string id) => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('_', ' '));
}
