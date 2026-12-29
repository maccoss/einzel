using System.Text.Json;
using System.Text.Json.Serialization;

using Einzel.Core.Errors;
using Einzel.Core.Units;

namespace Einzel.Core.Model;

/// <summary>
/// A share of something else in the model, as a number or worked out from the parameters: <c>0.01</c>, or
/// <c>{"expression": "energySpread"}</c>.
/// </summary>
/// <param name="Value">The number.</param>
/// <remarks>
/// A share has no unit to leave out, so it is a bare number where every other magnitude is a <see cref="QuantityValue"/>. It was
/// only that until schema 0.37, and so could be neither tied to a parameter nor varied by a study.
/// </remarks>
[JsonConverter(typeof(RatioValueConverter))]
public readonly record struct RatioValue(double Value)
{
    /// <summary>An arithmetic expression over the model's parameters, evaluated in place of <see cref="Value"/>.</summary>
    public string? Expression { get; init; }

    /// <summary>A number is a share as it stands.</summary>
    /// <param name="value">The number.</param>
    public static implicit operator RatioValue(double value) => new(value);

    /// <summary>The number, worked out from the parameters where it is a formula.</summary>
    /// <param name="path">JSON Pointer to this value, for the error object.</param>
    /// <param name="parameters">Resolved parameters the expression may name.</param>
    /// <returns>The number.</returns>
    /// <exception cref="EinzelException">The expression is malformed, has a dimension or is not finite.</exception>
    public double Resolve(string path, IReadOnlyDictionary<string, Quantity> parameters) => Expression is null
        ? Value
        : new QuantityValue(0.0, "1") { Expression = Expression }.ToQuantity(path, Dimension.Dimensionless, parameters).SiValue;
}

/// <summary>Reads and writes a <see cref="RatioValue"/>.</summary>
public sealed class RatioValueConverter : JsonConverter<RatioValue>
{
    /// <summary>What a share may be written as, which every refusal of one ends with.</summary>
    public const string Forms = "a share is a number, such as 0.01, or {\"expression\": \"...\"} over the parameters";

    /// <inheritdoc/>
    public override RatioValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            return new RatioValue(reader.GetDouble());
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            string? expression = null;

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();

                expression = name == "expression" && reader.TokenType == JsonTokenType.String
                    ? reader.GetString()
                    : throw new JsonException($"'{name}' does not belong here: {Forms}");
            }

            if (expression is not null)
            {
                return new RatioValue(0.0) { Expression = expression };
            }
        }

        throw new JsonException(Forms);
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, RatioValue value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (value.Expression is null)
        {
            writer.WriteNumberValue(value.Value);
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("expression", value.Expression);
        writer.WriteEndObject();
    }
}
