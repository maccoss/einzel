namespace Einzel.Core.Model;

/// <summary>
/// A model document: the declarative, schema-versioned, diffable description of
/// a modeling problem.
/// </summary>
/// <remarks>
/// <para>
/// AGT-1: "The model is text. Declarative, schema-validated, diffable JSON. A
/// model file plus referenced artifacts fully determines a run."
/// </para>
/// <para>
/// Schema v0.1 is deliberately narrow. It expresses what the analytic tier needs
/// — an ion, a source, a stack of closed-form field elements, a detector, and
/// transport settings — and nothing more. Spec section 21 makes schema stability
/// a Phase 1 review gate and section 22 lists schema churn as a risk that breaks
/// agent workflows, so the format grows by adding validated cases rather than by
/// reinterpreting existing ones. Every bump ships a migration and a test that the
/// prior corpus still loads (section 14).
/// </para>
/// <para>
/// No device class appears anywhere in this document. A reflectron is a
/// half-space field plus a drift length plus a detector placement, and that
/// arrangement is what a template in Einzel.Library will name — not something
/// the schema knows about (LIB-1).
/// </para>
/// </remarks>
public sealed record ModelDocument
{
    /// <summary>The schema version this document is written against.</summary>
    public string SchemaVersion { get; init; } = ModelSchema.CurrentVersion;

    /// <summary>A short name. Used in output and in generated file names.</summary>
    public string? Name { get; init; }

    /// <summary>Prose description, carried through to results and figures.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// The declared parameter surface (LIB-1). Names, units, bounds, and derived
    /// expressions; what a sweep varies and an optimizer searches.
    /// </summary>
    public IReadOnlyDictionary<string, ParameterDocument>? Parameters { get; init; }

    /// <summary>The ion being tracked.</summary>
    public IonDocument? Ion { get; init; }

    /// <summary>
    /// Several ion populations, where the model is of a mixture rather than of one ion.
    /// </summary>
    /// <remarks>
    /// Mutually exclusive with <see cref="Ion"/>: a document that declared both would be saying
    /// two things about what is being transported, and there is no reading under which one of
    /// them is a default for the other. Refused rather than merged, which is the same rule that
    /// refuses a geometry declaring both <c>drive</c> and <c>drives</c>.
    /// </remarks>
    public IReadOnlyList<SpeciesDocument>? Species { get; init; }


    /// <summary>Where the ion starts, and with what energy.</summary>
    public SourceDocument? Source { get; init; }

    /// <summary>
    /// The field elements, superposed. Order is irrelevant to the physics and is
    /// preserved only so a diff stays readable.
    /// </summary>
    public IReadOnlyList<FieldDocument>? Fields { get; init; }

    /// <summary>
    /// The instrument as a timed state machine: ordered phases, each with a duration
    /// and the parameter values that hold during it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Section 9's words are that "an instrument is a timed state machine", and the
    /// emphasis is on <i>instrument</i>. A phase holds across the whole model, so every
    /// element follows it - which is what makes setting one parameter move everything
    /// written over it, including derived parameters and including elements other than
    /// the one the timeline was written next to.
    /// </para>
    /// <para>
    /// How an element follows depends on what it is. A solved geometry re-weights the
    /// channels it has already solved; an analytic one is compiled once per phase and
    /// switched. An element no phase moves stays static rather than being wrapped.
    /// </para>
    /// <para>
    /// A phase sets <b>parameters</b>, not electrode settings. Potentials are already
    /// expressions over parameters, so this costs no new vocabulary: the same override
    /// mechanism a sweep uses to perturb a design is what a sequence uses to operate one.
    /// </para>
    /// <para>
    /// A single-element model may still declare <c>stages</c> on its solve, which is the
    /// older spelling and means the same thing. Declaring both is refused rather than
    /// merged: an instrument has one timeline.
    /// </para>
    /// </remarks>
    public IReadOnlyList<StageDocument>? Sequence { get; init; }

    /// <summary>The surface that ends the flight.</summary>
    public DetectorDocument? Detector { get; init; }

    /// <summary>
    /// Optional: where ions are recorded as they pass, without being stopped (schema 0.26).
    /// </summary>
    /// <remarks>
    /// A detector ends a flight, so it says what an ion was doing in one place. <c>record</c>
    /// is for everywhere else: how wide the packet is at an aperture, what energy it has
    /// between two stages, when it passes a gate. Trajectory runs only.
    /// </remarks>
    public RecordDocument? Record { get; init; }

    /// <summary>Transport mode and its settings.</summary>
    public TransportDocument? Transport { get; init; }

