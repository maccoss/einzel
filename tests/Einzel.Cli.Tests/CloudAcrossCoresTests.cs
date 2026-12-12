using System.Text.Json;

using Einzel.Commands;
using Einzel.Core.Model;
using Einzel.Core.Results;

using Xunit.Abstractions;

namespace Einzel.Cli.Tests;

/// <summary>
/// That a cloud flown on several threads is the cloud flown on one, to the last bit.
/// </summary>
/// <remarks>
/// <para>
/// The expectation is the same flight made the other way: on one thread, in the order of
/// the ions, which is how every cloud here was flown until its flights were handed out to
/// the processors. Nothing about a cloud's result may depend on which thread flew which ion
/// or on which finished first, so every part of it is compared exactly - each ion's fate,
/// surface, time and end point, the arrivals in their order, the loss table, the collision
/// counts, every recorded crossing, and the warnings a caller hears in the order it hears
/// them.
/// </para>
/// <para>
/// The models are chosen to cover what a flight can depend on: a collision stream an ion
/// (gas), a clock an ion (a birth window into a driven field), a record an ion (planes),
/// a solved field whose interpolant keeps what it has worked out by thread (the einzel
/// lens), and ions lost on named electrodes.
/// </para>
/// </remarks>
public sealed class CloudAcrossCoresTests(ITestOutputHelper output)
{
    /// <summary>The cases, by name.</summary>
    public static TheoryData<string> Cases() => new() { "gas", "driven-births", "recorded", "lens", "slit" };

    /// <summary>One thread, three, and every processor give one cloud.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void SeveralThreadsFlyTheCloudOneThreadFlies(string which)
    {
        var model = Model(which);

        var (serial, serialRecord, serialHeard) = Fly(model, 1);

        // The control that the case is of something: the ions do not all end alike.
        Assert.True(
            serial.Events.Select(e => (e.Outcome, e.TimeSeconds, e.Position)).Distinct().Count() > model.Cloud.Ions / 4,
            "the cloud's ions end too much alike for their order to show");

        foreach (var threads in new[] { 3, Environment.ProcessorCount, 64 })
        {
            var (across, acrossRecord, acrossHeard) = Fly(model, threads);

            Assert.Equal(serial.Events.Count, across.Events.Count);

            for (var i = 0; i < serial.Events.Count; i++)
            {
                Assert.Equal(serial.Events[i], across.Events[i]);
                Assert.Equal(serial.Events[i].Position, across.Events[i].Position);
            }

            Assert.Equal(serial.Arrived, across.Arrived);
            Assert.Equal(serial.Remaining, across.Remaining);
            Assert.Equal(serial.Losses, across.Losses);
            Assert.Equal(serial.Collisions, across.Collisions);
            Assert.Equal(serial.ScatteredIons, across.ScatteredIons);
            Assert.Equal(serial.Finished, across.Finished);
            Assert.Equal(serial.Peak?.MeanSeconds, across.Peak?.MeanSeconds);
            Assert.Equal(serial.Peak?.GaussianEquivalentFwhmSeconds, across.Peak?.GaussianEquivalentFwhmSeconds);

            Assert.Equal(serialRecord.Crossings, acrossRecord.Crossings);
            Assert.Equal(serialRecord.TruncatedIons, acrossRecord.TruncatedIons);

            Assert.Equal(serialHeard, acrossHeard);
        }

        output.WriteLine(
            $"{which}: {serial.Events.Count} ions, {serial.Arrived.Count} arrived, {serial.Collisions} collisions, "
            + $"{serialRecord.Crossings.Count} crossings recorded, {serialHeard.Count} warning(s) heard: the same on 1, 3, "
            + $"{Environment.ProcessorCount} and 64 threads");
    }

    /// <summary>
    /// A cloud large enough is flown on every processor without being asked, and a small one
    /// on the calling thread.
    /// </summary>
    [Fact]
    public void ALargeCloudUsesEveryProcessorAndASmallOneTheCallersThread()
    {
        Assert.Equal(Environment.ProcessorCount, FiguresOfMerit.CloudThreads(FiguresOfMerit.FewestIonsAcrossCores));
        Assert.Equal(Environment.ProcessorCount, FiguresOfMerit.CloudThreads(10_000));
        Assert.Equal(1, FiguresOfMerit.CloudThreads(FiguresOfMerit.FewestIonsAcrossCores - 1));
        Assert.Equal(1, FiguresOfMerit.CloudThreads(1));

        FiguresOfMerit.CloudThreadsForTest.Value = 5;

        try
        {
            Assert.Equal(5, FiguresOfMerit.CloudThreads(2));
        }
        finally
        {
            FiguresOfMerit.CloudThreadsForTest.Value = null;
        }
    }

