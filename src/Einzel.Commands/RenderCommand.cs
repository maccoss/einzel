using System.Globalization;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;
using Einzel.Project;
using Einzel.Render;

namespace Einzel.Commands;

/// <summary>What a render produced.</summary>
public sealed record RenderOutcome
{
    /// <summary>The model that was drawn, as an absolute path.</summary>
    public required string ModelPath { get; init; }

    /// <summary>Content hash of the model document.</summary>
    public required string ModelHash { get; init; }

    /// <summary>What kind of figure.</summary>
    public required string Kind { get; init; }

    /// <summary>The output format.</summary>
    public required string Format { get; init; }

    /// <summary>Frames an animation produced, or zero for a single figure.</summary>
    public int Frames { get; init; }

    /// <summary>How long the animation runs, in seconds of playback.</summary>
    public double PlaybackSeconds { get; init; }

    /// <summary>Files written, or that would be written under a dry run.</summary>
    public required IReadOnlyList<string> Artifacts { get; init; }

    /// <summary>Whether the files were actually written.</summary>
    public required bool Written { get; init; }

    /// <summary>Page size, width then height, in millimeters.</summary>
    public required IReadOnlyList<double> PageMm { get; init; }

    /// <summary>Paths drawn, by layer.</summary>
    public required IReadOnlyDictionary<string, int> Paths { get; init; }

    /// <summary>Text runs drawn.</summary>
    public required int TextRuns { get; init; }

    /// <summary>
    /// The geometric tolerance every decimated polyline respects, in millimeters.
    /// </summary>
    /// <remarks>
    /// Reported, per GRD-12: a rendering never looks more precise than its data,
    /// and a tolerance applied but not stated is the case that requirement exists
    /// for. It appears here, in the file's own metadata, and stamped on the page.
    /// </remarks>
    public required double DecimationToleranceMm { get; init; }

    /// <summary>Trajectory points kept after decimation.</summary>
    public required int TrajectoryPoints { get; init; }

    /// <summary>Trajectory points before decimation.</summary>
    public required int TrajectoryPointsSampled { get; init; }

    /// <summary>Warnings carried onto the figure, per GRD-2.</summary>
    public required IReadOnlyList<WarningJson> Warnings { get; init; }

    /// <summary>The codes of <see cref="Warnings"/>, for a caller that has its own words for them.</summary>
    /// <returns>One for each, in the same order.</returns>
    public IReadOnlyList<string> WarningCodes() => [.. Warnings.Select(w => w.Code)];
}

/// <summary>
/// Draws a model, headlessly, into a vector file.
/// </summary>
/// <remarks>
/// <para>
/// RND-1: rendering is an engine capability, not a shell feature. This command and
/// a future figure composer are peer consumers of <c>Einzel.Render</c>, which is
/// what stops figure composition from becoming something that exists only in a
/// window (AGT-2).
/// </para>
/// <para>
/// It also serves AGT-6 directly. A geometry error is obvious in a picture and
/// invisible in JSON: an electrode a millimeter from where it was meant to be
/// reads as a plausible number and an unmistakable drawing.
/// </para>
/// </remarks>
public static class RenderCommand
{
    /// <summary>The planes a section can be asked for by name.</summary>
    public static IReadOnlyList<string> Planes { get; } = ["xy", "xz", "yz"];

