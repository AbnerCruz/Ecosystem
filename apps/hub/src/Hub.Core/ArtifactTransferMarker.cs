namespace Hub.Core;

/// <summary>Marcador privado de tentativa de download, nunca de APK conferido.</summary>
public sealed class ArtifactTransferMarker
{
    readonly object _gate = new();
    long _writeEpoch;

    public void Write(string marker, Guid operation)
    {
        lock (_gate)
        {
            _writeEpoch++; // Observadores síncronos não podem fazer a recuperação apagar uma nova tentativa.
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, operation.ToString());
        }
    }

    public void Clear(string marker, Guid operation)
    {
        lock (_gate)
            if (File.Exists(marker) && File.ReadAllText(marker) == operation.ToString())
                File.Delete(marker);
    }

    public void Recover(string marker, ArtifactTransferSession session)
    {
        lock (_gate)
        {
            var epoch = _writeEpoch;
            if (!File.Exists(marker) || !session.RecoverInterrupted() || _writeEpoch != epoch) return;
            // Consumido apenas após projeção bem-sucedida: nunca remover marcador
            // de transferência ativa, nem declarar/recuperar um APK verificado.
            try { File.Delete(marker); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
