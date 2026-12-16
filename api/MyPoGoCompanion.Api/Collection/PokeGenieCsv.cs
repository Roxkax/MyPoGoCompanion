using System.Globalization;
using Microsoft.VisualBasic.FileIO;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.Api.Collection;

internal enum ImportIssue
{
    InvalidRow,
    InvalidStats,
    InvalidDetails,
    UnknownSpecies,
    UnknownForm,
    UnknownCostume,
    AmbiguousForm,
    UnknownMove,
}

internal sealed record GeniePokemon(
    int Dex, string? Form, string? Costume, int Cp, int Attack, int Defense, int Stamina,
    decimal Level, string? FastMove, string? ChargedMove, string? SecondChargedMove, Alignment Alignment,
    bool Shiny, bool Lucky, bool Favourite, string? Gender, DateOnly? CaughtOn, string? Nickname, bool MegaReady = false);

internal sealed record GenieRow(int Number, string Name, string? Form, int? Cp, GeniePokemon? Pokemon, ImportIssue? Issue);

internal sealed class PokeGenieCsv : IDisposable
{
    internal const int MaxRows = 20_000;

    private static readonly string[] _requiredColumns = ["Name", "Form", "CP", "Atk IV", "Def IV", "Sta IV", "Level Min"];
    private readonly TextFieldParser _parser;
    private readonly Dictionary<string, int> _columns = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _dexColumn;
    private int _number;

    internal PokeGenieCsv(string text)
    {
        _parser = new TextFieldParser(new StringReader(text.TrimStart('\uFEFF'))) { HasFieldsEnclosedInQuotes = true };
        try
        {
            var newline = text.AsSpan().IndexOfAny('\r', '\n');
            var firstLine = newline >= 0 ? text.AsSpan(0, newline) : text.AsSpan();
            _parser.SetDelimiters(firstLine.Contains(';') ? ";" : ",");
            var header = _parser.ReadFields();
            if (header is null || header.Length > 128)
            {
                throw new InvalidDataException();
            }

            for (var index = 0; index < header.Length; index++)
            {
                if (!_columns.TryAdd(header[index], index))
                {
                    throw new InvalidDataException();
                }
            }

            _dexColumn = _columns.ContainsKey("Pokemon Number") ? "Pokemon Number" : "Pokemon";
            if (!_columns.ContainsKey(_dexColumn) || _requiredColumns.Any(column => !_columns.ContainsKey(column)))
            {
                throw new InvalidDataException();
            }
        }
        catch
        {
            _parser.Dispose();
            throw;
        }
    }

    internal IEnumerable<GenieRow> ReadRows(CancellationToken cancellationToken)
    {
        while (!_parser.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++_number > MaxRows)
            {
                throw new InvalidDataException();
            }

            yield return ReadRow();
        }
    }

    private GenieRow ReadRow()
    {
        string[]? fields;
        try
        {
            fields = _parser.ReadFields();
        }
        catch (MalformedLineException)
        {
            fields = null;
        }

        if (fields is null || fields.Length != _columns.Count)
        {
            return new(_number, "", null, null, null, ImportIssue.InvalidRow);
        }

        string? Field(string name) =>
            _columns.TryGetValue(name, out var index) && fields[index] is { Length: > 0 } value ? value : null;

        var name = Field("Name") ?? "";
        var form = Field("Form");
        var costume = Field("Costume");
        var cp = WholeNumber(Field("CP"));
        var row = new GenieRow(_number, ShortText(name) ?? "", ShortText(costume is null ? form : $"{form} / {costume}".TrimStart(' ', '/')),
            cp, null, ImportIssue.InvalidStats);
        var dex = WholeNumber(Field(_dexColumn));
        var atk = WholeNumber(Field("Atk IV"));
        var def = WholeNumber(Field("Def IV"));
        var sta = WholeNumber(Field("Sta IV"));
        var min = Level(Field("Level Min"));
        var maxText = Field("Level Max");
        var max = maxText is null ? min : Level(maxText);
        if (dex is not > 0 || name.Length is 0 or > 120 || cp is not (>= 10 and <= 20_000)
            || !ValidIv(atk) || !ValidIv(def) || !ValidIv(sta) || min is null || max is null || max < min)
        {
            return row;
        }

        var alignment = Field("Shadow/Purified")?.ToUpperInvariant() switch
        {
            null or "0" or "NORMAL" => Alignment.Normal,
            "1" or "SHADOW" => Alignment.Shadow,
            "2" or "PURIFIED" => Alignment.Purified,
            _ => (Alignment?)null,
        };
        var genderText = Field("Gender")?.ToUpperInvariant();
        var gender = genderText switch
        {
            "♂" or "M" or "MALE" => "male",
            "♀" or "F" or "FEMALE" => "female",
            _ => null,
        };
        var caught = Field("Catch Date");
        var date = ParseDate(caught);
        var shiny = Flag(Field("Shiny"));
        var lucky = Flag(Field("Lucky"));
        var favourite = Flag(Field("Favorite") ?? Field("Favourite"));
        if (alignment is null || (caught is not null && date is null)
            || (gender is null && genderText is not (null or "-" or "GENDERLESS" or "UNKNOWN"))
            || shiny is null || lucky is null || favourite is null)
        {
            return row with { Issue = ImportIssue.InvalidDetails };
        }

        return row with
        {
            Pokemon = new(dex.Value, form, costume, cp.Value, atk!.Value, def!.Value, sta!.Value,
                min.Value, Field("Quick Move"), Field("Charge Move"), Field("Charge Move 2"), alignment.Value,
                shiny.Value, lucky.Value, favourite.Value, gender, date, ShortText(Field("Nickname")),
                WholeNumber(Field("Mega Level")) is >= 1 and <= 3),
            Issue = null,
        };
    }

    private static string? ShortText(string? value) =>
        value is null ? null : string.Concat(value.Where(character => !char.IsControl(character)).Take(120));

    private static int? WholeNumber(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var plain) ? plain
        : value is not null && value.Split(',', ' ', '\u00A0', '\u202F') is [var first, .. var rest]
            && first.Length is >= 1 and <= 3 && rest.Length > 0 && rest.All(part => part.Length == 3)
            && int.TryParse(string.Concat(first, string.Concat(rest)), NumberStyles.None, CultureInfo.InvariantCulture, out var grouped)
            ? grouped : null;

    private static bool ValidIv(int? iv) => iv is >= 0 and <= 15;

    private static decimal? Level(string? value) =>
        decimal.TryParse(value?.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var level)
            && level is >= 1 and <= 51 && level * 2 == decimal.Truncate(level * 2) ? level : null;

    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, ["yyyy-MM-dd", "M/d/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : null;

    private static bool? Flag(string? value) => value?.ToUpperInvariant() switch
    {
        null or "0" or "FALSE" or "NO" => false,
        "TRUE" or "YES" => true,
        _ => WholeNumber(value) is > 0 ? true : null,
    };

    public void Dispose() => _parser.Dispose();
}
