using System.Globalization;

using Einzel.Core.Model;

namespace Einzel.Commands;

/// <content>
/// What a model gives about its field outside its parameters: how strong a uniform one is, what drives
/// an RF one, and the box and the mesh a solved one is worked out on.
/// </content>
public static partial class ModelSettings
{
    /// <summary>The group the settings of the field are in.</summary>
    public const string Field = "Field";

    private static readonly (string Name, string Says)[] Sides = [("min", "from"), ("max", "to")];

    private const string DriftVelocity = "/transport/gas/driftVelocity";

    private static IEnumerable<Definition> FieldSettings(ModelDocument document)
    {
        var fields = document.Fields ?? [];

        return fields.SelectMany((field, i) => field is null ? [] : FieldSettings(
            string.Create(CultureInfo.InvariantCulture, $"/fields/{i}"),
            field,
            fields.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $" of field {i + 1}") : string.Empty));
    }

    // What belongs to a kind of field is listed where the model gives it. One it needs and does not give is an
    // error of the model's, which says so itself.
    private static IEnumerable<Definition> FieldSettings(string at, FieldDocument field, string of)
    {
        foreach (var one in Vector(field.Field is not null, "field", "field", "V/m",
            "How strong the field is along {0}. A positive ion is pushed the way it points."))
        {
            yield return one;
        }

        foreach (var one in Vector(field.FluxDensity is not null, "fluxDensity", "magnetic field", "T",
            "How strong the magnetic field is along {0}."))
        {
            yield return one;
        }

        foreach (var one in Vector(field.PlanePoint is not null, "planePoint", "mirror starts at", "mm",
            "A point on the plane the mirror's field starts at, along {0}."))
        {
            yield return one;
        }

        foreach (var one in Vector(field.InwardNormal is not null, "inwardNormal", "mirror goes in along", "1",
            "How much of the way into the mirror is along {0}. Only the three together count."))
        {
            yield return one;
        }

        if (field.CapPotential is not null)
        {
            yield return Amount("capPotential", "mirror voltage", "V", null,
                "The voltage reached at the mirror's depth. An ion accelerated through as many volts turns round there.");
        }

        if (field.TurningDepth is not null)
        {
            yield return Amount("turningDepth", "mirror depth", "mm", 0, "How far in the mirror's voltage is reached.");
        }

        if (field.DirectPotential is not null)
        {
            yield return Amount("directPotential", "steady voltage", "V", null,
                "The steady voltage on one pair of the quadrupole's rods; the other pair has as much below zero.");
        }

        if (field.DriveAmplitude is not null)
        {
            yield return Amount("driveAmplitude", "RF voltage", "V", null,
                "The highest the RF reaches on one pair of the quadrupole's rods; the other pair is then as far below zero.");
        }

        if (field.DriveFrequency is not null)
        {
            yield return Amount("driveFrequency", "RF frequency", "MHz", 0, "How many times a second the RF goes round.");
        }

        if (field.InscribedRadius is not null)
        {
            yield return Amount("inscribedRadius", "radius between the rods", "mm", 0,
                "From the middle to the nearest metal. The RF holds ions as its square, so it counts for more than anything else here.");
        }

        if (field.Curvature is not null)
        {
            yield return Amount("curvature", "field curvature", "V/m^2", null,
                "How steeply the voltage rises along the axis from the middle. It alone sets how fast the ions go to and fro.");
        }

        if (field.CharacteristicRadius is not null)
        {
            yield return Amount("characteristicRadius", "characteristic radius", "mm", 0,
                "The radius at which the pull toward the middle is nothing. An ion that circles does so inside it.");
        }

        foreach (var one in Vector(field.Center is not null, "center", "middle of the field", "mm",
            "Where the middle of the field is, along {0}."))
        {
            yield return one;
        }

        if (field.Region is { } region)
        {
            foreach (var one in Box("region", "field", region.MinZ is not null || region.MaxZ is not null,
                "One side of the box the field is in. Outside it there is none.", floor: true))
            {
                yield return one;
            }

            if (region.Fringe is not null)
            {
                yield return Amount("region/fringe", "soft edge", "mm", 0,
                    "How far inside the box the field takes to come up to its full strength, as it does over about a bore's radius at a real electrode's end.") with { Optional = true };
            }
        }

        if (field.Solve is { } flat)
        {
            foreach (var one in Drives("solve", flat.Drive, flat.Drives))
            {
                yield return one;
            }

            // A radius starts at the axis, which is not somewhere to move it from.
            foreach (var one in Box("solve", "box", volume: false, SolvedBox, floor: flat.Symmetry != "cylindrical"))
            {
                yield return one;
            }

            if (flat.ReflectAboutX is not null)
            {
                yield return Amount("solve/reflectAboutX", "mirrored about x", "mm", null,
                    "The plane the field is repeated beyond as its own mirror image, so that one half is worked out and both are there.") with { Optional = true };
            }

            yield return Cell("solve");
        }

        if (field.Solve3d is { } volume)
        {
            foreach (var one in Drives("solve3d", volume.Drive, volume.Drives))
            {
                yield return one;
            }

            foreach (var one in Box("solve3d", "box", volume: true, SolvedBox, floor: true))
            {
                yield return one;
            }

            yield return Cell("solve3d");
        }

        Definition Amount(string name, string label, string unit, double? least, string about) =>
            new($"{at}/{name}", Field, label + of, Kind.Quantity, unit, null, about) { Minimum = least, Optional = false };

        Definition Cell(string solve) => Amount(solve + "/cellSize", "mesh cell size", "mm", 0,
            "How far apart the points are that the field is worked out at. Half as far is about four times more exact, and takes "
            + (solve == "solve" ? "four" : "eight") + " times as many points. Try half, and see whether the answer moves.");

        IEnumerable<Definition> Vector(bool given, string name, string label, string unit, string about) =>
            !given ? [] : Axes.Select(axis => new Definition(
                $"{at}/{name}/{axis}", Field, $"{label} {axis}{of}", Kind.Component, unit, null,
                string.Format(CultureInfo.InvariantCulture, about, axis)) { Optional = false });

        IEnumerable<Definition> Box(string holder, string what, bool volume, string about, bool floor) =>
            from axis in volume ? Axes : Axes[..2]
            from side in Sides
            where floor || axis != "y" || side.Name != "min"
            select Amount($"{holder}/{side.Name}{axis.ToUpperInvariant()}", $"{what} {side.Says} {axis}", "mm", null, about);

        IEnumerable<Definition> Drives(string solve, DriveDocument? one, IReadOnlyList<DriveDocument>? several)
        {
            if (one is not null)
            {
                foreach (var setting in Drive($"{solve}/drive", one, string.Empty))
                {
                    yield return setting;
                }
            }

            for (var i = 0; i < (several?.Count ?? 0); i++)
            {
                if (several![i] is not { } drive)
                {
                    continue;
                }

                var called = string.IsNullOrWhiteSpace(drive.Name)
                    ? string.Create(CultureInfo.InvariantCulture, $"generator {i + 1}")
                    : drive.Name;

                foreach (var setting in Drive(string.Create(CultureInfo.InvariantCulture, $"{solve}/drives/{i}"), drive, " of " + called))
                {
                    yield return setting;
                }
            }
        }

        IEnumerable<Definition> Drive(string drive, DriveDocument given, string called)
        {
            yield return Amount(drive + "/frequency", (called.Length > 0 ? "frequency" : "RF frequency") + called, "MHz", 0,
                "How many times a second the generator goes round.");

            yield return new($"{at}/{drive}/waveform", Field, (called.Length > 0 ? "waveform" : "RF waveform") + called + of, Kind.Word, "1", null,
                "sinusoid is what a coil gives; rectangular switches between two voltages, and holds ions over a different range.")
                { Choices = ["sinusoid", "rectangular"], Word = "sinusoid" };

            if (given.Waveform == "rectangular" || given.DutyCycle is not null)
            {
                yield return new($"{at}/{drive}/dutyCycle", Field, "part of the cycle at the higher voltage" + called + of, Kind.Number, "1", 0.5,
                    "0.5 is as long at one voltage as at the other. Away from it the RF acts as though a steady voltage were added.")
                    { Minimum = 0, Reads = "0.5 is half of it" };
            }
        }
    }

    private const string SolvedBox =
        "One side of the box the field is worked out in. What is outside it has no field, and its sides are where the field is made to end.";

    // Of a model with one field of every kind. An index past the first is said, since the name is all there is to go by.
    private static string? FieldLabel(string name)
    {
        var steps = Pointer(name).Split('/')[1..];

        if (steps is not ["fields", var which, ..] || !int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out var field))
        {
            return null;
        }

        steps[1] = "0";

        var generator = steps is [_, _, _, "drives", var g, ..] && int.TryParse(g, NumberStyles.None, CultureInfo.InvariantCulture, out var of) ? of : -1;

        if (generator >= 0)
        {
            steps[4] = "0";
        }

        var label = FieldLabels.Value.GetValueOrDefault("/" + string.Join('/', steps));

        return label is null ? null
            : label + (generator >= 0 ? string.Create(CultureInfo.InvariantCulture, $" of generator {generator + 1}") : string.Empty)
                + (field > 0 ? string.Create(CultureInfo.InvariantCulture, $" of field {field + 1}") : string.Empty);
    }

    private static readonly Lazy<Dictionary<string, string>> FieldLabels = new(() =>
    {
        var (length, place, way) = (new QuantityValue(0.0, "1"), new VectorValue([0.0, 0.0, 0.0], "1"), new DirectionValue([1.0, 0.0, 0.0]));
        var drive = new DriveDocument { Name = "one", Waveform = "rectangular" };

        return FieldSettings("/fields/0", new FieldDocument
        {
            Field = place,
            FluxDensity = place,
            PlanePoint = place,
            InwardNormal = way,
            CapPotential = length,
            TurningDepth = length,
            DirectPotential = length,
            DriveAmplitude = length,
            DriveFrequency = length,
            InscribedRadius = length,
            Curvature = length,
            CharacteristicRadius = length,
            Center = place,
            Region = new RegionDocument { MinZ = length, Fringe = length },
            Solve = new SolvedFieldDocument { ReflectAboutX = length, Drive = drive, Drives = [drive] },
            Solve3d = new SolvedField3DDocument { Drive = drive, Drives = [drive] },
        }, string.Empty).ToDictionary(d => d.Path, d => d.Label.Replace(" of one", string.Empty, StringComparison.Ordinal), StringComparer.Ordinal);
    });
}
