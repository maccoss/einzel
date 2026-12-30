using System.Text.Json.Nodes;

using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

using static Einzel.Commands.ModelFormulas;

namespace Einzel.Commands;

/// <summary>Making an electrode larger or smaller at one of its faces.</summary>
public static partial class ElectrodeCommand
{
    /// <summary>The face of a disk, a sphere or a cylinder that is all the way round it.</summary>
    public const string Radius = "radius";

    /// <summary>Every face an electrode may have, as a command line spells it.</summary>
    /// <remarks>
    /// Named by the axis and which end of it, since left and right are the picture's. In a cross-section
    /// turned into rings <c>high-y</c> is the outside of the ring and <c>low-y</c> its bore. In a volume a ring's are <see cref="Radius"/> and <see cref="Inside"/>, and a part of one's <see cref="Begins"/> and <see cref="Ends"/> as well.
    /// </remarks>
    public static IReadOnlyList<string> Faces { get; } = ["low-x", "high-x", "low-y", "high-y", "low-z", "high-z", Radius, Inside, Begins, Ends];

    /// <summary>Makes an electrode larger or smaller at one face, leaving its other faces where they are.</summary>
    /// <param name="modelPath">The model document.</param>
    /// <param name="name">Its name; one copy's name resizes the whole repeated set.</param>
    /// <param name="face">Which face, of <see cref="Faces"/>.</param>
    /// <param name="grow">How much larger, in millimeters: how far the face goes outward, and less than zero for smaller. In degrees where a part of a ring begins or ends.</param>
    /// <param name="element">The field element, or null where the name is in one only.</param>
    /// <returns>The document as it would be, and what changed. Nothing is written.</returns>
    /// <remarks>
    /// Written by the rule a move is: a formula stays a formula. The settings changed are ones only this
    /// electrode's size and place use, where one or two of them give the change; otherwise the face is given
    /// a setting of its own.
    /// </remarks>
    /// <exception cref="EinzelException">There is no such electrode, or it has no such face.</exception>
    public static (string Text, ElectrodeEditOutcome Outcome) Resize(
        string modelPath, string name, string face, double grow, int? element = null)
    {
        ArgumentNullException.ThrowIfNull(face);

        var edit = new Editing(modelPath);
        var target = edit.Find(name, element);

        Require(
            double.IsFinite(grow) && grow != 0.0, FlagPath.Of(GoesRound(face) ? "grow-deg" : "grow-mm"),
            GoesRound(face) ? "a change of how far round it goes is a finite angle other than zero" : "a change of size is a finite distance other than zero",
            $"give {(GoesRound(face) ? "degrees" : "millimeters")}, less than zero to make it smaller");

        edit.Resize(target, face, GoesRound(face) ? grow : 1e-3 * grow);

        return edit.Finish("resize", target);
    }

    // How near the axis is on it, in millimeters.
    private const double AxisMm = 1e-9;

    // The faces of a shape that can be moved by themselves. A ring that reaches the axis has no bore, and so no face there.
    private static IEnumerable<string> FacesOf(JsonObject solve, JsonObject shape, bool volume, bool solid) =>
        Faces.Where(f => FaceOf(solve, shape, volume, f) is not null && !(solid && Bore(solve, f)));

    // A turned shape with a hole that does not turn with it.
    private static bool Stuck(JsonObject shape) => Tilted(shape) && HasHoles(shape) && !HolesTurn(shape);

    private static bool Bore(JsonObject solve, string face) => Rings(solve) && face == "low-y";

    /// <summary>
    /// The quantity that places a face, the ones the other end and the middle are placed by, and which way
    /// along it is outward; null where the shape has no such face to move.
    /// </summary>
    private static (string Key, string? Opposite, string? Middle, int Outward)? FaceOf(
        JsonObject solve, JsonObject shape, bool volume, string face)
    {
        var kind = (string?)shape["shape"];

        // The faces of a cross-section turned as a whole do not face along the instrument's axes. Nor do those of a turned shape, which are
        // called by its own; but a hole in it that does not turn with it is in neither's.
        if (Turned(solve) || Stuck(shape))
        {
            return null;
        }

        if (face == Radius)
        {
            return kind is "disk" or "sphere" or "cylinder" ? (Radius, null, null, 1) : null;
        }

        var axis = Array.IndexOf(AxisNames, face[^1..]);
        var high = face.StartsWith("high-", StringComparison.Ordinal);

        if (axis < 0 || (!volume && axis == 2) || !Faces.Contains(face, StringComparer.Ordinal))
        {
            return null;
        }

        var letter = AxisNames[axis].ToUpperInvariant();
        var (low, top, middle) = kind switch
        {
            "rectangle" or "box" => ("min" + letter, "max" + letter, null),
            "cylinder" when AxisNames[axis] == ((string?)shape["axis"] ?? "z") => ("lower", "upper", "center" + letter),
            "prism" when AxisNames[axis] == ((string?)shape["axis"] ?? "z") => ("lower", "upper", null),
            _ => ((string?)null, (string?)null, (string?)null),
        };

        return low is null ? null : high ? (top!, low, middle, 1) : (low, top, middle, -1);
    }

