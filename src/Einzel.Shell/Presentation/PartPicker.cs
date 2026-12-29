using System.Globalization;

using Einzel.Commands;

namespace Einzel.Shell.Presentation;

/// <summary>The part somebody chose a file of, on its way to being an electrode: its unit, its size and where it stands.</summary>
public sealed class PartPicker
{
    // Counts what was asked, so that an answer about a file since given up is not shown for the one chosen after it.
    private int _asked;

    /// <summary>What a part's lengths can be in, as somebody reads them.</summary>
    public static IReadOnlyList<string> Units { get; } =
        [.. ElectrodeCommand.PartUnits.Select(u => u switch { "mm" => "millimeters", "cm" => "centimeters", "m" => "meters", "um" => "micrometers", _ => "inches" })];

    /// <summary>The file, or null where none is chosen.</summary>
    public string? File { get; private set; }

    /// <summary>Whether the file does not say what its lengths are in, so that somebody has to.</summary>
    public bool AsksUnit { get; private set; }

    /// <summary>What was said they are in, as the command spells it; null where the file says, or nobody has.</summary>
    public string? Unit { get; private set; }

    /// <summary>The part, once it can be read.</summary>
    public PartLook? Look { get; private set; }

    /// <summary>What to say of it.</summary>
    public string Says { get; private set; } = "An STL or a STEP file from a CAD program.";

    /// <summary>Whether what is said is why it cannot be used.</summary>
    public bool Refused { get; private set; }

    /// <summary>Takes a file somebody chose.</summary>
    /// <param name="file">The file.</param>
    /// <returns>Whether this is still the file being asked about when it has been read.</returns>
    public Task<bool> OfferAsync(string file)
    {
        (File, AsksUnit, Unit) = (file, false, null);

        return ReadAsync();
    }

    /// <summary>Takes what somebody says its lengths are in.</summary>
    /// <param name="unit">Which of <see cref="Units"/>.</param>
    /// <returns>Whether this is still what is being asked when it has been read.</returns>
    public Task<bool> InAsync(int unit)
    {
        if (File is null || !AsksUnit || unit < 0 || unit >= ElectrodeCommand.PartUnits.Count)
        {
            return Task.FromResult(false);
        }

        Unit = ElectrodeCommand.PartUnits[unit];

        return ReadAsync();
    }

    // Away from the thread that asks: a STEP file is cut into triangles as it is read, which takes seconds for a large one.
    private async Task<bool> ReadAsync()
    {
        var (file, unit, asked) = (File!, Unit, ++_asked);

        (Look, Says, Refused) = (null, $"Reading {Path.GetFileName(file)}...", false);

        var (look, why) = await Task.Run<(PartLook?, string)>(() =>
        {
            try
            {
                return (ElectrodeCommand.LookAtPart(file, unit), string.Empty);
            }
            catch (Exception unread) when (ElectrodeEditor.Unreadable(unread))
            {
                return (null, ElectrodeEditor.Why(unread));
            }
        }).ConfigureAwait(true);

        if (asked != _asked)
        {
            return false;
        }

        if (look is null)
        {
            (Says, Refused) = ($"{char.ToUpperInvariant(why[0])}{why[1..].TrimEnd('.')}.", true);
        }
        else if (look.AsksUnit)
        {
            (AsksUnit, Says) = (true, $"{Path.GetFileName(file)} does not say what its lengths are in. Choose what the program that wrote it was set to.");
        }
        else
        {
            Look = look;
            Says = $"{Path.GetFileName(file)}: "
                + string.Join(" by ", look.LowMm.Zip(look.HighMm, (low, high) => (high - low).ToString("G4", CultureInfo.InvariantCulture))) + " mm.";
        }

        return true;
    }
}
