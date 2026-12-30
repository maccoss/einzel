using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Io;
using Einzel.Project;

namespace Einzel.Commands;

/// <summary>A GRD-1 envelope, in the shape a consumer of this command sees.</summary>
/// <param name="Value">The magnitude, expressed in <paramref name="Unit"/>.</param>
/// <param name="Unit">The unit it is expressed in.</param>
/// <param name="Lower">The bottom of the interval, in the same unit.</param>
/// <param name="Upper">The top of it.</param>
/// <param name="ConfidenceLevel">What fraction the interval is meant to contain.</param>
/// <param name="Evidence">What stands behind the value, by kind.</param>
/// <param name="Warnings">What is active on it (GRD-2).</param>
/// <remarks>
/// <b>A command-layer shape rather than the wire one, and the invariant test is why.</b>
/// The first version handed callers <c>Einzel.Io.MeasuredJson</c> directly, which is what
/// the CLI serializes - convenient, and it made the shell acquire a reference to
/// <c>Einzel.Io</c> merely by reading a property off it. UI-1 gives the shell no file
/// format knowledge, so a command's return type is part of that boundary: exposing a lower
/// assembly's type on a public surface pulls every consumer's reference along with it,
/// silently and without anybody writing a using directive.
/// </remarks>
public sealed record FigureEnvelope(
    double Value,
    string Unit,
    double Lower,
    double Upper,
    double ConfidenceLevel,
    string Evidence,
    IReadOnlyList<ValidityWarning> Warnings)
{
    /// <summary>Where the interval comes from, in a phrase a reader can use: what was flown, or what was compared.</summary>
    public string Basis { get; init; } = string.Empty;
}

/// <summary>One figure a run produced, or the reason it did not.</summary>
/// <param name="Name">Its name in the figure-of-merit registry.</param>
/// <param name="Class">Which of §12's families it belongs to.</param>
/// <param name="Description">What it measures.</param>
/// <param name="Measured">
/// The GRD-1 envelope: value, unit, uncertainty, evidence and warnings. Absent where the
/// run did not produce this figure.
/// </param>
/// <param name="Absent">Why it is not here, when it is not.</param>
/// <remarks>
/// <b>Absent with a reason, never zero.</b> A resolving power a run could not compute
/// because two ions arrived is a different statement from a resolving power of zero, and
/// a reader cannot tell them apart if both print as a number. This project has had that
/// exact failure four times through non-finite doubles reaching a serializer; the rule it
/// reached is that an undefined measurement is missing rather than nought.
/// </remarks>
public sealed record ReportedFigure(
    string Name,
    string Class,
    string Description,
    FigureEnvelope? Measured,
    string? Absent);

/// <summary>The figures of one §12 class.</summary>
/// <param name="Class">The class, as §12 names it.</param>
/// <param name="What">What a figure of this class is <em>of</em>.</param>
/// <param name="Figures">Its figures, in registry order.</param>
public sealed record FigureClass(
    string Class,
    string What,
    IReadOnlyList<ReportedFigure> Figures);

/// <summary>What a run produced, sorted the way §12 sorts it.</summary>
/// <param name="ModelPath">The model, as an absolute path.</param>
/// <param name="Classes">
/// The figures, grouped. Empty where the model flies several kinds of ion, whose figures are under <see cref="Ions"/>.
/// </param>
/// <param name="Preview">Whether this is the preview tier, and so tainted (GRD-5).</param>
/// <param name="Warnings">What applies to the run as a whole (GRD-2).</param>
public sealed record ResultsOutcome(
    string ModelPath,
    IReadOnlyList<FigureClass> Classes,
    bool Preview,
    IReadOnlyList<ValidityWarning> Warnings)
{
    /// <summary>
    /// The figures of each kind of ion, in the order the model declares them; empty where it has one. None is the
    /// model's: a flight time and a transmission are of an ion.
    /// </summary>
    public IReadOnlyList<IonFigures> Ions { get; init; } = [];

    /// <summary>
    /// What was recorded at each plane the model records its ions at; empty where it has none, for a preview, which
    /// records nothing, and where there are several kinds of ion, each of which has its own.
    /// </summary>
    public IReadOnlyList<PlaneRecordJson> Recorded { get; init; } = [];
}

