using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NetNote.Core.Import;

/// <summary>
/// Dates in a Notion database export are written in the language of the workspace ("5 de fevereiro de 2024",
/// "February 5, 2024 3:41 PM", "5. Februar 2024"). They become ISO dates ("2024-02-05", with the time
/// "2024-02-05 15:41"), which table formulas understand and which sort correctly. Ranges ("A → B") keep their arrow.
/// </summary>
public static partial class NotionDates
{
    // English, Portuguese, Spanish, French, German, Italian, Dutch
    private static readonly string[][] MonthNames =
    [
        ["january", "janeiro", "enero", "janvier", "januar", "gennaio", "januari"],
        ["february", "fevereiro", "febrero", "fevrier", "februar", "febbraio", "februari"],
        ["march", "marco", "marzo", "mars", "marz", "marzo", "maart"],
        ["april", "abril", "abril", "avril", "april", "aprile", "april"],
        ["may", "maio", "mayo", "mai", "mai", "maggio", "mei"],
        ["june", "junho", "junio", "juin", "juni", "giugno", "juni"],
        ["july", "julho", "julio", "juillet", "juli", "luglio", "juli"],
        ["august", "agosto", "agosto", "aout", "august", "agosto", "augustus"],
        ["september", "setembro", "septiembre", "septembre", "september", "settembre", "september"],
        ["october", "outubro", "octubre", "octobre", "oktober", "ottobre", "oktober"],
        ["november", "novembro", "noviembre", "novembre", "november", "novembre", "november"],
        ["december", "dezembro", "diciembre", "decembre", "dezember", "dicembre", "december"]
    ];

    // Names (without accents) and their three-letter forms, when those mean one month in every language
    private static readonly Dictionary<string, int> Months = BuildMonths();

    private static Dictionary<string, int> BuildMonths()
    {
        var months = new Dictionary<string, int>();
        for (var m = 0; m < 12; m++)
            foreach (var name in MonthNames[m])
                months[name] = m + 1;

        var short3 = new Dictionary<string, int?>();
        for (var m = 0; m < 12; m++)
            foreach (var name in MonthNames[m])
            {
                var key = name[..3];
                short3[key] = short3.TryGetValue(key, out var seen) && seen != m + 1 ? null : m + 1;
            }

        foreach (var (key, month) in short3)
            if (month is { } value)
                months.TryAdd(key, value);
        months["sept"] = 9; // the usual short forms with four letters
        months["set"] = 9;
        return months;
    }

    /// <summary>
    /// Converts a cell holding one date or a range of dates. False (and <paramref name="converted"/> unchanged)
    /// when the cell isn't a date Notion wrote in words or in year-first numbers.
    /// </summary>
    public static bool TryConvert(string text, out string converted)
    {
        converted = text;
        var parts = text.Split(" → ");
        if (parts.Length > 2)
            return false;

        var result = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!TryOne(parts[i], out result[i]))
                return false;

        converted = string.Join(" → ", result);
        return true;
    }

    private static bool TryOne(string text, out string iso)
    {
        iso = "";
        var s = Spaces().Replace(text.Replace(',', ' '), " ").Trim();

        int day, month, year;
        Match match;
        if ((match = DayFirst().Match(s)).Success)
        {
            month = MonthOf(match.Groups["m"].Value);
            (day, year) = (int.Parse(match.Groups["d"].Value), int.Parse(match.Groups["y"].Value));
        }
        else if ((match = MonthFirst().Match(s)).Success)
        {
            month = MonthOf(match.Groups["m"].Value);
            (day, year) = (int.Parse(match.Groups["d"].Value), int.Parse(match.Groups["y"].Value));
        }
        else if ((match = YearFirst().Match(s)).Success)
        {
            (month, day, year) = (int.Parse(match.Groups["m"].Value), int.Parse(match.Groups["d"].Value), int.Parse(match.Groups["y"].Value));
        }
        else
        {
            return false;
        }

        if (month is < 1 or > 12 || day < 1 || year < 1 || day > DateTime.DaysInMonth(year, month))
            return false;

        var date = new DateOnly(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!match.Groups["h"].Success)
        {
            iso = date;
            return true;
        }

        var hour = int.Parse(match.Groups["h"].Value);
        var minute = int.Parse(match.Groups["min"].Value);
        if (match.Groups["ap"].Success)
        {
            if (hour is < 1 or > 12)
                return false;
            hour = hour % 12 + (char.ToLowerInvariant(match.Groups["ap"].Value[0]) == 'p' ? 12 : 0);
        }

        if (hour > 23 || minute > 59)
            return false;

        iso = $"{date} {hour:00}:{minute:00}";
        return true;
    }

    private static int MonthOf(string name) => Months.GetValueOrDefault(WithoutAccents(name));

    private static string WithoutAccents(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }

    private const string Time = @"(?:\s+(?<h>\d{1,2}):(?<min>\d{2})(?:\s*(?<ap>[aApP])\.?[mM]\.?)?)?";

    // 5 de fevereiro de 2024 · 5 février 2024 · 5. Februar 2024 · 1st March 2024
    [GeneratedRegex(@"^(?<d>\d{1,2})(?:º|\.|er|st|nd|rd|th)?\s+(?:de\s+)?(?<m>\p{L}+)\.?\s+(?:de\s+)?(?<y>\d{4})" + Time + "$")]
    private static partial Regex DayFirst();

    // February 5, 2024 · Feb 5th 2024
    [GeneratedRegex(@"^(?<m>\p{L}+)\.?\s+(?<d>\d{1,2})(?:st|nd|rd|th)?\s+(?<y>\d{4})" + Time + "$")]
    private static partial Regex MonthFirst();

    // 2024/02/05 · 2024.02.05
    [GeneratedRegex(@"^(?<y>\d{4})[/.](?<m>\d{1,2})[/.](?<d>\d{1,2})" + Time + "$")]
    private static partial Regex YearFirst();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
