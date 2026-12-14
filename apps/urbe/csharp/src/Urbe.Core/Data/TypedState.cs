using System.Globalization;
using System.Text.Json.Nodes;

namespace Urbe.Core.Data.Typed;

/// <summary>The in-memory state and the rules (integrity, merge, migration). Not thread-safe: the store serialises access.</summary>
internal sealed class TypedState
{
    internal sealed class Ent
    {
        public long Rev;
        public Dictionary<string, JsonNode?> V = new(StringComparer.Ordinal);
        public Dictionary<string, long> FR = new(StringComparer.Ordinal);
        public Ent Clone() => new()
        {
            Rev = Rev,
            V = V.ToDictionary(k => k.Key, k => k.Value?.DeepClone(), StringComparer.Ordinal),
            FR = new Dictionary<string, long>(FR, StringComparer.Ordinal),
        };
    }

    public Dictionary<string, TypeDef> Types = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, Ent>> Ents = new(StringComparer.Ordinal);
    public HashSet<string> OpIds = new(StringComparer.Ordinal);
    public long Seq;

    static DataStoreException Err(DataErrorCode c, string m, IReadOnlyList<FieldConflict>? cf = null) => new(c, m, cf);

    static bool ValidName(string? n) =>
        !string.IsNullOrEmpty(n) && n.Length <= 64 && (char.IsLetter(n[0]) || n[0] == '_') && n.All(c => char.IsLetterOrDigit(c) || c == '_');