/// <summary>What a run produced for one kind of ion of several.</summary>
/// <param name="Name">What the model calls it.</param>
/// <param name="MassToChargeDa">Its m/z, in daltons per charge.</param>
/// <param name="Classes">Its figures, grouped.</param>
public sealed record IonFigures(string Name, double MassToChargeDa, IReadOnlyList<FigureClass> Classes)
{
    /// <summary>What was recorded of this ion at each plane; empty where the model has none.</summary>
    public IReadOnlyList<PlaneRecordJson> Recorded { get; init; } = [];
}

/// <summary>
/// A results request that was asked to stop, and did, before it had every figure.
/// </summary>
/// <remarks>
/// <para>
/// <b>An <see cref="OperationCanceledException"/>, with the one thing a caller cannot work
/// out for itself.</b> A full results request is two pieces of work: the run, which stores a
/// manifest and a result as <c>einzel run</c> does, and then the figures of merit measured
/// after it, which are stored nowhere. A stop heard during the first leaves nothing new on
/// disk; a stop heard during the second leaves a run that finished and is whole. Both are
/// "stopped", and a window that said only that would either hide a result that is now in the
/// project or imply one that is not.
/// </para>
/// <para>
/// <b>Never a partial pair.</b> The run writes its manifest and result together as its last
/// act, and it is asked whether to go on only at the points where it reports - all of which
/// come before that write. So what stands after a stop is either what stood before, or one
/// finished run.
/// </para>
/// </remarks>
public sealed class ResultsStoppedException : OperationCanceledException
{
    /// <summary>Creates the exception a stopped results request ends in.</summary>
    /// <param name="runStored">Whether the run had already finished and stored its result.</param>
    /// <param name="stopping">The token whose cancellation was heard.</param>
    public ResultsStoppedException(bool runStored, CancellationToken stopping)
        : base(
            runStored
                ? "stopped between figures of merit; the run itself had finished and its "
                    + "manifest and result are stored"
                : "stopped before the run finished; nothing was stored",
            stopping)
    {
        RunStored = runStored;
    }

    /// <summary>
    /// Whether the run had finished and stored its manifest and result before the stop was
    /// heard. False for a preview, which stores nothing.
    /// </summary>
    public bool RunStored { get; }
}

