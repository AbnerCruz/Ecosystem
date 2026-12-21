namespace Lunet.Testing;

/// <summary>
/// Marca um método como teste automatizado do jogo do usuário (LUN-R06).
/// O <c>UserTestRunner</c> descobre e executa estes métodos sobre o jogo headless.
/// </summary>
/// <remarks>
/// Métodos públicos, estáticos ou de instância; assinatura <c>void()</c> ou <c>void(Game)</c>.
/// A pasta <c>Tests/</c> não entra no APK do jogo (<c>PlayableRevision.IsSource</c>).
/// </remarks>
/// <example>
/// <code>
/// public static class ContaTests
/// {
///     [LunetTest]
///     public static void UmMaisUm() =&gt; LunetAssert.Equal(2, 1 + 1);
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class LunetTestAttribute : Attribute
{
    /// <summary>Cria o marcador de teste do usuário.</summary>
    public LunetTestAttribute() { }

    /// <summary>Nome opcional exibido no relatório; vazio usa <c>Tipo.Método</c>.</summary>
    public string Name { get; set; } = "";
}
