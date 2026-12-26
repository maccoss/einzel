using Einzel.Compute;
using Einzel.Core.Numerics;

namespace Einzel.Fields.Solved;

/// <summary>
/// The finest level of a volume solve on a graphics card, where there is one and the mesh is large
/// enough to be worth sending.
/// </summary>
/// <remarks>
/// <para>
/// <b>A solve gives the same field to the last bit on either</b>, so where it ran is a matter of
/// how long it took and nothing else. That is what lets the choice be made for the caller, and it is
/// checked rather than assumed: before a process first uses a card, both solve a small mesh that has
/// everything a stencil can meet, and a card that differs in one bit is not used.
/// </para>
/// <para>
/// <b>The coarse levels are always the processor's.</b> See <see cref="FinestLevel"/>.
/// </para>
/// </remarks>
public sealed class CardSolve : IDisposable
{
    /// <summary>The environment variable that keeps solves on the processor.</summary>
    public const string Variable = "EINZEL_COMPUTE";

    /// <summary>The fewest nodes a mesh is sent to a card with.</summary>
    /// <remarks>
    /// Not where a card is faster, which is from about a quarter of a million, but where it repays
    /// the second that opening and checking one takes: at four million nodes a solve is 0.4 s
    /// shorter, and a model has two or three. Measured; see docs/numerics.md.
    /// </remarks>
    internal const long MinimumNodes = 4_000_000;

    /// <summary>What a test puts in place of the search for a card, on the thread it runs on.</summary>
    internal static readonly AsyncLocal<Forced?> ForTest = new();

    private static readonly Lock Checking = new();
    private static bool isChecked;

    private readonly FinestLevel _level;
    private readonly IDisposable _taken;

    private CardSolve(GraphicsCard card, IDisposable taken, FinestLevel level)
    {
        Card = card;
        _taken = taken;
        _level = level;
    }

    /// <summary>A card to use in place of the one found, and the fewest nodes to send it.</summary>
    /// <param name="Card">The card, or null for none.</param>
    /// <param name="MinimumNodes">The fewest nodes.</param>
    internal sealed record Forced(GraphicsCard? Card, long MinimumNodes = 0);

    /// <summary>The card in use.</summary>
    internal GraphicsCard Card { get; }

