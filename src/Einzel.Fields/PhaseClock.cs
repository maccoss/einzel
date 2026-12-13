using System.Collections.Concurrent;
using System.Diagnostics;

namespace Einzel.Fields;

/// <summary>
/// Where a flow of work spent its time, by named phase, counted only while somebody asks.
/// </summary>
/// <remarks>
/// <para>
/// A redraw is a mask, a solve or a sum, a continuation, a bundle of flights and a set of
/// drawn surfaces, and which of them a person is waiting on is a measurement, not a guess:
/// the first account of a redraw's cost put it in the solve, and once the solve was answered
/// from held fields most of the wait was still there. This is how that is read: a phase is
/// timed where it is done, and the times are collected per flow, so a harness sees its own
/// redraw and nothing a test beside it is doing.
/// </para>
/// <para>
/// With nobody asking, a phase costs one read of a flow-local and a branch, and it is used
/// only around whole phases, never inside a loop over nodes or steps.
/// </para>
/// </remarks>
public static class PhaseClock
{
    private static readonly AsyncLocal<Reading?> Ambient = new();

    /// <summary>Collects phase times in the calling flow, and in work it starts, until disposed.</summary>
    /// <param name="reading">The times, read after the work.</param>
    /// <returns>What stops collecting, and restores any collection in force before.</returns>
    public static IDisposable Read(out Reading reading)
    {
        var before = Ambient.Value;
        reading = new Reading();
        Ambient.Value = reading;
        return new Restore(before);
    }

    /// <summary>Times a phase until the result is disposed; nothing where nobody is reading.</summary>
    /// <param name="phase">The phase's name.</param>
    /// <returns>What ends the phase.</returns>
    public static Phase Time(string phase)
    {
        var reading = Ambient.Value;

        return reading is null ? default : new Phase(reading, phase, Stopwatch.GetTimestamp());
    }

    /// <summary>The phase times of one flow.</summary>
    public sealed class Reading
    {
        private readonly ConcurrentDictionary<string, (long Ticks, int Count)> _phases = new(StringComparer.Ordinal);

        /// <summary>How long a phase took in all, in milliseconds; zero where it never ran.</summary>
        /// <param name="phase">The phase's name.</param>
        /// <returns>The time.</returns>
        public double Milliseconds(string phase) =>
            _phases.TryGetValue(phase, out var held) ? held.Ticks * 1000.0 / Stopwatch.Frequency : 0.0;

        /// <summary>How many times a phase ran.</summary>
        /// <param name="phase">The phase's name.</param>
        /// <returns>The count.</returns>
        public int Count(string phase) => _phases.TryGetValue(phase, out var held) ? held.Count : 0;

        internal void Add(string phase, long ticks) =>
            _phases.AddOrUpdate(phase, (ticks, 1), (_, held) => (held.Ticks + ticks, held.Count + 1));
    }

    /// <summary>One phase being timed.</summary>
    public readonly struct Phase : IDisposable
    {
        private readonly Reading? _reading;
        private readonly string? _name;
        private readonly long _started;

        internal Phase(Reading reading, string name, long started)
        {
            _reading = reading;
            _name = name;
            _started = started;
        }

        /// <inheritdoc/>
        public void Dispose() => _reading?.Add(_name!, Stopwatch.GetTimestamp() - _started);
    }

    private sealed class Restore(Reading? before) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => Ambient.Value = before;
    }
}
