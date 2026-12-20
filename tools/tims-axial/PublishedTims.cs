namespace TimsAxial;

/// <summary>
/// What the trapped ion mobility papers report, read off their plots: the gas along the tunnel
/// (Ridgeway 2018, Fig. 2c to e, on the axis, nonisothermal) and the measured resolving powers of
/// five tuning-mix ions over a fifteenfold range of scan rate (Michelmann 2015, Fig. 3c and d).
/// Read to about 0.5 m/s and to one or two units of resolving power.
/// </summary>
internal static class PublishedTims
{
    /// <summary>The tunnel's bore radius, m.</summary>
    public const double Bore = 0.004;

    /// <summary>
    /// The plateau, mm. The end is Ridgeway's; the length is not stated and is what puts
    /// Michelmann's equation 19 on Michelmann's own theory lines (7.9 to 9.5 mm over eight readings).
    /// </summary>
    public const double PlateauStart = 32.5, PlateauEnd = 41;

    // every 2.5 mm from the tunnel's entrance
    private static readonly double[] Speed =
        [76, 84.9, 90.9, 96.7, 101.9, 106.4, 110.1, 113.1, 115.5, 117.5, 119.2, 120.7, 122.1, 123.5, 124.8, 126.0, 126.9, 127.5, 127.6];

    private static readonly double[] Pressure =
        [2.608, 2.586, 2.565, 2.545, 2.525, 2.506, 2.488, 2.471, 2.454, 2.437, 2.421, 2.405, 2.389, 2.374, 2.358, 2.343, 2.328, 2.312, 2.296];

    private static readonly double[] Kelvin =
        [297.9, 296.7, 296.2, 295.7, 295.3, 295.0, 294.8, 294.6, 294.4, 294.3, 294.2, 294.1, 293.9, 293.8, 293.6, 293.4, 293.3, 293.1, 292.9];

    /// <summary>Reduced mobilities of the five ions, cm^2/(V s).</summary>
    public static readonly double[] Ions = [1.01, 0.828, 0.713, 0.633, 0.573];

    /// <summary>The scan rates, as the figure plots them: beta^(-1/4), beta in V/(m s).</summary>
    public static readonly double[] Scans = [0.0557, 0.0665, 0.0735, 0.0788, 0.0835, 0.0948, 0.1031, 0.1097];

    /// <summary>Entrance pressure, mbar, and the gas speed the authors derive for it, m/s.</summary>
    public static readonly (double Mbar, double Speed)[] Conditions = [(2.9, 160), (3.1, 180)];

    /// <summary>Measured resolving power: condition, ion, scan.</summary>
    public static readonly double[][][] Measured =
    [
        [
            [55, 67, 75, 78, 82, 91, 98, 103],
            [65, 78.5, 87, 91.5, 96, 108, 115.5, 119],
            [70, 85, 95, 102.5, 107.5, 119, 128, 134],
            [75, 92, 101, 108, 113, 128, 138, 144],
            [78, 96.5, 108.5, 115, 121.5, 135, 144.5, 149],
        ],
        [
            [56, 71, 79, 85, 91.5, 102.5, 109, 117.5],
            [66, 83, 94, 100, 105, 119, 129, 137],
            [71, 89, 99.5, 107, 111.5, 129, 140, 148],
            [77, 96.5, 107.5, 115.5, 121, 139, 150.5, 159],
            [81.5, 102, 114.5, 121.5, 128.5, 148.5, 159, 167],
        ],
    ];

    /// <summary>Gas speed (m/s), pressure (mbar) and temperature (K) on the axis, z in mm.</summary>
    public static (double Speed, double Mbar, double Kelvin) Gas(double z)
    {
        var at = Math.Clamp(z / 2.5, 0, Speed.Length - 1 - 1e-9);
        var i = (int)at;
        double Of(double[] a) => a[i] + ((at - i) * (a[i + 1] - a[i]));
        return (Of(Speed), Of(Pressure), Of(Kelvin));
    }

    /// <summary>Mobility at a pressure and temperature, m^2/(V s), from the reduced one.</summary>
    public static double Mobility(double reduced, double mbar, double kelvin) =>
        reduced * 1e-4 * (1013.25 / mbar) * (kelvin / 273.15);

    /// <summary>The resolving power the authors' equation 19 gives, with a 25 mm rising edge.</summary>
    public static double TheirFormula(double reduced, double mbar, double speed, double beta, double plateau, double kelvin = 300)
    {
        var k = Mobility(reduced, mbar, kelvin);
        var transit = Math.Sqrt(2 * plateau / (k * beta));
        return ((speed * transit) - plateau)
            / Math.Sqrt(16 * Math.Log(2) * AxialTims.Diffusion(k, kelvin) * ((0.025 / (2 * speed)) + transit));
    }

