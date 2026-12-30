using Einzel.Core.Model;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// Every verb, held to one table of command lines: its help, each flag with a value it takes,
/// each value flag bare, each with a value that is none, a flag it does not read, and one
/// positional argument too many - with and without <c>--json</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Written because the gaps were being found one flag at a time.</b> <c>--fps 30fps</c> was
/// an internal error, exit 6, three review rounds after <c>--width-px 1600px</c> stopped being
/// one; a bare <c>--progress</c> was refused the round after bare flags began to be. Each was a
/// property of the whole surface checked at one flag.
/// </para>
/// <para>
/// <b>Driven by the registry</b> (<see cref="VerbFlags.ByVerb"/>), so a verb or a flag added to
/// it is in the matrix the day it is added - and fails here until it has a command line to be
/// run with and a sample value, which is the point: the table cannot fall behind the CLI.
/// </para>
/// <para>
/// What it asserts: nothing exits 6; every refusal exits 1 with an error located at the flag
/// or the argument; under <c>--json</c> a refusal is JSON on stdout carrying the same path,
/// and without it stdout is empty; and a form the verb documents is never refused as a
/// command line.
/// </para>
/// </remarks>
public sealed class CommandLineMatrixTests(ITestOutputHelper output) : IDisposable
{
    private const string Model = "{root}/models/reflectron.json";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-matrix", Guid.NewGuid().ToString("N")).Replace('\\', '/');

    /// <summary>The command line each verb is run with, flags aside.</summary>
    private static readonly Dictionary<string, string[]> Base = new(StringComparer.Ordinal)
    {
        ["init"] = ["{fresh}"],
        ["new"] = ["{root}/models/made.json", "--from-example", "slit-transmission"],
        ["validate"] = [Model],
        ["outline"] = [Model],
        ["electrode list"] = ["{root}/models/lens.json"],
        ["electrode add"] = ["{root}/models/lens.json", "--dry-run", "--shape", "rectangle", "--at-mm", "15,10", "--size-mm", "1,1", "--volts", "0"],
        ["electrode copy"] = ["{root}/models/lens.json", "--dry-run", "--name", "center", "--by-mm", "0,0.1"],
        ["electrode move"] = ["{root}/models/lens.json", "--dry-run", "--name", "center", "--by-mm", "0.1,0"],
        ["electrode set"] = ["{root}/models/rods.json", "--dry-run", "--name", "rodXPlus", "--volts", "1"],
        ["electrode rename"] = ["{root}/models/lens.json", "--dry-run", "--name", "center", "--as", "middle"],
        ["electrode remove"] = ["{root}/models/lens.json", "--dry-run", "--name", "center"],
        ["electrode resize"] = ["{root}/models/lens.json", "--dry-run", "--name", "center", "--face", "high-x", "--grow-mm", "0.1"],
        ["electrode turn"] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--about", "x", "--degrees", "10"],
        ["electrode corner"] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--corner", "1", "--by-mm", "0.1,0", "--along", "z"],
        ["electrode cut"] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--radius-mm", "1"],
        ["electrode repeat"] = ["{root}/models/rods.json", "--dry-run", "--name", "rodXPlus", "--count", "2", "--by-mm", "20,0"],
        ["electrode fill"] = ["{root}/models/holed.json", "--dry-run", "--name", "plate"],
        ["ion add"] = ["{root}/models/lens.json", "--dry-run", "--mz", "600"],
        ["ion rename"] = ["{root}/models/mixture.json", "--dry-run", "--ion", "2", "--name", "heavy"],
        ["ion remove"] = ["{root}/models/mixture.json", "--dry-run", "--ion", "2"],
        ["plane add"] = ["{root}/models/lens.json", "--dry-run"],
        ["plane rename"] = ["{root}/models/planes.json", "--dry-run", "--plane", "1", "--name", "exit"],
        ["plane move"] = ["{root}/models/planes.json", "--dry-run", "--plane", "1", "--by-mm", "1,0"],
        ["plane turn"] = ["{root}/models/planes.json", "--dry-run", "--plane", "1", "--facing", "0,1,0"],
        ["plane remove"] = ["{root}/models/planes.json", "--dry-run", "--plane", "1"],
        ["magnet add"] = ["{root}/models/lens.json", "--dry-run"],
        ["magnet move"] = ["{root}/models/magnet.json", "--dry-run", "--magnet", "1", "--by-mm", "1,0"],
        ["magnet resize"] = ["{root}/models/magnet.json", "--dry-run", "--magnet", "1", "--face", "high-x", "--grow-mm", "0.1"],
        ["magnet remove"] = ["{root}/models/magnet.json", "--dry-run", "--magnet", "1"],
        ["source list"] = [Model],
        ["source from"] = [Model, "--dry-run", "--file", "{root}/results/other.crossings.csv"],
        ["source reset"] = ["{root}/models/recorded.json", "--dry-run"],
        ["source move"] = ["{root}/models/lens.json", "--dry-run", "--by-mm", "0.1,0"],
        ["detector move"] = ["{root}/models/lens.json", "--dry-run", "--by-mm", "0.1,0"],
        ["source turn"] = ["{root}/models/lens.json", "--dry-run", "--facing", "0,0,1"],
        ["detector turn"] = ["{root}/models/lens.json", "--dry-run", "--facing", "0,0,-1"],
        ["detector size"] = ["{root}/models/lens.json", "--dry-run", "--radius-mm", "5"],
        ["parameter add"] = ["{root}/models/lens.json", "--dry-run", "--name", "spare", "--unit", "mm", "--value", "2"],
        ["parameter tie"] = ["{root}/models/lens.json", "--dry-run", "--name", "gap", "--formula", "boreRadius"],
        ["parameter free"] = ["{root}/models/tied.json", "--dry-run", "--name", "gap"],
        ["parameter remove"] = ["{root}/models/tied.json", "--dry-run", "--name", "spare"],
        ["expect"] = ["{root}/models/lens.json", "--dry-run", "--figure", "flightTime"],
        ["gas flow"] = ["{root}/models/gassy.json", "--dry-run", "--file", "{root}/models/gas.vti"],
        ["gas pressure"] = ["{root}/models/gassy.json", "--dry-run", "--file", "{root}/models/gas.vti", "--unit", "mbar"],
        ["phase list"] = ["{root}/models/front.json"],
        ["phase add"] = ["{root}/models/front.json", "--dry-run", "--duration-us", "5"],
        ["phase set"] = ["{root}/models/front.json", "--dry-run", "--phase", "trap", "--duration-us", "5"],
        ["phase remove"] = ["{root}/models/front.json", "--dry-run", "--phase", "trap"],
        ["project"] = ["{root}"],
        ["estimate"] = [Model, "--no-calibrate"],
        ["solve"] = [Model],
        ["probe"] = [Model, "--at-mm", "0,0,0"],
        ["run"] = [Model, "--progress", "0"],
        [LegacySpelling.OptimizeVerb] = [Model, "--parameter", "turningDepth", "--from", "45", "--to", "55", "--figure", "flightTime", "--dry-run"],
        ["boundary"] =
            [Model, "--parameter", "turningDepth", "--from", "45", "--to", "55", "--figure", "flightTime", "--threshold", "10", "--dry-run"],
        ["sweep"] = [Model, "--tolerance", "turningDepth=0.2", "--figure", "flightTime", "--dry-run"],
        ["optimize"] = [Model, "--parameter", "turningDepth", "--from", "45", "--to", "55", "--figure", "flightTime", "--dry-run"],
        ["scan"] =
        [
            Model, "--parameter", "turningDepth", "--from", "45", "--to", "55",
            "--figure", "flightTime", "--points", "2", "--dry-run",
        ],
        ["preview"] = [Model],
        ["test"] = ["--project", "{root}"],
        ["verify"] = ["--project", "{root}"],
        ["report"] = ["--project", "{root}", "--dry-run"],
        ["export"] = [Model, "--dry-run"],
        ["compare"] = [Model],
        ["mesh"] = [Model],
        ["regime"] = [Model],
        ["schema"] = [],
        ["templates"] = [],
        ["examples"] = [],
        ["agents-md"] = ["--project", "{root}", "--dry-run"],
        ["agents"] = [],
        ["agents tasks"] = [],
        ["agents setup"] = ["no-such-task", "{fresh}", "--dry-run"],
        ["agents score"] = ["no-such-task", "{root}"],
        ["doctor"] = ["--project", "{root}"],
        ["ext"] = ["--project", "{root}"],
        ["ext list"] = ["--project", "{root}"],
        ["ext test"] = ["made", "--project", "{root}"],
        ["ext register"] = ["made", "--project", "{root}", "--dry-run"],
        ["render section"] = [Model, "--dry-run"],
        ["render still"] = [Model, "--dry-run"],
        ["render film"] = [Model, "--dry-run"],
        ["render surface"] = [Model, "--dry-run", "--box-mm", "0,0,10,10"],
        ["render animation"] = ["{root}/figures/film.json", "--dry-run"],
        ["render plot"] = ["{root}/results/slit.result.json", "--dry-run"],
    };

