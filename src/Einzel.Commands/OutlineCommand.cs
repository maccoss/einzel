using System.Globalization;

using Einzel.Core.Model;
using Einzel.Core.Units;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>One parameter of a model, as something can display and edit it.</summary>
/// <param name="Name">What it is called.</param>
/// <param name="Value">Its nominal magnitude, or null when it is derived.</param>
/// <param name="Expression">What derives it, or null when it is free.</param>
/// <param name="Unit">The unit the value or the expression's result is in.</param>
/// <param name="ResolvedSi">
/// What it currently works out to, in SI. Present for a derived parameter too, which is
/// the point: a reader wants to see what the expression came to, not only what it says.
/// </param>
/// <param name="Minimum">Lower bound in the declared unit, when one is declared.</param>
/// <param name="Maximum">Upper bound in the declared unit, when one is declared.</param>
/// <param name="Description">What it means.</param>
/// <param name="Editable">
/// Whether a caller may set it. False for a derived parameter, whose value is its
/// expression's - editing it would be editing a consequence.
/// </param>
/// <param name="Provenance">Where the number came from.</param>
/// <param name="Source">The citation or the fitted condition, or null.</param>
/// <param name="Used">Whether anything in the model is worked out from it or sets it. One that nothing uses may be removed.</param>
/// <param name="HeldByPhases">Whether every phase gives it a value of its own, so that the one here changes nothing.</param>
public sealed record ParameterOutline(
    string Name,
    double? Value,
    string? Expression,
    string? Unit,
    double? ResolvedSi,
    double? Minimum,
    double? Maximum,
    string? Description,
    bool Editable,
    ParameterProvenance Provenance = ParameterProvenance.Chosen,
    string? Source = null,
    bool Used = true,
    bool HeldByPhases = false);

/// <summary>A model's declared surface, as something can show it.</summary>
/// <param name="ModelPath">The model, as an absolute path.</param>
/// <param name="Name">What the model calls itself.</param>
/// <param name="SchemaVersion">The schema version it declares.</param>
/// <param name="Description">What it says it is.</param>
/// <param name="Parameters">Every declared parameter, in document order.</param>
/// <param name="Valid">Whether the document validates as it stands.</param>
/// <param name="Errors">What is wrong with it, if anything.</param>
/// <param name="Settings">
/// What it gives outside its parameters that a person experiments with: the ion, the gas, the detector, the flight.
/// </param>
public sealed record OutlineOutcome(
    string ModelPath,
    string? Name,
    string? SchemaVersion,
    string? Description,
    IReadOnlyList<ParameterOutline> Parameters,
    bool Valid,
    IReadOnlyList<Core.Errors.EinzelError> Errors,
    IReadOnlyList<SettingOutline> Settings);

/// <summary>
/// A model's parameter surface, for anything that needs to show it.
/// </summary>
/// <remarks>
/// <para>
/// <b>This exists because UI-1 forbids the shell from having file format knowledge.</b>
/// §16 wants a "model tree with parameter editing, live validation, units on every
/// field", and a window that parsed the document to build that tree would be growing its
/// own idea of what a model is - which is the thing UI-1 exists to prevent, and the way
/// the window and the engine would come to disagree.
/// </para>
/// <para>
/// So the command layer answers the question instead, and the shell renders whatever it
/// is handed. Every field a tree needs is already declared: LIB-1 gave parameters units,
/// bounds and descriptions so a study could perturb them, and those are exactly what an
/// editor needs to show a person.
/// </para>
/// <para>
/// <b>And it is a CLI verb, not a shell method.</b> AGT-2: nothing exists only in the
/// shell. `einzel outline --json` returns this same record, so an agent can read a
/// model's knobs without parsing the document either - which is the same service, and
/// arguably the one that matters more.
/// </para>
/// </remarks>
public static class OutlineCommand
{
    /// <summary>Reads a model's declared surface.</summary>
    /// <param name="modelPath">The model to read.</param>
    /// <returns>Its parameters, and whether it validates.</returns>
    /// <exception cref="ArgumentException"><paramref name="modelPath"/> is blank.</exception>
    /// <exception cref="Core.Errors.EinzelException">The document does not parse.</exception>
    /// <remarks>
    /// <para>
    /// <b>A document that does not validate still has an outline.</b> That is deliberate
    /// and it is what "live validation" needs: a person editing a parameter into an
    /// invalid state must still see the tree, with the error against it, rather than have
    /// the tree vanish until they undo what they typed.
    /// </para>
    /// <para>
    /// A document that does not <em>parse</em> is different and throws, because there is
    /// no surface to describe - the reader cannot tell which parameters exist.
    /// </para>
    /// </remarks>
    public static OutlineOutcome Execute(string modelPath) => Execute(modelPath, text: null);