    /// <summary>The tunnel's nodes, from 10 mm before it to 12 mm past it.</summary>
    public static double[] Nodes(int intervals) =>
        [.. Enumerable.Range(0, intervals + 1).Select(i => -0.010 + (0.068575 * i / intervals))];

    /// <summary>
    /// The published instrument holding one ion: the field rises from the entrance to a plateau and
    /// falls over 4 mm after it, rounded as the bore rounds it, and the gas has the published
    /// shape scaled so that the middle of the plateau releases the ion at the field the authors
    /// measured.
    /// </summary>
    /// <param name="sharp">The wall's field taken as the axis's, unrounded: the theory's plateau.</param>
    /// <param name="steady">One gas speed, pressure and temperature along the tunnel.</param>
    public static (Tunnel Tunnel, double Field) Instrument(
        double reduced, double mbar, double speed, double start = PlateauStart, bool sharp = false, bool steady = false, int intervals = 1024)
    {
        var x = Nodes(intervals);
        var entrance = Mobility(reduced, mbar, 300);
        var field = 1.3 * speed / entrance;
        var fall = sharp ? 0.05 : 4;
        var wall = x.Select(q =>
        {
            var z = q * 1e3;
            return field * (z <= 0 ? 0 : z < start ? z / start : z <= PlateauEnd ? 1 : Math.Max(0, 1 - ((z - PlateauEnd) / fall)));
        }).ToArray();
        var h = x[1] - x[0];
        // The authors got their speed from the field that releases an ion, as if its mobility were the
        // one at the entrance's pressure. What was measured is that field, so it is what is kept: the
        // gas is as much faster than their speed on the plateau as the ion is more mobile there.
        var plateau = Gas((PlateauStart + PlateauEnd) / 2);
        var faster = Pressure[0] / plateau.Mbar * plateau.Kelvin / 300;
        var gas = x.Select(q => Gas(q * 1e3)).ToArray();
        var v = gas.Select(g => steady ? speed : speed * faster * g.Speed / plateau.Speed).ToArray();
        var kelvin = gas.Select(g => steady ? 300 : g.Kelvin).ToArray();
        var k = gas.Select(g => steady ? entrance : entrance * Pressure[0] / g.Mbar * g.Kelvin / 300).ToArray();
        var d = k.Zip(kelvin, AxialTims.Diffusion).ToArray();
        return (new Tunnel(x, AxialTims.Potential(sharp ? wall : AxialTims.OnAxis(wall, h, Bore), h), v, k, d), field);
    }
    /// <summary>
    /// The analyzer template as the full engine ran it on a ramp of 100 V: m/z 622, one
    /// temperature, the field rising to the tunnel's end or to a plateau over its second half.
    /// </summary>
    /// <param name="plateau">A plateau over the second half, rather than one slope throughout.</param>
    /// <param name="straight">The gas as a straight line between the published end values, which
    /// is what the first runs used, rather than the published curve.</param>
    public static Tunnel Template(bool plateau, bool straight, int intervals)
    {
        const double Length = 0.046575, Volts = 100, OffAxis = 1 - (0.116 / 16); // the cloud's mean r^2 in a parabolic flow
        var x = Nodes(intervals);
        var rise = plateau ? Length / 2 : Length;
        var slope = Volts / (rise * (Length - (rise / 2)));
        var wall = x.Select(q => q <= 0 || q >= Length ? 0 : slope * Math.Min(q, rise)).ToArray();
        var gas = x.Select(q =>
        {
            var z = Math.Clamp(q * 1e3, 0, 45);
            var g = Gas(z);
            return straight ? (Speed: 75 + (55 * z / 45), Mbar: 2.61 - (0.31 * z / 45)) : (g.Speed, g.Mbar);
        }).ToArray();
        var k = gas.Select(g => 0.042802 * 2.6 / g.Mbar).ToArray();
        return new Tunnel(
            x, AxialTims.Potential(AxialTims.OnAxis(wall, x[1] - x[0], Bore), x[1] - x[0]),
            [.. gas.Select(g => g.Speed * OffAxis)], k, [.. k.Select(m => AxialTims.Diffusion(m, 300))]);
    }

    /// <summary>The template's ramps, ms.</summary>
    public static readonly double[] TemplateRamps = [8, 32, 128, 512];

    /// <summary>What the full engine gave for them on 256 intervals, at up to 17 hours a run; zero
    /// where it was not run.</summary>
    public static readonly (string Name, bool Plateau, bool Straight, double[] Engine)[] TemplateRuns =
    [
        ("one slope, straight-line gas", false, true, [21.906, 37.306, 51.124, 66.926]),
        ("one slope, published gas", false, false, [0, 0, 0, 0]),
        ("plateau, straight-line gas", true, true, [20.174, 39.169, 57.028, 74.651]),
        ("plateau, published gas", true, false, [23.208, 0, 0, 0]),
    ];
}
