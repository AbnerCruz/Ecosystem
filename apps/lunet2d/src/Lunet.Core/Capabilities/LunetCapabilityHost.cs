using System.Collections.Frozen;
using System.Text.Json;

namespace Lunet.Core.Capabilities;

public sealed record LunetContextStep(string Level, string Id);

/// <summary>Context Host-owned usando o vocabulário e a ordem do context.schema.json.</summary>
public sealed class LunetHostContext
{
    private static readonly string[] Levels = ["ecosystem", "product", "project", "workspace", "tool"];
    public IReadOnlyList<LunetContextStep> Path { get; }

    public LunetHostContext(IEnumerable<LunetContextStep> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var steps = path.ToArray();
        if (steps.Length == 0 || steps[0].Level != "ecosystem")
            throw new ArgumentException("Context precisa iniciar em ecosystem.", nameof(path));

        var previous = -1;
        foreach (var step in steps)
        {
            var order = Array.IndexOf(Levels, step.Level);
            if (order <= previous || string.IsNullOrWhiteSpace(step.Id))
                throw new ArgumentException("Context inválido.", nameof(path));
            previous = order;
        }

        Path = Array.AsReadOnly(steps);
    }

    public static LunetHostContext ForProject(LunetProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(project.Manifest.GameId))
            throw new ArgumentException("Projeto sem GameId estável.", nameof(project));

        return new LunetHostContext([
            new("ecosystem", "ecosystem"),
            new("product", "lunet2d"),
            new("project", project.Manifest.GameId)
        ]);
    }

    public bool Contains(LunetHostContext child) => Path.Count <= child.Path.Count
        && Path.SequenceEqual(child.Path.Take(Path.Count));
}

public sealed record LunetCapabilityDescriptor(
    string Capability,
    string Provider,
    Version Version,
    string Lifecycle,
    IReadOnlySet<string> RequiredPermissions);

/// <summary>Projeção de Connections sobre o mesmo Registry do Host; Context e grants decidem disponibilidade.</summary>
public sealed record LunetConnectionDescriptor(
    string Capability,
    string Provider,
    Version Version,
    string Lifecycle,
    IReadOnlyList<string> RequiredPermissions,
    bool ContextMatches,
    IReadOnlyList<string> MissingPermissions)
{
    public bool Available => ContextMatches && MissingPermissions.Count == 0;
    public string Status => Available ? "available" : ContextMatches ? "grant-required" : "context-mismatch";
}

public sealed record LunetHostResponse(JsonElement? Output, string? HostError, string? CapabilityError)
{
    public bool Succeeded => HostError is null && CapabilityError is null;
    public string? Error => HostError ?? CapabilityError;

    public static LunetHostResponse Success(JsonElement output) => new(output, null, null);
    public static LunetHostResponse HostFailure(string code) => new(null, code, null);
    public static LunetHostResponse CapabilityFailure(string code) => new(null, null, code);
}

/// <summary>Proveniência por chamada (LUN-R31): ator/sessão, capability, alvo, timestamp e resultado.</summary>
public sealed record LunetCapabilityProvenanceEntry(
    string Identity,
    string Capability,
    string? Target,
    DateTimeOffset TimestampUtc,
    string Result);

public sealed class LunetHostException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed class LunetCapabilityInvocation
{
    public LunetHostContext Context { get; }
    public JsonElement Input { get; }

    /// <summary>Projeto autorizado (OCAP) quando a sessão foi aberta via OpenForProject.</summary>
    public LunetProject? Project { get; }

    internal LunetCapabilityInvocation(LunetHostContext context, JsonElement input, LunetProject? project = null)
        => (Context, Input, Project) = (context, input, project);
}

/// <summary>Definição confiável de capability dentro do Host em processo do Lunet.</summary>
public sealed class LunetHostCapability
{
    public string Id { get; }
    public string Provider { get; }
    public Version Version { get; }
    public LunetHostContext Scope { get; }
    public IReadOnlySet<string> RequiredPermissions { get; }
    public string Lifecycle { get; }
    internal Func<JsonElement, bool> ValidateInput { get; }
    internal Func<JsonElement, bool> ValidateOutput { get; }
    internal Func<LunetCapabilityInvocation, CancellationToken, Task<JsonElement>> Handler { get; }