/// <summary>
/// A run's figures of merit, grouped by §12's accuracy class.
/// </summary>
/// <remarks>
/// <para>
/// <b>§16 asks for results by accuracy class, with uncertainty and warnings alongside the
/// value and never behind a disclosure control.</b> The second half of that is a layout
/// rule and belongs to whatever draws it; the first half is a question about what a figure
/// <em>is</em>, which is §12's taxonomy and belongs here. A window that decided for itself
/// which figures were Class S would be growing its own copy of §12.
/// </para>
/// <para>
/// <b>What this adds over reading a run.</b> A run reports what it happened to compute; a
/// reader wants to know what the model can be judged by, which includes the figures that
/// are <em>not</em> there and why. A trap has no flight time and a beam has no confinement
/// fraction, and both of those are statements about the instrument rather than gaps in the
/// output.
/// </para>
/// </remarks>
public static class ResultsCommand
{
    /// <summary>Runs a model and reports its figures by class.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="preview">
    /// Whether to use the preview tier (AGT-5), which is cheaper, writes nothing, and is
    /// permanently marked (GRD-5).
    /// </param>
    /// <param name="timestampUtc">When the run happened, for its manifest.</param>
    /// <param name="progress">
    /// Told what a full run is doing as it does it - that it is solving, then stepping, then
    /// which figure of merit is being measured - or null. Not used by a preview, which is
    /// quick by definition.
    /// </param>
    /// <param name="stopping">
    /// Watched for a request to give up. See the remarks for where it is heard.
    /// </param>
    /// <returns>The figures, grouped.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is blank.</exception>
    /// <exception cref="EinzelException">The model does not validate, or cannot run.</exception>
    /// <exception cref="ResultsStoppedException">
    /// <paramref name="stopping"/> was canceled and heard before every figure was in.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>A full run writes a manifest and a result, which is correct rather than a side
    /// effect to apologize for.</b> Amendment 25 requires every shell action to be
    /// expressible as a CLI invocation, and the invocation here is <c>einzel run</c> -
    /// which writes both. A view that computed the same numbers without leaving the
    /// record behind would be a capability the command line does not have.
    /// </para>
    /// <para>
    /// <b>Stopping is cooperative, and heard between pieces of work.</b> Before anything is
    /// read; wherever the run reports - before and after each field solve, and for a run
    /// that steps a density at every progress report, which is as often as
    /// <paramref name="progress"/> asks for reports; and before each figure of merit, the
    /// first of which follows the run. A field solve, a flight, a cloud and one figure are
    /// not interruptible part way, so a stop asked for during one is heard when it ends -
    /// and a trajectory run reports nothing between its last solve and its end, so a stop
    /// asked for while its cloud flies is heard at the first figure. With no
    /// <paramref name="progress"/>, or one whose interval is zero, a density run makes no
    /// reports while it steps and so hears nothing between its solve and its end. A preview
    /// is one piece of work and hears a stop only before it starts.
    /// </para>
    /// <para>
    /// <b>What a stop leaves.</b> Heard before the run finished: no new manifest and no new
    /// result, because the run writes them together as its last act and reports nothing
    /// after. A density run that was writing a checkpoint leaves the checkpoint, which says
    /// in its own words that the run did not finish - what <c>einzel run</c> interrupted
    /// leaves. Heard between figures: the run's manifest and result, whole, because that run
    /// did finish; <see cref="ResultsStoppedException.RunStored"/> says which. Once the last
    /// figure is in there is nothing left to stop, and the results are returned.
    /// </para>
    /// </remarks>
    public static ResultsOutcome Execute(
        string modelPath,
        bool preview = false,
        DateTimeOffset? timestampUtc = null,
        RunProgress? progress = null,
        CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var absolute = Path.GetFullPath(modelPath);

        // Checked here as well as wherever the work can be told, and not left to whoever
        // started the thread: a token handed only to Task.Run decides whether the work
        // begins and is never looked at again once it has.
        HeardStop(runStored: false, stopping);

        // Read once, and everything below is of this text. The file was read three times -
        // by the run, then again for the figures, then again here - so an edit landing
        // while a run solved gave a flight time of one document beside figures of another,
        // and an edit that left the model invalid failed after the run had finished.
        var text = File.ReadAllText(absolute);

        var (figures, warnings, recorded, reasons) = preview
            ? FromPreview(absolute)
            : FromRun(absolute, text, timestampUtc ?? DateTimeOffset.UtcNow, progress, stopping);

        var ran = ModelValidator.Validate(
            Io.ModelJson.Parse(text),
            null,
            Path.GetDirectoryName(absolute)).Model;

        var ofEach = figures.Select((f, i) => Grouped(f, preview, reasons.ElementAtOrDefault(i))).ToList();
        var stepsADensity = ran is not null && FiguresOfMerit.StepsADensity(ran);

        if (ran is { IsMixture: true })
        {
            List<IonFigures> ions =
            [
                .. ran.Species.Select((ion, i) => new IonFigures(
                    ion.Name,
                    Core.Units.Quantity.Si(ion.MassSi, Core.Units.Dimension.MassDimension).In("u")
                        / Math.Abs(Core.Units.Quantity.Si(ion.ChargeSi, Core.Units.Dimension.Charge).In("e")),
                    ofEach[i]) { Recorded = recorded.ElementAtOrDefault(i) ?? [] }),
            ];

            return new ResultsOutcome(
                absolute, [], preview,
                [
                    .. warnings,

                    // Once for the kinds that lack the same figures, which is usually all of them.
                    .. ions.SelectMany((ion, i) => Unenveloped(ion.Classes, ran.ForSpecies(i).Cloud.IsCloud, stepsADensity, preview)
                            .Select(said => (ion.Name, Said: said)))
                        .GroupBy(note => (note.Said.Code, note.Said.Message, note.Said.Severity))
                        .Select(same => new ValidityWarning(
                            same.Key.Code, $"{string.Join(", ", same.Select(note => $"'{note.Name}'"))}: {same.Key.Message}", same.Key.Severity)),
                ]) { Ions = ions };
        }

        return new ResultsOutcome(
            absolute, ofEach[0], preview, [.. warnings, .. Unenveloped(
                ofEach[0], ran?.Cloud.IsCloud ?? false, stepsADensity, preview)]) { Recorded = recorded.ElementAtOrDefault(0) ?? [] };
    }

