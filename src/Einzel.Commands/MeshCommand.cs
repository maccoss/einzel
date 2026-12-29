using System.Globalization;
using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Results;
using Einzel.Fields;
using Einzel.Fields.Solved;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>One solved field's mesh as the model gives it and as it was checked on.</summary>
/// <param name="Field">Which of the model's fields, from 0.</param>
/// <param name="CellMm">The cell size the model asks for, in millimeters.</param>
/// <param name="Nodes">The nodes of its mesh.</param>
/// <param name="FinerNodes">The nodes of the mesh at half the cell size.</param>
public sealed record CheckedMesh(int Field, double CellMm, long Nodes, long FinerNodes);

/// <summary>One figure on the model's own mesh and at half the cell size.</summary>
/// <param name="Name">Its name in the figure-of-merit registry.</param>
/// <param name="Ion">Which kind of ion it is of, where the model flies several, or null.</param>
/// <param name="AsGiven">What it is on the model's own mesh, or null where it has a value only on the finer one.</param>
/// <param name="Finer">What it is at half the cell size, or null where it has a value only on the model's own.</param>
public sealed record MeshFigure(string Name, string? Ion, FigureEnvelope? AsGiven, FigureEnvelope? Finer)
{
    /// <summary>How far it moved, in its own unit; null where one of the two has no value.</summary>
    public double? Moved => AsGiven is { } was && Finer is { } now ? now.Value - was.Value : null;

    /// <summary>How far it moved as a fraction of what it was; null as <see cref="Moved"/> is, and where it was nothing.</summary>
    public double? RelativeMove => Moved is { } by && AsGiven!.Value != 0.0 ? by / Math.Abs(AsGiven.Value) : null;

    /// <summary>The share of itself that a figure may differ by between two solves and not have moved: each is solved to a tolerance, and flown to one.</summary>
    public const double Settled = 1e-9;

    /// <summary>Whether it is the same on both, as near as either is worked out.</summary>
    public bool Stays => Moved is { } by && Math.Abs(by) <= Settled * Math.Abs(AsGiven!.Value);

    /// <summary>Whether it moved out of the interval given with it, or has a value on only one of the two.</summary>
    public bool Beyond => !Stays && (Finer is not { } now || AsGiven is not { } was || now.Value < was.Lower || now.Value > was.Upper);
}

/// <summary>How far every figure of a model moves when its mesh is made twice as fine.</summary>
/// <param name="ModelPath">The model.</param>
/// <param name="Meshes">Its solved fields.</param>
/// <param name="Figures">Its figures, those of one kind of ion together.</param>
/// <param name="Warnings">What qualifies the comparison, and the figures on the model's own mesh (GRD-2).</param>
public sealed record MeshOutcome(
    string ModelPath, IReadOnlyList<CheckedMesh> Meshes, IReadOnlyList<MeshFigure> Figures, IReadOnlyList<ValidityWarning> Warnings)
{
    /// <summary>What qualifies the figures at half the cell size and not those on the model's own mesh.</summary>
    public IReadOnlyList<ValidityWarning> FinerWarnings { get; init; } = [];
}

/// <summary>Works a model's figures out again at half the cell size, and says how far each one moves.</summary>
/// <remarks>
/// <para>
/// Every figure of a cloud says that the mesh is not in its interval, and to run it again with half the cell size and compare. That was
/// a person's work: find the setting, halve it, run, write the figures down, and put it back. A flight time has an estimate from a mesh twice as
/// <em>coarse</em>, which costs little and is declined wherever that mesh loses an electrode; this goes the other way, and always can.
/// </para>
/// <para>
/// <b>The same ions fly through both.</b> A cloud is drawn from the model's seed, so what differs between the two is the field and nothing
/// else, and a transmission of 300 ions that moves by one of them moved for the mesh. That is not so in a gas, whose collisions fall otherwise as soon as
/// the paths differ at all; the outcome says so.
/// </para>
/// <para>
/// Nothing is stored, and the model is not changed.
/// </para>
/// </remarks>
public static class MeshCommand
{
    /// <summary>The code of the warning that the collisions of the two are not the same ones.</summary>
    public const string CollisionsDifferCode = "mesh.collisions-differ";