    /// <summary>A plane by its name, laid on the page the long way across.</summary>
    /// <remarks>
    /// The long way because a page is wider than it is tall and an instrument is longer than it is wide,
    /// along whichever axis its author ran it.
    /// </remarks>
    private static PlaneSpec Named(CompiledModel model, string plane, double offsetMm)
    {
        var axis = plane switch
        {
            "yz" => 0,
            "xz" => 1,
            "xy" => 2,
            _ => throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/plane",
                Constraint = $"a section is cut on one of {string.Join(", ", Planes)}, not '{plane}'",
                Suggestion = "name one of them, or give a render spec a plane of its own for any other",
            }),
        };

        if (axis != 2 && model.Fields.Any(f => f.Solve is { Symmetry: SolveSymmetry.Translational }) && model.Fields.All(f => f.Solve3D is null))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/plane",
                Constraint = $"this model is a cross-section in xy, the same at every z, so there is nothing to see on {plane}",
                Suggestion = "draw it on xy",
            });
        }

        var size = new double[3];

        foreach (var field in model.Fields)
        {
            if (field.Solve is { } flat)
            {
                var round = flat.Symmetry == SolveSymmetry.Cylindrical;

                size[0] = Math.Max(size[0], flat.MaxX - flat.MinX);
                size[1] = Math.Max(size[1], round ? 2.0 * flat.MaxY : flat.MaxY - flat.MinY);
                size[2] = Math.Max(size[2], round ? 2.0 * flat.MaxY : 0.0);
            }

            if (field.Solve3D is { } volume)
            {
                size[0] = Math.Max(size[0], volume.MaxX - volume.MinX);
                size[1] = Math.Max(size[1], volume.MaxY - volume.MinY);
                size[2] = Math.Max(size[2], volume.MaxZ - volume.MinZ);
            }
        }

        var others = Enumerable.Range(0, 3).Where(a => a != axis).ToArray();
        var across = size[others[1]] > size[others[0]] ? others[1] : others[0];

        double[] Unit(int along) => [along == 0 ? 1.0 : 0.0, along == 1 ? 1.0 : 0.0, along == 2 ? 1.0 : 0.0];

        return new PlaneSpec(Unit(axis), offsetMm, Unit(across));
    }

    /// <summary>Renders a section of a model to a file whose name says the format.</summary>
    /// <param name="modelPath">Path to the model file.</param>
    /// <param name="project">The project the output belongs to.</param>
    /// <param name="outputPath">Where to write: a PDF where the name ends in <c>.pdf</c>, and an SVG where it ends in <c>.svg</c>.</param>
    /// <param name="plane">One of <see cref="Planes"/> to cut on, or null for the model's own.</param>
    /// <param name="offsetMm">Where along its normal that plane is, in millimeters.</param>
    /// <returns>The outcome.</returns>
    /// <remarks>For the window, which asks for a file and knows nothing of what a drawing is made of.</remarks>
    public static RenderOutcome SectionTo(
        string modelPath, ProjectLayout project, string outputPath, string? plane = null, double offsetMm = 0.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var spec = new RenderSpec { Model = modelPath, Format = IsPdf(outputPath) ? FigureFormat.Pdf : FigureFormat.Svg };

        return Section(modelPath, project, spec, outputPath, plane: plane, offsetMm: offsetMm);
    }

    /// <summary>Whether a drawing's file name asks for a PDF.</summary>
    /// <param name="outputPath">The file name.</param>
    /// <returns>True where it ends in <c>.pdf</c>.</returns>
    public static bool IsPdf(string outputPath)
    {
        ArgumentNullException.ThrowIfNull(outputPath);

        return outputPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The format a drawing's file name asks for.</summary>
    /// <param name="outputPath">The file name, or null where none was given.</param>
    /// <returns>The format, or null where the name says none.</returns>
    public static FigureFormat? FormatNamed(string? outputPath) =>
        outputPath is null ? null
        : IsPdf(outputPath) ? FigureFormat.Pdf
        : outputPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? FigureFormat.Svg
        : null;

    /// <summary>Refuses a drawing in a file named as something else, which no program would open.</summary>
    /// <param name="path">Where it is to go.</param>
    /// <param name="format">What it is to be.</param>
    internal static void CheckNamed(string path, FigureFormat format)
    {
        if (FormatNamed(path) != format)
        {
            var extension = format == FigureFormat.Pdf ? ".pdf" : ".svg";

            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.IoRefused,
                Path = "/args/--out",
                Constraint = $"this writes a {extension} file, and {path} is not named as one",
                Suggestion = format == FigureFormat.Pdf ? "give a name ending in .pdf" : "give a name ending in .svg, or in .pdf for a PDF",
            });
        }
    }

    /// <summary>Renders a section of a model.</summary>
    /// <param name="modelPath">Path to the model file.</param>
    /// <param name="project">The project the output belongs to.</param>
    /// <param name="spec">What to draw.</param>
    /// <param name="outputPath">Where to write, or null to name it after the model.</param>
    /// <param name="dryRun">Report what would be written without writing it.</param>
    /// <param name="progress">
    /// How often the transport behind the figure should say where it has got to, and who
    /// to tell, or null for silence. A diffusive figure runs a transport to get its
    /// density, and for a sequenced model that is the whole run.
    /// </param>
    /// <returns>The outcome.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is null or blank.</exception>
    /// <param name="specPath">
    /// The render spec the command was handed, where it was handed one rather than the model: a
    /// file the command reads, which the figure may not be written over.
    /// </param>
    /// <param name="plane">
    /// One of <see cref="Planes"/> to cut on in place of the spec's plane, its longer side across the page; null
    /// for the spec's, or the model's own where that has none.
    /// </param>
    /// <param name="offsetMm">Where along its normal that plane is, in millimeters.</param>
    /// <exception cref="EinzelException">The model does not validate, or the destination is refused.</exception>
    public static RenderOutcome Section(
        string modelPath,
        ProjectLayout project,
        RenderSpec spec,
        string? outputPath = null,
        bool dryRun = false,
        RunProgress? progress = null,
        string? specPath = null,
        string? plane = null,
        double offsetMm = 0.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(spec);

        // The instant the figure is drawn at, however it arrived - the --at-us flag or the
        // spec's own atSeconds - under the rule probe and the surface apply: a run's clock
        // starts at zero. Whether it can be placed in the drive's cycle is asked once the field
        // is built (SectionRenderer).
        if (spec.InstantFromFlag)
        {
            ProbeCommand.CheckInstant(spec.AtSeconds * 1e6);
        }
        else if (!double.IsFinite(spec.AtSeconds) || spec.AtSeconds < 0.0)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/atSeconds",
                Constraint = "the render spec's atSeconds must be a finite, non-negative number of seconds; a run's clock starts at 0",
                Observed = new ObservedValue(spec.AtSeconds, "s"),
                Suggestion = "set atSeconds in the render spec to 0 or a later instant, in seconds",
            });
        }

        var absolute = Path.GetFullPath(modelPath);
        var spec0 = specPath is null ? null : Path.GetFullPath(specPath);
        var extension = spec.Format == FigureFormat.Pdf ? ".pdf" : ".svg";

        var path = outputPath is { } named
            ? Path.GetFullPath(named)
            : Path.Combine(
                project.Figures, Path.GetFileNameWithoutExtension(absolute) + ".section" + extension);
        var outFlag = outputPath is null ? null : "out";

        // Before anything is solved or drawn: a destination that is a directory, or one of the
        // files this reads - the model, or the spec that named it - is known at once. The guard
        // covered only the model, so `render section fig.json --out fig.json` drew the figure and
        // wrote it over its own spec.
        ArtifactFiles.CheckAll([(outFlag, path)], absolute, spec0);

        if (outputPath is not null)
        {
            CheckNamed(path, spec.Format);
        }

        var text = File.ReadAllText(absolute);
        var model = ModelFile.Compiled(absolute, text);

        if (plane is not null)
        {
            spec = spec with { Plane = Named(model, plane, offsetMm) };
        }

        var hash = ModelHash.Of(text);

        // One field for the transport behind a density and for the drawing, solved when first
        // asked for; the probe round it knows what the electrodes hold.
        var handed = new Lazy<FieldProbe>(() => FieldProbe.Assemble(model, absolute, text));

        // PRJ-3 in a figure: enough to regenerate it, and enough to notice when it
        // has stopped matching the model beside it.
        var provenance = new List<string>
        {
            $"einzel {EngineBuild.Version}, solver behavior {EngineBuild.SolverBehaviorVersion}",
            $"model {Path.GetFileName(absolute)} hash {hash}",
        };

        // A diffusive model has no trajectory to draw, and RND-8 forbids inventing
        // one. What it has instead is a density, so the transport is run and the
        // result handed to the renderer - the same trade the trajectory path already
        // makes, where the ion is flown to draw its path.
        //
        // Failure here is not fatal to the figure. A model whose transport refuses -
        // a regime violation, a missing mobility - still has geometry and a field
        // worth drawing, and the figure says which of the two it got.
        //
        // It did not, until now: the catch below discarded the exception, so a
        // refused run and a figure that never asked for a density produced the same
        // output and the same words. That is the fifth thing in this branch to
        // swallow evidence about why a result is missing, and the comment above
        // promised the opposite. The reason goes into the provenance block, which is
        // stamped on the page (GRD-12) and returned in --json.
        List<Transport.Diffusion.DensityField>? densities = null;

        // What the run behind the density had to say, which taints the picture as it would the number (GRD-2).
        List<ValidityWarning> runWarnings = [];

        // Not gated on spec.Trajectory. That toggle means "fly the ion and draw its
        // path", and a diffusive model has no path to draw by definition - so
        // conflating the two made --no-trajectory silently suppress the one output
        // such a model has. Two independent things, asked about independently.
        // Asked of the set of modes the run USES, not of the mode the model declares.
        // A model declaring `trajectory` with a diffusive phase has a density and was
        // drawing none; a model declaring `diffusion` whose sequence never leaves it was
        // being drawn by the wholly diffusive solver, which reads the field once and never
        // looks at the timeline. `einzel run`'s fork was corrected the same way, and this
        // is the second path it had to be corrected in.
        if (spec.DensityContours > 0 && model.Modes.Contains("diffusion"))
        {
            try
            {
                // Its own warnings reach the figure with the plan, so the run is handed none to repeat.
                var built = handed.Value.Field;

                // A mixture is stepped by its own path, and asking the single-species one
                // for it does not fail - it runs the FIRST population's mass against a
                // mobility derived from the gas cross section and draws a packet that is none
                // of the declared ones. Found by rendering a four-population model and getting
                // one blob: the recurring shape here is a capability wired into one path and
                // not the other, producing output that looks correct.
                // ONE OBSERVER FOR WHICHEVER TRANSPORT RUNS. Built before the fork rather
                // than inside each arm, because a capability wired into some of the arms and
                // not the others is the defect this whole branch was just corrected for.
                var watcher = Watch(progress);

                // A mixture with no timeline. One with a timeline is run through it, below.
                if (model.IsMixture && !model.NeedsSequencedTransport)
                {
                    var mixture = DiffusionRun.ExecuteMixture(
                        model, built, [], progress: watcher,
                        snapshotSeconds: spec.AtSeconds > 0.0 ? [spec.AtSeconds] : null);

                    runWarnings.AddRange(mixture.Warnings);

                    var asked = mixture.Result.Snapshots.Count > 0 ? mixture.Result.Snapshots[0] : null;

                    densities = asked is not null
                        ? [.. asked.Densities]
                        : [.. mixture.Result.Species.Select(member => member.Density)];

                    provenance.Add(
                        $"{mixture.Result.Species.Count} ion populations, contoured on one ladder: "
                        + string.Join(", ", mixture.Result.Species.Select(member => member.Name)));

                    if (asked is not null)
                    {
                        provenance.Add(
                            $"density at t = {asked.AtSeconds * 1e6:G6} us, "
                            + $"asked for {spec.AtSeconds * 1e6:G6} us");
                    }
                    else if (spec.AtSeconds > 0.0)
                    {
                        provenance.Add(
                            $"the run ended before t = {spec.AtSeconds * 1e6:G6} us, so the densities "
                            + "drawn are the ones it finished with");
                    }
                }
                else if (model.NeedsSequencedTransport)
                {
                    // A model with a timeline is run THROUGH its timeline. Drawing it with
                    // the wholly diffusive solver gave a figure of an instrument nobody
                    // described - the exit potential never ramped, so a packet released by
                    // the ramp was drawn still parked, with nothing anywhere saying the
                    // sequence had been skipped.
                    var sequenced = SequencedRun.Execute(
                        model,
                        built,
                        DeclaredFlight.GasFor(model),
                        watcher,
                        snapshotSeconds: spec.AtSeconds > 0.0 ? [spec.AtSeconds] : null);

                    var shot = sequenced.Snapshots.Count > 0 ? sequenced.Snapshots[0] : null;

                    // A mixture's populations are contoured apart where the run's end is drawn;
                    // at an asked instant the density recorded is their sum.
                    densities = shot is null && sequenced.Species.Count > 0
                        ? [.. sequenced.Species.Select(member => member.FinalDensity)]
                        : [shot?.Density ?? sequenced.FinalDensity
                        ?? throw new EinzelException(new EinzelError
                        {
                            Code = ErrorCodes.SchemaInvalid,
                            Path = "/sequence",
                            Constraint = "this sequence ends in the trajectory description, so "
                                + "there is no density to contour",
                            Suggestion = "ask for an instant inside a diffusive phase with "
                                + "--at-us, or render a model whose last phase is diffusive",
                        })];

                    provenance.Add(
                        $"sequenced run, {sequenced.Phases.Count} phases, "
                        + $"{sequenced.Conversions} transport-mode conversion(s)");

                    if (shot is not null)
                    {
                        provenance.Add(
                            $"density at t = {shot.AtSeconds * 1e6:G6} us, "
                            + $"asked for {spec.AtSeconds * 1e6:G6} us");
                    }
                    else if (spec.AtSeconds > 0.0)
                    {
                        provenance.Add(
                            $"no diffusive phase contains t = {spec.AtSeconds * 1e6:G6} us, so "
                            + "the density drawn is the one the run finished with");
                    }

                    runWarnings.AddRange(sequenced.Warnings);

                    if (shot is not null && DiffusionRun.DrawnSummed(model) is { } together)
                    {
                        runWarnings.Add(together);
                    }
                }
                else
                {
                    // At the declared instant when there is one, and at the end otherwise.
                    // A run reports the density it ENDED with, which for a model whose ions
                    // have all arrived is an empty box - correctly, and uselessly, because
                    // the picture worth having is the packet in flight. Until snapshots
                    // existed the only way to get one was to shorten maximumFlightTime,
                    // which throws away everything after the moment being looked at.
                    var outcome = spec.AtSeconds > 0.0
                        ? DiffusionRun.Execute(
                            model,
                            built,
                            [],
                            snapshotSeconds: [spec.AtSeconds],
                            progress: watcher)
                        : DiffusionRun.Execute(
                            model, built, [], progress: watcher);

                    runWarnings.AddRange(outcome.Warnings);

                    if (spec.AtSeconds > 0.0 && outcome.Result.Snapshots.Count == 0)
                    {
                        provenance.Add(
                            $"the run ended before t = {spec.AtSeconds * 1e6:G6} us, so the density "
                            + "drawn is the one it finished with");
                    }

                    densities =
                    [
                        outcome.Result.Snapshots.Count > 0
                            ? outcome.Result.Snapshots[0].Density
                            : outcome.Result.Density,
                    ];

                    if (outcome.Result.Snapshots.Count > 0)
                    {
                        provenance.Add(
                            $"density at t = {outcome.Result.Snapshots[0].AtSeconds * 1e6:G6} us, "
                            + $"asked for {spec.AtSeconds * 1e6:G6} us");
                    }
                }
            }
            catch (EinzelException refused)
            {
                densities = null;

                provenance.Add(
                    "no density drawn: the transport refused - "
                    + refused.Error.Constraint);
            }

        }

        var renderGas = DeclaredFlight.GasFor(model);

        var figure = SectionRenderer.Render(
            model, spec, provenance, densities, Plan(handed.Value),
            gas: renderGas,
            transportWarnings: Said(DeclaredFlight.RegimeWarnings(model, renderGas, () => handed.Value.Field), runWarnings));

        if (!dryRun)
        {
            ArtifactFiles.Write(
                outFlag,
                path,
                spec.Format == FigureFormat.Pdf ? PdfWriter.Write(figure.Scene) : ArtifactFiles.Utf8(SvgWriter.Write(figure.Scene)),
                absolute,
                spec0);
        }

        var byLayer = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach (var drawn in figure.Scene.Paths)
        {
            byLayer[drawn.Layer] = byLayer.GetValueOrDefault(drawn.Layer) + 1;
        }

        return new RenderOutcome
        {
            ModelPath = absolute,
            ModelHash = hash,
            Kind = "section",
            Format = spec.Format == FigureFormat.Pdf ? "pdf" : "svg",
            Artifacts = [path],
            Written = !dryRun,
            PageMm = [figure.Scene.WidthMm, figure.Scene.HeightMm],
            Paths = byLayer,
            TextRuns = figure.Scene.Texts.Count,
            DecimationToleranceMm = figure.DecimationToleranceMm,
            TrajectoryPoints = figure.TrajectoryPoints,
            TrajectoryPointsSampled = figure.TrajectoryPointsBeforeDecimation,
            Warnings = [.. figure.Warnings.Select(w => new WarningJson
            {
                Code = w.Code,
                Message = w.Message,
                Severity = w.Severity.ToString(),
                Suppressible = w.IsSuppressible,
            })],
        };
    }

    /// <summary>Draws a flight as a sequence of vector frames (RND-7).</summary>
    /// <param name="modelPath">The model to animate.</param>
    /// <param name="project">Where figures go.</param>
    /// <param name="spec">What to draw, carrying the declared time mapping.</param>
    /// <param name="outputDirectory">Where to write the frames, or null for the default.</param>
    /// <param name="dryRun">Report what would happen and write nothing (CLI-4).</param>
    /// <returns>What was drawn.</returns>
    /// <exception cref="ArgumentException">The model path is blank.</exception>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="EinzelException">
    /// The model does not validate, the spec declares no time mapping, or the transport
    /// mode produces no trajectories.
    /// </exception>
    /// <remarks>
    /// <para>
    /// A numbered sequence and a manifest, not a video. Nothing here rasterizes and
    /// LIC-1 keeps ffmpeg out of the default build, so assembling the frames is an
    /// out-of-process step with a tool the user supplies - its absence degrades a
    /// feature rather than blocking the platform.
    /// </para>
    /// <para>
    /// The manifest is written because the mapping is the thing a reader has to be able
    /// to check. Every frame carries its rate on the page, and <c>frames.json</c>
    /// carries the whole schedule - which instant each frame shows and at what rate -
    /// so the compression can be audited rather than taken on trust.
    /// </para>
    /// </remarks>
    /// <param name="progress">
    /// How often the transport behind the frames should say where it has got to, and who
    /// to tell, or null for silence. For a sequenced model this is the whole run, so it is
    /// the difference between a film and hours with nothing on the diagnostic stream.
    /// </param>
    /// <param name="specPath">The render spec the command read, which no frame and no manifest may be written over.</param>
    public static RenderOutcome Animation(
        string modelPath,
        ProjectLayout project,
        RenderSpec spec,
        string? outputDirectory = null,
        bool dryRun = false,
        RunProgress? progress = null,
        string? specPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(spec);

        if (spec.Animation is null)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/animation",
                Constraint = "this render spec declares no time mapping, and an animation "
                    + "cannot be drawn without one",
                Suggestion = "add an \"animation\" block with \"framesPerSecond\" and a list of "
                    + "\"phases\", each naming the simulated time it runs to and the rate it "
                    + "plays at. RND-7 makes this explicit rather than defaulted because six "
                    + "orders of magnitude of timescale cannot be shown honestly at one rate and "
                    + "a viewer cannot detect the compression",
            });
        }

        var absolute = Path.GetFullPath(modelPath);
        var spec0 = specPath is null ? null : Path.GetFullPath(specPath);
        var extension = spec.Format == FigureFormat.Pdf ? ".pdf" : ".svg";
        var name = Path.GetFileNameWithoutExtension(absolute);

        var directory = outputDirectory is { } named
            ? Path.GetFullPath(named)
            : Path.Combine(project.Figures, name + ".animation");
        var outFlag = outputDirectory is null ? null : "out";

        // Before the run behind the frames, which for a sequenced model is the whole run: a
        // folder that is a file, or one holding the spec or the model under a name a frame or the
        // manifest would take, is known at once. `--out figures` beside figures/frames.json wrote
        // the manifest over the spec it was drawn from.
        ArtifactFiles.CheckFrames(outFlag, directory, extension, absolute, spec0);

        var text = File.ReadAllText(absolute);
        var model = ModelFile.Compiled(absolute, text);

        var hash = ModelHash.Of(text);
        var handed = new Lazy<FieldProbe>(() => FieldProbe.Assemble(model, absolute, text));
        var animation = spec.Animation.Compile();

        var provenance = new List<string>
        {
            $"einzel {EngineBuild.Version}, solver behavior {EngineBuild.SolverBehaviorVersion}",
            $"model {Path.GetFileName(absolute)} hash {hash}",
            $"animation {animation.FramesPerSecond} fps over "
                + $"{TimeMapping.PlaybackSeconds(animation):G4} s of playback",
        };

        // A diffusive model has no trajectory and RND-8 forbids inventing one, so what
        // moves between its frames is the density. Running the transport is the command
        // layer's job - the renderer is handed the result, exactly as the section path
        // already does it - so the frames' instants become the run's snapshot list and
        // one run supplies the whole animation.
        IReadOnlyList<Transport.Diffusion.DensityField>? densities = null;
        List<ValidityWarning> runWarnings = [];

        if (model.Modes.Contains("diffusion"))
        {
            var instants = TimeMapping.Frames(animation)
                .Select(f => f.SimulatedSeconds)
                .ToList();

            var built = handed.Value.Field;

            // Through the timeline where there is one. A film of a parking packet being
            // released is the whole reason to animate this device, and the ramp that
            // releases it lives in the sequence - so running the model's declared mode
            // over its whole flight produced 126 frames of a packet sitting still, in 25
            // seconds where the run it was filming takes thirteen minutes.
            //
            // Which is why this is watched: correcting it made the render cost what the run
            // costs, because it IS the run. The 8 ms elution is twenty minutes and the
            // 128 ms ramp is most of a working day.
            var watcher = Watch(progress);

            IReadOnlyList<Transport.Diffusion.DensitySnapshot> frameDensities;

            if (model.NeedsSequencedTransport)
            {
                var sequenced = SequencedRun.Execute(
                    model,
                    built,
                    DeclaredFlight.GasFor(model),
                    watcher,
                    snapshotSeconds: instants);

                frameDensities = sequenced.Snapshots;
                runWarnings.AddRange(sequenced.Warnings);
            }
            else
            {
                var stepped = DiffusionRun.ForDrawing(model, built, instants, watcher);

                frameDensities = stepped.Snapshots;
                runWarnings.AddRange(stepped.Warnings);
            }

            if (DiffusionRun.DrawnSummed(model) is { } together)
            {
                runWarnings.Add(together);
            }

            if (frameDensities.Count < instants.Count)
            {
                throw new EinzelException(new EinzelError
                {
                    Code = ErrorCodes.SchemaInvalid,
                    Path = "/animation/phases",
                    Constraint = $"the mapping runs to {instants[^1] * 1e6:G6} us and "
                        + $"{instants.Count - frameDensities.Count} of its {instants.Count} "
                        + "frames have no density behind them",
                    Suggestion = "shorten the last phase, raise "
                        + "'transport.maximumFlightTime', or - for a sequenced model - keep "
                        + "the mapping inside the diffusive phases, since a trajectory phase "
                        + "has no density to draw. Repeating the last density for the frames "
                        + "past the end would show a packet sitting still rather than a run "
                        + "that finished",
                });
            }

            densities = [.. frameDensities.Select(x => x.Density)];

            provenance.Add(
                $"density recorded at {densities.Count} instants"
                + (model.NeedsSequencedTransport
                    ? ", through the model's own sequence"
                    : string.Empty));
        }

        var animationGas = DeclaredFlight.GasFor(model);

        var frames = AnimationRenderer.Render(
            model, spec, animation, provenance, densities,
            gas: animationGas,
            built: () => Plan(handed.Value),
            transportWarnings: Said(DeclaredFlight.RegimeWarnings(model, animationGas, () => handed.Value.Field), runWarnings));

        var artifacts = new List<string>(frames.Count + 1);

        foreach (var frame in frames)
        {
            artifacts.Add(Path.Combine(
                directory,
                $"frame-{frame.Frame.Index.ToString("D5", CultureInfo.InvariantCulture)}{extension}"));
        }

        var manifest = Path.Combine(directory, "frames.json");

        artifacts.Add(manifest);

        if (!dryRun)
        {
            // Every frame and the manifest together, or none of them: written one at a time, a
            // failure at frame 37 left a film of 36 new frames and the old rest, and a manifest
            // describing neither. Each frame is made and streamed to its staging file in turn, the
            // manifest last, so the film is never held in memory whole; the commit renames.
            var manifestBytes = ArtifactFiles.Utf8(CommandJson.Write(new AnimationManifest
            {
                Model = Path.GetFileName(absolute),
                ModelHash = hash,
                FramesPerSecond = animation.FramesPerSecond,
                PlaybackSeconds = TimeMapping.PlaybackSeconds(animation),
                Format = spec.Format == FigureFormat.Pdf ? "pdf" : "svg",
                Frames =
                [
                    .. frames.Select(f => new AnimationFrameJson
                    {
                        Index = f.Frame.Index,
                        File = Path.GetFileName(artifacts[f.Frame.Index]),
                        PlaybackSeconds = f.Frame.PlaybackSeconds,
                        SimulatedSeconds = f.Frame.SimulatedSeconds,
                        RateSiPerPlaybackSecond = f.Frame.RateSiPerPlaybackSecond,
                        Phase = f.Frame.PhaseLabel,
                    }),
                ],
            }));

            ArtifactFiles.WriteAll(
                [.. artifacts.Select(a => (outFlag, a))],
                (index, stream) =>
                {
                    if (index == frames.Count)
                    {
                        stream.Write(manifestBytes);
                    }
                    else if (spec.Format == FigureFormat.Pdf)
                    {
                        stream.Write(PdfWriter.Write(frames[index].Figure.Scene));
                    }
                    else
                    {
                        stream.Write(ArtifactFiles.Utf8(SvgWriter.Write(frames[index].Figure.Scene)));
                    }
                },
                absolute,
                spec0);
        }

        var byLayer = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach (var drawn in frames[^1].Figure.Scene.Paths)
        {
            byLayer[drawn.Layer] = byLayer.GetValueOrDefault(drawn.Layer) + 1;
        }

        return new RenderOutcome
        {
            ModelPath = absolute,
            ModelHash = hash,
            Kind = "animation",
            Format = spec.Format == FigureFormat.Pdf ? "pdf" : "svg",
            Artifacts = artifacts,
            Written = !dryRun,
            Frames = frames.Count,
            PlaybackSeconds = TimeMapping.PlaybackSeconds(animation),
            PageMm = [frames[^1].Figure.Scene.WidthMm, frames[^1].Figure.Scene.HeightMm],
            Paths = byLayer,
            TextRuns = frames[^1].Figure.Scene.Texts.Count,
            DecimationToleranceMm = frames[^1].Figure.DecimationToleranceMm,
            TrajectoryPoints = frames[^1].Figure.TrajectoryPoints,
            TrajectoryPointsSampled = frames[^1].Figure.TrajectoryPointsBeforeDecimation,
            Warnings = [.. frames[^1].Figure.Warnings.Select(w => new WarningJson
            {
                Code = w.Code,
                Message = w.Message,
                Severity = w.Severity.ToString(),
                Suppressible = w.IsSuppressible,
            })],
        };
    }

    /// <summary>What the regime and the run behind a figure say, each thing once.</summary>
    private static IReadOnlyList<ValidityWarning> Said(
        IReadOnlyList<ValidityWarning> regime, IReadOnlyList<ValidityWarning> run) =>
        [.. regime.Concat(run).DistinctBy(warning => (warning.Code, warning.Message))];

    /// <summary>Reads a render spec from a file.</summary>
    /// <param name="specPath">Path to the spec.</param>
    /// <returns>The spec, and the model path it names, relative to the spec's folder.</returns>
    /// <exception cref="ArgumentException"><paramref name="specPath"/> is null or blank.</exception>
    /// <exception cref="EinzelException">The spec does not name a model.</exception>
    /// <remarks>
    /// RND-2: the spec is text, lives beside the model, and is versioned with it, so
    /// the figure in a paper is regenerable from the repository rather than being a
    /// file someone once exported.
    /// </remarks>
    public static (RenderSpec Spec, string ModelPath) ReadSpec(string specPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(specPath);

        var absolute = Path.GetFullPath(specPath);

        RenderSpec? spec;

        try
        {
            spec = CommandJson.Read<RenderSpec>(File.ReadAllText(absolute));
        }
        catch (System.Text.Json.JsonException malformed)
        {
            // AGT-3: a spec a person or an agent wrote wrongly is a validation
            // failure with a path and a correction, not an engine defect with a
            // stack trace. Reaching the catch-all in the CLI would have told the
            // reader to file a bug report about their own typo.
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = malformed.Path ?? "/",
                Constraint = malformed.Message,
                Suggestion = "'kind' is one of: section. 'format' is one of: svg, pdf. Every other "
                    + "field is a number, a string, or a boolean",
            });
        }

        if (spec is null)
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/",
                Constraint = "this file is not a render spec",
                Suggestion = "a render spec is a JSON object with at least a 'model' field naming "
                    + "the model to draw",
            });
        }

        if (string.IsNullOrWhiteSpace(spec.Model))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = "/model",
                Constraint = "a render spec must name the model it draws",
                Suggestion = "set 'model' to the model's path, relative to this spec's own folder",
            });
        }

        var folder = Path.GetDirectoryName(absolute) ?? ".";

        return (spec, Path.GetFullPath(Path.Combine(folder, spec.Model)));
    }

    /// <summary>The observer a render's transport reports to, or null for silence.</summary>
    /// <param name="progress">How often to report and who to tell, or null for none.</param>
    /// <returns>An observer, or null where nothing is to be reported.</returns>
    /// <remarks>
    /// <para>
    /// <b>Announcing, and writing nothing.</b> A render stores no result, so a checkpoint
    /// beside one would state in its own words that an answer will appear next to it when
    /// the run finishes - which for a render never happens - and <c>einzel report</c> reads
    /// exactly those files, so a finished render would be reported as an interrupted run.
    /// </para>
    /// <para>
    /// The rate projection, the phase accounting and the wall clock are the checkpoint
    /// writer's own rather than a second set. Two implementations of "how long has this
    /// got left" is how two surfaces come to disagree about it.
    /// </para>
    /// </remarks>
    private static RunCheckpointWriter? Watch(RunProgress? progress)
        => progress is { IntervalSeconds: > 0.0 }
            ? RunCheckpointWriter.Announcing(progress)
            : null;

    /// <summary>What the renderer is handed with a field already built.</summary>
    private static SectionRenderer.FramePlan Plan(FieldProbe probe) => new()
    {
        Field = probe.Field,
        FieldWarnings = probe.Warnings,
        Reading = probe.HeldToApplied,
    };
}
