using Einzel.Commands;
using Einzel.Core.Errors;

namespace Einzel.Cli.Tests;

/// <summary>
/// A refusal about a file on disk is <c>IO_REFUSED</c>, not <c>SCHEMA_INVALID</c>.
/// </summary>
/// <remarks>
/// <c>einzel new</c> onto a file that exists, <c>ext register</c> over an extension that is there,
/// and a destination that cannot be written were all reported as a schema error, which sends a
/// reader to the document when what is in the way is a file. The exit code is unchanged: these
/// are still validation failures, exit 1.
/// </remarks>
public sealed class IoRefusedTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "einzel-io-refused-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void NewOntoAnExistingModelIsAnIoRefusal()
    {
        Assert.Equal(0, Run("init", _root).Exit);

        var model = Path.Combine(_root, "models", "a.json");
        Assert.Equal(0, Run("new", model, "--from-example", "free-flight").Exit);

        var (exit, stdout, _) = Run("new", model, "--from-example", "free-flight", "--json");

        Assert.Equal(1, exit);
        Assert.Contains("\"IO_REFUSED\"", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("SCHEMA_INVALID", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void RegisteringOverAnExtensionIsAnIoRefusal()
    {
        Assert.Equal(0, Run("init", _root).Exit);
        Assert.Equal(0, Run("ext", "register", "probe", "--project", _root).Exit);

        var (exit, stdout, _) = Run("ext", "register", "probe", "--project", _root, "--json");

        Assert.Equal(1, exit);
        Assert.Contains("\"IO_REFUSED\"", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void ADestinationThatCannotBeWrittenIsAnIoRefusal()
    {
        Directory.CreateDirectory(_root);
        var notAFolder = Path.Combine(_root, "file");
        File.WriteAllText(notAFolder, "in the way");

        var refusal = Assert.Throws<EinzelException>(
            () => ArtifactFiles.Write("out", Path.Combine(notAFolder, "x.png"), [1]));

        Assert.Equal(ErrorCodes.IoRefused, refusal.Error.Code);
        Assert.Equal(1, (int)Program.ExitFor(refusal.Error));
    }

    private static (int Exit, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var previousOut = Console.Out;
        var previousError = Console.Error;

        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            return (Program.Main(args), stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }
    }
}