    /// <summary>
    /// For each value flag, a value it takes and one it does not. The second is null where any
    /// text is a value (a caption, a file to write) or names something looked up (a project, an
    /// example): whether that is right depends on what is on disk, not on how it is written.
    /// </summary>
    private static readonly Dictionary<string, (string Good, string? Bad)> Samples = new(StringComparer.Ordinal)
    {
        ["vcs"] = ("none", "hg"),
        ["from-example"] = ("slit-transmission", null),
        ["from-template"] = ("einzel-lens", null),
        ["from-model"] = (Model, null),
        ["set"] = ("turningDepth=50", "turningDepth"),
        ["project"] = ("{root}", null),
        ["threshold"] = ("100", "abc"),
        ["snapshots"] = ("0", "three"),
        ["at-mm"] = ("0,0,0", "1,2"),
        ["line-mm"] = ("0,0,0", "abc"),
        ["to-mm"] = ("10,0,0", "abc"),
        ["samples"] = ("5", "2.5"),
        ["at-us"] = ("1", "5us"),
        ["csv"] = ("{root}/out.csv", null),
        ["progress"] = ("0", "soon"),
        ["out"] = ("{root}/out.bin", null),
        ["box-mm"] = ("0,0,0,1,1,1", "1,2"),
        ["step-mm"] = ("1", "abc"),
        ["ions"] = ("5", "many"),
        ["input"] = ("{root}/input.json", null),
        ["kind"] = ("analysis", "bogus"),
        ["caption"] = ("a caption", null),
        ["equipotentials"] = ("5", "-3"),
        ["format"] = ("pdf", "pfd"),
        ["width-mm"] = ("80", "wide"),
        ["height-px"] = ("64", "1000px"),
        ["hide"] = ("center", "middle"),
        ["cut"] = ("xy", "zz"),
        ["cut-keeps"] = ("negative", "inward"),
        ["cut-tilt"] = ("0,30", "steep"),
        ["cut-lines"] = ("positive", "outward"),
        ["cut-color"] = ("field", "heat"),
        ["color-ions"] = ("mz", "mass"),
        ["camera"] = ("30,20,0,0,0,40,25", "30,20,0,0,0,40"),
        ["width-px"] = ("64", "+64"),
        ["view"] = ("top", "upward"),
        ["height"] = ("energy", "tall"),
        ["height-mm-per-ev"] = ("1", "abc"),
        ["height-mm-per-v"] = ("1", "abc"),
        ["mesh-lines"] = ("10", "-1"),
        ["offset-mm"] = ("0", "abc"),
        ["plane"] = ("xy", "zz"),
        ["magnet"] = ("1", "7"),
        ["tesla"] = ("0,0,0.1", "0,0"),
        ["from-mm"] = ("1,2,3", "1,2"),
        ["relief"] = ("0.2", "abc"),
        ["fps"] = ("24", "30fps"),
        ["speed"] = ("2", "2x"),
        ["ions-at-us"] = ("1", "1us"),
        ["measure-mm"] = ("0,0,0:0,5.7,0:2", "0,0,0:0,0,0"),
        ["select-ion"] = ("1", "0"),
        ["select-at-us"] = ("1", "1us"),
        ["parameter"] = ("turningDepth", null),
        ["from"] = ("45", "45mm"),
        ["to"] = ("55", "high"),
        ["points"] = ("2", "2.5"),
        ["look"] = ("5", "2"),
        ["tries"] = ("60", "few"),
        ["sense"] = ("maximize", "upward"),
        ["target"] = ("20", "20us"),
        ["figure"] = ("flightTime", null),
        ["of"] = ("landing", "spectrum"),
        ["bins"] = ("10", "many"),
        ["field"] = ("source/cloud", "source/cloudy"),
        ["tolerance"] = ("turningDepth=0.1", "turningDepth"),
        ["also"] = ("capPotential=3:5", "capPotential=3"),
        ["draws"] = ("20", "few"),
        ["seed"] = ("2", "1.5"),
        ["inside"] = ("below", "within"),
        ["name"] = ("center", null),
        ["as"] = ("made", null),
        ["by-mm"] = ("0.1,0", "1"),
        ["face"] = ("high-x", "left"),
        ["degrees"] = ("10", "abc"),
        ["grow-mm"] = ("0.1", "abc"),
        ["grow-deg"] = ("10", "abc"),
        ["element"] = ("0", "first"),
        ["size-mm"] = ("1,1", "1"),
        ["radius-mm"] = ("0.5", "abc"),
        ["inner-mm"] = ("8", "abc"),
        ["from-deg"] = ("10", "abc"),
        ["to-deg"] = ("100", "abc"),
        ["outer-mm"] = ("9", "abc"),
        ["length-mm"] = ("1", "abc"),
        ["axis"] = ("z", "w"),
        ["through"] = ("z", "w"),
        ["hole"] = ("1", "first"),
        ["corner"] = ("1", "first"),
        ["along"] = ("z", "sideways"),
        ["step-volts"] = ("1", "abc"),
        ["count"] = ("2", "1.5"),
        ["shape"] = ("rectangle", "blob"),
        ["volts"] = ("0", "5V"),
        ["rf-volts"] = ("250", "5V"),
        ["rf-mhz"] = ("1", "1MHz"),
        ["drive"] = ("rf", null),
        ["phase"] = ("trap", null),
        ["ion"] = ("1", null),
        ["file-unit"] = ("mm", "furlong"),
        ["file"] = ("{root}/models/gas.vti", null),
        ["unit"] = ("Pa", null),
        ["value"] = ("2", "2mm"),
        // A formula that does not read is refused where it is in the model, as one written there by hand is.
        ["formula"] = ("boreRadius", null),
        ["about"] = ("a spare length", null),
        ["array"] = ("U", null),
        ["mz"] = ("600", "600Da"),
        ["facing"] = ("1,0,0", "1,0"),
        ["way"] = ("through", "sideways"),
        ["charge"] = ("2", "2+"),
        ["duration-us"] = ("5", "5us"),
        ["after"] = ("fill", null),
        ["before"] = ("trap", null),
        ["rename"] = ("hold", null),
        ["hold"] = ("gatePotential=5", "gatePotential"),
        ["ramp"] = ("gatePotential=5", "gatePotential=high"),
        ["mode"] = ("diffusion", "drift"),
    };

