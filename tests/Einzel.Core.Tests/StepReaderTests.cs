using System.Text;

using Einzel.Core.Geometry;

using Xunit;
using Xunit.Abstractions;

namespace Einzel.Core.Tests;

/// <summary>
/// Solids written as STEP files and read back, each against the volume and surface its own
/// formula gives.
/// </summary>
/// <remarks>
/// <para>
/// The files are written by <see cref="StepSolids"/>, which shares no code with the reader.
/// A volume is the sum of the signed volumes under each triangle, so it is right only if the
/// triangles close the solid, cover every face once and all face outward: a face left out, a
/// face divided on the wrong side of its boundary or a face turned inside out each move it
/// by far more than any tolerance here.
/// </para>
/// <para>
/// A curved face is cut into flat triangles with their corners on it, so the volume of a
/// convex solid is under its formula by an amount that goes as the chord tolerance, and that
/// is what is asserted: never over, under by no more than the tolerance allows, and closing
/// on the formula in proportion as the tolerance is tightened.
/// </para>
/// </remarks>
public sealed class StepReaderTests(ITestOutputHelper output)
{
    private static double Volume(double[] c)
    {
        var sum = 0.0;

        for (var i = 0; i < c.Length; i += 9)
        {
            var a = new Vec3(c[i], c[i + 1], c[i + 2]);
            var b = new Vec3(c[i + 3], c[i + 4], c[i + 5]);
            var d = new Vec3(c[i + 6], c[i + 7], c[i + 8]);
            sum += Vec3.Dot(a, Vec3.Cross(b, d));
        }

        return sum / 6.0;
    }

    private static double Area(double[] c)
    {
        var sum = 0.0;

        for (var i = 0; i < c.Length; i += 9)
        {
            var a = new Vec3(c[i], c[i + 1], c[i + 2]);
            var b = new Vec3(c[i + 3], c[i + 4], c[i + 5]);
            var d = new Vec3(c[i + 6], c[i + 7], c[i + 8]);
            sum += Vec3.Cross(b - a, d - a).Length;
        }

        return sum / 2.0;
    }

    /// <summary>
    /// Asserts the triangles are a closed surface all facing one way: every side of a
    /// triangle is the side of exactly one other, run the other way.
    /// </summary>
    private static void Closed(StepPart part)
    {
        var mesh = TriangleMesh.FromTriangles(part.Corners);
        Assert.Equal(0, mesh.OpenEdges);

        var c = part.Corners;
        var sides = new Dictionary<((double, double, double), (double, double, double)), int>();

        for (var i = 0; i < c.Length; i += 9)
        {
            var p = new[] { (c[i], c[i + 1], c[i + 2]), (c[i + 3], c[i + 4], c[i + 5]), (c[i + 6], c[i + 7], c[i + 8]) };

            if (p[0] == p[1] || p[1] == p[2] || p[0] == p[2])
            {
                continue;
            }

            for (var k = 0; k < 3; k++)
            {
                var side = (p[k], p[(k + 1) % 3]);
                sides[side] = sides.GetValueOrDefault(side) + 1;
            }
        }

        foreach (var (side, count) in sides)
        {
            Assert.Equal(1, count);
            Assert.Equal(1, sides.GetValueOrDefault((side.Item2, side.Item1)));
        }
    }

    /// <summary>
    /// The worst a triangle's corners stand off a solid's true surface, and the worst the
    /// middles of its sides do.
    /// </summary>
    private static (double Corner, double Side) Off(double[] c, Func<Vec3, double> surface)
    {
        var corner = 0.0;
        var side = 0.0;

        for (var i = 0; i < c.Length; i += 9)
        {
            var p = new[]
            {
                new Vec3(c[i], c[i + 1], c[i + 2]), new Vec3(c[i + 3], c[i + 4], c[i + 5]), new Vec3(c[i + 6], c[i + 7], c[i + 8]),
            };

            for (var k = 0; k < 3; k++)
            {
                corner = Math.Max(corner, surface(p[k]));
                side = Math.Max(side, surface((p[k] + p[(k + 1) % 3]) * 0.5));
            }
        }

        return (corner, side);
    }

