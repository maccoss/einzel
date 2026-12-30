using System.Buffers;

namespace Einzel.Core.Model;

/// <summary>The shapes a three-dimensional electrode can take.</summary>
/// <remarks>
/// <para>
/// A box is a plate, a segment wall or a housing; a cylinder is a rod, a tube or a ring; a
/// sphere is a bead or a rounded end; a prism is any outline given a length, which is how a
/// hyperbolic quadrupole rod with a slot cut through it is written. A device that needs
/// another is a fair reason to add one, and a device that needs arbitrary geometry is what
/// mesh import is for.
/// </para>
/// <para>
/// <b><see cref="Revolve"/> is the fifth, and the C-trap is why.</b> A curved quadrupole's
/// rods are a shaped cross-section swept round an arc - the same profile a linear trap
/// extrudes along a line, bent. With no such primitive the template modeled each rod as a
/// chain of overlapping spheres, which needed nothing new because <c>repeat</c> binds an
/// index and <c>cosPi</c>/<c>sinPi</c> place a bead anywhere. That is the shape of mistake
/// LIB-1 exists to catch: the abstraction was missing and the expedient hid it, at the cost
/// of a rod whose surface scalloped by 13.6 percent of its own radius.
/// </para>
/// </remarks>
public enum Electrode3DShape
{
    /// <summary>An axis-aligned rectangular box.</summary>
    Box,

    /// <summary>A sphere.</summary>
    Sphere,

    /// <summary>A capped cylinder along one coordinate axis.</summary>
    Cylinder,

    /// <summary>
    /// A closed outline extruded along one axis between two ends: a rod of any
    /// cross-section, a slotted hyperbolic quadrupole rod cut into axial sections, a
    /// wedge. The two-dimensional polygon, given a length.
    /// </summary>
    Prism,

    /// <summary>
    /// A closed outline revolved about one axis through an arc: a bent rod of any
    /// cross-section, a toroidal electrode, a ring of shaped section. The same
    /// two-dimensional polygon <see cref="Prism"/> takes, given a turn instead of a length.
    /// </summary>
    Revolve,

    /// <summary>
    /// A closed surface of triangles read from a file: a shape drawn in a CAD program and
    /// exported, where the others are typed.
    /// </summary>
    Mesh,
}

/// <summary>Which coordinate axis a cylinder runs along.</summary>
public enum CylinderAxis
{
    /// <summary>Along x.</summary>
    X,

    /// <summary>Along y.</summary>
    Y,

    /// <summary>Along z.</summary>
    Z,
}

/// <summary>A three-dimensional electrode, validated and reduced to SI.</summary>
/// <remarks>
/// One record with a shape discriminator rather than a hierarchy, for the same
/// reason the two-dimensional one is: an unknown or misspelled shape produces a
/// single clear error naming the permitted values, instead of a deserializer
/// exception naming a .NET type nobody has heard of.
/// </remarks>
public sealed record CompiledElectrode3D : IHeldElectrode
{
    /// <summary>Whether ions pass through it: an ideal grid, which holds a potential and stops nothing.</summary>
    public bool Transparent { get; init; }

    /// <summary>A name, used in reporting and as the basis-field label.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// Shapes cut out of this electrode: where one of them is, there is no metal.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A plate with a hole in it, a block with a bore, a slot. Each is a box, a sphere or a
    /// cylinder - the convex primitives, for which the stretch of a segment inside is one
    /// interval in closed form - and holds nothing of its own: only where it is matters.
    /// </para>
    /// <para>
    /// Empty leaves every query exactly what it was, to the bit: the distance and entry
    /// below ask it first and take the solid's own code when there is none.
    /// </para>
    /// </remarks>
    public IReadOnlyList<CompiledElectrode3D> Holes { get; init; } = [];

    /// <summary>
    /// The turn a typed shape is given, its own numbers saying where it is before that: an electrode's about its own middle, a hole's with the
    /// electrode it is cut out of. Null where its numbers are where it is, and for a mesh, which has <see cref="Turn"/>.
    /// </summary>
    /// <remarks>
    /// The point asked about is turned back, as it is for a tilted box, so a hole turned with its electrode is the same shape
    /// asked in another place. It is the hole's and not the electrode's so that whoever asks a hole where it is need not know.
    /// </remarks>
    public Geometry.TurnAbout? TurnedWith { get; init; }

    /// <summary>The surface of a <see cref="Electrode3DShape.Mesh"/> electrode, in meters, as its file has it.</summary>
    /// <remarks>
    /// Shared between every compilation of the same file, and between every electrode made
    /// from it: how large the part is, how it is turned and where it sits are
    /// <see cref="Scale"/>, <see cref="Turn"/> and <see cref="OffsetX"/>, <see cref="OffsetY"/>
    /// and <see cref="OffsetZ"/>, applied to the point asked about and not to the triangles.
    /// Four rods from one file are one surface and one search tree.
    /// </remarks>
    public Geometry.TriangleMesh? Mesh { get; init; }

    /// <summary>
    /// How many times its file's size a mesh is, about the file's origin, before it is turned
    /// and moved. One leaves it as its file has it.
    /// </summary>
    public double Scale { get; init; } = 1.0;

    /// <summary>
    /// How a mesh is turned about its file's origin, after it is scaled and before it is
    /// moved. The identity leaves it as its file has it.
    /// </summary>
    public Geometry.Rotation3 Turn { get; init; } = Geometry.Rotation3.Identity;

    /// <summary>Whether a mesh is scaled or turned at all, and its queries go through <see cref="ToFile"/>.</summary>
    private bool IsPlaced => Scale != 1.0 || !Turn.IsIdentity;

    /// <summary>
    /// Takes a point into the file's own frame: back by the offset, back through the turn,
    /// and down by the scale.
    /// </summary>
    /// <remarks>
    /// The whole of what turning and scaling a part costs, as a tilt costs a box: a turn is
    /// rigid, so a distance measured in the file's frame is the distance in the world but for
    /// the scale, and the whole map is affine, so a fraction along a segment is the same
    /// fraction in both. The triangles are never moved, which is what lets one surface serve
    /// every electrode made from its file. With no turn and no scale the point is only moved
    /// back by the offset, exactly as it was before either existed.
    /// </remarks>
    private (double X, double Y, double Z) ToFile(double x, double y, double z)
    {
        x -= OffsetX;
        y -= OffsetY;
        z -= OffsetZ;

        if (!IsPlaced)
        {
            return (x, y, z);
        }

        var (tx, ty, tz) = Turn.Undo(x, y, z);

        return (tx / Scale, ty / Scale, tz / Scale);
    }

    /// <summary>How far a mesh is moved along x from where its file puts it, in meters.</summary>
    public double OffsetX { get; init; }

    /// <summary>How far a mesh is moved along y from where its file puts it, in meters.</summary>
    public double OffsetY { get; init; }

    /// <summary>How far a mesh is moved along z from where its file puts it, in meters.</summary>
    public double OffsetZ { get; init; }

    private Geometry.TriangleMesh Surface =>
        Mesh ?? throw new InvalidOperationException($"electrode '{Name}' is a mesh with no surface");

    /// <summary>Which shape this is.</summary>
    public required Electrode3DShape Shape { get; init; }

    /// <summary>Box bounds, in meters.</summary>
    public double MinX { get; init; }

    /// <summary>Box bounds, in meters.</summary>
    public double MinY { get; init; }

    /// <summary>Box bounds, in meters.</summary>
    public double MinZ { get; init; }

    /// <summary>Box bounds, in meters.</summary>
    public double MaxX { get; init; }

    /// <summary>Box bounds, in meters.</summary>
    public double MaxY { get; init; }

    /// <summary>Box bounds, in meters.</summary>
    public double MaxZ { get; init; }

    /// <summary>Sphere or cylinder center, or the point a revolved outline is counted from, which its axis goes through, in meters.</summary>
    public double CenterX { get; init; }

    /// <summary>Sphere or cylinder center, or the point a revolved outline is counted from, which its axis goes through, in meters.</summary>
    public double CenterY { get; init; }

    /// <summary>Sphere or cylinder center, or the point a revolved outline is counted from, which its axis goes through, in meters.</summary>
    public double CenterZ { get; init; }

    /// <summary>Sphere or cylinder radius, in meters.</summary>
    public double Radius { get; init; }

    /// <summary>Which axis a cylinder runs along.</summary>
    public CylinderAxis Axis { get; init; }

    /// <summary>
    /// The outline's vertices in its own plane, in meters, in order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>For a prism</b> the plane is the cross-section, whose two coordinates are the two
    /// world axes other than <see cref="Axis"/>, in world order: (y, z) for a prism along x,
    /// (x, z) along y, (x, y) along z.
    /// </para>
    /// <para>
    /// <b>For a revolve the plane contains the axis</b>, so the two coordinates are the
    /// distance from it and the position along it, in that order - the same (radius, axial)
    /// half-plane an axisymmetric solve works in. A vertex at a negative radius is refused
    /// rather than reflected, because a profile crossing its own axis of revolution sweeps a
    /// solid that overlaps itself and no signed distance describes it.
    /// </para>
    /// </remarks>
    public IReadOnlyList<(double X, double Y)> Vertices { get; init; } = [];