    /// <summary>
    /// The flights really are made on more than one thread when several are allowed, and on
    /// the caller's alone when one is: a cloud says how many threads flew it.
    /// </summary>
    [Fact]
    public void WithSeveralThreadsAllowedSeveralFly()
    {
        var model = Model("lens");

        Assert.Equal(1, Fly(model, 1).Flight.FlightThreads);

        if (Environment.ProcessorCount < 2)
        {
            return;
        }

        // The pool is asked for its threads first, so the count is of the loop and not of
        // how long the pool takes to make one.
        ThreadPool.GetMinThreads(out var workers, out var ports);
        ThreadPool.SetMinThreads(Math.Max(workers, 8), ports);

        try
        {
            Parallel.For(0, 64, _ => Thread.SpinWait(200_000));

            var threads = Fly(model, Math.Min(8, Environment.ProcessorCount)).Flight.FlightThreads;

            output.WriteLine($"64 ions through the einzel lens were flown by {threads} threads");

            Assert.True(threads > 1, $"{threads} thread flew the cloud");
        }
        finally
        {
            ThreadPool.SetMinThreads(workers, ports);
        }
    }

    /// <summary>
    /// A flight that fails fails the cloud with its own exception, and where several fail,
    /// with the first ion's: what a flight on one thread meets, whichever thread failed first.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(16)]
    public void AFailedFlightIsThrownAsItselfAndTheFirstIonsIsTheOneThrown(int threads)
    {
        var model = Model("recorded");

        FiguresOfMerit.CloudThreadsForTest.Value = threads;

        // Ions 150, 90 and 41 fail, and the later two are made to fail sooner in time.
        FiguresOfMerit.BeforeFlightForTest.Value = ion =>
        {
            if (ion == 41)
            {
                Thread.Sleep(30);
            }

            if (ion is 41 or 90 or 150)
            {
                throw new InvalidOperationException($"ion {ion}");
            }
        };

        try
        {
            var thrown = Assert.Throws<InvalidOperationException>(() => FiguresOfMerit.FlyCloud(model));

            Assert.Equal("ion 41", thrown.Message);
        }
        finally
        {
            FiguresOfMerit.CloudThreadsForTest.Value = null;
            FiguresOfMerit.BeforeFlightForTest.Value = null;
        }
    }

    /// <summary>
    /// The bundle a picture draws is flown across cores as a run's cloud is, and is the
    /// one-thread bundle: every path's points and energies, each ion's fate, the stop marks
    /// and the warnings, as one document.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void ThePicturesBundleIsTheOneThreadBundle(string which)
    {
        var root = Path.Combine(Path.GetTempPath(), "einzel-bundle-cores-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(root);

        try
        {
            var path = Path.Combine(root, which + ".json");

            File.WriteAllText(path, Json(which));

            string Drawn(int threads)
            {
                FiguresOfMerit.CloudThreadsForTest.Value = threads;

                try
                {
                    return CommandJson.Write(ViewportCommand.Execute(path, samplesPerPath: 32));
                }
                finally
                {
                    FiguresOfMerit.CloudThreadsForTest.Value = null;
                }
            }

            var serial = Drawn(1);
            var paths = JsonDocument.Parse(serial).RootElement.GetProperty("trajectories");

            // The control that there is a bundle, and not one path drawn many times.
            Assert.True(paths.GetArrayLength() > 16, $"{paths.GetArrayLength()} paths");
            Assert.True(
                paths.EnumerateArray().Select(one => one.GetProperty("pointsMm").EnumerateArray().Last().GetRawText()).Distinct().Count() > paths.GetArrayLength() / 4);

            foreach (var threads in new[] { 3, Environment.ProcessorCount, 64 })
            {
                Assert.Equal(serial, Drawn(threads));
            }

            output.WriteLine($"{which}: {paths.GetArrayLength()} drawn paths, {serial.Length} characters of picture, the same on 1, 3, {Environment.ProcessorCount} and 64 threads");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static (CloudFlight Flight, PlaneRecord Record, List<(string Code, string Message)> Heard) Fly(
        CompiledModel model, int threads)
    {
        var heard = new List<(string, string)>();
        var record = new PlaneRecord();

        FiguresOfMerit.CloudThreadsForTest.Value = threads;

        try
        {
            var flight = FiguresOfMerit.FlyCloud(model, (ValidityWarning w) => heard.Add((w.Code, w.Message)), record);

            return (flight, record, heard);
        }
        finally
        {
            FiguresOfMerit.CloudThreadsForTest.Value = null;
        }
    }

    private static CompiledModel Model(string which)
    {
        var validation = ModelValidator.Validate(JsonSerializer.Deserialize<ModelDocument>(Json(which), Io.ModelJson.Options)!);

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => $"{e.Path}: {e.Constraint}")));

        return validation.Model!;
    }

