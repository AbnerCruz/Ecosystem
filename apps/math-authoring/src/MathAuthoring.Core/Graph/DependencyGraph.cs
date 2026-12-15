namespace MathAuthoring.Core;

/// <summary>
/// Plano derivado das relações tipadas. Não é um segundo documento: o valor de cada nó
/// sai das ligações e dos inputs. Alterar um input recalcula só o fecho dos dependentes.
/// </summary>
public sealed class DependencyGraph
{
    private readonly Dictionary<string, GraphBinding> _byId;
    private readonly Dictionary<string, HashSet<string>> _dependencies;
    private readonly Dictionary<string, HashSet<string>> _dependents;
    private readonly HashSet<string> _cyclic;

    private DependencyGraph(
        Dictionary<string, GraphBinding> byId,
        Dictionary<string, HashSet<string>> dependencies,
        Dictionary<string, HashSet<string>> dependents,
        HashSet<string> cyclic,
        IReadOnlyList<string> order)
    {
        _byId = byId;
        _dependencies = dependencies;
        _dependents = dependents;
        _cyclic = cyclic;
        Order = order;
    }

    public IReadOnlyList<string> Order { get; }
    public IReadOnlySet<string> Cyclic => _cyclic;

    public static DependencyGraph Compile(IReadOnlyList<GraphBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var byId = new Dictionary<string, GraphBinding>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            ArgumentNullException.ThrowIfNull(binding);
            if (string.IsNullOrWhiteSpace(binding.Id) || !byId.TryAdd(binding.Id, binding))
                duplicates.Add(binding.Id);
        }