    public LunetHostCapability(
        string id,
        string provider,
        Version version,
        LunetHostContext scope,
        IEnumerable<string> requiredPermissions,
        string lifecycle,
        Func<JsonElement, bool> validateInput,
        Func<JsonElement, bool> validateOutput,
        Func<LunetCapabilityInvocation, CancellationToken, Task<JsonElement>> handler)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(requiredPermissions);
        ArgumentNullException.ThrowIfNull(validateInput);
        ArgumentNullException.ThrowIfNull(validateOutput);
        ArgumentNullException.ThrowIfNull(handler);

        if (string.IsNullOrWhiteSpace(id) || !id.Contains('.') || string.IsNullOrWhiteSpace(provider)
            || version.Build < 0 || version.Revision >= 0)
            throw new ArgumentException("Capability inválida.");
        if (lifecycle is not ("stateless" or "session" or "long-running"))
            throw new ArgumentException("Lifecycle inválido.", nameof(lifecycle));

        Id = id;
        Provider = provider;
        Version = version;
        Scope = scope;
        RequiredPermissions = requiredPermissions.ToFrozenSet(StringComparer.Ordinal);
        Lifecycle = lifecycle;
        ValidateInput = validateInput;
        ValidateOutput = validateOutput;
        Handler = handler;
    }
}

/// <summary>Host API v1 em processo do Product Shell Lunet. Não depende de outro Product nem conhece transporte interprocesso concreto.</summary>
public sealed class LunetCapabilityHost
{
    private static readonly string[] L2Permissions = ["fs.read", "fs.write", "execute.code"];

    private readonly LunetHostCapability[] _capabilities;
    private readonly IReadOnlySet<string> _declaredPermissions;

    public LunetCapabilityHost(
        IEnumerable<LunetHostCapability> capabilities,
        IEnumerable<string> declaredPermissions)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(declaredPermissions);
        _capabilities = capabilities.ToArray();
        if (_capabilities.GroupBy(c => (c.Id, c.Version)).Any(g => g.Count() > 1))
            throw new ArgumentException("Registry ambíguo.", nameof(capabilities));
        _declaredPermissions = declaredPermissions.ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>Host padrão: text.inspect + capabilities L2 (LUN-R28–R31). Executores ausentes devolvem UNAVAILABLE.</summary>
    public static LunetCapabilityHost CreateDefault() => CreateDefault(LunetL2CapabilityServices.None);

    public static LunetCapabilityHost CreateDefault(LunetL2CapabilityServices l2Services)
    {
        ArgumentNullException.ThrowIfNull(l2Services);
        var caps = new List<LunetHostCapability> { LunetTextInspectionCapability.Definition() };
        caps.AddRange(LunetL2Capabilities.Definitions(l2Services));
        return new(caps, L2Permissions);
    }

    public LunetHostSession Open(string identity, LunetHostContext context, IEnumerable<string> grants,
        LunetProject? project = null)
    {
        if (string.IsNullOrWhiteSpace(identity)) throw new LunetHostException("IDENTITY_REQUIRED");
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(grants);

        var captured = grants.Where(_declaredPermissions.Contains).ToArray();
        return new LunetHostSession(identity, context, _capabilities, captured, project);
    }

    /// <summary>Sessão local do IDE: Context + OCAP do projeto e grants das permissões declaradas do Host.</summary>
    public LunetHostSession OpenForProject(LunetProject project) =>
        Open("lunet-local-user", LunetHostContext.ForProject(project), _declaredPermissions, project);

    /// <summary>Sessão com grants seletivos (ex.: Mai) ainda amarrada ao projeto autorizado.</summary>
    public LunetHostSession OpenForProject(LunetProject project, IEnumerable<string> grants) =>
        Open("lunet-local-user", LunetHostContext.ForProject(project), grants, project);
}

public sealed class LunetHostSession : IDisposable
{
    private readonly object _gate = new();
    private readonly string _identity;
    private readonly LunetHostContext _context;
    private readonly LunetHostCapability[] _capabilities;
    private readonly HashSet<string> _grants;
    private readonly LunetProject? _project;
    private readonly List<LunetCapabilityProvenanceEntry> _provenance = [];
    private bool _closed;
    private CancellationTokenSource? _active;
    private IReadOnlySet<string> _activePermissions = new HashSet<string>(StringComparer.Ordinal);
    private bool _activeRevoked;

