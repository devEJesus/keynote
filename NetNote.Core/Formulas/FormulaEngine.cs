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
public static class FormulaEngine
{
    public const string RefError = "#REF!";      // a cell outside the table, or a broken reference
    public const string CycleError = "#CYCLE!";  // cells that depend on each other
    public const string DivError = "#DIV/0!";
    public const string NameError = "#NAME?";    // an unknown function
    public const string ValueError = "#VALUE!";  // text where a number was needed, or a wrong number of arguments
    public const string SyntaxError = "#ERROR!"; // a formula that can't be read

    public static readonly IReadOnlyList<string> Functions =
    [
        "SUM", "AVERAGE", "MIN", "MAX", "COUNT", "ROUND", "ABS",
        "IF", "AND", "OR", "NOT", "SUMIF", "COUNTIF", "CONCAT"
    ];

    // Currency symbols a cell may start or end with
    private const string CurrencySymbols = "$€£¥";

    public static bool IsFormula(string? text) => text is { Length: > 1 } && text[0] == '=';

    /// <summary>What every cell shows: formulas are replaced by their result (or an error), other cells stay.</summary>
    public static string[][] Evaluate(string[][] rows)
    {
        var sheet = new Sheet(rows);
        return rows.Select((row, r) => row.Select((cell, c) => IsFormula(cell) ? Format(sheet.ValueOf(r, c)) : cell).ToArray()).ToArray();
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

    private sealed class Sheet(string[][] rows)
    {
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
            // Arguments: expressions or ranges (a range gives every cell in it, row by row)
            var args = new List<List<Value>>();
            SkipSpaces();
            if (!TryEat(')'))
            {
                do
                {
                    args.Add(Argument());
                } while (TryEat(','));
                Expect(')');
            }

            return name switch
            {
                "IF" => If(args),
                "SUMIF" or "COUNTIF" => CountOrSumIf(name, args),
                "CONCAT" => Concat(args),
                _ => Aggregate(name, args.SelectMany(a => a).ToList())
            };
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
            var isSum = name == "SUMIF";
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

            return isSum ? new Value(sum, Format: format) : new Value(count);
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
                "ROUND" when plain.Count is 1 or 2 =>
                    new Value(Math.Round(plain[0], (int)Math.Clamp(plain.ElementAtOrDefault(1), 0, 10), MidpointRounding.AwayFromZero),
                        Format: numbers[0].Format),
                "AND" or "OR" or "NOT" => Logic(name, values),
                "ABS" or "ROUND" => Value.Fail(ValueError),
                _ => Value.Fail(NameError)
            };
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

        private List<Value> Argument()
        {
            SkipSpaces();
            var start = _at;
            var first = Word();
            SkipSpaces();
            if (TryCell(first, out var r1, out var c1) && TryEat(':'))
            {
                SkipSpaces();
                if (!TryCell(Word(), out var r2, out var c2))
                    throw new FormatException();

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
