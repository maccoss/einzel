namespace Einzel.Shell.Presentation;

/// <summary>Which side of the picture the cards stand on: the one where they do not cover what they are about.</summary>
/// <remarks>
/// Decided when something is selected or its card grows, and kept until then. A card that went from side to side as the picture
/// was turned, or as its own buttons were pressed, would not be where the hand is.
/// <para>
/// In a narrow picture neither side is clear of an electrode in the middle, and a card may then be dragged. Where it was put it stays, open or folded, until
/// something else is selected.
/// </para>
/// </remarks>
public sealed class CardSide
{
    // How much of a card is left in the picture however far it is dragged, in pixels.
    private const double Kept = 40.0;

    private object? _about;
    private object? _grown;

    /// <summary>Whether they stand on the right. They start on the left.</summary>
    public bool Right { get; private set; }

    /// <summary>How far they have been dragged from there, in pixels to the right and down.</summary>
    public (double X, double Y) Moved { get; private set; }

    /// <summary>Drags them, as far as leaves them in the picture to be taken hold of again.</summary>
    /// <param name="to">How far from where they stand, in pixels to the right and down.</param>
    /// <param name="cardWidth">How wide they are, with the room at their edge.</param>
    /// <param name="width">How wide the picture is.</param>
    /// <param name="height">How tall it is.</param>
    public void Move((double X, double Y) to, double cardWidth, double width, double height)
    {
        var from = Right ? width - cardWidth : 0.0;

        Moved = (
            Math.Max(Kept - cardWidth, Math.Min(width - Kept, from + to.X)) - from,
            Math.Max(0.0, Math.Min(height - Kept, to.Y)));
    }

    /// <summary>Takes in what the cards are about.</summary>
    /// <param name="about">What is selected, to know when that changes; null for nothing.</param>
    /// <param name="outline">Its lines on the picture, as x and y pairs in pixels.</param>
    /// <param name="cardWidth">How wide the cards are, with the room at their edge.</param>
    /// <param name="cardHeight">How tall.</param>
    /// <param name="width">How wide the picture is.</param>
    /// <param name="rightTaken">Whether something else stands on the right.</param>
    /// <param name="grown">What of the card is open, to know when that changes.</param>
    /// <returns><see cref="Right"/>.</returns>
    public bool For(
        object? about, IReadOnlyList<IReadOnlyList<double>> outline, double cardWidth, double cardHeight, double width, bool rightTaken, object? grown = null)
    {
        ArgumentNullException.ThrowIfNull(outline);

        var other = !Equals(about, _about);

        if (other || rightTaken)
        {
            Moved = (0.0, 0.0);
        }

        if (rightTaken)
        {
            Right = false;
        }
        else if (about is not null && Moved == (0.0, 0.0) && (other || !Equals(grown, _grown)))
        {
            var (left, right) = (Covered(outline, 0.0, cardWidth, cardHeight), Covered(outline, width - cardWidth, width, cardHeight));

            // Half a pixel is not worth going to the other side for.
            Right = Right ? right <= left + 0.5 : right < left - 0.5;
        }

        _about = rightTaken ? null : about;
        _grown = grown;

        return Right;
    }

    // How much of an outline is under a card, in pixels of line.
    private static double Covered(IReadOnlyList<IReadOnlyList<double>> outline, double from, double to, double height)
    {
        const int Parts = 32;
        var covered = 0.0;

        foreach (var line in outline)
        {
            for (var i = 2; i + 1 < line.Count; i += 2)
            {
                var (dx, dy) = (line[i] - line[i - 2], line[i + 1] - line[i - 1]);
                var under = Enumerable.Range(0, Parts).Count(k =>
                {
                    var part = (k + 0.5) / Parts;
                    var (x, y) = (line[i - 2] + (part * dx), line[i - 1] + (part * dy));

                    return x >= from && x <= to && y >= 0.0 && y <= height;
                });

                covered += Math.Sqrt((dx * dx) + (dy * dy)) * under / Parts;
            }
        }

        return covered;
    }
}
