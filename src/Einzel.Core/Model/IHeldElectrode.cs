namespace Einzel.Core.Model;

/// <summary>What an electrode holds, whichever way it is drawn: a cross-section's or a volume's.</summary>
/// <remarks>
/// What two electrodes hold, and how a stage changes it, are questions of the voltages and not of
/// the shape, so they are answered once for both.
/// </remarks>
internal interface IHeldElectrode
{
    /// <summary>What it is called.</summary>
    string Name { get; }

    /// <summary>The potential it holds, in volts.</summary>
    double Potential { get; }

    /// <summary>What it takes from the drives.</summary>
    IReadOnlyList<CompiledTap> Taps { get; }

    /// <summary>Whether two electrodes hold the same thing at every instant.</summary>
    /// <param name="a">One.</param>
    /// <param name="b">The other.</param>
    /// <returns>True where the potential and every tap agree.</returns>
    /// <remarks>
    /// Order matters, and that is the conservative reading: two electrodes whose taps are the same set
    /// in a different order really do hold the same thing, and calling them different costs a spurious
    /// refusal rather than a silent wrong field. Templates write their taps in one order anyway.
    /// </remarks>
    static bool Agree(IHeldElectrode a, IHeldElectrode b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (a.Potential != b.Potential || a.Taps.Count != b.Taps.Count)
        {
            return false;
        }

        for (var k = 0; k < a.Taps.Count; k++)
        {
            if (a.Taps[k].Drive != b.Taps[k].Drive
                || a.Taps[k].Amplitude != b.Taps[k].Amplitude
                || a.Taps[k].Phase != b.Taps[k].Phase)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Every set of electrodes a run stands on: as declared, and at each end of each stage.</summary>
    /// <typeparam name="TElectrode">The plane's electrode or the volume's.</typeparam>
    /// <param name="electrodes">The electrodes as declared.</param>
    /// <param name="stages">Those of each stage, and those at its end where it ramps.</param>
    /// <returns>The sets, the declared one first.</returns>
    static IReadOnlyList<IReadOnlyList<TElectrode>> States<TElectrode>(
        IReadOnlyList<TElectrode> electrodes,
        IEnumerable<(IReadOnlyList<TElectrode> Start, IReadOnlyList<TElectrode>? End)> stages)
    {
        var states = new List<IReadOnlyList<TElectrode>> { electrodes };

        foreach (var (start, end) in stages)
        {
            if (start.Count == electrodes.Count)
            {
                states.Add(start);
            }

            if (end is not null && end.Count == electrodes.Count)
            {
                states.Add(end);
            }
        }

        return states;
    }
}
