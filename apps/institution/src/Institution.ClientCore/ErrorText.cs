namespace Institution.ClientCore;

/// <summary>Texto humano para os erros da API (/api/v1). Mesmo texto em qualquer cliente.</summary>
public static class ErrorText
{
    public static string Human(string code, string message, int status) => code switch
    {
        "offline" => "Sem conexão com o servidor. Mostrando dados salvos.",
        "unauthenticated" => "Sessão expirada ou revogada. Entre novamente.",
        "forbidden" => "Sem permissão: " + message,
        "approval_required" => "Esta ação requer aprovação.",
        "version_conflict" => "Alguém alterou este item antes. Recarregue e tente de novo.",
        _ => string.IsNullOrWhiteSpace(message) ? $"Falha no servidor ({(status > 0 ? status.ToString() : code)})." : message,
    };
}