    /// <summary>
    /// Whether an electrode has no metal: one of its holes takes all of it. A hole is convex, so it does where it takes the
    /// outermost points.
    /// </summary>
    private static bool Hollow(CompiledModel model, int element, string name, bool repeated)
    {
        const double Slack = 1e-12;

        if (model.Fields[element].Solve3D is { } volume)
        {
            return volume.Electrodes.Where(e => e.Holes.Count > 0 && Names(name, repeated, e.Name)).Select(InItsOwnAxes).Any(e =>
            {
                var (low, high) = (new[] { e.Bounds.MinX, e.Bounds.MinY, e.Bounds.MinZ }, new[] { e.Bounds.MaxX, e.Bounds.MaxY, e.Bounds.MaxZ });
                var ends = Outermost(low, high, e.Shape == Electrode3DShape.Cylinder ? (int)e.Axis : null, e.Shape == Electrode3DShape.Sphere).ToList();

                return e.Holes.Any(h => ends.All(p => h.SignedDistance(p[0], p[1], p[2]) <= Slack));
            });
        }

        return (model.Fields[element].Solve?.Electrodes ?? []).Where(e => e.Holes.Count > 0 && Names(name, repeated, e.Name)).Any(e =>
        {
            if (PlaneBounds(e) is not { } bounds)
            {
                return false;
            }

            // A disk is a cylinder's end.
            double[] low = [1e-3 * bounds.Low[0], 1e-3 * bounds.Low[1], 0.0], high = [1e-3 * bounds.High[0], 1e-3 * bounds.High[1], 0.0];
            var ends = Outermost(low, high, e.Shape == ElectrodeShape.Disk ? 2 : null, sphere: false).ToList();

            return e.Holes.Any(h => ends.All(p => h.SignedDistance(p[0], p[1]) <= Slack));
        });
    }

    // A turned shape as it is before the turn, with the holes that turn with it: the boxes round the two are then theirs and not round their corners.
    private static CompiledElectrode3D InItsOwnAxes(CompiledElectrode3D e) =>
        e.Shape != Electrode3DShape.Mesh && e.TurnedBy(aboutMiddle: true) is not null && e.Holes.All(h => h.TurnedWith is not null) ? e.Unturned(aboutMiddle: true) : e;

    // Points no part of a shape is outside the hull of: the rims of a cylinder, a sphere all over, and the corners of the box
    // round anything else, which may be farther out than it is and then only miss an electrode that is gone.
    private static IEnumerable<double[]> Outermost(double[] low, double[] high, int? along, bool sphere)
    {
        const int Round = 64;

        double[] middle = [.. low.Zip(high, (a, b) => 0.5 * (a + b))];

        if (sphere)
        {
            var radius = 0.5 * (high[0] - low[0]);

            for (var i = 0; i <= Round / 2; i++)
            {
                for (var k = 0; k < Round; k++)
                {
                    var (up, turn) = (Math.PI * i / (Round / 2), 2.0 * Math.PI * k / Round);

                    yield return
                    [
                        middle[0] + (radius * Math.Sin(up) * Math.Cos(turn)),
                        middle[1] + (radius * Math.Sin(up) * Math.Sin(turn)),
                        middle[2] + (radius * Math.Cos(up)),
                    ];
                }
            }
        }
        else if (along is { } axis)
        {
            var (u, v) = ((axis + 1) % 3, (axis + 2) % 3);

            for (var k = 0; k < 2 * Round; k++)
            {
                var point = (double[])middle.Clone();
                var turn = 2.0 * Math.PI * (k / 2) / Round;

                point[axis] = k % 2 == 0 ? low[axis] : high[axis];
                point[u] += 0.5 * (high[u] - low[u]) * Math.Cos(turn);
                point[v] += 0.5 * (high[v] - low[v]) * Math.Sin(turn);
                yield return point;
            }
        }
        else
        {
            for (var k = 0; k < 8; k++)
            {
                yield return [(k & 1) == 0 ? low[0] : high[0], (k & 2) == 0 ? low[1] : high[1], (k & 4) == 0 ? low[2] : high[2]];
            }
        }
    }

