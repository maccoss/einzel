using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Fields.Solved;
using Einzel.Io;
using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// No shipped model lets its mesh sample a face two disagreeing conductors share, and the ones
/// whose conductors meet a grounded face of the domain are exactly the ones measured.
/// </summary>
/// <remarks>
/// <para>
/// Every device template and every corpus example, every solved element, through the same
/// detector the geometry builders run before a solve. The survey that wrote this test found
/// all of them clean between electrodes once <c>astral-3d</c> had moved its foil mesh, which is
/// the state worth keeping: a template edit that lands a shared face on a node is a coin toss
/// nobody would see, because no refinement ladder can.
/// </para>
/// <para>
/// <b>The control is what makes a clean sweep mean anything.</b> <c>astral-3d</c> with its
/// mesh shift taken out has to trip, and on exactly the 180 stencil arms the survey found -
/// three shared foil faces on node planes, four plates, fifteen nodes across each stripe - and
/// on no node, since the stripe is thinner than a cell and holds none. A detector that asked
/// only about nodes, which is how this check was first specified, reports that case clean.
/// </para>
/// <para>
/// <b>The grounded boundary is pinned rather than cleared.</b> Once a grounded face counted as a
/// conductor at zero volts, seventeen shipped solved elements tripped - ring stacks run out to
/// the grounded outer wall, a Paul trap's ring truncated at it, the einzel lens's center tube,
/// a Kingdon wire's ends, and two mirrors whose end cap is a plate with no thickness lying in
/// the grounded edge. Moving only the face on the wall by 1e-7 of the domain's extent either
/// way leaves every figure of fifteen of them bit-identical, and every potential more than three
/// cells from the wall; for the two mirrors it decided whether the cap was in the solve at all.
/// <b>The two mirrors are cleared</b>: their cap is written as an edge profile, which is the
/// same solve to the bit and has no face to round.
/// </para>
/// <para>
/// <b>Seven more templates and five examples carry their electrodes a cell past the wall</b>,
/// which is what the warning advises and is the same solve to the bit
/// (<see cref="CarriedPastTheWallTheSolveIsTheOneItWas"/>): the Kingdon trap and the three TIMS
/// templates are cleared by it. The funnels and the traveling-wave guide were left with
/// three or four nodes each, where a ring's side face crosses the wall on a line of nodes.
/// </para>
/// <para>
/// <b>Those are cleared by moving the mesh a tenth of a cell</b> (<c>meshShift</c> in each
/// document, as <c>astral-3d</c> has <c>meshShiftZ</c>), which is a different solve and moved
/// their numbers; the changelog has what moved.
/// <see cref="WithItsMeshShiftRemovedARingStackTrips"/> is the control: with the shift taken
/// out, each trips on exactly the nodes it did.
/// The two Paul trap examples, whose ring is a rectangle, carry it a cell past the wall and
/// solve and fly as they did, to the bit. The Paul trap template's ring is an outline:
/// carried past the wall it trips on nothing and solves about 1.7e-15 V of a volt
/// differently, which moved edges its holed variants publish within their own scatter, so it
/// was carried past only once those were measured again (the changelog has what moved). The
/// einzel lens came last: its warning was kept for the first tutorial to teach a reader to
/// clear, and a newcomer's first solve should have nothing to say. So the list is pinned
/// empty, and a new trip fails until somebody measures it.
/// </para>
/// </remarks>
public sealed class SharedFaceCorpusTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>
    /// Every shipped solved element with nodes on a grounded face of its domain lying on a
    /// conductor that holds something other than zero volts, and how many - as measured.
    /// </summary>
    private static readonly Dictionary<string, int> AgainstTheGroundedWall = new(StringComparer.Ordinal)
    {
    };

    /// <summary>The templates whose electrodes are carried past a grounded wall, and what each tripped flush with it.</summary>
    /// <remarks>
    /// The three ring stacks are counted on their shifted mesh, where no side face lies on a
    /// column of nodes: flush they trip on two or three nodes fewer than they did before the
    /// shift, and carried past on none.
    /// </remarks>
    public static TheoryData<string, int, int> CarriedPast => new()
    {
        { "einzel-lens", 148, 0 },
        { "kingdon-trap", 2, 0 },
        { "tims-analyzer", 373, 0 },
        { "tims-front-end", 105, 0 },
        { "tims-tandem", 187, 0 },
        { "ion-funnel", 76, 0 },
        { "pnnl-ion-funnel", 233, 0 },
        { "travelling-wave-guide", 175, 0 },
    };

    /// <summary>
    /// Carrying an electrode a cell past the grounded wall it ended on is the same solve: every
    /// node of every channel's potential is what it was with the electrode flush, to the bit.
    /// </summary>
    /// <remarks>
    /// The flush geometry is rebuilt here by cutting each rectangle back to the solve's own
    /// bounds, which is how the templates wrote it. Within the face slack a node on a flush
    /// face was already the conductor's, so carrying the conductor past changes which side of
    /// a rule the node is on and not what it holds; no arm from a free node reaches the wall
    /// through the conductor either. The count of nodes the detector finds is what changes.
    /// </remarks>
    [Theory]
    [MemberData(nameof(CarriedPast))]
    public void CarriedPastTheWallTheSolveIsTheOneItWas(string template, int flushTrips, int carriedTrips)
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read(template))).Model!;
        var solve = model.Fields[FieldIndex(model)].Solve!;
        var cut = 0;

        CompiledElectrode Flush(CompiledElectrode e)
        {
            if (e.Shape != ElectrodeShape.Rectangle
                || (e.MinX >= solve.MinX && e.MaxX <= solve.MaxX && e.MaxY <= solve.MaxY))
            {
                return e;
            }

            cut++;

            return e with
            {
                MinX = Math.Max(e.MinX, solve.MinX),
                MaxX = Math.Min(e.MaxX, solve.MaxX),
                MaxY = Math.Min(e.MaxY, solve.MaxY),
            };
        }

        var flush = solve with { Electrodes = [.. solve.Electrodes.Select(Flush)] };
        var grid = GeometryBuilder.BuildGrid(solve);

        Assert.True(cut > 0, $"no electrode of {template} runs past its solve");
        Assert.Equal(flushTrips, GeometryBuilder.NodesOnSharedFaces(flush, grid)?.BoundaryNodes ?? 0);
        Assert.Equal(carriedTrips, GeometryBuilder.NodesOnSharedFaces(solve, grid)?.BoundaryNodes ?? 0);

        var carried = GeometryBuilder.SolveChannels(solve);
        var was = GeometryBuilder.SolveChannels(flush);

        Assert.Equal(was.Count, carried.Count);

        var differing = 0;
        long nodes = 0;

        for (var channel = 0; channel < was.Count; channel++)
        {
            var a = carried[channel].Potential.Values;
            var b = was[channel].Potential.Values;

            Assert.Equal(b.Length, a.Length);
            Assert.Equal(was[channel].Report.Cycles, carried[channel].Report.Cycles);

            for (var n = 0; n < a.Length; n++)
            {
                differing += a[n] == b[n] ? 0 : 1;
            }

            nodes += a.Length;
        }

        output.WriteLine(
            $"{template}: {cut} electrodes carried past the wall, {was.Count} channel(s), {nodes} node values, {differing} differ; "
            + $"{flushTrips} nodes on the wall flush, {carriedTrips} carried past");

        Assert.Equal(0, differing);
    }

    private readonly string _assets = Path.Combine(
        Path.GetTempPath(), "einzel-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_assets))
        {
            Directory.Delete(_assets, recursive: true);
        }
    }

    [Fact]
    public void NoShippedModelSamplesAFaceTwoElectrodesShare()
    {
        var (inspected, findings) = Survey();

        output.WriteLine($"{inspected} solved elements inspected");

        // A sweep that inspected nothing would pass; the corpus has dozens of solved elements.
        Assert.True(inspected > 30, $"only {inspected} solved elements were inspected");

        Assert.Empty(findings
            .Where(f => f.Value.Nodes + f.Value.Arms > 0)
            .Select(f => $"{f.Key}: {f.Value.ToWarning().Message}"));
    }

    [Fact]
    public void TheShippedModelsAgainstAGroundedFaceAreTheOnesMeasured()
    {
        var (_, findings) = Survey();

        var found = findings
            .Where(f => f.Value.BoundaryNodes > 0)
            .ToDictionary(f => f.Key, f => f.Value.BoundaryNodes, StringComparer.Ordinal);

        foreach (var (label, count) in found.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{label}: {count}");
        }

        Assert.Equal(
            AgainstTheGroundedWall.OrderBy(f => f.Key, StringComparer.Ordinal),
            found.OrderBy(f => f.Key, StringComparer.Ordinal));
    }

    /// <summary>
    /// The survey's reading of the harmless kind, on the lens: the center tube's outer face is
    /// flush with the grounded wall, and moving that face alone a hair short of the wall or a
    /// hair past it flips the edge nodes between zero and 500 V and changes the flight time not
    /// at all.
    /// </summary>
    /// <remarks>
    /// Only the face on the wall moves, which is the one thing moving the domain face would
    /// change relative to the conductor - without the domain's interval count jumping when an
    /// extent is an exact power of two cells, which moving the domain itself does.
    /// </remarks>
    [Fact]
    public void TheLensDoesNotSeeItsCoin()
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read("einzel-lens"))).Model!;
        var index = FieldIndex(model);
        var solve = model.Fields[index].Solve!;
        var nudge = 1e-7 * (solve.MaxY - solve.MinY);

        // Flush with the wall and a nudge from it; the template itself ends a cell past.
        CompiledModel Moved(double by) => With(model, index, solve with
        {
            Electrodes = [.. solve.Electrodes.Select(e => e.Name == "centre" ? e with { MaxY = solve.MaxY + by } : e)],
        });

        var grid = GeometryBuilder.BuildGrid(solve);
        var j = grid.CountY - 1;
        var i = (int)Math.Round((0.048 - grid.OriginX) / grid.SpacingX);

        Assert.Equal(0.0, GeometryBuilder.BuildMask(Moved(-nudge).Fields[index].Solve!, grid).ValueAt(i, j));
        Assert.Equal(500.0, GeometryBuilder.BuildMask(Moved(+nudge).Fields[index].Solve!, grid).ValueAt(i, j));

        var flight = FiguresOfMerit.Evaluator("flightTime", report: _ => { });
        var (shipped, short_, past) = (flight(model), flight(Moved(-nudge)), flight(Moved(+nudge)));

        output.WriteLine($"flight time {shipped:R} s shipped, {short_:R} short of the wall, {past:R} past it");

        Assert.NotNull(shipped);
        Assert.Equal(shipped, short_);
        Assert.Equal(shipped, past);
    }

    /// <summary>
    /// And the kind that matters, which is why the mirrors' end cap is no longer written this
    /// way: a plate with no thickness lying in the grounded edge is in the solve only through
    /// the edge nodes it holds - and 1e-7 of the domain's extent outside the edge, it is not in
    /// the solve at all.
    /// </summary>
    /// <remarks>
    /// The two mirror templates wrote their cap as such a rectangle, in the same expression as
    /// the domain's edge, so the arithmetic landed on the side with a cap and the warning was
    /// what said the cap existed on the last bit. They write it as an edge profile now - the
    /// cap is the edge - which is the same solve to the bit, carries no warning and has no
    /// position to be a rounding out. The rectangle is rebuilt here to keep the reason on
    /// record: just inside the edge it is a cut surface and the flight is the shipped one;
    /// just outside it the ion is never reflected to the detector.
    /// </remarks>
    [Theory]
    [InlineData("planar-mirror-pair")]
    [InlineData("astral-mirror")]
    public void AMirrorCapIsTheEdgeAndNotAPlateLyingInIt(string template)
    {
        var model = ModelValidator.Validate(ModelJson.Parse(DeviceTemplates.Read(template))).Model!;
        var index = FieldIndex(model);
        var solve = model.Fields[index].Solve!;
        var cap = solve.Electrodes.Single(e => e.Name == "cap");
        var nudge = 1e-7 * (solve.MaxX - solve.MinX);

        // As shipped: an edge profile on the left edge, and nothing for the detector to find.
        Assert.Equal(ElectrodeShape.EdgeProfile, cap.Shape);
        Assert.Equal(GridEdge.Left, cap.Edge);
        Assert.Null(GeometryBuilder.NodesOnSharedFaces(solve, GeometryBuilder.BuildGrid(solve)));

        // As it was written: a rectangle of no thickness at the edge, holding what the cap holds.
        CompiledModel Plate(double by) => With(model, index, solve with
        {
            Electrodes =
            [
                .. solve.Electrodes.Where(e => e.Name != "cap"),
                new CompiledElectrode
                {
                    Name = "cap",
                    Shape = ElectrodeShape.Rectangle,
                    MinX = solve.MinX + by,
                    MaxX = solve.MinX + by,
                    MinY = solve.MinY,
                    MaxY = solve.MaxY,
                    Potential = cap.ProfileAt(0.0),
                    Taps = [],
                },
            ],
        });

        var flight = FiguresOfMerit.Evaluator("flightTime", report: _ => { });
        var transmission = FiguresOfMerit.Evaluator("transmission", ions: 1, report: _ => { });

        var (shipped, onEdge) = (flight(model), flight(Plate(0.0)));
        var (inside, outside) = (transmission(Plate(+nudge)), transmission(Plate(-nudge)));

        output.WriteLine(
            $"{template}: flight {shipped:R} s as an edge profile, {onEdge:R} s as a plate on the edge; "
            + $"transmission {inside} with the plate just inside the edge, {outside} just outside");

        // The same solve to the bit, so the same flight to the bit.
        Assert.NotNull(shipped);
        Assert.Equal(shipped, onEdge);
        Assert.NotNull(GeometryBuilder.NodesOnSharedFaces(
            Plate(0.0).Fields[index].Solve!, GeometryBuilder.BuildGrid(solve)));

        Assert.Equal(1.0, inside);
        Assert.Equal(0.0, outside);
    }

    /// <summary>
    /// The control for the three ring stacks: with <c>meshShift</c> set to nothing, each has a
    /// ring's side face on a column of nodes where it crosses the grounded outer wall - and the
    /// funnel its first ring's inner face on a row where it crosses the entrance wall - and
    /// trips on exactly those nodes. As shipped, none.
    /// </summary>
    /// <remarks>
    /// The counts are arithmetic on the documents. A mesh rounds its interval count up to a
    /// power of two, so the funnel's columns are 52 mm / 256 apart and land on a ring face
    /// (every 2 mm, and 0.5 mm after) at 6.5, 26 and 32.5 mm; the guide's are 28 mm / 512
    /// apart and land on a face at 7, 14 and 21 mm; the PNNL funnel's are 114 mm / 512 apart
    /// from -2 mm and land at 26.5, 55 and 83.5 mm. The funnel's fourth is (0, 12) mm, and
    /// the funnel with its drive off has three because its first ring then holds nothing.
    /// </remarks>
    [Theory]
    [InlineData("template", "ion-funnel", 4)]
    [InlineData("template", "pnnl-ion-funnel", 3)]
    [InlineData("template", "travelling-wave-guide", 3)]
    [InlineData("example", "ion-funnel-rf", 4)]
    [InlineData("example", "ion-funnel-no-rf", 3)]
    [InlineData("example", "travelling-wave-guide", 3)]
    [InlineData("example", "travelling-wave-capture", 3)]
    public void WithItsMeshShiftRemovedARingStackTrips(string kind, string name, int unshifted)
    {
        var document = ModelJson.Parse(kind == "template" ? DeviceTemplates.Read(name) : ExampleModels.Read(name));

        static int Trips(ModelDocument d)
        {
            var validation = ModelValidator.Validate(d);
            Assert.True(validation.IsValid, validation.IsValid ? string.Empty : validation.Errors[0].Constraint);

            var solve = validation.Model!.Fields.Single(f => f.Solve is not null).Solve!;

            return GeometryBuilder.NodesOnSharedFaces(solve, GeometryBuilder.BuildGrid(solve))?.BoundaryNodes ?? 0;
        }

        var parameters = new Dictionary<string, ParameterDocument>(document.Parameters!, StringComparer.Ordinal);
        Assert.NotNull(parameters["meshShift"].Expression);
        parameters["meshShift"] = parameters["meshShift"] with { Expression = "0 * cellSize" };

        var (shipped, without) = (Trips(document), Trips(document with { Parameters = parameters }));

        output.WriteLine($"{kind} {name}: {shipped} nodes on a grounded wall as shipped, {without} with the mesh shift removed");

        Assert.Equal(0, shipped);
        Assert.Equal(unshifted, without);
    }

    [Fact]
    public void TheAstralWithItsMeshShiftRemovedTrips()
    {
        var document = ModelJson.Parse(DeviceTemplates.Read("astral-3d"));
        var parameters = new Dictionary<string, ParameterDocument>(document.Parameters!, StringComparer.Ordinal);
        parameters["meshShiftZ"] = parameters["meshShiftZ"] with { Value = 0.0 };

        var validation = ModelValidator.Validate(document with { Parameters = parameters });
        Assert.True(validation.IsValid);

        var solve = validation.Model!.Fields.Single(f => f.Solve3D is not null).Solve3D!;
        var geometry = Volume(solve);
        var found = GeometryBuilder3D.NodesOnSharedFaces(geometry, GeometryBuilder3D.BuildGrid(geometry));

        Assert.NotNull(found);
        output.WriteLine(found.ToWarning().Message);

        Assert.Equal(0, found.Nodes);
        Assert.Equal(180, found.Arms);
        Assert.StartsWith("foil", found.First, StringComparison.Ordinal);
    }

    private (int Inspected, Dictionary<string, SharedFaceNodes> Findings) Survey()
    {
        var inspected = 0;
        var findings = new Dictionary<string, SharedFaceNodes>(StringComparer.Ordinal);

        foreach (var name in DeviceTemplates.Names())
        {
            inspected += Inspect($"template {name}", DeviceTemplates.Read(name), null, findings);
        }

        foreach (var name in ExampleModels.Names)
        {
            var directory = Path.Combine(_assets, name);
            Directory.CreateDirectory(directory);
            ExampleModels.WriteAssets(name, directory);
            inspected += Inspect($"example {name}", ExampleModels.Read(name), directory, findings);
        }

        return (inspected, findings);
    }

    private static int Inspect(
        string label, string json, string? directory, Dictionary<string, SharedFaceNodes> findings)
    {
        var validation = ModelValidator.Validate(ModelJson.Parse(json), null, directory);

        Assert.True(
            validation.IsValid,
            $"{label}: {(validation.IsValid ? string.Empty : validation.Errors[0].Constraint)}");

        var inspected = 0;

        for (var index = 0; index < validation.Model!.Fields.Count; index++)
        {
            var element = validation.Model.Fields[index];
            SharedFaceNodes? found;

            if (element.Solve is { } plane)
            {
                found = GeometryBuilder.NodesOnSharedFaces(plane, GeometryBuilder.BuildGrid(plane));
            }
            else if (element.Solve3D is { } volume)
            {
                var geometry = Volume(volume);
                found = GeometryBuilder3D.NodesOnSharedFaces(geometry, GeometryBuilder3D.BuildGrid(geometry));
            }
            else
            {
                continue;
            }

            inspected++;

            if (found is not null)
            {
                findings[$"{label}, field {index}"] = found;
            }
        }

        return inspected;
    }

    private static int FieldIndex(CompiledModel model) =>
        model.Fields.ToList().FindIndex(f => f.Solve is not null);

    private static CompiledModel With(CompiledModel model, int index, CompiledSolvedField solve) => model with
    {
        Fields = [.. model.Fields.Select((f, k) => k == index ? f with { Solve = solve } : f)],
    };

    private static Geometry3D Volume(CompiledSolvedField3D solve) => new(
        solve.MinX, solve.MinY, solve.MinZ,
        solve.MaxX, solve.MaxY, solve.MaxZ,
        solve.CellSize, solve.Electrodes, solve.Tolerance)
    {
        Drives = solve.Drives,
        Stages = solve.Stages,
        Faces = Geometry3D.FacesOf(solve.Faces),
        ReflectAboutX = solve.ReflectAboutX,
    };
}
