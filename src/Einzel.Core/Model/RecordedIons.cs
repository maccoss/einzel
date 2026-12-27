using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;

namespace Einzel.Core.Model;

/// <summary>
/// The ions a run recorded at a plane, as the ions another run starts from: where each was,
/// how it was moving and when, already moved and turned into the starting model's own frame.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read where the model is compiled, and held by the compiled model</b>, as a mesh
/// electrode's surface and an imported flux density are, so that no consumer can launch such
/// a model without its ions.
/// </para>
/// <para>
/// <b>What is carried is a state, not a distribution.</b> A packet leaving a trap has a
/// correlation between where an ion is, how fast it is going and when it left, and that
/// correlation is most of what the next instrument does with it: a time focus is one. A cloud
/// drawn from the recording's widths would have every width right and none of that.
/// </para>
/// </remarks>
public sealed class RecordedIons
{
    private readonly List<Vec3> _positions;
    private readonly List<Vec3> _velocities;
    private readonly List<double> _births;

    private RecordedIons(
        string file, string plane, double zeroSeconds, double? massSi, int? chargeNumber, int streamKey,
        List<Vec3> positions, List<Vec3> velocities, List<double> births)
    {
        StreamKey = streamKey;
        File = file;
        Plane = plane;
        ZeroSeconds = zeroSeconds;
        MassSi = massSi;
        ChargeNumber = chargeNumber;
        _positions = positions;
        _velocities = velocities;
        _births = births;

        var count = positions.Count;
        var position = Vec3.Zero;
        var velocity = Vec3.Zero;
        var born = 0.0;
        var square = 0.0;

        for (var i = 0; i < count; i++)
        {
            position += positions[i] * (1.0 / count);
            velocity += velocities[i] * (1.0 / count);
            born += births[i] / count;
            square += velocities[i].LengthSquared / count;
        }

        MeanPosition = position;
        MeanVelocity = velocity;
        LastBirthSeconds = births.Max();

        if (count < 2 || !(velocity.Length > 0.0))
        {
            return;
        }

        // How large the packet is, at the mean instant: each ion carried from its own crossing
        // to that instant in a straight line. Read at the plane itself every ion is ON the
        // plane, and a packet a millimeter long would come out as having no length.
        var along = velocity.Normalized();
        var lengthwise = 0.0;
        var across = 0.0;
        var energy = 0.0;

        for (var i = 0; i < count; i++)
        {
            var from = positions[i] + (velocities[i] * (born - births[i])) - position;
            var down = Vec3.Dot(from, along);

            lengthwise += down * down / count;
            across += (from.LengthSquared - (down * down)) / count;

            var fraction = (velocities[i].LengthSquared / square) - 1.0;

            energy += fraction * fraction / count;
        }

        LongitudinalSpreadM = Math.Sqrt(lengthwise);
        TransverseSpreadM = Math.Sqrt(Math.Max(0.0, across) / 2.0);
        EnergyFractionSpread = Math.Sqrt(energy);
    }

    /// <summary>The full path the ions were read from.</summary>
    public string File { get; }

    /// <summary>The recording plane they were read at.</summary>
    public string Plane { get; }

    /// <summary>The instant of the recording that is this model's zero, in seconds.</summary>
    public double ZeroSeconds { get; }

    /// <summary>
    /// The mass the recording's speeds and energies imply, in kilograms; null where the file
    /// gives no energy.
    /// </summary>
    public double? MassSi { get; }

    /// <summary>The charge number the file states, or null where it states none.</summary>
    public int? ChargeNumber { get; }

    /// <summary>
    /// A number made from the recorded states, which a run in gas mixes into its ions' random
    /// streams.
    /// </summary>
    /// <remarks>
    /// An ion's collisions are drawn from the gas's seed and the ion's index, and both are
    /// ordinarily the same in the model that recorded the ions and the one they start here. Each
    /// ion would then meet the draws it met before, and the two halves of a flight cut at a plane
    /// would be late together. The states themselves differ at every plane, so a third model
    /// started from the second is told apart as well. Taken as recorded, before the ions are
    /// moved: where a model puts its origin does not change its collisions.
    /// </remarks>
    public int StreamKey { get; }