    /// <summary>Whether a hole that came out of an electrode's side no longer does.</summary>
    private static bool Stopped(CompiledModel before, CompiledModel after, int element, string name, bool repeated)
    {
        static List<(double[] Low, double[] High, List<(double[] Low, double[] High)> Holes)> Of(CompiledModel model, int element, Func<string, bool> mine)
        {
            static (double[], double[]) Volume(CompiledElectrode3D e) =>
                ([e.Bounds.MinX, e.Bounds.MinY, e.Bounds.MinZ], [e.Bounds.MaxX, e.Bounds.MaxY, e.Bounds.MaxZ]);
            static (double[], double[]) Plane(CompiledElectrode e) => PlaneBounds(e) is { } b
                ? ([.. b.Low.Select(v => 1e-3 * v)], [.. b.High.Select(v => 1e-3 * v)]) : ([], []);

            return model.Fields[element].Solve3D is { } volume
                ? [.. volume.Electrodes.Where(e => mine(e.Name)).Select(InItsOwnAxes).Select(e => (Volume(e).Item1, Volume(e).Item2, e.Holes.Select(Volume).ToList()))]
                : [.. (model.Fields[element].Solve?.Electrodes ?? []).Where(e => mine(e.Name)).Select(e => (Plane(e).Item1, Plane(e).Item2, e.Holes.Select(Plane).ToList()))];
        }

        bool Mine(string n) => Names(name, repeated, n);
        static bool Out(double metal, double hole, int way) => way * (hole - metal) >= -1e-12;

        return Of(before, element, Mine).Zip(Of(after, element, Mine)).Any(e =>
            e.First.Holes.Zip(e.Second.Holes).Any(h => Enumerable.Range(0, e.First.Low.Length).Any(a =>
                (Out(e.First.Low[a], h.First.Low[a], -1) && !Out(e.Second.Low[a], h.Second.Low[a], -1))
                || (Out(e.First.High[a], h.First.High[a], 1) && !Out(e.Second.High[a], h.Second.High[a], 1)))));
    }

    /// <summary>Whether a mouth of a hole is behind metal that was open before.</summary>
    /// <remarks>
    /// Asked of the metal at the mouth and not of the box round the electrode, since a corner drawn out to one side makes the box larger and
    /// covers nothing.
    /// </remarks>
    private static bool Covered(CompiledModel before, CompiledModel after, int element, string name, bool repeated)
    {
        var (was, now) = (Mouths(before), Mouths(after));

        return was.Count == now.Count && was.Zip(now).Any(m => !m.First && m.Second);

        List<bool> Mouths(CompiledModel model)
        {
            var covered = new List<bool>();

            if (model.Fields[element].Solve3D is { } volume)
            {
                foreach (var e in volume.Electrodes.Where(e => Names(name, repeated, e.Name)))
                {
                    foreach (var h in e.Holes)
                    {
                        covered.AddRange(Behind(
                            [h.Bounds.MinX, h.Bounds.MinY, h.Bounds.MinZ], [h.Bounds.MaxX, h.Bounds.MaxY, h.Bounds.MaxZ], p => e.SignedDistance(p[0], p[1], p[2])));
                    }
                }

                return covered;
            }

            foreach (var e in (model.Fields[element].Solve?.Electrodes ?? []).Where(e => Names(name, repeated, e.Name)))
            {
                foreach (var b in e.Holes.Select(PlaneBounds).OfType<(double[] Low, double[] High)>())
                {
                    covered.AddRange(Behind([.. b.Low.Select(v => 1e-3 * v)], [.. b.High.Select(v => 1e-3 * v)], p => e.SignedDistance(p[0], p[1])));
                }
            }

            return covered;
        }

        // Each way out of a hole's box, low and high along each axis: whether there is metal a hair past it, in its middle or near its rim.
        static IEnumerable<bool> Behind(double[] low, double[] high, Func<double[], double> metal)
        {
            const double Hair = 1e-7;

            for (var axis = 0; axis < low.Length; axis++)
            {
                foreach (var end in new[] { low[axis] - Hair, high[axis] + Hair })
                {
                    double[] middle = [.. low.Zip(high, (a, b) => 0.5 * (a + b))];
                    middle[axis] = end;
                    var points = new List<double[]> { middle };

                    foreach (var other in Enumerable.Range(0, low.Length).Where(o => o != axis))
                    {
                        foreach (var way in new[] { -0.45, 0.45 })
                        {
                            var at = (double[])middle.Clone();
                            at[other] += way * (high[other] - low[other]);
                            points.Add(at);
                        }
                    }

                    yield return points.Exists(p => metal(p) < 0.0);
                }
            }
        }
    }

