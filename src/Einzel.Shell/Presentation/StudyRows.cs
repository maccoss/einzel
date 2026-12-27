using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>What the Scan tab is asked to do.</summary>
public enum StudyKind
{
    /// <summary>Read a figure at points over a range.</summary>
    Scan,

    /// <summary>Find the values at which a figure is best.</summary>
    Best,

    /// <summary>Find where a figure crosses a value.</summary>
    Edge,

    /// <summary>Find what the tolerances of building do to a figure.</summary>
    Tolerances,
}

/// <summary>A setting a search varies besides its first, as a row of boxes.</summary>
public sealed class AlsoVaried : INotifyPropertyChanged
{
    private ScanParameter? _parameter;

    /// <summary>What can be chosen in the row.</summary>
    public ObservableCollection<ScanParameter> Offered { get; } = [];

    /// <summary>What it varies. Another one brings its own range.</summary>
    public ScanParameter? Parameter
    {
        get => _parameter;
        set
        {
            // A list being filled again takes its selection away for a moment, which nobody chose. The same setting as
            // the list has it now is another object, and a box shows nothing for one that is not in its list.
            if (value is null || ReferenceEquals(value, _parameter))
            {
                return;
            }

            var another = value.Name != _parameter?.Name;
            _parameter = value;

            if (another)
            {
                From = value.From.ToString("G6", CultureInfo.InvariantCulture);
                To = value.To.ToString("G6", CultureInfo.InvariantCulture);
            }

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    /// <summary>Where its range starts, as typed.</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>Where its range ends, as typed.</summary>
    public string To { get; set; } = string.Empty;

    /// <summary>The unit of the range, or nothing.</summary>
    public string Unit => _parameter?.Unit is { } unit and not "1" ? unit : string.Empty;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>One parameter with the most it may be off by when the instrument is built.</summary>
/// <param name="parameter">The parameter.</param>
public sealed class ToleranceRow(ScanParameter parameter)
{
    /// <summary>The parameter.</summary>
    public ScanParameter Parameter { get; } = parameter;

    /// <summary>What it is now, with its unit.</summary>
    public string Value { get; } =
        Words.WithUnit(parameter.Value.ToString("G6", CultureInfo.InvariantCulture), parameter.Unit);

    /// <summary>The unit of the tolerance, or nothing.</summary>
    public string Unit { get; } = parameter.Unit is "1" ? string.Empty : parameter.Unit;

    /// <summary>The most it is off by, as typed; nothing where it is held exactly.</summary>
    public string HalfWidth { get; set; } = string.Empty;
}
