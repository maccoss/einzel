using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

using Einzel.Commands;
using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Fields;
using Einzel.Fields.Solved;
using Einzel.Io;

using Xunit.Abstractions;

namespace Einzel.Library.Tests;

/// <summary>
/// A session that has meshed a geometry makes the mask of the same metal at other potentials
/// from the mesh it holds, and meshes again when anything that places metal has changed
/// (<see cref="HeldMasks"/>).
/// </summary>
/// <remarks>
/// <para>
/// Nothing asserted is a number this engine produced once and had written down. A mask made
/// from a held mesh is compared with the mask the geometry builds directly, value for value;
/// a field is compared with the same model solved with no session in the flow; and whether a
/// geometry was meshed is a count, read through <see cref="PhaseClock"/>.
/// </para>
/// </remarks>
public sealed class HeldMaskTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "einzel-held-masks", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// For every solved element of every shipped template and example: the mask a session
    /// makes from its held mesh is the mask the geometry builds, bit for bit, as declared and
    /// for two other sets of potentials - and the geometry was meshed once for the three.
    /// </summary>
    /// <remarks>
    /// This is what licenses holding a mesh at all: that nothing in a mask but the numbers it
    /// applies depends on what an electrode holds. A builder that chose between two electrodes
    /// by their potentials, or did arithmetic on one, would fail here for the geometry it
    /// did that on. A solve with a printed board is the control: it is not held, and is
    /// meshed every time.
    /// </remarks>
    [Fact]
    public void AMaskMadeFromAHeldMeshIsTheMaskTheGeometryBuilds()
    {
        var held = 0;
        var boards = 0;

        foreach (var (label, json, directory) in Corpus())
        {
            var model = ModelValidator.Validate(ModelJson.Parse(json), null, directory).Model!;

            for (var index = 0; index < model.Fields.Count; index++)
            {
                var element = model.Fields[index];
                var cache = new SolveReuse();

                using var session = cache.Use();
                using var counting = PhaseClock.Read(out var phases);

                if (element.Solve is { } plane)
                {
                    var grid = GeometryBuilder.BuildGrid(plane);

                    foreach (var potentialOf in Potentials<CompiledElectrode>(plane.Electrodes))
                    {
                        Same(
                            $"{label}, field {index}",
                            GeometryBuilder.BuildMask(plane, grid, potentialOf),
                            GeometryBuilder.FineMask(plane, grid, potentialOf));
                    }

                    var board = plane.Electrodes.Any(e => e.Shape == ElectrodeShape.EdgeProfile);

                    Assert.Equal(board ? 3 : 1, phases.Count("mask-build"));
                    Assert.Equal(board ? 0 : 2, cache.Recognized);

                    held += board ? 0 : 1;
                    boards += board ? 1 : 0;
                }
                else if (element.Solve3D is { } volume)
                {
                    var geometry = Volume(volume);
                    var grid = GeometryBuilder3D.BuildGrid(geometry);

                    foreach (var potentialOf in Potentials<CompiledElectrode3D>(volume.Electrodes))
                    {
                        Same(
                            $"{label}, field {index}",
                            GeometryBuilder3D.BuildMask(geometry, grid, potentialOf),
                            GeometryBuilder3D.FineMask(geometry, grid, potentialOf));
                    }

                    Assert.Equal(1, phases.Count("mask-build"));
                    Assert.Equal(2, cache.Recognized);

                    held++;
                }
            }
        }

        output.WriteLine($"{held} solved elements held and made again from their mesh, {boards} with a printed board meshed every time");

        // Both kinds are in what ships, or one half of this tested nothing.
        Assert.True(held > 30, $"{held} held");
        Assert.True(boards > 0, "no element with a printed board");
    }

    /// <summary>
    /// A voltage is not the geometry: any number of builds at other voltages mesh once, and
    /// each field is the one a build with no session solves.
    /// </summary>
    [Fact]
    public void ManyVoltagesMeshAVolumeOnce()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Assert.Equal(1, Meshed(() => Build(Model())));

            foreach (var volts in new[] { 12.5, -40.0, 3.0, 250.0, 0.0 })
            {
                IElectrostaticField? reused = null;

                Assert.Equal(0, Meshed(() => reused = Build(Model(m => Electrode(m, "block")["potential"]!["value"] = volts))));

                var fresh = Fresh(Model(m => Electrode(m, "block")["potential"]!["value"] = volts));
                var worst = Worst(reused!, fresh);

                Assert.True(worst <= 1e-6, $"a field from the held mesh is {worst} V from a fresh solve at {volts} V");
            }
        }

        // And with no session in the flow, every build meshes, and is the solve it was.
        Assert.Null(SolveReuse.Current);
        Assert.Equal(1, Meshed(() => Build(Model())));
        Assert.Equal(1, Meshed(() => Build(Model())));
        Assert.Equal(0, cache.Recognized - 5);
    }

    /// <summary>
    /// Everything that places metal in a volume, each changed alone and by a little: the
    /// geometry is meshed again, and the field is the one a build with no session solves, to
    /// the bit.
    /// </summary>
    /// <remarks>
    /// To the bit, because a geometry not recognized is meshed and solved as it is with no
    /// session; were it answered from the mesh held for the geometry before the edit, the
    /// field would be that geometry's and differ in the volts.
    /// </remarks>
    [Theory]
    [InlineData("a face moved a micrometer")]
    [InlineData("a radius a micrometer larger")]
    [InlineData("a sphere moved a micrometer")]
    [InlineData("a sphere moved a micrometer along x")]
    [InlineData("a hole a micrometer wider")]
    [InlineData("a hole moved a micrometer")]
    [InlineData("a hole removed")]
    [InlineData("a finer cell")]
    [InlineData("a wider domain")]
    [InlineData("a domain a micrometer narrower")]
    [InlineData("a part scaled by a thousandth")]
    [InlineData("a part moved a micrometer")]
    [InlineData("a part turned")]
    [InlineData("a part's file changed")]
    [InlineData("two electrodes in the other order")]
    [InlineData("an electrode removed")]
    public void AnEditThatMovesMetalInAVolumeIsMeshedAgain(string edit)
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Assert.Equal(1, Meshed(() => Build(Model())));

            // The control: the same model again is recognized.
            Assert.Equal(0, Meshed(() => Build(Model())));

            var edited = Model(model => Apply(model, edit));
            IElectrostaticField? after = null;

            Assert.Equal(1, Meshed(() => after = Build(edited)));
            Assert.Equal(0.0, Worst(after!, Fresh(edited)));

            // And the geometry before the edit is still held, and still itself. All but one:
            // a part is the same part only while it is the same surface object, and writing
            // the first file back makes the reader read it again, so that geometry is
            // meshed again though nothing about it differs - the safe side of not knowing.
            IElectrostaticField? before = null;

            Assert.Equal(edit == "a part's file changed" ? 1 : 0, Meshed(() => before = Build(Model())));
            Assert.Equal(0.0, Worst(before!, Fresh(Model())));
        }
    }

    /// <summary>The same in a cross-section.</summary>
    [Theory]
    [InlineData("a face moved a micrometer")]
    [InlineData("a radius a micrometer larger")]
    [InlineData("a disk moved a micrometer")]
    [InlineData("a hole a micrometer wider")]
    [InlineData("a vertex moved a micrometer")]
    [InlineData("a finer cell")]
    [InlineData("a wider domain")]
    [InlineData("a domain a micrometer narrower")]
    [InlineData("axisymmetric")]
    public void AnEditThatMovesMetalInACrossSectionIsMeshedAgain(string edit)
    {
        var cache = new SolveReuse();

        using (cache.Use())
        {
            Assert.Equal(1, Meshed(() => Build(Plane())));
            Assert.Equal(0, Meshed(() => Build(Plane())));

            IElectrostaticField? reused = null;

            Assert.Equal(0, Meshed(() => reused = Build(Plane(m => PlaneElectrode(m, "plate")["potential"]!["value"] = -35.0))));
            Assert.True(Worst(reused!, Fresh(Plane(m => PlaneElectrode(m, "plate")["potential"]!["value"] = -35.0)), plane: true) <= 1e-6);

            var edited = Plane(model => ApplyPlane(model, edit));
            IElectrostaticField? after = null;

            Assert.Equal(1, Meshed(() => after = Build(edited)));
            Assert.Equal(0.0, Worst(after!, Fresh(edited), plane: true));
        }
    }

    /// <summary>
    /// A problem that is exactly one already solved is that solution again and what was made
    /// from it: the same field to the bit, and no continuation made twice.
    /// </summary>
    [Fact]
    public void TheSameProblemAgainIsTheHeldSolutionAndItsContinuation()
    {
        var cache = new SolveReuse();

        using (cache.Use())
        using (PhaseClock.Read(out var phases))
        {
            var first = Build(Model());

            Assert.Equal((1, 0), (cache.Solved, cache.Reused));

            var again = Build(Model());

            Assert.Equal((1, 1), (cache.Solved, cache.Reused));
            Assert.Equal(0.0, Worst(first, again));

            Assert.Equal(2, phases.Count("continuation"));
            Assert.Equal(1, phases.Count("continuation-built"));

            // The build with no session in the flow makes its own, as it always did.
            Assert.Equal(0.0, Worst(again, Fresh(Model())));
            Assert.Equal(2, phases.Count("continuation-built"));

            // Another voltage on one of four electrodes is not in the span of one solution:
            // it is solved, through the held mesh, to the bits a build with no session solves,
            // and its continuation is its own.
            CompiledModel Other() => Model(m => Electrode(m, "block")["potential"]!["value"] = 77.0);

            var other = Build(Other());

            Assert.Equal((2, 1), (cache.Solved, cache.Reused));
            Assert.Equal(3, phases.Count("continuation-built"));
            Assert.Equal(0.0, Worst(other, Fresh(Other())));
            Assert.Equal(4, phases.Count("continuation-built"));

            // And either problem again is its own held solution, with nothing made.
            Assert.Equal(0.0, Worst(other, Build(Other())));
            Assert.Equal(0.0, Worst(first, Build(Model())));
            Assert.Equal((2, 3), (cache.Solved, cache.Reused));
            Assert.Equal(4, phases.Count("continuation-built"));
        }
    }

    /// <summary>
    /// What is kept beside the fields is counted in what is held and let go oldest first.
    /// </summary>
    /// <remarks>
    /// The weights are stated, not allocated: five things each a quarter of the whole
    /// allowance cannot all be held, and the one let go is the one used longest ago.
    /// </remarks>
    [Fact]
    public void WhatIsKeptBesideTheFieldsIsLetGoLeastRecentlyUsedFirst()
    {
        var cache = new SolveReuse();
        var quarter = SolveReuse.NodesHeld / 4 * sizeof(double);
        var keys = Enumerable.Range(0, 5).Select(k => $"key {k}").ToArray();

        static bool Same(string a, string b) => a == b;

        for (var k = 0; k < 4; k++)
        {
            cache.KeepBeside(keys[k], $"value {k}", quarter);
        }

        // Used, so the first is no longer the one used longest ago.
        Assert.True(cache.TryKept<string, string>(keys[0], Same, out var zero));
        Assert.Equal("value 0", zero);

        cache.KeepBeside(keys[4], "value 4", quarter);

        Assert.False(cache.TryKept<string, string>(keys[1], Same, out _));

        foreach (var k in new[] { 0, 2, 3, 4 })
        {
            Assert.True(cache.TryKept<string, string>(keys[k], Same, out var kept), keys[k]);
            Assert.Equal($"value {k}", kept);
        }

        // Too large to hold beside anything is not kept at all.
        cache.KeepBeside("large", "value", quarter + sizeof(double));
        Assert.False(cache.TryKept<string, string>("large", Same, out _));
    }

    /// <summary>
    /// A held mesh is counted in what is held: meshes that together pass the allowance cannot
    /// all be held, and the one let go is the one used longest ago.
    /// </summary>
    /// <remarks>
    /// The weights are stated, as above: each mesh claims two fifths of the allowance,
    /// so two fit and three pass it, while the count of geometries (four) would hold all
    /// three. Only the weight can let one go.
    /// </remarks>
    [Fact]
    public void AHeldMeshIsCountedInWhatIsHeld()
    {
        var cache = new SolveReuse();
        var template = new DirichletMask(new Grid2D(0.0, 0.0, 1e-3, 5, 5));
        var owners = new int[template.BoundaryLength];
        // A plane mask weighs ten node values a node: two fifths of the allowance each.
        var nodes = SolveReuse.NodesHeld / 25;
        var places = Enumerable.Range(0, 3).Select(k => new NamedPlacement(k)).ToArray();

        cache.Hold(places[0], template, owners, nodes, volume: false);
        cache.Hold(places[1], template, owners, nodes, volume: false);

        Assert.NotNull(cache.Recognize(places[0]));
        Assert.NotNull(cache.Recognize(places[1]));

        // Used, so the first is no longer the one used longest ago.
        Assert.NotNull(cache.Recognize(places[0]));

        cache.Hold(places[2], template, owners, nodes, volume: false);

        Assert.Null(cache.Recognize(places[1]));
        Assert.NotNull(cache.Recognize(places[0]));
        Assert.NotNull(cache.Recognize(places[2]));
    }

    /// <summary>A placement that is the same as another only where both carry one number.</summary>
    private sealed class NamedPlacement(int number) : IHeldPlacement
    {
        private readonly int _number = number;

        public bool SamePlaceAs(IHeldPlacement other) => other is NamedPlacement that && that._number == _number;
    }

    private static int Meshed(Action build)
    {
        using var counting = PhaseClock.Read(out var phases);

        build();

        return phases.Count("mask-build");
    }

    private static void Same(string label, DirichletMask built, DirichletMask made)
    {
        Assert.True(built.SameOperatorAs(made), $"{label}: another operator");
        Assert.Equal(built.FixedCount, made.FixedCount);
        Assert.Equal(built.InteriorFixedCount, made.InteriorFixedCount);
        Assert.Equal(built.InteriorGeometryCount, made.InteriorGeometryCount);
        Assert.Equal(built.Cuts?.CutCount ?? 0, made.Cuts?.CutCount ?? 0);
        Assert.Equal(built.Cuts?.SmallestFraction ?? 1.0, made.Cuts?.SmallestFraction ?? 1.0);
        Assert.Equal(built.Cuts is null, made.Cuts is null);

        SameBoundary(label, built, made);
    }

    private static void Same(string label, DirichletMask3D built, DirichletMask3D made)
    {
        Assert.True(((IReusableMask)built).SameOperatorAs(made), $"{label}: another operator");
        Assert.Equal(built.FixedCount, made.FixedCount);
        Assert.Equal(built.InteriorFixedCount, made.InteriorFixedCount);
        Assert.Equal(built.SmallestFeature, made.SmallestFeature);
        Assert.Equal(built.Cuts?.CutCount ?? 0, made.Cuts?.CutCount ?? 0);
        Assert.Equal(built.Cuts?.SmallestFraction ?? 1.0, made.Cuts?.SmallestFraction ?? 1.0);
        Assert.Equal(built.Cuts?.Bytes ?? 0, made.Cuts?.Bytes ?? 0);
        Assert.Equal(built.Cuts is null, made.Cuts is null);

        SameBoundary(label, built, made);
    }

    private static void SameBoundary(string label, IReusableMask built, IReusableMask made)
    {
        Assert.Equal(built.BoundaryLength, made.BoundaryLength);

        var a = new double[built.BoundaryLength];
        var b = new double[made.BoundaryLength];

        built.ReadBoundary(a);
        made.ReadBoundary(b);

        for (var m = 0; m < a.Length; m++)
        {
            if (BitConverter.DoubleToInt64Bits(a[m]) != BitConverter.DoubleToInt64Bits(b[m]))
            {
                Assert.Fail($"{label}: boundary value {m} is {b[m]:R} from the held mesh and {a[m]:R} built");
            }
        }
    }

    /// <summary>As declared, then two patterns no electrode count makes coincide, then as declared again.</summary>
    private static IEnumerable<Func<T, double>?> Potentials<T>(IReadOnlyList<T> electrodes)
        where T : class
    {
        var places = new Dictionary<T, int>(ReferenceEqualityComparer.Instance);

        for (var k = 0; k < electrodes.Count; k++)
        {
            places[electrodes[k]] = k;
        }

        yield return null;
        yield return electrode => (0.37 * ((places[electrode] * 7) % 11)) - 1.9;
        yield return electrode => places[electrode] % 2 == 0 ? -0.0 : 1e-3 * (places[electrode] + 1);
    }

    private IEnumerable<(string Label, string Json, string? Directory)> Corpus()
    {
        foreach (var name in DeviceTemplates.Names())
        {
            yield return ($"template {name}", DeviceTemplates.Read(name), null);
        }

        foreach (var name in ExampleModels.Names)
        {
            var directory = Path.Combine(_root, "examples", name);

            Directory.CreateDirectory(directory);
            ExampleModels.WriteAssets(name, directory);

            yield return ($"example {name}", ExampleModels.Read(name), directory);
        }
    }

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

    private static IElectrostaticField Build(CompiledModel model) => FieldAssembly.BuildReported(model).Field;

    private static IElectrostaticField Fresh(CompiledModel model)
    {
        using var none = SolveReuse.None();

        return FieldAssembly.BuildReported(model).Field;
    }

    /// <summary>The largest difference in potential over a lattice of points off the nodes.</summary>
    private static double Worst(IElectrostaticField a, IElectrostaticField b, bool plane = false)
    {
        var worst = 0.0;

        for (var i = 0; i < 12; i++)
        {
            for (var j = 0; j < 12; j++)
            {
                for (var k = 0; k < (plane ? 1 : 12); k++)
                {
                    var at = new Vec3(
                        1e-3 * (0.61 + (1.23 * i)), 1e-3 * (0.57 + (1.21 * j)), plane ? 0.0 : 1e-3 * (0.53 + (1.19 * k)));

                    var difference = Math.Abs(a.PotentialAt(at) - b.PotentialAt(at));

                    // Not a number where both are, which a comparison would pass over.
                    Assert.False(double.IsNaN(difference));

                    worst = Math.Max(worst, difference);
                }
            }
        }

        return worst;
    }

    private static JsonObject Q(double value, string unit = "mm") => new() { ["value"] = value, ["unit"] = unit };

    private static JsonObject Electrode(JsonNode model, string name) =>
        model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray().Select(e => e!.AsObject()).Single(e => (string?)e["name"] == name);

    private static JsonObject PlaneElectrode(JsonNode model, string name) =>
        model["fields"]![0]!["solve"]!["electrodes"]!.AsArray().Select(e => e!.AsObject()).Single(e => (string?)e["name"] == name);

    /// <summary>A box with a bore, a rod, a bead and a part read from a file, in a grounded cube.</summary>
    private CompiledModel Model(Action<JsonNode>? edit = null, string? part = null)
    {
        var folder = Path.Combine(_root, "volume");

        Directory.CreateDirectory(Path.Combine(folder, "parts"));

        var file = Path.Combine(folder, "parts", "part.stl");
        var stl = part ?? BoxStl(-0.7, -0.7, -0.7, 0.7, 0.7, 0.7);

        if (!File.Exists(file) || File.ReadAllText(file) != stl)
        {
            File.WriteAllText(file, stl);
        }

        var model = new JsonObject
        {
            ["schemaVersion"] = "0.28",
            ["name"] = "held",
            ["ion"] = new JsonObject { ["massToCharge"] = Q(500.0, "Da"), ["chargeNumber"] = 1 },
            ["source"] = new JsonObject
            {
                ["position"] = new JsonObject { ["value"] = new JsonArray(2, 2, 2), ["unit"] = "mm" },
                ["direction"] = new JsonObject { ["value"] = new JsonArray(1, 0, 0) },
                ["accelerationPotential"] = Q(10.0, "V"),
            },
            ["fields"] = new JsonArray(new JsonObject
            {
                ["type"] = "solved3d",
                ["solve3d"] = new JsonObject
                {
                    ["minX"] = Q(0), ["maxX"] = Q(16), ["minY"] = Q(0), ["maxY"] = Q(16), ["minZ"] = Q(0), ["maxZ"] = Q(16),
                    ["cellSize"] = Q(0.5),
                    ["tolerance"] = 1e-10,
                    ["electrodes"] = new JsonArray(
                        new JsonObject
                        {
                            ["name"] = "block", ["shape"] = "box",
                            ["minX"] = Q(6.3), ["maxX"] = Q(8.7), ["minY"] = Q(5.2), ["maxY"] = Q(9.1), ["minZ"] = Q(6.2), ["maxZ"] = Q(10.3),
                            ["potential"] = Q(100.0, "V"),
                            ["subtract"] = new JsonArray(new JsonObject
                            {
                                ["shape"] = "cylinder", ["axis"] = "z",
                                ["centerX"] = Q(7.5), ["centerY"] = Q(7.1), ["radius"] = Q(0.9),
                                ["lower"] = Q(5.8), ["upper"] = Q(10.7),
                            }),
                        },
                        new JsonObject
                        {
                            ["name"] = "rod", ["shape"] = "cylinder", ["axis"] = "z",
                            ["centerX"] = Q(11.3), ["centerY"] = Q(8.2), ["radius"] = Q(1.3),
                            ["lower"] = Q(3.3), ["upper"] = Q(12.7),
                            ["potential"] = Q(-60.0, "V"),
                        },
                        new JsonObject
                        {
                            ["name"] = "bead", ["shape"] = "sphere",
                            ["centerX"] = Q(4.1), ["centerY"] = Q(11.2), ["centerZ"] = Q(4.3), ["radius"] = Q(1.2),
                            ["potential"] = Q(35.0, "V"),
                        },
                        new JsonObject
                        {
                            ["name"] = "part", ["shape"] = "mesh",
                            ["file"] = "parts/part.stl", ["fileUnit"] = "mm",
                            ["offsetX"] = Q(11.2), ["offsetY"] = Q(3.3), ["offsetZ"] = Q(11.1),
                            ["potential"] = Q(-20.0, "V"),
                        }),
                },
            }),
            ["detector"] = new JsonObject
            {
                ["planePoint"] = new JsonObject { ["value"] = new JsonArray(15, 2, 2), ["unit"] = "mm" },
                ["normal"] = new JsonObject { ["value"] = new JsonArray(-1, 0, 0) },
            },
            ["transport"] = new JsonObject
            {
                ["mode"] = "trajectory", ["relativeTolerance"] = 1e-9, ["maximumFlightTime"] = Q(50, "us"),
            },
        };

        edit?.Invoke(model);

        var validation = ModelValidator.Validate(ModelJson.Parse(model.ToJsonString()), null, folder);

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return validation.Model!;
    }

    private void Apply(JsonNode model, string edit)
    {
        const double micrometer = 1e-3;

        var electrodes = model["fields"]![0]!["solve3d"]!["electrodes"]!.AsArray();
        var solve = model["fields"]![0]!["solve3d"]!;

        switch (edit)
        {
            case "a face moved a micrometer":
                Electrode(model, "block")["maxX"]!["value"] = 8.7 + micrometer;
                break;

            case "a radius a micrometer larger":
                Electrode(model, "rod")["radius"]!["value"] = 1.3 + micrometer;
                break;

            case "a sphere moved a micrometer":
                Electrode(model, "bead")["centerZ"]!["value"] = 4.3 + micrometer;
                break;

            // Each axis of a center is its own number, so each is moved somewhere.
            case "a sphere moved a micrometer along x":
                Electrode(model, "bead")["centerX"]!["value"] = 4.1 + micrometer;
                break;

            case "a hole a micrometer wider":
                Electrode(model, "block")["subtract"]![0]!["radius"]!["value"] = 0.9 + micrometer;
                break;

            case "a hole moved a micrometer":
                Electrode(model, "block")["subtract"]![0]!["centerY"]!["value"] = 7.1 + micrometer;
                break;

            case "a hole removed":
                Assert.True(Electrode(model, "block").Remove("subtract"));
                break;

            case "a finer cell":
                solve["cellSize"]!["value"] = 0.25;
                break;

            case "a wider domain":
                solve["maxY"]!["value"] = 16.5;
                break;

            // The same interval count from the same origin, so only the spacing differs.
            case "a domain a micrometer narrower":
                solve["maxY"]!["value"] = 16.0 - micrometer;
                break;

            case "a part scaled by a thousandth":
                Electrode(model, "part")["scale"] = Q(1.001, "1");
                break;

            case "a part moved a micrometer":
                Electrode(model, "part")["offsetY"]!["value"] = 3.3 + micrometer;
                break;

            case "a part turned":
                Electrode(model, "part")["rotate"] = new JsonArray(new JsonObject { ["about"] = "z", ["halfTurns"] = Q(0.05, "1") });
                break;

            case "a part's file changed":
                File.WriteAllText(Path.Combine(_root, "volume", "parts", "part.stl"), BoxStl(-0.7, -0.7, -0.7, 0.7, 0.7, 0.701));
                break;

            case "two electrodes in the other order":
                var rod = Electrode(model, "rod");
                electrodes.Remove(rod);
                electrodes.Insert(0, rod);
                break;

            case "an electrode removed":
                electrodes.Remove(Electrode(model, "bead"));
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(edit));
        }
    }

    /// <summary>A plate with a bore, a rod and an outline, in a grounded square.</summary>
    private static CompiledModel Plane(Action<JsonNode>? edit = null)
    {
        var model = new JsonObject
        {
            ["schemaVersion"] = "0.28",
            ["name"] = "held-plane",
            ["ion"] = new JsonObject { ["massToCharge"] = Q(500.0, "Da"), ["chargeNumber"] = 1 },
            ["source"] = new JsonObject
            {
                ["position"] = new JsonObject { ["value"] = new JsonArray(1, 1, 0), ["unit"] = "mm" },
                ["direction"] = new JsonObject { ["value"] = new JsonArray(1, 0, 0) },
                ["accelerationPotential"] = Q(10.0, "V"),
            },
            ["fields"] = new JsonArray(new JsonObject
            {
                ["type"] = "solved2d",
                ["solve"] = new JsonObject
                {
                    ["minX"] = Q(0), ["maxX"] = Q(16), ["minY"] = Q(0), ["maxY"] = Q(16),
                    ["cellSize"] = Q(0.25),
                    ["tolerance"] = 1e-10,
                    ["electrodes"] = new JsonArray(
                        new JsonObject
                        {
                            ["name"] = "plate", ["shape"] = "rectangle",
                            ["minX"] = Q(3.3), ["maxX"] = Q(7.7), ["minY"] = Q(4.1), ["maxY"] = Q(8.9),
                            ["potential"] = Q(100.0, "V"),
                            ["subtract"] = new JsonArray(new JsonObject
                            {
                                ["shape"] = "disk", ["centerX"] = Q(5.4), ["centerY"] = Q(6.6), ["radius"] = Q(1.1),
                            }),
                        },
                        new JsonObject
                        {
                            ["name"] = "rod", ["shape"] = "disk",
                            ["centerX"] = Q(11.3), ["centerY"] = Q(10.2), ["radius"] = Q(1.3),
                            ["potential"] = Q(-60.0, "V"),
                        },
                        new JsonObject
                        {
                            ["name"] = "wedge", ["shape"] = "polygon",
                            ["vertices"] = new JsonArray(Vertex(9.1, 2.2), Vertex(13.4, 2.6), Vertex(11.2, 5.3)),
                            ["potential"] = Q(35.0, "V"),
                        }),
                },
            }),
            ["detector"] = new JsonObject
            {
                ["planePoint"] = new JsonObject { ["value"] = new JsonArray(15, 1, 0), ["unit"] = "mm" },
                ["normal"] = new JsonObject { ["value"] = new JsonArray(-1, 0, 0) },
            },
            ["transport"] = new JsonObject
            {
                ["mode"] = "trajectory", ["relativeTolerance"] = 1e-9, ["maximumFlightTime"] = Q(50, "us"),
            },
        };

        edit?.Invoke(model);

        var validation = ModelValidator.Validate(ModelJson.Parse(model.ToJsonString()));

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return validation.Model!;
    }

    private static JsonObject Vertex(double x, double y) => new() { ["x"] = Q(x), ["y"] = Q(y) };

    private static void ApplyPlane(JsonNode model, string edit)
    {
        const double micrometer = 1e-3;

        var solve = model["fields"]![0]!["solve"]!;

        switch (edit)
        {
            case "a face moved a micrometer":
                PlaneElectrode(model, "plate")["maxY"]!["value"] = 8.9 + micrometer;
                break;

            case "a radius a micrometer larger":
                PlaneElectrode(model, "rod")["radius"]!["value"] = 1.3 + micrometer;
                break;

            case "a disk moved a micrometer":
                PlaneElectrode(model, "rod")["centerX"]!["value"] = 11.3 + micrometer;
                break;

            case "a hole a micrometer wider":
                PlaneElectrode(model, "plate")["subtract"]![0]!["radius"]!["value"] = 1.1 + micrometer;
                break;

            case "a vertex moved a micrometer":
                PlaneElectrode(model, "wedge")["vertices"]![2]!["y"]!["value"] = 5.3 + micrometer;
                break;

            case "a finer cell":
                solve["cellSize"]!["value"] = 0.125;
                break;

            case "a wider domain":
                solve["maxX"]!["value"] = 16.5;
                break;

            // The same interval count from the same origin, so only the spacing differs.
            case "a domain a micrometer narrower":
                solve["maxX"]!["value"] = 16.0 - micrometer;
                break;

            case "axisymmetric":
                solve["symmetry"] = "cylindrical";
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(edit));
        }
    }

    private static string BoxStl(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        double[][] p =
        [
            [x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0],
            [x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1],
        ];

        int[][] faces =
        [
            [0, 2, 1], [0, 3, 2], [4, 5, 6], [4, 6, 7],
            [0, 1, 5], [0, 5, 4], [2, 3, 7], [2, 7, 6],
            [1, 2, 6], [1, 6, 5], [3, 0, 4], [3, 4, 7],
        ];

        var text = new StringBuilder("solid part\n");

        foreach (var face in faces)
        {
            text.Append(" facet normal 0 0 0\n  outer loop\n");

            foreach (var corner in face)
            {
                text.Append(CultureInfo.InvariantCulture, $"   vertex {p[corner][0]:R} {p[corner][1]:R} {p[corner][2]:R}\n");
            }

            text.Append("  endloop\n endfacet\n");
        }

        return text.Append("endsolid part\n").ToString();
    }
}
