using System.Globalization;
using System.Text;

namespace NetNote.Core.Formulas;

/// <summary>
/// Spreadsheet-style formulas in table cells. A cell whose text starts with "=" is a formula:
/// <c>=A2*B2</c>, <c>=SUM(C2:C10)</c>, <c>=IF(D2&gt;100, "over", "ok")</c>. Columns are letters (A = first),
/// rows are numbers (1 = first row, the header). Other cells are values: numbers ("12", "$40", "15%"),
/// TRUE/FALSE, or text.
/// <para>
/// Formats carry over like in a spreadsheet: a formula on "$40" cells shows dollars ("$240.00"), one on
/// "15%" cells shows a percentage.
/// </para>
/// <para>
/// It's a small calculator, not a scripting language: formulas can only work on cells and call the functions
/// below, so a table can never run anything. Errors show in the cell instead of a result.
/// </para>
/// </summary>
public static partial class FormulaEngine
{
    public const string RefError = "#REF!";      // a cell outside the table, or a broken reference
    public const string CycleError = "#CYCLE!";  // cells that depend on each other
    public const string DivError = "#DIV/0!";
    public const string NameError = "#NAME?";    // an unknown function
    public const string ValueError = "#VALUE!";  // text where a number was needed, or a wrong number of arguments
    public const string SyntaxError = "#ERROR!"; // a formula that can't be read
    public const string NotFoundError = "#N/A";  // a lookup that found nothing

    /// <summary>Every function, by group (the formula bar lists them).</summary>
    public static readonly IReadOnlyList<(string Group, string[] Names)> FunctionGroups =
    [
        ("Math", ["SUM", "AVERAGE", "MIN", "MAX", "MEDIAN", "COUNT", "COUNTA", "COUNTBLANK", "ROUND", "ROUNDUP", "ROUNDDOWN",
            "INT", "ABS", "MOD", "POWER", "SQRT"]),
        ("Logic", ["IF", "AND", "OR", "NOT"]),
        ("Conditional", ["SUMIF", "COUNTIF", "AVERAGEIF"]),
        ("Lookup", ["VLOOKUP", "XLOOKUP", "MATCH", "INDEX"]),
        ("Text", ["CONCAT", "LEN", "LEFT", "RIGHT", "MID", "UPPER", "LOWER", "TRIM"]),
        ("Dates", ["TODAY", "DATE", "DAYS", "YEAR", "MONTH", "DAY"])
    ];

    public static readonly IReadOnlyList<string> Functions = FunctionGroups.SelectMany(g => g.Names).ToList();

    // Currency symbols a cell may start or end with
    private const string CurrencySymbols = "$€£¥";

    public static bool IsFormula(string? text) => text is { Length: > 1 } && text[0] == '=';

    /// <summary>What every cell shows: formulas are replaced by their result (or an error), other cells stay.</summary>
    /// <param name="today">For TODAY(); the local date when not given.</param>
    public static string[][] Evaluate(string[][] rows, DateOnly? today = null)
    {
        var sheet = new Sheet(rows, today ?? DateOnly.FromDateTime(DateTime.Now));
        return rows.Select((row, r) => row.Select((cell, c) => IsFormula(cell) ? Format(sheet.ValueOf(r, c)) : cell).ToArray()).ToArray();
    }

    /// <summary>
    /// Rewrites the cell references of a formula after rows or columns moved: each maps an old index (from 0) to
    /// its new one, or to null when that row/column was deleted (the reference becomes #REF!, like a spreadsheet).
    /// Text in quotes and function names are left alone.
    /// </summary>
    public static string RemapReferences(string formula, Func<int, int?> row, Func<int, int?> column)
    {
        if (!IsFormula(formula))
            return formula;

        var result = new StringBuilder(formula.Length);
        var i = 0;
        while (i < formula.Length)
        {
            var ch = formula[i];
            if (ch == '"')
            {
                // A string: copied as is, up to its closing quote ("" inside is a quote)
                var end = i + 1;
                while (end < formula.Length && !(formula[end] == '"' && (end + 1 >= formula.Length || formula[end + 1] != '"')))
                    end += formula[end] == '"' ? 2 : 1;
                end = Math.Min(end + 1, formula.Length);
                result.Append(formula, i, end - i);
                i = end;
                continue;
            }

            if (!char.IsAsciiLetterOrDigit(ch))
            {
                result.Append(ch);
                i++;
                continue;
            }

            // A word: a cell reference ("B12") unless it's a function name (followed by "(") or something else
            var start = i;
            while (i < formula.Length && char.IsAsciiLetterOrDigit(formula[i]))
                i++;
            var word = formula[start..i];
            var next = i;
            while (next < formula.Length && formula[next] == ' ')
                next++;
            var isFunction = next < formula.Length && formula[next] == '(';

            if (isFunction || !TryParseCell(word, out var r, out var c))
            {
                result.Append(word);
                continue;
            }

            result.Append(row(r) is { } newRow && column(c) is { } newColumn
                ? ColumnName(newColumn) + (newRow + 1)
                : RefError);
        }

        return result.ToString();
    }

