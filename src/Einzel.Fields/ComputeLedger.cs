using System.Collections.Concurrent;

namespace Einzel.Fields;

/// <summary>What a run's fields were computed on, for its manifest (PRJ-3).</summary>
/// <remarks>
/// <para>
/// <b>Collected per flow of work, as <see cref="PhaseClock"/> collects times.</b> Which device a
/// solve ran on is decided inside the solver, solve by solve: by the mesh's size, by whether
/// another solve has the card, by whether the card has just failed. A setting read when the
/// manifest is written would say what was allowed and not what happened.
/// </para>
/// <para>
/// <b>Asking with no ledger open is an error</b> and not "scalar". A new place that writes a
/// manifest would otherwise record the processor for a run made on a card, and nothing would show it.
/// </para>
/// </remarks>
public static class ComputeLedger
{
    /// <summary>What a run is recorded as where the processor did all of it.</summary>
    public const string Processor = "scalar";

    private static readonly AsyncLocal<ConcurrentDictionary<string, byte>?> Ambient = new();

    /// <summary>
    /// The path taken by the solves since the ledger was opened: <see cref="Processor"/>, or that and
    /// the card that relaxed the finest level of any of them.
    /// </summary>
    /// <exception cref="InvalidOperationException">No ledger is open.</exception>
    public static string Path
    {
        get
        {
            var devices = Ambient.Value
                ?? throw new InvalidOperationException("no compute ledger is open, so what the fields were computed on is not known");

            return devices.IsEmpty
                ? Processor
                : $"{Processor}; finest level of volume solves on {string.Join(", ", devices.Keys.Order(StringComparer.Ordinal))}";
        }
    }

    /// <summary>Collects in the calling flow, and in work it starts, until disposed.</summary>
    /// <returns>What stops collecting, and restores any ledger open before.</returns>
    public static IDisposable Open()
    {
        var before = Ambient.Value;

        Ambient.Value = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

        return new Restore(before);
    }

    /// <summary>Records that a solve ran on a device.</summary>
    /// <param name="device">The device's name.</param>
    internal static void Note(string device) => Ambient.Value?.TryAdd(device, 0);

    private sealed class Restore(ConcurrentDictionary<string, byte>? before) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => Ambient.Value = before;
    }
}