    private static string Json(string which) =>
        which switch
        {
            "gas" => Beam(
                """ "cloud": { "ions": 96, "seed": 9, "temperature": { "value": 300.0, "unit": "K" } } """,
                transport: """ , "gas": { "model": "langevin", "pressure": { "value": 0.01, "unit": "mbar" }, "temperature": { "value": 300.0, "unit": "K" }, "mass": { "value": 28.0134, "unit": "Da" }, "polarizability": { "value": 1.7403e-30, "unit": "m^3" } } """),
            "recorded" => Beam(
                """ "cloud": { "ions": 160, "seed": 2, "temperature": { "value": 300.0, "unit": "K" }, "birthWindow": { "value": 1.5, "unit": "us" } } """,
                record: "\"record\": { \"planes\": [ "
                    + "{ \"name\": \"near\", \"planePoint\": { \"value\": [10, 0, 0], \"unit\": \"mm\" }, \"normal\": { \"value\": [1, 0, 0] } }, "
                    + "{ \"name\": \"far\", \"planePoint\": { \"value\": [30, 0, 0], \"unit\": \"mm\" }, \"normal\": { \"value\": [1, 0, 0] } } ] },"),
            "driven-births" => Guide,
            "lens" => Edited(Library.DeviceTemplates.Read("einzel-lens"), document =>
                document["source"]!["cloud"] = JsonSerializer.SerializeToNode(new
                {
                    ions = 64,
                    seed = 3,
                    temperature = new { value = 300.0, unit = "K" },
                    transverseSpread = new { value = 1.5, unit = "mm" },
                })),
            "slit" => Edited(ExampleModels.Read("slit-transmission"), document =>
            {
                document["source"]!["cloud"]!["ions"] = 200;
            }),
            _ => throw new ArgumentOutOfRangeException(nameof(which)),
        };

    private static string Edited(string json, Action<System.Text.Json.Nodes.JsonNode> edit)
    {
        var document = System.Text.Json.Nodes.JsonNode.Parse(json)!;

        edit(document);

        return document.ToJsonString();
    }

    private static string Beam(string cloud, string? record = null, string transport = "") => $$"""
        {
          "schemaVersion": "0.28",
          "name": "cores-beam",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.0, 0.0, 0.0], "unit": "mm" },
            "direction": { "value": [1, 0, 0] },
            "accelerationPotential": { "value": 1.0, "unit": "V" },
            {{cloud}}
          },
          "fields": [ { "type": "fieldFree" } ],
          "detector": {
            "planePoint": { "value": [40.0, 0.0, 0.0], "unit": "mm" },
            "normal": { "value": [-1, 0, 0] }
          },
          {{record ?? string.Empty}}
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-09,
            "maximumFlightTime": { "value": 300.0, "unit": "us" }{{transport}}
          }
        }
        """;

    private const string Guide = """
        {
          "schemaVersion": "0.28",
          "name": "cores-guide",
          "ion": { "massToCharge": { "value": 500.0, "unit": "Da" }, "chargeNumber": 1 },
          "source": {
            "position": { "value": [0.4, -0.25, 0.0], "unit": "mm" },
            "direction": { "value": [0, 0, 1] },
            "accelerationPotential": { "value": 5.0, "unit": "V" },
            "cloud": { "ions": 80, "seed": 11, "temperature": { "value": 300.0, "unit": "K" }, "birthWindow": { "value": 1.0, "unit": "us" } }
          },
          "fields": [
            {
              "type": "idealQuadrupoleRf",
              "directPotential": { "value": 4.0, "unit": "V" },
              "driveAmplitude": { "value": 150.0, "unit": "V" },
              "driveFrequency": { "value": 1.0, "unit": "MHz" },
              "inscribedRadius": { "value": 4.0, "unit": "mm" }
            }
          ],
          "detector": {
            "planePoint": { "value": [0.0, 0.0, 20.0], "unit": "mm" },
            "normal": { "value": [0, 0, -1] }
          },
          "transport": {
            "mode": "trajectory",
            "relativeTolerance": 1e-10,
            "maximumFlightTime": { "value": 100.0, "unit": "us" }
          }
        }
        """;
}
