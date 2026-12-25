using System.Globalization;

using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using ILGPU.Runtime.Cuda;
using ILGPU.Runtime.OpenCL;

namespace Einzel.Compute;

/// <summary>One graphics device this machine has, and whether a solve could run on it.</summary>
/// <param name="Name">What its driver calls it.</param>
/// <param name="Through">The driver interface it was found through: CUDA or OpenCL.</param>
/// <param name="MemoryBytes">The memory it reports.</param>
/// <param name="Refusal">Why a solve cannot run on it, or null where it can.</param>
public sealed record GraphicsDevice(string Name, string Through, long MemoryBytes, string? Refusal);

/// <summary>
/// The graphics card a process solves on: found when first asked for, opened once, and used by
/// one solve at a time.
/// </summary>
/// <remarks>
/// <para>
/// <b>Looked for when the program runs, never when it is installed.</b> Cards are changed,
/// drivers updated, and an installed directory copied between machines; a remote session may see
/// no card where the console does.
/// </para>
/// <para>
/// <b>The library's own preference is not used.</b> Asked for its best device, ILGPU 1.5.3 gave
/// the integrated graphics of a machine that also had an NVIDIA card, and those do no double
/// precision. The order here is NVIDIA cards through CUDA, the one with most memory first, and
/// then any other card through OpenCL that has double precision and memory of its own. Graphics
/// that share the processor's memory have nothing to offer a loop limited by that memory.
/// </para>
/// </remarks>
public sealed class GraphicsCard
{
    private static readonly Lazy<Search> Found = new(Look);

    private readonly Context _context;
    private int _taken;

    private GraphicsCard(Context context, Accelerator accelerator, string name)
    {
        _context = context;
        Accelerator = accelerator;
        Name = name;
    }

    /// <summary>The card's name, as its driver gives it.</summary>
    public string Name { get; }

    /// <summary>Every graphics device found, those that cannot be used among them.</summary>
    public static IReadOnlyList<GraphicsDevice> Devices => Found.Value.Devices;

    /// <summary>The card solves run on, or null where there is none to use.</summary>
    public static GraphicsCard? Preferred => Found.Value.Card;

    /// <summary>Why solves have stopped being sent to this card, or null while they are sent.</summary>
    /// <remarks>
    /// Set once and kept: a card that gave a wrong answer or lost its driver is not asked again by
    /// the same process.
    /// </remarks>
    public string? Refusal { get; private set; }

    /// <summary>Stops sending solves to this card.</summary>
    /// <param name="reason">Why, as a user would read it.</param>
    public void Refuse(string reason) => Refusal ??= reason;

    internal Accelerator Accelerator { get; }

    /// <summary>The kernels, compiled when first asked for and by whoever has the card.</summary>
    internal FinestLevel.Kernels Kernels => field ??= new FinestLevel.Kernels(Accelerator);

    /// <summary>Fails the work asked for after this much of it, for driving the way back.</summary>
    internal int? FailAfterForTest { get; set; }

    /// <summary>Fails when a solve takes the card, as a driver that reset since the last one does.</summary>
    internal bool FailTakingForTest { get; set; }

    /// <summary>Fails when asked how much memory is free.</summary>
    internal bool FailMemoryForTest { get; set; }

    /// <summary>Rounds as a device that contracts a product and a sum into one would.</summary>
    internal bool DisturbForTest { get; set; }

    /// <summary>The card's kernels run on the processor, for checking them where there is no card.</summary>
    /// <returns>A stand-in for a card. It is far slower than the solver's own loops.</returns>
    internal static GraphicsCard StandIn()
    {
        // Two threads, the fewest it takes: the library's usual stand-in imitates a card's groups
        // with sixteen that wait for each other at every launch, and nothing here is about groups.
        var context = Context.Create(builder => builder.CPU(new CPUDevice(2, 1, 1)));

        return new GraphicsCard(context, context.GetCPUDevice(0).CreateCPUAccelerator(context), "stand-in");
    }

    /// <summary>
    /// Takes the card for one solve, unless another has it.
    /// </summary>
    /// <returns>What gives it back when disposed, or null where the card is taken.</returns>
    /// <remarks>
    /// A solve that finds the card taken runs on the processor rather than waiting: the answers
    /// are the same, and two solves sharing a card take turns with its memory as well as its time.
    /// </remarks>
    /// <exception cref="GraphicsCardException">The card failed. It is not left taken.</exception>
    public IDisposable? TryTake()
    {
        if (Interlocked.CompareExchange(ref _taken, 1, 0) != 0)
        {
            return null;
        }

        try
        {
            // A thread that did not open the card has to say it is using it.
            Ask("being taken for a solve", FailTakingForTest, () =>
            {
                Accelerator.Bind();

                return true;
            });
        }
        catch (GraphicsCardException)
        {
            Volatile.Write(ref _taken, 0);
            throw;
        }

        return new Taken(this);
    }