    /// <summary>How many ions.</summary>
    public int Count => _positions.Count;

    /// <summary>The mean of the ions' positions, in meters.</summary>
    public Vec3 MeanPosition { get; }

    /// <summary>The mean of the ions' velocities, in meters per second.</summary>
    public Vec3 MeanVelocity { get; }

    /// <summary>The packet's width across its travel at its mean instant, a standard deviation an axis, in meters.</summary>
    public double TransverseSpreadM { get; }

    /// <summary>The packet's length along its travel at its mean instant, a standard deviation, in meters.</summary>
    public double LongitudinalSpreadM { get; }

    /// <summary>The standard deviation of the ions' kinetic energies, as a fraction of their mean.</summary>
    public double EnergyFractionSpread { get; }

    /// <summary>When the last ion is born, in seconds.</summary>
    public double LastBirthSeconds { get; }

    /// <summary>Where one ion starts, in meters.</summary>
    /// <param name="ion">Its index, in the order of the file.</param>
    /// <returns>Its position.</returns>
    public Vec3 PositionOf(int ion) => _positions[ion];

    /// <summary>How one ion is moving when it starts, in meters per second.</summary>
    /// <param name="ion">Its index, in the order of the file.</param>
    /// <returns>Its velocity.</returns>
    public Vec3 VelocityOf(int ion) => _velocities[ion];

    /// <summary>When one ion starts, on this model's clock, in seconds.</summary>
    /// <param name="ion">Its index, in the order of the file.</param>
    /// <returns>Its time of birth.</returns>
    public double BirthOf(int ion) => _births[ion];

    /// <summary>The potential that would give an ion the packet's mean velocity from rest, in volts.</summary>
    /// <param name="massSi">The ion's mass, in kilograms.</param>
    /// <param name="chargeSi">The ion's charge, in coulombs.</param>
    /// <returns>The potential, a magnitude.</returns>
    public double MeanPotential(double massSi, double chargeSi) =>
        0.5 * massSi * MeanVelocity.LengthSquared / Math.Abs(chargeSi);

    /// <summary>Which of a recording's ions to start from, and where to put them.</summary>
    /// <param name="Plane">The recording plane, by name.</param>
    /// <param name="Direction">Plus one for crossings along the plane's normal, minus one against, zero for either.</param>
    /// <param name="Crossing">Which of an ion's crossings, from one; zero for any.</param>
    /// <param name="Turn">How the recording is turned about <paramref name="Pivot"/>.</param>
    /// <param name="Pivot">A point in the recording's frame, in meters.</param>
    /// <param name="Position">Where that point is put in this model, in meters.</param>
    /// <param name="ZeroSeconds">The recording's instant that is this model's zero, or null for its first ion's.</param>
    internal sealed record Selection(
        string Plane, int Direction, int Crossing, Rotation3 Turn, Vec3 Pivot, Vec3 Position, double? ZeroSeconds);