    /// <summary>Where a revolved outline's sweep begins, in half turns about its axis.</summary>
    /// <remarks>
    /// Half turns rather than radians, the convention the drive decomposition, the expression
    /// grammar and the box tilt already use: <c>double.CosPi</c> is exact at every quarter
    /// turn where <c>Math.Cos(Math.PI / 2)</c> is 6.1e-17, and a rod meant to start on an axis
    /// would otherwise start a rounding off it.
    /// </remarks>
    public double FromHalfTurns { get; init; }

    /// <summary>Where a revolved outline's sweep ends, in half turns about its axis.</summary>
    public double ToHalfTurns { get; init; }

    /// <summary>Whether a revolved outline closes on itself, so that it has no end caps.</summary>
    private bool SweepsFully =>
        Math.Abs(ToHalfTurns - FromHalfTurns) >= 2.0 - 1e-12;

    /// <summary>Which axis a box is tilted about, through its own center.</summary>
    public CylinderAxis TiltAxis { get; init; }

    /// <summary>How far a box is tilted about <see cref="TiltAxis"/>, in half turns.</summary>
    /// <remarks>
    /// <para>
    /// <b>Boxes only, and a small angle is the point.</b> Every primitive here is
    /// axis-aligned, which builds the devices the specification's table asks for and
    /// cannot express a plate that is deliberately <i>not</i> parallel to another. An
    /// asymmetric-track analyzer is exactly that: its two mirrors converge by a couple of
    /// hundred microns over a third of a meter, and that convergence is the whole mechanism
    /// - it is what makes the drift decelerate and reverse. Without it the model is a
    /// generic multi-reflection analyzer wearing the right dimensions.
    /// </para>
    /// <para>
    /// <b>Half turns rather than radians</b>, the convention the drive decomposition and the
    /// expression grammar already chose, and for the same reason: <c>double.CosPi</c> is
    /// exact at every quarter turn, where <c>Math.Cos(Math.PI / 2)</c> is 6.1e-17 and would
    /// tilt a nominally upright plate by a rounding.
    /// </para>
    /// <para>
    /// <b>A tilt below one cell is resolved, not lost</b>, because the surface is a cut cell:
    /// Shortley-Weller stores how far a conductor is as a fraction of a cell, so a 200 um
    /// convergence on a 1.2 mm mesh is carried rather than rasterized away. That is the same
    /// property that made the shape derivative in FLD-1 legible, met again.
    /// </para>
    /// </remarks>
    public double TiltHalfTurns { get; init; }

    /// <summary>Whether this electrode is tilted at all.</summary>
    private bool IsTilted => Shape == Electrode3DShape.Box && TiltHalfTurns != 0.0;

    /// <summary>Takes a point into the box's own frame, where it is axis-aligned again.</summary>
    /// <remarks>
    /// The whole of what a tilt costs: rotate the query by minus the tilt about the box's
    /// center and every existing formula applies unchanged. Written this way rather than as
    /// a new shape because a tilted box <i>is</i> a box - giving it its own signed-distance
    /// and first-entry code would be two implementations of one solid, which is how the two
    /// disagree later.
    /// </remarks>
    private (double X, double Y, double Z) ToLocal(double x, double y, double z)
    {
        if (!IsTilted)
        {
            return (x, y, z);
        }

        var centerX = 0.5 * (MinX + MaxX);
        var centerY = 0.5 * (MinY + MaxY);
        var centerZ = 0.5 * (MinZ + MaxZ);

        var dx = x - centerX;
        var dy = y - centerY;
        var dz = z - centerZ;

        // Minus the tilt: the box is declared tilted, so a world point comes back by
        // rotating the other way.
        var cos = double.CosPi(TiltHalfTurns);
        var sin = double.SinPi(TiltHalfTurns);

        return TiltAxis switch
        {
            CylinderAxis.X => (
                x,
                centerY + (dy * cos) + (dz * sin),
                centerZ - (dy * sin) + (dz * cos)),

            CylinderAxis.Y => (
                centerX + (dx * cos) - (dz * sin),
                y,
                centerZ + (dx * sin) + (dz * cos)),

            CylinderAxis.Z => (
                centerX + (dx * cos) + (dy * sin),
                centerY - (dx * sin) + (dy * cos),
                z),

            _ => throw Unhandled(),
        };
    }

    /// <summary>Lower end of a cylinder along its axis, in meters.</summary>
    public double Lower { get; init; }

    /// <summary>Upper end of a cylinder along its axis, in meters.</summary>
    public double Upper { get; init; }

    /// <summary>The potential held, in volts. The DC part when driven.</summary>
    public double Potential { get; init; }

    /// <summary>Every generator this electrode is tapped off, in declaration order.</summary>
    public IReadOnlyList<CompiledTap> Taps { get; init; } = [];

    /// <summary>This electrode's share of the first drive it taps, in volts.</summary>
    public double DriveAmplitude => Taps.Count > 0 ? Taps[0].Amplitude : 0.0;

    /// <summary>Where in that drive's cycle this electrode sits, as a fraction of one.</summary>
    public double DrivePhase => Taps.Count > 0 ? Taps[0].Phase : 0.0;

    /// <summary>Whether this electrode's potential varies in time.</summary>
    public bool IsDriven => Taps.Any(t => t.Amplitude != 0.0);

    /// <summary>
    /// The smallest half-extent of this electrode, in meters.
    /// </summary>
    /// <remarks>
    /// What decides how far a multigrid hierarchy may coarsen before the electrode
    /// stops being represented. A conductor is representable while a cell is no
    /// larger than it is; past that the sub-cell machinery is still recording a
    /// surface, but on arms so short that the coefficients it produces are enormous
    /// and the coarse operator is ill-conditioned rather than merely coarse.
    /// <para>
    /// A hole counts: a bore narrower than the electrode is the feature a mesh has to hold,
    /// and one a coarse level cannot hold is filled in there as surely as a thin plate is lost.
    /// </para>
    /// </remarks>
    public double CharacteristicSize
    {
        get
        {
            var size = SolidSize;

            for (var i = 0; i < Holes.Count; i++)
            {
                size = Math.Min(size, Holes[i].SolidSize);
            }

            return size;
        }
    }

    /// <summary>The smallest half-extent of the shape as declared, its holes not counted.</summary>
    private double SolidSize => Shape switch
    {
        Electrode3DShape.Sphere => Radius,
        Electrode3DShape.Cylinder => Math.Min(Radius, 0.5 * Math.Abs(Upper - Lower)),
        Electrode3DShape.Prism => Math.Min(
            0.5 * Math.Min(
                Vertices.Max(v => v.X) - Vertices.Min(v => v.X),
                Vertices.Max(v => v.Y) - Vertices.Min(v => v.Y)),
            0.5 * Math.Abs(Upper - Lower)),
        Electrode3DShape.Box => Math.Min(
            Math.Abs(MaxX - MinX),
            Math.Min(Math.Abs(MaxY - MinY), Math.Abs(MaxZ - MinZ))) * 0.5,

        // The profile's smallest half-extent, and the swept arc's own length where the
        // sweep is short enough to be the thinner dimension - a 2 degree segment of a fat
        // torus is a thin thing however wide its profile is.
        Electrode3DShape.Revolve => Math.Min(
            0.5 * Math.Min(
                Vertices.Max(v => v.X) - Vertices.Min(v => v.X),
                Vertices.Max(v => v.Y) - Vertices.Min(v => v.Y)),
            0.5 * Vertices.Min(v => v.X) * Math.Abs(ToHalfTurns - FromHalfTurns) * Math.PI),

        // The smallest half-extent of the surface's box, which is right for a plate or a rod
        // and too generous for a thin limb of a large part: a mesh does not say what its
        // thinnest feature is, and finding it is a search this does not make.
        // Of the box in the file's own frame, whichever way the part is turned: the box round
        // a thin plate tipped a little is far thicker than the plate.
        Electrode3DShape.Mesh => 0.5 * Scale * Math.Min(
            Surface.MaxX - Surface.MinX,
            Math.Min(Surface.MaxY - Surface.MinY, Surface.MaxZ - Surface.MinZ)),

        _ => throw Unhandled(),
    };

    /// <summary>
    /// A point guaranteed to be inside this electrode, for a level too coarse to
    /// contain one of its nodes.
    /// </summary>
    /// <remarks>
    /// Its center, which every one of these shapes is convex about. Used so that a
    /// coarse multigrid level can still say the electrode is <em>there</em>: an
    /// electrode that rasterizes to no nodes at all has stopped being part of the
    /// problem, and the coarse grid then solves a different one.
    /// </remarks>
    public (double X, double Y, double Z) Center
    {
        get
        {
            var center = Middle;

            // With no hole, or a hole that leaves the middle alone, the middle as it always was.
            if (Holes.Count == 0 || SignedDistance(center.X, center.Y, center.Z) < 0.0)
            {
                return center;
            }

            // A hole through the middle - an aperture, which is what holes are mostly for -
            // leaves the middle in free space, and a coarse level that pinned the electrode
            // there would put its potential on the beam's own axis. The deepest point of metal
            // on a lattice over the electrode's box instead: found the same way every time.
            const int Steps = 9;

            var (minX, minY, minZ, maxX, maxY, maxZ) = Bounds;
            var best = center;
            var depth = 0.0;

            for (var i = 0; i < Steps; i++)
            {
                for (var j = 0; j < Steps; j++)
                {
                    for (var k = 0; k < Steps; k++)
                    {
                        var x = minX + ((maxX - minX) * (i + 0.5) / Steps);
                        var y = minY + ((maxY - minY) * (j + 0.5) / Steps);
                        var z = minZ + ((maxZ - minZ) * (k + 0.5) / Steps);
                        var distance = SignedDistance(x, y, z);

                        if (distance < depth)
                        {
                            depth = distance;
                            best = (x, y, z);
                        }
                    }
                }
            }

            return best;
        }
    }

