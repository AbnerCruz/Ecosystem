namespace Lunet.Debugging;

/// <summary>Receptor das sondas injetadas pelo compilador em modo de depuração instrumentada.</summary>
/// <example>
/// <code>
/// Lunet.Debugging.DebugProbe.Sink = null;
/// </code>
/// </example>
public interface IDebugSink
{
    /// <summary>Chamado antes de um ponto de passo ou breakpoint no código do usuário.</summary>
    /// <param name="file">Caminho do arquivo de origem (mapeado).</param>
    /// <param name="line">Linha 1-based no arquivo original.</param>
    /// <param name="values">Valores dos locais capturados, ou null.</param>
    /// <param name="names">Nomes dos locais alinhados a <paramref name="values"/>, ou null.</param>
    void OnProbe(string file, int line, object?[]? values, string[]? names);

    /// <summary>Checagem cooperativa em backedge de loop (pausa e cancelamento sem abortar a thread).</summary>
    void OnBackedge();
}

/// <summary>
/// API estática chamada pelo código instrumentado. Vive no Framework (contexto de carga padrão),
/// nunca no assembly coletável do jogo — assim o sink não impede o unload.
/// </summary>
/// <example>
/// <code>
/// // Chamado automaticamente pelo código reescrito; não use direto no jogo.
/// Lunet.Debugging.DebugProbe.Probe("Game.cs", 10);
/// Lunet.Debugging.DebugProbe.Check();
/// </code>
/// </example>
public static class DebugProbe
{
    /// <summary>Sink ativo da sessão de depuração; null fora de uma sessão.</summary>
    public static IDebugSink? Sink { get; set; }

    /// <summary>Ponto de passo sem captura de locais.</summary>
    /// <param name="file">Caminho do arquivo de origem.</param>
    /// <param name="line">Linha 1-based no arquivo original.</param>
    public static void Probe(string file, int line) => Sink?.OnProbe(file, line, null, null);

    /// <summary>Ponto de passo com snapshot de locais (nomes e valores alinhados por índice).</summary>
    /// <param name="file">Caminho do arquivo de origem.</param>
    /// <param name="line">Linha 1-based no arquivo original.</param>
    /// <param name="values">Valores dos locais.</param>
    /// <param name="names">Nomes dos locais.</param>
    public static void Probe(string file, int line, object?[] values, string[] names) =>
        Sink?.OnProbe(file, line, values, names);

    /// <summary>Backedge cooperativo em loops (<c>for</c>/<c>foreach</c>/<c>while</c>/<c>do</c>).</summary>
    public static void Check() => Sink?.OnBackedge();
}
