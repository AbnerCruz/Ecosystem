namespace Hub.Core;

/// <summary>Combina o estado local, o resultado da operação e a disponibilidade do vínculo.</summary>
public static class AccountStatus
{
    public const string LocalSignOut = "Sessão local encerrada. Revogação remota não confirmada.";

    public static string Describe(bool saved, bool verified, string? message)
    {
        var status = saved ? "Sessão guardada neste aparelho." : "Entre ou crie sua Conta Abi.";
        // A perda do App Link também pode impedir a revogação. Não apagar o resultado local.
        if (!saved && message == LocalSignOut)
            return verified ? LocalSignOut : LocalSignOut + " Vínculo da Conta Abi indisponível.";
        if (!verified) return status + " Vínculo da Conta Abi indisponível.";
        return message is null ? status : status + " " + message;
    }
}