    /// <summary>Reads a solid at three tolerances and holds its volume to its formula at each.</summary>
    /// <param name="name">What the solid is, for the output.</param>
    /// <param name="file">The file.</param>
    /// <param name="exact">The volume its formula gives.</param>
    /// <param name="curved">The area of its curved faces, which is what the triangles fall short over.</param>
    /// <param name="tolerance">The loosest chord tolerance.</param>
    /// <param name="surface">How far a point is from the solid's nearest true surface.</param>
    /// <param name="sign">+1 where flat triangles make the solid smaller, -1 where larger (a hole's wall).</param>
    private void Converges(
        string name,
        byte[] file,
        double exact,
        double curved,
        double tolerance,
        Func<Vec3, double>? surface = null,
        int sign = 1)
    {
        var errors = new double[3];

        for (var k = 0; k < 3; k++)
        {
            var asked = tolerance / Math.Pow(4.0, k);
            var part = StepReader.Read(file, null, asked);
            Closed(part);

            var volume = Volume(part.Corners);
            errors[k] = sign * (exact - volume);
            output.WriteLine(
                $"{name}: tolerance {asked:E2}  {part.Corners.Length / 9,7} triangles  volume {volume:R}  formula {exact:R}  short by {errors[k] / exact:E3}");

            // Never past the formula, and short by no more than a skin as thick as the
            // tolerance over the curved faces - one and a half times, since a flat triangle's
            // middle stands further off than the middles of its sides.
            Assert.InRange(errors[k], -1e-12 * exact, 1.5 * asked * curved);

            if (surface is not null)
            {
                var (corner, side) = Off(part.Corners, surface);
                output.WriteLine($"    corners off the surface by {corner:E2}, middles of sides by {side:E2}");
                Assert.True(corner <= 1e-12 * Math.Cbrt(exact), $"a corner is {corner:E3} off the surface");
                Assert.True(side <= asked * (1 + 1e-9), $"the middle of a side is {side:E3} off the surface, over the {asked:E3} asked");
            }
        }

        // A quarter of the tolerance is a quarter of the shortfall: between three and five.
        Assert.InRange(errors[0] / errors[1], 3.0, 5.4);
        Assert.InRange(errors[1] / errors[2], 3.0, 5.4);
    }

    [Fact]
    public void ABoxIsItsTwelveTriangles()
    {
        var part = StepReader.Read(StepSolids.Box(new Vec3(-1, -2, -3), new Vec3(2, 3, 5)), null, null);

        Closed(part);
        Assert.Equal(12, part.Corners.Length / 9);
        Assert.Equal(6, part.Faces);
        Assert.Equal(3.0 * 5.0 * 8.0, Volume(part.Corners), 12);
        Assert.Equal(2 * ((3.0 * 5.0) + (5.0 * 8.0) + (3.0 * 8.0)), Area(part.Corners), 12);
        Assert.True(part.UnitFromFile);
        Assert.Equal(1.0, part.UnitMeters);
    }

    [Fact]
    public void ARodConvergesOnItsVolume()
    {
        const double R = 10, H = 30;

        Converges(
            "rod",
            StepSolids.Rod(R, H),
            Math.PI * R * R * H,
            2 * Math.PI * R * H,
            0.02,
            p => Math.Min(Math.Abs(Math.Sqrt((p.X * p.X) + (p.Y * p.Y)) - R), Math.Min(Math.Abs(p.Z), Math.Abs(p.Z - H))));
    }

    [Fact]
    public void AStraightFaceIsCutIntoStripsAndNotCrumbs()
    {
        // A rod's side is straight along its length, so nothing is gained by cutting it
        // across: at a tolerance that makes its circles fifty sides (0.02 on a radius of 10 is
        // a chord of 0.1265 rad), the side is a hundred triangles from end to end and each
        // end forty-eight. Triangles cut wherever a side stood off the
        // surface, with nothing to put them in shape first, were thirty thousand.
        var part = StepReader.Read(StepSolids.Rod(10, 30), null, 0.02);

        Assert.Equal(100 + 48 + 48, part.Corners.Length / 9);

        // And a face with a finely divided boundary is not cut finer for it.
        var drilled = StepReader.Read(StepSolids.Drilled(10, 30, 4, 360), null, 0.005);

        output.WriteLine($"rod: {part.Corners.Length / 9} triangles; drilled rod with 720 points round each mouth: {drilled.Corners.Length / 9}");
        Assert.InRange(drilled.Corners.Length / 9, 3000, 4000);
    }

