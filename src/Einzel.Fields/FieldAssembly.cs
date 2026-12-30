using Einzel.Core.Geometry;
using Einzel.Core.Model;
using Einzel.Core.Units;

namespace Einzel.Fields;

/// <summary>
/// Several field elements acting at once, summed.
/// </summary>
/// <remarks>
/// <para>
/// Superposition is exact for electrostatics, so summing element fields and
/// element potentials is the whole implementation. Spec section 10 leans on the
/// same property much harder: solving once per electrode at unit potential turns
/// voltage optimization from a solve-per-iteration problem into arithmetic.
/// </para>
/// <para>
/// The two structural queries do not sum, and each is handled conservatively. A
/// run is field-free only where every element is field-free, so the shortest run
/// wins. Discontinuities are trickier — see
/// <see cref="SignedDistanceToDiscontinuity"/>.
/// </para>
/// </remarks>
public sealed class SuperposedField : IElectrostaticField, IConductorBounded
{
    private readonly IElectrostaticField[] _elements;
    private readonly int[] _members;

    /// <summary>Creates a superposition.</summary>
    /// <param name="elements">The elements to sum.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is null.</exception>
    public SuperposedField(IEnumerable<IElectrostaticField> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        _elements = [.. elements];
        _members = DiscontinuityDistance.MemberOffsets(_elements);
    }

    /// <summary>The elements being summed.</summary>
    public IReadOnlyList<IElectrostaticField> Elements => _elements;

    /// <inheritdoc/>
    /// <remarks>Every element's members, each tracked on its own, so two surfaces at one place do not cancel.</remarks>
    public int DiscontinuityMembers => _members[^1];

    /// <inheritdoc/>
    public double MemberDistanceToDiscontinuity(int member, in Vec3 position) =>
        DiscontinuityDistance.Member(_elements, _members, member, in position);

    /// <inheritdoc/>
    public void MemberDistancesToDiscontinuity(in Vec3 position, Span<double> distances) =>
        DiscontinuityDistance.Members(_elements, _members, in position, distances);

    /// <inheritdoc/>
    public void DiscontinuityMemberGates(Span<int> gates) =>
        DiscontinuityDistance.Gates(_elements, _members, gates);

    /// <inheritdoc/>
    /// <remarks>
    /// The nearest conductor over every element that has any. Potentials
    /// superpose; solid bodies do not, they simply coexist, so this is a union
    /// rather than a sum - which is why it cannot ride on the same loop as the
    /// field itself.
    /// </remarks>
    public double SignedDistanceToConductor(in Vec3 position)
    {
        var nearest = double.PositiveInfinity;

        foreach (var element in _elements)
        {
            if (element is IConductorBounded bounded)
            {
                var distance = bounded.SignedDistanceToConductor(in position);

                if (distance < nearest)
                {
                    nearest = distance;
                }
            }
        }

        return nearest;
    }

    /// <inheritdoc/>
    public string? ConductorAt(in Vec3 position)
    {
        string? nearestName = null;
        var nearest = double.PositiveInfinity;

        foreach (var element in _elements)
        {
            if (element is IConductorBounded bounded)
            {
                var distance = bounded.SignedDistanceToConductor(in position);

                if (distance < nearest)
                {
                    nearest = distance;
                    nearestName = bounded.ConductorAt(in position);
                }
            }
        }

        return nearestName;
    }

    /// <inheritdoc/>
    public Vec3 ElectricFieldAt(in Vec3 position)
    {
        var total = Vec3.Zero;

        foreach (var element in _elements)
        {
            total += element.ElectricFieldAt(in position);
        }

        return total;
    }

