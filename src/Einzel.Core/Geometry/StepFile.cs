using System.Globalization;
using System.Text;

namespace Einzel.Core.Geometry;

/// <summary>What kind of value a STEP record's argument is.</summary>
internal enum StepKind
{
    /// <summary>A number.</summary>
    Number,

    /// <summary>A quoted string.</summary>
    Text,

    /// <summary>A word between points, such as <c>.T.</c> or <c>.MILLI.</c>.</summary>
    Word,

    /// <summary>A reference to another record, <c>#12</c>.</summary>
    Reference,

    /// <summary>Nothing given, <c>$</c>.</summary>
    None,

    /// <summary>Derived, <c>*</c>.</summary>
    Derived,

    /// <summary>A list in brackets.</summary>
    List,

    /// <summary>A value with its type written round it, such as <c>LENGTH_MEASURE(25.4)</c>.</summary>
    Typed,
}

/// <summary>One argument of a STEP record.</summary>
internal sealed class StepValue
{
    /// <summary>What kind of value this is.</summary>
    public StepKind Kind { get; init; }

    /// <summary>The number, for <see cref="StepKind.Number"/>.</summary>
    public double Number { get; init; }

    /// <summary>The string, the word, or a typed value's type name.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>The record referred to, for <see cref="StepKind.Reference"/>.</summary>
    public int Id { get; init; }

    /// <summary>The members of a list, or a typed value's arguments.</summary>
    public IReadOnlyList<StepValue> Items { get; init; } = [];

    /// <summary>Whether this is the word for true.</summary>
    public bool IsTrue => Kind == StepKind.Word && Text == "T";
}

/// <summary>One record of a STEP file: one or more named parts, each with its arguments.</summary>
/// <remarks>
/// Most records are one part, <c>#5 = PLANE('', #4);</c>. A record written in brackets is
/// several at once, <c>#7 = (LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI., .METRE.));</c>, and
/// is asked for each part by name.
/// </remarks>
internal sealed class StepRecord
{
    private readonly List<(string Name, IReadOnlyList<StepValue> Arguments)> _parts = [];

    /// <summary>Makes a record.</summary>
    /// <param name="id">Its number in the file.</param>
    public StepRecord(int id) => Id = id;

    /// <summary>The record's number in the file.</summary>
    public int Id { get; }

    /// <summary>The first part's name, which for an ordinary record is its type.</summary>
    public string Name => _parts.Count > 0 ? _parts[0].Name : string.Empty;

    /// <summary>The first part's arguments.</summary>
    public IReadOnlyList<StepValue> Arguments => _parts.Count > 0 ? _parts[0].Arguments : [];

    /// <summary>Whether the record is written as several parts.</summary>
    public bool IsComplex => _parts.Count > 1;

    /// <summary>Adds a part.</summary>
    /// <param name="name">The part's type.</param>
    /// <param name="arguments">Its arguments.</param>
    public void Add(string name, IReadOnlyList<StepValue> arguments) => _parts.Add((name, arguments));

