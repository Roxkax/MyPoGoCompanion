using System.Globalization;
using System.Text;
using MyPoGoCompanion.Api.Pokedex;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

internal sealed class GenieMatcher(IEnumerable<Form> forms, IEnumerable<Costume> costumes, IEnumerable<Move> moves)
{
    private readonly ILookup<int, Form> _forms = forms.ToLookup(form => form.Dex);
    private readonly ILookup<int, Costume> _costumes = costumes.ToLookup(costume => costume.Dex);
    private readonly ILookup<(MoveKind, string), string> _exactMoves = MoveNames(moves, ExactMoveKey);
    private readonly ILookup<(MoveKind, string), string> _moves = MoveNames(moves, value => Key(value, keepPlus: true));

    internal (CollectionPokemon? Pokemon, ImportIssue? Issue) Match(GeniePokemon row, Guid userId, Guid importId)
    {
        var forms = _forms[row.Dex];
        var defaultForm = forms.SingleOrDefault(form => form.IsDefault);
        if (defaultForm is null)
        {
            return (null, ImportIssue.UnknownSpecies);
        }

        var formKey = FormKey(row.Form);
        var costumeKey = Key(row.Costume);
        var matched = formKey is "" or "normal" or "standard" or "default"
            ? [defaultForm]
            : forms.Where(form => FormNames(form, defaultForm).Contains(formKey)).ToArray();
        if (matched.Length > 1)
        {
            return (null, ImportIssue.AmbiguousForm);
        }

        Costume? costume = null;
        if (costumeKey.Length > 0 || matched.Length == 0)
        {
            var token = costumeKey.Length > 0 ? costumeKey : Key(row.Form);
            var candidates = _costumes[row.Dex]
                .Where(entry => token == Key(entry.Code) || token == Key(entry.NameEn) || token == Key(entry.Sprite))
                .ToArray();
            if (candidates.Length == 0)
            {
                return (null, costumeKey.Length > 0 ? ImportIssue.UnknownCostume : ImportIssue.UnknownForm);
            }

            // Some exports put the costume in the form field. In this case the costume identifies its base form.
            var eligible = matched.Length == 0 && costumeKey.Length == 0 ? forms : matched.AsEnumerable();
            var pairs = eligible.SelectMany(form => candidates.Where(entry => entry.FormCode is null ? form.IsDefault
                    : FormNames(form, defaultForm).Contains(FormKey(entry.FormCode))).Select(entry => (form, entry)))
                .ToArray();
            if (pairs.Length != 1)
            {
                return (null, pairs.Length == 0 ? ImportIssue.UnknownCostume : ImportIssue.AmbiguousForm);
            }

            matched = [pairs[0].form];
            costume = pairs[0].entry;
        }

        var fast = MoveId(MoveKind.Fast, row.FastMove);
        var charged = MoveId(MoveKind.Charged, row.ChargedMove);
        var second = MoveId(MoveKind.Charged, row.SecondChargedMove);
        if ((row.FastMove is not null && fast is null) || (row.ChargedMove is not null && charged is null)
            || (row.SecondChargedMove is not null && second is null))
        {
            return (null, ImportIssue.UnknownMove);
        }

        return (new CollectionPokemon
        {
            UserId = userId,
            ImportId = importId,
            FormId = matched[0].Id,
            CostumeSprite = costume?.Sprite,
            Cp = row.Cp,
            AttackIv = row.Attack,
            DefenseIv = row.Defense,
            StaminaIv = row.Stamina,
            Level = row.Level,
            FastMoveId = fast,
            ChargedMove1Id = charged,
            ChargedMove2Id = second,
            Alignment = row.Alignment,
            Nickname = row.Nickname,
            IsShiny = row.Shiny,
            IsLucky = row.Lucky,
            IsFavourite = row.Favourite,
            MegaReady = row.MegaReady,
            Gender = row.Gender,
            CaughtOn = row.CaughtOn,
        }, null);
    }

    internal bool MatchesSpeciesName(GenieRow row, CollectionPokemon copy)
    {
        var name = Key(row.Name);
        return name.Length > 0 && _forms[row.Pokemon!.Dex].Any(form => form.Id == copy.FormId
            && (name == Key(form.Species?.NameEn) || name == Key(form.Species?.NamePt)
                || name == Key(form.NameEn) || name == Key(form.NamePt)));
    }

    private string? MoveId(MoveKind kind, string? name)
    {
        var exact = _exactMoves[(kind, ExactMoveKey(name))].Take(2).ToArray();
        var candidates = exact.Length == 0 ? _moves[(kind, Key(name, keepPlus: true))].Take(2).ToArray() : exact;
        return candidates is [var id] ? id : null;
    }

    private static ILookup<(MoveKind, string), string> MoveNames(IEnumerable<Move> moves, Func<string?, string> key) =>
        moves.SelectMany(move => new[] { key(move.Id), key(move.NameEn), key(move.NamePt) }
            .Distinct().Where(name => name.Length > 0).Select(name => (move.Kind, Name: name, move.Id)))
            .ToLookup(move => (move.Kind, move.Name), move => move.Id);

    private static string ExactMoveKey(string? value) => value?.Trim().ToUpperInvariant() ?? "";

    private static IEnumerable<string> FormNames(Form form, Form defaultForm)
    {
        // The Pokédex hides labels for its default forms. Exports can still name them explicitly.
        yield return FormKey(PokedexNames.LabelEn(form.NameEn, isDefault: false));
        yield return FormKey(PokedexNames.LabelPt(form.NamePt, form.Species?.NamePt, isDefault: false));
        if (form is { Dex: 916, Id: "oinkologne" })
        {
            yield return "male";
        }

        foreach (var (name, baseName) in new[]
        {
            (form.NameEn, defaultForm.NameEn),
            (form.NamePt, defaultForm.NamePt),
            (form.Id, defaultForm.Id),
            (form.GameMasterId, defaultForm.GameMasterId),
        })
        {
            var key = Key(name);
            var prefix = Key(baseName);
            if (key.Length > 0)
            {
                yield return FormKey(key);
                if (prefix.Length > 0 && key.StartsWith(prefix, StringComparison.Ordinal) && key.Length > prefix.Length)
                {
                    yield return FormKey(key[prefix.Length..]);
                }
            }
        }
    }

    private static string FormKey(string? value) => Key(value) switch
    {
        "alola" or "alolanform" => "alolan",
        "galar" or "galarianform" => "galarian",
        "hisui" or "hisuianform" => "hisuian",
        "paldea" or "paldeanform" => "paldean",
        var key => key,
    };

    private static string Key(string? value, bool keepPlus = false)
    {
        if (value is null)
        {
            return "";
        }

        var key = new StringBuilder(value.Length);
        foreach (var character in value.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(character) || (keepPlus && character == '+'))
            {
                key.Append(char.ToLowerInvariant(character));
            }
        }

        return key.ToString();
    }
}