    /// <inheritdoc/>
    public double PotentialAt(in Vec3 position)
    {
        var total = 0.0;

        foreach (var element in _elements)
        {
            total += element.PotentialAt(in position);
        }

        return total;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The finest member governs. A sum is resolved no better than its
    /// least-resolved term, and a step that outruns any one element's grid is
    /// stepping over structure that element holds.
    /// </remarks>
    public double ResolutionLength
    {
        get
        {
            var finest = double.PositiveInfinity;

            foreach (var element in _elements)
            {
                finest = Math.Min(finest, element.ResolutionLength);
            }

            return finest;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A run is field-free only where every element is, so the shortest run
    /// governs. Returning less than the true run length is always safe; returning
    /// more would advance an ion in a straight line through a region where it
    /// should have been accelerating.
    /// </remarks>
    public double FieldFreeRunLength(in Vec3 position, in Vec3 direction)
    {
        var shortest = double.PositiveInfinity;

        foreach (var element in _elements)
        {
            shortest = Math.Min(shortest, element.FieldFreeRunLength(in position, in direction));

            if (shortest <= 0.0)
            {
                return 0.0;
            }
        }

        return shortest;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// The elements' measures combined (<see cref="DiscontinuityDistance.Combine"/>): the magnitude
    /// is the distance to the nearest declared discontinuity, which is what a step cap reads.
    /// </para>
    /// <para>
    /// Landing is not decided by it. The integrator tracks every element's members separately
    /// (<see cref="DiscontinuityMembers"/>), so a step crossing two boundaries at once - which
    /// returned this sign to where it started and was missed - lands on the earlier, and two
    /// boundaries at one place are one landing.
    /// </para>
    /// </remarks>
    public double SignedDistanceToDiscontinuity(in Vec3 position)
    {
        var composed = double.PositiveInfinity;

        foreach (var element in _elements)
        {
            composed = DiscontinuityDistance.Combine(
                composed, element.SignedDistanceToDiscontinuity(in position));
        }

        return composed;
    }
}

/// <summary>
/// Builds engine field objects from a validated model.
/// </summary>
/// <remarks>
/// The seam between the declarative document and the engine. It lives here
/// rather than in Einzel.Core because Core is the innermost assembly and cannot
/// reference the field types built from it.
/// </remarks>
public static class FieldAssembly
{
    /// <summary>Builds the field described by a compiled model.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The assembled field.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <exception cref="Core.Errors.EinzelException">A solved element did not converge.</exception>
    /// <remarks>
    /// Throws on a solve that missed its tolerance, rather than handing back a field
    /// that is indistinguishable from a converged one. Callers that produce a
    /// reportable result should use <see cref="BuildReported"/> instead and carry the
    /// warning onto the number, which is what GRD-2 asks for; there is nowhere to
    /// attach a taint on a bare field, so the only honest alternatives here are to
    /// throw or to hide it.
    /// </remarks>
    public static IElectrostaticField Build(CompiledModel model)
    {
        var (field, warnings) = BuildReported(model);

        ThrowIfDefective(warnings);

        return field;
    }

    /// <summary>
    /// Refuses, as <see cref="Build"/> does, when the warnings an assembly earned say the
    /// field is wrong rather than qualified.
    /// </summary>
    /// <param name="warnings">The warnings <see cref="BuildReported"/> returned.</param>
    /// <exception cref="ArgumentNullException"><paramref name="warnings"/> is null.</exception>
    /// <exception cref="Core.Errors.EinzelException">A warning is a validity violation.</exception>
    /// <remarks>
    /// For a caller that has somewhere to carry the other warnings and still must not
    /// compute on a field the engine knows is wrong: <c>einzel test</c>, whose assertions
    /// carry what their figure earned but which refuses a solve that left the applied range.
    /// </remarks>
    public static void ThrowIfDefective(IReadOnlyList<Core.Results.ValidityWarning> warnings)
    {
        ArgumentNullException.ThrowIfNull(warnings);

        // Narrowed from "any warning at all" to "any warning saying the field is WRONG",
        // and the distinction is about WHO KNOWS THE THING, not about how bad it is.
        //
        // An unconverged solve is evidence only the engine has: nothing in the document
        // says the residual missed its tolerance, the field looks identical either way, and
        // a bare field has no envelope to carry it on. Dropping that silently is the seam
        // this project has already lost numbers at, so refusing is the only honest option.
        //
        // A region's potential step is not that. It is a consequence of geometry the author
        // wrote down and can see, the field is exactly what the document declares, and the
        // trajectory across it is exactly right. Refusing every one would make `Build`
        // unusable for the composed beamlines a region exists to enable, in exchange for
        // repeating something the document already says.
        var defects = warnings
            .Where(w => w.Severity == Core.Results.WarningSeverity.ValidityViolation)
            .ToList();

        if (defects.Count > 0)
        {
            // The error class stays the solve's (exit 4, as `einzel solve` exits on either
            // finding), but the warning's own code leads the constraint and the advice is the
            // defect's: a field whose nodes leave the applied range may have met its residual,
            // and telling its reader to go and look at the residual sends them to the one
            // number that says nothing is wrong.
            var first = defects[0];
            var outside = first.Code == Solved.MaximumPrinciple.Code;

            throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
            {
                Code = Core.Errors.ErrorCodes.ConvergenceFailed,
                Path = "/fields",
                Constraint = $"{first.Code}: {first.Message}",
                Suggestion = outside
                    ? "the solve's nodes leave the range of what was applied to it, whatever its "
                        + "residual says; run 'einzel solve' to see which element and channel, and "
                        + "change the cell size so the smallest electrode spans several cells"
                    : "run 'einzel solve' to see the residual and the convergence factor "
                        + "for every element and channel, or use FieldAssembly.BuildReported to carry "
                        + "the warning onto a result instead of failing",
            });
        }
    }

    /// <summary>Builds the field, and the warnings its solves earned.</summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The assembled field, and any non-suppressible warnings.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>
    /// A solved field that missed its tolerance is not distinguishable from one that
    /// met it by looking at it, so the evidence has to travel separately. The
    /// segmented quadrupole lost its ion at the wrong working point for a whole
    /// revision because the report saying so was discarded at this seam.
    /// </remarks>
    public static (IElectrostaticField Field, IReadOnlyList<Core.Results.ValidityWarning> Warnings)
        BuildReported(CompiledModel model)
    {
        var (field, warnings, _) = BuildMapped(model);

        return (field, warnings);
    }

    /// <summary>How many fields a flow of work has assembled, counted while a test asks.</summary>
    internal sealed class Counter
    {
        /// <summary>The assemblies counted so far.</summary>
        public int Builds;
    }

    // Set within a test, through CountBuildsForTest, and per flow so tests running in parallel each
    // count only their own.
    private static readonly AsyncLocal<Counter?> BuildCount = new();

    /// <summary>Counts every field assembled in the calling flow, until disposed.</summary>
    /// <param name="counter">The count, read after the work.</param>
    /// <returns>What stops counting, and restores any count in force before.</returns>
    /// <remarks>
    /// What a cost test can assert that a stopwatch cannot: whether a sweep solves once or once per
    /// member is a count, and a count does not depend on what else the machine is doing.
    /// </remarks>
    internal static IDisposable CountBuildsForTest(out Counter counter)
    {
        var before = BuildCount.Value;
        counter = new Counter();
        BuildCount.Value = counter;
        return new RestoreCount(before);
    }

    private sealed class RestoreCount(Counter? before) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => BuildCount.Value = before;
    }

    private sealed class Shared
    {
        public (IReadOnlyList<CompiledField> Elements, double AccelerationPotentialSi)? Of;
        public (IElectrostaticField, IReadOnlyList<Core.Results.ValidityWarning>, IReadOnlyList<FieldLeaf>) Built;

        // What ShareApart holds, for as long as this is held.
        public Shared? Apart;
    }

    private static readonly AsyncLocal<Shared?> Sharing = new();

    /// <summary>
    /// Builds a model's field once for all that asks for it in the calling flow, until disposed.
    /// </summary>
    /// <returns>What ends the sharing and lets the field go.</returns>
    /// <remarks>
    /// <para>
    /// For work that asks many questions of one model, as a list of figures does: each would assemble,
    /// and solve, the same field. It is the same object handed out again, so every number is the one a
    /// field of its own would give, to the bit, and there is nothing to say about it - unlike
    /// <see cref="Solved.SolveReuse"/>, which adds up other solutions.
    /// </para>
    /// <para>
    /// One field at a time, the last asked for. Two models have the same one when they hold the same list of
    /// field elements and the same accelerating potential, which are the two things <see cref="Assemble"/> is
    /// handed: a figure that flies a changed cloud, or one species of a mixture, asks with a copy of the model.
    /// </para>
    /// </remarks>
    public static IDisposable ShareWithin()
    {
        var before = Sharing.Value;
        Sharing.Value = new Shared();

        return new StopSharing(before);
    }

    /// <summary>
    /// Shares a second field beside the one <see cref="ShareWithin"/> holds, until disposed: the coarser mesh's, which several figures of one model each ask how far they move on.
    /// </summary>
    /// <returns>What goes back to the first.</returns>
    /// <remarks>It is kept for the next that asks, and let go when the sharing it is beside ends. With none to be beside it is a sharing of its own.</remarks>
    public static IDisposable ShareApart()
    {
        var before = Sharing.Value;

        if (before is null)
        {
            return ShareWithin();
        }

        lock (before)
        {
            Sharing.Value = before.Apart ??= new Shared();
        }

        return new StopSharing(before);
    }

    private sealed class StopSharing(Shared? before) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => Sharing.Value = before;
    }

    /// <summary>
    /// Builds the field as <see cref="BuildReported"/> does, and hands out its conductor-bearing
    /// leaves: for every solved element, where its metal is, the solve that says what the metal
    /// holds, and which half of a reflected solve each piece is.
    /// </summary>
    /// <param name="model">The validated model.</param>
    /// <returns>The assembled field, its warnings, and its leaves in element order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is null.</exception>
    /// <remarks>
    /// <para>
    /// Only the loop that builds the field knows what each piece is: which element it came from
    /// (a magnet joins a list of its own and a field-free element adds nothing, so a member's
    /// position is not its element's index), that a reflected solve is one solved half and its
    /// image, that a tilted cross-section is seen through a rotation. A caller that took the
    /// assembled field apart afterwards had to recognize each wrapper type, and got it wrong
    /// three ways in turn: elements miscounted after a field-free one, the image half of every
    /// reflected solve read as free space, and the declared half's shape counted as metal in
    /// the image's half.
    /// </para>
    /// <para>
    /// So the leaves are made here, by the builders, as the field is. Whatever wraps the sum
    /// afterwards - a magnet's field around it - changes nothing about them.
    /// </para>
    /// <para>
    /// <b>The leaves are metadata, and nothing here checks them.</b> <see cref="BuildReported"/>
    /// goes through this method, so a check here would be one every run, sweep and test could
    /// fail on for something only a probe or a drawing reads. Whoever consumes the leaves checks
    /// that every solved element has them (<c>FieldProbe</c> does, as it opens).
    /// </para>
    /// </remarks>
    public static (IElectrostaticField Field, IReadOnlyList<Core.Results.ValidityWarning> Warnings, IReadOnlyList<FieldLeaf> Leaves)
        BuildMapped(CompiledModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (Sharing.Value is not { } shared)
        {
            return Assemble(model.Fields, model.AccelerationPotentialSi);
        }

        lock (shared)
        {
            if (shared.Of is not { } held
                || !ReferenceEquals(held.Elements, model.Fields)
                || held.AccelerationPotentialSi != model.AccelerationPotentialSi)
            {
                // Let go first, so that the two are never held together.
                (shared.Of, shared.Built) = (null, default);
                shared.Built = Assemble(model.Fields, model.AccelerationPotentialSi);
                shared.Of = (model.Fields, model.AccelerationPotentialSi);
            }

            return shared.Built;
        }
    }

    // Handed the two things a field is made from and not the model, so that what ShareWithin compares
    // cannot fall behind what is read here.
    private static (IElectrostaticField Field, IReadOnlyList<Core.Results.ValidityWarning> Warnings, IReadOnlyList<FieldLeaf> Leaves)
        Assemble(IReadOnlyList<CompiledField> declared, double accelerationPotentialSi)
    {
        if (BuildCount.Value is { } counted)
        {
            Interlocked.Increment(ref counted.Builds);
        }

        var elements = new List<IElectrostaticField>(declared.Count);
        var leaves = new List<FieldLeaf>();
        var magnets = new List<Magnetic.IMagneticField>();
        var warnings = new List<Core.Results.ValidityWarning>();

        for (var index = 0; index < declared.Count; index++)
        {
            var element = declared[index];

            if (element.Kind == CompiledFieldKind.ImportedMagnetic)
            {
                // Null only for a compiled element built by hand without its samples. Refused,
                // and never flown with the magnet left out.
                var samples = element.ImportedFlux ?? throw new Core.Errors.EinzelException(new Core.Errors.EinzelError
                {
                    Code = Core.Errors.ErrorCodes.SchemaInvalid,
                    Path = $"/fields/{index}/file",
                    Constraint = "an imported magnetic element holds no samples: its file was not read",
                    Suggestion = "compile the model through the validator from its file, which reads the map",
                });

                magnets.Add(Magnetic.SampledMagneticField.Bounded(samples, element.ImportedOffset));

                // The file's box is a hard edge: B is the interpolated map inside and exactly
                // zero outside. Where the samples have not fallen to zero on the box's faces
                // that is a jump the instrument does not have, and how large is said on the run.
                var share = samples.PeakTesla > 0.0 ? samples.FacePeakTesla / samples.PeakTesla : 0.0;

                warnings.Add(new Core.Results.ValidityWarning(
                    "field.imported-magnet-edge",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"field element {index} is a magnetic field read from {System.IO.Path.GetFileName(samples.File)} "
                        + $"({samples.CountX} x {samples.CountY} x {samples.CountZ} samples of '{samples.ArrayName}', "
                        + $"peak {samples.PeakTesla:G4} T) and is exactly zero outside the box the samples cover. "
                        + $"The largest |B| among the samples on that box's faces is {samples.FacePeakTesla:G4} T, "
                        + $"{share:P1} of the peak: ")
                    + (samples.FacePeakTesla > 0.0
                        ? "the field has not fallen to zero there, so an ion crossing the box's face meets a "
                            + "jump in B that the instrument does not have. Export the map over a box large "
                            + "enough for the field to have decayed at its faces, or read results that "
                            + "depend on the fringe with that in mind"
                        : "the samples are zero on every face, so the edge is not a jump"),
                    Core.Results.WarningSeverity.Qualified));

                continue;
            }

            if (element.Kind == CompiledFieldKind.UniformMagnetic)
            {
                // A magnetic element adds no electric field and no potential, so it joins a
                // list of its own and the electric sum is exactly what it would have been
                // without it. Collected here and combined once at the end.
                var uniform = new Magnetic.UniformMagneticField(element.FluxDensity);

                if (element.Region is { } edge)
                {
                    magnets.Add(new Magnetic.BoundedMagneticField(uniform, edge));
                    warnings.Add(new Core.Results.ValidityWarning(
                        "field.magnet-hard-edge",
                        $"field element {index} is a magnetic field bounded by a hard edge: B is "
                        + $"{element.FluxDensity.Length:G4} T inside the region and exactly zero outside, "
                        + "with no fringe field. That is the sharp cut-off of first-order beam optics - "
                        + "the field integral is right when the box is placed at the effective field "
                        + "boundary, and the focusing a real fringe adds at an inclined edge is absent",
                        Core.Results.WarningSeverity.Provenance));
                }
                else
                {
                    magnets.Add(uniform);
                }

                continue;
            }

            if (element.Region is { } bounded)
            {
                // A hard edge steps the potential at the face, and the step is reported.
                // A fringe makes the potential continuous there, so there is no step to
                // measure - what is reported instead is that a fringe is a modeling choice.
                warnings.Add(bounded.FringeSi > 0.0
                    ? new Core.Results.ValidityWarning(
                        "field.region-fringe",
                        $"field element {index} is bounded by a region whose faces carry a fringe of "
                        + $"{bounded.FringeSi * 1e3:G4} mm: the element rises linearly from nothing at the "
                        + "face to full strength that far inside, so its potential is continuous across the "
                        + "face and the field there is the gradient of that ramp rather than a step. The "
                        + "fringe stands in for a real electrode's field decaying over about a bore radius; "
                        + "it is a declared shape, not the solved fringe of any geometry",
                        Core.Results.WarningSeverity.Provenance)
                    : RegionStep(element, bounded, index, accelerationPotentialSi));
            }

            switch (element.Kind)
            {
                case CompiledFieldKind.FieldFree:
                    // Contributes nothing to the sum, and adding it would only make
                    // FieldFreeRunLength do redundant work.
                    break;

                case CompiledFieldKind.Uniform:
                    elements.Add(Sequenced(element, Analytic));
                    break;

                case CompiledFieldKind.HalfSpaceUniform:
                    elements.Add(Sequenced(element, Analytic));
                    break;

                case CompiledFieldKind.IdealQuadrupoleRf:
                    elements.Add(Sequenced(element, Analytic));
                    break;

                case CompiledFieldKind.QuadroLogarithmic:
                    elements.Add(Sequenced(element, Analytic));
                    break;

                case CompiledFieldKind.Solved3D:
                {
                    var solve = element.Solve3D!;

                    var geometry = Solved.Geometry3D.Of(solve);

                    var (built, report3d, volumeLeaves) = Solved.GeometryBuilder3D.BuildLeaved(geometry);
                    elements.Add(built);
                    leaves.AddRange(volumeLeaves.Select(l => new FieldLeaf(l.Shape, l.Held, index, l.Image)));
                    Note(warnings, report3d, index, "solved3d");
                    break;
                }

                case CompiledFieldKind.Solved2D:
                {
                    // The solve happens here, once per build. Nothing about what
                    // the electrodes add up to is known at this level.
                    var (plane, report2d, planeLeaves) = Solved.GeometryBuilder.BuildLeaved(element.Solve!);

                    // A tilted extrusion axis is applied here rather than baked into the
                    // geometry, because a rotation of a solved field is exact while a
                    // solve of a rotated geometry is not: the anisotropy the tilt exists
                    // to create is far below the field error of any affordable mesh.
                    var tilt = element.Solve!.TiltHalfTurns == 0.0
                        ? null
                        : new RotatedField(
                            plane,
                            element.Solve!.TiltHalfTurns,
                            element.Solve!.TiltCenterX,
                            element.Solve!.TiltCenterZ);

                    elements.Add(tilt ?? plane);

                    // A leaf's shape stands where the element does: through the same rotation,
                    // the one built above, and the leaf carries it for whoever asks where in the
                    // unrotated solve a point is.
                    leaves.AddRange(planeLeaves.Select(l => new FieldLeaf(
                        tilt is null ? l.Shape : tilt.Around(l.Shape),
                        l.Held,
                        index,
                        l.Image,
                        tilt)));
                    Note(warnings, report2d, index, "solved2d");
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(declared), element.Kind, "unhandled field element kind");
            }

        }

        // Chosen by what the sum contains, not by what the caller asks for. A
        // SuperposedField satisfies only IElectrostaticField, and a driven member
        // answers that interface at t = 0 - so a driven element summed with anything
        // else would silently become a snapshot of the RF at the top of its cycle,
        // with no exception and nothing in the result to say so. Same failure the
        // diffusive mode was found stepping a density through.
        var field = elements.Count switch
        {
            0 => FieldFreeSpace.Instance,
            1 => elements[0],
            _ when elements.Exists(e => e is ITimeVaryingField) =>
                new DrivenSuperposedField(elements),
            _ => (IElectrostaticField)new SuperposedField(elements),
        };

        // Only when a magnet is declared, so every model without one is handed the electric
        // field it always was - the same object - and flies bit-identically. With one, the
        // integrator finds IMagneticField on the field it was handed and applies v x B; every
        // path that cannot is refused by the validator before this is reached, and by
        // MagneticRefusal if it is reached another way.
        if (magnets.Count > 0)
        {
            field = Magnetic.MagnetizedField.Around(
                field,
                magnets.Count == 1 ? magnets[0] : new Magnetic.SuperposedMagneticField(magnets));
        }

        return (field, warnings, leaves);
    }

