using System.Globalization;
using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Geometry;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>A part in a file, before a model has it.</summary>
/// <param name="File">The file, as a full path.</param>
/// <param name="AsksUnit">Whether it has to be said what the file's lengths are in: it does not say, and nothing was given.</param>
/// <param name="LowMm">Its lowest corner where the file puts it, in millimeters; empty while the unit is not known.</param>
/// <param name="HighMm">Its highest corner.</param>
/// <param name="Triangles">How many flat faces it is made of here.</param>
public sealed record PartLook(string File, bool AsksUnit, IReadOnlyList<double> LowMm, IReadOnlyList<double> HighMm, int Triangles);

/// <content>Adding a part drawn elsewhere: <c>einzel electrode add --shape mesh --file</c>.</content>
/// <remarks>
/// A volume's electrode may be the solid in an STL or a STEP file, and which file, in what unit and how far from where the
/// file has it could be said only in the model's text. A part is given a setting for how far it is moved along each axis,
/// all nothing where it is left where its drawing puts it, which is how the parts of one assembly keep their places.
/// </remarks>
public static partial class ElectrodeCommand
{
    private const double InchMm = 25.4;

    /// <summary>What the lengths of a part's file can be in. The format has no inch: a part in inches is read as millimeters and made 25.4 times as large.</summary>
    public static IReadOnlyList<string> PartUnits { get; } = ["mm", "cm", "m", "um", "in"];

    /// <summary>Reads a part without a model, for how large it is and where its file puts it.</summary>
    /// <param name="file">The file, STL or STEP.</param>
    /// <param name="unit">One of <see cref="PartUnits"/>, or null to take the file's own word.</param>
    /// <returns>The part, or that its unit has to be said first.</returns>
    /// <exception cref="EinzelException">There is no such file, or it is not a part that can be read.</exception>
    public static PartLook LookAtPart(string file, string? unit = null)
    {
        Require(!string.IsNullOrWhiteSpace(file), FlagPath.Of("file"), "a part is read from a file", "say which with --file, an STL or a STEP file");

        var path = Path.GetFullPath(file);

        Require(File.Exists(path), FlagPath.Of("file"), $"there is no file at {path}", "check the name");
        Require(
            unit is null || PartUnits.Contains(unit, StringComparer.Ordinal), FlagPath.Of("file-unit"),
            $"'{unit}' is not a unit a part can be in", "it takes " + string.Join(", ", PartUnits));

        TriangleMesh? part;

        try
        {
            part = PartFile.Read(File.ReadAllBytes(path), unit is null ? null : 1e-3 * PerUnitMm(unit));
        }
        catch (Exception unread) when (unread is FormatException or ArgumentException or OverflowException)
        {
            throw Refusal(FlagPath.Of("file"), $"{Path.GetFileName(path)} is not a part that can be read: {unread.Message}", "export the part as STL, text or binary, or as STEP");
        }

        if (part is null)
        {
            return new(path, true, [], [], 0);
        }

        Require(part.Triangles > 0, FlagPath.Of("file"), $"{Path.GetFileName(path)} has no part in it", "export the part again");

        return new(
            path, false, [1e3 * part.MinX, 1e3 * part.MinY, 1e3 * part.MinZ], [1e3 * part.MaxX, 1e3 * part.MaxY, 1e3 * part.MaxZ], part.Triangles);
    }

    private static double PerUnitMm(string unit) => unit switch { "cm" => 10.0, "m" => 1000.0, "um" => 1e-3, "in" => InchMm, _ => 1.0 };

    private sealed partial class Editing
    {
        private FileCopy? _copy;

        // What the model calls the file, put in once it has been validated with the file where it is now.
        private string? _named;

        private Target AddPart(NewElectrode wanted, int element, JsonObject solve)
        {
            Require(
                wanted.AtMm.Count is 0 or 3 && wanted.AtMm.All(double.IsFinite), FlagPath.Of("at-mm"),
                "the middle is 3 numbers here", "give x,y,z in millimeters, or leave it out for where the file puts the part");
            Require(
                wanted is { SizeMm: null, RadiusMm: null, LengthMm: null, InnerMm: null, OuterMm: null }, FlagPath.Of("shape"),
                "a part from a file is the size its file says", "leave out the sizes; 'einzel outline' lists its scale as a setting");

            var look = LookAtPart(wanted.File ?? string.Empty, wanted.FileUnit);

            Require(
                !look.AsksUnit, FlagPath.Of("file-unit"),
                $"{Path.GetFileName(look.File)} does not say what its lengths are in, and a part read in the wrong unit is many times the wrong size",
                "give --file-unit, which is what the program that wrote it was set to: " + string.Join(", ", PartUnits));

            var name = wanted.Name ?? FreshName(solve, Path.GetFileNameWithoutExtension(look.File));
            var stem = Stem(name);

            Require(!string.IsNullOrWhiteSpace(name), FlagPath.Of("name"), "an electrode's name cannot be blank", "give a word");
            RequireFree(solve, name);

            (_named, _copy) = FileCopy.Name(_path, look.File, wanted.CopyFile, _changed, _notes);

            var electrode = new JsonObject { ["name"] = name, ["shape"] = "mesh", ["file"] = look.File };

            if (wanted.FileUnit is { } unit)
            {
                electrode["fileUnit"] = unit == "in" ? "mm" : unit;

                if (unit == "in")
                {
                    electrode["scale"] = new JsonObject { ["value"] = InchMm, ["unit"] = "1" };
                }
            }

            for (var a = 0; a < 3; a++)
            {
                var letter = AxisNames[a].ToUpperInvariant();
                var by = wanted.AtMm.Count == 0 ? 0.0 : Tidy(wanted.AtMm[a] - (0.5 * (look.LowMm[a] + look.HighMm[a])));
                var setting = Unused(stem + "Offset" + letter);

                Parameters[setting] = Setting(by, "mm", $"How far '{name}' is moved along {AxisNames[a]} from where its file puts it.");
                electrode["offset" + letter] = Formula(setting);
            }

            var potential = Unused(stem + "Potential");

            Parameters[potential] = Setting(wanted.Volts, "V", $"The potential of '{name}'.");
            electrode["potential"] = Formula(potential);

            Append(solve, electrode);
            _changed.Insert(0, string.Create(
                CultureInfo.InvariantCulture,
                $"new part {name} from {_named}, {string.Join(" by ", look.LowMm.Zip(look.HighMm, (low, high) => Said(high - low)))} mm, {look.Triangles} triangles"));

            return new Target(element, true, solve, electrode, name);
        }
    }
}
