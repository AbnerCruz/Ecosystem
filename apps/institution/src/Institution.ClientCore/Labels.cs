namespace Institution.ClientCore;

/// <summary>Significado do estado, independente de cor: cada cliente decide como pintar, mas a palavra sempre aparece.</summary>
public enum Tone { Info, Good, Warn, Bad }

/// <summary>Rótulos em linguagem simples para estados, motivos de espera e gatilhos. Estado desconhecido aparece como veio.</summary>
public static class Labels
{
    public static string State(string s) => s switch
    {
        "open" => "aberta", "ready" => "pronta", "in_progress" => "em execução", "waiting_dependency" => "aguardando dependência", "waiting_approval" => "aguardando aprovação",
        "blocked" => "bloqueada", "review" => "em revisão", "done" => "concluída", "failed" => "falhou", "cancelled" => "cancelada", "queued" => "na fila", "acquired" => "adquirida",
        "running" => "trabalhando", "waiting" => "aguardando", "completed" => "concluída", "interrupted" => "interrompida", "active" => "ativo", "suspended" => "suspenso",
        "archived" => "arquivada", "disabled" => "desativado", "ok" => "ok", "error" => "com problemas", "healthy" => "ok", "degraded" => "com problemas", "pending" => "pendente", "approved" => "aprovada", "rejected" => "rejeitada", "used" => "usada", "draft" => "rascunho", "tested" => "testada",
        _ => s,
    };

    public static Tone StateTone(string state) => state switch
    {
        "done" or "completed" or "active" or "approved" or "healthy" or "ok" or "tested" => Tone.Good,
        "failed" or "cancelled" or "rejected" or "suspended" or "disabled" or "error" or "archived" => Tone.Bad,
        "waiting" or "waiting_dependency" or "waiting_approval" or "review" or "pending" or "blocked" or "queued" or "draft" => Tone.Warn,
        _ => Tone.Info,
    };

    public static string Wait(string? reason)
    {
        if (string.IsNullOrEmpty(reason)) return "";
        var k = reason.Split(':')[0];
        return k switch
        {
            "no_provider" => "sem provedor de modelo", "provider_auth" => "credencial do provedor recusada", "provider_no_credits" => "provedor sem créditos",
            "rate_limited" or "rate_limited (429)" => "limite do provedor (429), nova tentativa agendada", "credentials_missing" => "segredo do provedor não configurado",
            "budget_insufficient" => "orçamento insuficiente", "budget_suspended" => "orçamento suspenso", "cost_unknown" => "custo do provedor não declarado",
            "approval" => "aguardando aprovação", "agent_suspended" => "agente suspenso", "org_suspended" => "organização suspensa", "suspended" => "instância suspensa",
            "provider_transient" => "falha temporária do provedor", "unknown_outcome" => "resultado incerto do provedor; reconciliando", "no_model" => "modelo não selecionado",
            _ => k,
        };
    }

    public static string Trigger(string t) => t switch
    {
        "manual" => "iniciada por você", "mission.assigned" => "missão atribuída", "mission.rejected" => "entrega devolvida", "message" => "mensagem",
        _ => t.StartsWith("trigger:") ? "agendamento" : t,
    };
}
