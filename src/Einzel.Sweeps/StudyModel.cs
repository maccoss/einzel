using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

namespace Einzel.Sweeps;

/// <summary>What every study does with its model before it varies anything.</summary>
internal static class StudyModel
{
    /// <summary>Compiles the model, with a study's values in place of its own.</summary>
    /// <exception cref="EinzelException">The model does not validate.</exception>
    public static CompiledModel Compile(
        ModelDocument document, string? sourceDirectory, IReadOnlyDictionary<string, Quantity>? overrides = null)
    {
        var validation = ModelValidator.Validate(document, overrides, sourceDirectory);

        return validation.IsValid ? validation.Model! : throw new EinzelException(validation.Errors[0]);
    }

    /// <summary>The free parameter a study names.</summary>
    /// <param name="surface">The model's parameters.</param>
    /// <param name="name">The name.</param>
    /// <param name="path">Where the study names it, for the error.</param>
    /// <param name="verb">What the study does with it: optimize, perturb.</param>
    /// <param name="done">The same, of the parameter: varied, perturbed.</param>
    /// <exception cref="EinzelException">There is no such parameter, or it is derived from others.</exception>
    public static ResolvedParameter Free(ParameterSurface surface, string name, string path, string verb, string done)
    {
        if (!surface.Parameters.TryGetValue(name, out var parameter))
        {
            throw new EinzelException(new EinzelError
            {
                Code = ErrorCodes.SchemaInvalid,
                Path = path,
                Constraint = $"'{name}' is not a parameter of this model",
                Suggestion = surface.FreeParameters.Count == 0
                    ? $"the model declares no free parameters to {verb}"
                    : $"free parameters are: {string.Join(", ", surface.FreeParameters.Select(p => p.Name))}",
            });
        }

        // Changing a derived parameter would be changing a consequence, and whatever it is derived
        // from would immediately overwrite it.
        return !parameter.IsDerived ? parameter : throw new EinzelException(new EinzelError
        {
            Code = ErrorCodes.SchemaInvalid,
            Path = path,
            Constraint = $"'{name}' is derived from other parameters and cannot be {done} directly",
            Suggestion = $"{verb} the parameters its expression depends on instead",
        });
    }
}