    /// <summary>Checks a model's mesh.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="announce">Told what is being done as it is done, or null.</param>
    /// <param name="stopping">Heard between one figure and the next, and before each field is solved.</param>
    /// <returns>Each figure on both meshes.</returns>
    /// <exception cref="EinzelException">
    /// The model does not validate, has no solved field, or follows a density, whose own grid is another question.
    /// </exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public static MeshOutcome Execute(string modelPath, Action<string>? announce = null, CancellationToken stopping = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);

        var path = Path.GetFullPath(modelPath);
        var model = ModelFile.Compiled(path);

        if (!MeshUncertainty.HasSolvedElement(model))
        {
            throw Refused(
                "/fields", "this model's field is a formula and is not solved on a mesh, so there is no mesh to check",
                "its figures have no error of that kind");
        }

        if (FiguresOfMerit.StepsADensity(model))
        {
            throw Refused(
                "/transport/mode", "a density has a grid of its own beside the field's mesh, and this checks the field's alone",
                "halve the cell size and the density cells and run it again");
        }

        var (warnings, ofTheFiner) = (new List<ValidityWarning>(), new List<ValidityWarning>());
        var meshes = Meshes(model);

        var given = Figures(model, own: true, warnings);
        var finer = Figures(MeshUncertainty.AtCells(model, 0.5), own: false, ofTheFiner);

        List<MeshFigure> figures =
        [
            .. from at in given.Keys.Union(finer.Keys)
               orderby at.Ion, FiguresOfMerit.All.Index().First(f => f.Item.Name == at.Name).Index
               select new MeshFigure(
                   at.Name, model.IsMixture ? model.Species[at.Ion].Name : null, given.GetValueOrDefault(at), finer.GetValueOrDefault(at)),
        ];

        if (model.Gas.IsPresent)
        {
            warnings.Add(new ValidityWarning(
                CollisionsDifferCode,
                "the ions meet other molecules of the gas on the finer mesh, because a path that differs at all is hit at other moments: a figure that moves by "
                + "no more than its own uncertainty has not been shown to depend on the mesh",
                WarningSeverity.Qualified));
        }

        return new MeshOutcome(path, meshes, figures, [.. warnings.DistinctBy(w => (w.Code, w.Message, w.Severity))])
        {
            // By code: the numbers in what they say differ from one mesh to the other.
            FinerWarnings = [.. ofTheFiner.DistinctBy(w => (w.Code, w.Severity)).ExceptBy(warnings.Select(w => (w.Code, w.Severity)), w => (w.Code, w.Severity))],
        };

