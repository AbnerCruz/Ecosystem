using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Lunet.Testing;

/// <summary>
/// Asserções simples para testes <see cref="LunetTestAttribute"/> do projeto do usuário (LUN-R06).
/// Em falha lança <see cref="LunetAssertionException"/>; o runner isola a exceção por teste.
/// </summary>
/// <example>
/// <code>
/// LunetAssert.Equal(4, 2 + 2);
/// LunetAssert.True(true);
/// LunetAssert.NotNull("ok");
/// </code>
/// </example>
public static class LunetAssert
{
    /// <summary>Falha o teste com a mensagem informada.</summary>
    /// <param name="message">Motivo da falha.</param>
    [DoesNotReturn]
    public static void Fail(string message) =>
        throw new LunetAssertionException(string.IsNullOrWhiteSpace(message) ? "Falha de teste." : message);

    /// <summary>Exige que a condição seja verdadeira.</summary>
    /// <param name="condition">Condição avaliada.</param>
    /// <param name="message">Mensagem opcional.</param>
    public static void True([DoesNotReturnIf(false)] bool condition, string? message = null)
    {
        if (!condition) Fail(message ?? "Esperado true.");
    }

    /// <summary>Exige que a condição seja falsa.</summary>
    /// <param name="condition">Condição avaliada.</param>
    /// <param name="message">Mensagem opcional.</param>
    public static void False([DoesNotReturnIf(true)] bool condition, string? message = null)
    {
        if (condition) Fail(message ?? "Esperado false.");
    }

    /// <summary>Exige que o valor não seja null.</summary>
    /// <param name="value">Valor inspecionado.</param>
    /// <param name="message">Mensagem opcional.</param>
    public static void NotNull([NotNull] object? value, string? message = null)
    {
        if (value is null) Fail(message ?? "Esperado não-null.");
    }

    /// <summary>Exige que o valor seja null.</summary>
    /// <param name="value">Valor inspecionado.</param>
    /// <param name="message">Mensagem opcional.</param>
    public static void Null(object? value, string? message = null)
    {
        if (value is not null) Fail(message ?? "Esperado null.");
    }

    /// <summary>Exige igualdade com <see cref="EqualityComparer{T}.Default"/>.</summary>
    /// <typeparam name="T">Tipo comparado.</typeparam>
    /// <param name="expected">Valor esperado.</param>
    /// <param name="actual">Valor obtido.</param>
    /// <param name="message">Mensagem opcional.</param>
    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (EqualityComparer<T>.Default.Equals(expected, actual)) return;
        Fail(message ?? $"Esperado {Format(expected)}, obtido {Format(actual)}.");
    }

    /// <summary>Exige desigualdade com <see cref="EqualityComparer{T}.Default"/>.</summary>
    /// <typeparam name="T">Tipo comparado.</typeparam>
    /// <param name="expected">Valor que não deve aparecer.</param>
    /// <param name="actual">Valor obtido.</param>
    /// <param name="message">Mensagem opcional.</param>
    public static void NotEqual<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) return;
        Fail(message ?? $"Não esperado {Format(actual)}.");
    }

    /// <summary>Formata um valor para a mensagem de falha (null-safe).</summary>
    /// <typeparam name="T">Tipo do valor.</typeparam>
    /// <param name="value">Valor a formatar.</param>
    /// <returns>Representação textual.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string Format<T>(T value) => value is null ? "null" : value.ToString() ?? value.GetType().Name;
}