    private sealed partial class Editing
    {
        // Settings, with how much each is to change by, in meters or in radians.
        private sealed record Change(IReadOnlyList<(string Setting, double By)> Settings);

        // Whether a resize takes all there is of an electrode between two faces, or of its radius.
        private bool _emptied;

        public void Resize(Target target, string face, double grow)
        {
            // How large the bore of each copy is, where the electrode is a ring and its bore is known.
            var ring = target.Volume && _values is not null ? SidesOf(target.Electrode, q => At(target, q, 0)) : null;
            var bored = ring is null ? Bore(target.Solve, face) : face == Inside;
            List<double> bores = ring is not null ? [.. Copies(target).Select(copy => 1e3 * At(target, ring.Inner[0], copy)).OfType<double>()]
                : Rings(target.Solve) && FaceOf(target.Solve, target.Electrode, target.Volume, "low-y") is { } inside
                && target.Electrode[inside.Key] is JsonObject bore
                ? [.. Copies(target).Select(copy => 1e3 * At(target, bore, copy)).OfType<double>()] : [];
            var solid = bores.Count > 0 && bores.All(r => r <= AxisMm);

            var part = ring is not null && _before.Model is { } model
                && RingsOf(model, target.Element, target.Name, target.Electrode["repeat"] is not null) is { Count: > 0 } rings && !rings.Exists(r => r.Whole);

            if (GoesRound(face) && part && !Turned(target.Solve) && !Stuck(target.Electrode))
            {
                Sweep(target, face, grow);
                return;
            }

            if (SideAt(target, ring, face) is not { } at || (solid && bored))
            {
                var has = ring is not null ? RingFaces(target.Solve, target.Electrode, ring, solid, part) : FacesOf(target.Solve, target.Electrode, target.Volume, solid).ToList();

                throw Refusal(
                    FlagPath.Of("face"), $"'{target.Name}' has no face '{face}' that can be moved by itself",
                    has.Count > 0 ? $"it has {string.Join(", ", has)}"
                    : Turned(target.Solve) ? "it is tilted, so its faces are not along the instrument's axes: change its settings instead"
                    : Tilted(target.Electrode) ? "it is turned and has a hole that does not turn with it: fill the hole, or change its settings instead"
                    : $"its shape is '{(string?)target.Electrode["shape"]}', whose size is in its own settings");
            }

            // A radius is not less than nothing: past the axis there is no more metal to add, and nothing would change but the file.
            if (bored && grow > 0.0 && bores.Count > 0 && bores.Min() is var least && least - (1e3 * grow) < -AxisMm)
            {
                throw Refusal(
                    FlagPath.Of("grow-mm"), $"the bore of '{target.Name}' is {Said(Math.Max(0.0, least))} mm in radius, so it cannot be made {Said(1e3 * grow)} mm smaller",
                    least > AxisMm ? $"{Said(least)} mm closes it" : "one of its copies has no bore already");
            }

            var by = at.Outward * grow;
            var back = Swung(target, face, by);

            // Measured before the change, so that it is known of a model that does not validate too. A sheet is a thing a
            // model may declare, and one may be made wider; nobody makes one by taking the last of an electrode away.
            _emptied = grow < 0.0 && Copies(target).Any(copy =>
                (at.Across is null ? 0.0 : at.Across is [JsonObject other, ..] ? At(target, other, copy) : null) is { } far
                && At(target, at.Goes[0], copy) is { } near && (at.Outward * (near - far)) + grow <= 1e-12);

            var said = $"{target.Name} {Said(1e3 * Math.Abs(grow))} mm {(grow > 0.0 ? "larger" : "smaller")} at {face}";
            var through = Through(target, face, at.Goes[0], at.Outward);

            // The face, and the ends of the holes that come out at it.
            List<JsonObject> going = [.. at.Goes, .. through.Select(h => h.End)];
            var formulas = going.Where(q => q["expression"] is not null).ToList();

            foreach (var number in going.Where(q => q["expression"] is null))
            {
                var unit = UnitRegistry.Resolve((string?)number["unit"] ?? string.Empty);

                number["value"] = Tidy((double)number["value"]! + (by / unit.SiFactor));
            }

            if (through.Count > 0)
            {
                _changed.Add($"{(through.Count == 1 ? "the hole" : $"{through.Count} holes")} coming out at {face} of {target.Name} went with it, to stay open");
            }

            if (formulas.Count == 0)
            {
                _changed.Add($"{said}: that face is written as a number, which was changed");
                MoveBack(target, $"the side across from {face}", back);
                return;
            }

            // A cylinder's middle along its own axis is asked for by the format and says nothing its ends
            // do not, so it may go with them.
            string[] goes = [.. formulas.Select(q => (string)q["expression"]!)];
            string[] stays = [.. (at.Across ?? []).Concat(through.Select(h => h.Far)).Select(Formula).OfType<string>()];
            string[] spare = [.. new[] { at.Middle }.Concat(through.Select(h => h.Middle)).Select(Formula).OfType<string>()];

            if (Sizing(target, goes, stays, spare, by) is not { } change)
            {
                var setting = Unused(Stem(target.Name) + "Grow" + (face == Radius ? "Radius" : string.Concat(face.Split('-').Select(w => char.ToUpperInvariant(w[0]) + w[1..]))));

                Parameters[setting] = Setting(
                    0.0, "mm", $"How much larger '{target.Name}' has been made at {face} than the model's other settings make it.");

                foreach (var formula in formulas)
                {
                    formula["expression"] = With((string)formula["expression"]!, at.Outward, setting);
                }

                _changed.Add($"new setting {setting}, added to the formula for that face of {target.Name}");
                change = new Change([(setting, grow)]);
            }

            Set(said, change);
            MoveBack(target, $"the side across from {face}", back);
        }

