using System.Collections;
using System.Globalization;
using System.Reflection;

namespace Lunet.Runtime.Debugging;

/// <summary>
/// Tabela DAP de <c>variablesReference</c> com inspeção reflexiva segura.
/// Descarte estrito em todo resume (<c>continue</c>/<c>next</c>/<c>stepIn</c>/<c>disconnect</c>)
/// para não reter o <see cref="System.Runtime.Loader.AssemblyLoadContext"/> coletável.
/// </summary>
public sealed class DebugVariableStore
{
    private readonly Dictionary<int, object?> _refs = new();
    private int _next = 1;

    public void Clear()
    {
        // Descarta os valores, mas mantém a sequência de IDs monotônica para que
        // variablesReference antigos nunca voltem a resolver após um resume.
        _refs.Clear();
    }

    public int Count => _refs.Count;

    public int Register(object? value)
    {
        if (value is null || IsLeaf(value)) return 0;
        var id = _next++;
        _refs[id] = value;
        return id;
    }

    public IReadOnlyList<DebugVariable> Locals(IReadOnlyList<(string Name, object? Value)> locals)
    {
        var list = new List<DebugVariable>(locals.Count);
        foreach (var (name, value) in locals)
            list.Add(Describe(name, value));
        return list;
    }

    public IReadOnlyList<DebugVariable> Expand(int variablesReference)
    {
        if (!_refs.TryGetValue(variablesReference, out var target) || target is null)
            return [];

        if (target is ITupleBag bag)
            return Locals(bag.Items);

        if (target is string)
            return [];

        if (target is IEnumerable enumerable and not IEnumerable<char>)
        {
            var items = new List<DebugVariable>();
            var i = 0;
            foreach (var item in enumerable)
            {
                items.Add(Describe($"[{i}]", item));
                if (++i >= 32) break;
            }
            return items;
        }

        var members = new List<DebugVariable>();
        var type = target.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly;
        foreach (var field in type.GetFields(flags))
        {
            object? value;
            try { value = field.GetValue(target); }
            catch { value = "<erro>"; }
            members.Add(Describe(field.Name, value));
        }
        foreach (var prop in type.GetProperties(flags))
        {
            if (prop.GetIndexParameters().Length != 0 || prop.GetMethod is null) continue;
            object? value;
            try { value = prop.GetValue(target); }
            catch { value = "<erro>"; }
            members.Add(Describe(prop.Name, value));
        }
        return members;
    }

    public DebugVariable Describe(string name, object? value)
    {
        var reference = Register(value);
        return new DebugVariable(name, Format(value), TypeName(value), reference);
    }

    public static bool IsLeaf(object value) =>
        value is string or decimal or Enum
        || value.GetType().IsPrimitive
        || value.GetType().IsEnum;

    private static string TypeName(object? value) => value?.GetType().Name ?? "null";

    private static string Format(object? value) => value switch
    {
        null => "null",
        string s => $"\"{s}\"",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture) ?? "",
        _ => value.ToString() ?? value.GetType().Name,
    };

    /// <summary>Saco de locais do frame pausado (registrado como um variablesReference de escopo).</summary>
    public sealed class LocalsBag(IReadOnlyList<(string Name, object? Value)> items) : ITupleBag
    {
        public IReadOnlyList<(string Name, object? Value)> Items { get; } = items;
    }

    private interface ITupleBag
    {
        IReadOnlyList<(string Name, object? Value)> Items { get; }
    }
}

public sealed record DebugVariable(string Name, string Value, string Type, int VariablesReference);