    /// <summary>Reads a crossings table and picks the ions a source starts from.</summary>
    /// <param name="text">The table's text.</param>
    /// <param name="file">Where it was read from, for messages.</param>
    /// <param name="wanted">Which ions, and where they go.</param>
    /// <returns>The ions.</returns>
    /// <exception cref="EinzelException">The table or the choice of ions from it is in error.</exception>
    internal static RecordedIons Read(string text, string file, Selection wanted)
    {
        var table = new Table(text, file);
        var (header, lines) = (table.Header, table.Lines);
        int Column(string name) => table.Column(name);

        var plane = Column("plane");
        var ion = Column("ion");
        var crossing = Column("crossing");
        var direction = Column("direction");
        var time = Column("time_us");
        int[] position = [Column("x_mm"), Column("y_mm"), Column("z_mm")];
        int[] velocity = [Column("vx_m_per_s"), Column("vy_m_per_s"), Column("vz_m_per_s")];
        var energy = header.FindIndex(field => field.Trim() == "kinetic_energy_eV");
        var charge = header.FindIndex(field => field.Trim() == "charge");

        var planes = new List<string>();
        var chosen = new Dictionary<int, int>();
        var positions = new List<Vec3>();
        var velocities = new List<Vec3>();
        var times = new List<double>();
        var twice = 0;
        var firstTwice = -1;
        var atPlane = 0;
        double weighed = 0.0, weights = 0.0;
        int? charged = null;

        for (var row = 1; row < lines.Length; row++)
        {
            if (string.IsNullOrWhiteSpace(lines[row]))
            {
                continue;
            }

            var fields = table.Row(row);
            double Number(int column) => table.Number(row, fields, column);
            var at = Table.Name(fields[plane]);

            if (!planes.Contains(at))
            {
                planes.Add(at);
            }

            if (!string.Equals(at, wanted.Plane, StringComparison.Ordinal))
            {
                continue;
            }

            atPlane++;

            if ((wanted.Direction != 0 && Math.Sign(Number(direction)) != wanted.Direction)
                || (wanted.Crossing != 0 && (int)Number(crossing) != wanted.Crossing))
            {
                continue;
            }

            var which = (int)Number(ion);

            if (!chosen.TryAdd(which, positions.Count))
            {
                twice++;
                firstTwice = firstTwice < 0 ? which : firstTwice;
                continue;
            }

            var moving = new Vec3(Number(velocity[0]), Number(velocity[1]), Number(velocity[2]));

            positions.Add(new Vec3(Number(position[0]) * 1e-3, Number(position[1]) * 1e-3, Number(position[2]) * 1e-3));
            velocities.Add(moving);
            times.Add(Number(time) * 1e-6);

            // Over every ion at once: an ion that crossed nearly at rest says little about
            // its mass and one that crossed fast says a lot, which is what weighting by the
            // square of the speed amounts to.
            if (energy >= 0)
            {
                weighed += 2.0 * Number(energy) * ElementaryChargeSi;
                weights += moving.LengthSquared;
            }

            if (charge >= 0)
            {
                var stated = (int)Number(charge);

                if (charged is { } before && before != stated)
                {
                    throw Refusal("file", ErrorCodes.SchemaInvalid,
                        $"{file}: the ions at '{wanted.Plane}' carry different charges ({before} and {stated}), and "
                            + "a source is of one ion",
                        "record each species in a file of its own, as a run of several species does");
                }

                charged = stated;
            }
        }

        if (atPlane == 0)
        {
            throw Refusal("plane", ErrorCodes.SchemaInvalid,
                $"{file} records nothing at a plane called '{wanted.Plane}'"
                    + (planes.Count == 0 ? "; it holds no crossing at all" : $"; its planes are {string.Join(", ", planes)}"),
                planes.Count == 0
                    ? "run the model that records it again, and check that ions reach the plane"
                    : $"use one of those, for example \"plane\": \"{planes[0]}\"");
        }

        if (positions.Count == 0)
        {
            throw Refusal(wanted.Crossing != 0 ? "crossing" : "direction", ErrorCodes.SchemaInvalid,
                $"{file}: none of the {atPlane} crossings of '{wanted.Plane}' is the one asked for",
                "leave out \"direction\" and \"crossing\", or give ones the recording has");
        }

        if (twice > 0)
        {
            throw Refusal("crossing", ErrorCodes.SchemaInvalid,
                $"{file}: ion {firstTwice} crosses '{wanted.Plane}' more than once ({twice} crossings beyond the "
                    + "first of each ion), and an ion can start from one of them",
                "say which: \"direction\": \"alongNormal\" or \"againstNormal\", or \"crossing\": 1 for the first "
                    + "time each ion crosses");
        }

        var streamKey = KeyOf(positions, velocities, times);
        var zero = wanted.ZeroSeconds ?? times.Min();
        var early = times.Count(at => at < zero);

        if (early > 0)
        {
            throw Refusal("timeZero", ErrorCodes.ValueOutOfBounds,
                string.Create(CultureInfo.InvariantCulture,
                    $"{early} of the {times.Count} ions cross '{wanted.Plane}' before the instant given as this "
                    + $"model's zero, the first at {times.Min() * 1e6:G12} us, and no ion can be born before the run begins"),
                "give an instant at or before the first crossing, or leave it out: the first crossing is then the zero");
        }

        Vec3 Turned(Vec3 vector)
        {
            var (x, y, z) = wanted.Turn.Apply(vector.X, vector.Y, vector.Z);

            return new Vec3(x, y, z);
        }

        for (var i = 0; i < positions.Count; i++)
        {
            positions[i] = wanted.Position + Turned(positions[i] - wanted.Pivot);
            velocities[i] = Turned(velocities[i]);
            times[i] -= zero;
        }

        var ions = new RecordedIons(
            file, wanted.Plane, zero, weights > 0.0 ? weighed / weights : null, charged, streamKey, positions, velocities, times);

        // A packet has a direction of travel only if its ions agree on one: everything that
        // is said of it along and across, and the one ion a flight time is reported for,
        // needs it.
        return ions.MeanVelocity.Length > 0.0
            ? ions
            : throw Refusal("direction", ErrorCodes.SchemaInvalid,
                $"{file}: the ions at '{wanted.Plane}' have no mean velocity, so the packet is going nowhere",
                "choose the crossings of one direction with \"direction\"");
    }