    /// <summary>One ion's figures by the class of each, those it does not have among them.</summary>
    private static List<FigureClass> Grouped(
        IReadOnlyDictionary<string, MeasuredJson> figures, bool preview, IReadOnlyDictionary<string, string>? reasons)
    {
        var classes = new List<FigureClass>();

        foreach (var (name, what) in Families)
        {
            var members = FiguresOfMerit.AsRead
                .Where(f => Named(f.Class) == name)
                .Select(f => Report(f, figures, preview, reasons))
                .ToList();

            if (members.Count > 0)
            {
                classes.Add(new FigureClass(name, what, members));
            }
        }

        return classes;
    }

    /// <summary>
    /// The figures this run did not produce, named, and why (GRD-1, GRD-2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each is a figure of something else: a trap's of a beam, a flight's of a density, a
    /// cloud's of one ion. Every figure but the energy drift, which is a check on the
    /// integrator and has nothing to be uncertain of, has an envelope where the model gives
    /// it a value; until it had, a list of what a run produced left out the focus of a lens and
    /// how fast a trapped ion oscillates because the engine could only rank by them.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<ValidityWarning> Unenveloped(
        IReadOnlyList<FigureClass> classes, bool hasCloud, bool stepsADensity, bool preview)
    {
        var missing = classes
            .SelectMany(c => c.Figures)
            .Where(f => f.Measured is null)
            .Select(f => f.Name)
            .ToList();

        return missing.Count == 0
            ? []
            : [new ValidityWarning(
                "results.no-envelope",
                $"{missing.Count} of {classes.Sum(c => c.Figures.Count)} figures are not "
                + "reported here, because this run did not produce them with an uncertainty: "
                + (preview
                    ? "a preview reports the flight time alone: "
                    : stepsADensity
                    ? "it stepped a density, and most of them are of flown ions: "
                    : "each is of another kind of model, or of ions that did something else: ")
                + string.Join(", ", missing),
                WarningSeverity.Provenance),
                .. hasCloud || stepsADensity
                    ? Array.Empty<ValidityWarning>()
                    : [new ValidityWarning(
                        "results.no-cloud",
                        "this model declares no ion cloud, so the ensemble figures have no "
                        + "sample to measure a spread over. Without one the acceptance is "
                        + "swept deterministically - evenly spaced, seed-free, the same "
                        + "every run - which is a designed scan rather than a draw from a "
                        + "population, and putting a sampling interval on it would report "
                        + "the scan's own spacing as though it were an uncertainty. Declare "
                        + "a source cloud for an ensemble interval",
                        WarningSeverity.Provenance)]];
    }

    /// <summary>§12's families, in the order §12 lists them.</summary>
    /// <remarks>
    /// Ordered rather than alphabetical, because the order is the argument: a Class T
    /// figure describes one packet, a Class S figure a population, a Class B figure where
    /// a boundary lies. Reading them in that order is reading outward from the ion.
    /// </remarks>
    private static readonly (string Name, string What)[] Families =
    [
        ("T", "one packet's arrival"),
        ("S", "a population"),
        ("B", "where a boundary in operating space lies"),
        ("-", "not one of §12's figures: a raw quantity, or a diagnostic"),
    ];

    /// <summary>§12's name for a class.</summary>
    private static string Named(AccuracyClass which) => which switch
    {
        AccuracyClass.Trajectory => "T",
        AccuracyClass.Statistical => "S",
        AccuracyClass.Boundary => "B",
        _ => "-",
    };

    /// <summary>One figure, with its envelope or the reason there is none.</summary>
    private static ReportedFigure Report(
        FigureOfMeritInfo figure, IReadOnlyDictionary<string, MeasuredJson> figures, bool preview, IReadOnlyDictionary<string, string>? reasons) =>
        new(figure.Name,
            Named(figure.Class),
            figure.Description,
            figures.TryGetValue(figure.Name, out var measured) ? Envelope(figure.Name, measured) : null,
            figures.ContainsKey(figure.Name) ? null
                : preview ? "a quick look gives the flight time alone, and a run gives those of these that the model has"
                : reasons?.GetValueOrDefault(figure.Name) ?? "this run did not produce it");

    /// <summary>The wire envelope, in the shape this command's callers see.</summary>
    internal static FigureEnvelope Envelope(string figure, MeasuredJson measured) =>
        new(measured.Value,
            measured.Unit,
            measured.Uncertainty.Lower,
            measured.Uncertainty.Upper,
            measured.Uncertainty.ConfidenceLevel,
            measured.Evidence.Kind,
            [.. measured.Warnings.Select(Warning)])
        {
            Basis = FiguresOfMerit.Behind(figure, measured.Evidence),
        };

    /// <summary>Ends the request if it has been asked to stop.</summary>
    /// <param name="runStored">Whether the run has stored its manifest and result by now.</param>
    /// <param name="stopping">The caller's token.</param>
    private static void HeardStop(bool runStored, CancellationToken stopping)
    {
        if (stopping.IsCancellationRequested)
        {
            throw new ResultsStoppedException(runStored, stopping);
        }
    }

    /// <summary>
    /// The caller's progress, with the request asked whether to go on before each thing the
    /// caller is told.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The run's reports are the only places it can be told anything.</b> It takes no
    /// token, and what it does take is a listener it calls before and after each field solve
    /// and, where it steps a density, at every progress report. So the token is checked
    /// there, exactly as a watched run's is checked where the transport asks whether a frame
    /// is wanted - and thrown rather than answered, because the listener has no way to say
    /// "stop" and an exception is what ends the run where it stands.
    /// </para>
    /// <para>
    /// <b>Every one of those reports comes before the run writes anything it would be judged
    /// by</b>: the manifest and the result go into place together as the run's last act, with
    /// no report after. So a stop delivered this way cannot leave half a pair, or a pair
    /// describing a run that did not finish.
    /// </para>
    /// <para>
    /// <b>Asked, then told</b>, so the caller is never told of work that a stop already
    /// asked for has prevented. A stop asked for from inside the listener is one asked for
    /// while the work just announced is under way - which is how a person's arrives - and is
    /// heard at the next report.
    /// </para>
    /// <para>
    /// Null in, null out when there is no token to hear: a caller that cannot stop the run
    /// gets exactly the run it got before this existed.
    /// </para>
    /// </remarks>
    private static RunProgress? Stoppable(
        RunProgress? progress, Func<bool> runStored, CancellationToken stopping)
    {
        if (!stopping.CanBeCanceled)
        {
            return progress;
        }

        var announce = progress?.Announce;

        return new RunProgress(
            progress?.IntervalSeconds ?? 0.0,
            line =>
            {
                HeardStop(runStored(), stopping);
                announce?.Invoke(line);
            });
    }

    /// <summary>What a full run produced for each kind of ion, by figure name, what it recorded of each, and why it has no more.</summary>
    private static (IReadOnlyList<IReadOnlyDictionary<string, MeasuredJson>>, IReadOnlyList<ValidityWarning>, IReadOnlyList<IReadOnlyList<PlaneRecordJson>>,
        IReadOnlyList<IReadOnlyDictionary<string, string>>)
        FromRun(
            string modelPath,
            string text,
            DateTimeOffset timestampUtc,
            RunProgress? progress,
            CancellationToken stopping)
    {
        var project = ProjectLayout.Of(modelPath);

        // Whether the run has returned, and so stored its pair. Asked by the listener at
        // each report, so a stop says truthfully which side of that write it fell on.
        var stored = false;
        var telling = Stoppable(progress, () => stored, stopping);

        var (run, validation) = RunCommand.Execute(
            modelPath, project, exportVtu: false, timestampUtc, telling);

        if (run is null)
        {
            throw new EinzelException(validation.Errors);
        }

        // The run has finished and its manifest and result are in place. From here a stop
        // abandons the figures measured after the run, which are stored nowhere, and leaves
        // that run standing - it did finish. The first place one is heard is the first
        // figure's announcement below, which is the next thing of any length.
        stored = true;

        // The run reads the file for itself, so it is asked which text it ran: its manifest
        // carries that text's hash (PRJ-3). A different hash means the document changed
        // between this read and the run's, and the flight time below would be of one
        // revision and every other figure of another - refused rather than reported as one
        // model's results.
        if (!ModelHash.Matches(run.Manifest.ModelHash, text))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = modelPath,
                Constraint = "the model changed while it was being run, so its flight time and its "
                    + "other figures would be of two different documents",
                Suggestion = "run it again once nothing is editing it",
            });
        }

        // Every figure this build can put an envelope on, computed rather than reported as
        // absent. The registry's own `Measure` decides which those are; a figure it has no
        // envelope for comes back null and is named below rather than printed bare, which
        // is the failure GRD-1 exists to prevent.
        // Compiling reads the files the document names - a part's surface - so it can fail, or
        // give another geometry, though the text is the text the run read. A failure is the
        // model's and is reported as one; and the files are held to what the run's manifest
        // says it read, so the flight time and the other figures are of one instrument.
        var compiled = ModelValidator.Validate(
            Io.ModelJson.Parse(text),
            null,
            Path.GetDirectoryName(modelPath));

        if (compiled.Model is not { } model)
        {
            throw new EinzelException(compiled.Errors);
        }

        if (run.Manifest.InputHashes is { } inputs)
        {
            RunInputs.Checked(inputs, project.Root);
        }

        // One figure is one piece of work - many build the field and fly a cloud through it,
        // so on a model whose solve is long this loop can be several times the run - and the
        // registry's `Measure` takes no token, so between two figures is as often as a stop
        // can be heard here. Each is announced before it starts, through the same listener
        // the run reported to, WHICH IS WHERE THE STOP IS CHECKED (see Stoppable): a request
        // made while one figure is measured ends the loop before the next is begun.
        var all = FiguresOfMerit.All;

        // Each kind of ion is asked as the model of that ion alone. Where they push on each other what its cloud did
        // is the packet's to say, and is handed over below in place of a flight of its own.
        IReadOnlyList<CompiledModel> ions = !model.IsMixture ? [model]
            : [.. Enumerable.Range(0, model.Species.Count).Select(i => run.Packet is null ? model.ForSpecies(i) : FiguresOfMerit.InPacket(model, i))];

        List<Dictionary<string, MeasuredJson>> figures = [.. ions.Select(_ => new Dictionary<string, MeasuredJson>(StringComparer.Ordinal))];

        var reasons = new List<IReadOnlyDictionary<string, string>>(ions.Count);

        // Eight of them build the field, and it is one field.
        using var once = Fields.FieldAssembly.ShareWithin();
        using var flown = FiguresOfMerit.ShareFlightsWithin();

        // A run that stepped a density is what its figures are read off, so they are read off
        // this one, and nothing is flown through a gas the run did not fly an ion in.
        IReadOnlyList<ValidityWarning> unplaced = [];
        IReadOnlyList<IReadOnlyDictionary<string, string>>? absent = null;

        if (FiguresOfMerit.StepsADensity(model))
        {
            if (FiguresOfMerit.StepsOnlyADensity(model) && run.Densities is { } densities)
            {
                (var ofEach, unplaced, absent) = FiguresOfMerit.MeasureDensity(model, densities, telling);

                // The second run reports only as often as it is asked to, so a stop can arrive after its last report.
                HeardStop(stored, stopping);

                foreach (var (i, found) in ofEach.Index())
                {
                    foreach (var (name, measured) in found)
                    {
                        figures[i][name] = MeasuredJson.From(measured, FiguresOfMerit.Describe(name).Unit);
                    }
                }
            }

            all = [];
        }

        for (var ion = 0; ion < ions.Count; ion++)
        {
            if (run.Packet is { } packet && all.Count > 0)
            {
                FiguresOfMerit.ShareTheirPart(ions[ion], packet[ion]);
            }

            for (var i = 0; i < all.Count; i++)
            {
                var figure = all[i];

                telling?.Announce?.Invoke(string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"  measuring {figure.Name}{(model.IsMixture ? $" of '{model.Species[ion].Name}'" : string.Empty)}, figure {i + 1} of {all.Count}"));

                if (FiguresOfMerit.Measure(figure.Name, ions[ion]) is { } measured)
                {
                    figures[ion][figure.Name] = MeasuredJson.From(measured, figure.Unit);
                }
            }

            // The run's own flight time, which comes from a convergence study over three
            // integrator tolerances rather than from a resampled cloud - a different kind of
            // evidence, and the one the registry cannot produce.
            if (run.HasFlightTime || run.Flown is not null)
            {
                figures[ion]["flightTime"] = run.Flown?[ion].FlightTime ?? run.FlightTime;
            }

            HeardStop(stored, stopping);
            reasons.Add(FiguresOfMerit.WhyNone(ions[ion], figures[ion].ContainsKey, absent?[ion]));
        }

        // The cloud says of itself what the one ion a flight time is of does not: how a push between ions was worked out, what the
        // integrator gave up on. Where there are several kinds of ion each has a cloud of its own, and the run carries
        // none of what those say, so it is gathered here under the name of the ion it is of.
        var ofTheClouds = run.Ensemble?.Transmission.Warnings
            ?? run.Flown?.SelectMany(ion => (ion.Ensemble?.Transmission.Warnings ?? [])
                    .Where(w => run.FlightTime.Warnings.All(said => said.Code != w.Code || !said.Message.EndsWith(w.Message, StringComparison.Ordinal)))
                    .Select(w => w with { Message = $"species '{ion.Name}': {w.Message}" }))
            ?? [];

        return (
            figures,
            [.. run.FlightTime.Warnings.Concat(ofTheClouds).DistinctBy(w => (w.Code, w.Message)).Select(Warning), .. unplaced],
            [.. (run.Flown?.Select(ion => ion.Recorded) ?? [run.Recorded]).Select(at => at ?? [])],
            reasons);
    }

    /// <summary>What the preview tier produced for each kind of ion, by figure name.</summary>
    private static (IReadOnlyList<IReadOnlyDictionary<string, MeasuredJson>>, IReadOnlyList<ValidityWarning>, IReadOnlyList<IReadOnlyList<PlaneRecordJson>>,
        IReadOnlyList<IReadOnlyDictionary<string, string>>)
        FromPreview(string modelPath)
    {
        var preview = PreviewCommand.Execute(modelPath);

        IReadOnlyList<IReadOnlyDictionary<string, MeasuredJson>> figures =
        [
            .. (preview.Flown?.Select(ion => ion.FlightTime) ?? [preview.FlightTime])
                .Select(time => new Dictionary<string, MeasuredJson>(StringComparer.Ordinal) { ["flightTime"] = time }),
        ];

        return (figures, preview.FlightTime.Warnings.Select(Warning).ToList(), [], []);
    }

    /// <summary>A warning as it came off the wire.</summary>
    internal static ValidityWarning Warning(WarningJson warning) =>
        new(warning.Code,
            warning.Message,
            Enum.TryParse<WarningSeverity>(warning.Severity, ignoreCase: true, out var severity)
                ? severity
                : WarningSeverity.Provenance);
}