    /// <summary>
    /// The cells a formula uses, as ranges (a single cell is a range of one), rows and columns from 0. For
    /// outlining them while the formula is edited. Text in quotes and function names don't count.
    /// </summary>
    public static IReadOnlyList<(int Row1, int Column1, int Row2, int Column2)> ReferencedRanges(string formula)
    {
        if (!IsFormula(formula))
            return [];

        // Blank out strings (keeping positions), then find "B2" and "B2:C9" that aren't followed by "("
        var plain = StringLiteral().Replace(formula, m => new string(' ', m.Length));
        var ranges = new List<(int, int, int, int)>();
        foreach (System.Text.RegularExpressions.Match m in CellOrRange().Matches(plain))
        {
            if (!TryParseCell(m.Groups[1].Value, out var r1, out var c1))
                continue;
            var (r2, c2) = (r1, c1);
            if (m.Groups[2].Success && !TryParseCell(m.Groups[2].Value, out r2, out c2))
                continue;
            ranges.Add((Math.Min(r1, r2), Math.Min(c1, c2), Math.Max(r1, r2), Math.Max(c1, c2)));
        }

        return ranges;
    }

    [System.Text.RegularExpressions.GeneratedRegex("\"(?:[^\"]|\"\")*\"?")]
    private static partial System.Text.RegularExpressions.Regex StringLiteral();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![A-Za-z0-9])([A-Za-z]{1,3}[0-9]+)(?:\s*:\s*([A-Za-z]{1,3}[0-9]+))?(?![A-Za-z0-9]|\s*\()")]
    private static partial System.Text.RegularExpressions.Regex CellOrRange();

    // "B12" → row 11, column 1 (both from 0); at most three letters, like the formulas themselves
    private static bool TryParseCell(string word, out int row, out int column)
    {
        row = column = -1;
        var letters = 0;
        while (letters < word.Length && char.IsAsciiLetter(word[letters]))
            letters++;
        if (letters == 0 || letters > 3 || letters == word.Length || !int.TryParse(word[letters..], out var number) || number < 1)
            return false;

        column = 0;
        foreach (var c in word[..letters].ToUpperInvariant())
            column = column * 26 + (c - 'A' + 1);
        column--;
        row = number - 1;
        return true;
    }

    /// <summary>Column letters as in a spreadsheet: 0 → "A", 25 → "Z", 26 → "AA".</summary>
    public static string ColumnName(int index)
    {
        var name = "";
        for (var i = index + 1; i > 0; i = (i - 1) / 26)
            name = (char)('A' + (i - 1) % 26) + name;
        return name;
    }

    /// <summary>A number as a cell shows it: no trailing zeros, at most 10 decimals, invariant (1.5, not 1,5).</summary>
    public static string FormatNumber(double value) =>
        double.IsFinite(value) ? Math.Round(value, 10).ToString("0.##########", CultureInfo.InvariantCulture) : DivError;

    /// <summary>A cell's text as a plain number, if it is one ("12", "-3.5", "1e3", " 7 ").</summary>
    public static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// A cell's text as a number, formats included: "12", "$1,240.50", "15%" (0.15), "12 €". For sorting and formulas.
    /// </summary>
    public static bool TryValue(string text, out double value)
    {
        if (ParseLiteral(text) is { IsNumber: true } parsed)
        {
            value = parsed.Number;
            return true;
        }

        value = 0;
        return false;
    }

    private static string Format(Value value)
    {
        if (value.Error is not null)
            return value.Error;
        if (value.Text is not null)
            return value.Text;
        if (value.IsEmpty)
            return "";
        if (value.IsBool)
            return value.Number != 0 ? "TRUE" : "FALSE";
        if (!double.IsFinite(value.Number))
            return DivError;

        return value.Format switch
        {
            { Kind: 'd' } => DateOnly.FromDayNumber((int)Math.Clamp(Math.Floor(value.Number), 0, DateOnly.MaxValue.DayNumber))
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            { Kind: '%' } => FormatNumber(value.Number * 100) + "%",
            { Kind: '$' } f => FormatCurrency(value.Number, f),
            _ => FormatNumber(value.Number)
        };
    }

    private static string FormatCurrency(double number, NumberFormat format)
    {
        var amount = Math.Abs(number).ToString("#,##0.00", CultureInfo.InvariantCulture);
        var sign = number < 0 ? "-" : "";
        return format.Prefix ? $"{sign}{format.Symbol}{amount}" : $"{sign}{amount} {format.Symbol}";
    }

    // ---------- Values ----------

    /// <summary>How a number shows: '%' (a percentage) or '$' (money, with its symbol before or after).</summary>
    private readonly record struct NumberFormat(char Kind, string Symbol = "", bool Prefix = true)
    {
        public static readonly NumberFormat Percent = new('%');
        public static readonly NumberFormat Date = new('d'); // the number is a day (DateOnly.DayNumber)
    }

    /// <summary>A number (maybe formatted), TRUE/FALSE, a text, an empty cell, or an error.</summary>
    private readonly record struct Value(
        double Number, string? Text = null, string? Error = null, bool IsEmpty = false, bool IsBool = false,
        NumberFormat? Format = null)
    {
        public static Value Fail(string error) => new(0, Error: error);
        public static Value Bool(bool value) => new(value ? 1 : 0, IsBool: true);
        public static readonly Value Empty = new(0, IsEmpty: true);

        public bool IsNumber => Error is null && Text is null && !IsEmpty && !IsBool;
    }

    /// <summary>What a non-formula cell holds: empty, a number (with its format), TRUE/FALSE, or text.</summary>
    private static Value ParseLiteral(string text)
    {
        var t = text.Trim();
        if (t.Length == 0)
            return Value.Empty;
        if (TryNumber(t, out var plain))
            return new Value(plain);
        if (t.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
            return Value.Bool(true);
        if (t.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            return Value.Bool(false);

        // "2027-01-15": a date
        if (t.Length == 10 && DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return new Value(date.DayNumber, Format: NumberFormat.Date);

        // "15%"
        if (t.EndsWith('%') && TryNumber(t[..^1], out var percent))
            return new Value(percent / 100, Format: NumberFormat.Percent);

        // "$1,240.50", "-$5", "$-5", "12 €", "12€"
        var negative = t.StartsWith('-');
        var rest = negative ? t[1..].TrimStart() : t;
        string? symbol = null;
        var prefix = true;
        if (rest.Length > 1 && CurrencySymbols.Contains(rest[0]))
        {
            symbol = rest[..1];
            rest = rest[1..].Trim();
        }
        else if (rest.Length > 1 && CurrencySymbols.Contains(rest[^1]))
        {
            symbol = rest[^1..];
            prefix = false;
            rest = rest[..^1].Trim();
        }

        if (symbol is not null && rest.Length > 0 && !rest.Contains(' ')
            && double.TryParse(rest, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var amount))
            return new Value(negative ? -amount : amount, Format: new NumberFormat('$', symbol, prefix));

        return new Value(0, Text: text);
    }

    // ---------- Evaluation ----------

    private sealed class Sheet(string[][] rows, DateOnly today)
    {
        public DateOnly Today { get; } = today;

        private readonly Dictionary<(int, int), Value> _done = [];
        private readonly HashSet<(int, int)> _inProgress = [];

        public Value ValueOf(int row, int column)
        {
            if (row < 0 || row >= rows.Length || column < 0 || column >= rows[row].Length)
                return Value.Fail(RefError);

            var key = (row, column);
            if (_done.TryGetValue(key, out var done))
                return done;
            if (!_inProgress.Add(key))
                return Value.Fail(CycleError); // this cell is already being worked out higher up: a loop

            var text = rows[row][column];
            Value value;
            if (IsFormula(text))
            {
                try
                {
                    value = new Parser(text[1..], this).ParseFormula();
                }
                catch (FormatException)
                {
                    value = Value.Fail(SyntaxError);
                }
            }
            else
            {
                value = ParseLiteral(text);
            }

            _inProgress.Remove(key);
            _done[key] = value;
            return value;
        }
    }

    /// <summary>
    /// Recursive descent, loosest first: comparison (= &lt;&gt; &lt; &gt; &lt;= &gt;=), then &amp; (join text),
    /// then + -, then * /, then a factor (a number, "text", a cell, a function, or a bracket).
    /// </summary>
    /// <remarks>
    /// Errors are values, not exceptions: both branches of an IF are worked out, and the one not taken can
    /// fail (a division by zero) without affecting the result.
    /// </remarks>
    private sealed class Parser(string text, Sheet sheet)
    {
        private int _at;

        public Value ParseFormula()
        {
            var value = Comparison();
            SkipSpaces();
            if (_at < text.Length)
                throw new FormatException();
            return value;
        }

        private Value Comparison()
        {
            var left = Concatenation();
            SkipSpaces();
            if (ComparisonOperator() is not { } op)
                return left;

            var right = Concatenation();
            if (left.Error is not null)
                return left;
            if (right.Error is not null)
                return right;

            var order = Compare(left, right);
            return Value.Bool(op switch
            {
                "=" => order == 0,
                "<>" => order != 0,
                "<" => order < 0,
                ">" => order > 0,
                "<=" => order <= 0,
                _ => order >= 0
            });
        }

        private string? ComparisonOperator()
        {
            foreach (var op in (string[])["<>", "<=", ">=", "=", "<", ">"])
            {
                if (string.CompareOrdinal(text, _at, op, 0, op.Length) == 0)
                {
                    _at += op.Length;
                    return op;
                }
            }

            return null;
        }

        private Value Concatenation()
        {
            var value = Expression();
            while (TryEat('&'))
            {
                var right = Expression();
                if (value.Error is not null)
                    continue;
                value = right.Error is not null ? right : new Value(0, Text: Format(value) + Format(right));
            }

            return value;
        }

        private Value Expression()
        {
            var value = Term();
            while (TryEat('+') || TryEat('-'))
            {
                var op = text[_at - 1];
                var right = Term();
                value = Arithmetic(value, right, op);
            }

            return value;
        }

        private Value Term()
        {
            var value = Factor();
            while (TryEat('*') || TryEat('/'))
            {
                var op = text[_at - 1];
                var right = Factor();
                value = Arithmetic(value, right, op);
            }

            return value;
        }

        private Value Factor()
        {
            SkipSpaces();
            if (TryEat('-'))
                return Arithmetic(new Value(0), Factor(), '-');
            if (TryEat('+'))
                return Factor();

            if (TryEat('('))
            {
                var inner = Comparison();
                Expect(')');
                return inner;
            }

            if (_at < text.Length && text[_at] == '"')
                return new Value(0, Text: StringLiteral());

            if (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.'))
            {
                var number = Number();
                return TryEat('%') ? new Value(number / 100, Format: NumberFormat.Percent) : new Value(number);
            }

            var word = Word();
            if (word.Length == 0)
                throw new FormatException();

            SkipSpaces();
            if (TryEat('('))
                return Function(word.ToUpperInvariant());

            if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
                return Value.Bool(true);
            if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
                return Value.Bool(false);

            // A cell: "B3". A lone range ("B2:B4") only makes sense inside a function.
            if (!TryCell(word, out var row, out var column))
                return Value.Fail(NameError);
            SkipSpaces();
            if (_at < text.Length && text[_at] == ':')
                throw new FormatException();

            var cell = sheet.ValueOf(row, column);
            return cell.IsEmpty ? new Value(0) : cell;
        }

        private Value Function(string name)
        {
            // Arguments: expressions or ranges (a range gives every cell in it, row by row, and its shape)
            var args = new List<List<Value>>();
            var shapes = new List<(int Rows, int Columns)>();
            SkipSpaces();
            if (!TryEat(')'))
            {
                do
                {
                    args.Add(Argument(out var shape));
                    shapes.Add(shape);
                } while (TryEat(','));
                Expect(')');
            }

            return name switch
            {
                "IF" => If(args),
                "SUMIF" or "COUNTIF" or "AVERAGEIF" => CountOrSumIf(name, args),
                "CONCAT" => Concat(args),
                "VLOOKUP" or "XLOOKUP" or "MATCH" or "INDEX" => Lookup(name, args, shapes),
                "LEN" or "LEFT" or "RIGHT" or "MID" or "UPPER" or "LOWER" or "TRIM" => TextFunction(name, args),
                "TODAY" or "DATE" or "DAYS" or "YEAR" or "MONTH" or "DAY" => DateFunction(name, args),
                "COUNTA" => new Value(args.SelectMany(a => a).Count(v => !v.IsEmpty)),
                "COUNTBLANK" => new Value(args.SelectMany(a => a).Count(v => v.IsEmpty || v.Text == "")),
                _ => Aggregate(name, args.SelectMany(a => a).ToList())
            };
        }

        // One value per argument, or null if an argument is a range or missing
        private static Value[]? Singles(List<List<Value>> args, int min, int max)
        {
            if (args.Count < min || args.Count > max || args.Any(a => a.Count != 1))
                return null;
            return args.Select(a => a[0].IsEmpty ? new Value(0) : a[0]).ToArray();
        }

        private static Value? FirstError(IEnumerable<Value> values) =>
            values.FirstOrDefault(v => v.Error is not null) is { Error: not null } failed ? failed : null;

        private Value DateFunction(string name, List<List<Value>> args)
        {
            if (name == "TODAY")
                return args.Count == 0 ? new Value(sheet.Today.DayNumber, Format: NumberFormat.Date) : Value.Fail(ValueError);

            var counts = name switch { "DATE" => 3, "DAYS" => 2, _ => 1 };
            if (Singles(args, counts, counts) is not { } v)
                return Value.Fail(ValueError);
            if (FirstError(v) is { } error)
                return error;
            if (v.Any(x => x.Text is not null))
                return Value.Fail(ValueError);

            try
            {
                if (name == "DATE")
                    return new Value(new DateOnly((int)v[0].Number, (int)v[1].Number, (int)v[2].Number).DayNumber, Format: NumberFormat.Date);
                if (name == "DAYS")
                    return new Value(Math.Floor(v[0].Number) - Math.Floor(v[1].Number));

                var date = DateOnly.FromDayNumber((int)Math.Floor(v[0].Number));
                return new Value(name switch { "YEAR" => date.Year, "MONTH" => date.Month, _ => date.Day });
            }
            catch (ArgumentOutOfRangeException)
            {
                return Value.Fail(ValueError);
            }
        }

        private static Value TextFunction(string name, List<List<Value>> args)
        {
            var (min, max) = name switch { "LEFT" or "RIGHT" => (1, 2), "MID" => (3, 3), _ => (1, 1) };
            if (Singles(args, min, max) is not { } v)
                return Value.Fail(ValueError);
            if (FirstError(v) is { } error)
                return error;

            var text = v[0].IsEmpty ? "" : Format(v[0]);
            int Count(int i, int fallback) => i < v.Length ? (int)Math.Max(0, v[i].Number) : fallback;
            return name switch
            {
                "LEN" => new Value(text.Length),
                "UPPER" => new Value(0, Text: text.ToUpperInvariant()),
                "LOWER" => new Value(0, Text: text.ToLowerInvariant()),
                "TRIM" => new Value(0, Text: string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries))),
                "LEFT" => new Value(0, Text: text[..Math.Min(text.Length, Count(1, 1))]),
                "RIGHT" => new Value(0, Text: text[^Math.Min(text.Length, Count(1, 1))..]),
                _ => MidOf(text, (int)v[1].Number, Count(2, 0))
            };
        }

        private static Value MidOf(string text, int start, int length)
        {
            if (start < 1)
                return Value.Fail(ValueError);
            var from = Math.Min(text.Length, start - 1);
            return new Value(0, Text: text.Substring(from, Math.Min(length, text.Length - from)));
        }

        /// <summary>
        /// VLOOKUP(value, table, column) and XLOOKUP(value, look in, return from[, if not found]): exact matches
        /// (text in any case). MATCH(value, range): the position (from 1). INDEX(range, row[, column]).
        /// </summary>
        private static Value Lookup(string name, List<List<Value>> args, List<(int Rows, int Columns)> shapes)
        {
            static bool Same(Value cell, Value wanted) => !cell.IsEmpty && cell.Error is null && Compare(cell, wanted) == 0;

            switch (name)
            {
                case "VLOOKUP" when args.Count is 3 or 4 && args[0].Count == 1 && args[2].Count == 1:
                {
                    var (rows, columns) = shapes[1];
                    var column = (int)args[2][0].Number;
                    if (column < 1 || column > columns)
                        return Value.Fail(RefError);
                    for (var r = 0; r < rows; r++)
                        if (Same(args[1][r * columns], args[0][0]))
                            return Found(args[1][r * columns + column - 1]);
                    return Value.Fail(NotFoundError);
                }
                case "XLOOKUP" when args.Count is 3 or 4 && args[0].Count == 1:
                {
                    if (args[1].Count != args[2].Count)
                        return Value.Fail(ValueError);
                    for (var i = 0; i < args[1].Count; i++)
                        if (Same(args[1][i], args[0][0]))
                            return Found(args[2][i]);
                    return args.Count == 4 && args[3].Count == 1 ? Found(args[3][0]) : Value.Fail(NotFoundError);
                }
                case "MATCH" when args.Count is 2 or 3 && args[0].Count == 1:
                {
                    for (var i = 0; i < args[1].Count; i++)
                        if (Same(args[1][i], args[0][0]))
                            return new Value(i + 1);
                    return Value.Fail(NotFoundError);
                }
                case "INDEX" when args.Count is 2 or 3 && args[1].Count == 1 && (args.Count == 2 || args[2].Count == 1):
                {
                    var (rows, columns) = shapes[0];
                    var row = (int)args[1][0].Number;
                    var column = args.Count == 3 ? (int)args[2][0].Number : 1;
                    if (rows == 1 && args.Count == 2) // INDEX(A1:E1, 3): the third of a row
                        (row, column) = (1, row);
                    if (row < 1 || row > rows || column < 1 || column > columns)
                        return Value.Fail(RefError);
                    return Found(args[0][(row - 1) * columns + column - 1]);
                }
                default:
                    return Value.Fail(ValueError);
            }

            static Value Found(Value value) => value.IsEmpty ? new Value(0, Text: "") : value;
        }

        private static Value If(List<List<Value>> args)
        {
            if (args.Count is < 2 or > 3 || args.Any(a => a.Count != 1))
                return Value.Fail(ValueError);

            var condition = args[0][0];
            if (condition.Error is not null)
                return condition;
            if (Truth(condition) is not { } isTrue)
                return Value.Fail(ValueError);

            var chosen = isTrue ? args[1][0] : args.Count == 3 ? args[2][0] : Value.Bool(false);
            return chosen.IsEmpty ? new Value(0) : chosen;
        }

        // SUMIF(range, criterion[, sum range]) and COUNTIF(range, criterion)
        private static Value CountOrSumIf(string name, List<List<Value>> args)
        {
            var isSum = name is "SUMIF" or "AVERAGEIF";
            if (args.Count < 2 || args.Count > (isSum ? 3 : 2) || args[1].Count != 1)
                return Value.Fail(ValueError);

            var range = args[0];
            var criterion = args[1][0];
            if (criterion.Error is not null)
                return criterion;

            var sumRange = args.Count == 3 ? args[2] : range;
            if (sumRange.Count != range.Count)
                return Value.Fail(ValueError);

            var count = 0;
            var sum = 0.0;
            NumberFormat? format = null;
            for (var i = 0; i < range.Count; i++)
            {
                if (!Matches(range[i], criterion))
                    continue;
                count++;
                if (sumRange[i] is { IsNumber: true } number)
                {
                    sum += number.Number;
                    format ??= number.Format;
                }
                else if (sumRange[i].Error is not null && isSum)
                {
                    return sumRange[i];
                }
            }

            return name switch
            {
                "SUMIF" => new Value(sum, Format: format),
                "AVERAGEIF" => count == 0 ? Value.Fail(DivError) : new Value(sum / count, Format: format),
                _ => new Value(count)
            };
        }

        private static Value Concat(List<List<Value>> args)
        {
            var all = args.SelectMany(a => a).ToList();
            if (all.FirstOrDefault(v => v.Error is not null) is { Error: not null } failed)
                return failed;

            var joined = new StringBuilder();
            foreach (var value in all)
                joined.Append(Format(value));
            return new Value(0, Text: joined.ToString());
        }

        private static Value Aggregate(string name, List<Value> values)
        {
            if (values.FirstOrDefault(v => v.Error is not null) is { Error: not null } failed)
                return failed;

            // Like a spreadsheet: text and empty cells in a range are skipped by these functions
            var numbers = values.Where(v => v.IsNumber).ToList();
            var format = numbers.FirstOrDefault(v => v.Format is not null).Format;
            var plain = numbers.Select(v => v.Number).ToList();
            Value Formatted(double n) => new(n, Format: format);

            return name switch
            {
                "SUM" => Formatted(plain.Sum()),
                "AVERAGE" or "AVG" => plain.Count == 0 ? Value.Fail(DivError) : Formatted(plain.Average()),
                "MIN" => Formatted(plain.Count == 0 ? 0 : plain.Min()),
                "MAX" => Formatted(plain.Count == 0 ? 0 : plain.Max()),
                "COUNT" => new Value(plain.Count),
                "ABS" when plain.Count == 1 => Formatted(Math.Abs(plain[0])),
                "MEDIAN" => plain.Count == 0 ? Value.Fail(ValueError) : Formatted(Median(plain)),
                "INT" when plain.Count == 1 => Formatted(Math.Floor(plain[0])),
                "SQRT" when plain.Count == 1 => plain[0] < 0 ? Value.Fail(ValueError) : new Value(Math.Sqrt(plain[0])),
                "POWER" when plain.Count == 2 => new Value(Math.Pow(plain[0], plain[1])),
                "MOD" when plain.Count == 2 => plain[1] == 0 ? Value.Fail(DivError)
                    : new Value(plain[0] - plain[1] * Math.Floor(plain[0] / plain[1])),
                "ROUNDUP" or "ROUNDDOWN" when plain.Count is 1 or 2 => Formatted(RoundAway(plain[0],
                    (int)Math.Clamp(plain.ElementAtOrDefault(1), 0, 10), up: name == "ROUNDUP")),
                "INT" or "SQRT" or "POWER" or "MOD" or "ROUNDUP" or "ROUNDDOWN" => Value.Fail(ValueError),
                "ROUND" when plain.Count is 1 or 2 =>
                    new Value(Math.Round(plain[0], (int)Math.Clamp(plain.ElementAtOrDefault(1), 0, 10), MidpointRounding.AwayFromZero),
                        Format: numbers[0].Format),
                "AND" or "OR" or "NOT" => Logic(name, values),
                "ABS" or "ROUND" => Value.Fail(ValueError),
                _ => Value.Fail(NameError)
            };
        }

        private static double Median(List<double> values)
        {
            var sorted = values.Order().ToList();
            var middle = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
        }

        // ROUNDUP: away from zero; ROUNDDOWN: towards zero (like a spreadsheet)
        private static double RoundAway(double value, int digits, bool up)
        {
            var scale = Math.Pow(10, digits);
            var scaled = Math.Abs(value) * scale;
            var rounded = (up ? Math.Ceiling(Math.Round(scaled, 9)) : Math.Floor(Math.Round(scaled, 9))) / scale;
            return Math.Sign(value) * rounded;
        }

        private static Value Logic(string name, List<Value> values)
        {
            var truths = values.Where(v => !v.IsEmpty && v.Text is null).Select(Truth).ToList();
            if (truths.Count == 0 || (name == "NOT" && values.Count != 1))
                return Value.Fail(ValueError);

            return Value.Bool(name switch
            {
                "AND" => truths.All(t => t == true),
                "OR" => truths.Any(t => t == true),
                _ => truths[0] != true
            });
        }

        // TRUE/FALSE, or a number (0 = false); text has no truth
        private static bool? Truth(Value value) =>
            value.Text is not null ? null : value.Number != 0;

        /// <summary>
        /// A cell against a SUMIF/COUNTIF criterion: a number or text (equal, any case), or text starting with a
        /// comparison: "&gt;100", "&lt;&gt;Done", "&lt;=0".
        /// </summary>
        private static bool Matches(Value cell, Value criterion)
        {
            if (cell.Error is not null)
                return false;
            if (criterion.Text is not { } rule)
                return Compare(cell, criterion) == 0 && !cell.IsEmpty;

            var op = "=";
            foreach (var candidate in (string[])["<>", "<=", ">=", "=", "<", ">"])
            {
                if (rule.StartsWith(candidate, StringComparison.Ordinal))
                {
                    op = candidate;
                    rule = rule[candidate.Length..];
                    break;
                }
            }

            var target = ParseLiteral(rule);
            if (target.IsEmpty)
                return op == "=" ? cell.IsEmpty : !cell.IsEmpty;

            // Text against a number (or the other way round) never matches, except for "not equal"
            if (cell.IsNumber != target.IsNumber && !(cell.IsBool && target.IsBool))
                return op == "<>";

            var order = Compare(cell, target);
            return op switch
            {
                "=" => order == 0,
                "<>" => order != 0,
                "<" => order < 0,
                ">" => order > 0,
                "<=" => order <= 0,
                _ => order >= 0
            };
        }

        /// <summary>Numbers by size, text by letters (any case); numbers come before text. Empty is 0 or "".</summary>
        private static int Compare(Value left, Value right)
        {
            var leftText = left.Text ?? (left.IsEmpty && right.Text is not null ? "" : null);
            var rightText = right.Text ?? (right.IsEmpty && left.Text is not null ? "" : null);

            return (leftText, rightText) switch
            {
                (null, null) => left.Number.CompareTo(right.Number),
                (null, _) => -1,
                (_, null) => 1,
                _ => string.Compare(leftText, rightText, StringComparison.OrdinalIgnoreCase)
            };
        }

        private List<Value> Argument(out (int Rows, int Columns) shape)
        {
            shape = (1, 1);
            SkipSpaces();
            var start = _at;
            var first = Word();
            SkipSpaces();
            if (TryCell(first, out var r1, out var c1) && TryEat(':'))
            {
                SkipSpaces();
                if (!TryCell(Word(), out var r2, out var c2))
                    throw new FormatException();

                shape = (Math.Abs(r2 - r1) + 1, Math.Abs(c2 - c1) + 1);
                var cells = new List<Value>();
                for (var r = Math.Min(r1, r2); r <= Math.Max(r1, r2); r++)
                    for (var c = Math.Min(c1, c2); c <= Math.Max(c1, c2); c++)
                        cells.Add(sheet.ValueOf(r, c));
                return cells;
            }

            _at = start; // not a range: read it again as an expression
            return [Comparison()];
        }

        private static Value Arithmetic(Value left, Value right, char op)
        {
            if (left.Error is not null)
                return left;
            if (right.Error is not null)
                return right;
            if (left.Text is not null || right.Text is not null)
                return Value.Fail(ValueError);

            var format = ResultFormat(left.Format, right.Format, op);
            return op switch
            {
                '+' => new Value(left.Number + right.Number, Format: format),
                '-' => new Value(left.Number - right.Number, Format: format),
                '*' => new Value(left.Number * right.Number, Format: format),
                _ => right.Number == 0 ? Value.Fail(DivError) : new Value(left.Number / right.Number, Format: format)
            };
        }

        /// <summary>
        /// Money stays money ($40 * 6 = $240.00, $40 * 15% = $6.00), except money / money (a ratio).
        /// Adding or subtracting keeps the format; a percentage times a plain number is a plain number.
        /// </summary>
        private static NumberFormat? ResultFormat(NumberFormat? left, NumberFormat? right, char op)
        {
            // Dates: a date plus or minus days is a date; a date minus a date is a number of days
            bool leftDate = left is { Kind: 'd' }, rightDate = right is { Kind: 'd' };
            if (leftDate || rightDate)
                return op switch
                {
                    '+' when leftDate != rightDate => NumberFormat.Date,
                    '-' when leftDate && !rightDate => NumberFormat.Date,
                    _ => null
                };

            if (op is '+' or '-')
                return left ?? right;

            if (left is { Kind: '$' } && right is { Kind: '$' })
                return op == '/' ? null : left;
            if (left is { Kind: '$' })
                return left;
            if (right is { Kind: '$' })
                return op == '*' ? right : null;
            return left is { Kind: '%' } && right is { Kind: '%' } && op == '*' ? left : null;
        }

        // "B12" → row 11, column 1 (both from 0)
        private static bool TryCell(string word, out int row, out int column)
        {
            row = column = -1;
            var letters = 0;
            while (letters < word.Length && char.IsAsciiLetter(word[letters]))
                letters++;
            if (letters == 0 || letters > 3 || letters == word.Length || !int.TryParse(word[letters..], out var number) || number < 1)
                return false;

            column = 0;
            foreach (var c in word[..letters].ToUpperInvariant())
                column = column * 26 + (c - 'A' + 1);
            column--;
            row = number - 1;
            return true;
        }

        private double Number()
        {
            var start = _at;
            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.'))
                _at++;
            if (!double.TryParse(text.AsSpan(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new FormatException();
            return value;
        }

        // "text", with "" for a quote inside
        private string StringLiteral()
        {
            _at++; // the opening quote
            var value = new StringBuilder();
            while (true)
            {
                if (_at >= text.Length)
                    throw new FormatException();
                if (text[_at] == '"')
                {
                    if (_at + 1 < text.Length && text[_at + 1] == '"')
                    {
                        value.Append('"');
                        _at += 2;
                        continue;
                    }

                    _at++;
                    return value.ToString();
                }

                value.Append(text[_at++]);
            }
        }

        private string Word()
        {
            SkipSpaces();
            var start = _at;
            while (_at < text.Length && char.IsAsciiLetterOrDigit(text[_at]))
                _at++;
            return text[start.._at];
        }

        private void SkipSpaces()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at]))
                _at++;
        }

        private bool TryEat(char c)
        {
            SkipSpaces();
            if (_at < text.Length && text[_at] == c)
            {
                _at++;
                return true;
            }

            return false;
        }

        private void Expect(char c)
        {
            if (!TryEat(c))
                throw new FormatException();
        }
    }
}