    /// <summary>Element-wise equality, including the field list.</summary>
    /// <param name="other">The document to compare against.</param>
    /// <returns><see langword="true"/> when the documents describe the same model.</returns>
    /// <remarks>
    /// The compiler-generated equality would compare <see cref="Fields"/> by
    /// reference, so two documents parsed from identical text would be unequal.
    /// Note that model identity for drift detection is the content hash of the
    /// text (PRJ-2, GRD-10), not this — but an equality operator that silently
    /// means something other than what it reads as is worth not shipping.
    /// </remarks>
    public bool Equals(ModelDocument? other) =>
        other is not null
        && ParametersEqual(Parameters, other.Parameters)
        && string.Equals(SchemaVersion, other.SchemaVersion, StringComparison.Ordinal)
        && string.Equals(Name, other.Name, StringComparison.Ordinal)
        && string.Equals(Description, other.Description, StringComparison.Ordinal)
        && Equals(Ion, other.Ion)
        && (ReferenceEquals(Species, other.Species)
            || (Species is not null && other.Species is not null && Species.SequenceEqual(other.Species)))
        && Equals(Source, other.Source)
        && Equals(Detector, other.Detector)
        && Equals(Transport, other.Transport)
        && (ReferenceEquals(Fields, other.Fields)
            || (Fields is not null && other.Fields is not null && Fields.SequenceEqual(other.Fields)));

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SchemaVersion, StringComparer.Ordinal);
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(Description, StringComparer.Ordinal);
        hash.Add(Ion);

        foreach (var member in Species ?? [])
        {
            hash.Add(member);
        }

        hash.Add(Source);
        hash.Add(Detector);
        hash.Add(Transport);

        foreach (var field in Fields ?? [])
        {
            hash.Add(field);
        }

        foreach (var parameter in (Parameters ?? new Dictionary<string, ParameterDocument>())
            .OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            hash.Add(parameter.Key, StringComparer.Ordinal);
            hash.Add(parameter.Value);
        }

        return hash.ToHashCode();
    }

    private static bool ParametersEqual(
        IReadOnlyDictionary<string, ParameterDocument>? left,
        IReadOnlyDictionary<string, ParameterDocument>? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.Count != right.Count)
        {
            return false;
        }

        foreach (var (name, value) in left)
        {
            if (!right.TryGetValue(name, out var other) || !Equals(value, other))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Schema identity and version policy.</summary>
public static class ModelSchema
{
    /// <summary>The schema version this build writes.</summary>
    /// <remarks>
    /// 0.3 adds the source cloud, 0.5 the mutual Coulomb force, 0.6 the model-level
    /// sequence, 0.8 a tilt on a cross-section's extrusion axis, 0.9 the polygon
    /// electrode, 0.15 the uniform magnetic field, 0.16 a detector's radius, 0.17 a continuous beam's rate, 0.18 a rate per species and a mixture in a sequence, 0.19 electrodes that collect, 0.20 a transparent electrode, 0.21 a shape cut out of a volume electrode, 0.22 an electrode read from an STL file, 0.23 that part's scale and turns, 0.24 further detector planes, 0.29 an electrode read from a STEP file, 0.30 a magnetic field read from a file, 0.31 a source on a species, 0.32 image charges in a packet's self-field, 0.33 American spelling of the keys (<c>centerX</c> and its kin), the earlier spelling still read in a document that declares an earlier version, 0.34 several species pushing on each other as trajectories, 0.35 a source that is the ions another run recorded, 0.36 a cross section that falls with speed, 0.37 a part turned about its own middle, and an energy offset and an energy spread by formula, 0.38 holes that turn with their electrode, 0.39 a cylinder, a prism, a revolve and a box turned about any axes, 0.40 where a revolve's axis stands. All additive, so every
    /// earlier document still reads - but a document whose ions push on each other
    /// genuinely is not a 0.4 document, and saying so is cheaper than an older build
    /// reading it, ignoring the field it does not know, and reporting a different flight
    /// with no indication that anything was dropped. A tilted extrusion axis is the same
    /// case in a sharper form: an older build would solve the untilted cross-section and
    /// report a converging analyzer as a parallel one.
    /// </remarks>
    public const string CurrentVersion = "0.40";

    /// <summary>Versions this build can read.</summary>
    /// <remarks>
    /// Membership, not ordering: a version is supported because it is in this list and a
    /// test asserts that every entry actually reads. So <c>0.10</c> follows <c>0.9</c> even
    /// though it sorts before it as text, and nothing here compares two versions.
    /// </remarks>
    public static IReadOnlyList<string> SupportedVersions { get; } =
        ["0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "0.10", "0.11", "0.12",
         "0.13", "0.14", "0.15", "0.16", "0.17", "0.18", "0.19", "0.20", "0.21", "0.22", "0.23", "0.24", "0.25", "0.26", "0.27", "0.28", "0.29", "0.30", "0.31", "0.32", "0.33", "0.34", "0.35", "0.36", "0.37", "0.38", "0.39", "0.40"];
}

/// <summary>The ion being tracked.</summary>
public sealed record IonDocument
{
    /// <summary>
    /// Mass-to-charge ratio, in daltons per elementary charge. The form mass
    /// spectrometry quotes.
    /// </summary>
    public QuantityValue? MassToCharge { get; init; }

    /// <summary>
    /// Charge number. Positive for cations, negative for anions, never zero.
    /// </summary>
    public int ChargeNumber { get; init; } = 1;
}


/// <summary>
/// One ion population in a mixture: the plural of <see cref="IonDocument"/>, carrying what it
/// is, how it moves and how much of it there is.
/// </summary>
/// <remarks>
/// <para>
/// A model declares either <c>ion</c> or <c>species</c>, never both. One ion is the case almost
/// every model is, and a list of one would be a worse way to say it; a mixture is what a real
/// source produces and what a mobility analyzer exists to separate, and it cannot be said at
/// all with a singular field.
/// </para>
/// <para>
/// <b>The mobility lives here rather than under <c>transport</c>.</b> Mass, charge and mobility
/// are one ion's three properties and a mixture needs a set of them per population; leaving the
/// mobility where it was would make a document say which ions are present in one place and how
/// each of them moves in another, with nothing tying the two lists together. So
/// <c>transport.mobility</c> beside <c>species</c> is refused rather than treated as a default.
/// </para>
/// </remarks>
public sealed record SpeciesDocument
{
    /// <summary>
    /// What to call this population. Results are reported by it, so it must be distinct.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>Mass-to-charge ratio, in daltons per elementary charge.</summary>
    public QuantityValue? MassToCharge { get; init; }

    /// <summary>Charge number. Positive for cations, negative for anions, never zero.</summary>
    public int ChargeNumber { get; init; } = 1;

    /// <summary>
    /// This population's mobility. Omit it to derive one from the gas cross section, which is
    /// then Mason-Schamp for <em>this</em> species' mass rather than a number shared with the
    /// others.
    /// </summary>
    public MobilityDocument? Mobility { get; init; }

    /// <summary>
    /// How many real ions of this population there are. Required where a density is stepped,
    /// because the populations push on one another there and one with no size cannot. Optional
    /// where species fly as trajectories: with <c>"spaceCharge": "direct"</c> it is how many ions
    /// the species' trajectories stand for between them, one each where it is left out, and zero
    /// is a species that is pushed and does not push.
    /// </summary>
    public double? Population { get; init; }

    /// <summary>
    /// Ions of this population arriving per second as a continuous beam, with the cloud's
    /// position and spreads. Absent or zero for a packet alone.
    /// </summary>
    /// <remarks>
    /// Per species, because one rate on the source would not say which population is arriving.
    /// A unit is required: <c>{"value": 1e7, "unit": "1/s"}</c>. A species with a rate may
    /// declare a population of zero: it is then fed by the beam alone.
    /// </remarks>
    public QuantityValue? Rate { get; init; }

    /// <summary>
    /// Optional: where and how this population starts, in place of the model's
    /// <c>source</c> (schema 0.31). The same object the model's <c>source</c> is, its
    /// <c>cloud</c> included. Absent means the model's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For several starting populations in one model: two clouds at two places, or one
    /// launched along the axis and one off it. Two species may have the same mass-to-charge
    /// and different sources, which is how two clouds of one ion are written. A species with
    /// a source of its own takes nothing from the model's: every key it needs is written
    /// here.
    /// </para>
    /// <para>
    /// Only where every phase flies trajectories. A mixture stepped as densities seeds every
    /// population from one shape, and a source on a species there is refused by name.
    /// </para>
    /// </remarks>
    public SourceDocument? Source { get; init; }
}

/// <summary>Where the ion starts, and with what energy.</summary>
public sealed record SourceDocument
{
    /// <summary>Starting position.</summary>
    public VectorValue? Position { get; init; }

    /// <summary>Direction of travel; normalized on load.</summary>
    public DirectionValue? Direction { get; init; }

    /// <summary>
    /// The potential the ion was accelerated through. Converted to a speed using
    /// the ion's own mass and charge, so the document never states a velocity
    /// that could disagree with the energy.
    /// </summary>
    public QuantityValue? AccelerationPotential { get; init; }

    /// <summary>
    /// Fractional offset from the nominal energy, for acceptance studies. Zero by
    /// default; the memo asks for plus or minus 3 to 5 percent.
    /// </summary>
    public RatioValue EnergyFraction { get; init; }

    /// <summary>
    /// How wide a cloud of ions to launch. Omit for a single ion on the axis.
    /// </summary>
    public CloudDocument? Cloud { get; init; }

    /// <summary>
    /// The ions another run recorded at a plane, to start from, in place of everything else
    /// here (schema 0.35).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RecordedSourceDocument? Recorded { get; init; }
}

/// <summary>
/// A source that is the ions another run recorded: which file, which of its ions, and where
/// they are put in this model.
/// </summary>
/// <remarks>
/// <para>
/// Each ion starts where it was recorded, moving as it was, at the time it was recorded. So
/// two instruments may be modeled apart, each on the mesh and in the coordinates that suit it,
/// and flown one after the other. Nothing between the two is modeled: this says where the
/// packet is put, not how it got there.
/// </para>
/// <para>
/// The recording is a run's <c>results/&lt;model&gt;.crossings.csv</c>. It is one of this
/// model's inputs: its contents are hashed into the run's manifest, and a result is reported
/// as out of date once the recording has changed.
/// </para>
/// </remarks>
public sealed record RecordedSourceDocument
{
    /// <summary>The crossings table, relative to this model's folder.</summary>
    public string? File { get; init; }

    /// <summary>The recording plane whose crossings the ions start from, by its name in the recording.</summary>
    public string? Plane { get; init; }

    /// <summary>
    /// Which way the ions were crossing: <c>alongNormal</c> or <c>againstNormal</c>. Either
    /// when absent.
    /// </summary>
    public string? Direction { get; init; }

    /// <summary>
    /// Which of each ion's crossings of the plane, counted from one in the recording's
    /// <c>crossing</c> column. Needed only where an ion crosses more than once.
    /// </summary>
    public int? Crossing { get; init; }

    /// <summary>
    /// The instant of the recording that is this model's zero of time. The first of the
    /// chosen crossings when absent.
    /// </summary>
    public QuantityValue? TimeZero { get; init; }

    /// <summary>
    /// A point in the recording's coordinates: turned about, and put at <c>position</c>. The
    /// recording's origin when absent.
    /// </summary>
    public VectorValue? Pivot { get; init; }

    /// <summary>
    /// Turns of the recording about <c>pivot</c>, each about one coordinate axis, applied in
    /// the order written. None when absent.
    /// </summary>
    public IReadOnlyList<TurnDocument>? Rotate { get; init; }

    /// <summary>Where <c>pivot</c> is put in this model. Where it already was when absent.</summary>
    public VectorValue? Position { get; init; }

    /// <summary>How many ions the packet really holds. As many as were recorded when absent.</summary>
    public int? Population { get; init; }
}

/// <summary>
/// The spread of a launched ion cloud, as it appears in a model document.
/// </summary>
/// <remarks>
/// <para>
/// Without this every result is an answer about one ion rather than about an
/// instrument, which is why every resolving power in this project has carried the
/// same caveat: energy aberration only, no spatial spread, no angular spread, no
/// turn-around time.
/// </para>
/// <para>
/// Angular divergence is a setting of its own (<see cref="Divergence"/>) and is
/// separate from the temperature. A thermal cloud already has an angular spread -
/// an ion with sideways thermal velocity is an ion launched at an angle - and for a
/// long time that was the reason there was no divergence setting. There is one now
/// because a temperature cannot say what an aperture does: a cone with a hard
/// largest angle, at no change of energy. The two may be declared together, and
/// they add.
/// </para>
/// </remarks>
public sealed record CloudDocument
{
    /// <summary>
    /// How many trajectories to compute. A numerical setting: sampling harder only
    /// makes a statistic better.
    /// </summary>
    public int Ions { get; init; } = 1;

    /// <summary>
    /// How many ions are in the physical packet, which is what pushes on itself.
    /// Defaults to <c>ions</c>.
    /// </summary>
    /// <remarks>
    /// Set this to 1 when sampling an intrinsic source property one ion at a time,
    /// so that launching ten thousand samples is not read as a bunch of ten
    /// thousand ions. Leave it alone when modeling a real packet.
    /// </remarks>
    public int? Population { get; init; }

    /// <summary>Seed for the draw, so a run is regenerable.</summary>
    public int Seed { get; init; } = 1;

    /// <summary>
    /// Source temperature. Sets the thermal velocity, and with it the turn-around
    /// time that limits a pulsed extraction.
    /// </summary>
    public QuantityValue? Temperature { get; init; }

    /// <summary>Gaussian width of the cloud across the direction of travel.</summary>
    public QuantityValue? TransverseSpread { get; init; }

    /// <summary>
    /// Ions arriving per second as a continuous beam, in a diffusive run: each has the cloud's
    /// position and spreads. Absent or zero for a packet alone.
    /// </summary>
    /// <remarks>
    /// The packet is what is there at the start, <c>population</c> ions; the beam is what keeps
    /// arriving, and a run with both has the two together. A unit is required, a frequency's:
    /// <c>{"value": 1e8, "unit": "1/s"}</c>. Refused where it cannot act - a run that flies
    /// trajectories in any phase. A mixture declares a rate on each species.
    /// </remarks>
    public QuantityValue? Rate { get; init; }

    /// <summary>Gaussian width of the cloud along the direction of travel.</summary>
    public QuantityValue? LongitudinalSpread { get; init; }

    /// <summary>
    /// How long the source goes on launching: each ion of the cloud is born at a time drawn
    /// evenly between zero and this, on the instrument's clock. Absent or zero for a cloud
    /// born all at once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What SIMION calls time of birth. An ion born later meets the instrument later: a
    /// driven field at another phase, a sequence further along. So a beam entering a
    /// quadrupole is sampled over every phase of its drive by a window of one period, and a
    /// gate left open for a microsecond is a window of a microsecond. In a field that does
    /// not change, an ion's birth only adds to when it arrives.
    /// </para>
    /// <para>
    /// Every time a run reports is on the instrument's clock, so an arrival time includes
    /// the ion's birth and the arrival-time peak is as wide as the window makes it. Drawn
    /// evenly and not as a Gaussian, because a gate has edges. The one ion a flight time is
    /// reported for is born at zero.
    /// </para>
    /// <para>
    /// Refused where ions are not flown one at a time on their own clocks: a run that steps
    /// a density in any phase (a beam there is a <c>rate</c>), space charge, and a model with
    /// a magnetic field.
    /// </para>
    /// </remarks>
    public QuantityValue? BirthWindow { get; init; }

    /// <summary>
    /// Gaussian width of the acceleration energy, as a fraction of nominal.
    /// </summary>
    /// <remarks>
    /// Supply ripple rather than temperature: it varies the energy without varying
    /// the direction, which a temperature cannot express.
    /// </remarks>
    public RatioValue EnergyFractionSpread { get; init; }

    /// <summary>
    /// Half-angle of the cone the beam fills, as an angle. Directions are drawn
    /// uniformly in solid angle within it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The mirror of <see cref="EnergyFractionSpread"/>: that varies the energy
    /// without varying the direction, and this varies the direction without varying
    /// the energy. A temperature can express neither, because it does both at once
    /// in a fixed ratio.
    /// </para>
    /// <para>
    /// <b>A cone rather than a Gaussian</b>, which is the one decision here worth
    /// arguing. Every other spread on a cloud is Gaussian, because every other one
    /// describes a source. This one describes what an <em>aperture</em> or an
    /// upstream optic left behind, and an aperture truncates rather than weights -
    /// there is a hard largest angle and nothing beyond it. Drawing it Gaussian
    /// would put a tail outside the acceptance the number is naming.
    /// </para>
    /// <para>
    /// <b>Uniform in solid angle, not in angle.</b> A beam filling a round aperture
    /// is uniform over its area, which maps to uniform solid angle - so the density
    /// per unit polar angle goes as sin(theta) and most rays sit near the edge of
    /// the cone. Uniform in theta would concentrate them on the axis and understate
    /// the aberration the cone exists to probe.
    /// </para>
    /// <para>
    /// Declaring this and a temperature together is allowed and they add: a warm
    /// source behind a defining aperture is an ordinary thing to have.
    /// </para>
    /// </remarks>
    public QuantityValue? Divergence { get; init; }
}

/// <summary>An imported neutral velocity field, as it appears in a model.</summary>
/// <remarks>
/// VTK ImageData, which is the format this engine already writes and the one every
/// CFD code can export. Einzel <em>consumes</em> a velocity field and does not
/// compute one - that boundary is deliberate, and is the same one §17 draws around
/// visualization.
/// </remarks>
public sealed record GasFlowDocument
{
    /// <summary>Path to the .vti file, relative to the model document.</summary>
    public string? Path { get; init; }

    /// <summary>
    /// Which array in the file holds the velocity, or null for the first one.
    /// </summary>
    /// <remarks>
    /// A CFD export usually carries several - pressure, density, velocity - so
    /// naming it is the difference between reading the flow and reading whatever
    /// happened to be written first.
    /// </remarks>
    public string? Array { get; init; }
}

/// <summary>An imported field of gas pressure.</summary>
/// <remarks>
/// Referenced rather than embedded (PRJ-2), like the velocity field: a CFD result is
/// thousands of numbers and a model document is meant to stay small, text and
/// diffable.
/// </remarks>
public sealed record GasPressureFieldDocument
{
    /// <summary>Path to the .vti file, relative to the model document.</summary>
    public string? Path { get; init; }

    /// <summary>
    /// Which array in the file holds the pressure, or null for the first one.
    /// </summary>
    /// <remarks>
    /// A CFD export usually carries several - pressure, density, velocity, a
    /// temperature - so naming it is the difference between reading the pressure and
    /// reading whatever happened to be written first.
    /// </remarks>
    public string? Array { get; init; }

    /// <summary>The unit the file's numbers are in - "Pa", "mbar", "Torr".</summary>
    /// <remarks>
    /// <para>
    /// <b>Required, and for the reason a scalar's unit is.</b> Section 9 makes
    /// <c>{"energy": 4000}</c> a validation error on purpose, because unit ambiguity
    /// is the commonest source of silent wrongness and an agent building from prose
    /// is the actor most likely to introduce it. Nothing about that argument weakens
    /// when the number becomes a hundred thousand numbers: vacuum work is quoted in
    /// mbar and torr at least as often as in pascals, and a file read as pascals when
    /// it holds mbar is a gas a hundred times too thin, which looks entirely
    /// plausible.
    /// </para>
    /// <para>
    /// The velocity field has no such field because a CFD velocity is meters per
    /// second essentially always. That is an asymmetry with a reason rather than an
    /// oversight.
    /// </para>
    /// </remarks>
    public string? Unit { get; init; }
}

/// <summary>A field element. The discriminator is <see cref="Type"/>.</summary>
/// <remarks>
/// A single record with a discriminator rather than a polymorphic hierarchy, so
/// that an unknown or misspelled type produces one clear AGT-3 error naming the
/// permitted values, instead of a deserializer exception that names a .NET type
/// an agent has never heard of.
/// </remarks>
public sealed record FieldDocument
{
    /// <summary>
    /// One of <c>fieldFree</c>, <c>uniform</c>, <c>halfSpaceUniform</c>,
    /// <c>idealQuadrupoleRf</c>, <c>quadroLogarithmic</c>, <c>uniformMagnetic</c>,
    /// <c>importedMagnetic</c>, <c>solved2d</c> or <c>solved3d</c>.
    /// </summary>
    public string? Type { get; init; }

    /// <summary>Solved only: the domain, electrodes, and boundary conditions.</summary>
    public SolvedFieldDocument? Solve { get; init; }

    /// <summary>
    /// Solved-3D only: the box, the electrodes, and how they are driven.
    /// </summary>
    /// <remarks>
    /// Named with a lower-case d so the camel-case naming policy produces
    /// <c>solve3d</c> rather than <c>solve3D</c>. The generated schema, the
    /// documents and this property have to agree on one spelling, and the one a
    /// person would type is the one worth keeping.
    /// </remarks>
    public SolvedField3DDocument? Solve3d { get; init; }

    /// <summary>Uniform only: the field vector.</summary>
    public VectorValue? Field { get; init; }

    /// <summary>
    /// Uniform magnetic only: the magnetic flux density B, with a unit of flux density -
    /// <c>T</c>, <c>mT</c>, <c>uT</c>, <c>G</c> or <c>kG</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The B of <c>F = q (E + v x B)</c>. A positive ion moving along +x in a B along +z is
    /// pushed toward -y, and turns clockwise seen from +z: the right-hand rule, with the
    /// charge's sign carried by the ion.
    /// </para>
    /// <para>
    /// Applied by single-ion trajectory integration only. A model declaring one is refused
    /// when it also asks for space charge, a diffusive transport mode or phase, or a phase
    /// that changes B - each of those paths would otherwise fly as though the magnet were
    /// not there.
    /// </para>
    /// </remarks>
    public VectorValue? FluxDensity { get; init; }

    /// <summary>
    /// Imported magnetic only: the VTK ImageData (<c>.vti</c>) file holding the flux density,
    /// relative to the model document's own folder.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A three-component array on a regular grid, with an ASCII payload: the subset of the
    /// format this engine writes and the gas-field import reads. The file's <c>Origin</c> and
    /// <c>Spacing</c> are read as meters. The field is interpolated with continuous first
    /// derivatives between the samples, and is exactly zero outside the file's box: that
    /// edge is a jump in B unless the samples have fallen to zero on the box's faces, and a
    /// run says how large the samples there are.
    /// </para>
    /// <para>
    /// The file is one of the run's inputs. Its hash is recorded in the run's manifest, and
    /// <c>einzel verify</c> reports a result as drift once the file has changed.
    /// </para>
    /// </remarks>
    public string? File { get; init; }

    /// <summary>
    /// Imported magnetic only, and required: the unit the file's samples are in - <c>T</c>,
    /// <c>mT</c>, <c>uT</c>, <c>G</c> or <c>kG</c>.
    /// </summary>
    /// <remarks>
    /// A VTK file carries no unit, and a map in gauss read as tesla is a field ten thousand
    /// times too strong that looks like a field. So the document says, for the reason a bare
    /// <c>{"energy": 4000}</c> is refused.
    /// </remarks>
    public string? FileUnit { get; init; }

    /// <summary>
    /// Imported magnetic only: which array of the file to read. Absent means the first one in
    /// the file, which must then have three components.
    /// </summary>
    public string? Array { get; init; }

    /// <summary>
    /// Imported magnetic only: where the file's origin is put, a length vector. Absent means
    /// the file's coordinates are the model's.
    /// </summary>
    public VectorValue? Offset { get; init; }

    /// <summary>Half-space only: a point on the boundary plane.</summary>
    public VectorValue? PlanePoint { get; init; }

    /// <summary>Half-space only: unit normal pointing into the field region.</summary>
    public DirectionValue? InwardNormal { get; init; }

    /// <summary>Half-space only: the potential reached at <see cref="TurningDepth"/>.</summary>
    public QuantityValue? CapPotential { get; init; }

    /// <summary>
    /// Half-space only: the depth at which <see cref="CapPotential"/> is reached.
    /// An ion accelerated through that potential turns exactly here, which is how
    /// an ion mirror is actually designed.
    /// </summary>
    public QuantityValue? TurningDepth { get; init; }

    /// <summary>
    /// Ideal quadrupole only: the steady potential on the x pair. The y pair takes its
    /// negative, which is what makes the field a quadrupole rather than a quadrupole plus
    /// an offset.
    /// </summary>
    public QuantityValue? DirectPotential { get; init; }

    /// <summary>
    /// Ideal quadrupole only: zero-to-peak drive amplitude on the x pair.
    /// </summary>
    public QuantityValue? DriveAmplitude { get; init; }

    /// <summary>Ideal quadrupole only: the drive frequency.</summary>
    public QuantityValue? DriveFrequency { get; init; }

    /// <summary>
    /// Ideal quadrupole only: the inscribed radius, axis to nearest electrode surface.
    /// </summary>
    /// <remarks>
    /// It sets the field gradient and so the Mathieu parameters, which go as its square -
    /// so this is the one length the working point is most sensitive to.
    /// </remarks>
    public QuantityValue? InscribedRadius { get; init; }

    /// <summary>
    /// Ideal quadrupole only: the axis the field is invariant along, <c>x</c>, <c>y</c> or
    /// <c>z</c>. Absent means <c>z</c>, the transverse plane being x-y as it always was.
    /// </summary>
    /// <remarks>
    /// A mass filter's cross-section lies across z by convention, but a device whose beam
    /// axis is x - every axisymmetric tunnel here, since the half-plane solve puts the axis
    /// of rotation along x - needs the quadrupole across x. The transverse pair follows the
    /// cyclic order: z gives (x, y), x gives (y, z), y gives (z, x), so the potential is
    /// always <c>drive (u^2 - v^2) / r0^2</c> in that pair.
    /// </remarks>
    public string? Axis { get; init; }

    /// <summary>
    /// Quadro-logarithmic only: the axial potential curvature, of dimension volts per
    /// meter squared.
    /// </summary>
    /// <remarks>
    /// It sets the axial oscillation frequency and nothing else, which is the whole
    /// point of the field: <c>omega = sqrt(q k / m)</c> carries no radius, no angular
    /// momentum and no amplitude.
    /// </remarks>
    public QuantityValue? Curvature { get; init; }

    /// <summary>
    /// Quadro-logarithmic only: the radius at which the radial field vanishes. Bound
    /// orbits live inside it.
    /// </summary>
    public QuantityValue? CharacteristicRadius { get; init; }

    /// <summary>
    /// Quadro-logarithmic only: where the axial well is centered. Absent means the
    /// origin.
    /// </summary>
    public VectorValue? Center { get; init; }

    /// <summary>
    /// A box outside which this element contributes nothing. Analytic elements only.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An analytic field has no extent, because a formula does not — it is defined
    /// everywhere. That is harmless while such a field is an idealization of a whole
    /// instrument, and stops being harmless the moment one is an exact statement of a
    /// real device sitting <b>next to</b> another. A quadro-logarithmic potential grows
    /// as z squared, so an orbital trap declared beside the trap that injects it puts an
    /// enormous field across that trap.
    /// </para>
    /// <para>
    /// A solved element needs no region and may not declare one: it is already bounded by
    /// its own solve domain, and two statements about the same extent is one too many.
    /// </para>
    /// </remarks>
    public RegionDocument? Region { get; init; }
}

/// <summary>An axis-aligned box, given as its two opposite corners.</summary>
/// <remarks>
/// <b>The boundary is a field discontinuity and the potential does not generally match
/// across it</b>, because a box is not an equipotential of anything interesting. The
/// assembly measures the largest potential on the boundary and reports it: that is the
/// energy an ion gains or loses per crossing, and placing the box where the field has
/// decayed is what makes it small. The region says where the idealization is meant to
/// apply; it is not a conductor.
/// </remarks>
public sealed record RegionDocument
{
    /// <summary>Lower bound along x.</summary>
    public QuantityValue? MinX { get; init; }

    /// <summary>Upper bound along x.</summary>
    public QuantityValue? MaxX { get; init; }

    /// <summary>Lower bound along y.</summary>
    public QuantityValue? MinY { get; init; }

    /// <summary>Upper bound along y.</summary>
    public QuantityValue? MaxY { get; init; }

    /// <summary>Lower bound along z.</summary>
    public QuantityValue? MinZ { get; init; }

    /// <summary>Upper bound along z.</summary>
    public QuantityValue? MaxZ { get; init; }

    /// <summary>
    /// Optional: a distance inside every face over which the element rises linearly from
    /// nothing to full strength, so the potential is continuous across the face instead of
    /// stepping. Absent means a hard edge, which is what every earlier document had.
    /// </summary>
    /// <remarks>
    /// It stands in for the decay of a real electrode's field over about a bore radius, and
    /// is a modeling choice rather than anything solved - the run says so. For a confining
    /// RF it is the difference between a wall and an entrance: at a hard edge an ion at any
    /// radius meets the whole pseudopotential well at once and is held against it, while a
    /// fringe squeezes it toward the axis as the well grows under it. Must not exceed half
    /// the region's smallest extent, or the element never reaches full strength anywhere.
    /// </remarks>
    public QuantityValue? Fringe { get; init; }
}

/// <summary>The surface that ends the flight.</summary>
public sealed record DetectorDocument
{
    /// <summary>A point on the detector plane.</summary>
    public VectorValue? PlanePoint { get; init; }

    /// <summary>
    /// The plane normal, pointing back toward the flight volume. The flight ends
    /// when the ion crosses from the positive side to the negative side.
    /// </summary>
    public DirectionValue? Normal { get; init; }

    /// <summary>
    /// Optional: the radius of the detector, a disk in the plane centered on
    /// <see cref="PlanePoint"/>. Absent means the whole plane collects, which is what
    /// every earlier document had.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An ion that crosses the plane farther than this from the plane point still stops
    /// there - it is past the detector - but it is not an arrival: it is itemized as the
    /// loss <c>missed the detector</c> (ACC-5) and takes no part in a peak, a transmission
    /// or an emittance. The distance is measured in the plane, so along the invariant
    /// axis of a cross-section as well as across it.
    /// </para>
    /// <para>
    /// With none declared, a counted arrival that landed outside the shadow of every
    /// solved domain is reported by a warning that cannot be suppressed, because an
    /// unbounded plane counts an ion that left the instrument sideways as transmitted.
    /// </para>
    /// </remarks>
    public QuantityValue? Radius { get; init; }

    /// <summary>
    /// Optional: electrodes that are detectors too, by name. An ion that strikes one has
    /// arrived, exactly as one that crosses the plane has.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An instrument may detect in more than one place - a linear ion trap ejects through a
    /// slit in each of two rods onto a conversion dynode behind each - and one plane cannot
    /// stand for two surfaces facing opposite ways. Naming the electrodes that collect lets
    /// every figure taken from the arrivals (transmission, the arrival-time peak, resolving
    /// power) count them, and the run reports how many arrived at each.
    /// </para>
    /// <para>
    /// A name is an electrode's as the model declares it, in any solved element, and also
    /// stands for every electrode named with it and a hyphen after: a repeat's copies, or the
    /// pieces one conductor is written as. Trajectory runs only: a
    /// density run reports what each named surface took among its losses.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string>? Collectors { get; init; }

    /// <summary>
    /// Optional: further detector planes, each with a name. An ion that crosses one of them
    /// before it crosses the plane above has arrived there.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For an instrument that detects in more than one place and has no electrode standing
    /// where a detector is: two detectors facing each other across a trap, or a plane behind
    /// the source that counts the ions sent back. The flight ends at whichever plane the ion
    /// reaches first. The source must start on the positive side of every one.
    /// </para>
    /// <para>
    /// An arrival at a further plane counts as an arrival at a collecting electrode does: in
    /// the transmission, the arrival-time peak and everything taken from it, and the run
    /// reports how many arrived at each plane by name. The emittance, its orientation and
    /// the mean arrival energy are of the packet crossing the plane above alone. Trajectory
    /// runs only.
    /// </para>
    /// </remarks>
    public IReadOnlyList<DetectorPlaneDocument>? Planes { get; init; }
}

/// <summary>What a run records about its ions in flight, beside where each one ended.</summary>
public sealed record RecordDocument
{
    /// <summary>
    /// Planes an ion is recorded at each time it crosses one, in either direction: the time,
    /// where on the plane, its velocity and its kinetic energy. The flight goes on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each crossing is landed on exactly, as a detector is, so a recorded state has the
    /// integrator's own accuracy. A run writes every crossing to
    /// <c>results/&lt;model&gt;.crossings.csv</c> and reports, for each plane, how many ions
    /// crossed it and the mean and spread of where and when.
    /// </para>
    /// <para>
    /// Landing costs about fifty steps a crossing. That is nothing for a beam through a few
    /// planes; an ion that oscillates through a plane is recorded for its first hundred
    /// thousand crossings and the run says where it stopped recording.
    /// </para>
    /// </remarks>
    public IReadOnlyList<RecordPlaneDocument>? Planes { get; init; }
}

/// <summary>A plane ions are recorded at as they cross it.</summary>
public sealed record RecordPlaneDocument
{
    /// <summary>The plane's name: what its crossings are reported under. Required, and different from every other recording plane's.</summary>
    public string? Name { get; init; }

    /// <summary>A point on the plane.</summary>
    public VectorValue? PlanePoint { get; init; }

    /// <summary>
    /// The plane's normal. A crossing along it is reported with direction +1 and one against
    /// it with -1; both are recorded.
    /// </summary>
    public DirectionValue? Normal { get; init; }
}

/// <summary>A further detector plane, beside the one a detector always has.</summary>
public sealed record DetectorPlaneDocument
{
    /// <summary>
    /// The plane's name: what its arrivals, and the ions that miss its radius, are reported
    /// under. Required, and different from every other plane's and every electrode's.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>A point on the plane.</summary>
    public VectorValue? PlanePoint { get; init; }

    /// <summary>
    /// The plane normal, pointing back toward the flight volume. The flight ends when the
    /// ion crosses from the positive side to the negative side.
    /// </summary>
    public DirectionValue? Normal { get; init; }

    /// <summary>
    /// Optional: the radius of this detector, a disk in the plane centered on its plane
    /// point. Absent means the whole plane collects. A crossing outside it ends the flight
    /// and is the loss <c>missed</c> followed by the plane's name.
    /// </summary>
    public QuantityValue? Radius { get; init; }
}

/// <summary>Transport mode and its settings.</summary>
public sealed record TransportDocument
{
    /// <summary>
    /// <c>trajectory</c>, which flies each ion and is right below about 1e-2 mbar, or
    /// <c>diffusion</c>, which follows a density of ions through a gas and is right above
    /// that (REG-1). A phase of a sequence may say its own.
    /// </summary>
    public string Mode { get; init; } = "trajectory";

    /// <summary>Relative tolerance for the adaptive integrator.</summary>
    public double RelativeTolerance { get; init; } = 1e-11;

    /// <summary>Ceiling on simulated flight time. Required, as a runaway guard.</summary>
    public QuantityValue? MaximumFlightTime { get; init; }

    /// <summary>
    /// Interval at which the trajectory is sampled for rendering and export.
    /// This stream has its own cadence, independent of integration steps (TRJ-1).
    /// </summary>
    public QuantityValue? SampleInterval { get; init; }

    /// <summary>The background gas, or null for vacuum.</summary>
    public GasDocument? Gas { get; init; }

    /// <summary>
    /// Ion mobility, for the diffusive transport mode.
    /// </summary>
    /// <remarks>
    /// TRN-1 makes this an explicit input with stated field dependence, because it
    /// is the one number a diffusive calculation rests on entirely - the drift
    /// velocity, the diffusion coefficient through Einstein, and therefore the
    /// residence time and the spread all come from it. Omitted, it is derived from
    /// the gas cross section by Mason-Schamp and the result says so, since a derived
    /// value carries the cross section's uncertainty plus a first-order
    /// Chapman-Enskog approximation on top.
    /// </remarks>
    public MobilityDocument? Mobility { get; init; }

    /// <summary>
    /// The grid the density is tracked on, for the diffusive mode.
    /// </summary>
    /// <remarks>
    /// Defaults to the domain of the model's solved field, which is nearly always
    /// what is wanted. Declared separately when it is not: a field may be solved
    /// over a larger box than the region ions are followed through, and tracking a
    /// density over the whole of it would spend the run on empty space.
    /// </remarks>
    public DensityGridDocument? DensityGrid { get; init; }

    /// <summary>
    /// Whether the ions in a packet push on each other: <c>none</c> or <c>direct</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>none</c>, the default, flies each ion through a field that does not know
    /// the others exist. That is exactly right for a sparse beam and wrong for a
    /// dense packet, and the run says which it is either way.
    /// </para>
    /// <para>
    /// <c>direct</c> sums every pair, which is the reference method SC-1 names. The
    /// cost is quadratic in the trajectory count and the whole packet must be
    /// advanced in lockstep, so it is opt-in rather than a default: a thousand-ion
    /// cloud costs about half a million pair evaluations per stage, seven stages per
    /// step.
    /// </para>
    /// <para>
    /// <c>pic</c> deposits the packet's charge onto its own grid, solves Poisson once,
    /// and gathers the field back - SC-1's approximate method, validated against
    /// <c>direct</c>. It costs one solve plus O(N) rather than O(N squared), but the
    /// solve is not free: <strong>the crossing is near 850 trajectories</strong>, and
    /// below that the reference method is simply faster. Configure it with
    /// <see cref="SpaceChargeGrid"/>.
    /// </para>
    /// </remarks>
    public string SpaceCharge { get; init; } = "none";

    /// <summary>
    /// How the density is stepped in time, or null for the explicit default.
    /// </summary>
    /// <remarks>
    /// Only the diffusive mode has a density to step. Refused against a trajectory
    /// model rather than ignored, for the reason <see cref="SpaceChargeGrid"/> is.
    /// </remarks>
    public DensityStepDocument? DensityStep { get; init; }

    /// <summary>
    /// The grid <c>"spaceCharge": "pic"</c> deposits onto, or null for its defaults.
    /// </summary>
    /// <remarks>
    /// Refused where the method is not <c>pic</c>, rather than ignored: a block that
    /// configures nothing is a document that thinks it configured something.
    /// </remarks>
    public SpaceChargeGridDocument? SpaceChargeGrid { get; init; }

    /// <summary>
    /// Whether the charge a packet draws onto the electrodes beside it - its image charges -
    /// is part of its self-field. Schema 0.32.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>direct</c> and <c>pic</c> treat the packet as alone in space. With this set, the
    /// potential of the charge it induces on the conductors of the model's volume solve is
    /// solved for on that solve's own mesh - Laplace's equation, with minus the packet's
    /// free-space potential on every conductor surface and every grounded face of the domain -
    /// and its force is added to each ion. Every conductor is taken to be held at its potential
    /// by a supply. The solve is repeated as the packet moves, so a run costs a field solve
    /// for about every tenth of its clearance from the nearest conductor that the packet travels.
    /// </para>
    /// <para>
    /// Refused where it cannot act: without <c>direct</c> or <c>pic</c>; where the model has no
    /// <c>solved3d</c> element or more than one; where an element is a <c>solved2d</c>
    /// cross-section or axisymmetric solve, whose images are those of a line or a ring of
    /// charge and not of a packet; and on a volume solve declared as one half of a reflection.
    /// </para>
    /// </remarks>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ImageCharges { get; init; }
}

/// <summary>Ion mobility as it appears in a model document.</summary>
/// <remarks>
/// The field dependence is stated rather than assumed constant because it is not.
/// Above a few tens of townsend an ion is heated by the field, its collision rate
/// rises, and its mobility falls; treating it as constant there overestimates the
/// drift by tens of percent, which for a funnel is the difference between ions
/// arriving and ions not.
/// </remarks>
public sealed record MobilityDocument
{
    /// <summary>Mobility as the field goes to zero, at the declared gas density.</summary>
    public QuantityValue? ZeroField { get; init; }

    /// <summary>
    /// The quadratic coefficient of the reduced-field expansion:
    /// K(E/N) = K0 (1 + a (E/N)^2), with E/N in townsend.
    /// </summary>
    public double Alpha { get; init; }

    /// <summary>
    /// The reduced field, in townsend, this expansion was fitted to. Past it the
    /// value is an extrapolation and every result says so.
    /// </summary>
    public double ValidToTownsend { get; init; } = 50.0;
}

/// <summary>The region a density is tracked over, and how finely.</summary>
public sealed record DensityGridDocument
{
    /// <summary>Lower x bound.</summary>
    public QuantityValue? MinX { get; init; }

    /// <summary>Lower y bound.</summary>
    public QuantityValue? MinY { get; init; }

    /// <summary>Upper x bound.</summary>
    public QuantityValue? MaxX { get; init; }

    /// <summary>Upper y bound.</summary>
    public QuantityValue? MaxY { get; init; }

    /// <summary>Cells across x. Rounded up to a power of two.</summary>
    public int IntervalsX { get; init; } = 128;

    /// <summary>Cells across y. Rounded up to a power of two.</summary>
    public int IntervalsY { get; init; } = 64;
}

/// <summary>
/// The neutral gas the ions fly through.
/// </summary>
/// <remarks>
/// <para>
/// Absent means vacuum, and vacuum is bit-for-bit what this engine did before gas
/// existed - so adding the field changes no number in any model that does not
/// declare one.
/// </para>
/// <para>
/// A neutral is described by two numbers for collision purposes, its mass and its
/// polarizability, plus a collision cross section where the hard-sphere
/// description is used. Nothing here says what device the gas is in.
/// </para>
/// </remarks>
public sealed record GasDocument
{
    /// <summary>
    /// <c>none</c>, <c>hardSphere</c>, or <c>langevin</c>.
    /// </summary>
    /// <remarks>
    /// Spec figure 4 puts hard-sphere scattering below about 1e-5 mbar, where an
    /// ion may not collide at all and each collision is a glance off a residual
    /// molecule, and polarization capture between 1e-5 and 1e-2 mbar, where the ion
    /// draws the neutral onto itself. Above 1e-2 mbar neither applies: the mobility
    /// description with no discrete events does, and it is not built.
    /// </remarks>
    public string Model { get; init; } = "none";

    /// <summary>Gas pressure.</summary>
    public QuantityValue? Pressure { get; init; }

    /// <summary>Gas temperature. 300 K when omitted.</summary>
    public QuantityValue? Temperature { get; init; }

    /// <summary>Mass of one neutral, in daltons.</summary>
    public QuantityValue? Mass { get; init; }

    /// <summary>
    /// Collision cross section, for the hard-sphere model. Quoted in square
    /// angstroms, as a measured collision cross section is.
    /// </summary>
    public QuantityValue? CrossSection { get; init; }

    /// <summary>
    /// How fast the cross section falls as the ion and the neutral meet faster: it goes as their
    /// relative speed to minus this power. Zero, a rigid sphere, when omitted; 0 up to but not
    /// including 1.
    /// </summary>
    /// <remarks>
    /// The variable hard sphere of gas dynamics. <see cref="CrossSection"/> keeps its meaning, the
    /// one an ion's low-field mobility gives at the gas temperature, whatever this is, so a
    /// measured collision cross section is still what is entered. A helium atom goes deeper into a
    /// molecule the faster it arrives, and a trapped ion being ejected meets it ten times faster
    /// than one in a drift tube does.
    /// </remarks>
    public QuantityValue? CrossSectionSpeedExponent { get; init; }

    /// <summary>
    /// Polarizability volume, for the Langevin model. Nitrogen is 1.74 cubic
    /// angstroms, helium 0.205, argon 1.64.
    /// </summary>
    public QuantityValue? Polarizability { get; init; }

    /// <summary>
    /// Bulk velocity of the neutral gas. Stationary when omitted, which spec
    /// figure 4 marks adequate below about 1e-2 mbar.
    /// </summary>
    public VectorValue? DriftVelocity { get; init; }

    /// <summary>
    /// An imported neutral velocity <em>field</em> (GAS-1), which is
    /// needed above about 1e-2 mbar.
    /// </summary>
    /// <remarks>
    /// Referenced, never embedded (PRJ-2): a CFD field is thousands of numbers, and
    /// a model document is meant to stay small, text and diffable. Overrides
    /// <see cref="DriftVelocity"/> where both are given, because a field is the more
    /// specific statement.
    /// </remarks>
    public GasFlowDocument? VelocityField { get; init; }

    /// <summary>
    /// An imported <em>pressure</em> field, which is the other half of a
    /// differentially pumped instrument (GAS-1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A velocity field on its own gives the neutrals a velocity everywhere and the
    /// same number of them everywhere. A funnel behind an inlet capillary spans
    /// decades of pressure between its entrance and its exit, and every collision
    /// rate, mean free path, mobility and diffusion coefficient in it varies with
    /// that.
    /// </para>
    /// <para>
    /// <see cref="Pressure"/> stays required and becomes the <em>reference</em>: it
    /// is the density the declared or derived mobility belongs to, and the field
    /// grades away from it. Both are reported on every run so a reader can see how
    /// far apart they are.
    /// </para>
    /// </remarks>
    public GasPressureFieldDocument? PressureField { get; init; }

    /// <summary>
    /// Seed for the collision random stream, so a collisional run is reproducible
    /// from its manifest (PRJ-3).
    /// </summary>
    public int Seed { get; init; } = 20_240_101;
}

/// <summary>The grid a particle-in-cell space-charge solve uses.</summary>
/// <remarks>
/// Both numbers are approximation knobs rather than conveniences, so both are
/// declarable and both are reported on the result: the node count sets how well the
/// packet is resolved, and the padding sets how nearly the grounded box stands in for
/// free space. They pull against each other at a fixed cost, which is what makes them
/// worth stating rather than burying.
/// </remarks>
public sealed record SpaceChargeGridDocument
{
    /// <summary>
    /// Nodes across the box. Rounded up to a power of two, so 32 and 48 are the same
    /// mesh.
    /// </summary>
    public int? Nodes { get; init; }

    /// <summary>Box half-width as a multiple of the packet's RMS radius.</summary>
    /// <remarks>
    /// A packet in flight is in free space and this puts it in a grounded box.
    /// Centering the box on the packet is what keeps that cheap - a centered
    /// distribution induces almost no field at its own center - and this buys the
    /// residual down, at the cost of resolving the packet with fewer cells.
    /// </remarks>
    public double? Padding { get; init; }

    /// <summary>
    /// Fractional change in the packet's RMS radius that forces a new solve.
    /// </summary>
    /// <remarks>
    /// The grid travels with the packet, so uniform translation is exact and costs
    /// nothing; the only thing that ages between solves is the packet's shape. That
    /// is why the criterion is written on shape rather than on a step count.
    /// </remarks>
    public double? RefreshTolerance { get; init; }
}

/// <summary>How a diffusive run advances its density in time.</summary>
/// <remarks>
/// <para>
/// The explicit scheme is bounded by the faster of two limits: diffusion, and the
/// Courant condition on how fast the drift crosses a cell. In a driven structure the
/// second is severe for a reason worth knowing - the ponderomotive well's gradient is
/// steepest at an electrode edge, which is exactly where the density is almost zero,
/// so <strong>the step is set by a region where nothing is happening</strong>. On the
/// shipped ion funnel at 2 mbar that is 195 ps against a diffusion limit of 747 ns.
/// </para>
/// <para>
/// The implicit scheme has no stability limit and charges Gauss-Seidel sweeps instead.
/// <strong>Whether that is a bargain depends on which limit was binding</strong>: the
/// iteration's difficulty is set by the diffusive part of the operator, so a step long
/// by Courant's standard but still short by diffusion's converges in about three
/// sweeps - 10.8x the speed for 0.108% on that funnel - while a problem already at its
/// diffusion limit needs tens of sweeps and comes out slower than stepping explicitly.
/// </para>
/// </remarks>
public sealed record DensityStepDocument
{
    /// <summary>
    /// <c>explicit</c>, the default, or <c>implicit</c>.
    /// </summary>
    public string Scheme { get; init; } = "explicit";

    /// <summary>
    /// How many times the explicit stability limit to step, for the implicit scheme.
    /// </summary>
    /// <remarks>
    /// Backward Euler is first order, so <strong>the error is linear in this</strong>:
    /// measured on the shipped funnel over 5 us at 0.008, 0.028, 0.108, 0.427 and
    /// 1.673 percent for gains of 4, 16, 64, 256 and 1024. Over a longer flight it
    /// <em>falls</em> rather than accumulating - 0.057 percent at gain 64 over 50 us
    /// against 0.108 over 5 - because the error is concentrated in the initial
    /// transient, while the speedup grows from 10.8x to 21.1x because the explicit
    /// cost is linear in the window and the sweeps per step are not. There is no
    /// default above one because what gain is acceptable is an accuracy question, and
    /// nothing here measures the accuracy of a step it has not taken.
    /// </remarks>
    public double? Gain { get; init; }
}
