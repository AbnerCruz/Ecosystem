using System.Text.Json;

namespace Lunet.Core.Capabilities;

/// <summary>
/// Dependências opcionais das capabilities L2 (LUN-R28–R31). Ausência = <c>UNAVAILABLE</c> explícito,
/// nunca sucesso fabricado (LUN-R31 / DP-LUN-09).
/// </summary>
public sealed class LunetL2CapabilityServices
{
    public static LunetL2CapabilityServices None { get; } = new();

    /// <summary>Store autorizado para <c>lunet.project.create</c>.</summary>
    public ProjectStore? ProjectStore { get; init; }

    /// <summary>Empacota APK do projeto autorizado; null ⇒ UNAVAILABLE.</summary>
    public Func<LunetCapabilityInvocation, CancellationToken, Task<JsonElement>>? BuildApk { get; init; }

    /// <summary>Executa testes do projeto autorizado; null ⇒ UNAVAILABLE.</summary>
    public Func<LunetCapabilityInvocation, CancellationToken, Task<JsonElement>>? RunTests { get; init; }

    /// <summary>Executa o jogo headless; null ⇒ UNAVAILABLE.</summary>
    public Func<LunetCapabilityInvocation, CancellationToken, Task<JsonElement>>? RunHeadless { get; init; }
}
