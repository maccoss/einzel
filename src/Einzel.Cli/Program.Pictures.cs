using Einzel.Core.Model;
using System.Globalization;
using Einzel.Commands;
using Einzel.Core.Errors;
using Einzel.Core.Results;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Cli;

public static partial class Program
{
    /// <summary>
    /// Draws a model, headlessly: vector sections and animations, and raster stills.
    /// </summary>
    /// <remarks>
    /// <c>still</c> was named here and refused for as long as nothing rasterized, because
    /// "not built yet" and "you spelled it wrong" are different problems. It is built now,
    /// and it draws what the interactive viewport draws.
    /// </remarks>
    private static int Render(string[] args, CommandLine options)
    {
        // The kind wherever the flags are (`render --dry-run surface m.json`), as VerbFlags.For
        // reads it. A first word that is no kind, after flags, is the model of an implicit
        // section, as it always was: `render --out x.svg m.json`.
        var kind = VerbFlags.SubVerb(args) is { } word
            && (word is "section" or "still" or "film" or "animation" or "surface" or "plot" || !args[1].StartsWith('-'))
            ? word
            : null;

        if (kind is "still")
        {
            return Still(options);
        }

        if (kind is "film")
        {
            return FilmOf(options);
        }

        if (kind is "animation")
        {
            return Animation(options);
        }

        if (kind is "surface")
        {
            return Surface(options);
        }

        if (kind is "plot")
        {
            return Plot(options);
        }

        var positional = kind is null ? options.Positional : options.Positional.Skip(1).ToList();

        // `render` alone names no kind: every kind's usage, where it printed the section's alone
        // and a reader could not learn from it that stills, surfaces and animations exist.
        if (kind is null && positional.Count == 0)
        {
            return UsageRefusal(options, VerbHelp.For(["render"], Usage)!.Text(), "render needs a kind and a model");
        }

        if (kind is not (null or "section") || positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel render section <model.json | figures/spec.json> [--out <file>] "
                + "[--at-us <t>] [--progress <seconds>]");
            Console.Error.WriteLine(
                "       [--format svg|pdf] [--equipotentials N] [--width-mm W] [--no-trajectory]");
            Console.Error.WriteLine(
                "       [--plane xy|xz|yz [--offset-mm <d>]] [--caption <text>] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("draws a plane through the instrument as line work");
            Console.Error.WriteLine(
                "  --plane  where to cut, moved along its normal by --offset-mm; the model's own plane when not said");
            Console.Error.WriteLine(
                "  --at-us  the instant to draw a driven field, or a diffusive density, at");
            Console.Error.WriteLine(
                "  --width-mm  the page width in millimeters of paper (160 is a page, 80 a column), not a window onto the model");

            return UsageRefusal(options, string.Empty, kind is null && positional.Count == 0 ? "render needs a kind and a model" : "render section needs a model");
        }

        // TryParse rather than Parse: "5us" is the caller's mistake, and Parse threw it through
        // to the handler for defects in the engine, exit 6.
        if (!TryNumberFlag(options, "at-us", "a time in microseconds", out var sectionAt)
            || !TryNumberFlag(options, "width-mm", "a width in millimeters", out var sectionWidth)
            || !TryChoiceFlag(options, "plane", [.. RenderCommand.Planes], out var plane, exact: true)
            || !TryNumberFlag(options, "offset-mm", "a number of millimeters", out var planeOffset)
            || !TryWholeFlag(options, "equipotentials", 0, 0, 1000, out var sectionLevels, "a whole number of contour levels")
            || !TryChoiceFlag(options, "format", FormatNames, out var sectionFormat))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (plane is null && planeOffset is not null)
        {
            Refuse(options, "offset-mm", "--offset-mm says where along its normal the plane is, and there is no plane: give --plane xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(positional[0]);

        // A render spec names its own model (RND-2), so either may be handed in and
        // the spec is the one that travels with the paper.
        var isSpec = ReadsAsSpec(given);

        var (spec, modelPath) = isSpec
            ? RenderCommand.ReadSpec(given)
            : (new RenderSpec { Model = given }, ModelPath: given);

        spec = spec with
        {
            Format = FormatOf(sectionFormat, RenderCommand.FormatNamed(options.PathValue(PathOption.Out)) ?? spec.Format),
            WidthMm = sectionWidth ?? spec.WidthMm,
            Equipotentials = options.Has("equipotentials") ? sectionLevels : spec.Equipotentials,
            Trajectory = !options.Has("no-trajectory") && spec.Trajectory,
            Caption = options.Value("caption") ?? spec.Caption,

            // The unit is in the flag's name, which is how --width-mm already does it.
            // A bare --at would be ambiguous between microseconds and seconds by a
            // factor of a million, and this is the same rule that makes {"energy": 4000}
            // a validation error in a model document.
            AtSeconds = sectionAt is { } at ? at * 1e-6 : spec.AtSeconds,
            InstantFromFlag = sectionAt is not null,
        };

        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        if (!TryProgress(options, out var sectionProgress))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var outcome = RenderCommand.Section(
            modelPath, new ProjectLayout(root), spec, options.PathValue(PathOption.Out), options.Has("dry-run"),
            sectionProgress, isSpec ? given : null, plane, planeOffset ?? 0.0);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {artifact}" : $"would write {artifact}");
        }

        Console.Out.WriteLine(
            $"{outcome.PageMm[0]:F0} by {outcome.PageMm[1]:F0} mm, "
            + $"{outcome.Paths.Values.Sum()} paths, {outcome.TextRuns} labels");

        Console.Out.WriteLine(
            $"decimated to {outcome.DecimationToleranceMm:G3} mm; trajectory "
            + $"{outcome.TrajectoryPointsSampled} points to {outcome.TrajectoryPoints}");

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Draws a stored result as a graph: arrival times, a landing pattern, a scan.</summary>
    private static int Plot(CommandLine options)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel render plot <results/x.result.json | results/x.scan.json | model.json>");
            Console.Error.WriteLine(
                "       [--of " + string.Join("|", PlotCommand.Kinds) + "] [--bins N] [--out <file>] [--csv <file>]");
            Console.Error.WriteLine(
                "       [--format svg|pdf] [--width-mm W] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine("draws what a run or a scan stored; a model stands for its last run");

            return (int)ExitCode.ValidationFailure;
        }

        if (!TryChoiceFlag(options, "of", PlotCommand.Kinds, out var of)
            || !TryWholeFlag(options, "bins", 0, PlotCommand.FewestBins, PlotCommand.MostBins, out var bins, "a whole number of bins")
            || !TryNumberFlag(options, "width-mm", "a width in millimeters", out var width)
            || !TryChoiceFlag(options, "format", FormatNames, out var format))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(positional[0]);

        // A stored document is in a project's results folder, so the project is the folder that
        // is in, whether or not there are models beside it.
        var holder = Path.GetDirectoryName(given);
        var layout = new ProjectLayout(
            options.PathValue(PathOption.Project)
            ?? (string.Equals(Path.GetFileName(holder), "results", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(holder)
                : null)
            ?? InferProjectRoot(given));

        var outcome = PlotCommand.Write(
            PlotCommand.Read(PlotCommand.Stored(given, layout), of, bins > 0 ? bins : null),
            layout,
            options.PathValue(PathOption.Out),
            format is null ? null : FormatOf(format, FigureFormat.Svg),
            options.PathValue(PathOption.Csv),
            width ?? PlotCommand.DefaultWidthMm,
            options.Has("dry-run"));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        foreach (var artifact in outcome.Artifacts)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {artifact}" : $"would write {artifact}");
        }

        Console.Out.WriteLine(outcome.Title);

        foreach (var note in outcome.Notes)
        {
            Console.Out.WriteLine("  " + note);
        }

        if (outcome.Available.Count > 1)
        {
            Console.Out.WriteLine("  can also be drawn with --of " + string.Join(" or ", outcome.Available.Where(a => a != outcome.Of)));
        }

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Draws a model to a PNG, as the interactive viewport would show it.</summary>
    /// <remarks>
    /// <para>
    /// The pixel sizes carry their unit in the flag's name, the way <c>--width-mm</c> and
    /// <c>--at-us</c> do: a bare <c>--width</c> beside a section's millimeters would be one
    /// word meaning two things in one verb.
    /// </para>
    /// <para>
    /// Warnings go to stderr (CLI-2) and into the PNG itself (GRD-2), and a validity
    /// violation also puts a hatched band across the bottom of the picture (RND-11).
    /// </para>
    /// </remarks>
    private static int Still(CommandLine options) =>
        TryNumberFlag(options, "ions-at-us", "a number of microseconds", out var ionsAt)
        && TryNumberFlag(options, "select-at-us", "a number of microseconds", out var selectAt)
            ? Picture(options, ionsAt, selectAt, film: null)
            : (int)ExitCode.ValidationFailure;

    /// <summary>Films the ions moving along their paths: the still's picture, at one instant after another, as a GIF.</summary>
    private static int FilmOf(CommandLine options)
    {
        if (!TryNumberFlag(options, "speed", "a number of times the ordinary speed", out var speed)
            || !TryWholeFlag(options, "fps", 0, 1, 50, out var fps, "a whole number of frames per second"))
        {
            return (int)ExitCode.ValidationFailure;
        }

        return Picture(options, ionsAt: null, selectAt: null, new FilmRequest(speed ?? 1.0, fps > 0 ? fps : null));
    }

    /// <summary>What a still and a film have in common: the picture.</summary>
    private static int Picture(CommandLine options, double? ionsAt, double? selectAt, FilmRequest? film)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.WriteLine(
                $"usage: einzel render {(film is null ? "still <model.json> [--out <file.png>]" : "film <model.json> [--out <file.gif>] [--speed n] [--fps n]")} "
                + "[--view " + string.Join("|", ViewportPicture.Views.Keys) + "]");
            Console.Error.WriteLine(
                "       [--camera az,el,x,y,z,half-width,half-height]");
            Console.Error.WriteLine(
                $"       [--width-px N] [--height-px N] [--see-through] [--through-metal] [--color-ions energy|mz|fate] {(film is null ? "[--ions-at-us t] " : string.Empty)}[--hide <electrode>]...");
            Console.Error.WriteLine(
                "       [--cut xy|xz|yz [--offset-mm d] [--cut-tilt a,b] [--cut-keeps positive|negative] [--cut-lines positive|negative] [--cut-color potential|field]]");
            Console.Error.WriteLine(
                $"       [--measure-mm x,y,z:x,y,z[:digits]] [--select-ion n [--ion <name>]{(film is null ? " [--select-at-us t]" : string.Empty)}]");
            Console.Error.WriteLine(
                "       [--no-scale] [--dry-run] [--json]");

            return (int)ExitCode.ValidationFailure;
        }

        var modelPath = positional[0];
        if (!TryChoiceFlag(options, "view", ViewportPicture.Views.Keys, out var named, exact: true))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var view = named ?? "iso";

        if (!TryPictureSize(
                options, film is null ? "a still" : "a film", out var width, out var height, film is null ? 1600 : 960, film is null ? 1000 : 600)
            || !TryChoiceFlag(options, "cut", ["xy", "xz", "yz"], out var cut, exact: true)
            || !TryNumberFlag(options, "offset-mm", "a number of millimeters", out var cutOffset)
            || !TryChoiceFlag(options, "cut-keeps", ["positive", "negative"], out var keeps, exact: true)
            || !TryChoiceFlag(options, "cut-color", ["potential", "field"], out var colored, exact: true)
            || !TryChoiceFlag(options, "cut-lines", ["positive", "negative"], out var lines, exact: true)
            || !TryChoiceFlag(options, "color-ions", FlightColors.Spellings, out var ions, exact: true))
        {
            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && cutOffset is not null)
        {
            Refuse(options, "offset-mm", "--offset-mm says where along its normal the cutting plane is, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && colored is not null)
        {
            Refuse(options, "cut-color", "--cut-color says what the cutting plane is colored by, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && keeps is not null)
        {
            Refuse(options, "cut-keeps", "--cut-keeps says which side of the cutting plane keeps its metal, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        if (cut is null && lines is not null)
        {
            Refuse(options, "cut-lines", "--cut-lines says which face of the cutting plane the equipotentials are drawn on, and there is no plane: give --cut xy, xz or yz with it");

            return (int)ExitCode.ValidationFailure;
        }

        CutTilt tilt = default;

        if (options.Value("cut-tilt") is { } leaning)
        {
            if (cut is null)
            {
                Refuse(options, "cut-tilt", "--cut-tilt says how far the cutting plane is turned out of xy, xz or yz, and there is no plane: give --cut with it");

                return (int)ExitCode.ValidationFailure;
            }

            var turns = leaning.Split(',').Select(w => CommandNumber.Parses(w.Trim(), out var n) ? n : double.NaN).ToList();

            if (turns.Count != 2 || !turns.TrueForAll(double.IsFinite))
            {
                Refuse(
                    options,
                    "cut-tilt",
                    $"--cut-tilt is two numbers of degrees, about the plane's first axis and then about its second; got '{leaning}'",
                    "for example --cut xz --cut-tilt 0,45, the xz plane turned 45 degrees about z");

                return (int)ExitCode.ValidationFailure;
            }

            tilt = new CutTilt(turns[0], turns[1]);
        }

        StillCamera? camera = null;

        if (options.Value("camera") is { } spelled)
        {
            if (named is not null)
            {
                Refuse(options, "camera", "--camera and --view both say where to look from: give one", "leave --view out; a camera names its own angles");

                return (int)ExitCode.ValidationFailure;
            }

            // Each number by the command line's own reader, as every number it is given is read.
            var words = spelled.Split(',');
            var numbers = words.Select(w => CommandNumber.Parses(w.Trim(), out var n) ? n : double.NaN).ToList();

            if (!StillCamera.TryFrom(numbers, out camera, out var problem, words))
            {
                Refuse(options, "camera", problem!, "for example --camera -32,24,0,0,0,40,25, which the window's Save picture writes for you");

                return (int)ExitCode.ValidationFailure;
            }
        }

        if (!TryAskedAbout(options, selectAt, out var measured, out var selected))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        var outcome = StillCommand.Execute(
            modelPath,
            new ProjectLayout(root),
            view,
            width,
            height,
            options.Has("see-through"),
            options.PathValue(PathOption.Out),
            options.Has("dry-run"),
            scale: !options.Has("no-scale"),
            hide: [.. options.Values("hide").OfType<string>()],
            cut: cut,
            cutOffsetMm: cutOffset,
            camera: camera,
            cutKeepsPositive: keeps is null ? null : keeps == "positive",
            cutByStrength: colored == "field",
            cutLinesPositive: lines is null ? null : lines == "positive",
            cutTilt: tilt,
            throughMetal: options.Has("through-metal"),
            ionsAtUs: ionsAt,
            film: film,
            coloredBy: ions is null ? FlightColoring.Energy : (FlightColoring)FlightColors.Spellings.ToList().IndexOf(ions),
            measured: measured,
            selected: selected);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(outcome.Written ? $"wrote {outcome.Artifact}" : $"would write {outcome.Artifact}");

        Console.Out.WriteLine(
            $"{outcome.Width} by {outcome.Height} px, "
            + (outcome.Camera is null ? $"{outcome.View} view" : "from the camera given")
            + (outcome.SeeThrough ? ", conductors translucent" : string.Empty)
            + (outcome.FlightsThroughMetal ? ", flights behind metal drawn pale" : string.Empty)
            + (outcome.IonsColoredBy switch
            {
                "mz" => ", ions colored by m/z, " + string.Join(", ", outcome.IonColors.Select(entry => $"{entry.Label} {entry.Color}")),
                "fate" => ", ions colored by how each flight ended",
                _ => string.Empty,
            })
            + $"; {outcome.Electrodes} electrodes, {outcome.FieldLevels} equipotential levels, "
            + $"{outcome.Trajectories} trajectories, {outcome.DensityShells} density contours"
            + (outcome.ScaleMm is { } arm
                ? $"; ruler arms {ScaleIndicator.Format(arm)} along {string.Join(", ", outcome.ScaleAxes)}, {outcome.ScaleCorner}"
                : string.Empty)
            + (outcome.Cut is { } plane ? string.Create(CultureInfo.InvariantCulture, $"; cut on {plane} at {outcome.CutOffsetMm:G6} mm{(outcome.CutTilt is { } turned ? ", " + new CutTilt(turned[0], turned[1]).Words(plane) : string.Empty)}") : string.Empty)
            + (outcome.IonsAtUs is { } shown ? string.Create(CultureInfo.InvariantCulture, $"; {outcome.IonsInFlight} ions in flight at {shown:G6} us") : string.Empty)
            + (outcome.Film is { } filmed ? string.Create(CultureInfo.InvariantCulture, $"; {filmed.Frames} frames over {filmed.Seconds:0.#} s, from {filmed.FromUs:G5} to {filmed.ToUs:G5} us") : string.Empty)
            + (outcome.Hidden.Count > 0 ? $"; hidden: {string.Join(", ", outcome.Hidden)}" : string.Empty)
            + (outcome.Measured is { } distance ? $"; the line measured is {distance.Length}" : string.Empty)
            + (outcome.Tainted ? "; marked with a hatched band for a validity violation" : string.Empty));

        if (outcome.SelectedIon is { } one)
        {
            Console.Out.WriteLine($"{one.Name}: {string.Join("; ", one.Says)}");
        }

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Reads the distance and the ion to draw over a picture.</summary>
    private static bool TryAskedAbout(CommandLine options, double? at, out MeasuredSpan? measured, out SelectedIon? selected)
    {
        (measured, selected) = (null, null);

        if (options.Value("measure-mm") is { } spelled
            && (measured = MeasuredSpan.Parse(spelled, w => CommandNumber.Parses(w, out var n) ? n : null)) is null)
        {
            Refuse(
                options, "measure-mm", $"--measure-mm is two different places in millimeters with a colon between them, x,y,z:x,y,z, and after another how many digits, 0 to {MeasuredSpan.MostDigits}, to write the length to; got '{spelled}'",
                "for example --measure-mm 0,0,0:0,5.7,0, or --measure-mm 0,0,0:0,5.7,0:2");

            return false;
        }

        if (!TryWholeFlag(options, "select-ion", 0, 1, int.MaxValue, out var member, "an ion's number,"))
        {
            return false;
        }

        var kind = options.Value("ion");

        if (member == 0 && (kind is not null || at is not null))
        {
            Refuse(options, kind is not null ? "ion" : "select-at-us", $"--{(kind is not null ? "ion says which kind of ion" : "select-at-us says where on its path")} the one selected is, and none is: give --select-ion with it");

            return false;
        }

        selected = member == 0 ? null : new SelectedIon(member, kind, at);

        return true;
    }

    /// <summary>The usage of <c>einzel render surface</c>.</summary>
    private const string SurfaceUsage =
        """
        usage: einzel render surface <model.json> [--plane xy|xz|yz] [--offset-mm d]
               [--box-mm a0,b0,a1,b1] [--samples N|NxM] [--mesh-lines N]
               [--ions [--color-ions mz|fate]]
               [--height potential|energy] [--relief F] [--height-mm-per-v X | --height-mm-per-ev X]
               [--at-us t] [--cycle-mean] [--view iso|side|front|top | --camera az,el]
               [--width-px N] [--height-px N] [--out <file.png>] [--csv <file>] [--no-scale] [--dry-run] [--json]
        draws the potential on a plane as height above it (SIMION's potential-energy view)
          --plane        the plane; a cross-section or axisymmetric model defaults to its own (xy),
                         a volume to the plane through its middle normal to its thinnest side
          --offset-mm    how far along the plane's normal; by default the middle of the domain
                         (z = 0 for a 2-D model's own xy plane)
          --box-mm       the rectangle sampled, in the plane's own axis order (for xz: x0,z0,x1,z1)
          --samples      along the longer side (241), or NxM for the longer side and then the
                         shorter; by default the shorter gets square cells, and never fewer than 61
          --height       potential (volts, the default) or energy: q*phi for the model's ion, in eV
          --relief       the drawn height of the whole range as a fraction of the longer side (0.35)
          --at-us        the instant to draw a driven or sequenced field at
          --cycle-mean   the potential averaged over one drive cycle: for a sinusoidal drive, the DC;
                         refused for a field with no drive, which has no cycle to average
          --camera       the angles to look from, in degrees: a turn about the vertical and a tilt
                         (-90 is straight down); iso is -35,-32
          --ions         fly the model's ions and draw them running over the surface
          --color-ions   color them by mass-to-charge or by how each flight ended; black without it
          --no-scale     leave the vertical scale off the picture (it is also left off, and
                         reported absent, in --view top and where a small picture has no room)
          --csv          also write the sampled values, one row per node

        """;

    /// <summary>Draws a model's potential on a plane as a height field, to a PNG.</summary>
    /// <remarks>
    /// Every number carries its unit in the flag's name, as <c>probe</c> does; the height scale
    /// is in the PNG's text, in <c>--json</c>, and on the picture.
    /// </remarks>
    private static int Surface(CommandLine options)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.Write(SurfaceUsage);
            return (int)ExitCode.ValidationFailure;
        }

        foreach (var bare in new[] { "offset", "box", "at", "height-mm" })
        {
            if (options.Has(bare))
            {
                Refuse(options, bare, $"--{bare} has no unit; see the usage for the spelling with the unit in its name.");
                Console.Error.Write(SurfaceUsage);
                return (int)ExitCode.ValidationFailure;
            }
        }

        var invariant = CultureInfo.InvariantCulture;

        if (!TryNumberFlag(options, "offset-mm", "a number of millimeters", out var offset)
            || !TryNumberFlag(options, "relief", "a number", out var relief)
            || !TryNumberFlag(options, "height-mm-per-v", "a number of millimeters per volt", out var perVolt)
            || !TryNumberFlag(options, "height-mm-per-ev", "a number of millimeters per electronvolt", out var perEv)
            || !TryNumberFlag(options, "at-us", "a time in microseconds", out var at)
            || !TrySurfaceSamples(options, out var samples, out var deepSamples)
            || !TryWholeFlag(options, "mesh-lines", SurfaceCommand.DefaultMeshLines, SurfaceCommand.MinimumMeshLines, int.MaxValue, out var meshLines, "a whole number of mesh lines")
            || !TryPictureSize(options, "a surface picture", out var width, out var height)
            || !TryChoiceFlag(options, "height", SurfaceHeight.Spellings, out var heightGiven, exact: true)
            || !TryChoiceFlag(options, "color-ions", [FlightColors.Spelling(FlightColoring.MassToCharge), FlightColors.Spelling(FlightColoring.Fate)], out var colorIons, exact: true)
            || !TryChoiceFlag(options, "view", SurfaceCommand.Views.Keys, out var named, exact: true))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var heightKind = SurfaceHeight.Parse(heightGiven ?? SurfaceHeight.Spellings[0]);

        // Two ways of saying how tall, and the usage offers them as alternatives: with an
        // explicit scale the relief changed nothing and said nothing.
        if (relief is not null && (perVolt ?? perEv) is not null)
        {
            var scaleFlag = perVolt is not null ? "height-mm-per-v" : "height-mm-per-ev";

            Refuse(
                options,
                "relief",
                $"--relief and --{scaleFlag} both say how tall the surface is drawn, and only one can: with --{scaleFlag} the relief would be ignored.",
                $"give --relief, a fraction of the longer side, or --{scaleFlag}, an explicit scale - not both");
            return (int)ExitCode.ValidationFailure;
        }

        // The unit of an explicit scale must match what the height is, or it is the ambiguity
        // a unit in the flag's name exists to prevent.
        if ((perVolt is not null && heightKind == SurfaceHeight.Energy)
            || (perEv is not null && heightKind == SurfaceHeight.Potential))
        {
            Refuse(
                options,
                perVolt is not null ? "height-mm-per-v" : "height-mm-per-ev",
                "--height-mm-per-v goes with --height potential and --height-mm-per-ev with --height energy.");
            return (int)ExitCode.ValidationFailure;
        }

        IReadOnlyList<double>? box = null;

        if (colorIons is not null && !options.Has("ions"))
        {
            Refuse(options, "color-ions", "--color-ions says what the ions are colored by, and none are drawn: give --ions with it");
            return (int)ExitCode.ValidationFailure;
        }

        if (options.Value("box-mm") is { } boxText)
        {
            if (!TryNumbers(boxText, 4, out var numbers))
            {
                Refuse(options, "box-mm", $"--box-mm takes four numbers, a0,b0,a1,b1, in millimeters in the plane's own axis order (no spaces), and '{boxText}' is not that.");
                return (int)ExitCode.ValidationFailure;
            }

            box = numbers;
        }

        SurfaceCamera? camera = null;

        if (options.Value("camera") is { } spelled)
        {
            if (named is not null)
            {
                Refuse(options, "camera", "--camera and --view both say where to look from: give one", "leave --view out; a camera names its own angles");
                return (int)ExitCode.ValidationFailure;
            }

            if (!TryNumbers(spelled, 2, out var angles))
            {
                Refuse(options, "camera", $"a surface's camera is two numbers separated by a comma (no spaces), azimuth and elevation in degrees, and '{spelled}' is not that", "for example --camera -35,-32, which is the iso view");
                return (int)ExitCode.ValidationFailure;
            }

            if (!SurfaceCamera.TryFrom(angles, out var read, out var problem))
            {
                Refuse(options, "camera", problem!, "for example --camera -35,-32, which is the iso view");
                return (int)ExitCode.ValidationFailure;
            }

            camera = read;
        }

        var view = named ?? "iso";

        var request = new SurfaceRequest(
            options.Value("plane"),
            offset,
            box,
            samples,
            meshLines,
            heightKind,
            relief ?? SurfaceCommand.DefaultRelief,
            perVolt ?? perEv,
            at,
            options.Has("cycle-mean"),
            deepSamples);

        var modelPath = positional[0];
        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        // Every flag error the command raises is located at its flag already (FlagPath), as every
        // other verb's is: this verb alone used to translate pointers of its own.
        var outcome = SurfaceCommand.Execute(
            modelPath,
            new ProjectLayout(root),
            request,
            view,
            width,
            height,
            options.PathValue(PathOption.Out),
            options.Has("dry-run"),
            scale: !options.Has("no-scale"),
            csvPath: options.PathValue(PathOption.Csv),
            camera: camera,
            ions: options.Has("ions"),
            coloredBy: colorIons is null ? null : (FlightColoring)FlightColors.Spellings.ToList().IndexOf(colorIons));

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        Console.Out.WriteLine(outcome.Written ? $"wrote {outcome.Artifact}" : $"would write {outcome.Artifact}");

        if (outcome.Csv is { } csvWritten)
        {
            Console.Out.WriteLine(outcome.Written ? $"wrote {csvWritten}" : $"would write {csvWritten}");
        }

        Console.Out.WriteLine(string.Create(
            invariant,
            $"{outcome.Height} on the {outcome.Plane} plane at {outcome.OffsetMm:G6} mm: {outcome.AcrossAxis} {outcome.AcrossMm[0]:G6} to {outcome.AcrossMm[1]:G6} mm across, {outcome.DeepAxis} {outcome.DeepMm[0]:G6} to {outcome.DeepMm[1]:G6} mm deep, {outcome.Samples[0]} by {outcome.Samples[1]} samples ({outcome.StepsMm[0]:G4} by {outcome.StepsMm[1]:G4} mm)"));
        var when = outcome.CycleMean
            ? string.Create(invariant, $"; cycle mean over {outcome.CycleMeanWindowUs:G6} us")
            : outcome.InstantUs is { } t ? string.Create(invariant, $"; at t = {t:G6} us") : string.Empty;
        Console.Out.WriteLine(string.Create(
            invariant,
            $"height {outcome.HeightMmPerUnit:G4} mm per {outcome.Unit} ({outcome.UnitsPerMm:G4} {outcome.Unit} per drawn mm); values {outcome.Lowest:G6} to {outcome.Highest:G6} {outcome.Unit}{when}"));

        if (outcome.IonsDrawn is { } ions)
        {
            Console.Out.WriteLine(string.Create(
                invariant,
                $"{(ions == outcome.IonsFlown ? $"{ions}" : $"{ions} of {outcome.IonsFlown}")} ion{(outcome.IonsFlown == 1 ? string.Empty : "s")} drawn over it{(outcome.IonsOffPlaneMm is > 0.0 and { } off ? $", up to {off:G4} mm from the plane" : string.Empty)}"));

            if (outcome.IonColorsSaid() is { } colors)
            {
                Console.Out.WriteLine("ions colored " + colors);
            }
        }

        if (!outcome.ScaleDrawn && !options.Has("no-scale"))
        {
            Console.Out.WriteLine(
                "the scale is not on the picture: there is nothing to scale or it does not fit at this size; "
                + "the scale above is in the PNG's text");
        }

        foreach (var plateau in outcome.Plateaus)
        {
            Console.Out.WriteLine(string.Create(
                invariant, $"  plateau {plateau.Conductor}: {plateau.PotentialV:G6} V ({plateau.Samples} samples)"));
        }

        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>
    /// Draws a flight as a numbered sequence of vector frames (RND-7).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A render spec, never a bare model, and that is the requirement enforcing
    /// itself through the interface.</b> RND-7 says an animation "declares an explicit
    /// non-linear time mapping ... neither part is optional", so there is deliberately
    /// no <c>--rate</c> flag: the only way to ask for an animation is to have written
    /// down how it compresses time. A convenience flag would have made the hidden
    /// compression the easy case.
    /// </para>
    /// <para>
    /// <c>--fps</c> is offered because a frame rate is a property of the playback
    /// device rather than of the physics, and changing it changes no claim the
    /// animation makes.
    /// </para>
    /// </remarks>
    private static int Animation(CommandLine options)
    {
        var positional = options.Positional.Skip(1).ToList();

        if (positional.Count == 0)
        {
            Console.Error.WriteLine(
                "usage: einzel render animation <spec.json> [--out <dir>] [--format svg|pdf] "
                + "[--fps <n>] [--progress <seconds>]");
            Console.Error.WriteLine(
                "       [--fps N] [--width-mm W] [--project <dir>] [--dry-run] [--json]");
            Console.Error.WriteLine(
                "draws a flight as numbered vector frames on the spec's declared time mapping");
            Console.Error.WriteLine();
            Console.Error.WriteLine(
                "An animation needs a render spec, not a bare model: RND-7 requires the time "
                + "mapping to be declared, so there is no flag that supplies one.");

            return (int)ExitCode.ValidationFailure;
        }

        // Before the file is opened, as the section reads its own: a typo in a flag is the
        // caller's mistake whatever the file holds, and Parse threw it through to the handler
        // for defects in the engine, exit 6.
        if (!TryNumberFlag(options, "width-mm", "a width in millimeters", out var width)
            || !TryWholeFlag(options, "fps", 0, 1, 1000, out var fps, "a whole number of frames per second")
            || !TryChoiceFlag(options, "format", FormatNames, out var format)
            || !TryProgress(options, out var animationProgress))
        {
            return (int)ExitCode.ValidationFailure;
        }

        var given = Path.GetFullPath(positional[0]);

        if (!ReadsAsSpec(given))
        {
            Console.Error.WriteLine(
                $"{given} reads as a model, and an animation needs a render spec that declares "
                + "its time mapping.");

            Console.Error.WriteLine(
                "Write one with an \"animation\" block: {\"renderSpecVersion\": \"0.1\", \"model\": \"...\", \"animation\": "
                + "{\"framesPerSecond\": 30, \"phases\": [{\"until\": {\"value\": 10, "
                + "\"unit\": \"us\"}, \"rate\": {\"value\": 1, \"unit\": \"us/s\"}}]}}");

            return (int)ExitCode.ValidationFailure;
        }

        var (spec, modelPath) = RenderCommand.ReadSpec(given);

        spec = spec with
        {
            Format = FormatOf(format, spec.Format),
            WidthMm = width ?? spec.WidthMm,
            Caption = options.Value("caption") ?? spec.Caption,
            Animation = options.Has("fps") && spec.Animation is { } declared
                ? declared with { FramesPerSecond = fps }
                : spec.Animation,
        };

        var root = options.PathValue(PathOption.Project) ?? InferProjectRoot(modelPath);

        var outcome = RenderCommand.Animation(
            modelPath, new ProjectLayout(root), spec, options.PathValue(PathOption.Out), options.Has("dry-run"),
            animationProgress, given);

        if (options.Has("json"))
        {
            return Emit(outcome);
        }

        // The directory and a count, not three hundred lines of "wrote". A frame list
        // is what --json is for.
        var directory = Path.GetDirectoryName(outcome.Artifacts[0]);

        Console.Out.WriteLine(
            outcome.Written
                ? $"wrote {outcome.Frames} frames to {directory}"
                : $"would write {outcome.Frames} frames to {directory}");

        Console.Out.WriteLine(
            $"{outcome.PlaybackSeconds:F2} s of playback, "
            + $"{outcome.PageMm[0]:F0} by {outcome.PageMm[1]:F0} mm each");

        // GRD-2: onto stderr, so a warning is not lost in a pipe that keeps stdout.
        foreach (var warning in outcome.Warnings)
        {
            Console.Error.WriteLine($"[{warning.Severity}] {warning.Code}: {warning.Message}");
        }

        return (int)ExitCode.Success;
    }

    /// <summary>Whether a file is a render spec rather than a model.</summary>
    /// <remarks>
    /// By what it declares, not by where it sits: a spec carries
    /// <c>renderSpecVersion</c> and a model carries <c>schemaVersion</c>. Guessing
    /// from the folder would make <c>figures/</c> load-bearing, and a file moved is
    /// then a file broken.
    /// </remarks>
    private static bool ReadsAsSpec(string path)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && (document.RootElement.TryGetProperty("renderSpecVersion", out _)
                    || document.RootElement.TryGetProperty("kind", out _));
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }
}
