using Einzel.Core.Errors;
using Einzel.Core.Model;
using Einzel.Core.Units;

namespace Einzel.Core.Tests.Model;

/// <summary>
/// A value that is not a finite number is refused wherever it arrives, not only as a literal.
/// </summary>
/// <remarks>
/// A literal was always checked. A scalar expression and a derived parameter were not, and the
/// validator's guards are written <c>x &lt;= 0</c>, which a NaN passes because every comparison
/// with NaN is false. So an acceleration potential written as <c>volts * gap / gap</c> with
/// <c>gap</c> zero validated as OK and then hung <c>einzel run</c>. A finite literal can also
/// overflow on its way to SI.
/// </remarks>
public sealed class NonFiniteValueTests
{
    private static readonly Dictionary<string, Quantity> Parameters = new(StringComparer.Ordinal)
    {
        ["volts"] = Quantity.From(4000.0, "V"),
        ["gap"] = Quantity.From(0.0, "mm"),
        ["width"] = Quantity.From(2.0, "mm"),
        ["minusOne"] = Quantity.Number(-1.0),
    };

    [Theory]
    [InlineData("volts * gap / gap")]
    [InlineData("volts * width / gap")]
    [InlineData("volts * sqrt(minusOne)")]
    public void AScalarExpressionThatIsNotFiniteIsRefusedAtItsPath(string expression)
    {
        var value = new QuantityValue(0.0, "V") { Expression = expression };

        var failure = Assert.Throws<EinzelException>(
            () => value.ToQuantity("/source/accelerationPotential", Dimension.ElectricPotential, Parameters));

        Assert.Equal(ErrorCodes.ValueOutOfBounds, failure.Error.Code);
        Assert.Equal("/source/accelerationPotential", failure.Error.Path);
    }

    [Fact]
    public void AFiniteExpressionIsUnchanged()
    {
        var value = new QuantityValue(0.0, "V") { Expression = "volts * width / width" };

        Assert.Equal(4000.0, value.ToQuantity("/x", Dimension.ElectricPotential, Parameters).SiValue);
    }

    [Fact]
    public void ALiteralThatOverflowsInSiIsRefused()
    {
        var failure = Assert.Throws<EinzelException>(
            () => new QuantityValue(1e306, "kV").ToQuantity("/x", Dimension.ElectricPotential));

        Assert.Equal(ErrorCodes.ValueOutOfBounds, failure.Error.Code);

        // The control: the largest double in volts is finite and passes.
        Assert.Equal(double.MaxValue, new QuantityValue(double.MaxValue, "V").ToQuantity("/x", Dimension.ElectricPotential).SiValue);
    }

    [Fact]
    public void AVectorThatOverflowsInSiIsRefused()
    {
        // The overflowing component is the second, so the error must name that index and the
        // magnitude written there - not the unit's conversion factor.
        var failure = Assert.Throws<EinzelException>(
            () => new VectorValue([1.0, 1e306, 0.0], "km").ToVec3("/p", Dimension.LengthDimension));

        Assert.Equal("/p/value/1", failure.Error.Path);
        Assert.Equal(1e306, failure.Error.Observed!.Value);
        Assert.Equal("km", failure.Error.Observed.Unit);
    }

    [Theory]
    [InlineData("gap / gap", "1")]
    [InlineData("width / gap", "1")]
    [InlineData("sqrt(minusOne)", "1")]
    public void ADerivedParameterThatIsNotFiniteIsRefusedAtItsName(string expression, string unit)
    {
        var declared = new Dictionary<string, ParameterDocument>(StringComparer.Ordinal)
        {
            ["gap"] = new() { Value = 0.0, Unit = "mm" },
            ["width"] = new() { Value = 2.0, Unit = "mm" },
            ["minusOne"] = new() { Value = -1.0, Unit = "1" },
            ["ratio"] = new() { Expression = expression, Unit = unit },
        };
        var errors = new List<EinzelError>();

        Assert.Null(ParameterSurface.Resolve(declared, null, errors));

        var error = Assert.Single(errors);
        Assert.Equal(ErrorCodes.ValueOutOfBounds, error.Code);
        Assert.Equal("/parameters/ratio", error.Path);
    }

    [Fact]
    public void AnOverrideThatIsNotFiniteIsRefused()
    {
        // A sweep or a sequence phase hands a free parameter a value through the override;
        // with no bound declared, the bounds test passed a NaN through.
        var declared = new Dictionary<string, ParameterDocument>(StringComparer.Ordinal)
        {
            ["width"] = new() { Value = 2.0, Unit = "mm" },
        };
        var errors = new List<EinzelError>();
        var overrides = new Dictionary<string, Quantity>(StringComparer.Ordinal)
        {
            ["width"] = Quantity.From(double.NaN, "mm"),
        };

        Assert.Null(ParameterSurface.Resolve(declared, overrides, errors));
        Assert.Equal("/parameters/width", Assert.Single(errors).Path);
    }
}