        var dependencies = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var binding in byId.Values)
        {
            var edges = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reference in References(binding))
                if (byId.ContainsKey(reference))
                    edges.Add(reference);
            dependencies[binding.Id] = edges;
        }

        var cyclic = FindCycles(dependencies);
        var dependents = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var id in byId.Keys)
            dependents[id] = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, edges) in dependencies)
            foreach (var edge in edges)
                if (!string.Equals(edge, id, StringComparison.Ordinal))
                    dependents[edge].Add(id);

        var order = Topological(byId.Keys, dependencies, cyclic);
        var graph = new DependencyGraph(byId, dependencies, dependents, cyclic, order);
        graph._duplicates = duplicates;
        return graph;
    }

    private HashSet<string> _duplicates = new(StringComparer.Ordinal);

    public Evaluation Evaluate() => Evaluate(null, null, null);

    public Evaluation Update(Evaluation previous, string inputId, double value)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputId);
        if (!_byId.TryGetValue(inputId, out var binding) || binding is not InputBinding)
            throw new ArgumentException("Só um input pode ser atualizado.", nameof(inputId));
        if (!double.IsFinite(value))
            throw new ArgumentException("O valor do input precisa ser finito.", nameof(value));
        return Evaluate(previous, inputId, value);
    }

    private Evaluation Evaluate(Evaluation? previous, string? changedId, double? changedValue)
    {
        var dirty = new HashSet<string>(StringComparer.Ordinal);
        if (changedId is null)
            dirty.UnionWith(_byId.Keys);
        else
        {
            var stack = new Stack<string>();
            stack.Push(changedId);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (!dirty.Add(id)) continue;
                foreach (var dependent in _dependents[id]) stack.Push(dependent);
            }
        }

        var scalars = new Dictionary<string, double>(StringComparer.Ordinal);
        var points = new Dictionary<string, PointValue>(StringComparer.Ordinal);
        if (previous is not null)
        {
            foreach (var (id, node) in previous.Nodes)
            {
                if (dirty.Contains(id)) continue;
                if (node.Value is ScalarValue scalar) scalars[id] = scalar.Value;
                else if (node.Value is PointValue point) points[id] = point;
            }
        }

        var nodes = new Dictionary<string, NodeResult>(StringComparer.Ordinal);
        if (previous is not null)
            foreach (var (id, node) in previous.Nodes)
                if (!dirty.Contains(id)) nodes[id] = node;

        void Put(string id, NodeValue? value, GraphDiagnostic? diagnostic)
        {
            nodes[id] = new NodeResult(id, value, diagnostic);
            if (value is ScalarValue scalar) scalars[id] = scalar.Value;
            else if (value is PointValue point) points[id] = point;
        }

        void EvaluateOne(string id)
        {
            if (!dirty.Contains(id) || nodes.ContainsKey(id)) return;
            if (_duplicates.Contains(id))
            {
                Put(id, null, new GraphDiagnostic(GraphDiagnostic.Duplicate, "Id de ligação repetido.", id));
                return;
            }
            if (_cyclic.Contains(id) || _dependencies[id].Contains(id))
            {
                Put(id, null, new GraphDiagnostic(GraphDiagnostic.Cycle, "Ciclo de dependências.", id));
                return;
            }
            if (_dependencies[id].Any(dep => !nodes.TryGetValue(dep, out var prior) || !prior.Ok))
            {
                Put(id, null, new GraphDiagnostic(GraphDiagnostic.Unavailable, "Dependência sem valor.", id));
                return;
            }
            EvaluateBinding(_byId[id], scalars, points, changedId, changedValue, Put);
        }

        foreach (var id in Order) EvaluateOne(id);
        foreach (var id in _cyclic) EvaluateOne(id);
        foreach (var id in _byId.Keys) EvaluateOne(id);

        return new Evaluation(nodes, dirty);
    }

    private void EvaluateBinding(
        GraphBinding binding,
        Dictionary<string, double> scalars,
        Dictionary<string, PointValue> points,
        string? changedId,
        double? changedValue,
        Action<string, NodeValue?, GraphDiagnostic?> put)
    {
        switch (binding)
        {
            case InputBinding input:
                var value = changedId == input.Id ? changedValue!.Value : input.Value;
                put(input.Id, new ScalarValue(value), null);
                return;
            case FunctionBinding function:
                put(function.Id, new FunctionValue(function.Parameter), null);
                return;
            case ExpressionBinding expression:
                var (scalar, problem) = Eval(expression.Expression, scalars, expression.Id);
                put(expression.Id, scalar is null ? null : new ScalarValue(scalar.Value), problem);
                return;
            case ApplyBinding apply:
                if (_byId[apply.FunctionId] is not FunctionBinding functionBinding)
                {
                    put(apply.Id, null, new GraphDiagnostic(GraphDiagnostic.TypeMismatch, "A aplicação exige uma função.", apply.Id));
                    return;
                }
                var (argument, argumentProblem) = Eval(apply.Argument, scalars, apply.Id);
                if (argument is null)
                {
                    put(apply.Id, null, argumentProblem);
                    return;
                }
                var locals = new Dictionary<string, double>(scalars, StringComparer.Ordinal)
                {
                    [functionBinding.Parameter] = argument.Value
                };
                var (applied, appliedProblem) = Eval(functionBinding.Body, locals, apply.Id);
                put(apply.Id, applied is null ? null : new ScalarValue(applied.Value), appliedProblem);
                return;
            case PointBinding point:
                var (x, xProblem) = Eval(point.X, scalars, point.Id);
                var (y, yProblem) = Eval(point.Y, scalars, point.Id);
                if (x is null || y is null)
                {
                    put(point.Id, null, xProblem ?? yProblem);
                    return;
                }
                put(point.Id, new PointValue(x.Value, y.Value), null);
                return;
            case LineBinding line:
                if (!points.TryGetValue(line.StartId, out var lineStart) || !points.TryGetValue(line.EndId, out var lineEnd))
                {
                    put(line.Id, null, new GraphDiagnostic(GraphDiagnostic.TypeMismatch, "A reta exige dois pontos.", line.Id));
                    return;
                }
                if (lineEnd.X - lineStart.X == 0d)
                {
                    put(line.Id, null, new GraphDiagnostic(GraphDiagnostic.DomainInvalid, "Pontos sem direção horizontal: domínio inválido.", line.Id));
                    return;
                }
                var lineValue = LineOf(lineStart, lineEnd);
                if (!double.IsFinite(lineValue.Slope) || !double.IsFinite(lineValue.Intercept))
                {
                    put(line.Id, null, new GraphDiagnostic(GraphDiagnostic.DomainInvalid, "Reta fora do domínio.", line.Id));
                    return;
                }
                put(line.Id, lineValue, null);
                return;
            case SegmentBinding segment:
                if (!points.TryGetValue(segment.StartId, out var start) || !points.TryGetValue(segment.EndId, out var end))
                {
                    put(segment.Id, null, new GraphDiagnostic(GraphDiagnostic.Unavailable, "Dependência sem valor.", segment.Id));
                    return;
                }
                var dx = end.X - start.X;
                var dy = end.Y - start.Y;
                put(segment.Id, new SegmentValue(Math.Sqrt(dx * dx + dy * dy)), null);
                return;
        }
    }

    private static LineValue LineOf(PointValue start, PointValue end)
    {
        var run = end.X - start.X;
        var slope = (end.Y - start.Y) / run;
        var intercept = start.Y - slope * start.X;
        return new LineValue(slope, intercept);
    }

    private static (double? Value, GraphDiagnostic? Problem) Eval(
        MathExpression expression, Dictionary<string, double> scalars, string subject)
    {
        switch (expression)
        {
            case ConstantExpression constant:
                if (!double.IsFinite(constant.Value))
                    return (null, new GraphDiagnostic(GraphDiagnostic.DomainInvalid, "Constante não finita.", subject));
                return (constant.Value, null);
            case VariableReferenceExpression variable:
                if (!scalars.TryGetValue(variable.VariableId, out var known))
                    return (null, new GraphDiagnostic(GraphDiagnostic.Missing, "Referência desconhecida.", subject));
                return (known, null);
            case BinaryExpression binary:
                var (left, leftProblem) = Eval(binary.Left, scalars, subject);
                var (right, rightProblem) = Eval(binary.Right, scalars, subject);
                if (left is null || right is null) return (null, leftProblem ?? rightProblem);
                if (binary.Operator == BinaryOperator.Divide && right.Value == 0d)
                    return (null, new GraphDiagnostic(GraphDiagnostic.DomainInvalid, "Divisão por zero: domínio inválido.", subject));
                var value = binary.Operator switch
                {
                    BinaryOperator.Add => left.Value + right.Value,
                    BinaryOperator.Subtract => left.Value - right.Value,
                    BinaryOperator.Multiply => left.Value * right.Value,
                    BinaryOperator.Divide => left.Value / right.Value,
                    BinaryOperator.Power => Math.Pow(left.Value, right.Value),
                    _ => double.NaN
                };
                if (!double.IsFinite(value))
                    return (null, new GraphDiagnostic(GraphDiagnostic.DomainInvalid, "Resultado fora do domínio.", subject));
                return (value, null);
            default:
                return (null, new GraphDiagnostic(GraphDiagnostic.TypeMismatch, "Expressão não suportada.", subject));
        }
    }

    private static IEnumerable<string> References(GraphBinding binding)
    {
        switch (binding)
        {
            case ExpressionBinding expression:
                return Free(expression.Expression, null);
            case FunctionBinding function:
                return Free(function.Body, function.Parameter);
            case ApplyBinding apply:
                return Free(apply.Argument, null).Append(apply.FunctionId);
            case PointBinding point:
                return Free(point.X, null).Concat(Free(point.Y, null));
            case LineBinding line:
                return [line.StartId, line.EndId];
            case SegmentBinding segment:
                return [segment.StartId, segment.EndId];
            default:
                return [];
        }
    }

    private static IEnumerable<string> Free(MathExpression expression, string? bound)
    {
        switch (expression)
        {
            case VariableReferenceExpression variable when !string.Equals(variable.VariableId, bound, StringComparison.Ordinal):
                return [variable.VariableId];
            case BinaryExpression binary:
                return Free(binary.Left, bound).Concat(Free(binary.Right, bound));
            default:
                return [];
        }
    }

    private static HashSet<string> FindCycles(Dictionary<string, HashSet<string>> dependencies)
    {
        var color = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();
        var cyclic = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in dependencies.Keys)
            if (!color.ContainsKey(id)) Walk(id);
        return cyclic;

        void Walk(string id)
        {
            color[id] = 1;
            stack.Add(id);
            foreach (var next in dependencies[id])
            {
                if (!color.TryGetValue(next, out var seen)) Walk(next);
                else if (seen == 1)
                {
                    var from = stack.IndexOf(next);
                    for (var i = from; i < stack.Count; i++) cyclic.Add(stack[i]);
                }
            }
            stack.RemoveAt(stack.Count - 1);
            color[id] = 2;
        }
    }

    private static IReadOnlyList<string> Topological(
        IEnumerable<string> ids,
        Dictionary<string, HashSet<string>> dependencies,
        HashSet<string> cyclic)
    {
        var acyclic = ids.Where(id => !cyclic.Contains(id)).ToHashSet(StringComparer.Ordinal);
        var indegree = acyclic.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        foreach (var id in acyclic)
            foreach (var edge in dependencies[id])
                if (acyclic.Contains(edge)) indegree[id]++;
        var ready = new SortedSet<string>(indegree.Where(pair => pair.Value == 0).Select(pair => pair.Key), StringComparer.Ordinal);
        var order = new List<string>();
        while (ready.Count > 0)
        {
            var id = ready.Min!;
            ready.Remove(id);
            order.Add(id);
            foreach (var dependent in acyclic)
            {
                if (!dependencies[dependent].Contains(id)) continue;
                indegree[dependent]--;
                if (indegree[dependent] == 0) ready.Add(dependent);
            }
        }
        return order;
    }
}