    // ---------- value rules ----------
    static JsonNode? Normalize(FieldDef f, object? raw)
    {
        var node = TypedJson.ToNode(raw);
        if (node is null) return null;
        if (node is not JsonValue v) throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}': valor composto não é permitido.");
        switch (f.Kind)
        {
            case FieldKind.Text:
            case FieldKind.Reference:
                if (!v.TryGetValue<string>(out _)) throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}' espera texto.");
                return node;
            case FieldKind.Number:
                if (!v.TryGetValue<double>(out var d) || !double.IsFinite(d)) throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}' espera número finito.");
                return JsonValue.Create(d);
            case FieldKind.Boolean:
                if (!v.TryGetValue<bool>(out _)) throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}' espera verdadeiro/falso.");
                return node;
            case FieldKind.Date:
                if (!v.TryGetValue<string>(out var s) || !DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}' espera data aaaa-mm-dd.");
                return node;
            default: throw Err(DataErrorCode.Invalid, $"Campo derivado '{f.Name}' não é gravável.");
        }
    }

    static bool IsBlank(JsonNode? n) => n is null || (n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 0);

    // ---------- derived expressions: operand (op operand)*, + - * / with the usual precedence ----------
    static List<string> Tokens(string expr)
    {
        var t = new List<string>(); var i = 0;
        while (i < expr.Length)
        {
            var c = expr[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if ("+-*/".Contains(c)) { t.Add(c.ToString()); i++; continue; }
            var j = i;
            while (j < expr.Length && !char.IsWhiteSpace(expr[j]) && !"+-*/".Contains(expr[j])) j++;
            t.Add(expr[i..j]); i = j;
        }
        return t;
    }

    static IEnumerable<string> ExprFields(string expr) =>
        Tokens(expr).Where((x, i) => i % 2 == 0 && !double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out _));

    static void ValidateExpression(TypeDef t, FieldDef f)
    {
        var tk = Tokens(f.Expression ?? "");
        if (tk.Count == 0 || tk.Count % 2 == 0) throw Err(DataErrorCode.Invalid, $"Expressão de '{f.Name}' inválida.");
        for (var i = 0; i < tk.Count; i++)
            if ((i % 2 == 1) != ("+-*/".Contains(tk[i][0]) && tk[i].Length == 1))
                throw Err(DataErrorCode.Invalid, $"Expressão de '{f.Name}' inválida.");
        foreach (var n in ExprFields(f.Expression!))
            if (t.Fields.FirstOrDefault(x => x.Name == n) is not { Kind: FieldKind.Number })
                throw Err(DataErrorCode.Invalid, $"Expressão de '{f.Name}': '{n}' não é um campo numérico.");
    }

    static JsonNode? Eval(string expr, IReadOnlyDictionary<string, JsonNode?> values)
    {
        var tk = Tokens(expr); var nums = new List<double>(); var ops = new List<string>();
        for (var i = 0; i < tk.Count; i++)
        {
            if (i % 2 == 1) { ops.Add(tk[i]); continue; }
            if (double.TryParse(tk[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var lit)) nums.Add(lit);
            else if (values.TryGetValue(tk[i], out var n) && n is JsonValue jv && jv.TryGetValue<double>(out var d)) nums.Add(d);
            else return null; // a missing operand yields no value, never a guess
        }
        for (var i = 0; i < ops.Count;)
        {
            if (ops[i] is "*" or "/")
            {
                if (ops[i] == "/" && nums[i + 1] == 0) return null;
                nums[i] = ops[i] == "*" ? nums[i] * nums[i + 1] : nums[i] / nums[i + 1];
                nums.RemoveAt(i + 1); ops.RemoveAt(i);
            }
            else i++;
        }
        var r = nums[0];
        for (var i = 0; i < ops.Count; i++) r = ops[i] == "+" ? r + nums[i + 1] : r - nums[i + 1];
        return double.IsFinite(r) ? JsonValue.Create(r) : null;
    }

    public EntityView View(string type, string id, Ent e)
    {
        var t = Types[type];
        var vals = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var f in t.Fields.Where(f => f.Kind != FieldKind.Derived)) vals[f.Name] = e.V.GetValueOrDefault(f.Name)?.DeepClone();
        foreach (var f in t.Fields.Where(f => f.Kind == FieldKind.Derived)) vals[f.Name] = Eval(f.Expression!, e.V);
        return new EntityView(type, id, e.Rev, vals, new Dictionary<string, long>(e.FR, StringComparer.Ordinal));
    }

    // ---------- type definition checks ----------
    void ValidateTypeDef(TypeDef t, bool allowSelfRef = true)
    {
        if (!ValidName(t.Name)) throw Err(DataErrorCode.Invalid, $"Nome de tipo inválido: '{t.Name}'.");
        if (t.Fields.Count == 0) throw Err(DataErrorCode.Invalid, "Um tipo precisa de ao menos um campo.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in t.Fields)
        {
            if (!ValidName(f.Name) || f.Name is "id" or "revision") throw Err(DataErrorCode.Invalid, $"Nome de campo inválido: '{f.Name}'.");
            if (!seen.Add(f.Name)) throw Err(DataErrorCode.Invalid, $"Campo repetido: '{f.Name}'.");
            if (f.Kind == FieldKind.Reference)
            {
                if (f.RefType is null || !(Types.ContainsKey(f.RefType) || (allowSelfRef && f.RefType == t.Name)))
                    throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}': tipo referenciado inexistente.");
            }
            else if (f.RefType is not null) throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}': refType só vale para Reference.");
            if (f.Kind == FieldKind.Derived)
            {
                if (f.Required || f.Unique || f.Default is not null) throw Err(DataErrorCode.Invalid, $"Campo derivado '{f.Name}' não admite required/unique/default.");
                ValidateExpression(t, f);
            }
            else if (f.Expression is not null) throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}': expressão só vale para Derived.");
            if (f.Default is not null) Normalize(f, f.Default);
        }
    }

    // ---------- apply ----------
    /// <summary>Applies one op; every mutation pushes its inverse on <paramref name="undo"/>. Returns false for a duplicate opId.</summary>
    public bool Apply(DataOp op, List<Action> undo)
    {
        if (string.IsNullOrEmpty(op.OpId)) throw Err(DataErrorCode.Invalid, "opId obrigatório.");
        if (OpIds.Contains(op.OpId)) return false;
        switch (op.Kind)
        {
            case OpKind.CreateType: CreateType(op, undo); break;
            case OpKind.MigrateType: Migrate(op, undo); break;
            case OpKind.Insert: Insert(op, undo); break;
            case OpKind.Update: Update(op, undo); break;
            case OpKind.Delete: Delete(op, undo); break;
            default: throw Err(DataErrorCode.Invalid, "Operação desconhecida.");
        }
        OpIds.Add(op.OpId);
        undo.Add(() => OpIds.Remove(op.OpId));
        return true;
    }

    void CreateType(DataOp op, List<Action> undo)
    {
        var t = op.TypeDef ?? throw Err(DataErrorCode.Invalid, "CreateType sem definição.");
        if (t.Name != op.Type) throw Err(DataErrorCode.Invalid, "Nome do tipo difere da operação.");
        if (t.Version != 1) throw Err(DataErrorCode.Invalid, "Tipo novo começa na versão 1.");
        if (Types.ContainsKey(t.Name)) throw Err(DataErrorCode.Conflict, $"Tipo '{t.Name}' já existe.");
        ValidateTypeDef(t);
        Types[t.Name] = t; Ents[t.Name] = new(StringComparer.Ordinal);
        undo.Add(() => { Types.Remove(t.Name); Ents.Remove(t.Name); });
    }

    void Migrate(DataOp op, List<Action> undo)
    {
        if (!Types.TryGetValue(op.Type, out var old)) throw Err(DataErrorCode.NotFound, $"Tipo '{op.Type}' não existe.");
        if (op.ExpectedVersion != old.Version)
            throw Err(DataErrorCode.Conflict, $"Esquema de '{op.Type}' mudou (esperado v{op.ExpectedVersion}, atual v{old.Version}).");
        if (op.Steps is not { Count: > 0 }) throw Err(DataErrorCode.Invalid, "Migração sem passos.");
        var fields = old.Fields.ToList();
        var ents = Ents[op.Type];
        var backup = ents.ToDictionary(k => k.Key, k => k.Value.Clone(), StringComparer.Ordinal);
        var work = ents.ToDictionary(k => k.Key, k => k.Value.Clone(), StringComparer.Ordinal);
        foreach (var s in op.Steps)
        {
            switch (s.Kind)
            {
                case MigrationKind.AddField:
                {
                    var f = s.Field ?? throw Err(DataErrorCode.Invalid, "AddField sem campo.");
                    if (fields.Any(x => x.Name == f.Name)) throw Err(DataErrorCode.Invalid, $"Campo '{f.Name}' já existe.");
                    if (f.Required && f.Kind != FieldKind.Derived && f.Default is null && work.Count > 0)
                        throw Err(DataErrorCode.Invalid, $"Campo obrigatório '{f.Name}' precisa de valor padrão para registros existentes.");
                    fields.Add(f);
                    if (f.Kind != FieldKind.Derived)
                    {
                        var dv = f.Default is null ? null : Normalize(f, f.Default);
                        if (f.Unique && dv is not null && work.Count > 1) throw Err(DataErrorCode.Constraint, $"Padrão de '{f.Name}' violaria unicidade.");
                        foreach (var e in work.Values) { e.V[f.Name] = dv?.DeepClone(); e.FR[f.Name] = e.Rev; }
                    }
                    break;
                }
                case MigrationKind.DropField:
                {
                    var f = fields.FirstOrDefault(x => x.Name == s.Name) ?? throw Err(DataErrorCode.NotFound, $"Campo '{s.Name}' não existe.");
                    if (fields.Any(x => x.Kind == FieldKind.Derived && ExprFields(x.Expression!).Contains(f.Name)))
                        throw Err(DataErrorCode.Constraint, $"Campo '{f.Name}' é usado por um campo derivado.");
                    fields.Remove(f);
                    foreach (var e in work.Values) { e.V.Remove(f.Name); e.FR.Remove(f.Name); }
                    break;
                }
                case MigrationKind.RenameField:
                {
                    var f = fields.FirstOrDefault(x => x.Name == s.Name) ?? throw Err(DataErrorCode.NotFound, $"Campo '{s.Name}' não existe.");
                    if (!ValidName(s.NewName) || fields.Any(x => x.Name == s.NewName)) throw Err(DataErrorCode.Invalid, $"Novo nome inválido: '{s.NewName}'.");
                    if (fields.Any(x => x.Kind == FieldKind.Derived && ExprFields(x.Expression!).Contains(f.Name)))
                        throw Err(DataErrorCode.Constraint, $"Campo '{f.Name}' é usado por um campo derivado.");
                    fields[fields.IndexOf(f)] = f with { Name = s.NewName! };
                    foreach (var e in work.Values)
                    {
                        if (e.V.Remove(f.Name, out var val)) e.V[s.NewName!] = val;
                        if (e.FR.Remove(f.Name, out var r)) e.FR[s.NewName!] = r;
                    }
                    break;
                }
                default: throw Err(DataErrorCode.Invalid, "Passo de migração desconhecido.");
            }
        }
        var next = new TypeDef(old.Name, old.Version + 1, fields);
        ValidateTypeDef(next);
        if (fields.Count == 0) throw Err(DataErrorCode.Invalid, "Um tipo precisa de ao menos um campo.");
        Types[old.Name] = next; Ents[old.Name] = work;
        undo.Add(() => { Types[old.Name] = old; Ents[old.Name] = backup; });
    }

    (TypeDef, Dictionary<string, Ent>) TypeOf(DataOp op)
    {
        if (!Types.TryGetValue(op.Type, out var t)) throw Err(DataErrorCode.NotFound, $"Tipo '{op.Type}' não existe.");
        return (t, Ents[op.Type]);
    }

    static FieldDef StoredField(TypeDef t, string name)
    {
        var f = t.Fields.FirstOrDefault(x => x.Name == name) ?? throw Err(DataErrorCode.Invalid, $"Campo '{name}' não existe em '{t.Name}'.");
        if (f.Kind == FieldKind.Derived) throw Err(DataErrorCode.Invalid, $"Campo derivado '{name}' não é gravável.");
        return f;
    }

    void CheckConstraints(TypeDef t, Dictionary<string, Ent> ents, string id, FieldDef f, JsonNode? v)
    {
        if (f.Required && IsBlank(v)) throw Err(DataErrorCode.Constraint, $"Campo obrigatório '{f.Name}' vazio.");
        if (v is null) return;
        if (f.Unique && ents.Any(kv => kv.Key != id && JsonNode.DeepEquals(kv.Value.V.GetValueOrDefault(f.Name), v)))
            throw Err(DataErrorCode.Constraint, $"Valor duplicado em campo único '{f.Name}'.");
        if (f.Kind == FieldKind.Reference)
        {
            var target = (string)v!;
            if (!Ents.TryGetValue(f.RefType!, out var te) || !te.ContainsKey(target))
                throw Err(DataErrorCode.Constraint, $"Referência '{f.Name}' aponta para registro inexistente.");
        }
    }

    void Insert(DataOp op, List<Action> undo)
    {
        var (t, ents) = TypeOf(op);
        if (string.IsNullOrWhiteSpace(op.Id)) throw Err(DataErrorCode.Invalid, "Insert sem id.");
        if (ents.ContainsKey(op.Id)) throw Err(DataErrorCode.Conflict, $"Registro '{op.Id}' já existe.");
        var given = op.Values ?? new Dictionary<string, object?>();
        foreach (var k in given.Keys) StoredField(t, k);
        var e = new Ent { Rev = 1 };
        foreach (var f in t.Fields.Where(f => f.Kind != FieldKind.Derived))
        {
            var v = given.TryGetValue(f.Name, out var raw) ? Normalize(f, raw) : (f.Default is null ? null : Normalize(f, f.Default));
            e.V[f.Name] = v; e.FR[f.Name] = 1;
        }
        // The new record is not in 'ents' yet: unique and self-reference checks see it as absent, except self-reference.
        ents[op.Id] = e;
        try { foreach (var f in t.Fields.Where(f => f.Kind != FieldKind.Derived)) CheckConstraints(t, ents, op.Id, f, e.V[f.Name]); }
        catch { ents.Remove(op.Id); throw; }
        undo.Add(() => ents.Remove(op.Id));
    }

    void Update(DataOp op, List<Action> undo)
    {
        var (t, ents) = TypeOf(op);
        if (op.Id is null || !ents.TryGetValue(op.Id, out var e)) throw Err(DataErrorCode.NotFound, $"Registro '{op.Id}' não existe.");
        if (op.ExpectedRevision is not { } exp) throw Err(DataErrorCode.Invalid, "Update exige revisão esperada.");
        if (exp < 1 || exp > e.Rev) throw Err(DataErrorCode.Invalid, "Revisão esperada fora do intervalo.");
        if (op.Values is not { Count: > 0 }) throw Err(DataErrorCode.Invalid, "Update sem alterações.");
        var changes = new List<(FieldDef F, JsonNode? V)>();
        var conflicts = new List<FieldConflict>();
        foreach (var (name, raw) in op.Values)
        {
            var f = StoredField(t, name);
            var v = Normalize(f, raw);
            var cur = e.V.GetValueOrDefault(name);
            if (JsonNode.DeepEquals(cur, v)) continue; // convergent: nothing to do, no conflict
            var fr = e.FR.GetValueOrDefault(name);
            if (fr > exp) { conflicts.Add(new FieldConflict(t.Name, op.Id, name, exp, fr, cur?.DeepClone(), v?.DeepClone())); continue; }
            changes.Add((f, v));
        }
        if (conflicts.Count > 0) throw Err(DataErrorCode.Conflict, $"Conflito no mesmo campo em '{op.Id}'.", conflicts);
        if (changes.Count == 0) return;
        var before = e.Clone();
        e.Rev++;
        foreach (var (f, v) in changes) { e.V[f.Name] = v; e.FR[f.Name] = e.Rev; }
        undo.Add(() => { e.Rev = before.Rev; e.V = before.V; e.FR = before.FR; });
        foreach (var (f, v) in changes)
            CheckConstraints(t, ents, op.Id, f, v); // throws -> the caller rolls back via undo
    }

    void Delete(DataOp op, List<Action> undo)
    {
        var (t, ents) = TypeOf(op);
        if (op.Id is null || !ents.TryGetValue(op.Id, out var e)) throw Err(DataErrorCode.NotFound, $"Registro '{op.Id}' não existe.");
        if (op.ExpectedRevision is not { } exp) throw Err(DataErrorCode.Invalid, "Delete exige revisão esperada.");
        if (exp != e.Rev) throw Err(DataErrorCode.Conflict, $"Registro '{op.Id}' mudou (esperado r{exp}, atual r{e.Rev}).");
        foreach (var ot in Types.Values)
            foreach (var f in ot.Fields.Where(f => f.Kind == FieldKind.Reference && f.RefType == t.Name))
                if (Ents[ot.Name].Any(kv => !(ot.Name == t.Name && kv.Key == op.Id) && kv.Value.V.GetValueOrDefault(f.Name) is JsonValue jv && jv.TryGetValue<string>(out var s) && s == op.Id))
                    throw Err(DataErrorCode.Constraint, $"Registro '{op.Id}' ainda é referenciado por '{ot.Name}.{f.Name}'.");
        ents.Remove(op.Id);
        undo.Add(() => ents[op.Id] = e);
    }

    // ---------- canonical form (also the snapshot body) ----------
    public JsonObject ToJson()
    {
        var types = new JsonArray(Types.Values.OrderBy(t => t.Name, StringComparer.Ordinal).Select(t => (JsonNode)TypedJson.TypeToJson(t)).ToArray());
        var ents = new JsonArray();
        foreach (var t in Types.Values.OrderBy(t => t.Name, StringComparer.Ordinal))
            foreach (var kv in Ents[t.Name].OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var vals = new JsonObject(); var frs = new JsonObject();
                foreach (var f in t.Fields.Where(f => f.Kind != FieldKind.Derived).OrderBy(f => f.Name, StringComparer.Ordinal))
                {
                    vals[f.Name] = kv.Value.V.GetValueOrDefault(f.Name)?.DeepClone();
                    frs[f.Name] = kv.Value.FR.GetValueOrDefault(f.Name);
                }
                ents.Add(new JsonObject { ["type"] = t.Name, ["id"] = kv.Key, ["rev"] = kv.Value.Rev, ["values"] = vals, ["fieldRev"] = frs });
            }
        return new JsonObject
        {
            ["seq"] = Seq, ["types"] = types, ["entities"] = ents,
            ["opIds"] = new JsonArray(OpIds.OrderBy(x => x, StringComparer.Ordinal).Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
        };
    }

    public static TypedState FromJson(JsonNode node)
    {
        try
        {
            var s = new TypedState { Seq = node["seq"]!.GetValue<long>() };
            foreach (var t in node["types"]!.AsArray()) { var td = TypedJson.TypeFromJson(t!); s.Types[td.Name] = td; s.Ents[td.Name] = new(StringComparer.Ordinal); }
            foreach (var en in node["entities"]!.AsArray())
            {
                var e = new Ent { Rev = en!["rev"]!.GetValue<long>() };
                foreach (var kv in en["values"]!.AsObject()) e.V[kv.Key] = kv.Value?.DeepClone();
                foreach (var kv in en["fieldRev"]!.AsObject()) e.FR[kv.Key] = kv.Value!.GetValue<long>();
                s.Ents[(string)en["type"]!][(string)en["id"]!] = e;
            }
            foreach (var o in node["opIds"]!.AsArray()) s.OpIds.Add((string)o!);
            return s;
        }
        catch (Exception e) when (e is not DataStoreException)
        {
            throw new DataStoreException(DataErrorCode.Corrupt, "Snapshot com estrutura inválida: " + e.Message, inner: e);
        }
    }
}
