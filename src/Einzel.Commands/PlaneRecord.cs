using System.Globalization;

using Einzel.Core.Model;
using Einzel.Transport;
using Einzel.Transport.Integration;

namespace Einzel.Commands;

/// <summary>One ion crossing one recording plane, by the plane's name.</summary>
/// <param name="Ion">The ion's index in the cloud, from zero; zero for a model with no cloud.</param>
/// <param name="Plane">The plane, by the name the model gives it.</param>
/// <param name="Crossing">Which of this ion's crossings of this plane it is, from one.</param>
/// <param name="TimeSeconds">When, in seconds from launch.</param>
/// <param name="State">Where the ion was and how it was moving, on the plane.</param>
/// <param name="Direction">Plus one along the plane's normal, minus one against it.</param>
public sealed record IonCrossing(int Ion, string Plane, int Crossing, double TimeSeconds, PhaseState State, int Direction);

/// <summary>What a run recorded at one plane, over every ion flown.</summary>
/// <remarks>
/// Counted over both directions and measured one direction at a time: an ion that passes a
/// plane on its way into a mirror and again on its way out is two populations at two times,
/// and one mean over both describes neither.
/// </remarks>
public sealed record PlaneRecordJson
{
    /// <summary>The plane's name.</summary>
    public required string Name { get; init; }

    /// <summary>How many crossings were recorded, in either direction.</summary>
    public required int Crossings { get; init; }

    /// <summary>How many ions crossed it at least once.</summary>
    public required int Ions { get; init; }

    /// <summary>The crossings along the plane's normal; absent where there were none.</summary>
    public PlaneDirectionJson? AlongNormal { get; init; }

    /// <summary>The crossings against the plane's normal; absent where there were none.</summary>
    public PlaneDirectionJson? AgainstNormal { get; init; }

    /// <summary>
    /// How many ions crossed planes so often that their record was stopped; zero where every
    /// crossing was kept. Where it is not zero, the counts here are of what was recorded.
    /// </summary>
    public int TruncatedIons { get; init; }
}

/// <summary>The crossings of one plane in one direction.</summary>
/// <remarks>
/// A mean and a spread, and a spread absent where there is nothing to take one of: one
/// crossing has no spread. Zero is a real spread, so an absence is not written as one.
/// </remarks>
public sealed record PlaneDirectionJson
{
    /// <summary>How many crossings.</summary>
    public required int Crossings { get; init; }

    /// <summary>How many ions made them.</summary>
    public required int Ions { get; init; }

    /// <summary>The mean time of a crossing, in microseconds.</summary>
    public required double MeanTimeUs { get; init; }

    /// <summary>The standard deviation of the crossing times, in microseconds.</summary>
    public double? TimeSpreadUs { get; init; }

    /// <summary>The mean position of a crossing, in millimeters.</summary>
    public required IReadOnlyList<double> MeanPositionMm { get; init; }

    /// <summary>The root-mean-square distance of the crossings from their mean position, in millimeters.</summary>
    public double? PositionSpreadMm { get; init; }

    /// <summary>The mean kinetic energy at a crossing, in electronvolts.</summary>
    public required double MeanEnergyEv { get; init; }

    /// <summary>The standard deviation of the kinetic energies, in electronvolts.</summary>
    public double? EnergySpreadEv { get; init; }
}

/// <summary>The crossings a flight of several ions recorded, gathered as it flies.</summary>
public sealed class PlaneRecord
{
    private readonly List<IonCrossing> _crossings = [];

    /// <summary>Every crossing, ion by ion and in the order each ion made them.</summary>
    public IReadOnlyList<IonCrossing> Crossings => _crossings;

    /// <summary>How many ions reached the most crossings one flight keeps.</summary>
    public int TruncatedIons { get; private set; }

    /// <summary>A recorder for one ion's flight; null where the model declares no plane.</summary>
    internal static PlaneCrossings? For(CompiledModel model) =>
        model.RecordingPlanes.Count == 0
            ? null
            : new PlaneCrossings([.. model.RecordingPlanes.Select(plane => (plane.Point, plane.Normal))]);

