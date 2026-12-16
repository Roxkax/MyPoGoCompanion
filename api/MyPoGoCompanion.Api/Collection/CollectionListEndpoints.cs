using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Data;
using MyPoGoCompanion.Data.Rankings;
using MyPoGoCompanion.Data.Users;
using MyPoGoCompanion.Engine;

namespace MyPoGoCompanion.Api.Collection;

public sealed record CollectionLeagueRating(League League, int Rank, decimal Level, int Cp, string FormEn, string? FormPt);
public sealed record CollectionRaidRating(string Type, double Percent, string? MegaEn, string? MegaPt);
public sealed record CollectionMove(string NameEn, string? NamePt);
public sealed record CollectionCopy(
    Guid Id, int Dex, string FormId, string NameEn, string? NamePt, string? Nickname, string? Sprite, string? SpriteShiny,
    int Cp, decimal Level, int AttackIv, int DefenseIv, int StaminaIv, Alignment Alignment,
    bool IsShiny, bool IsLucky, bool MegaReady, DateOnly? CaughtOn,
    IReadOnlyList<CollectionMove> Moves, IReadOnlyList<CollectionLeagueRating> Leagues, CollectionRaidRating? Raid);
public sealed record CollectionListResponse(int Total, int Matches, int Page, int PageSize, IReadOnlyList<CollectionCopy> Copies);

internal static class CollectionListEndpoints
{
    internal const int PageSize = 50;

