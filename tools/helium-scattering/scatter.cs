#:property TreatWarningsAsErrors=false
#:property GenerateDocumentationFile=false
#:property Nullable=disable
#:property PublishAot=false
// How strongly a helium atom scatters off a peptide-sized molecule, by the speed at which they meet.
//
//     dotnet run -c Release scatter.cs -- <collisions a row> [lj|exp] [atom|peptide]
//
// The molecule is 36 atoms of 13.5 Da and 37 of 1 Da on a compact branched chain, 524 Da, six of them, each turned at
// random for every collision. The helium meets every atom through the 12-6 potential used to compute helium mobilities
// (Mesleh et al. 1996: 1.34 meV and 3.043 A for C, N and O, 0.65 meV and 2.38 A for H), or with the same wells and an exponential wall.
// "rigid" holds the shape, turning not allowed; "springy" joins neighbors by springs of 30 eV/A^2, about a C-C stretch,
// and starts them at 300 K. Rows are the areas a rigid sphere would need for the same loss of forward momentum and for the same
// sideways kick, and the share of the energy of the meeting left after it.
// "atom" is the check: one atom fixed, against the tabulated Lennard-Jones collision integral at 300 K.
using System.Runtime.CompilerServices;

const double Ev = 9.64853e-3, Kt = 0.0258520 * Ev, Helium = 4.002602, Reach = 15.0;
var shots = int.Parse(args[0]);
var exponential = args.Contains("exp");
var springs = 30.0;

if (args.Contains("atom"))
{
    // Speeds from g^5 exp(-g^2/g0^2), the weight mobility gives them, so the mean over shots is the collision integral.
    var one = new Molecule([[0, 0, 0]], [1e9], [1.34e-3], [3.043], []);
    var sums = Sum(shots, i =>
    {
        var r = new Random(i);
        var x = -Math.Log((1 - r.NextDouble()) * (1 - r.NextDouble()) * (1 - r.NextDouble()));
        return Shot(one, r, Math.Sqrt(x * 2 * Kt / Helium), false, 9.0);
    });
    var area = Math.PI * 81.0;
    Console.WriteLine($"one atom at 300 K: {area * sums[0] / shots:F2} +/- {area * Error(sums, shots):F2} A^2; "
        + $"tabulated 0.667 x pi x 3.043^2 = {0.667 * Math.PI * 3.043 * 3.043:F2} for 12-6");
    return;
}

var molecules = Enumerable.Range(0, 6).Select(k => Build(new Random(100 + k))).ToArray();
Console.WriteLine("km/s  molecule   forward momentum   sideways   energy left");
foreach (var speed in (double[])[1.4, 3, 6, 10])
{
    foreach (var springy in (bool[])[false, true])
    {
        var s = Sum(shots, i => Shot(molecules[i % 6], new Random((i * 7919) + (int)(speed * 10)), speed * 0.01, springy, Reach));
        var area = Math.PI * Reach * Reach;
        Console.WriteLine($"{speed,4:F1}  {(springy ? "springy" : "rigid"),-8} {area * s[0] / shots,8:F1} +/- {area * Error(s, shots):F1}"
            + $"   {1.5 * area * s[1] / shots,8:F1}      {s[2] / s[0]:F2}");
    }
}

static double Error(double[] s, int n) => Math.Sqrt(((s[3] / n) - Math.Pow(s[0] / n, 2)) / n);

static double[] Sum(int n, Func<int, (double Forward, double Sideways, double Energy)> shot)
{
    var total = new double[4];
    Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = 8 }, () => new double[4], (i, _, a) =>
    {
        var (f, s, e) = shot(i);
        a[0] += f; a[1] += s; a[2] += f * e; a[3] += f * f;
        return a;
    }, a => { lock (total) { for (var k = 0; k < 4; k++) { total[k] += a[k]; } } });
    return total;
}

