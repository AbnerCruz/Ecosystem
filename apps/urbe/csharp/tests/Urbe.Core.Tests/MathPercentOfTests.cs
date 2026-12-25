using Urbe.Core.Calculus;

namespace Urbe.Core.Tests;

/// <summary>P24: "20% de 150" is how a note asks for a percentage of a quantity.</summary>
public sealed class MathPercentOfTests
{
    [Theory]
    [InlineData("20% de 150", "30")]
    [InlineData("20 por cento de 150", "30")]
    [InlineData("20 por cento", "0,2")]
    [InlineData("20 Por Cento de 80", "16")]
    [InlineData("20 POR  CENTO de 150", "30")]
    [InlineData("12,5 por cento de 80", "10")]
    [InlineData("20% de 150 + 10% de 50", "35")]
    [InlineData("10%   de (20% de 150)", "3")]
    [InlineData("20% de 150 + 10", "40")]
    [InlineData("(20% de 80)", "16")]
    public void PercentOf(string line, string expected)
    {
        var r = Calculator.Evaluate(line);
        Assert.True(r.Ok, line + " → " + r.Error);
        Assert.Equal(expected, r.Result);
    }

    [Theory]
    [InlineData("20% + 5 de 150")]
    [InlineData("20% - 2 de 10")]
    [InlineData("media(20%; 5 de 150)")]
    [InlineData("20%^2 de 150")]
    [InlineData("20 por cento + 5 de 150")]
    public void APreviousPercentDoesNotTurnAnUnrelatedDeIntoMultiplication(string line)
    {
        Assert.Throws<MathError>(() => MathParser.Parse(line));
    }

    [Fact]
    public void ADerivativeKeepsItsOwnDe()
    {
        var r = Calculator.Evaluate("derivada de x^2");
        Assert.True(r.Ok, r.Error);
        Assert.Equal("2x", r.Result);
    }
}