    /// <summary>What a crossings table holds: every plane ions crossed, and each way they crossed it.</summary>
    /// <param name="text">The table's text.</param>
    /// <param name="file">Where it was read from, for messages.</param>
    /// <returns>One for each plane and way, in the order the table first has them.</returns>
    /// <exception cref="EinzelException">It is not a crossings table.</exception>
    public static IReadOnlyList<RecordedCrossings> Contents(string text, string file)
    {
        ArgumentNullException.ThrowIfNull(text);

        var table = new Table(text, file);
        var (plane, ion, crossing, direction) = (table.Column("plane"), table.Column("ion"), table.Column("crossing"), table.Column("direction"));
        int[] position = [table.Column("x_mm"), table.Column("y_mm"), table.Column("z_mm")];
        int[] velocity = [table.Column("vx_m_per_s"), table.Column("vy_m_per_s"), table.Column("vz_m_per_s")];
        var rows = new List<(string Plane, int Way, int Ion, int Crossing, Vec3 At, Vec3 Moving)>();

        for (var row = 1; row < table.Lines.Length; row++)
        {
            if (string.IsNullOrWhiteSpace(table.Lines[row]))
            {
                continue;
            }

            var fields = table.Row(row);
            Vec3 Three(int[] columns) => new(table.Number(row, fields, columns[0]), table.Number(row, fields, columns[1]), table.Number(row, fields, columns[2]));

            rows.Add((Table.Name(fields[plane]), Math.Sign(table.Number(row, fields, direction)), (int)table.Number(row, fields, ion),
                (int)table.Number(row, fields, crossing), Three(position) * 1e-3, Three(velocity)));
        }

        static Vec3 Mean(IReadOnlyList<Vec3> of) => of.Aggregate(Vec3.Zero, (sum, one) => sum + one) / of.Count;

        return
        [
            .. rows.GroupBy(row => (row.Plane, row.Way)).Select(group =>
            {
                var ions = group.Select(row => row.Ion).Distinct().Count();
                var first = group.Min(row => row.Crossing);
                var then = group.Where(row => row.Crossing == first).ToList();

                // Where each crossed once there is nothing to pick, and a source takes them all, whichever crossing of its own it was.
                var taken = ions == group.Count() ? group.ToList() : then;

                return new RecordedCrossings(
                    group.Key.Plane, group.Key.Way, ions, group.Count(),
                    first, then.Count, Mean([.. taken.Select(row => row.At)]), Mean([.. taken.Select(row => row.Moving)]));
            }),
        ];
    }