// One collision in the frame of the center of mass, by velocity Verlet: how much of the forward momentum is gone, the
// square of the sideways momentum, and the energy left, each as a share of what came in.
(double, double, double) Shot(Molecule g, Random r, double speed, bool springy, double reach)
{
    int n = g.Mass.Length;
    var turn = Turn(r);
    double[] x = new double[3 * n], v = new double[3 * n], f = new double[3 * n], push = new double[3];
    var mass = g.Mass.Sum();

    for (var i = 0; i < 3 * n; i++)
    {
        x[i] = Enumerable.Range(0, 3).Sum(k => turn[i % 3, k] * g.At[i / 3][k]);
    }

    if (springy)
    {
        var drift = new double[3];
        for (var i = 0; i < 3 * n; i++)
        {
            v[i] = Normal(r) * Math.Sqrt(Kt / g.Mass[i / 3]);
            drift[i % 3] += g.Mass[i / 3] * v[i] / mass;
        }
        for (var i = 0; i < 3 * n; i++) { v[i] -= drift[i % 3]; }
    }

    double b = reach * Math.Sqrt(r.NextDouble()), way = 2 * Math.PI * r.NextDouble(), into = speed * mass / (mass + Helium);
    double[] h = [b * Math.Cos(way), b * Math.Sin(way), -reach - 1], w = [0, 0, into], body = [0, 0, into - speed];
    if (springy) { for (var i = 2; i < 3 * n; i += 3) { v[i] += body[2]; } }

    var dt = Math.Min(springy ? 0.35 : 0.5, 0.02 / speed);
    Force();

    for (var step = 0; step < 400_000; step++)
    {
        for (var k = 0; k < 3; k++) { w[k] += 0.5 * dt * push[k] / Helium; h[k] += dt * w[k]; }

        if (springy)
        {
            for (var i = 0; i < 3 * n; i++) { v[i] += 0.5 * dt * f[i] / g.Mass[i / 3]; x[i] += dt * v[i]; }
        }
        else
        {
            for (var k = 0; k < 3; k++) { body[k] -= 0.5 * dt * push[k] / mass; }
            for (var i = 0; i < 3 * n; i++) { x[i] += dt * body[i % 3]; }
        }

        Force();
        for (var k = 0; k < 3; k++) { w[k] += 0.5 * dt * push[k] / Helium; }

        if (springy) { for (var i = 0; i < 3 * n; i++) { v[i] += 0.5 * dt * f[i] / g.Mass[i / 3]; } }
        else { for (var k = 0; k < 3; k++) { body[k] -= 0.5 * dt * push[k] / mass; } }

        if ((h[0] * h[0]) + (h[1] * h[1]) + (h[2] * h[2]) > (reach + 2.5) * (reach + 2.5)
            && (h[0] * w[0]) + (h[1] * w[1]) + (h[2] * w[2]) > 0) { break; }
    }

    var sideways = (w[0] * w[0]) + (w[1] * w[1]);
    return (1 - (w[2] / into), sideways / (into * into), (sideways + (w[2] * w[2])) / (into * into));

    void Force()
    {
        Array.Clear(f);
        Array.Clear(push);
        for (var i = 0; i < n; i++)
        {
            double dx = h[0] - x[3 * i], dy = h[1] - x[(3 * i) + 1], dz = h[2] - x[(3 * i) + 2], d2 = (dx * dx) + (dy * dy) + (dz * dz);
            if (d2 < 144) { Add(i, -1, Meeting(d2, g.Well[i] * Ev, g.Size[i]), dx, dy, dz); }
        }
        if (!springy) { return; }
        foreach (var (i, j, length, stiffness) in g.Springs)
        {
            double dx = x[3 * i] - x[3 * j], dy = x[(3 * i) + 1] - x[(3 * j) + 1], dz = x[(3 * i) + 2] - x[(3 * j) + 2];
            var d = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
            Add(j, i, -stiffness * Ev * (d - length) / d, dx, dy, dz);
        }
    }

    // The force over the distance, along (dx, dy, dz), on atom "on" or the helium, and its opposite on atom "from".
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Add(int from, int on, double size, double dx, double dy, double dz)
    {
        if (on < 0) { push[0] += size * dx; push[1] += size * dy; push[2] += size * dz; }
        else { f[3 * on] += size * dx; f[(3 * on) + 1] += size * dy; f[(3 * on) + 2] += size * dz; }
        f[3 * from] -= size * dx; f[(3 * from) + 1] -= size * dy; f[(3 * from) + 2] -= size * dz;
    }
}

double Meeting(double d2, double well, double size)
{
    var s6 = Math.Pow(size * size / d2, 3);
    if (!exponential) { return 24 * well * ((2 * s6 * s6) - s6) / d2; }

    // The exp-6 potential with a steepness of 13.5, which gives the 12-6 its long range; inside its own summit, the wall alone.
    double d = Math.Sqrt(d2), rest = size * Math.Pow(2, 1.0 / 6), scale = well * 6 / (1 - (6 / 13.5));
    var wall = Math.Exp(13.5 * (1 - (d / rest))) / rest;
    return scale * (d < 0.35 * rest ? wall : wall - (Math.Pow(rest / d, 6) / d)) / d;
}