        Dictionary<(int Ion, string Name), FigureEnvelope> Figures(CompiledModel on, bool own, List<ValidityWarning> earned)
        {
            var found = new Dictionary<(int, string), FigureEnvelope>();

            var where = own ? "on the model's own mesh" : "at half the cell size";

            stopping.ThrowIfCancellationRequested();
            announce?.Invoke(string.Create(
                CultureInfo.InvariantCulture, $"  solving the field {where}, {meshes.Sum(m => own ? m.Nodes : m.FinerNodes):N0} nodes"));

            // One field and one flight of the cloud for all of them, let go of before the next mesh is solved.
            using var once = FieldAssembly.ShareWithin();
            using var flown = FiguresOfMerit.ShareFlightsWithin();

            var (field, ofTheField) = FieldAssembly.BuildReported(on);
            earned.AddRange(ofTheField);

            stopping.ThrowIfCancellationRequested();
            announce?.Invoke($"  working the figures out {where}");

            var together = on.IsMixture && on.ModelsSpaceCharge
                ? FiguresOfMerit.FlySpeciesTogether(on, field, earned.Add).Flights
                : null;

            for (var ion = 0; ion < Math.Max(1, on.Species.Count); ion++)
            {
                var one = !on.IsMixture ? on : together is null ? on.ForSpecies(ion) : FiguresOfMerit.InPacket(on, ion);

                if (together is not null)
                {
                    FiguresOfMerit.ShareTheirPart(one, together[ion]);
                }

                foreach (var figure in FiguresOfMerit.All)
                {
                    stopping.ThrowIfCancellationRequested();

                    // The nominal ion's own time is of one flown alone, and not of one among others.
                    var measured = figure.Name == "flightTime"
                        ? together is null ? FiguresOfMerit.FlightTime(one, mesh: own, earned.Add) : null
                        : FiguresOfMerit.Measure(figure.Name, one);

                    if (measured is not null)
                    {
                        var shown = ResultsCommand.Envelope(figure.Name, MeasuredJson.From(measured, figure.Unit));

                        // That the mesh is not in it is what is being answered.
                        shown = shown with { Warnings = [.. shown.Warnings.Where(w => w.Code != MeshUncertainty.NotInIntervalCode)] };
                        found[(ion, figure.Name)] = shown;
                        earned.AddRange(shown.Warnings);
                    }
                }
            }

            return found;
        }
    }

    /// <summary>What came of it, in a sentence or two: the figure that moved most, and what the meshes were.</summary>
    /// <param name="outcome">What was found.</param>
    /// <returns>The words.</returns>
    public static string Say(MeshOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var inv = CultureInfo.InvariantCulture;
        var beyond = outcome.Figures.Where(f => f.Beyond).ToList();

        return string.Create(inv, $"At half the cell size ({outcome.Meshes.Sum(m => m.FinerNodes):N0} nodes, not {outcome.Meshes.Sum(m => m.Nodes):N0}), ")
            + (outcome.Figures.Count == 0 ? "the model gives no figure, as it does not on its own mesh."
                : beyond.Count == 0 ? "no figure moves by more than the uncertainty given with it."
                : string.Create(inv, $"{beyond.Count} of {outcome.Figures.Count} figures {(beyond.Count == 1 ? "moves by more than the uncertainty given with it" : "move by more than the uncertainty given with them")}: ")
                    + string.Join(", ", beyond.Select(f => $"{NameWords.Of(f.Name)}{(f.Ion is { } ion ? $" of {ion}" : string.Empty)} ({Move(f)})"))
                    + ". Make the cell size smaller until what matters stops moving.");
    }

    /// <summary>How far a figure moved, in words: a share of what it was, or how many times it where it went further than that.</summary>
    /// <param name="figure">The figure.</param>
    /// <returns>The words.</returns>
    public static string Move(MeshFigure figure)
    {
        ArgumentNullException.ThrowIfNull(figure);

        var inv = CultureInfo.InvariantCulture;

        return (figure.Moved, figure.RelativeMove) switch
        {
            (null, _) => figure.Finer is null ? "no value on the finer mesh" : "a value only on the finer mesh",
            _ when figure.Stays => "does not move",
            (_, null) => "was nothing on the model's own mesh",
            (_, { } share) when Math.Abs(share) < 1.0 => string.Create(inv, $"{Math.Abs(share) * 100.0:G2} % {(share > 0.0 ? "more" : "less")}"),
            (_, _) => string.Create(inv, $"{figure.Finer!.Value / figure.AsGiven!.Value:G2} times what it was"),
        };
    }

    private static List<CheckedMesh> Meshes(CompiledModel model)
    {
        var finer = MeshUncertainty.AtCells(model, 0.5);
        var meshes = new List<CheckedMesh>();

        for (var i = 0; i < model.Fields.Count; i++)
        {
            if (model.Fields[i].Solve is { } plane)
            {
                meshes.Add(new CheckedMesh(
                    i, plane.CellSize * 1e3, GeometryBuilder.BuildGrid(plane).NodeCount, GeometryBuilder.BuildGrid(finer.Fields[i].Solve!).NodeCount));
            }
            else if (model.Fields[i].Solve3D is { } volume)
            {
                meshes.Add(new CheckedMesh(
                    i, volume.CellSize * 1e3, GeometryBuilder3D.BuildGrid(Geometry3D.Of(volume)).NodeCount,
                    GeometryBuilder3D.BuildGrid(Geometry3D.Of(finer.Fields[i].Solve3D!)).NodeCount));
            }
        }

        return meshes;
    }

    private static EinzelException Refused(string path, string constraint, string suggestion) => new(new EinzelError
    {
        Code = ErrorCodes.RegimeInvalid,
        Path = path,
        Constraint = constraint,
        Suggestion = suggestion,
    });
}
