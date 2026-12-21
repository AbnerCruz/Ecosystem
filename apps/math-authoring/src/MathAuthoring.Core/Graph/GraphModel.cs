namespace MathAuthoring.Core;

public abstract record GraphBinding(string Id);

public sealed record InputBinding(string Id, double Value) : GraphBinding(Id);

public sealed record ExpressionBinding(string Id, MathExpression Expression) : GraphBinding(Id);

public sealed record FunctionBinding(string Id, string Parameter, MathExpression Body) : GraphBinding(Id);

public sealed record ApplyBinding(string Id, string FunctionId, MathExpression Argument) : GraphBinding(Id);

public sealed record PointBinding(string Id, MathExpression X, MathExpression Y) : GraphBinding(Id);

public sealed record LineBinding(string Id, string StartId, string EndId) : GraphBinding(Id);

public sealed record SegmentBinding(string Id, string StartId, string EndId) : GraphBinding(Id);

public abstract record NodeValue;

public sealed record ScalarValue(double Value) : NodeValue;

public sealed record PointValue(double X, double Y) : NodeValue;

public sealed record LineValue(double Slope, double Intercept) : NodeValue;

public sealed record SegmentValue(double Length) : NodeValue;

public sealed record FunctionValue(string Parameter) : NodeValue;

public sealed record GraphDiagnostic(string Code, string Message, string SubjectId)
{
    public const string DomainInvalid = "domain.invalid";
    public const string Cycle = "dependency.cycle";
    public const string Missing = "reference.missing";
    public const string Unavailable = "dependency.unavailable";
    public const string Duplicate = "binding.duplicate";
    public const string TypeMismatch = "binding.type";
}

public sealed class NodeResult
{
    public NodeResult(string id, NodeValue? value, GraphDiagnostic? diagnostic)
    {
        Id = id;
        Value = value;
        Diagnostic = diagnostic;
    }

    public string Id { get; }
    public NodeValue? Value { get; }
    public GraphDiagnostic? Diagnostic { get; }
    public bool Ok => Diagnostic is null && Value is not null;
}

public sealed class Evaluation
{
    public Evaluation(IReadOnlyDictionary<string, NodeResult> nodes, IReadOnlySet<string> updated)
    {
        Nodes = nodes;
        Updated = updated;
    }

    public IReadOnlyDictionary<string, NodeResult> Nodes { get; }
    public IReadOnlySet<string> Updated { get; }

    public NodeResult Require(string id) =>
        Nodes.TryGetValue(id, out var node)
            ? node
            : throw new KeyNotFoundException(id);
}