Molecule Build(Random r)
{
    var at = new List<double[]> { new double[3] };
    var on = new List<int> { -1 };

    while (at.Count < 36)
    {
        double[] best = null;
        double least = double.MaxValue;
        int from = 0;
        for (var t = 0; t < 60; t++)
        {
            var i = Math.Max(0, at.Count - 1 - r.Next(3));
            var p = Step(at[i], 1.5, r);
            if (!at.Select((q, j) => j == i || Apart(p, q) >= (on[i] == j || on[j] == i ? 2.4 : 3.2)).All(ok => ok)) { continue; }
            var cost = p.Sum(c => c * c) + (r.NextDouble() * 18);
            if (cost < least) { (least, best, from) = (cost, p, i); }
        }
        if (best is null)
        {
            from = r.Next(at.Count);
            best = Step(at[from], 1.5, r);
            if (at.Where((q, j) => j != from).Any(q => Apart(best, q) < 2.4)) { continue; }
        }
        at.Add(best);
        on.Add(from);
    }

    for (var t = 0; at.Count < 73 && t < 200_000; t++)
    {
        var i = r.Next(36);
        var p = Step(at[i], 1.05, r);
        if (at.Where((q, j) => j != i).All(q => Apart(p, q) >= 1.65)) { at.Add(p); on.Add(i); }
    }

    var n = at.Count;
    double[] Of(double heavy, double light) => [.. Enumerable.Range(0, n).Select(i => i < 36 ? heavy : light)];
    var mass = Of(13.52, 1.008);
    double[] middle = [.. Enumerable.Range(0, 3).Select(k => at.Select((p, i) => p[k] * mass[i]).Sum() / mass.Sum())];
    var bonds = new List<(int, int, double, double)>();

    for (var i = 0; i < n; i++)
    {
        for (var k = 0; k < 3; k++) { at[i][k] -= middle[k]; }
    }
    for (var i = 1; i < n; i++)
    {
        for (var j = 0; j < i; j++)
        {
            // Bonds; the angles between them, as weaker springs across; and a weak hold on whatever is near, which folds it.
            var d = Apart(at[i], at[j]);
            var share = on[i] == j ? 1 : on[i] == on[j] || on[on[i]] == j ? 0.15 : d < 4.5 ? 0.005 : 0;
            if (share > 0) { bonds.Add((i, j, d, springs * share)); }
        }
    }

    return new([.. at], mass, Of(1.34e-3, 0.65e-3), Of(3.043, 2.38), [.. bonds]);
}

static double[] Step(double[] from, double length, Random r)
{
    double c = (2 * r.NextDouble()) - 1, s = Math.Sqrt(1 - (c * c)), a = 2 * Math.PI * r.NextDouble();
    return [from[0] + (length * s * Math.Cos(a)), from[1] + (length * s * Math.Sin(a)), from[2] + (length * c)];
}

static double Apart(double[] a, double[] b) =>
    Math.Sqrt(((a[0] - b[0]) * (a[0] - b[0])) + ((a[1] - b[1]) * (a[1] - b[1])) + ((a[2] - b[2]) * (a[2] - b[2])));

static double Normal(Random r) => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());

static double[,] Turn(Random r)
{
    double u = r.NextDouble(), p = 2 * Math.PI * r.NextDouble(), t = 2 * Math.PI * r.NextDouble();
    double a = Math.Sqrt(1 - u) * Math.Sin(p), b = Math.Sqrt(1 - u) * Math.Cos(p), c = Math.Sqrt(u) * Math.Sin(t), d = Math.Sqrt(u) * Math.Cos(t);
    return new[,]
    {
        { 1 - (2 * ((b * b) + (c * c))), 2 * ((a * b) - (c * d)), 2 * ((a * c) + (b * d)) },
        { 2 * ((a * b) + (c * d)), 1 - (2 * ((a * a) + (c * c))), 2 * ((b * c) - (a * d)) },
        { 2 * ((a * c) - (b * d)), 2 * ((b * c) + (a * d)), 1 - (2 * ((a * a) + (b * b))) },
    };
}

internal sealed record Molecule(double[][] At, double[] Mass, double[] Well, double[] Size, (int, int, double, double)[] Springs);
