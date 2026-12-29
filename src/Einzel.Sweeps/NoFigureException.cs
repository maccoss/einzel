namespace Einzel.Sweeps;

/// <summary>An evaluation ran and the figure does not exist for what it found, which the message says.</summary>
/// <remarks>
/// A study's evaluator may return nothing or throw this, and a driver takes the two alike: a point with no figure. This one keeps the reason
/// with the point, since on a stability scan the reason the figure stops existing is the result.
/// </remarks>
public sealed class NoFigureException : InvalidOperationException
{
    /// <summary>What a study says of a point whose figure is missing with no more known about it.</summary>
    public const string Unexplained = "it ran, and this figure does not exist for it";

    /// <summary>Creates one with nothing more known.</summary>
    public NoFigureException()
        : base(Unexplained)
    {
    }

    /// <summary>Creates one.</summary>
    /// <param name="message">Why there is no figure, as a clause a sentence can end with.</param>
    public NoFigureException(string message)
        : base(message)
    {
    }

    /// <summary>Creates one that something else led to.</summary>
    /// <param name="message">Why there is no figure.</param>
    /// <param name="innerException">What led to it.</param>
    public NoFigureException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
