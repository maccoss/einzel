using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Io;

namespace Einzel.Commands;

/// <summary>Reads a model as every command that computes on one does.</summary>
internal static class ModelFile
{
    /// <summary>Compiles a model's document.</summary>
    /// <param name="absolute">Where the document is, which is where the files it names are found.</param>
    /// <param name="text">Its text, read once by whoever also records its hash (PRJ-3); null to read it here.</param>
    /// <returns>The compiled model.</returns>
    /// <exception cref="EinzelException">The model does not validate, with every error found.</exception>
    public static CompiledModel Compiled(string absolute, string? text = null)
    {
        var validation = ModelValidator.Validate(
            ModelJson.Parse(text ?? File.ReadAllText(absolute)), null, Path.GetDirectoryName(absolute));

        return validation.IsValid ? validation.Model! : throw new EinzelException(validation.Errors);
    }
}