    /// <summary>
    /// The middle of the shape as declared, its holes not counted: what it is turned about. Unlike <see cref="Center"/> it may be in a hole.
    /// </summary>
    public (double X, double Y, double Z) Middle => TurnedWith is { } turned
        ? turned.Apply(OwnMiddle.X, OwnMiddle.Y, OwnMiddle.Z)
        : OwnMiddle;

    /// <summary>What a shape is turned about: the middle of the box it is in before it is turned.</summary>
    /// <remarks>For a revolved outline this is not <see cref="Middle"/>, which is in its metal: a ring turns about its center.</remarks>
    public (double X, double Y, double Z) TurnsAbout
    {
        get
        {
            if (Shape != Electrode3DShape.Revolve)
            {
                return Middle;
            }

            var (minX, minY, minZ, maxX, maxY, maxZ) = RevolveBounds();

            return (0.5 * (minX + maxX), 0.5 * (minY + maxY), 0.5 * (minZ + maxZ));
        }
    }

    /// <summary>How the electrode is turned and about what, or null where it is not.</summary>
    /// <param name="aboutMiddle">For a mesh, whether it is its middle that stays where it is, and not its file's origin. Every other shape turns about its middle.</param>
    /// <returns>The turn, from where <see cref="Unturned"/> has it to where it is.</returns>
    public Geometry.TurnAbout? TurnedBy(bool aboutMiddle)
    {
        if (Shape != Electrode3DShape.Mesh)
        {
            return TurnedWith is not null || TiltHalfTurns == 0.0 ? TurnedWith : new Geometry.TurnAbout(Geometry.Rotation3.About((int)TiltAxis, TiltHalfTurns), Middle.X, Middle.Y, Middle.Z);
        }

        if (Turn.IsIdentity)
        {
            return null;
        }

        var (x, y, z) = aboutMiddle ? Middle : (OffsetX, OffsetY, OffsetZ);

        return new Geometry.TurnAbout(Turn, x, y, z);
    }

    /// <summary>The electrode as it stands before it is turned, and with it the holes that turn with it.</summary>
    /// <param name="aboutMiddle">For a mesh, whether it is its middle that stays where it is, and not its file's origin.</param>
    /// <returns>The electrode turned back.</returns>
    public CompiledElectrode3D Unturned(bool aboutMiddle)
    {
        var (x, y, z) = Shape == Electrode3DShape.Mesh && aboutMiddle ? ModelValidator.Swing(Mesh!, Scale, Turn) : default;

        return this with
        {
            TiltHalfTurns = 0.0,
            TurnedWith = null,
            Turn = Geometry.Rotation3.Identity,
            OffsetX = OffsetX - x,
            OffsetY = OffsetY - y,
            OffsetZ = OffsetZ - z,
            Holes = Holes.Any(h => h.TurnedWith is not null) ? [.. Holes.Select(h => h with { TurnedWith = null })] : Holes,
        };
    }

    private (double X, double Y, double Z) OwnMiddle => Shape switch
    {
        Electrode3DShape.Sphere => (CenterX, CenterY, CenterZ),

        Electrode3DShape.Box => (
            0.5 * (MinX + MaxX), 0.5 * (MinY + MaxY), 0.5 * (MinZ + MaxZ)),

        Electrode3DShape.Cylinder => Axis switch
        {
            CylinderAxis.X => (0.5 * (Lower + Upper), CenterY, CenterZ),
            CylinderAxis.Y => (CenterX, 0.5 * (Lower + Upper), CenterZ),
            _ => (CenterX, CenterY, 0.5 * (Lower + Upper)),
        },
        Electrode3DShape.Prism => ToWorld(
            0.5 * (Lower + Upper),
            0.5 * (Vertices.Min(v => v.X) + Vertices.Max(v => v.X)),
            0.5 * (Vertices.Min(v => v.Y) + Vertices.Max(v => v.Y))),

        Electrode3DShape.Revolve => RevolveCenter(),

        Electrode3DShape.Mesh => MeshCenter(),

        _ => throw Unhandled(),
    };

    /// <summary>The middle of a mesh's box in its file's frame, put where the part is.</summary>
    private (double X, double Y, double Z) MeshCenter()
    {
        var x = 0.5 * (Surface.MinX + Surface.MaxX);
        var y = 0.5 * (Surface.MinY + Surface.MaxY);
        var z = 0.5 * (Surface.MinZ + Surface.MaxZ);

        if (IsPlaced)
        {
            (x, y, z) = Turn.Apply(Scale * x, Scale * y, Scale * z);
        }

        return (OffsetX + x, OffsetY + y, OffsetZ + z);
    }

    /// <summary>The smallest box round a mesh as it is scaled, turned and moved.</summary>
    private (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) MeshBounds()
    {
        if (!IsPlaced)
        {
            return (
                OffsetX + Surface.MinX, OffsetY + Surface.MinY, OffsetZ + Surface.MinZ,
                OffsetX + Surface.MaxX, OffsetY + Surface.MaxY, OffsetZ + Surface.MaxZ);
        }

        var box = Surface.BoundsTurned(Turn);

        return (
            OffsetX + (Scale * box.MinX), OffsetY + (Scale * box.MinY), OffsetZ + (Scale * box.MinZ),
            OffsetX + (Scale * box.MaxX), OffsetY + (Scale * box.MaxY), OffsetZ + (Scale * box.MaxZ));
    }

    /// <summary>The smallest box containing this electrode, in meters.</summary>
    /// <remarks>
    /// <para>
    /// Beside <see cref="Center"/> and <see cref="CharacteristicSize"/>, and here for the
    /// same reason: a caller that needs to know where an electrode <em>is</em> must ask the
    /// electrode rather than switch on its shape, or architecture invariant 2 is broken one
    /// caller at a time and a fourth shape needs a change in every one of them.
    /// </para>
    /// <para>
    /// What wanted it was the viewport, which extracts a conductor's surface as the zero
    /// level set of this type's own signed distance. Sampling that over the whole solve
    /// domain misses anything thinner than a cell - a 1 mm plate in a 60 mm box at 48 cells
    /// falls between lattice planes and comes out as no surface at all, which is what it
    /// did.
    /// </para>
    /// </remarks>
    public (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)
        Bounds => TurnedWith is { } turned ? TurnedBounds(turned) : OwnBounds;

    /// <summary>The box round a shape that is turned.</summary>
    /// <remarks>
    /// Of the shape and not of the box round it before the turn, which is up to half as wide again: a surface is drawn on a lattice over this box, and
    /// what a coarse level of the solver pins is inside it. A tilted box's own is exact already, and part of a revolution is held by the box round it.
    /// </remarks>
    private (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) TurnedBounds(in Geometry.TurnAbout turned)
    {
        // Rings about the axis the shape has, each by how far along it and how wide: a circle reaches as far along a direction as its radius times
        // the sine of the angle between the direction and its axis.
        IReadOnlyList<(double Along, double Radius)>? rings = Shape switch
        {
            Electrode3DShape.Cylinder => [(Lower, Radius), (Upper, Radius)],
            Electrode3DShape.Revolve when Math.Abs(ToHalfTurns - FromHalfTurns) >= 2.0 => [.. Vertices.Select(v => (v.Y, v.X))],
            _ => null,
        };

        IEnumerable<(double X, double Y, double Z)> corners = Shape == Electrode3DShape.Prism
            ? Vertices.SelectMany(v => new[] { ToWorld(Lower, v.X, v.Y), ToWorld(Upper, v.X, v.Y) })
            : rings?.Select(r => Shape == Electrode3DShape.Cylinder ? ToWorld(r.Along, CenterOf(0), CenterOf(1)) : FromCenter(ToWorld(r.Along, 0.0, 0.0))) ?? [];

        if (Shape != Electrode3DShape.Prism && rings is null)
        {
            return turned.Round(OwnBounds);
        }

        var (ax, ay, az) = ToWorld(1.0, 0.0, 0.0);
        (ax, ay, az) = turned.Turn.Apply(ax, ay, az);
        var (wx, wy, wz) = (Math.Sqrt(Math.Max(0.0, 1.0 - (ax * ax))), Math.Sqrt(Math.Max(0.0, 1.0 - (ay * ay))), Math.Sqrt(Math.Max(0.0, 1.0 - (az * az))));

        double[] low = [double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity];
        double[] high = [double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity];
        var i = 0;

        foreach (var (cx, cy, cz) in corners)
        {
            var (x, y, z) = turned.Apply(cx, cy, cz);
            var r = rings?[i++].Radius ?? 0.0;

            (low[0], low[1], low[2]) = (Math.Min(low[0], x - (r * wx)), Math.Min(low[1], y - (r * wy)), Math.Min(low[2], z - (r * wz)));
            (high[0], high[1], high[2]) = (Math.Max(high[0], x + (r * wx)), Math.Max(high[1], y + (r * wy)), Math.Max(high[2], z + (r * wz)));
        }

        return (low[0], low[1], low[2], high[0], high[1], high[2]);
    }