    /// <summary>Records a solve that missed its tolerance, per GRD-2.</summary>
    /// <remarks>
    /// A validity violation rather than an advisory, so it cannot be suppressed. An
    /// unconverged field is not a result with wider error bars - the residual says
    /// nothing about how far the potential is from the true one, only that the
    /// iteration stopped moving - so every number downstream of it is unquantified
    /// rather than imprecise.
    /// </remarks>
    /// <summary>One analytic element, at the values a single compilation holds.</summary>
    /// <remarks>
    /// A declared region is applied here rather than at the call sites, so a sequenced
    /// element gets it on every phase: this is the one place an analytic field is built.
    /// </remarks>
    private static IElectrostaticField Analytic(CompiledField element)
    {
        var field = AnalyticCore(element);

        return element.Region is { } region
            ? Einzel.Fields.Analytic.BoundedField.Around(field, region)
            : field;
    }

    /// <summary>How much potential an ion gains or loses crossing a region boundary.</summary>
    /// <remarks>
    /// <para>
    /// A region is a box and a box is not an equipotential of anything interesting, so the
    /// potential does not match across it: an ion crossing gains or loses whatever the
    /// inner field held there. That is a real energy error and it is reported <b>whether or
    /// not it crosses a threshold</b>, which is REG-2's rule — a reader who sees 0.3 V
    /// knows the boundary was checked, and one who sees nothing cannot tell that from its
    /// not having been checked.
    /// </para>
    /// <para>
    /// Sampled on a grid over the six faces rather than maximized analytically, because the
    /// inner field is any analytic kind and only it knows its own shape. The sampling is
    /// stated in the message: a coarse grid can miss a narrow spike, and a number that
    /// does not say how it was obtained invites more trust than it has earned.
    /// </para>
    /// </remarks>
    private static Core.Results.ValidityWarning RegionStep(
        CompiledField element,
        Core.Model.FieldRegion region,
        int index,
        double beamPotentialSi)
    {
        const int Samples = 17;

        var inner = AnalyticCore(element);
        var worst = 0.0;
        var skipped = 0;

        for (var a = 0; a < Samples; a++)
        {
            var fa = (double)a / (Samples - 1);

            for (var b = 0; b < Samples; b++)
            {
                var fb = (double)b / (Samples - 1);

                var x = region.MinX + (fa * (region.MaxX - region.MinX));
                var y = region.MinY + (fa * (region.MaxY - region.MinY));
                var z = region.MinZ + (fb * (region.MaxZ - region.MinZ));

                var yb = region.MinY + (fb * (region.MaxY - region.MinY));

                foreach (var point in new[]
                {
                    new Vec3(region.MinX, y, z), new Vec3(region.MaxX, y, z),
                    new Vec3(x, region.MinY, z), new Vec3(x, region.MaxY, z),
                    new Vec3(x, yb, region.MinZ), new Vec3(x, yb, region.MaxZ),
                })
                {
                    double potential;

                    try
                    {
                        potential = Math.Abs(inner.PotentialAt(in point));
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        // An analytic field may refuse a point rather than return a huge
                        // number there - the quadro-logarithmic field does exactly that on
                        // its axis, where the central electrode is, and a sampling grid
                        // over a centered box lands on it. A refused point is not a step;
                        // it is a place the field says has no potential. Counted rather
                        // than passed over, because a survey with holes in it should say
                        // how many.
                        skipped++;
                        continue;
                    }

                    if (double.IsFinite(potential) && potential > worst)
                    {
                        worst = potential;
                    }
                }
            }
        }

        // Reported as a fraction of what the ion carries as well as in volts, because a
        // step means nothing on its own: 100 V beside a 10 V beam and beside a 4 kV beam
        // are different statements.
        var beam = Math.Abs(beamPotentialSi);

        var relative = beam > 0.0
            ? $" - {worst / beam:P3} of the {beam:G4} V this ion is accelerated through"
            : string.Empty;

        // QUALIFIED, NOT A VIOLATION, and the first version of this had it wrong.
        //
        // An ion is moved by the FIELD, and the field is exactly the declared one on each
        // side of the boundary - so a bounded uniform field is an accelerating gap followed
        // by a field-free drift, which is an ordinary instrument. Measured: the flight time
        // across one matches sqrt(2 m L / (q E)) + (D - L) / v to six figures. The step
        // costs the trajectory nothing.
        //
        // What it does cost is stated below rather than overstated: the potential is what
        // jumps, so the energy-drift diagnostic is meaningless across the boundary, and the
        // piecewise field is not conservative across it - an ion that crosses MORE THAN
        // ONCE, entering by one face and leaving by another, can gain or lose energy that
        // no electrode supplied.
        return new Core.Results.ValidityWarning(
            "field.region-potential-step",
            $"field element {index} is bounded by a region, and its potential reaches "
                + $"{worst:G4} V on that boundary{relative}. The TRAJECTORY is unaffected: an "
                + "ion is moved by the field, which is exactly the declared one on each side, "
                + "so a straight crossing is an ordinary accelerating gap. What the step "
                + "costs is that the energy-drift diagnostic jumps at the boundary, and that "
                + "the piecewise field is not conservative across it - an ion that crosses "
                + "more than once, in by one face and out by another, can gain or lose energy "
                + "no electrode supplied. Sampled on a "
                + $"{Samples}x{Samples} grid over each of the six faces, so a narrower spike "
                + "than that spacing would be missed"
                + (skipped > 0
                    ? $", and {skipped} of those points were refused by the field itself "
                      + "(a singular axis, say) and took no part"
                    : string.Empty)
                + ".",
            Core.Results.WarningSeverity.Qualified);
    }

