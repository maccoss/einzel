using System.Globalization;
using TimsAxial;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
switch (args.FirstOrDefault())
{
    case "instrument": Instrument(); return 0;
    case "law": Law(); return 0;
    case "template": Template(); return 0;
    default: Console.Error.WriteLine("usage: tims-axial instrument | law | template   (see README.md)"); return 64;
}

// The model at the published instrument's conditions against what it measured.
static void Instrument()
{
    foreach (var (c, condition) in PublishedTims.Conditions.Index())
    {
        Console.WriteLine($"\n{condition.Mbar} mbar, {condition.Speed} m/s.  beta^(-1/4):        {Row(PublishedTims.Scans, "F4")}");
        double sum = 0, square = 0;
        foreach (var (i, ion) in PublishedTims.Ions.Index())
        {
            var measured = PublishedTims.Measured[c][i];
            var model = Scan(ion, condition.Mbar, condition.Speed);
            Console.WriteLine($"K0 {ion:F3}  measured                     {Row(measured, "F1")}");
            Console.WriteLine($"          model                        {Row(model, "F1")}");
            Console.WriteLine($"          model, plateau 18 mm         {Row(Scan(ion, condition.Mbar, condition.Speed, 23), "F1")}");
            Console.WriteLine($"          sharp plateau, steady gas    {Row(Scan(ion, condition.Mbar, condition.Speed, sharp: true, steady: true), "F1")}");
            Console.WriteLine($"          the authors' formula         {Row([.. PublishedTims.Scans.Select(s => PublishedTims.TheirFormula(ion, condition.Mbar, condition.Speed, Math.Pow(s, -4), 0.0085))], "F1")}");
            foreach (var (a, b) in model.Zip(measured))
            {
                sum += (a / b) - 1;
                square += Math.Pow((a / b) - 1, 2);
            }
        }

        Console.WriteLine($"model over measured: mean {100 * sum / 40:+0.0;-0.0} %, rms {100 * Math.Sqrt(square / 40):F1} %");
    }
}

// Where the fourth-root law holds and where it stops: ramps of 8 ms to 32 s.
static void Law()
{
    double[] ms = [8, 32, 128, 512, 2048, 8192, 32768];
    Console.WriteLine($"ramp, ms                                  {Row(ms, "F0")}");
    foreach (var (name, start, sharp, steady) in new[]
    {
        ("8.5 mm plateau, published gas", 32.5, false, false),
        ("8.5 mm plateau, steady gas", 32.5, false, true),
        ("18 mm plateau, published gas", 23.0, false, false),
        ("18 mm plateau, steady gas", 23.0, false, true),
        ("8.5 mm plateau, sharp, steady gas", 32.5, true, true),
    })
    {
        var t = PublishedTims.Instrument(1.01, 2.9, 160, start, sharp, steady).Tunnel;
        var r = ms.AsParallel().AsOrdered().Select(m => AxialTims.Elute(t, m / 1e3, m / 1e3 / 60000, 0.02, 0.001).ResolvingPower).ToArray();
        Console.WriteLine($"{name,-42}{Row(r, "F1")}");
        Console.WriteLine($"{"  exponent",-42}         {Row([.. r.Skip(1).Zip(r, (b, a) => Math.Log(b / a) / Math.Log(4))], "F3")}");
        Console.WriteLine($"{"  escape over the barrier alone",-42}{Row([.. ms.AsParallel().AsOrdered().Select(m => AxialTims.EscapeLimit(t, m / 1e3))], "F1")}");
    }
}

// The analyzer template's ramps, against the full engine's runs of them.
static void Template()
{
    Console.WriteLine($"{"ramp, ms",-42}{Row(PublishedTims.TemplateRamps, "F0")}   exponent, last step");
    foreach (var (name, plateau, straight, engine) in PublishedTims.TemplateRuns)
    {
        Console.WriteLine($"{name + ": the full engine, 256",-42}{string.Join(" ", engine.Select(e => (e == 0 ? "-" : e.ToString("F2")).PadLeft(8)))}");
        foreach (var intervals in new[] { 256, 1024 })
        {
            var t = PublishedTims.Template(plateau, straight, intervals);
            var r = PublishedTims.TemplateRamps.AsParallel().AsOrdered()
                .Select(m => AxialTims.Elute(t, m / 1e3, m / 1e3 / 40000, 0.025, 0.001).SpreadPower).ToArray();
            Console.WriteLine($"{$"  this model, {intervals}",-42}{Row(r, "F2")}   {Math.Log(r[3] / r[2]) / Math.Log(4):F3}");
        }
    }
}

static double[] Scan(double ion, double mbar, double speed, double start = PublishedTims.PlateauStart, bool sharp = false, bool steady = false)
{
    var (tunnel, field) = PublishedTims.Instrument(ion, mbar, speed, start, sharp, steady);
    return [.. PublishedTims.Scans.AsParallel().AsOrdered().Select(s =>
    {
        var ramp = field / Math.Pow(s, -4);
        return AxialTims.Elute(tunnel, ramp, ramp / 40000, 0.015, 0.001).ResolvingPower;
    })];
}

static string Row(double[] values, string format) => string.Join(" ", values.Select(v => v.ToString(format).PadLeft(8)));