    /// <summary>Where a flag belongs to another form of its verb, the command line of that form.</summary>
    private static readonly Dictionary<(string Verb, string Flag), string[]> Forms = new()
    {
        [("new", "from-template")] = ["{root}/models/made.json"],
        [("new", "from-example")] = ["{root}/models/made.json"],
        [("new", "from-model")] = ["{root}/models/made.json"],
        [("export", "out")] = ["{root}/models/lens.json", "--dry-run", "--mesh"],
        [("render section", "offset-mm")] = [Model, "--dry-run", "--plane", "xy"],
        [("outline", "set")] = [Model, "--dry-run"],
        [("probe", "at-mm")] = [Model],
        [("probe", "line-mm")] = [Model, "--to-mm", "10,0,0"],
        [("probe", "to-mm")] = [Model, "--line-mm", "0,0,0"],
        [("probe", "samples")] = [Model, "--line-mm", "0,0,0", "--to-mm", "10,0,0"],
        [("probe", "out")] = [Model, "--line-mm", "0,0,0", "--to-mm", "10,0,0", "--dry-run"],
        [("probe", "of")] = [Model, "--line-mm", "0,0,0", "--to-mm", "10,0,0", "--out", "line.svg", "--dry-run"],
        [("probe", "csv")] = [Model, "--line-mm", "0,0,0", "--to-mm", "10,0,0", "--dry-run"],
        [("run", "progress")] = [Model],
        [("estimate", "project")] = ["{root}/studies/scan.json", "--no-calibrate"],
        [("export", "box-mm")] = [Model, "--dry-run", "--composite"],
        [("export", "step-mm")] = [Model, "--dry-run", "--composite"],
        [("export", "at-us")] = [Model, "--dry-run", "--composite"],
        [("electrode add", "file")] = ["{root}/models/box.json", "--dry-run", "--shape", "mesh", "--file-unit", "mm", "--volts", "0"],
        [("electrode add", "file-unit")] = ["{root}/models/box.json", "--dry-run", "--shape", "mesh", "--file", "{root}/models/plate.stl", "--volts", "0"],
        [("electrode add", "copy")] = ["{root}/models/box.json", "--dry-run", "--shape", "mesh", "--file", "{root}/models/plate.stl", "--file-unit", "mm", "--volts", "0"],
        [("electrode add", "shape")] = ["{root}/models/lens.json", "--dry-run", "--at-mm", "15,10", "--size-mm", "1,1", "--volts", "0"],
        [("electrode add", "at-mm")] = ["{root}/models/lens.json", "--dry-run", "--shape", "rectangle", "--size-mm", "1,1", "--volts", "0"],
        [("electrode add", "size-mm")] = ["{root}/models/lens.json", "--dry-run", "--shape", "rectangle", "--at-mm", "15,10", "--volts", "0"],
        [("electrode add", "inner-mm")] = ["{root}/models/lens.json", "--dry-run", "--shape", "rectangle", "--at-mm", "15", "--size-mm", "1", "--outer-mm", "9", "--volts", "0"],
        [("electrode add", "outer-mm")] = ["{root}/models/lens.json", "--dry-run", "--shape", "rectangle", "--at-mm", "15", "--size-mm", "1", "--inner-mm", "8", "--volts", "0"],
        [("electrode add", "from-deg")] = ["{root}/models/box.json", "--dry-run", "--shape", "ring", "--at-mm", "20,3,3", "--inner-mm", "1", "--outer-mm", "2", "--length-mm", "1", "--axis", "z", "--to-deg", "90", "--volts", "0"],
        [("electrode add", "to-deg")] = ["{root}/models/box.json", "--dry-run", "--shape", "ring", "--at-mm", "20,3,3", "--inner-mm", "1", "--outer-mm", "2", "--length-mm", "1", "--axis", "z", "--from-deg", "20", "--volts", "0"],
        [("electrode add", "volts")] = ["{root}/models/lens.json", "--dry-run", "--shape", "rectangle", "--at-mm", "15,10", "--size-mm", "1,1"],
        [("electrode copy", "name")] = ["{root}/models/lens.json", "--dry-run", "--by-mm", "0,0.1"],
        [("electrode copy", "by-mm")] = ["{root}/models/lens.json", "--dry-run", "--name", "center"],
        [("electrode move", "name")] = ["{root}/models/lens.json", "--dry-run", "--by-mm", "0.1,0"],
        [("electrode move", "by-mm")] = ["{root}/models/lens.json", "--dry-run", "--name", "center"],
        [("electrode rename", "name")] = ["{root}/models/lens.json", "--dry-run", "--as", "middle"],
        [("electrode rename", "as")] = ["{root}/models/lens.json", "--dry-run", "--name", "center"],
        [("electrode remove", "name")] = ["{root}/models/lens.json", "--dry-run"],
        [("electrode set", "name")] = ["{root}/models/rods.json", "--dry-run", "--volts", "1"],
        [("electrode set", "volts")] = ["{root}/models/rods.json", "--dry-run", "--name", "rodXPlus"],
        [("electrode set", "rf-volts")] = ["{root}/models/rods.json", "--dry-run", "--name", "rodXPlus"],
        [("electrode set", "rf-mhz")] = ["{root}/models/lens.json", "--dry-run", "--name", "center", "--rf-volts", "250"],
        [("electrode set", "drive")] = ["{root}/models/trap.json", "--dry-run", "--name", "rodYPlusLeft", "--rf-volts", "250"],
        [("electrode resize", "name")] = ["{root}/models/lens.json", "--dry-run", "--face", "high-x", "--grow-mm", "0.1"],
        [("electrode resize", "face")] = ["{root}/models/lens.json", "--dry-run", "--name", "center", "--grow-mm", "0.1"],
        [("electrode turn", "name")] = ["{root}/models/box.json", "--dry-run", "--about", "x", "--degrees", "10"],
        [("electrode turn", "about")] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--degrees", "10"],
        [("electrode turn", "degrees")] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--about", "x"],
        [("electrode corner", "name")] = ["{root}/models/box.json", "--dry-run", "--corner", "1", "--by-mm", "0.1,0", "--along", "z"],
        [("electrode corner", "corner")] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--by-mm", "0.1,0", "--along", "z"],
        [("electrode corner", "by-mm")] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--corner", "1", "--along", "z"],
        [("electrode corner", "along")] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--corner", "1", "--by-mm", "0.1,0"],
        [("electrode corner", "remove")] = ["{root}/models/box.json", "--dry-run", "--name", "plate", "--corner", "1", "--along", "z"],
        [("electrode cut", "name")] = ["{root}/models/box.json", "--dry-run", "--radius-mm", "1"],
        [("electrode cut", "radius-mm")] = ["{root}/models/box.json", "--dry-run", "--name", "plate"],
        [("electrode cut", "size-mm")] = ["{root}/models/box.json", "--dry-run", "--name", "plate"],
        [("electrode repeat", "name")] = ["{root}/models/rods.json", "--dry-run", "--count", "2", "--by-mm", "20,0"],
        [("electrode repeat", "count")] = ["{root}/models/rods.json", "--dry-run", "--name", "rodXPlus", "--by-mm", "20,0"],
        [("electrode repeat", "by-mm")] = ["{root}/models/rods.json", "--dry-run", "--name", "rodXPlus", "--count", "2"],
        [("electrode fill", "name")] = ["{root}/models/holed.json", "--dry-run"],
        [("electrode resize", "grow-mm")] = ["{root}/models/lens.json", "--dry-run", "--name", "center", "--face", "high-x"],
        [("electrode resize", "grow-deg")] = ["{root}/models/arc.json", "--dry-run", "--name", "arc", "--face", "ends"],
        [("gas flow", "file")] = ["{root}/models/gassy.json", "--dry-run"],
        [("gas flow", "remove")] = ["{root}/models/gassy.json", "--dry-run"],
        [("gas pressure", "file")] = ["{root}/models/gassy.json", "--dry-run", "--unit", "mbar"],
        [("gas pressure", "unit")] = ["{root}/models/gassy.json", "--dry-run", "--file", "{root}/models/gas.vti"],
        [("gas pressure", "remove")] = ["{root}/models/gassy.json", "--dry-run"],
        [("gas pressure", "array")] = ["{root}/models/gassy.json", "--dry-run", "--file", "{root}/models/scalar.vti", "--unit", "mbar"],
        [("ion add", "mz")] = ["{root}/models/lens.json", "--dry-run"],
        [("ion rename", "ion")] = ["{root}/models/mixture.json", "--dry-run", "--name", "heavy"],
        [("ion rename", "name")] = ["{root}/models/mixture.json", "--dry-run", "--ion", "2"],
        [("ion remove", "ion")] = ["{root}/models/mixture.json", "--dry-run"],
        [("source from", "file")] = [Model, "--dry-run"],
        [("plane rename", "plane")] = ["{root}/models/planes.json", "--dry-run", "--name", "exit"],
        [("plane rename", "name")] = ["{root}/models/planes.json", "--dry-run", "--plane", "1"],
        [("plane move", "plane")] = ["{root}/models/planes.json", "--dry-run", "--by-mm", "1,0"],
        [("plane move", "by-mm")] = ["{root}/models/planes.json", "--dry-run", "--plane", "1"],
        [("plane turn", "plane")] = ["{root}/models/planes.json", "--dry-run", "--facing", "0,1,0"],
        [("plane turn", "facing")] = ["{root}/models/planes.json", "--dry-run", "--plane", "1"],
        [("source turn", "facing")] = ["{root}/models/lens.json", "--dry-run"],
        [("source turn", "ion")] = ["{root}/models/marks.json", "--dry-run", "--facing", "0,0,1"],
        [("detector turn", "facing")] = ["{root}/models/lens.json", "--dry-run"],
        [("detector turn", "plane")] = ["{root}/models/marks.json", "--dry-run", "--facing", "0,0,1"],
        [("detector size", "radius-mm")] = ["{root}/models/lens.json", "--dry-run"],
        [("detector size", "no-edge")] = ["{root}/models/lens.json", "--dry-run"],
        [("detector size", "plane")] = ["{root}/models/marks.json", "--dry-run", "--radius-mm", "5"],
        [("plane remove", "plane")] = ["{root}/models/planes.json", "--dry-run"],
        [("magnet add", "from-mm")] = ["{root}/models/lens.json", "--dry-run", "--to-mm", "9,9,9"],
        [("magnet add", "to-mm")] = ["{root}/models/lens.json", "--dry-run", "--from-mm", "-9,-9,-9"],
        [("magnet move", "magnet")] = ["{root}/models/magnet.json", "--dry-run", "--by-mm", "1,0"],
        [("magnet move", "by-mm")] = ["{root}/models/magnet.json", "--dry-run", "--magnet", "1"],
        [("magnet resize", "magnet")] = ["{root}/models/magnet.json", "--dry-run", "--face", "high-x", "--grow-mm", "0.1"],
        [("magnet resize", "face")] = ["{root}/models/magnet.json", "--dry-run", "--magnet", "1", "--grow-mm", "0.1"],
        [("magnet resize", "grow-mm")] = ["{root}/models/magnet.json", "--dry-run", "--magnet", "1", "--face", "high-x"],
        [("magnet remove", "magnet")] = ["{root}/models/magnet.json", "--dry-run"],
        [("source move", "by-mm")] = ["{root}/models/lens.json", "--dry-run"],
        [("source move", "ion")] = ["{root}/models/marks.json", "--dry-run", "--by-mm", "0.1,0"],
        [("detector move", "by-mm")] = ["{root}/models/lens.json", "--dry-run"],
        [("detector move", "plane")] = ["{root}/models/marks.json", "--dry-run", "--by-mm", "0.1,0"],
        [("parameter add", "name")] = ["{root}/models/lens.json", "--dry-run", "--unit", "mm", "--value", "2"],
        [("parameter add", "unit")] = ["{root}/models/lens.json", "--dry-run", "--name", "spare", "--value", "2"],
        [("parameter add", "value")] = ["{root}/models/lens.json", "--dry-run", "--name", "spare", "--unit", "mm"],
        [("parameter add", "formula")] = ["{root}/models/lens.json", "--dry-run", "--name", "spare", "--unit", "mm"],
        [("parameter tie", "name")] = ["{root}/models/lens.json", "--dry-run", "--formula", "boreRadius"],
        [("parameter tie", "formula")] = ["{root}/models/lens.json", "--dry-run", "--name", "gap"],
        [("parameter free", "name")] = ["{root}/models/tied.json", "--dry-run"],
        [("parameter remove", "name")] = ["{root}/models/tied.json", "--dry-run"],
        [("expect", "figure")] = ["{root}/models/lens.json", "--dry-run"],
        [("expect", "unit")] = ["{root}/models/lens.json", "--dry-run", "--figure", "flightTime", "--value", "8.4"],
        [("phase add", "duration-us")] = ["{root}/models/front.json", "--dry-run"],
        [("phase set", "phase")] = ["{root}/models/front.json", "--dry-run", "--duration-us", "5"],
        [("phase set", "duration-us")] = ["{root}/models/front.json", "--dry-run", "--phase", "trap"],
        [("phase remove", "phase")] = ["{root}/models/front.json", "--dry-run"],
        [("ext", "project")] = [],
        [("ext list", "project")] = [],
        [("ext test", "project")] = ["made"],
        [("ext register", "project")] = ["made", "--dry-run"],
        [("ext register", "from-model")] = ["made", "--project", "{root}", "--dry-run"],
        [("test", "project")] = [],
        [("verify", "project")] = [],
        [("report", "project")] = ["--dry-run"],
        [("agents-md", "project")] = ["--dry-run"],
        [("doctor", "project")] = [],
        [("project", "project")] = [],
        // The scaffolded reflectron is a formula and has no electrode to hide.
        [("render still", "hide")] = ["{root}/models/lens.json", "--dry-run"],
        [("render still", "ion")] = ["{root}/models/marks.json", "--dry-run", "--select-ion", "1"],
        [("render film", "ion")] = ["{root}/models/marks.json", "--dry-run", "--select-ion", "1"],
        [("render still", "select-at-us")] = [Model, "--dry-run", "--select-ion", "1"],
        [("render still", "offset-mm")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render still", "cut-keeps")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render still", "cut-tilt")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render still", "cut-lines")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render still", "cut-color")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render film", "hide")] = ["{root}/models/lens.json", "--dry-run"],
        [("render film", "offset-mm")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render film", "cut-keeps")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render film", "cut-tilt")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render film", "cut-lines")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render surface", "color-ions")] = ["{root}/models/lens.json", "--dry-run", "--ions"],
        [("render film", "cut-color")] = ["{root}/models/lens.json", "--dry-run", "--cut", "xy"],
        [("render surface", "height-mm-per-ev")] = [Model, "--dry-run", "--box-mm", "0,0,10,10", "--height", "energy"],
    };

    /// <summary>Where a flag's value is written differently in one verb.</summary>
    private static readonly Dictionary<(string Verb, string Flag), (string Good, string? Bad)> Overrides = new()
    {
        [("probe", "of")] = ("field", "strength"),
        [("electrode turn", "about")] = ("x", "sideways"),
        [("electrode turn", "name")] = ("plate", null),
        [("electrode corner", "name")] = ("plate", null),
        [("electrode corner", "by-mm")] = ("0.1,0", "1,2,3"),
        [("electrode cut", "name")] = ("plate", null),
        [("electrode repeat", "name")] = ("rodXPlus", null),
        [("electrode repeat", "by-mm")] = ("20,0", "1"),
        [("electrode cut", "size-mm")] = ("1,2", "1"),
        [("electrode cut", "at-mm")] = ("50,11,0", "1"),
        [("electrode fill", "name")] = ("plate", null),
        [("source move", "ion")] = ("heavy", null),
        [("source turn", "ion")] = ("heavy", null),
        [("render still", "ion")] = ("heavy", null),
        [("render film", "ion")] = ("heavy", null),
        [("export", "out")] = ("{root}/out.obj", "{root}/out.bin"),
        [("probe", "out")] = ("{root}/out.svg", "{root}/out.bin"),
        [("render plot", "out")] = ("{root}/out.svg", "{root}/out.bin"),
        [("render section", "out")] = ("{root}/out.pdf", "{root}/out.bin"),
        [("render surface", "box-mm")] = ("0,0,10,10", "1,2"),
        [("render surface", "samples")] = ("41x9", "5x"),
        [("render surface", "camera")] = ("-35,-32", "-35,-95"),
        [("electrode add", "at-mm")] = ("15,10", "1"),
        [("electrode add", "file")] = ("{root}/models/plate.stl", "{root}/models/gas.vti"),
        [("electrode add", "name")] = ("made", null),
        [("electrode copy", "by-mm")] = ("0,0.1", "1"),
        [("electrode set", "name")] = ("rodXPlus", null),
        [("parameter add", "name")] = ("spare", null),
        [("parameter add", "unit")] = ("mm", "furlong"),
        [("parameter tie", "name")] = ("gap", null),
        [("expect", "unit")] = ("us", "mm"),
        [("expect", "value")] = ("8.4", "8.4us"),
        [("expect", "tolerance")] = ("0.01", "1%"),
        [("parameter free", "name")] = ("gap", null),
        [("parameter remove", "name")] = ("spare", null),
    };

    private sealed record Case(string Verb, string Kind, string[] Args, string? RefusedAt);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The whole matrix.</summary>
    [Fact]
    public void EveryVerbHoldsToTheMatrix()
    {
        // The table covers the registry, or the matrix is about fewer verbs than the CLI has.
        Assert.Equal(VerbFlags.ByVerb.Keys.Order(StringComparer.Ordinal), Base.Keys.Order(StringComparer.Ordinal));

        foreach (var flag in VerbFlags.ByVerb.Values.SelectMany(f => f.Values.Concat(f.Optional)).Distinct(StringComparer.Ordinal))
        {
            Assert.True(Samples.ContainsKey(flag), $"--{flag} takes a value and the matrix has no sample for it");
        }

        Project();

        var violations = new List<string>();
        var ran = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var given in Cases())
        {
            foreach (var json in new[] { false, true })
            {
                string[] args = json ? [.. given.Args, "--json"] : given.Args;
                var (code, stdout, stderr) = Run(args);
                var line = $"einzel {string.Join(' ', args)}";

                ran[given.Kind] = ran.GetValueOrDefault(given.Kind) + 1;

                if (code == 6)
                {
                    violations.Add($"EXIT 6: {line}\n    {FirstLine(stderr)}");
                    continue;
                }

                // A value of a single space is a value: a caption may be one, a number or a path
                // cannot. Either the verb takes it or that flag's reader refuses it, located at
                // the flag - never an internal error, and never refused somewhere else.
                if (given.Kind == "spaced")
                {
                    if (code != 0 && !stderr.Contains($" at {given.RefusedAt}:", StringComparison.Ordinal))
                    {
                        violations.Add($"A SPACED VALUE WAS NEITHER TAKEN NOR REFUSED AT {given.RefusedAt}: {line}" + Environment.NewLine + "    " + FirstLine(stderr));
                    }

                    continue;
                }

                if (given.RefusedAt is not { } path)
                {
                    if (stderr.Contains(" at /args/", StringComparison.Ordinal))
                    {
                        violations.Add($"A FORM THE VERB TAKES WAS REFUSED: {line}\n    {FirstLine(stderr)}");
                    }

                    continue;
                }

                if (code != 1 || !stderr.Contains($" at {path}:", StringComparison.Ordinal))
                {
                    violations.Add($"NOT REFUSED AT {path} (exit {code}): {line}\n    {FirstLine(stderr)}");
                    continue;
                }

                if (!json)
                {
                    if (stdout.Length > 0)
                    {
                        violations.Add($"A REFUSAL WROTE TO STDOUT: {line}");
                    }

                    continue;
                }

                try
                {
                    using var document = JsonDocument.Parse(stdout);
                    var error = document.RootElement.GetProperty("errors")[0];

                    if (error.GetProperty("path").GetString() != path
                        || document.RootElement.GetProperty("ran").GetBoolean())
                    {
                        violations.Add($"THE JSON REFUSAL IS NOT AT {path}: {line}\n    {stdout}");
                    }
                }
                catch (Exception malformed) when (malformed is JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    violations.Add($"A --json REFUSAL IS NOT JSON: {line}\n    {FirstLine(stdout)}");
                }
            }
        }

        output.WriteLine(string.Join(", ", ran.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Value} {r.Key}")));

        // The control: a matrix that ran nothing of one kind passes every assertion about it.
        foreach (var kind in new[] { "help", "base", "valid", "empty", "empty-argument", "spaced", "bare", "bare-optional", "garbage", "unknown", "extra" })
        {
            Assert.True(ran.GetValueOrDefault(kind) > 0, $"the matrix ran no '{kind}' case");
        }

        Assert.True(violations.Count == 0, $"{violations.Count} of {ran.Values.Sum()} command lines:\n" + string.Join("\n", violations));
    }

    private static string[] Without(string[] form, string flag)
    {
        var at = Array.IndexOf(form, "--" + flag);

        return at < 0 ? form : [.. form.Take(at), .. form.Skip(at + 2)];
    }

    private static IEnumerable<Case> Cases()
    {
        foreach (var (verb, flags) in VerbFlags.ByVerb.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            var words = verb.Split(' ');
            var given = Base[verb];

            yield return new Case(verb, "help", [.. words, "--help"], null);
            yield return new Case(verb, "base", [.. words, .. given], null);

            // An empty argument, and one of spaces, where the verb takes one: refused at its place
            // among the arguments, where `run ""` reached Path.GetFullPath("") and exited 6.
            if (flags.Positionals > words.Length - 1)
            {
                var at = "/args/" + (words.Length - 1).ToString(CultureInfo.InvariantCulture);
                yield return new Case(verb, "empty-argument", [.. words, ""], at);
                yield return new Case(verb, "empty-argument", [.. words, "  "], at);
            }

            foreach (var flag in flags.Switches.Order(StringComparer.Ordinal))
            {
                // A switch the scratch model cannot be asked for is refused by the command, at
                // the switch, and that refusal is its own test: a cycle mean of a static field.
                if (!given.Contains("--" + flag) && (verb, flag) != ("render surface", "cycle-mean"))
                {
                    yield return new Case(verb, "valid", [.. words, .. Forms.GetValueOrDefault((verb, flag), given), "--" + flag], null);
                }
            }

            foreach (var flag in flags.Values.Concat(flags.Optional).Order(StringComparer.Ordinal))
            {
                // Without the flag itself, where the verb's command line already gives it: a
                // flag given twice is refused, so the case would be about that and not its value.
                var form = Without(Forms.GetValueOrDefault((verb, flag), given), flag);
                var (good, bad) = Overrides.TryGetValue((verb, flag), out var own) ? own : Samples[flag];
                var optional = flags.Optional.Contains(flag);

                yield return new Case(verb, "valid", [.. words, .. form, "--" + flag, good], null);

                // An empty value after '=' is no value: `--out=` reached Path.GetFullPath("") and
                // exited 6. Every flag that takes a value, the optional one included.
                yield return new Case(verb, "empty", [.. words, .. form, $"--{flag}="], "/args/--" + flag);
                yield return new Case(verb, "empty", [.. words, .. form, "--" + flag, ""], "/args/--" + flag);
                yield return new Case(verb, "spaced", [.. words, .. form, $"--{flag}= "], "/args/--" + flag);

                // Bare, a flag that takes a value is refused by name; one whose value may be
                // left off is taken as its default.
                yield return new Case(
                    verb, optional ? "bare-optional" : "bare", [.. words, .. form, "--" + flag], optional ? null : "/args/--" + flag);

                if (bad is not null)
                {
                    // A value that is no number, after a flag whose value may be left off, is a
                    // positional rather than the value; given as the value, with an equals sign,
                    // it is refused by the flag's reader by name.
                    yield return optional
                        ? new Case(verb, "garbage", [.. words, .. form, $"--{flag}={bad}"], "/args/--" + flag)
                        : new Case(verb, "garbage", [.. words, .. form, "--" + flag, bad], "/args/--" + flag);
                }
            }

            yield return new Case(verb, "unknown", [.. words, .. given, "--no-such-flag"], "/args/--no-such-flag");

            // A verb with sub-verbs, given none: its first argument is read as the sub-verb, and
            // one that is none is the verb's own "unknown action", not an argument too many.
            if (verb is "ext" or "agents")
            {
                continue;
            }

            // One more positional argument than the verb takes, whatever the base already gives.
            var positional = CommandLine.Parse([.. words, .. given]).Positional.Count;
            var extra = Enumerable.Repeat("extra-positional", flags.Positionals - positional + 1);

            yield return new Case(
                verb,
                "extra",
                [.. words, .. given, .. extra],
                "/args/" + flags.Positionals.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>A scratch project: the scaffolded model, a study of each kind, an animation spec.</summary>
    private void Project()
    {
        Assert.Equal(0, Program.Main(["init", _root]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "lens.json"), "--from-template", "einzel-lens"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "rods.json"), "--from-template", "quadrupole-rf"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "trap.json"), "--from-template", "linear-ion-trap"]));

        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "front.json"), "--from-template", "tims-front-end"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "mixture.json"), "--from-template", "einzel-lens"]));
        Assert.Equal(0, Program.Main(["ion", "add", Path.Combine(_root, "models", "mixture.json"), "--mz", "600"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "box.json"), "--from-template", "empty-3d-box"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "arc.json"), "--from-template", "empty-3d-box"]));
        Assert.Equal(0, Program.Main([
            "electrode", "add", Path.Combine(_root, "models", "arc.json"), "--shape", "ring", "--name", "arc", "--at-mm", "50,0,0", "--inner-mm", "4", "--outer-mm", "6", "--length-mm", "4",
            "--axis", "z", "--from-deg", "10", "--to-deg", "90", "--volts", "0"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "holed.json"), "--from-template", "empty-3d-box"]));
        Assert.Equal(0, Program.Main(["electrode", "cut", Path.Combine(_root, "models", "holed.json"), "--name", "plate", "--radius-mm", "2"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "planes.json"), "--from-template", "einzel-lens"]));
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "magnet.json"), "--from-template", "einzel-lens"]));
        Assert.Equal(0, Program.Main(["magnet", "add", Path.Combine(_root, "models", "magnet.json")]));
        Assert.Equal(0, Program.Main(["plane", "add", Path.Combine(_root, "models", "planes.json"), "--name", "xy"]));

        // One with an ion that starts from a place of its own, and a second plane its flights can end at.
        File.WriteAllText(Path.Combine(_root, "models", "marks.json"), PlaceCommandTests.WithMarks("xy"));

        // One another model's run wrote, and a model that starts from it.
        Directory.CreateDirectory(Path.Combine(_root, "results"));
        File.WriteAllText(Path.Combine(_root, "results", "other.crossings.csv"),
            "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s\nxy,0,1,1,2,10,0,0,20000,0,0\n");
        Assert.Equal(0, Program.Main(["new", Path.Combine(_root, "models", "recorded.json"), "--from-template", "einzel-lens"]));
        Assert.Equal(0, Program.Main(["source", "from", Path.Combine(_root, "models", "recorded.json"), "--file", Path.Combine(_root, "results", "other.crossings.csv")]));
        var tied = Path.Combine(_root, "models", "tied.json");
        Assert.Equal(0, Program.Main(["new", tied, "--from-template", "einzel-lens"]));
        Assert.Equal(0, Program.Main(["parameter", "add", tied, "--name", "spare", "--unit", "mm", "--value", "2"]));
        Assert.Equal(0, Program.Main(["parameter", "tie", tied, "--name", "gap", "--formula", "boreRadius"]));
        Assert.Equal(0, Program.Main(["expect", Path.Combine(_root, "models", "lens.json"), "--figure", "flightTime"]));

        // A part to put in the empty box.
        File.WriteAllText(Path.Combine(_root, "models", "plate.stl"), ElectrodePartTests.Block([40.0, -12.0, -5.0], [44.0, -6.0, 5.0]));

        // One whose gas has a flow and a pressure from a file already, to take out and to put in again.
        var gassy = Path.Combine(_root, "models", "gassy.json");
        var gas = Path.Combine(_root, "models", "gas.vti");
        Assert.Equal(0, Program.Main(["new", gassy, "--from-template", "tims-analyzer"]));
        File.WriteAllText(gas, GasFieldCommandTests.Vti(("U", 3, 100.0), ("p", 1, 2.0)));
        File.WriteAllText(Path.Combine(_root, "models", "scalar.vti"), GasFieldCommandTests.Vti(("U", 1, 2.0)));
        Assert.Equal(0, Program.Main(["gas", "flow", gassy, "--file", gas]));
        Assert.Equal(0, Program.Main(["gas", "pressure", gassy, "--file", gas, "--unit", "mbar"]));

        // A cloud's stored run, for the plots of it.
        var slit = Path.Combine(_root, "models", "slit.json");
        Assert.Equal(0, Program.Main(["new", slit, "--from-example", "slit-transmission"]));
        Assert.Equal(0, Program.Main(["run", slit]));

        Directory.CreateDirectory(Path.Combine(_root, "studies"));
        Directory.CreateDirectory(Path.Combine(_root, "figures"));

        const string Study = """{ "schemaVersion": "0.1", "name": "s", "model": "../models/reflectron.json", "figureOfMerit": "flightTime", """;

        File.WriteAllText(
            Path.Combine(_root, "studies", "sweep.json"),
            Study + """ "channels": [{ "parameter": "turningDepth", "halfWidth": 0.1, "unit": "mm", "distribution": "normal" }], "draws": 2, "seed": 1 }""");

        File.WriteAllText(
            Path.Combine(_root, "studies", "optimize.json"),
            Study + """ "variables": [{ "parameter": "turningDepth", "minimum": 45, "maximum": 55, "unit": "mm" }], "maximumEvaluations": 2 }""");

        File.WriteAllText(
            Path.Combine(_root, "studies", "scan.json"),
            Study + """ "scan": { "parameter": "turningDepth", "from": 45, "to": 55, "unit": "mm", "points": 2 } }""");

        File.WriteAllText(
            Path.Combine(_root, "studies", "boundary.json"),
            Study + """ "boundary": { "parameter": "turningDepth", "from": 45, "to": 55, "unit": "mm", "threshold": 1e-5, "inside": "below", "maximumEvaluations": 2 } }""");

        File.WriteAllText(
            Path.Combine(_root, "figures", "film.json"),
            """
            {
              "renderSpecVersion": "0.1",
              "model": "../models/reflectron.json",
              "animation": { "framesPerSecond": 2, "phases": [
                { "until": { "value": 2, "unit": "us" }, "rate": { "value": 1, "unit": "us/s" } } ] }
            }
            """);

        File.WriteAllText(Path.Combine(_root, "input.json"), "{}");
    }

    private (int ExitCode, string Stdout, string Stderr) Run(string[] args)
    {
        var fresh = Path.Combine(_root, "fresh-" + Guid.NewGuid().ToString("N"));

        // What an earlier case wrote, so that each command line meets the same project.
        foreach (var stale in new[] { "models/made.json", "out.csv", "out.bin" })
        {
            File.Delete(Path.Combine(_root, stale));
        }

        string[] resolved =
        [
            .. args.Select(a => a
                .Replace("{root}", _root, StringComparison.Ordinal)
                .Replace("{fresh}", fresh, StringComparison.Ordinal)),
        ];

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;
        var previousDirectory = Directory.GetCurrentDirectory();

        try
        {
            // A verb given no project looks for one from the working directory.
            Directory.SetCurrentDirectory(_root);
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(resolved), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
            Directory.SetCurrentDirectory(previousDirectory);

            if (Directory.Exists(fresh))
            {
                Directory.Delete(fresh, recursive: true);
            }
        }
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "(nothing)";

    /// <summary>
    /// A whole-number flag is digits alone, within its own range: no sign, no space, no
    /// exponent, and no count below what the flag can mean.
    /// </summary>
    /// <param name="line">The command line after the model, space separated; <c>_</c> stands for a space inside a value.</param>
    /// <param name="flag">The flag refused.</param>
    /// <remarks>
    /// The shared reader took the place of the still's own, and with it <c>NumberStyles.None</c>
    /// became <c>Integer</c>: <c>--width-px " 1600"</c> and <c>--samples +241</c> began to be
    /// accepted, and <c>--equipotentials -3</c> had never been checked at all.
    /// </remarks>
    [Theory]
    [InlineData("render still {model} --dry-run --width-px _1600", "width-px")]
    [InlineData("render still {model} --dry-run --width-px +1600", "width-px")]
    [InlineData("render still {model} --dry-run --height-px 1e3", "height-px")]
    [InlineData("render still {model} --dry-run --height-px 8", "height-px")]
    [InlineData("render still {model} --dry-run --height-px 99999999999", "height-px")]
    [InlineData("render surface {model} --dry-run --samples +241", "samples")]
    [InlineData("render surface {model} --dry-run --samples 41x+9", "samples")]
    [InlineData("render surface {model} --dry-run --samples 2", "samples")]
    [InlineData("render surface {model} --dry-run --mesh-lines 0", "mesh-lines")]
    [InlineData("render section {model} --dry-run --equipotentials -3", "equipotentials")]
    [InlineData("render section {model} --dry-run --equipotentials 3.0", "equipotentials")]
    [InlineData("probe {model} --line-mm 0,0,0 --to-mm 1,0,0 --samples 1", "samples")]
    [InlineData("probe {model} --line-mm 0,0,0 --to-mm 1,0,0 --samples -5", "samples")]
    [InlineData("compare {model} --ions 0", "ions")]
    [InlineData("compare {model} --ions many", "ions")]
    [InlineData("regime {model} --samples 1", "samples")]
    [InlineData("regime {model} --samples many", "samples")]
    [InlineData("render animation {film} --dry-run --fps 30fps", "fps")]
    [InlineData("render animation {film} --dry-run --fps 0", "fps")]
    [InlineData("render animation {film} --dry-run --width-mm wide", "width-mm")]
    public void AWholeNumberFlagIsDigitsAloneInItsRange(string line, string flag)
    {
        Project();

        var (code, _, stderr) = Run(Words(line));

        output.WriteLine(stderr);

        Assert.Equal(1, code);
        Assert.Contains($" at /args/--{flag}:", stderr, StringComparison.Ordinal);
    }

    /// <summary>The control for the theory above: the same flags, written as they are documented, are taken.</summary>
    /// <param name="line">The command line.</param>
    [Theory]
    [InlineData("render still {model} --dry-run --width-px 1600 --height-px 16")]
    [InlineData("render surface {model} --dry-run --box-mm 0,0,10,10 --samples 241 --mesh-lines 1")]
    [InlineData("render surface {model} --dry-run --box-mm 0,0,10,10 --samples 41x2")]
    [InlineData("render section {model} --dry-run --equipotentials 0")]
    [InlineData("render section {model} --dry-run --format PDF")]
    [InlineData("probe {model} --line-mm 0,0,0 --to-mm 1,0,0 --samples 2")]
    [InlineData("render animation {film} --dry-run --fps 24 --width-mm 80")]
    public void TheSameFlagsAsDocumentedAreTaken(string line)
    {
        Project();

        var (code, _, stderr) = Run(Words(line));

        Assert.True(code == 0, stderr);
    }

    /// <summary>
    /// A bare <c>--progress</c> is the default interval, as it was before bare flags were
    /// refused, on each verb that reports progress; with a number it is that interval.
    /// </summary>
    /// <param name="line">The command line.</param>
    [Theory]
    [InlineData("run {model} --progress")]
    [InlineData("run {model} --progress --json")]
    [InlineData("run {model} --progress 0")]
    [InlineData("render section {model} --dry-run --progress")]
    [InlineData("render section {model} --progress 0.5 --dry-run")]
    [InlineData("render animation {film} --dry-run --progress")]
    [InlineData("render animation {film} --dry-run --progress 2")]
    [InlineData("run --progress {model}")]
    [InlineData("run --progress {model} --json")]
    [InlineData("render section --progress {model} --dry-run")]
    [InlineData("render --progress section {model} --dry-run")]
    [InlineData("render animation --progress {film} --dry-run")]
    [InlineData("run --progress .5 {model}")]
    public void ABareProgressIsTheDefaultInterval(string line)
    {
        Project();

        var (code, _, stderr) = Run(Words(line));

        Assert.True(code == 0, stderr);
        Assert.DoesNotContain("/args/", stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// The control for the third kind: a value that is no interval is still refused, and a flag
    /// that is not of that kind is still refused bare.
    /// </summary>
    [Fact]
    public void OnlyAnOptionalValueMayBeLeftOff()
    {
        Project();

        var (code, _, stderr) = Run(Words("run {model} --progress soon"));

        Assert.Equal(1, code);
        Assert.Contains(" at /args/1:", stderr, StringComparison.Ordinal);
        Assert.Contains("'soon'", stderr, StringComparison.Ordinal);

        // A word that is no number after a bare --progress, with the model before it, is a stray
        // argument: --progress is bare, and run takes one positional.
        Assert.Contains("which it does not take", stderr, StringComparison.Ordinal);

        var (named, _, namedError) = Run(Words("run {model} --progress=soon"));

        Assert.Equal(1, named);
        Assert.Contains("Use 0 to turn it off", namedError, StringComparison.Ordinal);

        var (bare, _, bareError) = Run(Words("run {model} --project"));

        Assert.Equal(1, bare);
        Assert.Contains("--project takes a value", bareError, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>--height</c> takes its two documented words and nothing else, and a refusal quotes
    /// what was typed.
    /// </summary>
    /// <remarks>
    /// It went through a lookup that also took <c>potential-energy</c> - the word a surface's
    /// outcome records, never a documented spelling - and the refusal quoted the value the
    /// lookup mapped to instead of the text given.
    /// </remarks>
    [Fact]
    public void HeightTakesItsDocumentedWordsAndQuotesWhatWasTyped()
    {
        Project();

        foreach (var typed in new[] { "potential-energy", "tall", "Energy" })
        {
            var (code, _, stderr) = Run(Words($"render surface {{model}} --dry-run --height {typed}"));

            Assert.Equal(1, code);
            Assert.Contains(" at /args/--height:", stderr, StringComparison.Ordinal);
            Assert.Contains($"'{typed}'", stderr, StringComparison.Ordinal);
            Assert.Contains("potential, energy", stderr, StringComparison.Ordinal);
        }

        Assert.Equal(["potential", "energy"], Einzel.Commands.SurfaceHeight.Spellings);
        Assert.Equal(Einzel.Commands.SurfaceHeight.Energy, Einzel.Commands.SurfaceHeight.Parse("energy"));
        Assert.Equal(Einzel.Commands.SurfaceHeight.Potential, Einzel.Commands.SurfaceHeight.Parse("potential"));
        Assert.Throws<ArgumentException>(() => Einzel.Commands.SurfaceHeight.Parse("potential-energy"));

        var (taken, stdout, error) = Run(Words("render surface {model} --dry-run --box-mm 0,0,10,10 --height energy --json"));

        Assert.True(taken == 0, error);
        using var document = JsonDocument.Parse(stdout);
        Assert.Equal(Einzel.Commands.SurfaceHeight.Energy, document.RootElement.GetProperty("height").GetString());
    }

    /// <summary>
    /// A flag that names one of a few words refuses any other, where it used to fall back to a
    /// default and say nothing.
    /// </summary>
    /// <param name="line">The command line.</param>
    /// <param name="flag">The flag refused.</param>
    /// <param name="typed">What was typed, which the refusal quotes.</param>
    [Theory]
    [InlineData("render section {model} --dry-run --format pfd", "format", "pfd")]
    [InlineData("render animation {film} --dry-run --format pfd", "format", "pfd")]
    [InlineData("ext register made --project {root} --dry-run --kind objectiv", "kind", "objectiv")]
    [InlineData("ext register made --project {root} --dry-run --kind 1", "kind", "1")]
    [InlineData("init {fresh} --vcs hg", "vcs", "hg")]
    [InlineData("render still {model} --dry-run --view upward", "view", "upward")]
    [InlineData("render surface {model} --dry-run --plane zz", "plane", "zz")]
    public void AWordThatIsNoneOfAFlagsWordsIsRefused(string line, string flag, string typed)
    {
        Project();

        var (code, stdout, stderr) = Run([.. Words(line), "--json"]);

        Assert.Equal(1, code);
        Assert.Contains(" at /args/--" + flag + ":", stderr, StringComparison.Ordinal);
        Assert.Contains($"'{typed}'", stderr, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(stdout);
        Assert.Equal("/args/--" + flag, document.RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
    }

    /// <summary>
    /// <c>--relief</c> and an explicit height scale are two ways of saying how tall, and giving
    /// both is refused: the relief used to be ignored without a word.
    /// </summary>
    /// <param name="scale">The explicit scale's flag and what else it needs.</param>
    [Theory]
    [InlineData("--height-mm-per-v 1")]
    [InlineData("--height energy --height-mm-per-ev 1")]
    public void ReliefAndAnExplicitScaleAreNotGivenTogether(string scale)
    {
        Project();

        var (code, _, stderr) = Run(Words($"render surface {{model}} --dry-run --box-mm 0,0,10,10 --relief 0.2 {scale}"));

        Assert.Equal(1, code);
        Assert.Contains(" at /args/--relief:", stderr, StringComparison.Ordinal);
        Assert.Contains(scale.Split(' ')[^2], stderr, StringComparison.Ordinal);

        // The control: each alone is taken.
        Assert.Equal(0, Run(Words("render surface {model} --dry-run --box-mm 0,0,10,10 --relief 0.2")).ExitCode);
        Assert.Equal(0, Run(Words($"render surface {{model}} --dry-run --box-mm 0,0,10,10 {scale}")).ExitCode);
    }

    /// <summary>
    /// The suggestion for an argument a verb does not take is made from that verb's own flags.
    /// </summary>
    /// <remarks>
    /// Every verb was told "a file to write is --out &lt;file&gt;, and a switch such as --json or
    /// --no-scale takes no value": <c>einzel run m.json --vtu out.vtu</c> was sent to
    /// <c>--out</c>, which <c>run</c> then refused.
    /// </remarks>
    [Fact]
    public void TheSuggestionForAStrayArgumentNamesTheVerbsOwnFlags()
    {
        Project();

        var (code, _, stderr) = Run(Words("run {model} --vtu out.vtu"));

        Assert.Equal(1, code);
        Assert.Contains("'out.vtu'", stderr, StringComparison.Ordinal);
        Assert.Contains("--vtu", stderr, StringComparison.Ordinal);
        Assert.Contains("--progress", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("--out", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("--no-scale", stderr, StringComparison.Ordinal);

        // Where the verb does write a file where it is told, the suggestion says with which flag.
        var (_, _, surface) = Run(Words("render surface {model} --dry-run --no-scale out.png"));

        Assert.Contains("a file to write is --out <file>", surface, StringComparison.Ordinal);
        Assert.Contains("--no-scale", surface, StringComparison.Ordinal);

        var (_, _, probe) = Run(Words("probe {model} --at-mm 0,0,0 extra"));

        Assert.Contains("a file to write is --out <file>", probe, StringComparison.Ordinal);

        // Every flag a suggestion names is one the verb reads.
        foreach (var (verb, flags) in VerbFlags.ByVerb.Where(v => v.Key is not ("ext" or "agents")))
        {
            foreach (System.Text.RegularExpressions.Match named in Regex.Matches(Program.CommandLineProblem([.. verb.Split(' '), .. Enumerable.Repeat("x", flags.Positionals + 1)])!.Suggestion!, @"--([a-z0-9-]+)"))
            {
                Assert.True(flags.Knows(named.Groups[1].Value), $"{verb}: the suggestion names --{named.Groups[1].Value}");
            }
        }
    }

    /// <summary>
    /// <c>einzel schema --units</c> lists the unit symbols a document may use, from the registry
    /// that reads them - which is what an unknown unit's error has always told its reader to run.
    /// </summary>
    [Fact]
    public void SchemaUnitsListsTheUnitRegistry()
    {
        Project();

        var (code, stdout, stderr) = Run(["schema", "--units"]);

        Assert.True(code == 0, stderr);
        Assert.Matches(@"(?m)^mm\s+m\s+0\.001\s*$", stdout);
        Assert.Matches(@"(?m)^kV\s", stdout);

        var (jsonCode, json, _) = Run(["schema", "--units", "--json"]);

        Assert.Equal(0, jsonCode);
        using var document = JsonDocument.Parse(json);
        var units = document.RootElement.GetProperty("units").EnumerateArray().ToList();

        // Every symbol the registry knows, and nothing else.
        Assert.Equal(
            Einzel.Core.Units.UnitRegistry.KnownSymbols.Order(StringComparer.Ordinal),
            units.Select(u => u.GetProperty("symbol").GetString()!).Order(StringComparer.Ordinal));

        var mm = units.Single(u => u.GetProperty("symbol").GetString() == "mm");
        Assert.Equal("m", mm.GetProperty("dimension").GetString());
        Assert.Equal(1e-3, mm.GetProperty("siFactor").GetDouble());

        // And the suggestion that names it is a command line the CLI takes.
        var unknown = Assert.Throws<Einzel.Core.Errors.EinzelException>(() => Einzel.Core.Units.UnitRegistry.Resolve("furlong"));
        Assert.Contains("'einzel schema --units'", unknown.Error.Suggestion, StringComparison.Ordinal);
        Assert.Null(Program.CommandLineProblem(["schema", "--units"]));
    }

    /// <summary>
    /// A flag belongs to the sub-verb that reads it: one sub-verb's flag given to another is
    /// refused, where it was accepted and read by nothing.
    /// </summary>
    /// <param name="line">The command line.</param>
    /// <param name="flag">The flag refused.</param>
    [Theory]
    [InlineData("ext list --project {root} --kind objective", "kind")]
    [InlineData("ext list --project {root} --input {root}/input.json", "input")]
    [InlineData("ext --project {root} --dry-run", "dry-run")]
    [InlineData("ext test made --project {root} --kind objective", "kind")]
    [InlineData("ext test made --project {root} --dry-run", "dry-run")]
    [InlineData("ext register made --project {root} --dry-run --input {root}/input.json", "input")]
    [InlineData("agents tasks --dry-run", "dry-run")]
    [InlineData("agents --dry-run", "dry-run")]
    [InlineData("agents score no-such-task {root} --dry-run", "dry-run")]
    public void AFlagBelongsToTheSubVerbThatReadsIt(string line, string flag)
    {
        Project();

        var (code, _, stderr) = Run(Words(line));

        Assert.Equal(1, code);
        Assert.Contains($" at /args/--{flag}:", stderr, StringComparison.Ordinal);
        Assert.Contains("unknown flag", stderr, StringComparison.Ordinal);
    }

    /// <summary>The control for the theory above: each sub-verb takes its own flags.</summary>
    /// <param name="line">The command line.</param>
    [Theory]
    [InlineData("ext list --project {root}")]
    [InlineData("ext --project {root} --json")]
    [InlineData("ext register made --project {root} --kind analysis --dry-run")]
    [InlineData("agents tasks")]
    [InlineData("agents")]
    [InlineData("ext --json list --project {root}")]
    [InlineData("ext --project {root} list")]
    [InlineData("ext --project {root} --json list")]
    [InlineData("agents --json tasks")]
    [InlineData("render --dry-run section {model}")]
    [InlineData("render --dry-run --width-px 64 --height-px 64 still {model}")]
    public void EachSubVerbTakesItsOwnFlags(string line)
    {
        Project();

        var (code, _, stderr) = Run(Words(line));

        Assert.True(code == 0, stderr);
    }

    /// <summary>
    /// Under <c>--json</c> every refusal is JSON on stdout, whichever layer raised it - and one
    /// document, never two.
    /// </summary>
    /// <param name="line">The command line, refused by the command and not by the command line.</param>
    /// <param name="path">Where the first error is located.</param>
    /// <remarks>
    /// A refusal made in the command line was JSON; one thrown from a command - a relief of
    /// zero, a box written backwards, a cycle mean of a static field, a destination that cannot
    /// be written - left stdout empty, so an agent had an exit code and nothing to parse.
    /// </remarks>
    [Theory]
    [InlineData("render surface {model} --dry-run --box-mm 0,0,10,10 --relief 0", "/args/--relief")]
    [InlineData("render surface {model} --dry-run --box-mm 10,10,0,0", "/args/--box-mm")]
    [InlineData("render surface {model} --dry-run --box-mm -1e308,0,1e308,1", "/args/--box-mm")]
    [InlineData("render surface {model} --dry-run --box-mm 0,-1e308,1,1e308", "/args/--box-mm")]
    [InlineData("render surface {model} --dry-run --box-mm 0,0,10,10 --cycle-mean", "/args/--cycle-mean")]
    [InlineData("render surface {model} --dry-run --box-mm 0,0,10,10 --plane zz", "/args/--plane")]
    [InlineData("render surface {model} --dry-run", "/args/--box-mm")]
    [InlineData("render surface {model} --box-mm 0,0,10,10 --samples 21 --out {root}", "/args/--out")]
    [InlineData("render surface {model} --box-mm 0,0,10,10 --samples 21 --out {model}", "/args/--out")]
    [InlineData("render still {model} --width-px 32 --height-px 32 --out {root}", "/args/--out")]
    [InlineData("render still {model} --dry-run --out {root}", "/args/--out")]
    [InlineData("render section {model} --dry-run --out {root}", "/args/--out")]
    [InlineData("render section {film} --dry-run --out {film}", "/args/--out")]
    [InlineData("render animation {film} --dry-run --out {model}", "/args/--out")]
    [InlineData("render animation {film} --dry-run --out {film}", "/args/--out")]
    [InlineData("probe {model} --at-mm 0,0,0 --dry-run --csv {model}", "/args/--csv")]
    [InlineData("probe {model} --at-mm 0,0,0 --dry-run --csv {root}", "/args/--csv")]
    [InlineData("render section {model} --at-us -1 --dry-run", "/args/--at-us")]
    [InlineData("probe {model} --at-mm 0,0,0 --at-us -1", "/args/--at-us")]
    [InlineData("new {root}/models/made.json --from-example no-such-example", null)]
    [InlineData("validate {root}/models/missing.json", "/")]
    [InlineData("validate {root}/nowhere/missing.json", "/")]
    [InlineData("run {root}/models/missing.json --progress 0", "/")]
    public void EveryRefusalUnderJsonIsOneJsonDocument(string line, string? path)
    {
        Project();

        var (code, stdout, stderr) = Run([.. Words(line), "--json"]);

        output.WriteLine(stderr);

        Assert.Equal(1, code);

        // One document: a second one after it would not parse.
        using var document = JsonDocument.Parse(stdout);
        var errors = document.RootElement.GetProperty("errors");

        Assert.False(document.RootElement.GetProperty("ran").GetBoolean());
        Assert.True(errors.GetArrayLength() > 0);
        Assert.False(string.IsNullOrEmpty(errors[0].GetProperty("code").GetString()));

        if (path is not null)
        {
            Assert.Equal(path, errors[0].GetProperty("path").GetString());
        }

        // And without --json, stdout is left alone, as it was.
        Assert.Equal(string.Empty, Run(Words(line)).Stdout);
    }

    /// <summary>
    /// One mistake with one flag is located at that flag by every verb: <c>--at-us -1</c> is at
    /// <c>/args/--at-us</c> whichever verb was handed it, including the two that take no instant.
    /// </summary>
    /// <remarks>
    /// The command layer located flag errors at pointers of its own and the CLI translated only
    /// the surface's, so the same mistake came back at <c>/args/--at-us</c>, <c>/probe/at-us</c>
    /// and <c>/render/at-us</c> - and an export at the probe's, because it borrowed the probe's
    /// check.
    /// </remarks>
    [Theory]
    [InlineData("probe {model} --at-mm 0,0,0 --at-us -1")]
    [InlineData("render section {model} --at-us -1 --dry-run")]
    [InlineData("render surface {model} --box-mm 0,0,10,10 --at-us -1 --dry-run")]
    [InlineData("render still {model} --at-us -1 --dry-run")]
    [InlineData("render animation {film} --at-us -1 --dry-run")]
    [InlineData("export {model} --composite --at-us -1 --dry-run")]
    public void TheSameFlagMistakeIsLocatedTheSameWayByEveryVerb(string line)
    {
        Project();

        var (code, stdout, stderr) = Run([.. Words(line), "--json"]);

        output.WriteLine(stdout);
        output.WriteLine(stderr);

        Assert.Equal(1, code);

        using var document = JsonDocument.Parse(stdout);
        Assert.Equal("/args/--at-us", document.RootElement.GetProperty("errors")[0].GetProperty("path").GetString());
    }

    /// <summary>
    /// <c>--json=true</c> is <c>--json</c> on every path, a refusal thrown from a command included:
    /// that path asked the raw arguments for the literal "--json" while everything else asked the
    /// parsed command line.
    /// </summary>
    [Fact]
    public void JsonWithAValueIsJsonForEveryRefusal()
    {
        Project();

        foreach (var line in new[] { "render surface {model} --dry-run --box-mm 10,10,0,0", "validate {root}/models/missing.json" })
        {
            var (code, stdout, stderr) = Run([.. Words(line), "--json=true"]);
            output.WriteLine(stderr);

            Assert.Equal(1, code);
            using var document = JsonDocument.Parse(stdout);
            Assert.False(document.RootElement.GetProperty("ran").GetBoolean());
        }
    }

    /// <summary>
    /// An animation's frames and its manifest are written all together or not at all: one frame
    /// that cannot be written leaves the earlier film as it was and no manifest.
    /// </summary>
    /// <remarks>
    /// Each frame was its own write, so a failure at frame 3 left frames 0 to 2 of the new film
    /// beside the rest of the old one, and no manifest describing either.
    /// </remarks>
    [Fact]
    public void AFilmIsWrittenWholeOrNotAtAll()
    {
        Project();

        var folder = Path.Combine(_root, "film-out");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "frame-00000.svg"), "old");
        Directory.CreateDirectory(Path.Combine(folder, "frame-00002.svg"));

        var (code, _, stderr) = Run(Words("render animation {film} --out {root}/film-out"));
        output.WriteLine(stderr);

        Assert.Equal(1, code);
        Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "frame-00000.svg")));
        Assert.False(File.Exists(Path.Combine(folder, "frame-00001.svg")));
        Assert.False(File.Exists(Path.Combine(folder, "frames.json")));

        // A failure part way through writing the film, and another part way through putting it in
        // place: each leaves the old film as it was, no manifest, and nothing staged beside it.
        foreach (var phase in new[] { "write", "place" })
        {
            Directory.Delete(Path.Combine(folder, "frame-00002.svg"), recursive: true);
            File.WriteAllText(Path.Combine(folder, "frame-00002.svg"), "old two");

            Einzel.Commands.ArtifactFiles.Failing.Value = (at, index) =>
            {
                if (at == phase && index == 3)
                {
                    throw new IOException($"failed on purpose while {phase}");
                }
            };

            try
            {
                Assert.Equal(1, Run(Words("render animation {film} --out {root}/film-out")).ExitCode);
            }
            finally
            {
                Einzel.Commands.ArtifactFiles.Failing.Value = null;
            }

            Assert.Equal("old", File.ReadAllText(Path.Combine(folder, "frame-00000.svg")));
            Assert.Equal("old two", File.ReadAllText(Path.Combine(folder, "frame-00002.svg")));
            Assert.False(File.Exists(Path.Combine(folder, "frames.json")));
            Assert.Equal(["frame-00000.svg", "frame-00002.svg"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

            File.Delete(Path.Combine(folder, "frame-00002.svg"));
            Directory.CreateDirectory(Path.Combine(folder, "frame-00002.svg"));
        }

        // The control: with nothing in the way the whole film and its manifest are written.
        Directory.Delete(Path.Combine(folder, "frame-00002.svg"));
        Assert.Equal(0, Run(Words("render animation {film} --out {root}/film-out")).ExitCode);
        Assert.True(File.Exists(Path.Combine(folder, "frames.json")));
        Assert.NotEqual("old", File.ReadAllText(Path.Combine(folder, "frame-00000.svg")));
    }

    /// <summary>
    /// A refused <c>--mesh-lines</c> states the range the surface takes, which starts at one: the
    /// reader took 0 as its minimum while the request check refused anything below 1, so the
    /// message advertised a value the command then refused.
    /// </summary>
    [Fact]
    public void MeshLinesAdvertisesTheRangeItTakes()
    {
        Project();

        var (code, _, stderr) = Run(Words("render surface {model} --dry-run --box-mm 0,0,10,10 --mesh-lines -1"));
        output.WriteLine(stderr);

        Assert.Equal(1, code);
        Assert.Contains("1 or more", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("0 or more", stderr, StringComparison.Ordinal);

        // And 0 is refused by the reader, with the same range, not by a second rule after it.
        var (zero, _, zeroError) = Run(Words("render surface {model} --dry-run --box-mm 0,0,10,10 --mesh-lines 0"));
        Assert.Equal(1, zero);
        Assert.Contains("1 or more", zeroError, StringComparison.Ordinal);
    }

    /// <summary>
    /// No figure is written over a file the command reads - the render spec it was handed as well
    /// as the model - and a frame folder holding the spec under the manifest's name is refused
    /// before a frame is drawn.
    /// </summary>
    /// <remarks>
    /// The guard covered only the model, so <c>render section fig.json --out fig.json</c> drew the
    /// figure and wrote it over the spec that described it; and an animation's folder was checked
    /// against nothing, so a spec called <c>frames.json</c> beside the frames was replaced by the
    /// manifest.
    /// </remarks>
    [Fact]
    public void NoFigureIsWrittenOverTheSpecItWasDrawnFrom()
    {
        Project();

        var film = Path.Combine(_root, "figures", "film.json");
        var before = File.ReadAllText(film);

        var (code, _, stderr) = Run(Words("render section {film} --out {film}"));
        output.WriteLine(stderr);

        Assert.Equal(1, code);
        Assert.Contains(" at /args/--out:", stderr, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(film));

        // A spec named as the manifest is named, in the folder the frames go to.
        var frames = Path.Combine(_root, "figures", "frames.json");
        File.Copy(film, frames);

        var (filmCode, _, filmError) = Run(Words("render animation {root}/figures/frames.json --out {root}/figures"));
        output.WriteLine(filmError);

        Assert.Equal(1, filmCode);
        Assert.Contains(" at /args/--out:", filmError, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(frames));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "figures"), "frame-*"));

        // The control: the same spec, frames into a folder of their own.
        Assert.Equal(0, Run(Words("render animation {root}/figures/frames.json --out {root}/films")).ExitCode);
        Assert.Equal(before, File.ReadAllText(frames));
    }

    /// <summary>
    /// A verb that writes its own answer under <c>--json</c> writes one document, whether the
    /// answer is a result or a list of what is wrong.
    /// </summary>
    [Fact]
    public void AVerbThatAnswersForItselfWritesOneDocument()
    {
        Project();

        var broken = Path.Combine(_root, "models", "broken.json");
        File.WriteAllText(broken, File.ReadAllText(Path.Combine(_root, "models", "reflectron.json")).Replace("\"kV\"", "\"furlong\"", StringComparison.Ordinal));

        foreach (var verb in new[] { "validate", "run", "solve", "preview" })
        {
            var (code, stdout, _) = Run([verb, broken, "--json"]);

            Assert.NotEqual(0, code);
            Assert.NotEqual(6, code);

            using var document = JsonDocument.Parse(stdout);
            Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        }
    }

    private static string[] Words(string line) =>
        [
            .. line
                .Replace("{model}", Model, StringComparison.Ordinal)
                .Replace("{film}", "{root}/figures/film.json", StringComparison.Ordinal)
                .Split(' ')
                .Select(w => w.Replace('_', ' ')),
        ];

    /// <summary>
    /// No number or enumeration on the command line is parsed anywhere but the two readers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <c>Parse</c> on what somebody typed throws on a typo, and the throw reaches the handler
    /// for defects in the engine: <c>--fps 30fps</c> and <c>--ions many</c> were exit 6 with a
    /// stack trace and a request to report a bug. A <c>TryParse</c> of its own is quieter and
    /// still a second rule - which is how one flag came to take " 1600" and another not.
    /// </para>
    /// <para>
    /// So the CLI's source may parse a number in <c>TryNumber</c> and <c>TryWhole</c> and nowhere
    /// else, and may not call a throwing <c>Parse</c> or <c>Convert</c> on text at all. Read
    /// from the source, like the registry's own test, so that it holds for a flag nobody has
    /// written yet.
    /// </para>
    /// </remarks>
    [Fact]
    public void NumbersOnTheCommandLineAreParsedByTheReadersAlone()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "src", "Einzel.Cli", "Program.cs")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);

        var source = string.Concat(Directory.GetFiles(Path.Combine(directory!.FullName, "src", "Einzel.Cli"), "*.cs")
            .Order(StringComparer.Ordinal)
            .Select(File.ReadAllText)).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Empty(Throwing(source));

        // Every TryParse sits in one of the two readers.
        var starts = Regex.Matches(source, @"\n    (?:private|public|internal) static [^\n(]*? (\w+)\(").ToList();
        var parsers = new List<string>();

        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1].Index : source.Length;

            if (source[starts[i].Index..end].Contains("TryParse(", StringComparison.Ordinal))
            {
                parsers.Add(starts[i].Groups[1].Value);
            }
        }

        output.WriteLine("TryParse in: " + string.Join(", ", parsers));

        // The control: the scan finds the readers, so an empty list above is not a scan that
        // matched nothing.
        // CommandNumber.Parses is the one rule for what parses as a number, asked by the parser,
        // SubVerb and the real-number reader alike; TryWhole reads a whole one.
        Assert.Equal(["Parses", "TryWhole"], parsers.Order(StringComparer.Ordinal));

        // And it has teeth: the lines this replaced are caught.
        Assert.Single(Throwing("FramesPerSecond = int.Parse(fps, CultureInfo.InvariantCulture)"));
        Assert.Single(Throwing("? double.Parse(width, CultureInfo.InvariantCulture)"));
        Assert.Single(Throwing("Enum.Parse<ExtensionKind>(text)"));
        Assert.Single(Throwing("Convert.ToInt32(count)"));
        Assert.Empty(Throwing("var options = CommandLine.Parse(args); JsonNode.Parse(text); JsonDocument.Parse(text);"));
    }

    private static List<string> Throwing(string source) =>
        [
            .. Regex.Matches(
                    source,
                    @"\b(?:s?byte|u?short|u?int|u?long|float|double|decimal|bool|U?Int(?:16|32|64)|Single|Double|Decimal|Boolean|Enum|DateTime|DateTimeOffset|TimeSpan|Guid|BigInteger|Half)\.Parse(?:Exact)?\s*[<(]|\bConvert\.(?:To|ChangeType)\w*\s*\(")
                .Select(m => m.Value),
        ];
}