    /// <summary>A crossings table, as text with a row of column names.</summary>
    private sealed class Table(string text, string file)
    {
        public string[] Lines { get; } = text.ReplaceLineEndings("\n").Split('\n');

        public List<string> Header { get; } = Fields(text.ReplaceLineEndings("\n").Split('\n')[0].TrimStart('\uFEFF')) ?? [];

        // A name a spreadsheet would run as a formula is written with a quote before it.
        public static string Name(string field) => field is ['\'', '=' or '+' or '-' or '@', ..] ? field[1..] : field;

        public int Column(string name)
        {
            var at = Header.FindIndex(field => string.Equals(field.Trim(), name, StringComparison.Ordinal));

            return at >= 0
                ? at
                : throw Refusal("file", ErrorCodes.SchemaInvalid,
                    $"{file}: a recording is a table with a column '{name}', and this file's first row names "
                        + (Header.Count == 0 ? "none" : string.Join(", ", Header.Take(16))),
                    "name the crossings table a run writes, results/<model>.crossings.csv; a run writes one "
                        + "where its model declares \"record\": { \"planes\": [...] }");
        }

        public List<string> Row(int row)
        {
            var fields = Fields(Lines[row]);

            return fields is not null && fields.Count == Header.Count
                ? fields
                : throw Refusal("file", ErrorCodes.SchemaInvalid,
                    $"{file}: line {row + 1} has {fields?.Count ?? 0} fields and the table has {Header.Count} columns",
                    "the file is cut short or was edited; run the model that recorded it again");
        }

        public double Number(int row, List<string> fields, int column) =>
            double.TryParse(fields[column], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? value
                : throw Refusal("file", ErrorCodes.SchemaInvalid,
                    $"{file}: line {row + 1}, column '{Header[column]}' is '{fields[column]}', not a finite number",
                    "the file was edited or is not a crossings table; run the model that recorded it again");
    }

    private static int KeyOf(List<Vec3> positions, List<Vec3> velocities, List<double> times)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> bytes = stackalloc byte[7 * sizeof(double)];

        for (var i = 0; i < positions.Count; i++)
        {
            ReadOnlySpan<double> state =
            [
                positions[i].X, positions[i].Y, positions[i].Z,
                velocities[i].X, velocities[i].Y, velocities[i].Z, times[i],
            ];

            for (var k = 0; k < state.Length; k++)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(bytes[(k * sizeof(double))..], state[k]);
            }

            hash.AppendData(bytes);
        }

        return BinaryPrimitives.ReadInt32LittleEndian(hash.GetHashAndReset());
    }

    private const double ElementaryChargeSi = 1.602176634e-19;

    /// <summary>One row's fields, a quoted field unquoted; null where a quote is left open.</summary>
    private static List<string>? Fields(string line)
    {
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());

        return quoted ? null : fields;
    }

    private static EinzelException Refusal(string key, string code, string constraint, string suggestion) =>
        new(new EinzelError
        {
            Code = code,
            Path = $"/source/recorded/{key}",
            Constraint = constraint,
            Suggestion = suggestion,
        });
}

/// <summary>What a recording holds of ions crossing one plane one way.</summary>
/// <param name="Plane">The plane's name.</param>
/// <param name="Way">Plus one along its normal, minus one against it.</param>
/// <param name="Ions">How many ions crossed so.</param>
/// <param name="Crossings">How many times they did between them, which is more where an ion came through again.</param>
/// <param name="First">The number of the first crossing any made this way, counted over both ways.</param>
/// <param name="IonsAtFirst">How many ions made that one this way.</param>
/// <param name="MeanPosition">Where the ions a source would take were, on average, in meters: all of them where each crossed once, and those that made the first crossing where any did so again.</param>
/// <param name="MeanVelocity">How the same ones were moving, on average, in meters per second.</param>
public sealed record RecordedCrossings(
    string Plane, int Way, int Ions, int Crossings, int First, int IonsAtFirst, Vec3 MeanPosition, Vec3 MeanVelocity);
