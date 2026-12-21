using System.Globalization;
using MathAuthoring.Core;

namespace MathAuthoring.Core.Tests;

public sealed class DependencyGraphTests
{
    [Fact]
    public void SecantSlopeMatchesTheAuthoredIdentityAndOnlyDependentsChange()
    {
        var graph = DependencyGraph.Compile(Secant());
        var first = graph.Evaluate();
        Assert.Equal(graph.Order, DependencyGraph.Compile(Secant()).Order);
        AssertBefore(graph.Order, "x0", "A");
        AssertBefore(graph.Order, "f", "f_x0");
        AssertBefore(graph.Order, "f_x0", "A");
        AssertBefore(graph.Order, "dx", "B");
        AssertBefore(graph.Order, "A", "secante");
        AssertBefore(graph.Order, "B", "secante");
        AssertBefore(graph.Order, "f_x0", "slope");
        AssertBefore(graph.Order, "dx", "slope");
        Assert.Equal(1d, Scalar(first, "x0"));
        Assert.Equal(1d, Scalar(first, "f_x0"));
        var a = Point(first, "A");
        Assert.Equal((1d, 1d), (a.X, a.Y));
        var b = Point(first, "B");
        Assert.Equal((3d, 9d), (b.X, b.Y));
        Assert.Equal(4d, Scalar(first, "slope"));
        var line = Line(first, "secante");
        Assert.Equal(4d, line.Slope);
        Assert.Equal(-3d, line.Intercept);
        Assert.Equal(Math.Sqrt(4d + 64d), Segment(first, "trecho").Length);

        var next = graph.Update(first, "dx", 0.01d);
        var slope = Scalar(next, "slope");
        Assert.True(Math.Abs(slope - Line(next, "secante").Slope) < 1e-12);
        Assert.True(Math.Abs(slope - (2d + 0.01d)) < 1e-12);
        Assert.True(Math.Abs(Line(next, "secante").Intercept - (-1d - 0.01d)) < 1e-12);
        Assert.Same(first.Require("x0"), next.Require("x0"));
        Assert.Same(first.Require("f"), next.Require("f"));
        Assert.Same(first.Require("f_x0"), next.Require("f_x0"));
        Assert.Same(first.Require("A"), next.Require("A"));
        Assert.NotSame(first.Require("dx"), next.Require("dx"));
        Assert.NotSame(first.Require("B"), next.Require("B"));
        Assert.NotSame(first.Require("secante"), next.Require("secante"));
        Assert.NotSame(first.Require("slope"), next.Require("slope"));
        Assert.DoesNotContain("A", next.Updated);
        Assert.Contains("slope", next.Updated);
    }

    [Fact]
    public void ZeroStepIsInvalidDomainNotAFakeSlope()
    {
        var graph = DependencyGraph.Compile(Secant());
        var atZero = graph.Update(graph.Evaluate(), "dx", 0d);

        Assert.Equal(GraphDiagnostic.DomainInvalid, atZero.Require("slope").Diagnostic!.Code);
        Assert.Null(atZero.Require("slope").Value);
        Assert.Equal(GraphDiagnostic.DomainInvalid, atZero.Require("secante").Diagnostic!.Code);
        Assert.Null(atZero.Require("secante").Value);
        Assert.Equal(0d, Segment(atZero, "trecho").Length);
        var collapsed = Point(atZero, "B");
        Assert.Equal((1d, 1d), (collapsed.X, collapsed.Y));
        Assert.DoesNotContain(double.NaN, new[] { collapsed.X, collapsed.Y });
    }

