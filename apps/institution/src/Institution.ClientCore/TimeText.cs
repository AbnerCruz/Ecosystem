namespace Institution.ClientCore;

public static class TimeText
{
    /// <summary>Hora se for hoje, dia/mês e hora caso contrário, no fuso de <paramref name="now"/>.</summary>
    public static string When(string? iso, DateTimeOffset now)
    {
        if (iso == null || !DateTimeOffset.TryParse(iso, out var d)) return "";
        var local = d.ToOffset(now.Offset);
        return local.Date == now.Date ? local.ToString("HH:mm") : local.ToString("dd/MM HH:mm");
    }
}
