using System.Globalization;

namespace NetNote.Core.Formulas;

/// <summary>
/// Spreadsheet-style formulas in table cells. A cell whose text starts with "=" is a formula:
/// <c>=A2*B2</c>, <c>=SUM(C2:C10)</c>, <c>=ROUND(AVERAGE(B2:B5), 2)</c>. Columns are letters (A = first),
/// rows are numbers (1 = first row, the header). Other cells are values: numbers, or text.
/// <para>
/// It's a small calculator, not a scripting language: formulas can only do arithmetic on cells and call the
/// functions below, so a table can never run anything. Errors show in the cell instead of a result.
/// </para>
/// </summary>
public static class FormulaEngine
{
    public const string RefError = "#REF!";      // a cell outside the table, or a broken reference
    public const string CycleError = "#CYCLE!";  // cells that depend on each other
    public const string DivError = "#DIV/0!";
    public const string NameError = "#NAME?";    // an unknown function
    public const string ValueError = "#VALUE!";  // text where a number was needed
    public const string SyntaxError = "#ERROR!"; // a formula that can't be read

    public static readonly IReadOnlyList<string> Functions = ["SUM", "AVERAGE", "MIN", "MAX", "COUNT", "ROUND", "ABS"];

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

    /// <summary>A cell's text as a number, if it is one ("12", "-3.5", "1e3", " 7 ").</summary>
    public static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static string Format(Value value) => value.Error ?? (value.Text is { } text ? text : FormatNumber(value.Number));

    // ---------- Values ----------

    /// <summary>A number, a text, an empty cell, or an error.</summary>
    private readonly record struct Value(double Number, string? Text = null, string? Error = null, bool IsEmpty = false)
    {
        public static Value Fail(string error) => new(0, Error: error);
        public static readonly Value Empty = new(0, IsEmpty: true);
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
                value = text.Trim().Length == 0 ? Value.Empty
                    : TryNumber(text, out var number) ? new Value(number)
                    : new Value(0, Text: text);
            }

            _inProgress.Remove(key);
            _done[key] = value;
            return value;
        }
    }

    /// <summary>Recursive descent: expression = term (+|- term)*, term = factor (*|/ factor)*.</summary>
    private sealed class Parser(string text, Sheet sheet)
    {
        private int _at;

        public Value ParseFormula()
        {
            var value = Expression();
            SkipSpaces();
            if (_at < text.Length)
                throw new FormatException();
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
                var inner = Expression();
                Expect(')');
                return inner;
            }

            if (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.'))
                return new Value(Number());

            var word = Word();
            if (word.Length == 0)
                throw new FormatException();

            SkipSpaces();
            if (TryEat('('))
                return Function(word.ToUpperInvariant());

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
            // Arguments: expressions or ranges; a range adds every cell in it
            var values = new List<Value>();
            SkipSpaces();
            if (!TryEat(')'))
            {
                do
                {
                    values.AddRange(Argument());
                } while (TryEat(','));
                Expect(')');
            }

            if (values.FirstOrDefault(v => v.Error is not null) is { Error: not null } failed)
                return failed;

            // Like a spreadsheet: text and empty cells in a range are skipped by these functions
            var numbers = values.Where(v => v.Text is null && !v.IsEmpty).Select(v => v.Number).ToList();

            return name switch
            {
                "SUM" => new Value(numbers.Sum()),
                "AVERAGE" or "AVG" => numbers.Count == 0 ? Value.Fail(DivError) : new Value(numbers.Average()),
                "MIN" => new Value(numbers.Count == 0 ? 0 : numbers.Min()),
                "MAX" => new Value(numbers.Count == 0 ? 0 : numbers.Max()),
                "COUNT" => new Value(numbers.Count),
                "ABS" when numbers.Count == 1 => new Value(Math.Abs(numbers[0])),
                "ROUND" when numbers.Count is 1 or 2 =>
                    new Value(Math.Round(numbers[0], (int)Math.Clamp(numbers.ElementAtOrDefault(1), 0, 10), MidpointRounding.AwayFromZero)),
                "ABS" or "ROUND" => Value.Fail(ValueError),
                _ => Value.Fail(NameError)
            };
        }

        private IEnumerable<Value> Argument()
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
            return [Expression()];
        }

        private static Value Arithmetic(Value left, Value right, char op)
        {
            if (left.Error is not null)
                return left;
            if (right.Error is not null)
                return right;
            if (left.Text is not null || right.Text is not null)
                return Value.Fail(ValueError);

            return op switch
            {
                '+' => new Value(left.Number + right.Number),
                '-' => new Value(left.Number - right.Number),
                '*' => new Value(left.Number * right.Number),
                _ => right.Number == 0 ? Value.Fail(DivError) : new Value(left.Number / right.Number)
            };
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
