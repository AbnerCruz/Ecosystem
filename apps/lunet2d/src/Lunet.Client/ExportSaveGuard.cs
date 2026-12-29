namespace Lunet.Client;

/// <summary>
/// Shared pt-BR copy when Gerar APK / Exportar ZIP must refuse because a document (or Studio) did not save.
/// Keeps the message identical across ApkView and <see cref="LunetShell.ExportProjectZip"/>.
/// </summary>
public static class ExportSaveGuard
{
    /// <summary>
    /// Clear message naming the failed file when known; always states that nothing was generated/exported.
    /// </summary>
    public static string BlockedMessage(string? failedPath) =>
        string.IsNullOrWhiteSpace(failedPath)
            ? "Não foi possível salvar um arquivo aberto. Nada foi gerado."
            : $"Não foi possível salvar \"{failedPath}\". Nada foi gerado.";
}
