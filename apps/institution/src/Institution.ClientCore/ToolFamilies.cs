namespace Institution.ClientCore;

/// <summary>Nomes simples das famílias de ações do servidor. Família desconhecida aparece pelo próprio nome.</summary>
public static class ToolFamilies
{
    static readonly Dictionary<string, (string name, string desc)> Families = new()
    {
        ["messages"] = ("Conversar", "Enviar e ler mensagens nas conversas em que participa."),
        ["missions"] = ("Missões", "Criar, dividir, entregar e revisar missões."),
        ["knowledge"] = ("Conhecimento", "Guardar e buscar notas da instituição."),
        ["files"] = ("Arquivos do espaço de trabalho", "Ler e escrever arquivos no próprio espaço de trabalho."),
        ["artifacts"] = ("Entregas", "Registrar arquivos entregues, com assinatura (SHA-256)."),
        ["exec"] = ("Executar programas", "Rodar comandos no executor isolado do servidor."),
        ["web"] = ("Internet", "Buscar e ler páginas públicas."),
        ["tools"] = ("Ferramentas personalizadas", "Criar, testar e usar ferramentas próprias (ativação exige aprovação)."),
        ["agents"] = ("Agentes", "Criar e ajustar agentes."),
        ["organizations"] = ("Organizações", "Criar e organizar unidades."),
        ["goals"] = ("Objetivos", "Criar e acompanhar objetivos."),
        ["conversations"] = ("Conversas", "Abrir conversas e convidar participantes."),
        ["executions"] = ("Execuções", "Iniciar, acompanhar e cancelar trabalhos de agentes."),
        ["triggers"] = ("Agendamentos e eventos", "Acordar agentes num horário ou quando algo acontece."),
        ["events"] = ("Eventos", "Emitir e consultar eventos."),
        ["approvals"] = ("Aprovações", "Pedir e decidir aprovações."),
        ["grants"] = ("Permissões", "Conceder e revogar permissões."),
        ["relations"] = ("Relações", "Ligar organizações e agentes."),
        ["memberships"] = ("Participações", "Incluir e retirar membros."),
        ["resources"] = ("Orçamento e uso", "Consultar e ajustar orçamentos."),
        ["audit"] = ("Auditoria", "Consultar o registro de ações."),
        ["settings"] = ("Configurações", "Ler e mudar configurações."),
    };

    public static (string Name, string Desc) Family(string f) => Families.TryGetValue(f, out var v) ? v : (f, "");

    public static string ActionName(string act)
    {
        var parts = act.Split('.');
        var (f, _) = Family(parts[0]);
        return act == "*" ? "tudo" : parts.Length > 1 && parts[1] != "*" ? f + ": " + parts[1].Replace('_', ' ') : f;
    }
}
