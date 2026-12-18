using Urbe.Core.Calculus;

namespace Urbe.Core.Tests;

/// <summary>P24: "20% de 150" is how a note asks for a percentage of a quantity.</summary>
public sealed class MathPercentOfTests
{
    [Theory]
    [InlineData("20% de 150", "30")]
    [InlineData("20% de 150 + 10", "40")]
    [InlineData("(20% de 80)", "16")]
    public void PercentOf(string line, string expected)
    {
        var r = Calculator.Evaluate(line);
        Assert.True(r.Ok, line + " → " + r.Error);
        Assert.Equal(expected, r.Result);
    }

    [Fact]
    public void ADerivativeKeepsItsOwnDe()
    {
        var r = Calculator.Evaluate("derivada de x^2");
        Assert.True(r.Ok, r.Error);
        Assert.Equal("2x", r.Result);
    }
}
