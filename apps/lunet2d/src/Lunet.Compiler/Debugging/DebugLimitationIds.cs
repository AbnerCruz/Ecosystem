namespace Lunet.Compiler.Debugging;

/// <summary>Avisos determinísticos do MVP síncrono do depurador (não quebram a compilação).</summary>
public static class DebugLimitationIds
{
    public const string Async = "LUNETDBG001";
    public const string Yield = "LUNETDBG002";
    public const string RefStruct = "LUNETDBG003";
    public const string ComplexLambdaOrAccessor = "LUNETDBG004";
    public const string SyntaxDepth = "LUNETDBG005";
}
