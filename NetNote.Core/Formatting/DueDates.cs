using System.Globalization;

namespace NetNote.Core.Formatting;

/// <summary>
/// Due dates typed in a to-do: "@today", "@tomorrow", a weekday ("@fri", "@friday": the next one, not today),
/// "@next-week" (next Monday) or a date ("@2027-01-15"). Typing a space after one sets the to-do's due date.
/// </summary>
public static class DueDates
{
    public const string StorageFormat = "yyyy-MM-dd";

    private static readonly string[] Weekdays = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    /// <summary>The date a token stands for (without the "@"), counted from <paramref name="today"/>.</summary>
    public static DateOnly? Parse(string token, DateOnly today)
    {
        var word = token.Trim().ToLowerInvariant();
        switch (word)
        {
            case "today":
                return today;
            case "tomorrow" or "tmr":
                return today.AddDays(1);
            case "next-week" or "nextweek":
                return Next(today, DayOfWeek.Monday);
        }

        // A weekday by its name or its first three letters ("fri", "friday")
        for (var day = 0; day < 7; day++)
        {
            if (word.Length >= 3 && Weekdays[day].StartsWith(word, StringComparison.Ordinal))
                return Next(today, (DayOfWeek)day);
        }

        return DateOnly.TryParseExact(word, StorageFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    /// <summary>The next such weekday after today (a week ahead if today is that day).</summary>
    private static DateOnly Next(DateOnly today, DayOfWeek day)
    {
        var days = ((int)day - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(days == 0 ? 7 : days);
    }

    /// <summary>
    /// Compares the text before and after one keystroke: if the user just typed a space after "@token" that is
    /// a date, returns the date and the text without the token. Otherwise null.
    /// </summary>
    public static (DateOnly Due, string Text)? Detect(string before, string after, DateOnly today)
    {
        if (after.Length != before.Length + 1)
            return null;

        // Where the one new character went
        var at = 0;
        while (at < before.Length && before[at] == after[at])
            at++;
        if (after[at] != ' ' || after.Remove(at, 1) != before)
            return null;

        var start = after.LastIndexOf(' ', Math.Max(0, at - 1)) + 1;
        if (start >= at || after[start] != '@')
            return null;

        if (Parse(after[(start + 1)..at], today) is not { } due)
            return null;

        // Remove "@token " (and a space before it, so "Call Bob @fri " leaves "Call Bob")
        var removeFrom = start > 0 && after[start - 1] == ' ' ? start - 1 : start;
        var text = after.Remove(removeFrom, at + 1 - removeFrom);
        return (due, text);
    }

    /// <summary>How a due date reads: "Today", "Tomorrow", "Yesterday", "Fri" (this week), "Jan 15", "Jan 15, 2028".</summary>
    public static string Describe(DateOnly due, DateOnly today)
    {
        var days = due.DayNumber - today.DayNumber;
        return days switch
        {
            0 => "Today",
            1 => "Tomorrow",
            -1 => "Yesterday",
            > 1 and < 7 => due.ToString("ddd", CultureInfo.CurrentCulture),
            _ when due.Year == today.Year => due.ToString("MMM d", CultureInfo.CurrentCulture),
            _ => due.ToString("MMM d, yyyy", CultureInfo.CurrentCulture)
        };
    }

    public static string ToStorage(DateOnly date) => date.ToString(StorageFormat, CultureInfo.InvariantCulture);

    public static DateOnly? FromStorage(string? text) =>
        text is not null && DateOnly.TryParseExact(text, StorageFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
}