        // Carries out a change of settings, and says what each was and is.
        private void Set(string said, Change change)
        {
            var each = change.Settings.Select(c =>
            {
                var parameter = Parameters[c.Setting]!.AsObject();
                var old = (double)parameter["value"]!;
                var now = Tidy(old + (c.By / UnitRegistry.Resolve((string)parameter["unit"]!).SiFactor));

                parameter["value"] = now;
                return $"{c.Setting} {Said(old)} to {Said(now)} {(string)parameter["unit"]!}";
            });

            _changed.Add($"{said}: {string.Join(", ", each)}");
        }

        // The numbers that place a face, those of the side across from it, a middle that may go with it, and which way is outward; null where there is no such face.
        private static (JsonObject[] Goes, JsonNode?[]? Across, JsonNode? Middle, int Outward)? SideAt(Target target, RingSides? ring, string face)
        {
            if (ring is not null)
            {
                return Turned(target.Solve) || Stuck(target.Electrode) || RingFace(target.Electrode, ring, face) is not { } side ? null
                    : (side.Goes, side.Stays, null, side.Outward);
            }

            return FaceOf(target.Solve, target.Electrode, target.Volume, face) is { } at && target.Electrode[at.Key] is JsonObject quantity
                ? ([quantity], at.Opposite is null ? null : [target.Electrode[at.Opposite]], target.Electrode[at.Middle ?? string.Empty], at.Outward)
                : null;
        }

        private void MoveBack(Target target, string stays, double[] back)
        {
            if (back.Any(d => d != 0.0))
            {
                _changed.Add($"{target.Name} turns about its middle, so it is moved as well, and {stays} stays where it is:");
                Move(target, back);
            }
        }