    private (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) OwnBounds => Shape switch
    {
        Electrode3DShape.Sphere => (
            CenterX - Radius, CenterY - Radius, CenterZ - Radius,
            CenterX + Radius, CenterY + Radius, CenterZ + Radius),

        Electrode3DShape.Box => TiltedBounds(),

        Electrode3DShape.Prism => PrismBounds(),
        Electrode3DShape.Revolve => RevolveBounds(),
        Electrode3DShape.Mesh => MeshBounds(),
        Electrode3DShape.Cylinder => Axis switch
        {
            CylinderAxis.X => (
                Math.Min(Lower, Upper), CenterY - Radius, CenterZ - Radius,
                Math.Max(Lower, Upper), CenterY + Radius, CenterZ + Radius),

            CylinderAxis.Y => (
                CenterX - Radius, Math.Min(Lower, Upper), CenterZ - Radius,
                CenterX + Radius, Math.Max(Lower, Upper), CenterZ + Radius),

            _ => (
                CenterX - Radius, CenterY - Radius, Math.Min(Lower, Upper),
                CenterX + Radius, CenterY + Radius, Math.Max(Lower, Upper)),
        },

        _ => throw Unhandled(),
    };

    /// <summary>
    /// The failure for a shape no member of this type knows about.
    /// </summary>
    /// <remarks>
    /// Every shape-dispatching member here names all three cases and throws on the
    /// rest, rather than letting one of them stand as a default. Defaults were how
    /// two of them came to disagree - the size switch fell through to a box and the
    /// center switch to a sphere - and a fourth shape would have been sized as one
    /// thing and centered as another with no diagnostic anywhere. Unreachable through
    /// the document format, which rejects an unknown shape at parse.
    /// </remarks>
    private ArgumentOutOfRangeException Unhandled() =>
        new(nameof(Shape), Shape, "unhandled electrode shape");

    /// <summary>Whether a point lies within this electrode's conductor.</summary>
    /// <param name="x">x, in meters.</param>
    /// <param name="y">y, in meters.</param>
    /// <param name="z">z, in meters.</param>
    /// <returns><see langword="true"/> when inside or on the surface.</returns>
    public bool Contains(double x, double y, double z) => Contains(x, y, z, 0.0);

