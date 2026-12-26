using Einzel.Core.Model;
using Einzel.Fields.Solved;

namespace Einzel.Fields.Tests;

/// <summary>
/// The volume twin of <see cref="StagedWithoutDriveTests"/>: a volume that switches between DC states
/// and has no drive has no period, where it used to be given one of a second.
/// </summary>
public sealed class StagedWithoutDrive3DTests
{
    private static CompiledElectrode3D Plate(double potential, params CompiledTap[] taps) =>
        new()
        {
            Name = "plate", Shape = Electrode3DShape.Box,
            MinX = -4.0e-3, MinY = -1.0e-3, MinZ = -4.0e-3,
            MaxX = 4.0e-3, MaxY = 1.0e-3, MaxZ = 4.0e-3,
            Potential = potential, Taps = taps,
        };

    /// <summary>Infinite with no drive, and the drive's own with one, which is the control.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StagesHaveTheDrivesPeriodOrNone(bool isDriven)
    {
        CompiledTap[] taps = isDriven ? [new CompiledTap(0, 100.0, 0.0)] : [];
        var hold = new CompiledStage3D("hold", 10.0e-6, [Plate(60.0, taps)]);
        var ramp = new CompiledStage3D("ramp", 10.0e-6, [Plate(60.0, taps)]) { EndElectrodes = [Plate(0.0, taps)] };

        var (field, _) = GeometryBuilder3D.BuildField(
            new Geometry3D(-8.0e-3, -8.0e-3, -8.0e-3, 8.0e-3, 8.0e-3, 8.0e-3, 1.0e-3, [hold.Electrodes[0]], 1e-10)
            {
                Drives = isDriven ? [new CompiledDrive(1.0e6, DriveWaveform.Sinusoid, 0.5)] : [],
                Stages = [hold, ramp],
            });

        var driven = Assert.IsType<DrivenSolvedField>(field);

        Assert.True(driven.HasRamp);
        Assert.Equal(isDriven ? 1.0e-6 : double.PositiveInfinity, driven.ShortestPeriodSeconds);
    }
}
