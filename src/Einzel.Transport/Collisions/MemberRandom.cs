namespace Einzel.Transport.Collisions;

/// <summary>
/// One member's random stream, derived from a declared seed, the member's index
/// in its ensemble, and the leg of the flight it belongs to.
/// </summary>
/// <remarks>
/// <para>
/// <strong>This is the only place a per-member stream is derived.</strong> Every
/// ensemble statistic in a gas - equipartition, mobility, a bootstrap interval -
/// assumes its ions are independent, and for as long as each ion's stream was
/// <c>new Random(seed + index)</c> they were not: .NET's seeded generator is a
/// subtractive generator whose whole state is a linear function of the seed, so
/// the k-th draw of seed s+1 minus the k-th draw of seed s is one constant
/// (modulo one) whatever s is. Members of an ensemble were then a lattice in the
/// draw rather than a sample of it. The same spelling also made member i+1 of a
/// run seeded s the same ion as member i of a run seeded s+1.
/// </para>
/// <para>
/// Here the three integers are folded into one 64-bit key through the SplitMix64
/// finalizer after each, which is a bijection with full avalanche: keys that
/// differ in one bit give states that differ in about half of theirs. The key
/// then seeds xoshiro256** through a SplitMix64 sequence, which is the seeding
/// its authors specify. The seed, the member and the leg are separate arguments
/// and not a sum, so there is nothing for a caller to add an index to.
/// </para>
/// <para>
/// Deterministic and platform-independent: integer arithmetic only, so a run is
/// reproducible from its manifest (PRJ-3) on any machine, and member i of an
/// ensemble has the same stream however many members follow it.
/// </para>
/// </remarks>
public sealed class MemberRandom
{
    private const ulong Golden = 0x9E3779B97F4A7C15UL;

    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    /// <summary>Creates the stream of one member of one leg of a seeded ensemble.</summary>
    /// <param name="seed">The declared seed.</param>
    /// <param name="member">
    /// The member's index in its ensemble; zero for a single ion. Required rather than
    /// defaulted, so that <c>new MemberRandom(seed + i)</c> does not compile.
    /// </param>
    /// <param name="leg">
    /// Which leg of a multi-leg flight the stream is for; zero where there is one.
    /// A leg restarted on its member's earlier stream would repeat that stream's
    /// collisions.
    /// </param>
    public MemberRandom(int seed, int member, int leg = 0)
    {
        var key = Key(seed, member, leg);

        unchecked
        {
            _s0 = Mix(key += Golden);
            _s1 = Mix(key += Golden);
            _s2 = Mix(key += Golden);
            _s3 = Mix(key + Golden);
        }
    }

    /// <summary>The 64-bit key a seed, a member and a leg are folded into.</summary>
    /// <param name="seed">The declared seed.</param>
    /// <param name="member">The member's index in its ensemble.</param>
    /// <param name="leg">The leg of the flight.</param>
    /// <returns>The key. Exposed so a test can assert on the mixing itself.</returns>
    /// <remarks>
    /// A finalizer after each argument rather than one over a packed word, so
    /// that no pair of arguments shares bits before mixing: three 32-bit integers
    /// do not fit one 64-bit word, and packing two and adding the third would be
    /// the sum this type exists to remove.
    /// </remarks>
    public static ulong Key(int seed, int member, int leg)
    {
        // Three different odd constants, so that the same integer in two
        // different roles does not enter the same way.
        unchecked
        {
            var key = Mix((uint)seed + Golden);
            key = Mix(key ^ ((uint)member + 0xC2B2AE3D27D4EB4FUL));
            return Mix(key ^ ((uint)leg + 0x165667B19E3779F9UL));
        }
    }

    /// <summary>The next 64 random bits.</summary>
    /// <returns>The bits.</returns>
    public ulong NextUInt64()
    {
        // xoshiro256** 1.0, Blackman and Vigna.
        var result = unchecked(ulong.RotateLeft(_s1 * 5UL, 7) * 9UL);
        var shifted = _s1 << 17;

        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= shifted;
        _s3 = ulong.RotateLeft(_s3, 45);

        return result;
    }

    /// <summary>The next uniform draw on [0, 1).</summary>
    /// <returns>A multiple of 2^-53, never one.</returns>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>The SplitMix64 finalizer: a bijection on 64 bits with full avalanche.</summary>
    private static ulong Mix(ulong z)
    {
        unchecked
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
