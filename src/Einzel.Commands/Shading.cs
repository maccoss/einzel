namespace Einzel.Commands;

/// <summary>Where a conductor sits on the potential scale.</summary>
/// <remarks>
/// <para>
/// <b>Separate from the viewport so it can be checked without one.</b> Deciding what color
/// an electrode is drawn in needs no GL context, no window and no platform, and leaving it
/// inside the shell's GL control put it behind all three - which is why the defect below
/// lived in a viewport nothing could test.
/// </para>
/// <para>
/// <b>In the command layer rather than the shell, because two things now draw with it.</b>
/// The window and <c>einzel render still</c> must color one model the same way, and UI-1
/// forbids the shell from producing render output - so the decision lives where both can
/// reach it and neither owns it.
/// </para>
/// </remarks>
public static class Shading
{
    /// <summary>The extreme of what a conductor holds, keeping the drive's own sign.</summary>
    /// <param name="conductor">The conductor as the command layer described it.</param>
    /// <returns>Volts, signed about ground.</returns>
    /// <remarks>
    /// <para>
    /// <b>The drive amplitude is signed, and the sign is the whole point.</b> A quadrupole's
    /// two rod pairs are exact negatives - that is what makes them one basis channel - so a
    /// tap of +500 V and one of -500 V are antiphase, and a drawing that loses the
    /// distinction paints all four rods identically. Which is the single most informative
    /// thing about a driven structure's picture.
    /// </para>
    /// <para>
    /// <b>A first version took the absolute value and recovered the sign from the DC</b>,
    /// which is zero for a purely driven electrode - so every rod came back at +500 V. That
    /// is the sixth appearance of reading a driven electrode through a quantity that is not
    /// its drive, and the first to survive into a viewport.
    /// </para>
    /// <para>
    /// Adding is right rather than merely convenient: the potential swings over
    /// <c>DC +/- amplitude</c>, and with a signed amplitude the sum is the end of that swing
    /// furthest from ground where the DC and the drive push the same way, and the end nearest
    /// it otherwise. Ground stays ground either way, which is the value a reader looks for
    /// first.
    /// </para>
    /// </remarks>
    public static double Peak(ConductorSurface conductor)
    {
        ArgumentNullException.ThrowIfNull(conductor);

        return conductor.PotentialVolts + conductor.DriveAmplitudeVolts;
    }

    /// <summary>The widest excursion from ground over the conductors given, with no fallback.</summary>
    /// <param name="conductors">The conductors that are drawn.</param>
    /// <returns>Volts, zero where every conductor is at ground or there are none.</returns>
    /// <remarks>
    /// The one statement of "the metal's span is the largest <c>|Peak|</c>". <see cref="Span"/>
    /// paints with it and the legend states it, so the two cannot drift: the paint needs a
    /// nonzero divisor and the legend must not invent a range, which is the only way they
    /// differ and is <see cref="Span"/>'s fallback alone.
    /// </remarks>
    public static double Widest(IReadOnlyList<ConductorSurface> conductors)
    {
        ArgumentNullException.ThrowIfNull(conductors);

        var widest = 0.0;

        foreach (var conductor in conductors)
        {
            widest = Math.Max(widest, Math.Abs(Peak(conductor)));
        }

        return widest;
    }

    /// <summary>The widest excursion from ground anywhere in a scene, as a divisor.</summary>
    /// <param name="conductors">The conductors that are drawn.</param>
    /// <returns>Volts, always positive, and one where there is nothing to measure.</returns>
    /// <remarks>
    /// Taken over the same <see cref="Peak"/> the fraction is computed from, so the scale
    /// cannot be narrower than the values put on it - a span built from a different
    /// expression would clamp the very electrodes that set it. The fallback of one volt
    /// exists so the fraction cannot divide by zero; it is not a range to state.
    /// </remarks>
    public static double Span(IReadOnlyList<ConductorSurface> conductors)
    {
        var widest = Widest(conductors);

        return widest > 0.0 ? widest : 1.0;
    }

    /// <summary>Where a conductor falls on a diverging ramp, from zero to one.</summary>
    /// <param name="conductor">The conductor to place.</param>
    /// <param name="span">The widest excursion from ground in the scene.</param>
    /// <returns>Zero at the most negative, a half at ground, one at the most positive.</returns>
    /// <remarks>
    /// <b>Symmetric about ground rather than stretched across the observed range.</b> A lens
    /// holding 0 and 500 V would otherwise put the neutral color at 250, and a grounded tube
    /// would be painted like a genuinely negative one - ground being the value a reader looks
    /// for first.
    /// </remarks>
    public static double Fraction(ConductorSurface conductor, double span) =>
        Fraction(Peak(conductor), span, null);

    /// <summary>Where a conductor falls on a diverging ramp, on the scale the picture uses.</summary>
    /// <param name="conductor">The conductor to place.</param>
    /// <param name="span">The widest excursion from ground in the scene.</param>
    /// <param name="knee">The scale's knee, or null for a linear scale (<see cref="Knee"/>).</param>
    /// <returns>Zero at the most negative, a half at ground, one at the most positive.</returns>
    public static double Fraction(ConductorSurface conductor, double span, double? knee) =>
        Fraction(Peak(conductor), span, knee);