    /// <summary>Takes what one ion's flight recorded.</summary>
    /// <param name="model">The compiled model, for the planes' names.</param>
    /// <param name="ion">The ion's index in the cloud.</param>
    /// <param name="flown">What its flight recorded, or null where nothing was to be.</param>
    /// <param name="bornSeconds">
    /// When the ion was born on the instrument's clock, which its crossings are then timed
    /// on: a flight keeps time from its own start.
    /// </param>
    internal void Take(CompiledModel model, int ion, PlaneCrossings? flown, double bornSeconds = 0.0)
    {
        if (flown is null)
        {
            return;
        }

        Span<int> seen = stackalloc int[Math.Min(flown.Count, 256)];
        var counted = flown.Count <= 256 ? seen : new int[flown.Count];

        foreach (var crossing in flown.Crossings)
        {
            _crossings.Add(new IonCrossing(
                ion, model.RecordingPlanes[crossing.Plane].Name, ++counted[crossing.Plane],
                bornSeconds + crossing.TimeSeconds, crossing.State, crossing.Direction));
        }

        if (flown.Truncated)
        {
            TruncatedIons++;
        }
    }

    /// <summary>The kinetic energy of an ion in a state, in electronvolts.</summary>
    internal static double EnergyEv(IonSpecies species, in PhaseState state)
    {
        var speed = state.Speed;

        return 0.5 * species.MassSi * speed * speed / IonSpecies.ElementaryChargeSi;
    }

    /// <summary>One summary a declared plane, in the order the model declares them.</summary>
    internal IReadOnlyList<PlaneRecordJson> Summarize(CompiledModel model, IonSpecies species)
    {
        var summaries = new List<PlaneRecordJson>(model.RecordingPlanes.Count);

        foreach (var plane in model.RecordingPlanes)
        {
            var at = _crossings.Where(c => string.Equals(c.Plane, plane.Name, StringComparison.Ordinal)).ToList();

            summaries.Add(new PlaneRecordJson
            {
                Name = plane.Name,
                Crossings = at.Count,
                Ions = at.Select(c => c.Ion).Distinct().Count(),
                AlongNormal = OneWay([.. at.Where(c => c.Direction > 0)], species),
                AgainstNormal = OneWay([.. at.Where(c => c.Direction < 0)], species),
                TruncatedIons = TruncatedIons,
            });
        }

        return summaries;
    }

    private static PlaneDirectionJson? OneWay(List<IonCrossing> at, IonSpecies species)
    {
        var n = at.Count;

        if (n == 0)
        {
            return null;
        }

        var time = at.Average(c => c.TimeSeconds);
        var x = at.Average(c => c.State.Position.X);
        var y = at.Average(c => c.State.Position.Y);
        var z = at.Average(c => c.State.Position.Z);
        var energy = at.Average(c => EnergyEv(species, c.State));

        double Deviation(Func<IonCrossing, double> from) => Math.Sqrt(at.Sum(c => from(c) * from(c)) / (n - 1));

        return new PlaneDirectionJson
        {
            Crossings = n,
            Ions = at.Select(c => c.Ion).Distinct().Count(),
            MeanTimeUs = time * 1e6,
            TimeSpreadUs = n < 2 ? null : Deviation(c => c.TimeSeconds - time) * 1e6,
            MeanPositionMm = [x * 1e3, y * 1e3, z * 1e3],
            PositionSpreadMm = n < 2
                ? null
                : Math.Sqrt(at.Sum(c =>
                {
                    var dx = c.State.Position.X - x;
                    var dy = c.State.Position.Y - y;
                    var dz = c.State.Position.Z - z;
                    return (dx * dx) + (dy * dy) + (dz * dz);
                }) / n) * 1e3,
            MeanEnergyEv = energy,
            EnergySpreadEv = n < 2 ? null : Deviation(c => EnergyEv(species, c.State) - energy),
        };
    }

    /// <summary>The header of the crossings table.</summary>
    internal const string CsvHeader =
        "plane,ion,crossing,direction,time_us,x_mm,y_mm,z_mm,vx_m_per_s,vy_m_per_s,vz_m_per_s,kinetic_energy_eV,charge";

    /// <summary>Every crossing as a row, numbers written so that they read back to the same value.</summary>
    internal IEnumerable<string> CsvRows(IonSpecies species)
    {
        yield return CsvHeader;

        foreach (var c in _crossings)
        {
            yield return string.Create(
                CultureInfo.InvariantCulture,
                $"{Csv.Field(c.Plane)},{c.Ion},{c.Crossing},{c.Direction},{c.TimeSeconds * 1e6:R},"
                + $"{c.State.Position.X * 1e3:R},{c.State.Position.Y * 1e3:R},{c.State.Position.Z * 1e3:R},"
                + $"{c.State.Velocity.X:R},{c.State.Velocity.Y:R},{c.State.Velocity.Z:R},{EnergyEv(species, c.State):R},"
                + $"{Math.Round(species.ChargeSi / IonSpecies.ElementaryChargeSi):F0}");
        }
    }
}