    internal LunetHostSession(
        string identity,
        LunetHostContext context,
        LunetHostCapability[] capabilities,
        IEnumerable<string> grants,
        LunetProject? project = null)
    {
        _identity = identity;
        _context = context;
        _capabilities = capabilities;
        _grants = new HashSet<string>(grants, StringComparer.Ordinal);
        _project = project;
    }

    public string Identity => _identity;
    public LunetHostContext Context => _context;

    /// <summary>Registro estruturado de cada invoke (LUN-R31).</summary>
    public IReadOnlyList<LunetCapabilityProvenanceEntry> Provenance
    {
        get
        {
            lock (_gate)
                return _provenance.ToArray();
        }
    }

    public IReadOnlyList<string> Grants
    {
        get
        {
            lock (_gate)
                return _closed ? [] : _grants.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        }
    }

    /// <summary>Lista capabilities registradas e explica disponibilidade sem criar estado paralelo ao Registry.</summary>
    public IReadOnlyList<LunetConnectionDescriptor> Connections()
    {
        lock (_gate)
        {
            if (_closed) return [];
            return _capabilities
                .OrderBy(c => c.Id, StringComparer.Ordinal)
                .ThenByDescending(c => c.Version)
                .Select(c =>
                {
                    var required = c.RequiredPermissions.OrderBy(p => p, StringComparer.Ordinal).ToArray();
                    var missing = required.Where(p => !_grants.Contains(p)).ToArray();
                    return new LunetConnectionDescriptor(
                        c.Id, c.Provider, c.Version, c.Lifecycle,
                        required, c.Scope.Contains(_context), missing);
                })
                .ToArray();
        }
    }

    public IReadOnlyList<LunetCapabilityDescriptor> Discover()
    {
        lock (_gate)
        {
            if (_closed) return [];
            return _capabilities
                .Where(Available)
                .OrderBy(c => c.Id, StringComparer.Ordinal)
                .ThenByDescending(c => c.Version)
                .Select(c => new LunetCapabilityDescriptor(
                    c.Id, c.Provider, c.Version, c.Lifecycle, c.RequiredPermissions))
                .ToArray();
        }
    }