    /// <summary>
    /// Whether a point lies within this electrode's conductor, or within
    /// <paramref name="slack"/> of its surface.
    /// </summary>
    /// <param name="x">x, in meters.</param>
    /// <param name="y">y, in meters.</param>
    /// <param name="z">z, in meters.</param>
    /// <param name="slack">
    /// How far outside the surface still counts as on it, in meters. What a mesh passes so
    /// that a node a rounding off a face is the same node as one exactly on it.
    /// </param>
    /// <returns><see langword="true"/> when inside, on the surface, or that near it.</returns>
    /// <remarks>
    /// <para>
    /// With <see cref="Holes"/> a point on a surface is given to one side by a rule, since
    /// which side it rounds to is not a property of the geometry. On the solid's own face it
    /// is metal, as it always was. On a hole's wall, inside the solid, it is metal too: the
    /// conductor's side. And where a hole's surface and the solid's coincide - the mouth of a
    /// hole written to end exactly on the face it opens through - it is open, because the
    /// hole is what was asked for there. Without that last rule a row of mesh nodes on the
    /// face would be fixed as a sheet of metal across the mouth. The rim of the mouth, where
    /// the hole's wall meets the face, is metal again: an edge of the metal the hole leaves.
    /// </para>
    /// </remarks>
    public bool Contains(double x, double y, double z, double slack)
    {
        var solid = SolidDistance(x, y, z);

        if (solid > slack)
        {
            return false;
        }

        for (var i = 0; i < Holes.Count; i++)
        {
            var hole = Holes[i].SolidDistance(x, y, z);

            // Inside the hole; or on its surface where that is the solid's surface too,
            // unless there is metal right beside the point, which makes it the rim of the
            // mouth - an edge of the metal - and not the mouth.
            if (hole < -slack || (hole <= slack && solid >= -slack && !MetalBeside(Holes[i], x, y, z, slack)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a point on both a hole's surface and the solid's has metal right beside it: a
    /// place in the solid and clear of the hole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>What tells the rim of a mouth from the mouth.</b> Across the mouth of a hole that
    /// ends on the face it opens through, everything beside a point that is in the solid is
    /// in the hole: open. Along the rim, where the hole's wall meets the face, the plate goes
    /// on along the face on the far side of the wall: an edge of the metal, and a node there
    /// is the plate's. The two were one case, both open, and a slot whose walls and whose
    /// plate's faces all lay on planes of nodes meshed with the lines of nodes along its rim
    /// left free - 72 nodes of 4,812 in the test that found it.
    /// </para>
    /// <para>
    /// Asked of twenty-six points round the one in question, a millionth of the hole's size
    /// away: far enough to be past any slack, near enough to be beside it. Only a point on
    /// both surfaces at once is ever asked, so this costs nothing anywhere else.
    /// </para>
    /// </remarks>
    private bool MetalBeside(CompiledElectrode3D hole, double x, double y, double z, double slack)
    {
        var reach = Math.Max(1e-6 * hole.SolidSize, 1e3 * slack);

        if (!(reach > 0.0) || double.IsInfinity(reach))
        {
            return false;
        }

        for (var dz = -1; dz <= 1; dz++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var steps = (dx * dx) + (dy * dy) + (dz * dz);

                    if (steps == 0)
                    {
                        continue;
                    }

                    var scale = reach / Math.Sqrt(steps);
                    var (px, py, pz) = (x + (scale * dx), y + (scale * dy), z + (scale * dz));

                    if (SolidDistance(px, py, pz) <= slack && hole.SolidDistance(px, py, pz) >= 0.25 * reach)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>The axis-aligned box that contains this box, tilted or not.</summary>
    /// <remarks>
    /// <b>The one query a rotation really changes.</b> Signed distance and first entry both
    /// work in the box's own frame and need nothing; a bounding box is a statement in world
    /// coordinates and genuinely grows. Rotating a half-extent about an axis mixes the other
    /// two, and the extent of the result is the sum of their absolute contributions - which
    /// is exact rather than a bound, since a box's corners realize it.
    /// </remarks>
    private (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)
        TiltedBounds()
    {
        var lowX = Math.Min(MinX, MaxX);
        var lowY = Math.Min(MinY, MaxY);
        var lowZ = Math.Min(MinZ, MaxZ);
        var highX = Math.Max(MinX, MaxX);
        var highY = Math.Max(MinY, MaxY);
        var highZ = Math.Max(MinZ, MaxZ);

        if (!IsTilted)
        {
            return (lowX, lowY, lowZ, highX, highY, highZ);
        }

        var centerX = 0.5 * (lowX + highX);
        var centerY = 0.5 * (lowY + highY);
        var centerZ = 0.5 * (lowZ + highZ);

        var halfX = 0.5 * (highX - lowX);
        var halfY = 0.5 * (highY - lowY);
        var halfZ = 0.5 * (highZ - lowZ);

        var cos = Math.Abs(double.CosPi(TiltHalfTurns));
        var sin = Math.Abs(double.SinPi(TiltHalfTurns));

        (halfX, halfY, halfZ) = TiltAxis switch
        {
            CylinderAxis.X => (halfX, (halfY * cos) + (halfZ * sin), (halfY * sin) + (halfZ * cos)),
            CylinderAxis.Y => ((halfX * cos) + (halfZ * sin), halfY, (halfX * sin) + (halfZ * cos)),
            CylinderAxis.Z => ((halfX * cos) + (halfY * sin), (halfX * sin) + (halfY * cos), halfZ),
            _ => throw Unhandled(),
        };

        return (
            centerX - halfX, centerY - halfY, centerZ - halfZ,
            centerX + halfX, centerY + halfY, centerZ + halfZ);
    }

    /// <summary>
    /// Signed distance to this electrode's surface: negative inside, positive
    /// outside, zero on it.
    /// </summary>
    /// <param name="x">x, in meters.</param>
    /// <param name="y">y, in meters.</param>
    /// <param name="z">z, in meters.</param>
    /// <returns>The signed distance, in meters.</returns>
    /// <remarks>
    /// With <see cref="Holes"/> this is the larger of the solid's distance and the negated
    /// distance of each hole. Its sign is exact - negative in the metal, positive in a hole
    /// and outside - and its size is never more than the true distance to the surface, which
    /// is what a search that steps by it, and a root-find on its sign, both need. It is the
    /// true distance except near where a hole's wall meets the solid's face.
    /// </remarks>
    public double SignedDistance(double x, double y, double z)
    {
        var distance = SolidDistance(x, y, z);

        for (var i = 0; i < Holes.Count; i++)
        {
            distance = Math.Max(distance, -Holes[i].SolidDistance(x, y, z));
        }

        return distance;
    }

    /// <summary>The signed distance to the shape as declared, its holes not yet cut.</summary>
    private double SolidDistance(double x, double y, double z)
    {
        if (TurnedWith is { } turned)
        {
            (x, y, z) = turned.Undo(x, y, z);
        }

        switch (Shape)
        {
            case Electrode3DShape.Sphere:
            {
                var dx = x - CenterX;
                var dy = y - CenterY;
                var dz = z - CenterZ;

                return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) - Radius;
            }

            case Electrode3DShape.Box:
            {
                // A rotation is rigid, so a distance measured in the box's own frame is the
                // distance in the world - which is why the tilt needs nothing but this.
                var (localX, localY, localZ) = ToLocal(x, y, z);

                var dx = Math.Max(MinX - localX, localX - MaxX);
                var dy = Math.Max(MinY - localY, localY - MaxY);
                var dz = Math.Max(MinZ - localZ, localZ - MaxZ);

                if (dx <= 0.0 && dy <= 0.0 && dz <= 0.0)
                {
                    return Math.Max(dx, Math.Max(dy, dz));
                }

                var ox = Math.Max(dx, 0.0);
                var oy = Math.Max(dy, 0.0);
                var oz = Math.Max(dz, 0.0);

                return Math.Sqrt((ox * ox) + (oy * oy) + (oz * oz));
            }

            case Electrode3DShape.Cylinder:
            {
                var (along, a, b) = Resolve(x, y, z);

                var da = a - CenterOf(0);
                var db = b - CenterOf(1);

                var radial = Math.Sqrt((da * da) + (db * db)) - Radius;
                var axial = Math.Max(Lower - along, along - Upper);

                if (radial <= 0.0 && axial <= 0.0)
                {
                    return Math.Max(radial, axial);
                }

                var orad = Math.Max(radial, 0.0);
                var oax = Math.Max(axial, 0.0);

                return Math.Sqrt((orad * orad) + (oax * oax));
            }

            case Electrode3DShape.Prism:
            {
                // The exact distance to an extrusion: the outline's own signed distance in
                // the cross-section and the slab's along the axis, combined as a box's
                // two-dimensional and axial parts are. Exact because the outline's
                // distance is exact, which is what lets a slot a quarter of a millimeter
                // wide be a cut cell along the whole length of a rod.
                var (along, a, b) = Resolve(x, y, z);
                var across = PolygonDistance(a, b);
                var axial = Math.Max(Lower - along, along - Upper);

                if (across <= 0.0 && axial <= 0.0)
                {
                    return Math.Max(across, axial);
                }

                var oacross = Math.Max(across, 0.0);
                var oaxial = Math.Max(axial, 0.0);
                return Math.Sqrt((oacross * oacross) + (oaxial * oaxial));
            }

            case Electrode3DShape.Revolve:
                return RevolveDistance(x, y, z);

            case Electrode3DShape.Mesh:
            {
                var (fx, fy, fz) = ToFile(x, y, z);

                return Scale * Surface.SignedDistance(fx, fy, fz);
            }

            default:
                throw Unhandled();
        }
    }

    /// <summary>
    /// Where a segment first enters this electrode's conductor, as a fraction of it.
    /// </summary>
    /// <param name="fromX">Segment start x, in meters.</param>
    /// <param name="fromY">Segment start y, in meters.</param>
    /// <param name="fromZ">Segment start z, in meters.</param>
    /// <param name="toX">Segment end x, in meters.</param>
    /// <param name="toY">Segment end y, in meters.</param>
    /// <param name="toZ">Segment end z, in meters.</param>
    /// <returns>The fraction at which the conductor is first met, or null when missed.</returns>
    /// <remarks>
    /// Entry rather than crossing, and closed form rather than bisection, for the
    /// same two reasons as in the plane. Entry, because an electrode thinner than a
    /// cell lies wholly between two nodes and a straddle test reports nothing -
    /// which is every coarse level of a multigrid hierarchy. Closed form, because
    /// bisection can only find a crossing it already knows is bracketed.
    /// </remarks>
    public double? FirstEntry(
        double fromX, double fromY, double fromZ, double toX, double toY, double toZ) =>
        FirstEntry(fromX, fromY, fromZ, toX, toY, toZ, 0.0);

    /// <summary>
    /// Where a segment first enters this electrode's conductor, counting a segment that runs
    /// within <paramref name="slack"/> of a face as running in it.
    /// </summary>
    /// <param name="fromX">Segment start x, in meters.</param>
    /// <param name="fromY">Segment start y, in meters.</param>
    /// <param name="fromZ">Segment start z, in meters.</param>
    /// <param name="toX">Segment end x, in meters.</param>
    /// <param name="toY">Segment end y, in meters.</param>
    /// <param name="toZ">Segment end z, in meters.</param>
    /// <param name="slack">
    /// How far off a face a segment parallel to it may lie and still be met by the conductor,
    /// in meters. Zero is the exact test.
    /// </param>
    /// <returns>The fraction at which the conductor is first met, or null when missed.</returns>
    /// <remarks>
    /// The volume half of <see cref="CompiledElectrode.FirstEntry(double, double, double, double, double)"/>,
    /// for the same reason: a stencil arm lying in the plane of a face - a box's face, a
    /// cylinder's or a prism's cap, a prism's side, a revolved outline's flat face or end cap
    /// - is in the conductor's surface or beside it by a comparison of two coordinates, which
    /// exact arithmetic decides on the last bit. The slack widens those comparisons and
    /// nothing else, so a geometry with no face that near a segment is answered to the bit as
    /// the exact test answers it.
    /// </remarks>
    public double? FirstEntry(
        double fromX, double fromY, double fromZ, double toX, double toY, double toZ, double slack)
    {
        if (Holes.Count == 0)
        {
            return SolidEntry(fromX, fromY, fromZ, toX, toY, toZ, slack);
        }

        // The stretch of the segment inside each hole, as fractions of it. A hole is convex,
        // so that is one interval; and it is taken with the slack turned round, so a segment
        // lying in the plane of a hole's wall is in the metal and not in the hole - the same
        // side a node on a face is given, the conductor's.
        Span<double> inside = Holes.Count <= HolesOnStack
            ? stackalloc double[2 * Holes.Count]
            : new double[2 * Holes.Count];

        var dx = toX - fromX;
        var dy = toY - fromY;
        var dz = toZ - fromZ;

        for (var i = 0; i < Holes.Count; i++)
        {
            var found = Holes[i].ConvexInterval(fromX, fromY, fromZ, toX, toY, toZ, -slack, out var low, out var high);

            // A segment lying in one of the hole's own faces is in the hole by the slack one
            // way and out of it the other, and which it should be is the question a node
            // there is asked: in the metal on a wall, open across a mouth. So ask it, of the
            // middle of the stretch the wider reading gives.
            if (!found && slack > 0.0
                && Holes[i].ConvexInterval(fromX, fromY, fromZ, toX, toY, toZ, slack, out var wideLow, out var wideHigh)
                && Math.Max(wideLow, 0.0) <= Math.Min(wideHigh, 1.0))
            {
                var middle = 0.5 * (Math.Max(wideLow, 0.0) + Math.Min(wideHigh, 1.0));

                if (!Contains(fromX + (middle * dx), fromY + (middle * dy), fromZ + (middle * dz), slack)
                    && SolidDistance(fromX + (middle * dx), fromY + (middle * dy), fromZ + (middle * dz)) <= slack)
                {
                    found = true;
                    low = wideLow;
                    high = wideHigh;
                }
            }

            if (found)
            {
                inside[2 * i] = low;
                inside[(2 * i) + 1] = high;
            }
            else
            {
                inside[2 * i] = double.PositiveInfinity;
                inside[(2 * i) + 1] = double.NegativeInfinity;
            }
        }

        // Walk along the segment: into the solid, and if that is inside a hole, on to where
        // the hole ends, and into the solid again from there. A hole's far end can be passed
        // once, so this ends within a pass a hole.
        //
        // The solid is asked again from a hair past the hole's end and not from the end
        // itself. A hole that ends on the face it opens through ends where the solid does,
        // and asked from exactly there the solid answers "met at once", as it does for any
        // point on its own face - a strike on the way out of a hole that runs right through.
        var at = 0.0;
        var resume = 0.0;

        for (var pass = 0; pass <= Holes.Count; pass++)
        {
            var entry = SolidEntry(
                fromX + (resume * dx), fromY + (resume * dy), fromZ + (resume * dz), toX, toY, toZ, slack);

            if (entry is null)
            {
                return null;
            }

            // Back onto the whole segment's own fractions. Metal at once from a hair past a
            // hole's end is metal at the end: the hole stops inside the solid.
            at = entry.Value == 0.0 ? at : resume + (entry.Value * (1.0 - resume));

            var leaves = double.NegativeInfinity;

            for (var i = 0; i < Holes.Count; i++)
            {
                // Within a billionth of the segment of a hole's mouth is in it, and of its far
                // wall is at the wall: a hole meant to open on a face is written as another
                // expression than the face and agrees with it to a rounding.
                if (inside[2 * i] - HoleEdge <= at && at < inside[(2 * i) + 1] - HoleEdge)
                {
                    leaves = Math.Max(leaves, inside[(2 * i) + 1]);
                }
            }

            if (leaves == double.NegativeInfinity)
            {
                return at;
            }

            if (leaves + HoleEdge >= 1.0)
            {
                return null;
            }

            at = leaves;
            resume = leaves + HoleEdge;
        }

        return null;
    }

    /// <summary>How many holes' intervals <see cref="FirstEntry(double, double, double, double, double, double, double)"/> keeps on the stack.</summary>
    private const int HolesOnStack = 32;

    /// <summary>How near a hole's end, as a fraction of the segment, counts as on it.</summary>
    private const double HoleEdge = 1e-9;

    /// <summary>
    /// The fractions of a segment over which it lies inside this shape, for the shapes that
    /// are convex: a box, a sphere, a cylinder.
    /// </summary>
    /// <returns>False when the segment's line misses the shape altogether.</returns>
    private bool ConvexInterval(
        double fromX, double fromY, double fromZ, double toX, double toY, double toZ, double slack,
        out double low, out double high)
    {
        low = 0.0;
        high = 0.0;

        // A turn is rigid, so the fractions along the segment are the same ones before it.
        if (TurnedWith is { } turned)
        {
            (fromX, fromY, fromZ) = turned.Undo(fromX, fromY, fromZ);
            (toX, toY, toZ) = turned.Undo(toX, toY, toZ);
        }

        switch (Shape)
        {
            case Electrode3DShape.Box:
            {
                // Both ends into the box's frame. A rotation is affine, so the segment maps
                // to a segment and the fraction along it is preserved exactly - which is
                // what lets the slab test come back unchanged and still return a fraction
                // the caller can use in world coordinates.
                var (fromLocalX, fromLocalY, fromLocalZ) = ToLocal(fromX, fromY, fromZ);
                var (toLocalX, toLocalY, toLocalZ) = ToLocal(toX, toY, toZ);

                if (!Slab(fromLocalX, toLocalX, MinX, MaxX, slack, out var xLow, out var xHigh)
                    || !Slab(fromLocalY, toLocalY, MinY, MaxY, slack, out var yLow, out var yHigh)
                    || !Slab(fromLocalZ, toLocalZ, MinZ, MaxZ, slack, out var zLow, out var zHigh))
                {
                    return false;
                }

                low = Math.Max(xLow, Math.Max(yLow, zLow));
                high = Math.Min(xHigh, Math.Min(yHigh, zHigh));
                return true;
            }

            case Electrode3DShape.Sphere:
                return Quadratic(
                    fromX - CenterX, toX - fromX,
                    fromY - CenterY, toY - fromY,
                    fromZ - CenterZ, toZ - fromZ,
                    Radius, 0.0, out low, out high);

            case Electrode3DShape.Cylinder:
            {
                var (fromAlong, fromA, fromB) = Resolve(fromX, fromY, fromZ);
                var (toAlong, toA, toB) = Resolve(toX, toY, toZ);

                if (!Quadratic(
                    fromA - CenterOf(0), toA - fromA,
                    fromB - CenterOf(1), toB - fromB,
                    0.0, 0.0,
                    Radius, slack, out var radialLow, out var radialHigh))
                {
                    return false;
                }

                if (!Slab(fromAlong, toAlong, Lower, Upper, slack, out var axialLow, out var axialHigh))
                {
                    return false;
                }

                low = Math.Max(radialLow, axialLow);
                high = Math.Min(radialHigh, axialHigh);
                return true;
            }

            default:
                throw Unhandled();
        }
    }

    /// <summary>Where a segment first enters the shape as declared, its holes not yet cut.</summary>
    private double? SolidEntry(
        double fromX, double fromY, double fromZ, double toX, double toY, double toZ, double slack)
    {
        double low;
        double high;

        // As in the convex shapes, which turn the segment back themselves.
        if (TurnedWith is { } turned && Shape is Electrode3DShape.Prism or Electrode3DShape.Revolve)
        {
            (fromX, fromY, fromZ) = turned.Undo(fromX, fromY, fromZ);
            (toX, toY, toZ) = turned.Undo(toX, toY, toZ);
        }

        switch (Shape)
        {
            case Electrode3DShape.Box:
            case Electrode3DShape.Sphere:
            case Electrode3DShape.Cylinder:
            {
                if (!ConvexInterval(fromX, fromY, fromZ, toX, toY, toZ, slack, out low, out high))
                {
                    return null;
                }

                break;
            }

            case Electrode3DShape.Prism:
                return PrismEntry(fromX, fromY, fromZ, toX, toY, toZ, slack);

            case Electrode3DShape.Revolve:
                return RevolveEntry(fromX, fromY, fromZ, toX, toY, toZ, slack);

            case Electrode3DShape.Mesh:
            {
                // The fraction along the segment is the same in the file's frame; the slack
                // is a length, and is a smaller one there by the scale.
                var (fx, fy, fz) = ToFile(fromX, fromY, fromZ);
                var (tx, ty, tz) = ToFile(toX, toY, toZ);

                return Surface.FirstEntry(fx, fy, fz, tx, ty, tz, slack / Scale);
            }

            default:
                throw Unhandled();
        }

        if (low > high || high < 0.0 || low > 1.0)
        {
            return null;
        }

        return Math.Max(low, 0.0);
    }

    /// <summary>The segment parameters over which one coordinate lies within a slab.</summary>
    private static bool Slab(
        double from, double to, double lower, double upper, double slack, out double low, out double high)
    {
        var delta = to - from;

        if (delta == 0.0)
        {
            // Parallel to the slab: either wholly inside it for the whole segment
            // or wholly outside for all of it - and within the slack of one of its
            // faces counts as in that face. See FirstEntry.
            low = 0.0;
            high = 1.0;

            return from >= lower - slack && from <= upper + slack;
        }

        var a = (lower - from) / delta;
        var b = (upper - from) / delta;

        low = Math.Min(a, b);
        high = Math.Max(a, b);

        return true;
    }

    /// <summary>The segment parameters over which a point lies within a radius.</summary>
    private static bool Quadratic(
        double px, double dx, double py, double dy, double pz, double dz,
        double radius, double slack, out double low, out double high)
    {
        low = 0.0;
        high = 0.0;

        var a = (dx * dx) + (dy * dy) + (dz * dz);

        if (a == 0.0)
        {
            // No motion in the plane the radius is measured in. Inside for the
            // whole segment, or outside for all of it - a segment along a cylinder's
            // side, within the slack of it, counting as in it.
            if ((px * px) + (py * py) + (pz * pz) <= (radius + slack) * (radius + slack))
            {
                low = 0.0;
                high = 1.0;
                return true;
            }

            return false;
        }

        var b = 2.0 * ((dx * px) + (dy * py) + (dz * pz));
        var c = (px * px) + (py * py) + (pz * pz) - (radius * radius);

        var discriminant = (b * b) - (4.0 * a * c);

        if (discriminant < 0.0)
        {
            return false;
        }

        var root = Math.Sqrt(discriminant);

        low = (-b - root) / (2.0 * a);
        high = (-b + root) / (2.0 * a);

        return true;
    }

    /// <summary>Splits a point into the coordinate along a cylinder's axis and the two across it.</summary>
    private (double Along, double A, double B) Resolve(double x, double y, double z) => Axis switch
    {
        CylinderAxis.X => (x, y, z),
        CylinderAxis.Y => (y, x, z),
        _ => (z, x, y),
    };

    /// <summary>The cylinder center's component across its axis.</summary>
    private double CenterOf(int which) => Axis switch
    {
        CylinderAxis.X => which == 0 ? CenterY : CenterZ,
        CylinderAxis.Y => which == 0 ? CenterX : CenterZ,
        _ => which == 0 ? CenterX : CenterY,
    };

    /// <summary>The inverse of <see cref="Resolve"/>: an (along, a, b) triple back in world axes.</summary>
    private (double X, double Y, double Z) ToWorld(double along, double a, double b) => Axis switch
    {
        CylinderAxis.X => (along, a, b),
        CylinderAxis.Y => (a, along, b),
        _ => (a, b, along),
    };

    private (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) PrismBounds()
    {
        var (lowAlong, lowA, lowB) = ToWorld(Math.Min(Lower, Upper), Vertices.Min(v => v.X), Vertices.Min(v => v.Y));
        var (highAlong, highA, highB) = ToWorld(Math.Max(Lower, Upper), Vertices.Max(v => v.X), Vertices.Max(v => v.Y));
        return (lowAlong, lowA, lowB, highAlong, highA, highB);
    }

    /// <summary>Signed distance to the outline in its own plane: nearest edge, signed by the even-odd rule.</summary>
    private double PolygonDistance(double a, double b)
    {
        var count = Vertices.Count;
        var nearest = double.PositiveInfinity;
        var inside = false;

        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            var (ax, ay) = Vertices[j];
            var (bx, by) = Vertices[i];
            var ex = bx - ax;
            var ey = by - ay;
            var px = a - ax;
            var py = b - ay;
            var length2 = (ex * ex) + (ey * ey);
            var t = length2 > 0.0 ? Math.Clamp(((px * ex) + (py * ey)) / length2, 0.0, 1.0) : 0.0;
            var dx = px - (t * ex);
            var dy = py - (t * ey);
            nearest = Math.Min(nearest, (dx * dx) + (dy * dy));

            if ((ay > b) != (by > b))
            {
                var crossing = ax + ((b - ay) * ex / ey);
                if (a < crossing)
                {
                    inside = !inside;
                }
            }
        }

        var distance = Math.Sqrt(nearest);
        return inside ? -distance : distance;
    }

    /// <summary>
    /// How many crossings an entry test holds on the stack before it borrows an array: 1 KiB,
    /// which is a revolved outline of 62 vertices or an extruded one of 126.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An entry test is asked once per stencil arm near the metal, so it must allocate
    /// nothing.</b> The prism and revolve tests each gathered their crossings in a new
    /// <c>List&lt;double&gt;</c>, and the revolve test took each edge's roots from an iterator
    /// and its two cap angles from a new array - so building a mask allocated 5.5 kB a node on
    /// the C-trap's revolved rods and 260 bytes on the linear ion trap's prisms, against the
    /// 105 the mask keeps. Before the bounding-box cull asked each electrode only about the
    /// nodes near it, those figures were 61 kB and 4.2 kB.
    /// </para>
    /// <para>
    /// An outline too long for the stack borrows from the shared pool, which reuses one array
    /// per thread rather than allocating per call, so the test allocates nothing whatever the
    /// vertex count. <c>MaskAllocationTests</c> holds both paths to zero.
    /// </para>
    /// </remarks>
    private const int CrossingsOnStack = 128;

    /// <summary>Where a segment first enters an extruded outline, as a fraction of it.</summary>
    /// <remarks>
    /// The outline is not convex in general, so the segment may enter and leave its
    /// cross-section more than once. Every crossing of an outline edge is found in closed
    /// form; between consecutive crossings the segment is wholly inside or wholly outside the
    /// outline, decided at the midpoint; the first inside interval that also lies within the
    /// axial slab is the entry.
    /// </remarks>
    private double? PrismEntry(
        double fromX, double fromY, double fromZ, double toX, double toY, double toZ, double slack)
    {
        var (fromAlong, fromA, fromB) = Resolve(fromX, fromY, fromZ);
        var (toAlong, toA, toB) = Resolve(toX, toY, toZ);

        if (!Slab(fromAlong, toAlong, Lower, Upper, slack, out var axialLow, out var axialHigh))
        {
            return null;
        }

        // The two ends, and at most one crossing an edge.
        var capacity = Vertices.Count + 2;

        if (capacity <= CrossingsOnStack)
        {
            return PrismEntry(
                stackalloc double[CrossingsOnStack], fromA, fromB, toA - fromA, toB - fromB, axialLow, axialHigh, slack);
        }

        var borrowed = ArrayPool<double>.Shared.Rent(capacity);

        try
        {
            return PrismEntry(borrowed, fromA, fromB, toA - fromA, toB - fromB, axialLow, axialHigh, slack);
        }
        finally
        {
            ArrayPool<double>.Shared.Return(borrowed);
        }
    }

    /// <summary>The prism entry test over its outline, gathering crossings in the space given.</summary>
    private double? PrismEntry(
        Span<double> crossings,
        double fromA,
        double fromB,
        double da,
        double db,
        double axialLow,
        double axialHigh,
        double slack)
    {
        var found = 0;
        crossings[found++] = 0.0;
        crossings[found++] = 1.0;

        var length = slack > 0.0 ? Math.Sqrt((da * da) + (db * db)) : 0.0;

        var count = Vertices.Count;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            var (ax, ay) = Vertices[j];
            var (bx, by) = Vertices[i];
            var ex = bx - ax;
            var ey = by - ay;
            var denominator = (da * ey) - (db * ex);
            if (denominator == 0.0)
            {
                continue;
            }

            var qx = ax - fromA;
            var qy = ay - fromB;
            var t = ((qx * ey) - (qy * ex)) / denominator;
            var u = ((qx * db) - (qy * da)) / denominator;

            // The edge's own span, widened until the segment's line passes within the slack
            // of the corner at that end: a segment in the plane of one side meets the next
            // side at the corner the two share, where u is zero or one to a rounding.
            var span = slack > 0.0 ? slack * length / Math.Abs(denominator) : 0.0;

            if (u < 0.0 || u > 1.0)
            {
                if (u < -span || u > 1.0 + span)
                {
                    continue;
                }

                // Past the corner, within the widening: the crossing of the edge's line lies
                // |u| edge lengths beyond it, which for an edge nearly along the segment is up
                // to a cell away. The crossing the widening exists for is the corner itself,
                // so it is reported at the corner's own place along the segment.
                var (cx, cy) = u < 0.0 ? (ax, ay) : (bx, by);
                t = (((cx - fromA) * da) + ((cy - fromB) * db)) / (length * length);
            }

            if (t > 0.0 && t < 1.0)
            {
                crossings[found++] = t;
            }
        }

        crossings = crossings[..found];
        crossings.Sort();
        for (var k = 0; k + 1 < crossings.Length; k++)
        {
            var start = crossings[k];
            var end = crossings[k + 1];
            if (end <= start)
            {
                continue;
            }

            var middle = 0.5 * (start + end);
            var distance = PolygonDistance(fromA + (da * middle), fromB + (db * middle));

            // On a side, within the slack, is in it: a segment lying in a side's plane has
            // every midpoint on the outline, where the signed distance is zero to a rounding.
            // But only an interval that is on the side from end to end: one whose midpoint
            // is outside by less than the slack and whose start is further out is running
            // up to a side at a grazing angle, and its entry is the crossing that ends it,
            // not where it began - a free node is never within the slack of a surface.
            if (distance > slack
                || (distance > 0.0
                    && (PolygonDistance(fromA + (da * start), fromB + (db * start)) > slack
                        || PolygonDistance(fromA + (da * end), fromB + (db * end)) > slack)))
            {
                continue;
            }

            var entry = Math.Max(start, axialLow);
            var exit = Math.Min(end, axialHigh);
            if (entry <= exit && exit >= 0.0 && entry <= 1.0)
            {
                return Math.Max(entry, 0.0);
            }
        }

        return null;
    }

    /// <summary>A point inside a revolved outline: its profile's middle, halfway round.</summary>
    private (double X, double Y, double Z) RevolveCenter()
    {
        var radius = 0.5 * (Vertices.Min(v => v.X) + Vertices.Max(v => v.X));
        var axial = 0.5 * (Vertices.Min(v => v.Y) + Vertices.Max(v => v.Y));
        var middle = 0.5 * (FromHalfTurns + ToHalfTurns);

        return FromCenter(ToWorld(axial, radius * double.CosPi(middle), radius * double.SinPi(middle)));
    }

    // Where a place counted from a revolved outline's center is.
    private (double X, double Y, double Z) FromCenter((double X, double Y, double Z) at) => (at.X + CenterX, at.Y + CenterY, at.Z + CenterZ);

    /// <summary>The smallest box containing a revolved outline.</summary>
    /// <remarks>
    /// <b>Exact rather than the whole annulus.</b> A quarter-turn sweep occupies a quadrant,
    /// and bounding it by the full ring would quadruple the box the viewport samples a
    /// surface over and the region a coarse level pins. The extremes of an annular sector are
    /// at its two ends and at whichever quarter turns fall inside it, which is a short list
    /// to evaluate.
    /// </remarks>
    private (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)
        RevolveBounds()
    {
        var inner = Vertices.Min(v => v.X);
        var outer = Vertices.Max(v => v.X);

        var from = Math.Min(FromHalfTurns, ToHalfTurns);
        var to = Math.Max(FromHalfTurns, ToHalfTurns);

        var angles = new List<double> { from, to };

        for (var quarter = Math.Ceiling(from * 2.0); quarter <= to * 2.0; quarter += 1.0)
        {
            angles.Add(quarter * 0.5);
        }

        double minA = double.MaxValue, maxA = double.MinValue;
        double minB = double.MaxValue, maxB = double.MinValue;

        foreach (var angle in angles)
        {
            var c = double.CosPi(angle);
            var s = double.SinPi(angle);

            foreach (var radius in (double[])[inner, outer])
            {
                minA = Math.Min(minA, radius * c);
                maxA = Math.Max(maxA, radius * c);
                minB = Math.Min(minB, radius * s);
                maxB = Math.Max(maxB, radius * s);
            }
        }

        var (lowAlong, lowA, lowB) = FromCenter(ToWorld(Vertices.Min(v => v.Y), minA, minB));
        var (highAlong, highA, highB) = FromCenter(ToWorld(Vertices.Max(v => v.Y), maxA, maxB));

        return (
            Math.Min(lowAlong, highAlong), Math.Min(lowA, highA), Math.Min(lowB, highB),
            Math.Max(lowAlong, highAlong), Math.Max(lowA, highA), Math.Max(lowB, highB));
    }

    /// <summary>The exact signed distance to a revolved outline.</summary>
    /// <remarks>
    /// <para>
    /// <b>Inside the sweep it is the profile's own two-dimensional distance, exactly.</b> A
    /// copy of the profile stands at every angle in the sweep, so for a query at an angle
    /// within it the nearest copy is the one at that very angle - turning either way only
    /// adds arc. So this reduces to <see cref="PolygonDistance"/> in the (radius, axial)
    /// half-plane, which is the same reduction an axisymmetric solve makes for a field.
    /// </para>
    /// <para>
    /// <b>Outside it, the nearest feature is an end cap</b>, which is the filled profile
    /// standing in a half-plane. The query splits into a component in that plane and one
    /// perpendicular to it; the in-plane part goes through the outline's distance and the two
    /// combine as a box's do. That is exact at the cap face and exact along the edge where
    /// the cap meets the swept surface, which is where a cut cell needs it.
    /// </para>
    /// </remarks>
    private double RevolveDistance(double x, double y, double z)
    {
        var (along, a, b) = Resolve(x - CenterX, y - CenterY, z - CenterZ);
        var radius = Math.Sqrt((a * a) + (b * b));

        if (SweepsFully)
        {
            return PolygonDistance(radius, along);
        }

        var from = Math.Min(FromHalfTurns, ToHalfTurns);
        var to = Math.Max(FromHalfTurns, ToHalfTurns);

        // Half turns in (-1, 1], brought up into [from, from + 2) so that "within the
        // sweep" is a plain interval test rather than a case analysis about wrapping.
        var angle = double.Atan2Pi(b, a);

        while (angle < from)
        {
            angle += 2.0;
        }

        while (angle >= from + 2.0)
        {
            angle -= 2.0;
        }

        if (angle <= to)
        {
            return PolygonDistance(radius, along);
        }

        var cap = angle - to <= from + 2.0 - angle ? to : from;

        var c = double.CosPi(cap);
        var s = double.SinPi(cap);

        var inPlane = (a * c) + (b * s);
        var outOfPlane = (b * c) - (a * s);

        var across = Math.Max(PolygonDistance(inPlane, along), 0.0);

        return Math.Sqrt((across * across) + (outOfPlane * outOfPlane));
    }

    /// <summary>Where a segment first enters a revolved outline, as a fraction of it.</summary>
    /// <remarks>
    /// <para>
    /// <b>Closed form, because every edge of the profile revolves into a quadric.</b> A
    /// slanted edge sweeps a cone, one parallel to the axis a cylinder, one perpendicular to
    /// it an annular disk - and a segment meets each of those at the roots of a quadratic.
    /// So this is the prism's method with the edge lines replaced by the surfaces they turn
    /// into: find every crossing exactly, then decide each interval between consecutive
    /// crossings at its midpoint, since between two crossings the segment is wholly inside
    /// or wholly outside.
    /// </para>
    /// <para>
    /// <b>The algebra admits a cone's mirror image and the geometry does not.</b> Squaring
    /// the profile radius loses its sign, so a root can land where the swept radius would be
    /// negative - on the reflected half of the double cone, which is not part of the
    /// electrode. Those are dropped by checking the radius the edge implies is not negative.
    /// </para>
    /// </remarks>
    private double? RevolveEntry(
        double fromX, double fromY, double fromZ, double toX, double toY, double toZ, double slack)
    {
        // The two ends, at most two roots an edge, and the two caps. See CrossingsOnStack.
        var capacity = (2 * Vertices.Count) + 4;

        if (capacity <= CrossingsOnStack)
        {
            return RevolveEntry(stackalloc double[CrossingsOnStack], fromX, fromY, fromZ, toX, toY, toZ, slack);
        }

        var borrowed = ArrayPool<double>.Shared.Rent(capacity);

        try
        {
            return RevolveEntry(borrowed, fromX, fromY, fromZ, toX, toY, toZ, slack);
        }
        finally
        {
            ArrayPool<double>.Shared.Return(borrowed);
        }
    }

    /// <summary>The revolve entry test, gathering crossings in the space given.</summary>
    private double? RevolveEntry(
        Span<double> crossings,
        double fromX,
        double fromY,
        double fromZ,
        double toX,
        double toY,
        double toZ,
        double slack)
    {
        var (fromAlong, fromA, fromB) = Resolve(fromX - CenterX, fromY - CenterY, fromZ - CenterZ);
        var (toAlong, toA, toB) = Resolve(toX - CenterX, toY - CenterY, toZ - CenterZ);

        var dAlong = toAlong - fromAlong;
        var dA = toA - fromA;
        var dB = toB - fromB;

        var found = 0;
        crossings[found++] = 0.0;
        crossings[found++] = 1.0;

        var count = Vertices.Count;

        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            var (r0, h0) = Vertices[j];
            var (r1, h1) = Vertices[i];

            var dh = h1 - h0;

            // FLAT TO WITHIN WHAT THE COORDINATES CARRY, not flat exactly - and testing that
            // against zero is what made a symmetric electrode solve to an asymmetric field.
            // An outline is written as expressions, so a face meant to be flat comes out flat
            // only to rounding: the C-trap's inner rod has its last hyperbola vertex at
            // 3.0000000000000009 mm meeting a corner at 3.0000000000000001, an edge sloping by
            // 8.7e-19 m. Compared with zero that is not a disk but a cone of slope 2e15, whose
            // quadratic is so ill-conditioned that the root is lost and the crossing simply
            // disappears. The same rod's other face WAS exactly flat, because -rodHalfWidth and
            // the run's first vertex round the same way - so one side of a mirror-symmetric
            // electrode got its cut cell and the other did not, and a field with a plane of
            // symmetry came out 11 percent asymmetric across it. The conductor mask was
            // right, which is what made it hard to see.
            var scale = Math.Abs(h0) + Math.Abs(h1) + Math.Abs(r1 - r0);

            if (Math.Abs(dh) <= 1e-12 * scale)
            {
                // An annular disk: one plane, met once, at a radius the edge has to span.
                if (dAlong == 0.0)
                {
                    continue;
                }

                var flat = (h0 - fromAlong) / dAlong;

                if (flat > 0.0 && flat < 1.0)
                {
                    crossings[found++] = flat;
                }

                continue;
            }

            // On the edge the radius is a linear function of the axial coordinate, so the
            // swept surface is a^2 + b^2 = (g0 + g1 t)^2 - a quadratic in the segment
            // parameter whichever of cone, cylinder or plane it happens to be.
            var slope = (r1 - r0) / dh;
            var g0 = r0 + (slope * (fromAlong - h0));
            var g1 = slope * dAlong;

            var roots = Roots(
                (dA * dA) + (dB * dB) - (g1 * g1),
                2.0 * ((fromA * dA) + (fromB * dB) - (g0 * g1)),
                (fromA * fromA) + (fromB * fromB) - (g0 * g0),
                out var first,
                out var second);

            if (roots > 0 && OnEdge(first, g0, g1, fromAlong, dAlong, h0, dh, slack))
            {
                crossings[found++] = first;
            }

            if (roots > 1 && OnEdge(second, g0, g1, fromAlong, dAlong, h0, dh, slack))
            {
                crossings[found++] = second;
            }
        }

        if (!SweepsFully)
        {
            for (var side = 0; side < 2; side++)
            {
                var cap = side == 0 ? FromHalfTurns : ToHalfTurns;
                var c = double.CosPi(cap);
                var s = double.SinPi(cap);

                var offset = (fromB * c) - (fromA * s);
                var rate = (dB * c) - (dA * s);

                if (rate == 0.0)
                {
                    continue;
                }

                var crossing = -offset / rate;

                if (crossing > 0.0 && crossing < 1.0)
                {
                    crossings[found++] = crossing;
                }
            }
        }

        crossings = crossings[..found];
        crossings.Sort();

        for (var k = 0; k + 1 < crossings.Length; k++)
        {
            var start = crossings[k];
            var end = crossings[k + 1];

            if (end <= start)
            {
                continue;
            }

            var middle = 0.5 * (start + end);

            // Within the slack of the surface is on it: a segment lying in a flat face or an
            // end cap has every midpoint there, at a signed distance of zero to a rounding -
            // and both its ends, which is what separates it from an interval running up to
            // the surface at a grazing angle from further out. See PrismEntry.
            // Of the outline alone: the segment is turned back already, and the holes are the
            // caller's. A stretch with a hole in the middle of it is metal at both ends.
            double At(double fraction) => RevolveDistance(
                fromX + ((toX - fromX) * fraction),
                fromY + ((toY - fromY) * fraction),
                fromZ + ((toZ - fromZ) * fraction));

            var distance = At(middle);

            if (distance <= 0.0 || (distance <= slack && At(start) <= slack && At(end) <= slack))
            {
                return Math.Max(start, 0.0);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a root of an edge's quadratic is a crossing: inside the segment, on the swept
    /// side of the axis rather than the cone's mirror image, and within the edge's own span.
    /// </summary>
    private static bool OnEdge(
        double root, double g0, double g1, double fromAlong, double dAlong, double h0, double dh, double slack)
    {
        if (root <= 0.0 || root >= 1.0 || g0 + (g1 * root) < 0.0)
        {
            return false;
        }

        var fraction = (fromAlong + (dAlong * root) - h0) / dh;

        // Widened by the slack: a segment in the plane of a flat face meets the surface the
        // next edge sweeps exactly where the two join, at a fraction of zero or one to a
        // rounding. A crossing too many costs nothing; one too few loses the entry.
        var span = slack / Math.Abs(dh);

        return fraction >= -span && fraction <= 1.0 + span;
    }

    /// <summary>The real roots of a quadratic, which may be linear when its leading term is not there.</summary>
    /// <returns>
    /// How many roots there are: none, one in <paramref name="first"/>, or two in the order the
    /// quadratic formula gives them, minus before plus.
    /// </returns>
    /// <remarks>
    /// Out parameters rather than an iterator, which allocated an enumerator for every sloping
    /// edge of every profile on every arm a mask asked about. See <see cref="CrossingsOnStack"/>.
    /// </remarks>
    private static int Roots(double a, double b, double c, out double first, out double second)
    {
        first = 0.0;
        second = 0.0;

        if (a == 0.0)
        {
            if (b != 0.0)
            {
                first = -c / b;
                return 1;
            }

            return 0;
        }

        var discriminant = (b * b) - (4.0 * a * c);

        if (discriminant < 0.0)
        {
            return 0;
        }

        var root = Math.Sqrt(discriminant);

        first = (-b - root) / (2.0 * a);
        second = (-b + root) / (2.0 * a);

        return 2;
    }
}
