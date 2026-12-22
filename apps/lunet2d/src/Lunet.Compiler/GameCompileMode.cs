namespace Lunet.Compiler;

/// <summary>
/// Modo de emissão do <see cref="GameCompiler"/>.
/// <see cref="Release"/> é o padrão (LUN-R16 determinístico); <see cref="DebugInstrumented"/>
/// reescreve a sintaxe com sondas cooperativas para o depurador embutido (LUN-R05 / L3c-1).
/// </summary>
public enum GameCompileMode
{
    /// <summary>Compilação de produção: otimizada, determinística, sem instrumentação.</summary>
    Release = 0,

    /// <summary>Compilação de depuração: instrumentação Roslyn + PDB mapeado; cache isolado de Release.</summary>
    DebugInstrumented = 1,
}