    public async Task<LunetHostResponse> InvokeAsync(
        string capability,
        Version minimumVersion,
        JsonElement input,
        CancellationToken cancellationToken = default)
    {
        LunetHostCapability selected;
        CancellationTokenSource operation;
        var target = ExtractTarget(input);
        string resultCode;

        lock (_gate)
        {
            if (_closed)
            {
                RecordProvenance(capability, target, "SESSION_CLOSED");
                return LunetHostResponse.HostFailure("SESSION_CLOSED");
            }

            var byId = _capabilities.Where(c => c.Id == capability).ToArray();
            if (byId.Length == 0)
            {
                RecordProvenance(capability, target, "CAPABILITY_UNAVAILABLE");
                return LunetHostResponse.HostFailure("CAPABILITY_UNAVAILABLE");
            }

            var inContext = byId.Where(c => c.Scope.Contains(_context)).OrderByDescending(c => c.Version).ToArray();
            if (inContext.Length == 0)
            {
                RecordProvenance(capability, target, "CAPABILITY_UNAVAILABLE");
                return LunetHostResponse.HostFailure("CAPABILITY_UNAVAILABLE");
            }

            // host-api.v1: falta de grant, ausência ou scope → CAPABILITY_UNAVAILABLE (não revela a causa).
            var granted = inContext.Where(c => c.RequiredPermissions.All(_grants.Contains)).ToArray();
            if (granted.Length == 0)
            {
                RecordProvenance(capability, target, "CAPABILITY_UNAVAILABLE");
                return LunetHostResponse.HostFailure("CAPABILITY_UNAVAILABLE");
            }

            selected = granted.FirstOrDefault(c => Compatible(c.Version, minimumVersion))!;
            if (selected is null)
            {
                RecordProvenance(capability, target, "VERSION_UNSUPPORTED");
                return LunetHostResponse.HostFailure("VERSION_UNSUPPORTED");
            }

            if (!selected.ValidateInput(input))
            {
                RecordProvenance(capability, target, "INVALID_INPUT");
                return LunetHostResponse.CapabilityFailure("INVALID_INPUT");
            }

            if (_active is not null)
            {
                RecordProvenance(capability, target, "CAPABILITY_UNAVAILABLE");
                return LunetHostResponse.HostFailure("CAPABILITY_UNAVAILABLE");
            }

            operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _active = operation;
            _activePermissions = selected.RequiredPermissions;
            _activeRevoked = false;
        }

        try
        {
            var output = await selected.Handler(
                new LunetCapabilityInvocation(_context, input, _project),
                operation.Token).ConfigureAwait(false);

            lock (_gate)
            {
                if (_activeRevoked)
                {
                    resultCode = "REVOKED";
                    RecordProvenance(capability, target, resultCode);
                    return LunetHostResponse.HostFailure("REVOKED");
                }
                if (_closed || operation.IsCancellationRequested)
                {
                    resultCode = "CANCELLED";
                    RecordProvenance(capability, target, resultCode);
                    return LunetHostResponse.HostFailure("CANCELLED");
                }
            }

            if (!selected.ValidateOutput(output))
            {
                RecordProvenance(capability, target, "PROVIDER_CONTRACT_VIOLATION");
                return LunetHostResponse.HostFailure("PROVIDER_CONTRACT_VIOLATION");
            }

            RecordProvenance(capability, target, "OK");
            return LunetHostResponse.Success(output);
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
                resultCode = _activeRevoked ? "REVOKED" : "CANCELLED";
            RecordProvenance(capability, target, resultCode);
            return LunetHostResponse.HostFailure(resultCode);
        }
        catch (LunetHostException ex)
        {
            // Erros tipados da capability (UNAVAILABLE, FORBIDDEN, NOT_FOUND, …) — canal distinto do Host (HAPI-006).
            RecordProvenance(capability, target, ex.Code);
            return LunetHostResponse.CapabilityFailure(ex.Code);
        }
        catch (Exception)
        {
            RecordProvenance(capability, target, "EXECUTION_FAILED");
            return LunetHostResponse.CapabilityFailure("EXECUTION_FAILED");
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_active, operation))
                {
                    _active = null;
                    _activePermissions = new HashSet<string>(StringComparer.Ordinal);
                    _activeRevoked = false;
                }
            }
            operation.Dispose();
        }
    }

    private void RecordProvenance(string capability, string? target, string result)
    {
        lock (_gate)
        {
            _provenance.Add(new LunetCapabilityProvenanceEntry(
                _identity,
                capability,
                target,
                DateTimeOffset.UtcNow,
                result));
        }
    }

    private static string? ExtractTarget(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in new[] { "path", "fileName", "buildId", "name", "gameId" })
        {
            if (input.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String)
            {
                var value = el.GetString();
                if (!string.IsNullOrWhiteSpace(value)) return name + "=" + value;
            }
        }
        return null;
    }

    /// <summary>Operação cancel da Host API: cancela a invocação ativa sem fechar a sessão.</summary>
    public bool CancelActive()
    {
        CancellationTokenSource? active;
        lock (_gate)
        {
            if (_closed || _active is null) return false;
            active = _active;
        }
        active.Cancel();
        return true;
    }

    public bool Revoke(IEnumerable<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        var requested = permissions.ToArray();
        CancellationTokenSource? cancel = null;
        var changed = false;

        lock (_gate)
        {
            if (_closed) return false;
            foreach (var permission in requested)
                changed |= _grants.Remove(permission);

            if (changed && _active is not null && requested.Any(_activePermissions.Contains))
            {
                _activeRevoked = true;
                cancel = _active;
            }
        }

        cancel?.Cancel();
        return changed;
    }

    public void Dispose()
    {
        CancellationTokenSource? cancel;
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            cancel = _active;
        }
        cancel?.Cancel();
    }

    private bool Available(LunetHostCapability capability) =>
        capability.Scope.Contains(_context)
        && capability.RequiredPermissions.All(_grants.Contains);

    private static bool Compatible(Version offered, Version minimum)
    {
        ArgumentNullException.ThrowIfNull(minimum);
        if (offered.Major == 0 || minimum.Major == 0) return offered == minimum;
        return offered.Major == minimum.Major && offered.CompareTo(minimum) >= 0;
    }
}