    /// <summary>
    /// Whether <see cref="Variable"/> lets a card be used. Unset or <c>auto</c> does; anything else
    /// keeps every solve on the processor, whose answers are the same.
    /// </summary>
    public static bool Allowed =>
        Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 } asked
        || asked.Equals("auto", StringComparison.OrdinalIgnoreCase);

    /// <summary>The card solves are sent to, checked, or null where they all run on the processor.</summary>
    /// <returns>The card.</returns>
    /// <remarks>Opens the card and compiles for it when first asked, which takes about a second.</remarks>
    public static GraphicsCard? Usable()
    {
        if (!Allowed || GraphicsCard.Preferred is not { } card)
        {
            return null;
        }

        lock (Checking)
        {
            if (!isChecked)
            {
                isChecked = true;

                if (CardCheck.Difference(card) is { } difference)
                {
                    card.Refuse(difference);
                }
            }
        }

        return card.Refusal is null ? card : null;
    }

    /// <summary>Which graphics cards there are and what is done with each, in a sentence.</summary>
    /// <param name="check">
    /// Whether to check the card now, as the first solve to use it would. That compiles for it and
    /// solves a small mesh four times, which takes about a second; without it a card that has not
    /// been checked is said to be so.
    /// </param>
    /// <returns>The sentence.</returns>
    /// <remarks>Having none is not a fault: the processor's answers are the same.</remarks>
    public static string Describe(bool check)
    {
        if (!Allowed)
        {
            return $"not used: {Variable} is set to '{Environment.GetEnvironmentVariable(Variable)}'. Solves run on the processor";
        }

        if (check)
        {
            Usable();
        }

        if (GraphicsCard.Devices.Count == 0)
        {
            return "none found. Solves run on the processor";
        }

        bool known;

        lock (Checking)
        {
            known = isChecked;
        }

        return string.Join("; ", GraphicsCard.Devices.Select(device =>
        {
            // The one device the search did not refuse is the card, which may have been since.
            var refusal = device.Refusal ?? GraphicsCard.Preferred?.Refusal;
            var size = string.Create(
                System.Globalization.CultureInfo.InvariantCulture, $"{device.MemoryBytes / (double)(1L << 30):F0} GiB");

            return refusal is null
                ? string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{device.Name} ({size}, {device.Through}): used for volume meshes of {MinimumNodes:N0} nodes or more{(known ? ", and passed its check" : ", if it passes the check made before the first. 'einzel doctor --check-card' makes it now")}")
                : $"{device.Name}: not used, {refusal}";
        }));
    }

    /// <summary>Puts a solve's finest level on a card, where that is worth doing.</summary>
    /// <param name="mask">The mesh.</param>
    /// <param name="potential">The potential to start from.</param>
    /// <param name="source">The right-hand side, or null.</param>
    /// <returns>The level, or null where the solve stays on the processor.</returns>
    internal static CardSolve? Begin(DirichletMask3D mask, ScalarField3D potential, ScalarField3D? source)
    {
        var forced = ForTest.Value;

        // First, and before anything that touches the library: most solves are small, and a run
        // with only those must not pay for looking.
        if (mask.Grid.NodeCount < (forced?.MinimumNodes ?? MinimumNodes))
        {
            return null;
        }

        var card = forced is null ? Usable() : forced.Card;

        if (card is null || card.Refusal is not null)
        {
            return null;
        }

        IDisposable? taken = null;

        // Taking the card and asking for its memory are inside too: a driver that was reset since
        // the last solve says so at the first thing it is asked.
        try
        {
            taken = card.TryTake();

            if (taken is null
                || card.AvailableBytes < FinestLevel.BytesFor(mask.Grid.NodeCount, mask.Cuts?.CutCount ?? 0, source is not null))
            {
                return null;
            }

            var solve = new CardSolve(card, taken, Send(card, mask, potential, source));

            // The solve gives it back from here.
            taken = null;

            return solve;
        }
        catch (GraphicsCardException problem)
        {
            Failed(card, problem);

            return null;
        }
        finally
        {
            taken?.Dispose();
        }
    }

    /// <summary>Stops using a card that failed.</summary>
    /// <param name="card">The card.</param>
    /// <param name="problem">What happened.</param>
    internal static void Failed(GraphicsCard card, GraphicsCardException problem) =>
        card.Refuse($"it failed while {problem.Message}: {problem.InnerException?.Message.ReplaceLineEndings(" ")}");

    /// <summary>Relaxes the level once.</summary>
    internal void Smooth() => _level.Smooth();

    /// <summary>Works out the residual and brings it back.</summary>
    /// <param name="into">Where to write it.</param>
    internal void Residual(ScalarField3D into) => _level.Residual(into.Values);

    /// <summary>The residual, carried to a coarse level.</summary>
    /// <param name="coarse">The level.</param>
    /// <param name="averaged">As the rediscretized hierarchy carries it, or as the Galerkin one does.</param>
    /// <returns>The coarse right-hand side.</returns>
    internal ScalarField3D Restricted(Grid3D coarse, bool averaged)
    {
        var result = new ScalarField3D(coarse);

        _level.Residual();
        _level.Restrict(result.Values, coarse.CountX, coarse.CountY, coarse.CountZ, averaged);

        return result;
    }

    /// <summary>Adds a coarse level's correction.</summary>
    /// <param name="correction">The correction.</param>
    /// <param name="averaged">As the rediscretized hierarchy adds it, or as the Galerkin one does.</param>
    internal void Correct(ScalarField3D correction, bool averaged)
    {
        var coarse = correction.Grid;

        _level.Correct(correction.Values, coarse.CountX, coarse.CountY, coarse.CountZ, averaged);
    }

    /// <summary>Brings the potential back.</summary>
    /// <param name="into">Where to write it.</param>
    internal void Read(ScalarField3D into) => _level.Read(into.Values);

    /// <inheritdoc/>
    public void Dispose()
    {
        _level.Dispose();
        _taken.Dispose();
    }

    private static FinestLevel Send(
        GraphicsCard card, DirichletMask3D mask, ScalarField3D potential, ScalarField3D? source)
    {
        var grid = mask.Grid;
        var cuts = mask.Cuts;
        var flags = GridArrays.New<byte>(grid.NodeCount);

        SweepThreads.OverRows(grid, SweepThreads.DegreeFor(grid.NodeCount), (j, k) =>
        {
            var side = j == 0 || k == 0 || j == grid.CountY - 1 || k == grid.CountZ - 1;

            for (var i = 0; i < grid.CountX; i++)
            {
                var node = grid.Index(i, j, k);

                flags[node] = (byte)((cuts?.CutArmsAt(node) ?? 0)
                    | (mask.IsFixedAt(node) ? LevelNodes.Held : 0)
                    | (side || i == 0 || i == grid.CountX - 1 ? LevelNodes.Edge : 0));
            }
        });

        // Spelled with the solver's own expressions: an aspect a rounding away is another stencil.
        var shape = new LevelShape(
            grid.CountX,
            grid.CountY,
            grid.CountZ,
            0.5 * grid.SpacingX * grid.SpacingX,
            (grid.SpacingX / grid.SpacingY) * (grid.SpacingX / grid.SpacingY),
            (grid.SpacingX / grid.SpacingZ) * (grid.SpacingX / grid.SpacingZ),
            Bit(mask.UpperX, Arm3D.East) | Bit(mask.LowerX, Arm3D.West)
                | Bit(mask.UpperY, Arm3D.North) | Bit(mask.LowerY, Arm3D.South)
                | Bit(mask.UpperZ, Arm3D.Up) | Bit(mask.LowerZ, Arm3D.Down));

        var nodes = new LevelNodes
        {
            Flags = flags,
            Before = cuts is null ? default : cuts.Before,
            Fractions = cuts is null ? default : cuts.Fractions,
            Surfaces = cuts is null ? default : cuts.PotentialsForRevaluing,
        };

        return new FinestLevel(card, shape, nodes, potential.Values, source is null ? default : source.Values);
    }

    private static int Bit(EdgeCondition condition, Arm3D arm) =>
        condition == EdgeCondition.Neumann ? 1 << (int)arm : 0;
}