    /// <summary>Reads a model's parameter surface from text in hand, as though it were the file.</summary>
    /// <param name="modelPath">The model, for its path and for resolving what it references.</param>
    /// <param name="text">The document to outline, or null to read the file.</param>
    /// <returns>The surface, and whether that document validates.</returns>
    /// <remarks>
    /// What lets <c>outline --set --dry-run</c> report the document it would write rather than
    /// the one on disk - a dry run that validated the old file said an out-of-bounds value was
    /// fine and exited 0, where the same command without the flag wrote it and exited 1.
    /// </remarks>
    public static OutlineOutcome Execute(string modelPath, string? text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var absolute = Path.GetFullPath(modelPath);
        var document = ModelJson.Parse(text ?? File.ReadAllText(absolute));

        var validation = ModelValidator.Validate(document, null, Path.GetDirectoryName(absolute));

        // The resolved surface when there is one. A model that does not validate has no
        // compiled parameters, and the outline then shows what was declared without what
        // it works out to - which is the honest state rather than a guess.
        var resolved = validation.Model?.Parameters.Values();

        var parameters = new List<ParameterOutline>();

        var surface = document.Parameters
            ?? new Dictionary<string, ParameterDocument>(StringComparer.Ordinal);

        var used = ParameterCommand.InUse(document);
        var held = ModelSettings.HeldByEveryPhase(document);

        foreach (var (name, declared) in surface)
        {
            parameters.Add(new ParameterOutline(
                name,
                declared.Value,
                declared.Expression,
                declared.Unit,
                resolved is not null && resolved.TryGetValue(name, out var si)
                    ? si.SiValue
                    : null,
                declared.Minimum,
                declared.Maximum,
                declared.Description,

                // A derived parameter's value is its expression's. Offering it for edit
                // would offer to edit a consequence, and the two would disagree at the
                // next resolve.
                Editable: declared.Expression is null,
                declared.Provenance ?? ParameterProvenance.Chosen,
                declared.Source,
                used.Contains(name),
                held.Contains(name)));
        }

        return new OutlineOutcome(
            absolute,
            document.Name,
            document.SchemaVersion,
            document.Description,
            parameters,
            validation.IsValid,
            validation.Errors,
            ModelSettings.Of(document, resolved));
    }

    /// <summary>Sets one free parameter, and reports what the document then is.</summary>
    /// <param name="modelPath">The model to edit.</param>
    /// <param name="parameter">Which parameter.</param>
    /// <param name="value">Its new magnitude, in its own declared unit.</param>
    /// <returns>The document as it would be, for a caller to apply.</returns>
    /// <exception cref="ArgumentException">An argument is blank.</exception>
    /// <exception cref="Core.Errors.EinzelException">
    /// The parameter is not declared, is derived, or the document does not parse.
    /// </exception>
    /// <remarks>
    /// <para>
    /// <b>Returns the text rather than writing it</b>, which is what lets the shell put
    /// it through the shared journal and the CLI write it directly. A command that wrote
    /// the file itself would make a shell edit invisible to the agent connected to the
    /// same session - the one-sided session GRD-9 is about.
    /// </para>
    /// <para>
    /// <b>In the parameter's own declared unit</b>, not SI. A person editing a 4 mm
    /// inscribed radius types 5, and a surface that demanded 0.005 would be asking them
    /// to do the conversion the format exists to make unnecessary.
    /// </para>
    /// </remarks>
    public static string WithParameter(string modelPath, string parameter, double value) =>
        WithParameter(modelPath, parameter, value, from: null);

    /// <summary>The model with one parameter changed, starting from text already in hand.</summary>
    /// <param name="modelPath">The model, for its path and for resolving what it references.</param>
    /// <param name="parameter">The declared parameter to change.</param>
    /// <param name="value">Its new value, in its own declared unit.</param>
    /// <param name="from">
    /// The document text to edit, or null to read the file. Passing it is what lets several
    /// edits chain: applying each to the file's own text would apply them to the same
    /// starting point and keep only the last.
    /// </param>
    /// <returns>The edited document.</returns>
    /// <exception cref="Core.Errors.EinzelException">No such parameter, or it is derived.</exception>
    public static string WithParameter(string modelPath, string parameter, double value, string? from)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(parameter);

        var absolute = Path.GetFullPath(modelPath);
        var text = from ?? File.ReadAllText(absolute);
        var document = ModelJson.Parse(text);