    /// <summary>The unbounded analytic field itself, before any region is applied.</summary>
    private static IElectrostaticField AnalyticCore(CompiledField element) => element.Kind switch
    {
        CompiledFieldKind.Uniform => UniformField.Create(element.Field),

        CompiledFieldKind.HalfSpaceUniform => HalfSpaceUniformField.Create(
            element.PlanePoint,
            element.InwardNormal,
            Quantity.Si(element.PotentialGradientSi, Dimension.ElectricField)),

        CompiledFieldKind.QuadroLogarithmic => QuadroLogarithmicField.Create(
            Quantity.Si(element.CurvatureSi, Dimension.ElectricFieldGradient),
            Quantity.Si(element.CharacteristicRadiusSi, Dimension.LengthDimension),
            element.Center),

        CompiledFieldKind.IdealQuadrupoleRf => Einzel.Fields.Analytic.IdealQuadrupoleRf.Create(
            Quantity.Si(element.DirectPotentialSi, Dimension.ElectricPotential),
            Quantity.Si(element.DriveAmplitudeSi, Dimension.ElectricPotential),
            Quantity.Si(element.DriveFrequencySi, Dimension.Frequency),
            Quantity.Si(element.InscribedRadiusSi, Dimension.LengthDimension),
            axis: element.Axis),

        _ => throw new ArgumentOutOfRangeException(
            nameof(element),
            element.Kind,
            "only the analytic kinds are built this way; a solved element carries its "
            + "phases as re-weightings inside its own builder"),
    };