        // How far a turned shape has to go, in millimeters, for the side across from the one that moves to stay where it is. It turns about its middle, which is half way
        // to where that side goes: along the shape, and not along the instrument. A radius leaves the middle where it is.
        private double[] Swung(Target target, string face, double by)
        {
            if (!Tilted(target.Electrode) || (face == Radius && (string?)target.Electrode["shape"] != "revolve"))
            {
                return [0.0, 0.0, 0.0];
            }

            Require(
                _before.Model is not null, FlagPath.Of("name"),
                $"how far '{target.Name}' is turned is not known while the model does not validate", "put right what 'einzel validate' says first");

            var turns = CopiesOf(target).Select(e => e.TurnedBy(aboutMiddle: true)?.Turn ?? Core.Geometry.Rotation3.Identity).Distinct().ToList();

            Require(
                turns.Count == 1, FlagPath.Of("name"),
                $"the copies of '{target.Name}' are each turned by a different angle, so no one change moves the same side of each", "change its settings instead");

            double[] half = [0.0, 0.0, 0.0];

            // Of a part of a ring a radius is a side as well, and so is where it begins: the box round it, whose middle it turns about, goes that way.
            if (OfARing(face))
            {
                var part = RingsOf(_before.Model!, target.Element, target.Name, target.Electrode["repeat"] is not null)[0];
                var (was, now) = (part.Box(null, 0.0), part.Box(face, GoesRound(face) ? by : face == Radius ? 1e3 * by : -1e3 * by));

                half = [.. Enumerable.Range(0, 3).Select(a => 0.5 * (now.Low[a] + now.High[a] - was.Low[a] - was.High[a]))];
            }
            else
            {
                half[Array.IndexOf(AxisNames, face[^1..])] = 0.5e3 * by;
            }

            var (x, y, z) = turns[0].Apply(half[0], half[1], half[2]);

            // To a nanometer, so that what is written in the file and shown in the boxes can be read.
            return [.. new[] { x - half[0], y - half[1], z - half[2] }.Select(d => Math.Round(d, 6))];
        }

        private static string? Formula(JsonNode? quantity) => (string?)quantity?["expression"];