        if (document.Parameters is not { } declared
            || !declared.TryGetValue(parameter, out var existing))
        {
            throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.SchemaInvalid,
                Path = $"/parameters/{parameter}",
                Constraint = $"the model declares no parameter called '{parameter}'",
                Suggestion = document.Parameters is { Count: > 0 } any
                    ? $"it declares {string.Join(", ", any.Keys.Order(StringComparer.Ordinal))}"
                    : "the model declares no parameters at all",
            });
        }

        if (existing.Expression is not null)
        {
            throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.SchemaInvalid,
                Path = $"/parameters/{parameter}",
                Constraint = $"'{parameter}' is derived from '{existing.Expression}', so its "
                    + "value is that expression's",
                Suggestion = "set one of the parameters the expression is over, or have it hold a "
                    + "number again with 'einzel parameter free'. Editing a derived parameter would edit "
                    + "a consequence, and the two would disagree at the next resolve",
            });
        }

        if (!double.IsFinite(value))
        {
            throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.ValueOutOfBounds,
                Path = $"/parameters/{parameter}",
                Constraint = "a parameter's value must be a finite number",
                Suggestion = "JSON has no NaN or infinity, so such a value could not be "
                    + "written to the document even if it could be computed",
            });
        }

        var edited = document with
        {
            Parameters = declared.ToDictionary(
                pair => pair.Key,
                pair => string.Equals(pair.Key, parameter, StringComparison.Ordinal)
                    ? pair.Value with { Value = value }
                    : pair.Value,
                StringComparer.Ordinal),
        };

        return ModelJson.Write(edited);
    }

    /// <summary>The model with one parameter or one of its <see cref="ModelSettings"/> changed.</summary>
    /// <param name="modelPath">The model, for its path and for resolving what it references.</param>
    /// <param name="name">A declared parameter, or a setting's path, which has a slash in it.</param>
    /// <param name="value">Its new value as typed: a magnitude in its own unit, or a setting's word.</param>
    /// <param name="from">The document text to edit, or null to read the file.</param>
    /// <returns>The edited document.</returns>
    /// <exception cref="Core.Errors.EinzelException">There is no such thing to set, or it cannot hold that.</exception>
    public static string With(string modelPath, string name, string value, string? from = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);

        if (ModelSettings.Is(name))
        {
            return ModelSettings.With(from ?? File.ReadAllText(Path.GetFullPath(modelPath)), name, value);
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? WithParameter(modelPath, name, number, from)
            : throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.SchemaInvalid,
                Path = $"/parameters/{name}",
                Constraint = $"'{value}' is not a number",
                Suggestion = "the value is in the parameter's own declared unit, so write the magnitude alone",
            });
    }

    /// <summary>The free parameters and settings that take one document to another, if nothing else differs.</summary>
    /// <param name="before">The document as it was.</param>
    /// <param name="after">The document as it became.</param>
    /// <returns>
    /// What to give <c>--set</c>: each free parameter whose value changed, in document order, with its
    /// new value in its own declared unit, and then each of the model's <see cref="ModelSettings"/>
    /// that did - empty when the two are the same model - or null when they differ in anything
    /// else, which no <c>--set</c> can reproduce.
    /// </returns>
    /// <remarks>
    /// <para>
    /// <b>What lets the shell journal an edit as the command that reproduces it</b> (Amendment
    /// 25): a parameter edit, or an undo of one, is <c>einzel outline --set</c> with these, and
    /// the shell must not learn the format to work that out (UI-1).
    /// </para>
    /// <para>
    /// Decided by writing <paramref name="before"/> with these values applied and comparing it
    /// with <paramref name="after"/> as written by the same writer - the test is that the
    /// command would produce the document, not that the parameter blocks look alike. Two texts
    /// that differ only in layout are the same model.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<(string Name, string Value)>? SetsBetween(string before, string after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        ModelDocument was;
        ModelDocument now;

        try
        {
            was = ModelJson.Parse(before);
            now = ModelJson.Parse(after);
        }
        catch (Core.Errors.EinzelException)
        {
            return null;
        }

        var declared = was.Parameters ?? new Dictionary<string, ParameterDocument>(StringComparer.Ordinal);
        var target = now.Parameters ?? new Dictionary<string, ParameterDocument>(StringComparer.Ordinal);
        var sets = new List<(string Name, double Value)>();

        foreach (var (name, old) in declared)
        {
            // A definition the document gives as null is left to the comparison below, which
            // then finds the two differ: --set cannot write one, so no spelling exists.
            if (old is null
                || !target.TryGetValue(name, out var next)
                || next is null
                || old.Expression is not null
                || next.Expression is not null
                || next.Value is not { } value
                || old.Value == value)
            {
                continue;
            }

            sets.Add((name, value));
        }

        var applied = was with
        {
            Parameters = was.Parameters?.ToDictionary(
                pair => pair.Key,
                pair => pair.Value is not null && sets.FindIndex(s => s.Name == pair.Key) is var i and >= 0
                    ? pair.Value with { Value = sets[i].Value }

                    // Null where the document said null, which the type does not admit and
                    // the parser does: kept as it is, so the comparison still sees it.
                    : pair.Value!,
                StringComparer.Ordinal),
        };

        var written = sets.Select(s => (s.Name, Value: s.Value.ToString("R", CultureInfo.InvariantCulture))).ToList();
        var (reached, wanted) = (ModelJson.Write(applied), ModelJson.Write(now));

        if (string.Equals(reached, wanted, StringComparison.Ordinal))
        {
            return written;
        }

        // Parameters alone do not get there, so what is left is the ion's, the gas's or the flight's, or has no spelling.
        try
        {
            foreach (var (name, value) in ModelSettings.Between(reached, wanted))
            {
                reached = ModelSettings.With(reached, name, value);
                written.Add((name, value));
            }
        }
        catch (Core.Errors.EinzelException)
        {
            return null;
        }

        return string.Equals(reached, wanted, StringComparison.Ordinal) ? written : null;
    }

    /// <summary>The SI unit a declared unit reduces to.</summary>
    /// <param name="declaredUnit">The unit the document declares.</param>
    /// <returns>Its SI symbol, or empty when the unit is not one the registry knows.</returns>
    /// <remarks>
    /// <para>
    /// <b>Here rather than in the shell, because which SI unit a dimension has is format
    /// knowledge</b> and UI-1 puts that outside the window. A window showing a resolved
    /// value as "0.007 SI" leaves a reader to work out which SI unit that row is in,
    /// which for a tree mixing lengths, voltages and dimensionless ratios is exactly the
    /// inference the format exists to remove.
    /// </para>
    /// <para>
    /// The SI unit of a dimension is the registered unit whose factor is exactly one -
    /// asked of the registry rather than mapped here, so a unit added there needs no
    /// change and a unit it does not know yields nothing rather than a guess.
    /// </para>
    /// </remarks>
    public static string SiUnitOf(string declaredUnit)
    {
        if (string.IsNullOrWhiteSpace(declaredUnit)
            || !UnitRegistry.TryResolve(declaredUnit, out var definition)
            || definition is null)
        {
            return string.Empty;
        }

        foreach (var candidate in UnitRegistry.All)
        {
            if (candidate.SiFactor == 1.0 && candidate.Dimension == definition.Dimension)
            {
                return candidate.Symbol;
            }
        }

        return string.Empty;
    }

    /// <summary>A value in SI, said in the unit the document declares for it.</summary>
    /// <param name="si">The value, in SI.</param>
    /// <param name="declaredUnit">The unit the document declares.</param>
    /// <returns>The value in that unit, or null when the unit is not one the registry knows.</returns>
    /// <remarks>
    /// A calculated length declared in millimeters is read in millimeters, beside the ones it
    /// was calculated from, and not as 0.012 of a meter.
    /// </remarks>
    public static double? InDeclaredUnit(double si, string? declaredUnit) =>
        !string.IsNullOrWhiteSpace(declaredUnit)
        && UnitRegistry.TryResolve(declaredUnit, out var definition)
        && definition is not null
            ? si / definition.SiFactor
            : null;

    /// <summary>The bounds a parameter declares, as a person reads them.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <returns>A phrase, or null when it declares no bounds.</returns>
    /// <remarks>
    /// Formatting belongs here rather than in the window for the same reason the outline
    /// does: it is the one place that knows the value and its unit are two halves of one
    /// statement, and GRD-1's habit is that they never appear apart.
    /// </remarks>
    public static string? BoundsText(ParameterOutline parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        // A plain number's unit is written "1" in the document and is nothing to a reader:
        // "4 to 128 1" is two numbers and a stray one.
        var unit = parameter.Unit is null or "1" || string.IsNullOrWhiteSpace(parameter.Unit)
            ? string.Empty
            : $" {parameter.Unit}";

        // Invariant, and said so at the site rather than left to the build flag: the CLI runs
        // globalization-invariant, but the shells turn that off because a window cannot run
        // without it, and there a German locale printed this as "0,1 to 20 kV" beside a box
        // that parses "0.1" and refuses "0,1".
        return (parameter.Minimum, parameter.Maximum) switch
        {
            (null, null) => null,
            ({ } low, null) => string.Create(CultureInfo.InvariantCulture, $"at least {low:G6}{unit}"),
            (null, { } high) => string.Create(CultureInfo.InvariantCulture, $"at most {high:G6}{unit}"),
            ({ } low, { } high) => string.Create(CultureInfo.InvariantCulture, $"{low:G6} to {high:G6}{unit}"),
        };
    }
}
