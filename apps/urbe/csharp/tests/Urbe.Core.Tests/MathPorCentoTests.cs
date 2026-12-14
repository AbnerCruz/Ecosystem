using Urbe.Core.Calculus;

namespace Urbe.Core.Tests;

/// <summary>Q6: “20 por cento de 150” is the same question as 20% de 150.</summary>
public sealed class MathPorCentoTests
{
    [Theory]
    [InlineData("20 por cento de 150", "30")]
    [InlineData("20 Por Cento de 80", "16")]
    [InlineData("20 por cento", "0,2")]
    public void PorCento(string line, string expected)
    {
        var r = Calculator.Evaluate(line);
        Assert.True(r.Ok, line + " → " + r.Error);
        Assert.Equal(expected, r.Result);
    }

    [Fact]
    public void ADerivativeIsNotAPercent()
    {
        var r = Calculator.Evaluate("derivada de x^2");
        Assert.True(r.Ok, r.Error);
        Assert.Equal("2x", r.Result);
    }
}