    /// <summary>Where a potential falls on a diverging ramp symmetric about ground.</summary>
    /// <param name="volts">The potential to place.</param>
    /// <param name="span">The widest excursion from ground in the scene: the ramp's ends.</param>
    /// <param name="knee">
    /// Null for a linear scale; otherwise the potential below which the scale is linear and
    /// above which it is logarithmic (<see cref="Knee"/>).
    /// </param>
    /// <returns>Zero at <c>-span</c>, a half at ground, one at <c>+span</c>.</returns>
    /// <remarks>
    /// With a knee the position is <c>asinh(V / knee) / asinh(span / knee)</c>: proportional
    /// to the potential within a few knees of ground and to its logarithm beyond, and odd, so
    /// ground stays at the neutral color and a rod pair in antiphase stays a pair of opposite
    /// colors. Without one it is <c>V / span</c>, which is what every picture used before the
    /// knee existed - and what a picture whose electrodes all lie within a decade still uses,
    /// to the bit.
    /// </remarks>
    public static double Fraction(double volts, double span, double? knee)
    {
        if (!(span > 0.0))
        {
            return 0.5;
        }

        var position = knee is { } k && k > 0.0
            ? Math.Asinh(volts / k) / Math.Asinh(span / k)
            : volts / span;

        return 0.5 + (0.5 * Math.Clamp(position, -1.0, 1.0));
    }

    /// <summary>How far apart two neighboring electrode potentials must be for the scale to bend.</summary>
    /// <remarks>
    /// A decade. Below it, a linear scale draws every electrode's field: contour levels spaced
    /// across the whole range still fall several to a group. Above it, the smaller group lies
    /// between two levels or under one, and its field is not drawn at all - the three-section
    /// linear ion trap's 257 V RF beside its -15 kV conversion dynodes, where twelve levels
    /// 2.6 kV apart put none inside the trap.
    /// </remarks>
    public const double KneeGap = 10.0;

    /// <summary>
    /// The potential the scale bends at, where the drawn electrodes fall into groups more than
    /// a decade apart; null where they do not and the scale stays linear.
    /// </summary>
    /// <param name="conductors">The conductors that are drawn.</param>
    /// <returns>Volts, or null for a linear scale.</returns>
    /// <remarks>
    /// <para>
    /// <b>The widest gap between neighbors, not the smallest potential.</b> The distinct
    /// nonzero <c>|Peak|</c>s are sorted and the largest ratio between neighbors found; where
    /// it exceeds <see cref="KneeGap"/> the knee is a tenth of the potential just below it,
    /// which puts about three contour levels either way inside the lower group. Taking the
    /// smallest potential instead would bend the scale for every graded ring stack - a funnel
    /// or a mobility tunnel has rings at fractions of a volt beside rings at tens of volts, a
    /// continuous chain with no gap in it, and is drawn as it always was.
    /// </para>
    /// <para>
    /// Ground is not a potential here: grounded metal is at the middle of the ramp on any
    /// scale. A value under a billionth of the widest counts as ground, so a potential that is a
    /// rounding residue cannot set a knee.
    /// </para>
    /// </remarks>
    public static double? Knee(IReadOnlyList<ConductorSurface> conductors)
    {
        ArgumentNullException.ThrowIfNull(conductors);

        var widest = Widest(conductors);

        if (!(widest > 0.0))
        {
            return null;
        }

        var levels = conductors
            .Select(c => Math.Abs(Peak(c)))
            .Where(v => v > widest * 1e-9)
            .Distinct()
            .OrderBy(v => v)
            .ToList();

        var below = 0.0;
        var gap = 1.0;

        for (var i = 1; i < levels.Count; i++)
        {
            var ratio = levels[i] / levels[i - 1];

            if (ratio > gap)
            {
                gap = ratio;
                below = levels[i - 1];
            }
        }

        return gap > KneeGap ? below / 10.0 : null;
    }

    /// <summary>A potential's place on the scale, before it is divided by the span's.</summary>
    /// <param name="volts">The potential.</param>
    /// <param name="knee">The knee, or null for a linear scale.</param>
    /// <returns><c>asinh(V / knee)</c>, or <c>V</c> itself without a knee.</returns>
    public static double OnScale(double volts, double? knee) =>
        knee is { } k && k > 0.0 ? Math.Asinh(volts / k) : volts;

    /// <summary>The potential at a place on the scale: the inverse of <see cref="OnScale"/>.</summary>
    /// <param name="position">A value <see cref="OnScale"/> returned, or one between two of them.</param>
    /// <param name="knee">The knee, or null for a linear scale.</param>
    /// <returns>Volts.</returns>
    public static double FromScale(double position, double? knee) =>
        knee is { } k && k > 0.0 ? k * Math.Sinh(position) : position;
}
