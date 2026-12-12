namespace Urbe.Core.Sync;

public enum NoteSyncPhase
{
    /// <summary>Sync is not turned on for this vault (the default), or this device cannot sync it.</summary>
    Off,
    /// <summary>Changes recorded and not yet at the server (also: no connection right now). Nothing is wrong; it is tried again.</summary>
    Pending,
    Syncing,
    UpToDate,
    /// <summary>The server had other text for a note: the local text was kept as a conflict copy the person should look at.</summary>
    Conflict,
    /// <summary>The server refused the cursor this device sent (its history may have been restored from a backup): nothing is pulled or sent, nothing is deleted, and it stays so until the person reviews it. Never reads as in sync.</summary>
    NeedsReview,
    /// <summary>Something the person may need to fix (the token, the address, the space) or that stopped the sync.</summary>
    Error
}

/// <summary>What the sync of one vault is doing, for the person: one phase, how many changes wait, how many conflicts to see, and why.</summary>
public sealed record NoteSyncStatus(NoteSyncPhase Phase, int Pending = 0, int Conflicts = 0, string? Detail = null, DateTimeOffset? LastSyncedAt = null, bool Offline = false)
{
    public static NoteSyncStatus Off { get; } = new(NoteSyncPhase.Off);

    /// <summary>The line shown: complete without colour.</summary>
    public string Label => Phase switch
    {
        NoteSyncPhase.Off => "Sincronização desligada",
        NoteSyncPhase.Pending => Pending switch { 0 => "Aguardando para sincronizar", 1 => "1 alteração para enviar", _ => Pending + " alterações para enviar" } + (Offline ? " · sem conexão" : ""),
        NoteSyncPhase.Syncing => "Sincronizando…",
        NoteSyncPhase.UpToDate => "Tudo sincronizado" + (LastSyncedAt is { } at ? " às " + at.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : ""),
        NoteSyncPhase.NeedsReview => "Sincronização precisa de revisão",
        NoteSyncPhase.Conflict => Conflicts == 1 ? "1 conflito para revisar" : Conflicts + " conflitos para revisar",
        _ => "Erro na sincronização"
    };

    /// <summary>A sentence that says what to do or what happened; null when the label is enough.</summary>
    public string? Explanation => Detail;
}
