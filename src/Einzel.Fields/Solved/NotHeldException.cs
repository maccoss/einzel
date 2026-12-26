namespace Einzel.Fields.Solved;

/// <summary>
/// That a picture asked for from held fields alone (<see cref="SolveReuse.Purpose.LookOnly"/>) needs one
/// that is not held and would have to be solved.
/// </summary>
/// <remarks>Not a fault of the model: an answer to whoever asked, who has something else to show meanwhile.</remarks>
public sealed class NotHeldException : Exception
{
    /// <summary>Makes one.</summary>
    public NotHeldException()
        : base("the field is not one this session holds, and would have to be solved")
    {
    }

    /// <summary>Makes one with its own words.</summary>
    /// <param name="message">What to say.</param>
    public NotHeldException(string message)
        : base(message)
    {
    }

    /// <summary>Makes one round another.</summary>
    /// <param name="message">What to say.</param>
    /// <param name="innerException">What it came from.</param>
    public NotHeldException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Whether a failure is this one, on its own or as what stopped work done side by side.</summary>
    /// <param name="failure">The failure.</param>
    /// <returns>True where it is, or where every failure it gathers is.</returns>
    public static bool Is(Exception? failure) => failure switch
    {
        NotHeldException => true,
        AggregateException many => many.InnerExceptions.Count > 0 && many.InnerExceptions.All(Is),
        _ => false,
    };
}