    internal static void MapCollectionListEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/collection").WithTags("Collection").RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .AddEndpointFilter(async (context, next) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                return await next(context);
            });

        group.MapGet("", ListAsync).WithName("ListCollection")
            .WithSummary("Lists the signed-in account's saved Pokémon with search, filters and ratings.")
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/{id:guid}", CopyAsync).WithName("GetCollectionCopy")
            .WithSummary("Reads one saved Pokémon belonging to the signed-in account.")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    internal static async Task<Results<Ok<CollectionListResponse>, ProblemHttpResult>> ListAsync(
        string? q, string? sort, bool? shiny, bool? lucky, bool? shadow, int? page,
        ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken)
    {
        var number = page ?? 1;
        if (number is < 1 or > 400 || q?.Length > 120 || sort is not (null or "caught" or "cp" or "ivs" or "level" or "rank"))
        {
            return TypedResults.Problem("Choose a valid page, sort and search term for your collection.", statusCode: 400);
        }

        var owned = Owned(user, db);
        var total = await owned.CountAsync(cancellationToken);
        var query = Filter(owned, q, shiny == true, lucky == true, shadow == true);
        var matches = await query.CountAsync(cancellationToken);
        if ((number - 1) * PageSize >= matches)
        {
            return TypedResults.Ok(new CollectionListResponse(total, matches, number, PageSize, []));
        }

        CollectionRatings? ratings;
        IReadOnlyList<CollectionPokemon> copies;
        var skip = (number - 1) * PageSize;
        if (sort == "rank")
        {
            ratings = await LoadRatingsAsync(db, cancellationToken);
            var all = await query.Include(copy => copy.Form).OrderBy(copy => copy.FormId)
                .ThenBy(copy => copy.Id).ToListAsync(cancellationToken);
            copies = all.OrderBy(copy =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return BestRank(ratings, copy);
            }).ThenByDescending(copy => copy.Cp).ThenBy(copy => copy.Id).Skip(skip).Take(PageSize).ToArray();
            await LoadPageMovesAsync(db, copies, cancellationToken);
        }
        else
        {
            copies = await Sort(WithDetails(query), sort).Skip(skip).Take(PageSize).ToListAsync(cancellationToken);
            ratings = await LoadRatingsAsync(db, cancellationToken);
        }

        return TypedResults.Ok(new CollectionListResponse(total, matches, number, PageSize,
            [.. copies.Select(copy => Describe(copy, ratings))]));
    }

    internal static async Task<Results<Ok<CollectionCopy>, NotFound>> CopyAsync(
        Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken cancellationToken)
    {
        var copy = await WithDetails(Owned(user, db)).SingleOrDefaultAsync(copy => copy.Id == id, cancellationToken);
        if (copy is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(Describe(copy, await LoadRatingsAsync(db, cancellationToken)));
    }

    private static IQueryable<CollectionPokemon> Owned(ClaimsPrincipal user, AppDbContext db)
    {
        var userId = AccessTokens.UserId(user);
        return db.CollectionPokemon.AsNoTracking().Where(copy => copy.UserId == userId);
    }

    private static IQueryable<CollectionPokemon> WithDetails(IQueryable<CollectionPokemon> query) =>
        query.Include(copy => copy.Form).Include(copy => copy.FastMove)
            .Include(copy => copy.ChargedMove1).Include(copy => copy.ChargedMove2);

    private static async Task LoadPageMovesAsync(
        AppDbContext db, IReadOnlyList<CollectionPokemon> copies, CancellationToken cancellationToken)
    {
        // Ranking only needs the copies' forms and IVs. Read move details for the returned copies
        // from the public catalogue without re-reading any owned rows after the sort.
        var ids = copies.SelectMany(copy => new[] { copy.FastMoveId, copy.ChargedMove1Id, copy.ChargedMove2Id })
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var moves = await db.Moves.AsNoTracking().Where(move => ids.Contains(move.Id))
            .ToDictionaryAsync(move => move.Id, cancellationToken);
        foreach (var copy in copies)
        {
            copy.FastMove = copy.FastMoveId is { } fast ? moves.GetValueOrDefault(fast) : null;
            copy.ChargedMove1 = copy.ChargedMove1Id is { } charged ? moves.GetValueOrDefault(charged) : null;
            copy.ChargedMove2 = copy.ChargedMove2Id is { } second ? moves.GetValueOrDefault(second) : null;
        }
    }

    internal static IQueryable<CollectionPokemon> Filter(IQueryable<CollectionPokemon> query, string? q, bool shiny, bool lucky, bool shadow)
    {
        var term = q?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
        {
            var dex = int.TryParse(term.TrimStart('#'), out var number) ? number : -1;
            // Npgsql translates lower(...).Contains(...) to a literal substring search.
#pragma warning disable CA1862
            query = query.Where(copy => copy.Form.Dex == dex
                || copy.Form.NameEn.ToLower().Contains(term)
                || (copy.Form.NamePt != null && copy.Form.NamePt.ToLower().Contains(term))
                || copy.Form.Species.NameEn.ToLower().Contains(term)
                || (copy.Form.Species.NamePt != null && copy.Form.Species.NamePt.ToLower().Contains(term))
                || (copy.Nickname != null && copy.Nickname.ToLower().Contains(term)));
#pragma warning restore CA1862
        }

        return query.Where(copy => (!shiny || copy.IsShiny) && (!lucky || copy.IsLucky)
            && (!shadow || copy.Alignment == Alignment.Shadow));
    }

    internal static IOrderedQueryable<CollectionPokemon> Sort(IQueryable<CollectionPokemon> query, string? sort) =>
        (sort switch
        {
            "cp" => query.OrderByDescending(copy => copy.Cp),
            "ivs" => query.OrderByDescending(copy => copy.AttackIv + copy.DefenseIv + copy.StaminaIv),
            "level" => query.OrderByDescending(copy => copy.Level),
            _ => query.OrderBy(copy => copy.CaughtOn == null).ThenByDescending(copy => copy.CaughtOn),
        }).ThenBy(copy => copy.Id);

    private static int BestRank(CollectionRatings? ratings, CollectionPokemon copy) =>
        ratings?.LeaguesFor(copy).Select(rating => rating.Rank).DefaultIfEmpty(int.MaxValue).Min() ?? int.MaxValue;

    internal static CollectionCopy Describe(CollectionPokemon copy, CollectionRatings? ratings) =>
        new(copy.Id, copy.Form.Dex, copy.FormId, copy.Form.NameEn, copy.Form.NamePt, copy.Nickname,
            copy.CostumeSprite ?? copy.Form.Sprite, copy.CostumeSprite is null ? copy.Form.SpriteShiny : null,
            copy.Cp, copy.Level, copy.AttackIv, copy.DefenseIv, copy.StaminaIv, copy.Alignment, copy.IsShiny,
            copy.IsLucky, copy.MegaReady, copy.CaughtOn,
            [.. new[] { copy.FastMove, copy.ChargedMove1, copy.ChargedMove2 }.OfType<MyPoGoCompanion.Data.GameData.Move>()
                .Select(move => new CollectionMove(move.NameEn, move.NamePt))],
            ratings?.LeaguesFor(copy) ?? [], ratings?.RaidFor(copy));

    private static async Task<CollectionRatings?> LoadRatingsAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var cp = await db.CpMultipliers.AsNoTracking().OrderBy(entry => entry.Level).ToArrayAsync(cancellationToken);
        if (cp.Length == 0 || cp.Where((entry, index) => entry.Level != CpMultipliers.LevelAt(index) || entry.Value <= 0).Any())
        {
            return null;
        }

        var forms = await db.Forms.AsNoTracking().ToDictionaryAsync(form => form.Id, cancellationToken);
        var steps = await db.Evolutions.AsNoTracking().ToArrayAsync(cancellationToken);
        var benchmarks = await db.RaidRankings.AsNoTracking().Where(rank => rank.Score > 0).GroupBy(rank => rank.AttackingTypeId)
            .Select(group => new { Type = group.Key, Score = group.Max(rank => rank.Score) })
            .ToDictionaryAsync(entry => entry.Type, entry => entry.Score, cancellationToken);
        return new CollectionRatings(new CpMultipliers(cp.Select(entry => entry.Value)), forms,
            steps.ToLookup(step => step.FromFormId),
            forms.Values.Where(form => form.BaseFormId != null && form.Released && CollectionRatings.Temporary(form))
                .OrderBy(form => form.Id, StringComparer.Ordinal).ToLookup(form => form.BaseFormId!),
            benchmarks);
    }
}