    /// <summary>
    /// An element, switched by the instrument's timeline where the timeline reaches it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A sequence is the instrument's, so an analytic element follows it exactly as a
    /// solved one does. The validator leaves <c>Phases</c> empty when every phase compiles
    /// this element to the same numbers, so a static element stays static rather than
    /// answering a time-varying interface and handing the integrator switch instants to
    /// land on for nothing.
    /// </para>
    /// <para>
    /// Wrapped generically rather than per kind. A per-phase branch inside each analytic
    /// field would be a special case layered on shared infrastructure, and there would be
    /// one more of them every time a field kind is added.
    /// </para>
    /// </remarks>
    private static IElectrostaticField Sequenced(
        CompiledField element, Func<CompiledField, IElectrostaticField> build) =>
        element.Phases.Count == 0
            ? build(element)
            : new SequencedField(
                [.. element.Phases.Select(build)], element.PhaseBoundariesSeconds);

    private static void Note(
        List<Core.Results.ValidityWarning> warnings, Solved.SolveReport report, int index, string kind)
    {
        // What the builder found about the mesh before solving it, named by element because
        // the builder does not know which element of the model it was handed. Carried whether
        // or not the solve converged: a solve can converge perfectly on a coin toss.
        foreach (var found in report.Warnings)
        {
            warnings.Add(found with { Message = $"field element {index} ({kind}): {found.Message}" });
        }

        if (report.Converged)
        {
            return;
        }

        var relative = report.InitialResidual > 0.0
            ? report.FinalResidual / report.InitialResidual
            : 0.0;

        warnings.Add(new Core.Results.ValidityWarning(
            "field.not-converged",
            $"field element {index} ({kind}) stopped at a relative residual of {relative:G3} after "
            + $"{report.Cycles} cycles, at a convergence factor of {report.ConvergenceFactor:F3}. The "
            + "potential it produced is not known to be the solution of the geometry that was declared, "
            + "so nothing computed through it carries its stated accuracy",
            Core.Results.WarningSeverity.ValidityViolation));
    }
}