    [Fact]
    public void AConeCutOffConvergesOnItsVolume()
    {
        const double A = 12, B = 5, H = 20;
        var slant = Math.Sqrt((H * H) + ((A - B) * (A - B)));

        Converges(
            "frustum",
            StepSolids.Frustum(A, B, H),
            Math.PI * H * ((A * A) + (A * B) + (B * B)) / 3,
            Math.PI * (A + B) * slant,
            0.02,
            p =>
            {
                var rho = Math.Sqrt((p.X * p.X) + (p.Y * p.Y));
                var cone = Math.Abs(rho - (A + ((B - A) * p.Z / H))) * H / slant;
                return Math.Min(cone, Math.Min(Math.Abs(p.Z), Math.Abs(p.Z - H)));
            });
    }

    [Fact]
    public void AConesHalfAngleIsReadInTheFilesOwnAngleUnit()
    {
        const double A = 12, B = 5, H = 20;

        // The same frustum with its half angle written in degrees, in a file that says so.
        var radians = StepReader.Read(StepSolids.Frustum(A, B, H), null, 0.005);
        var degrees = StepReader.Read(StepSolids.Frustum(A, B, H, Math.PI / 180), null, 0.005);

        Assert.Equal(Volume(radians.Corners), Volume(degrees.Corners), 9);
        Closed(degrees);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWholeConeConvergesOnItsVolume(bool tipAsLoop)
    {
        const double R = 8, H = 15;
        var slant = Math.Sqrt((H * H) + (R * R));

        Converges(
            tipAsLoop ? "cone, tip a boundary of one point" : "cone, tip the end of a seam",
            StepSolids.Cone(R, H, tipAsLoop),
            Math.PI * R * R * H / 3,
            Math.PI * R * slant,
            0.02,
            p =>
            {
                var rho = Math.Sqrt((p.X * p.X) + (p.Y * p.Y));
                return Math.Min(Math.Abs(rho - (R * (1 - (p.Z / H)))) * H / slant, Math.Abs(p.Z));
            });
    }

    [Fact]
    public void ABallConvergesOnItsVolume()
    {
        const double R = 7;

        Converges("ball", StepSolids.Ball(R), 4 * Math.PI * R * R * R / 3, 4 * Math.PI * R * R, 0.02, p => Math.Abs(p.Length - R));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void APartOfABallIsTheSideItsBoundarySays(bool above, bool boundReversed)
    {
        // The two parts a level cuts a ball into have one boundary between them, a circle,
        // and only the way it is run says which part a face is. They are not the same size.
        const double R = 7, Level = 3;
        var height = R - Level;
        var cap = Math.PI * height * height * ((3 * R) - height) / 3;
        var whole = 4 * Math.PI * R * R * R / 3;

        Converges(
            above ? "cap above" : "ball less its cap",
            StepSolids.Cap(R, Level, above, boundReversed),
            above ? cap : whole - cap,
            above ? 2 * Math.PI * R * height : 2 * Math.PI * R * (R + Level),
            0.02,
            p => Math.Min(Math.Abs(p.Length - R), Math.Abs(p.Z - Level)));
    }

    [Fact]
    public void ADonutConvergesOnItsVolume()
    {
        const double R = 12, r = 4;

        Converges(
            "donut",
            StepSolids.Donut(R, r),
            2 * Math.PI * Math.PI * R * r * r,
            4 * Math.PI * Math.PI * R * r,
            0.02,
            p =>
            {
                var rho = Math.Sqrt((p.X * p.X) + (p.Y * p.Y)) - R;
                return Math.Abs(Math.Sqrt((rho * rho) + (p.Z * p.Z)) - r);
            });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APipeBendIsTheQuarterItsBoundariesSay(bool seam)
    {
        // Two circles cut a torus into a quarter and three quarters. With a seam joining them
        // the face's boundary goes round one of the two; without, only the way each circle is
        // run says which.
        const double R = 12, r = 4;

        Converges(
            seam ? "bend, with a seam" : "bend, two boundaries",
            StepSolids.Elbow(R, r, seam),
            Math.PI * Math.PI * R * r * r / 2,
            Math.PI * Math.PI * R * r,
            0.02);
    }

    [Fact]
    public void APlateWithAHoleConvergesOnItsVolume()
    {
        const double W = 40, D = 30, T = 3, Hole = 5;

        // The hole's wall is cut into flats inside the true hole, so the plate is larger.
        Converges(
            "plate with a hole",
            StepSolids.Plate(W, D, T, Hole),
            (W * D * T) - (Math.PI * Hole * Hole * T),
            2 * Math.PI * Hole * T,
            0.01,
            sign: -1);
    }

    [Fact]
    public void ARodDrilledAcrossIsShortByTheHole()
    {
        const double R = 10, H = 30, Hole = 4;

        // What a hole of one radius right across a rod of another takes out: the chord of
        // the rod at each height across the hole, times the hole's own width there.
        var removed = 0.0;
        const int Steps = 20000;

        for (var k = 0; k <= Steps; k++)
        {
            var phi = (-Math.PI / 2) + (Math.PI * k / Steps);
            var weight = k == 0 || k == Steps ? 1 : k % 2 == 1 ? 4 : 2;
            var y = Hole * Math.Sin(phi);
            removed += weight * 4 * Math.Sqrt((R * R) - (y * y)) * Hole * Hole * Math.Cos(phi) * Math.Cos(phi);
        }

        removed *= Math.PI / Steps / 3;

        var whole = Math.PI * R * R * H;
        var last = double.NaN;

        foreach (var pieces in new[] { 90, 180, 360 })
        {
            var part = StepReader.Read(StepSolids.Drilled(R, H, Hole, pieces), null, 0.02 * 90 * 90 / pieces / pieces);
            Closed(part);

            var mesh = TriangleMesh.FromTriangles(part.Corners);
            output.WriteLine(
                $"drilled rod, {pieces} pieces round each mouth: {part.Corners.Length / 9} triangles, volume {Volume(part.Corners):R}, "
                + $"rod less hole {whole - removed:R}");

            // The rod's flats make it smaller and the hole's make it larger; each by its own skin.
            var skin = part.ToleranceMeters * 1.5 * ((2 * Math.PI * R * H) + (2 * Math.PI * Hole * 2 * R))
                + (removed * 2.0 * Math.Pow(Math.PI / pieces, 2));
            var off = Math.Abs(Volume(part.Corners) - (whole - removed));
            Assert.True(off <= skin, $"off by {off:E3}, over the {skin:E3} the tolerance allows");

            // Twice the pieces and a quarter of the tolerance is a quarter of what is left.
            if (!double.IsNaN(last))
            {
                Assert.InRange(last / off, 3.0, 5.4);
            }

            last = off;

            // In the hole is outside the part; beside it is inside.
            Assert.False(mesh.Inside(0, 0, H / 2));
            Assert.False(mesh.Inside(R - 0.5, 0, H / 2));
            Assert.True(mesh.Inside(0, 0, (H / 2) + Hole + 1));
            Assert.True(mesh.Inside(0, R - 0.5, H / 2 + Hole + 0.5));
        }

        // Without the hole taken out the volume would be the whole rod's: out by all of what
        // the hole removes, where at the finest of these it is out by a part in several hundred of it.
        Assert.True(last < 5e-3 * removed);
    }

    [Fact]
    public void AHollowIsTakenOutAndFacesInward()
    {
        const double Side = 20, R = 6;

        var part = StepReader.Read(StepSolids.Hollow(Side, R), null, 0.005);
        var mesh = TriangleMesh.FromTriangles(part.Corners);
        var exact = (Side * Side * Side) - (4 * Math.PI * R * R * R / 3);
        var volume = Volume(part.Corners);

        output.WriteLine($"hollow cube: volume {volume:R}, formula {exact:R}");
        Closed(part);
        Assert.Equal(2, part.Solids);
        Assert.InRange(volume - exact, 0.0, 1.5 * 0.005 * 4 * Math.PI * R * R);
        Assert.False(mesh.Inside(0, 0, 0));
        Assert.True(mesh.Inside(8, 8, 8));
        Assert.False(mesh.Inside(11, 0, 0));
    }

    [Fact]
    public void WithNoToleranceGivenNoCircleHasFewerThanThirtyTwoSides()
    {
        // A small hole in a large plate: a two-thousandth of the plate would cut the hole
        // into a handful of flats, and an aperture is the part of an electrode that matters.
        const double Hole = 0.25;
        var part = StepReader.Read(StepSolids.Plate(400, 300, 3, Hole), null, null);
        var onRim = new HashSet<(double, double)>();

        for (var i = 0; i < part.Corners.Length; i += 3)
        {
            var (x, y, z) = (part.Corners[i], part.Corners[i + 1], part.Corners[i + 2]);

            if (z == 0.0 && Math.Abs(Math.Sqrt((x * x) + (y * y)) - Hole) < 1e-9)
            {
                onRim.Add((x, y));
            }
        }

        Assert.Equal(500.0 / 2000.0, part.ToleranceMeters, 2);
        Assert.Equal(32, onRim.Count);
        Closed(part);
    }

    [Fact]
    public void ATolerancePastWhatCanBeHeldIsRefusedAndNotAttempted()
    {
        // A ball of 7 m asked to a tenth of a micrometer, as a tolerance typed in the wrong
        // unit would be: tens of millions of triangles, refused when the count passes two million.
        var failure = Assert.Throws<FormatException>(() => StepReader.Read(StepSolids.Ball(7), null, 1e-7 * 14 * 2));

        Assert.Contains("2,000,000 triangles", failure.Message, StringComparison.Ordinal);
        Assert.Contains("face #", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LengthsAreInTheFilesOwnUnit()
    {
        var low = new Vec3(0, 0, 0);
        var high = new Vec3(1, 2, 3);

        var millimeters = StepReader.Read(StepSolids.Box(low, high, "mm"), null, null);
        var inches = StepReader.Read(StepSolids.Box(low, high, "inch"), null, null);
        var agreed = StepReader.Read(StepSolids.Box(low, high, "inch"), 0.0254, null);
        var told = StepReader.Read(StepSolids.Box(low, high, "none"), 0.01, null);

        Assert.Equal(1e-3, millimeters.UnitMeters, 15);
        Assert.Equal(6.0, Volume(millimeters.Corners) * 1e9, 9);
        Assert.Equal(0.0254, inches.UnitMeters, 15);
        Assert.Equal(6 * 0.0254 * 0.0254 * 0.0254, Volume(inches.Corners), 15);
        Assert.Equal(inches.Corners, agreed.Corners);
        Assert.False(told.UnitFromFile);
        Assert.Equal(6e-6, Volume(told.Corners), 15);

        // A file that does not say and a model that does not either; and the two disagreeing.
        Assert.Throws<StepUnitException>(() => StepReader.Read(StepSolids.Box(low, high, "none"), null, null));
        var clash = Assert.Throws<FormatException>(() => StepReader.Read(StepSolids.Box(low, high, "mm"), 0.0254, null));
        Assert.Contains("0.001 m", clash.Message, StringComparison.Ordinal);
        Assert.Contains("0.0254 m", clash.Message, StringComparison.Ordinal);
    }

    /// <summary>A part's file of either kind is read in the unit given where it says none, and is not guessed at where neither does.</summary>
    [Fact]
    public void APartsFileThatSaysNoUnitIsReadInTheOneGiven()
    {
        var silent = StepSolids.Box(new Vec3(0, 0, 0), new Vec3(1, 2, 3), "none");

        Assert.Null(PartFile.Read(silent, null));
        Assert.Equal(0.03, PartFile.Read(silent, 0.01)!.MaxZ, 12);
        Assert.Equal(0.003, PartFile.Read(StepSolids.Box(new Vec3(0, 0, 0), new Vec3(1, 2, 3), "mm"), null)!.MaxZ, 12);
    }

    [Fact]
    public void ATightToleranceIsInTheModelsUnitsNotTheFiles()
    {
        // 0.02 mm asked of a file in millimeters is 0.02 of its units; the same part in
        // meters asked the same is cut the same.
        var inMeters = StepReader.Read(StepSolids.Rod(0.010, 0.030), null, 2e-5);
        var inMillimeters = StepReader.Read(StepSolids.Rod(10, 30, "mm"), null, 2e-5);

        Assert.Equal(inMeters.Corners.Length, inMillimeters.Corners.Length);
        Assert.Equal(Volume(inMeters.Corners), Volume(inMillimeters.Corners), 15);
        Assert.Equal(2e-5, inMillimeters.ToleranceMeters, 15);
    }

    [Fact]
    public void WhatIsNotReadIsRefusedByName()
    {
        static string Text(byte[] file) => Encoding.ASCII.GetString(file);
        static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

        var box = Text(StepSolids.Box(Vec3.Zero, new Vec3(1, 1, 1)));

        // A face on a surface that is not read.
        var spline = Assert.Throws<FormatException>(() => StepReader.Read(
            Bytes(System.Text.RegularExpressions.Regex.Replace(box, @"PLANE\('',#\d+\)", "SURFACE_OF_REVOLUTION('',#1,#2)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))),
            null,
            null));
        Assert.Contains("SURFACE_OF_REVOLUTION", spline.Message, StringComparison.Ordinal);
        Assert.Contains("STL", spline.Message, StringComparison.Ordinal);
        Assert.Contains("face #", spline.Message, StringComparison.Ordinal);

        // Parts placed in an assembly.
        var assembly = Assert.Throws<FormatException>(() => StepReader.Read(
            Bytes(box.Replace("ENDSEC;\nEND-ISO", "#9000 = NEXT_ASSEMBLY_USAGE_OCCURRENCE('1','','',#1,#2,$);\nENDSEC;\nEND-ISO", StringComparison.Ordinal)),
            null,
            null));
        Assert.Contains("assembly", assembly.Message, StringComparison.Ordinal);

        // A file of surfaces and no solid.
        var none = Assert.Throws<FormatException>(() => StepReader.Read(
            Bytes(box.Replace("MANIFOLD_SOLID_BREP", "SOMETHING_ELSE", StringComparison.Ordinal)), null, null));
        Assert.Contains("no solid", none.Message, StringComparison.Ordinal);

        // A record referred to and not there, and a file cut short.
        Assert.Throws<FormatException>(() => StepReader.Read(
            Bytes(System.Text.RegularExpressions.Regex.Replace(box, @"#100 = [^;]*;\n", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))), null, null));
        Assert.Throws<FormatException>(() => StepReader.Read(Bytes(box[..(box.Length / 2)]), null, null));

        // A digit gained: the mesh of a part that size was cut finer without end.
        var far = Assert.Throws<FormatException>(() => StepReader.Read(
            Bytes(new System.Text.RegularExpressions.Regex(@"CARTESIAN_POINT\('',\([^,]*,", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5)).Replace(box, "CARTESIAN_POINT('',(2.83E98,", 1)), null, null));
        Assert.Contains("farther than", far.Message, StringComparison.Ordinal);

        // Not a STEP file at all.
        Assert.False(StepReader.Looks("solid box\nfacet normal 0 0 1\n"u8));
        Assert.True(StepReader.Looks(Bytes(box)));
        Assert.Throws<FormatException>(() => StepReader.Read("solid box\n"u8.ToArray(), null, null));
    }

    [Fact]
    public void AFileIsReadHoweverItIsLaidOut()
    {
        var plain = Encoding.ASCII.GetString(StepSolids.Rod(10, 30));

        // The same records with comments between them, broken across lines, in lower-case
        // exponents and with a byte-order mark: all allowed, none changing what is said.
        var data = plain.IndexOf("DATA;", StringComparison.Ordinal);
        var body = plain[data..]
            .Replace(",", " ,\r\n  ", StringComparison.Ordinal)
            .Replace(" = ", "=/* a record */", StringComparison.Ordinal);
        var laidOut = "﻿" + plain[..data] + body;

        var a = StepReader.Read(Encoding.ASCII.GetBytes(plain), null, 0.01);
        var b = StepReader.Read(Encoding.UTF8.GetBytes(laidOut), null, 0.01);

        Assert.Equal(a.Corners, b.Corners);
    }

    /// <summary>
    /// Three lens tubes modeled in a CAD program and written by it, against that program's
    /// own measure of each.
    /// </summary>
    /// <remarks>
    /// The files in <c>Data/solidcraft</c> were written by SolidCraft 0.62.0 from the script
    /// beside them: three tubes of 5 mm bore and 12 mm outer radius, each bore mouth that
    /// faces a gap rounded to 1 mm (a face on a torus) and its outer edge chamfered 1.5 mm
    /// (a face on a cone), and two 3 mm holes drilled right across the middle tube, which
    /// meet its bore and its outside in curves the file writes as B-splines. The volumes and
    /// areas are what SolidCraft's kernel measured on the exact solids, not anything this
    /// engine computed.
    /// </remarks>
    [Theory]
    [InlineData("Entrance", 11127.153962315318, 3869.905765164888, 6)]
    [InlineData("Center", 8596.859792177323, 3356.3065104703237, 12)]
    [InlineData("Exit", 37296.620766718304, 11346.896280708595, 6)]
    public void APartWrittenByACadProgramIsReadToItsOwnMeasure(string name, double volume, double area, int faces)
    {
        var file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "solidcraft", name + ".step"));

        foreach (var tolerance in new[] { 0.02, 0.005 })
        {
            // The file is in millimeters and says so; the tolerance is asked in meters.
            var part = StepReader.Read(file, null, tolerance * 1e-3);
            Closed(part);

            var read = Volume(part.Corners) * 1e9;
            var surface = Area(part.Corners) * 1e6;
            output.WriteLine(
                $"{name}: tolerance {tolerance} mm, {part.Corners.Length / 9} triangles, volume {read:R} mm3 against {volume:R}, "
                + $"area {surface:R} mm2 against {area:R}");

            Assert.True(part.UnitFromFile);
            Assert.Equal(1e-3, part.UnitMeters, 15);
            Assert.Equal(faces, part.Faces);

            // Off by no more than a skin as thick as the tolerance over the whole surface:
            // outside faces cut it smaller and the bore and the holes cut it larger.
            Assert.InRange(read - volume, -1.5 * tolerance * area, 1.5 * tolerance * area);
            Assert.InRange(surface / area, 0.995, 1.0 + 1e-9);
        }
    }

    /// <summary>
    /// A hyperbolic trap rod modeled in a CAD program, whose curved face the file writes as a
    /// B-spline surface, against that program's own measure of it.
    /// </summary>
    /// <remarks>
    /// <c>Data/solidcraft/HypRod.step</c> was written by SolidCraft 0.62.0 from the script
    /// beside it: a spline through seventeen points of the hyperbola x^2 - y^2 = (4 mm)^2,
    /// closed by three straight sides and extruded 37 mm. The volume is what SolidCraft's
    /// kernel measured. The face is also held to the hyperbola itself: at the seventeen
    /// points the spline goes through it exactly, so every corner of the mesh on that face
    /// lies within the spline's own departure from the hyperbola between them.
    /// </remarks>
    [Fact]
    public void AHyperbolicRodOnASplineSurfaceIsReadToItsOwnMeasure()
    {
        const double Volume = 1896.9933078412319;
        var file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "solidcraft", "HypRod.step"));
        var last = double.NaN;

        // Finer than the pieces the curve is cut into whatever is asked, so that the tolerance is what decides.
        foreach (var tolerance in new[] { 0.0008, 0.0002, 0.00005 })
        {
            var part = StepReader.Read(file, null, tolerance * 1e-3);
            Closed(part);

            var read = StepReaderTests.Volume(part.Corners) * 1e9;
            var worst = 0.0;
            var onFace = 0;

            for (var i = 0; i < part.Corners.Length; i += 3)
            {
                var (x, y) = (part.Corners[i] * 1e3, part.Corners[i + 1] * 1e3);

                // The curved face is the only one between the flat back and the two sides.
                if (x < 10.999 && Math.Abs(y) < 3.999)
                {
                    worst = Math.Max(worst, Math.Abs(x - Math.Sqrt(16 + (y * y))));
                    onFace++;
                }
            }

            output.WriteLine(
                $"hyperbolic rod: tolerance {tolerance} mm, {part.Corners.Length / 9} triangles, volume {read:R} mm3 against {Volume:R}, "
                + $"{onFace} corners on the curved face, the worst {worst:E2} mm off the hyperbola");

            Assert.Equal(6, part.Faces);
            Assert.True(onFace > 0);
            Assert.True(worst < 2e-3, $"a corner on the curved face is {worst:E3} mm off the hyperbola");

            // The metal behind a hyperbolic face is convex, so flat triangles with their
            // corners on the face cut inside it and leave the rod smaller: short by no more
            // than a skin as thick as the tolerance on that face, 8.4 mm wide and 37 long.
            Assert.InRange(Volume - read, -1e-9 * Volume, 1.5 * tolerance * 8.4 * 37);

            if (!double.IsNaN(last))
            {
                Assert.InRange(last / (Volume - read), 3.0, 5.4);
            }

            last = Volume - read;
        }
    }

    [Fact]
    public void AFaceOnASplineSurfaceStraightAlongItsFirstNumberFacesOutward()
    {
        // Such a surface is read with its two numbers changed over, which turns it over; the
        // face must be turned back, or it faces into the solid and the volume under it is
        // taken away where it should be added.
        var part = StepReader.Read(StepSolids.BoxWithASplineTop(new Vec3(-1, -2, -3), new Vec3(2, 3, 5)), null, null);

        Closed(part);
        Assert.Equal(3.0 * 5.0 * 8.0, Volume(part.Corners), 10);
    }

    [Fact]
    public void ASplineSurfaceIsTheShapeItsControlPointsMake()
    {
        // A quarter of a cylinder as a rational surface of the second degree round and the
        // first along, which is exact; so every point of it is at the radius, and a point's
        // two numbers found by search are the two it was made from.
        const double R = 5, H = 7;
        var w = Math.Sqrt(0.5);
        Vec3[] ring = [new Vec3(R, 0, 0), new Vec3(R, R, 0), new Vec3(0, R, 0)];
        var points = new Vec3[6];
        var weights = new double[6];

        for (var i = 0; i < 3; i++)
        {
            points[(i * 2) + 0] = ring[i];
            points[(i * 2) + 1] = ring[i] + new Vec3(0, 0, H);
            weights[(i * 2) + 0] = weights[(i * 2) + 1] = i == 1 ? w : 1.0;
        }

        var surface = new StepSplineSurface(2, 1, 3, points, weights, [0, 0, 0, 1, 1, 1], [0, 0, 1, 1]);
        var turned = surface.Transposed();
        var random = new Random(11);
        var worstRadius = 0.0;
        var worstBack = 0.0;

        Assert.True(surface.StraightAlongV);
        Assert.False(surface.StraightAlongU);
        Assert.True(turned.StraightAlongU);

        for (var k = 0; k < 2000; k++)
        {
            var (u, v) = (random.NextDouble(), random.NextDouble());
            var p = surface.At(u, v);
            worstRadius = Math.Max(worstRadius, Math.Abs(Math.Sqrt((p.X * p.X) + (p.Y * p.Y)) - R));
            Assert.True(Math.Abs((v * H) - p.Z) < 1e-12);
            Assert.True((p - turned.At(v, u)).Length < 1e-13);

            // From a start that knows nothing, and from one a previous answer might give.
            foreach (var (nearU, nearV) in new[] { (0.0, 0.0), (random.NextDouble(), random.NextDouble()) })
            {
                var (bu, bv) = surface.Of(p, nearU, nearV);
                worstBack = Math.Max(worstBack, (surface.At(bu, bv) - p).Length);
                Assert.Equal(u, bu, 6);
                Assert.Equal(v, bv, 6);
            }

            // A point off the surface is given the numbers of the point of it underneath.
            var lifted = new Vec3(p.X * 1.01, p.Y * 1.01, p.Z);
            var (lu, lv) = surface.Of(lifted, u, v);
            Assert.Equal(0.01 * R, (surface.At(lu, lv) - lifted).Length, 6);
        }

        output.WriteLine($"quarter cylinder as a spline surface: radius off by {worstRadius:E2}, a point found again to {worstBack:E2}");
        Assert.True(worstRadius < 1e-12);
        Assert.True(worstBack < 1e-9);

        // What does not fit together is refused.
        Assert.Throws<FormatException>(() => new StepSplineSurface(2, 1, 3, points, weights, [0, 0, 0, 1, 1], [0, 0, 1, 1]));
        Assert.Throws<FormatException>(() => new StepSplineSurface(2, 1, 3, points, [1, 1], [0, 0, 0, 1, 1, 1], [0, 0, 1, 1]));
    }

    [Fact]
    public void ARationalSplineQuarterCircleIsFollowedToTheTolerance()
    {
        // A quarter circle as a rational curve of the second degree, which is exact, and is
        // how a CAD program may write an arc it does not call a circle.
        const double R = 5;
        var w = Math.Sqrt(0.5);
        var spline = new StepSpline(
            2,
            [new Vec3(R, 0, 0), new Vec3(R, R, 0), new Vec3(0, R, 0)],
            [1, w, 1],
            [0, 0, 0, 1, 1, 1]);

        foreach (var tolerance in new[] { 1e-2, 1e-3, 1e-4 })
        {
            var forward = spline.Between(new Vec3(R, 0, 0), new Vec3(0, R, 0), true, tolerance);
            var backward = spline.Between(new Vec3(0, R, 0), new Vec3(R, 0, 0), false, tolerance);
            var worst = 0.0;

            for (var i = 0; i < forward.Count; i++)
            {
                Assert.Equal(R, forward[i].Length, 12);

                if (i > 0)
                {
                    worst = Math.Max(worst, R - ((forward[i] + forward[i - 1]) * 0.5).Length);
                    Assert.True(Math.Atan2(forward[i].Y, forward[i].X) > Math.Atan2(forward[i - 1].Y, forward[i - 1].X));
                }
            }

            output.WriteLine($"tolerance {tolerance:E1}: {forward.Count} points, worst chord {worst:E3} off the arc");
            Assert.True(worst <= tolerance);
            Assert.True(worst >= tolerance / 6, "the curve is cut far finer than asked");

            // Run the other way it is the same points in the other order, to the bit.
            backward.Reverse();
            Assert.Equal(forward, backward);
        }
    }
}