    /// <summary>Whether the record has a part of this type.</summary>
    /// <param name="name">The type.</param>
    /// <returns>True if it has.</returns>
    public bool Has(string name)
    {
        foreach (var part in _parts)
        {
            if (part.Name == name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The arguments of the part of this type, or null.</summary>
    /// <param name="name">The type.</param>
    /// <returns>The arguments, or null when the record has no such part.</returns>
    public IReadOnlyList<StepValue>? Part(string name)
    {
        foreach (var part in _parts)
        {
            if (part.Name == name)
            {
                return part.Arguments;
            }
        }

        return null;
    }
}

/// <summary>The records of a STEP file (ISO 10303-21), read as text.</summary>
/// <remarks>
/// Reading a format carries no obligation: this is a parser for a published layout of text,
/// written for the purpose, and no library is linked (LIC-1, RND-13). It reads the DATA
/// section's records and nothing of what they mean; <see cref="StepReader"/> does that.
/// </remarks>
internal sealed class StepFile
{
    private readonly Dictionary<int, StepRecord> _records;

    private StepFile(Dictionary<int, StepRecord> records) => _records = records;

    /// <summary>Every record, in no particular order.</summary>
    public IEnumerable<StepRecord> Records => _records.Values;

    /// <summary>Whether these bytes begin as a STEP file does.</summary>
    /// <param name="bytes">A file's contents.</param>
    /// <returns>True for a file that starts <c>ISO-10303-21;</c>.</returns>
    public static bool Looks(ReadOnlySpan<byte> bytes)
    {
        var i = 0;

        // A byte-order mark and white space may come first.
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            i = 3;
        }

        while (i < bytes.Length && bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            i++;
        }

        return bytes[i..].StartsWith("ISO-10303-21"u8);
    }

    /// <summary>The record of this number.</summary>
    /// <param name="id">The number.</param>
    /// <returns>The record.</returns>
    /// <exception cref="FormatException">The file refers to a record it does not have.</exception>
    public StepRecord this[int id] =>
        _records.TryGetValue(id, out var record)
            ? record
            : throw new FormatException($"the file refers to record #{id.ToString(CultureInfo.InvariantCulture)}, which it does not have");

    /// <summary>The record an argument refers to.</summary>
    /// <param name="value">A reference.</param>
    /// <returns>The record.</returns>
    /// <exception cref="FormatException">The argument is not a reference.</exception>
    public StepRecord At(StepValue value) =>
        value.Kind == StepKind.Reference
            ? this[value.Id]
            : throw new FormatException("a record is referred to where the file has something else");

    /// <summary>Reads a file's records.</summary>
    /// <param name="bytes">The file's contents.</param>
    /// <returns>The records.</returns>
    /// <exception cref="FormatException">The bytes are not a STEP file this reads.</exception>
    public static StepFile Parse(byte[] bytes)
    {
        if (!Looks(bytes))
        {
            throw new FormatException("the file does not begin ISO-10303-21, so it is not a STEP file");
        }

        var text = Encoding.Latin1.GetString(bytes);
        var data = text.IndexOf("DATA", StringComparison.Ordinal);

        // The header has records of its own; the DATA section starts at a line of that word.
        while (data >= 0 && !IsSectionStart(text, data))
        {
            data = text.IndexOf("DATA", data + 4, StringComparison.Ordinal);
        }

        if (data < 0)
        {
            throw new FormatException("the file has no DATA section");
        }

        var reader = new Reader(text, text.IndexOf(';', data) + 1);
        var records = new Dictionary<int, StepRecord>();

        while (reader.SkipSpace())
        {
            if (reader.Peek != '#')
            {
                // ENDSEC; and anything after it.
                break;
            }

            var record = reader.Record();
            records[record.Id] = record;
        }

        return new StepFile(records);
    }

    private static bool IsSectionStart(string text, int at)
    {
        var before = at == 0 || text[at - 1] is '\n' or '\r' or ';' or ' ' or '\t';
        var after = at + 4;

        while (after < text.Length && text[after] is ' ' or '\t' or '\r' or '\n')
        {
            after++;
        }

        return before && after < text.Length && text[after] == ';';
    }

    private sealed class Reader(string text, int start)
    {
        private int _at = start;

        public char Peek => text[_at];

        /// <summary>Moves past white space and comments; false at the end.</summary>
        public bool SkipSpace()
        {
            while (_at < text.Length)
            {
                var c = text[_at];

                if (c is ' ' or '\t' or '\r' or '\n')
                {
                    _at++;
                }
                else if (c == '/' && _at + 1 < text.Length && text[_at + 1] == '*')
                {
                    var end = text.IndexOf("*/", _at + 2, StringComparison.Ordinal);
                    _at = end < 0 ? text.Length : end + 2;
                }
                else
                {
                    return true;
                }
            }

            return false;
        }

        public StepRecord Record()
        {
            Expect('#');
            var record = new StepRecord(Integer());
            Need();
            Expect('=');
            Need();

            if (Peek == '(')
            {
                _at++;

                while (true)
                {
                    Need();

                    if (Peek == ')')
                    {
                        _at++;
                        break;
                    }

                    var name = Name();
                    Need();
                    record.Add(name, List());
                }
            }
            else
            {
                var name = Name();
                Need();
                record.Add(name, List());
            }

            Need();
            Expect(';');
            return record;
        }

        private void Need()
        {
            if (!SkipSpace())
            {
                throw new FormatException("the file ends in the middle of a record");
            }
        }

        private void Expect(char c)
        {
            if (_at >= text.Length || text[_at] != c)
            {
                throw new FormatException(
                    $"a '{c}' was expected at character {_at.ToString(CultureInfo.InvariantCulture)} of the file");
            }

            _at++;
        }

        private int Integer()
        {
            var from = _at;

            while (_at < text.Length && char.IsAsciiDigit(text[_at]))
            {
                _at++;
            }

            if (_at == from)
            {
                throw new FormatException(
                    $"a record's number was expected at character {from.ToString(CultureInfo.InvariantCulture)} of the file");
            }

            return int.Parse(text.AsSpan(from, _at - from), NumberStyles.None, CultureInfo.InvariantCulture);
        }

        private string Name()
        {
            var from = _at;

            while (_at < text.Length && (char.IsAsciiLetterOrDigit(text[_at]) || text[_at] == '_'))
            {
                _at++;
            }

            if (_at == from)
            {
                throw new FormatException(
                    $"a record's type was expected at character {from.ToString(CultureInfo.InvariantCulture)} of the file");
            }

            return text[from.._at];
        }

        private List<StepValue> List()
        {
            Expect('(');
            var items = new List<StepValue>();

            while (true)
            {
                Need();

                if (Peek == ')')
                {
                    _at++;
                    return items;
                }

                if (Peek == ',')
                {
                    _at++;
                    continue;
                }

                items.Add(Value());
            }
        }

        private StepValue Value()
        {
            var c = Peek;

            switch (c)
            {
                case '#':
                    _at++;
                    return new StepValue { Kind = StepKind.Reference, Id = Integer() };

                case '$':
                    _at++;
                    return new StepValue { Kind = StepKind.None };

                case '*':
                    _at++;
                    return new StepValue { Kind = StepKind.Derived };

                case '(':
                    return new StepValue { Kind = StepKind.List, Items = List() };

                case '\'':
                    return new StepValue { Kind = StepKind.Text, Text = Quoted() };

                case '"':
                {
                    // A binary value; nothing here reads one.
                    var close = text.IndexOf('"', _at + 1);
                    _at = close < 0 ? text.Length : close + 1;
                    return new StepValue { Kind = StepKind.None };
                }

                case '.' when _at + 1 < text.Length && char.IsAsciiLetter(text[_at + 1]):
                {
                    var close = text.IndexOf('.', _at + 1);

                    if (close < 0)
                    {
                        throw new FormatException("a word between points is not closed");
                    }

                    var word = text[(_at + 1)..close];
                    _at = close + 1;
                    return new StepValue { Kind = StepKind.Word, Text = word };
                }
            }

            if (char.IsAsciiLetter(c))
            {
                var name = Name();
                Need();
                return new StepValue { Kind = StepKind.Typed, Text = name, Items = List() };
            }

            var from = _at;

            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] is '+' or '-' or '.' or 'E' or 'e'))
            {
                _at++;
            }

            if (_at == from
                || !double.TryParse(text.AsSpan(from, _at - from), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                throw new FormatException(
                    $"a value was expected at character {from.ToString(CultureInfo.InvariantCulture)} of the file");
            }

            return new StepValue { Kind = StepKind.Number, Number = number };
        }

        private string Quoted()
        {
            _at++;
            var built = new StringBuilder();

            while (_at < text.Length)
            {
                var c = text[_at++];

                if (c != '\'')
                {
                    built.Append(c);
                }
                else if (_at < text.Length && text[_at] == '\'')
                {
                    // Two quotes are one, inside a string.
                    built.Append('\'');
                    _at++;
                }
                else
                {
                    return built.ToString();
                }
            }

            throw new FormatException("a string is not closed");
        }
    }
}
