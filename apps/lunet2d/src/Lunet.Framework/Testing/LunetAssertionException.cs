namespace Lunet.Testing;

/// <summary>Falha de asserção lançada por <see cref="LunetAssert"/> nos testes do usuário (LUN-R06).</summary>
/// <example>
/// <code>
/// try { LunetAssert.True(false); }
/// catch (LunetAssertionException ex) { _ = ex.Message; }
/// </code>
/// </example>
public sealed class LunetAssertionException : Exception
{
    /// <summary>Cria a falha com a mensagem relatada ao runner.</summary>
    /// <param name="message">Descrição da asserção que falhou.</param>
    public LunetAssertionException(string message) : base(message) { }

    /// <summary>Cria a falha com causa interna.</summary>
    /// <param name="message">Descrição da asserção que falhou.</param>
    /// <param name="inner">Exceção original, quando houver.</param>
    public LunetAssertionException(string message, Exception? inner) : base(message, inner) { }
}