    [Fact]
    public void RepeatedEvaluationAndOtherCulturesKeepTheSameBits()
    {
        var cultures = new[]
        {
            CultureInfo.InvariantCulture,
            CultureInfo.GetCultureInfo("en-US"),
            CultureInfo.GetCultureInfo("pt-BR"),
            CultureInfo.GetCultureInfo("fr-FR")
        };
        var slopes = new List<long>();
        var intercepts = new List<long>();
        foreach (var culture in cultures)
        {
            var previous = CultureInfo.CurrentCulture;
            var previousUi = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            try
            {
                var graph = DependencyGraph.Compile(Secant());
                var once = graph.Update(graph.Evaluate(), "dx", 0.01d);
                var twice = graph.Update(graph.Evaluate(), "dx", 0.01d);
                slopes.Add(BitConverter.DoubleToInt64Bits(Scalar(once, "slope")));
                intercepts.Add(BitConverter.DoubleToInt64Bits(Line(once, "secante").Intercept));
                Assert.Equal(slopes[^1], BitConverter.DoubleToInt64Bits(Scalar(twice, "slope")));
                Assert.Equal(once.Require("slope").Diagnostic?.Code, twice.Require("slope").Diagnostic?.Code);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
                CultureInfo.CurrentUICulture = previousUi;
            }
        }

        Assert.Single(slopes.Distinct());
        Assert.Single(intercepts.Distinct());
    }

    private static void AssertBefore(IReadOnlyList<string> order, string earlier, string later) =>
        Assert.True(order.ToList().IndexOf(earlier) < order.ToList().IndexOf(later), earlier + " antes de " + later);

    [Fact]
    public void CyclesStayDiagnosedAndLeaveIndependentNodesAlone()
    {
        var graph = DependencyGraph.Compile(
        [
            new ExpressionBinding("a", new BinaryExpression(BinaryOperator.Add, Var("b"), new ConstantExpression(1))),
            new ExpressionBinding("b", new BinaryExpression(BinaryOperator.Add, Var("a"), new ConstantExpression(1))),
            new InputBinding("k", 3d),
            new ExpressionBinding("m", new BinaryExpression(BinaryOperator.Add, Var("k"), new ConstantExpression(1)))
        ]);

        var evaluation = graph.Evaluate();
        Assert.Equal(GraphDiagnostic.Cycle, evaluation.Require("a").Diagnostic!.Code);
        Assert.Equal(GraphDiagnostic.Cycle, evaluation.Require("b").Diagnostic!.Code);
        Assert.Equal(4d, Scalar(evaluation, "m"));
        Assert.Contains("a", graph.Cyclic);
        Assert.DoesNotContain("k", graph.Cyclic);
        Assert.DoesNotContain("m", graph.Cyclic);

        var next = graph.Update(evaluation, "k", 5d);
        Assert.Equal(6d, Scalar(next, "m"));
        Assert.Same(evaluation.Require("a"), next.Require("a"));
        Assert.Same(evaluation.Require("b"), next.Require("b"));
        Assert.NotSame(evaluation.Require("m"), next.Require("m"));
    }

    private static IReadOnlyList<GraphBinding> Secant()
    {
        var square = new BinaryExpression(BinaryOperator.Power, Var("x"), new ConstantExpression(2));
        var x0PlusDx = new BinaryExpression(BinaryOperator.Add, Var("x0"), Var("dx"));
        return
        [
            new InputBinding("x0", 1d),
            new InputBinding("dx", 2d),
            new FunctionBinding("f", "x", square),
            new ApplyBinding("f_x0", "f", Var("x0")),
            new PointBinding("A", Var("x0"), Var("f_x0")),
            new ApplyBinding("f_x0dx", "f", x0PlusDx),
            new ExpressionBinding("bx", x0PlusDx),
            new PointBinding("B", Var("bx"), Var("f_x0dx")),
            new LineBinding("secante", "A", "B"),
            new SegmentBinding("trecho", "A", "B"),
            new ExpressionBinding("slope", new BinaryExpression(
                BinaryOperator.Divide,
                new BinaryExpression(BinaryOperator.Subtract, Var("f_x0dx"), Var("f_x0")),
                Var("dx")))
        ];
    }

    private static VariableReferenceExpression Var(string id) => new(id);

    private static double Scalar(Evaluation evaluation, string id) =>
        Assert.IsType<ScalarValue>(evaluation.Require(id).Value).Value;

    private static PointValue Point(Evaluation evaluation, string id) =>
        Assert.IsType<PointValue>(evaluation.Require(id).Value);

    private static LineValue Line(Evaluation evaluation, string id) =>
        Assert.IsType<LineValue>(evaluation.Require(id).Value);

    private static SegmentValue Segment(Evaluation evaluation, string id) =>
        Assert.IsType<SegmentValue>(evaluation.Require(id).Value);
}