        /// <summary>
        /// The holes that come out at a face: the end of each that is past it, its other end and its middle.
        /// </summary>
        /// <remarks>
        /// A hole is a shape of its own, written a little longer than the metal it goes through, and it is the metal that
        /// is being made longer: left where it is, a plate a millimeter thicker has its aperture stopped up. Not for a
        /// radius, whose hole is a bore that does not come out there; one that does is told of (<see cref="Stopped"/>).
        /// </remarks>
        private List<(JsonObject End, JsonNode? Far, JsonNode? Middle)> Through(Target target, string face, JsonObject quantity, int outward)
        {
            var through = new List<(JsonObject, JsonNode?, JsonNode?)>();

            foreach (var hole in (target.Electrode["subtract"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (face == Radius || FaceOf(target.Solve, hole, target.Volume, face) is not { } at || hole[at.Key] is not JsonObject end)
                {
                    continue;
                }

                if (Copies(target).Any(copy => At(target, quantity, copy) is { } metal && At(target, end, copy) is { } reaches
                    && outward * (reaches - metal) >= -1e-12))
                {
                    through.Add((end, hole[at.Opposite ?? string.Empty], hole[at.Middle ?? string.Empty]));
                }
            }

            return through;
        }

        // Where a quantity is, in meters, for one copy; null where it cannot be worked out.
        private double? At(Target target, JsonObject quantity, int copy)
        {
            if (Formula(quantity) is not { } expression)
            {
                return (double)quantity["value"]! * UnitRegistry.Resolve((string?)quantity["unit"] ?? string.Empty).SiFactor;
            }

            try
            {
                return _values is null ? null : ExpressionEvaluator.Evaluate(expression, Scope(target, copy), "/electrode").SiValue;
            }
            catch (EinzelException)
            {
                return null;
            }
        }

        // The settings as one copy of an electrode sees them.
        private Dictionary<string, Quantity> Scope(Target target, int copy)
        {
            var at = new Dictionary<string, Quantity>(_values!, StringComparer.Ordinal);

            if (target.Electrode["repeat"] is JsonObject repeat)
            {
                at[(string?)repeat["index"] ?? "index"] = Quantity.From(copy, "1");
            }

            return at;
        }

        // A setting an earlier move or resize was written as. It says what was done to one thing, so it is not
        // half of another; the face it was made for finds it by itself.
        private static bool Made(string stem, string setting) =>
            setting.StartsWith(stem, StringComparison.Ordinal)
            && (setting[stem.Length..].StartsWith("Shift", StringComparison.Ordinal) || setting[stem.Length..].StartsWith("Grow", StringComparison.Ordinal));

        /// <summary>
        /// The one or two free settings that move this face by a distance and leave the opposite one where it
        /// is; null where there are none.
        /// </summary>
        /// <remarks>
        /// Two, because a size is as often written as a middle and a length, which is how <c>add</c> writes
        /// one: a face goes out by a millimeter where the length grows by one and the middle goes by half.
        /// Only settings nothing else in the document uses, the same as for a move, and found the same way,
        /// by asking the formulas of every copy and at the distance wanted.
        /// </remarks>
        private Change? Sizing(Target target, string[] goes, string[] stays, string[] spare, double by, Dimension? of = null)
        {
            if (_values is not { } values)
            {
                return null;
            }

            string[] mine = [.. goes, .. stays, .. spare];
            var face = goes[0];
            var free = goes.Concat(stays).SelectMany(ExpressionEvaluator.References).Distinct(StringComparer.Ordinal)
                .Where(n => Parameters[n] is JsonObject declared && declared["value"] is not null
                    && values.TryGetValue(n, out var stands) && stands.Dimension == (of ?? Dimension.LengthDimension)
                    && !SetByAPhase(n) && Uses(n) == mine.Sum(e => Count(e, n)))
                .Order(StringComparer.Ordinal).ToList();

            foreach (var name in free)
            {
                // How far the face goes for each meter of the setting: a half, where the setting is a diameter.
                if (Moved(target, face, [(name, 1e-3)]) is { } went && went != 0.0
                    && Works(target, goes, stays, [(name, by * 1e-3 / went)], by))
                {
                    return new Change([(name, by * 1e-3 / went)]);
                }
            }

            if (stays.Length == 0)
            {
                return null;
            }

            var other = stays[0];
            free.RemoveAll(n => Made(Stem(target.Name), n));

            for (var i = 0; i < free.Count; i++)
            {
                for (var j = i + 1; j < free.Count; j++)
                {
                    if (Moved(target, face, [(free[i], 1e-3)]) is not { } a || Moved(target, face, [(free[j], 1e-3)]) is not { } b
                        || Moved(target, other, [(free[i], 1e-3)]) is not { } c || Moved(target, other, [(free[j], 1e-3)]) is not { } d
                        || Math.Abs((a * d) - (b * c)) <= 1e-9 * (Math.Abs(a * d) + Math.Abs(b * c)))
                    {
                        continue;
                    }

                    var scale = by * 1e-3 / ((a * d) - (b * c));
                    (string, double)[] both = [(free[i], d * scale), (free[j], -c * scale)];

                    if (Works(target, goes, stays, both, by))
                    {
                        return new Change(both);
                    }
                }
            }

            return null;
        }

        // Whether a change does what is wanted in every copy, there and at other distances both ways: a
        // setting that only happens to answer here is not the one that sets the size.
        private bool Works(Target target, string[] goes, string[] stays, (string Setting, double By)[] change, double by) =>
            new[] { by, 1e-3, -2e-3 }.All(step =>
            {
                (string, double)[] scaled = [.. change.Select(c => (c.Setting, c.By * step / by))];

                return goes.All(g => Follows(target, g, scaled, step)) && stays.All(o => Follows(target, o, scaled, 0.0));
            });

        private bool Follows(Target target, string expression, (string Setting, double By)[] change, double want)
        {
            var scale = change.Max(c => Math.Abs(c.By));

            return Copies(target).All(copy => Moved(target, expression, change, copy) is { } went && Math.Abs(went - want) <= 1e-9 * scale);
        }

        private IEnumerable<int> Copies(Target target) =>
            Enumerable.Range(0, target.Electrode["repeat"] is JsonObject repeat ? Whole(repeat["count"]) : 1);

        // How far a formula goes when settings are changed, for one copy; null where it cannot be worked out.
        private double? Moved(Target target, string expression, (string Setting, double By)[] change, int copy = 0)
        {
            var at = Scope(target, copy);

            try
            {
                var from = ExpressionEvaluator.Evaluate(expression, at, "/electrode").SiValue;

                foreach (var (setting, by) in change)
                {
                    at[setting] = Quantity.From(at[setting].SiValue + by, at[setting].Dimension == Dimension.Dimensionless ? "1" : "m");
                }

                return ExpressionEvaluator.Evaluate(expression, at, "/electrode").SiValue - from;
            }
            catch (EinzelException)
            {
                return null;
            }
        }
    }
}