    /// <summary>Memory a solve may take from the card now, in bytes.</summary>
    /// <remarks>
    /// <b>Asked, because the driver does not refuse.</b> On Windows a 16 GB card was asked for
    /// 32 GB and gave it, by moving memory to and from the computer's own as it is used - an
    /// answer that arrives, slower than the processor's. A tenth is left for the display. OpenCL has no way
    /// to ask, so half of such a card is offered.
    /// </remarks>
    /// <exception cref="GraphicsCardException">The card failed.</exception>
    public long AvailableBytes => Ask("saying how much memory it has free", FailMemoryForTest, () => Accelerator switch
    {
        CudaAccelerator cuda => (long)(0.9 * cuda.GetFreeMemory()),
        CPUAccelerator => long.MaxValue,
        _ => Accelerator.MemorySize / 2,
    });

    /// <summary>
    /// Asks the driver for something outside a solve, where it can fail as it can within one: it
    /// may have been reset, or updated, since the card was last used.
    /// </summary>
    private static T Ask<T>(string doing, bool fail, Func<T> question)
    {
        try
        {
            return fail ? throw new InvalidOperationException("told to fail") : question();
        }
#pragma warning disable CA1031 // Whatever the driver throws, the caller has a processor to fall back on.
        catch (Exception problem)
#pragma warning restore CA1031
        {
            throw new GraphicsCardException(doing, problem);
        }
    }

    private static Search Look()
    {
        var devices = new List<GraphicsDevice>();

        // A machine with no driver, a driver older than the library knows, a container with half
        // a driver in it: all of them are a machine with no card to use, and none is a reason
        // for a solve to fail.
        try
        {
            var context = Context.Create(builder => builder.Cuda().OpenCL());
            GraphicsCard? card = null;

            // Refused for what they are first, so the list says that of a device whether or not a
            // better one was found.
            var candidates = context.Devices
                .Select(device => (Device: device, Refusal: Unfit(device)))
                .OrderBy(candidate => candidate.Device.AcceleratorType == AcceleratorType.Cuda ? 0 : 1)
                .ThenByDescending(candidate => candidate.Device.MemorySize);

            foreach (var (device, unfit) in candidates)
            {
                var refusal = unfit ?? (card is null ? null : "another card is used");

                if (refusal is null)
                {
                    card = Open(context, device, out refusal);
                }

                devices.Add(new GraphicsDevice(
                    device.Name,
                    device.AcceleratorType == AcceleratorType.Cuda ? "CUDA" : "OpenCL",
                    device.MemorySize,
                    refusal));
            }

            if (card is null)
            {
                context.Dispose();
            }

            return new Search(devices, card);
        }
#pragma warning disable CA1031 // Whatever a driver throws, the processor can still solve.
        catch (Exception problem)
#pragma warning restore CA1031
        {
            devices.Add(new GraphicsDevice("graphics drivers", "none", 0, OneLine(problem)));

            return new Search(devices, null);
        }
    }

    private static GraphicsCard? Open(Context context, Device device, out string? refusal)
    {
        try
        {
            refusal = null;

            return new GraphicsCard(context, device.CreateAccelerator(context), device.Name);
        }
#pragma warning disable CA1031 // As above: a card that will not open is a card not used.
        catch (Exception problem)
#pragma warning restore CA1031
        {
            refusal = OneLine(problem);

            return null;
        }
    }

    /// <summary>What makes a device no use to a solve, whatever else the machine has.</summary>
    private static string? Unfit(Device device) => device switch
    {
        CudaDevice => null,
        CLDevice cl when !cl.Capabilities.Float64 => "it has no double precision",

        // CL_DEVICE_HOST_UNIFIED_MEMORY, which the library has no name for.
        CLDevice cl when cl.GetDeviceInfo((CLDeviceInfoType)0x1035, out int unified) == CLError.CL_SUCCESS
            && unified != 0 => "it shares the processor's memory",
        CLDevice => null,
        _ => "it is not a graphics card",
    };

    private static string OneLine(Exception problem) => string.Create(
        CultureInfo.InvariantCulture,
        $"{problem.GetType().Name}: {problem.Message.ReplaceLineEndings(" ")}");

    private sealed record Search(IReadOnlyList<GraphicsDevice> Devices, GraphicsCard? Card);

    private sealed class Taken(GraphicsCard card) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref card._taken, 0);
    }
}
