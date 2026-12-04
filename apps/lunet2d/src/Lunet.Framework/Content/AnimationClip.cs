using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Content;

/// <summary>Como o relógio é convertido em um ponto do clip.</summary>
public enum AnimationWrap
{
    /// <summary>Mantém o último valor ao chegar ao fim.</summary>
    Once,
    /// <summary>Volta ao começo após a duração.</summary>
    Loop,
    /// <summary>Alterna os sentidos nos limites.</summary>
    PingPong
}

/// <summary>Tipo do valor de uma trilha.</summary>
public enum AnimationValueType
{
    /// <summary>Um número.</summary>
    Scalar,
    /// <summary>Dois componentes, como uma posição planar.</summary>
    Vector2,
    /// <summary>Três componentes, como uma escala espacial.</summary>
    Vector3,
    /// <summary>Quatro componentes, como uma cor RGBA.</summary>
    Vector4,
    /// <summary>Rotação normalizada no formato X, Y, Z, W.</summary>
    Quaternion,
    /// <summary>Índice inteiro de quadro, avaliado por degraus.</summary>
    Frame
}

/// <summary>Marcação informativa de um clip. O código decide como tratá-la.</summary>
/// <example>
/// <code>
/// var motion = content.LoadAnimationClip("Animations/door.animation.json");
/// foreach (var cue in motion.EventsBetween(0, 0.5))
///     log.Info(cue.Name);
/// </code>
/// </example>
public sealed class AnimationCue
{
    internal AnimationCue(string name, double time, JsonElement payload) => (Name, Seconds, Payload) = (name, time, payload);
    /// <summary>Nome definido na autoria.</summary>
    public string Name { get; }
    /// <summary>Tempo local no clip em segundos.</summary>
    public double Seconds { get; }
    /// <summary>Dados JSON opcionais. Undefined indica ausência.</summary>
    public JsonElement Payload { get; }
}

/// <summary>Trilha de uma propriedade escolhida pelo jogo, identificada por alvo e propriedade.</summary>
/// <example>
/// <code>
/// var clip = content.LoadAnimationClip("Animations/door.animation.json");
/// var track = clip.Tracks[0];
/// var value = track.Sample(clip.LocalTime(0.5));
/// log.Info($"{track.Target}.{track.Property} = {value}");
/// </code>
/// </example>
public sealed class AnimationTrack
{
    private readonly Key[] _keys;
    private readonly record struct Key(double Seconds, Vector4 Value, bool Step, Ease Ease);

    internal AnimationTrack(AnimationTrackSource source, double duration)
    {
        if (string.IsNullOrWhiteSpace(source.Target) || string.IsNullOrWhiteSpace(source.Property) ||
            !Enum.IsDefined(source.Kind) || source.Keys is not { Length: > 0 })
            throw new InvalidDataException("A trilha precisa de alvo, propriedade, tipo e chaves.");
        (Target, Property, Kind) = (source.Target, source.Property, source.Kind);
        _keys = new Key[source.Keys.Length];
        double previous = -1;
        int components = Kind switch
        {
            AnimationValueType.Vector2 => 2,
            AnimationValueType.Vector3 => 3,
            AnimationValueType.Vector4 or AnimationValueType.Quaternion => 4,
            _ => 1
        };
        for (int i = 0; i < source.Keys.Length; i++)
        {
            var key = source.Keys[i];
            if (key is null || !(key.Seconds >= 0 && key.Seconds <= duration && key.Seconds > previous) ||
                key.Values is not { } values || values.Length != components || !values.All(float.IsFinite) ||
                !Enum.IsDefined(key.Ease))
                throw new InvalidDataException($"Chave {i + 1} de {Target}.{Property} inválida ou fora de ordem.");
            var v = new Vector4(values[0], components >= 2 ? values[1] : 0,
                components >= 3 ? values[2] : 0, components == 4 ? values[3] : 0);
            if (Kind == AnimationValueType.Quaternion)
            {
                double length = Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z + (double)v.W * v.W);
                if (length == 0) throw new InvalidDataException("Quaternion sem comprimento.");
                v = new Vector4((float)(v.X / length), (float)(v.Y / length), (float)(v.Z / length), (float)(v.W / length));
            }
            if (Kind == AnimationValueType.Frame && (v.X < 0 || v.X != MathF.Truncate(v.X) || v.X > 16777216f))
                throw new InvalidDataException("O índice de quadro precisa ser um inteiro representável e não negativo.");
            _keys[i] = new Key(key.Seconds, v, key.Step || Kind == AnimationValueType.Frame, key.Ease);
            previous = key.Seconds;
        }
    }

    /// <summary>ID opaco do alvo escolhido pelo jogo.</summary>
    public string Target { get; }
    /// <summary>Nome opaco da propriedade escolhida pelo jogo.</summary>
    public string Property { get; }
    /// <summary>Tipo de valor nos componentes de saída.</summary>
    public AnimationValueType Kind { get; }

    /// <summary>Interpola a trilha no tempo local, mantendo os extremos fora da faixa.</summary>
    /// <param name="seconds">Tempo local finito.</param>
    /// <returns>Valor nos primeiros componentes de acordo com o tipo da trilha.</returns>
    public Vector4 Sample(double seconds)
    {
        if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (seconds <= _keys[0].Seconds) return _keys[0].Value;
        if (seconds >= _keys[^1].Seconds) return _keys[^1].Value;
        int low = 0, high = _keys.Length - 1;
        while (low + 1 < high)
        {
            int mid = low + (high - low) / 2;
            if (seconds < _keys[mid].Seconds) high = mid;
            else low = mid;
        }
        var from = _keys[low];
        var to = _keys[high];
        if (from.Step) return from.Value;
        float t = Tween.ApplyEase((float)((seconds - from.Seconds) / (to.Seconds - from.Seconds)), from.Ease);
        if (Kind != AnimationValueType.Quaternion)
        {
            float Mix(float a, float b) => (float)((1.0 - t) * a + (double)t * b);
            return new Vector4(Mix(from.Value.X, to.Value.X), Mix(from.Value.Y, to.Value.Y),
                Mix(from.Value.Z, to.Value.Z), Mix(from.Value.W, to.Value.W));
        }
        Quaternion fromRotation = new(from.Value.X, from.Value.Y, from.Value.Z, from.Value.W);
        Quaternion toRotation = new(to.Value.X, to.Value.Y, to.Value.Z, to.Value.W);
        Quaternion rotation = Quaternion.Normalize(Quaternion.Slerp(fromRotation, toRotation, t));
        return new Vector4(rotation.X, rotation.Y, rotation.Z, rotation.W);
    }
}

/// <summary>Conjunto reutilizável de trilhas de valores e eventos, independente de cena e de código.</summary>
/// <example>
/// <code>
/// var clip = content.LoadAnimationClip("Animations/door.animation.json");
/// double local = clip.LocalTime(1.2);
/// foreach (var track in clip.Tracks)
///     log.Info($"{track.Property} = {track.Sample(local)}");
/// </code>
/// </example>
public sealed class AnimationClip
{
    private readonly AnimationCue[] _events;

    internal AnimationClip(AnimationClipSource source)
    {
        if (source.Version != 1 || string.IsNullOrWhiteSpace(source.Name) || !Enum.IsDefined(source.Wrap) ||
            !(source.Duration > 0 && source.Duration <= 1e9) || source.Tracks is null || source.Events is null)
            throw new InvalidDataException("Versão, nome, duração ou repetição do clip inválidos.");
        (Name, Duration, Wrap) = (source.Name, source.Duration, source.Wrap);
        var tracks = source.Tracks.Select(track => new AnimationTrack(track ??
            throw new InvalidDataException("Trilha ausente."), Duration)).ToArray();
        if (tracks.Select(track => (track.Target, track.Property)).Distinct().Count() != tracks.Length)
            throw new InvalidDataException("Trilhas repetidas para o mesmo alvo e propriedade.");
        Tracks = Array.AsReadOnly(tracks);
        _events = source.Events.Select(cue =>
        {
            if (cue is null || string.IsNullOrWhiteSpace(cue.Name) || !(cue.Seconds >= 0 && cue.Seconds <= Duration))
                throw new InvalidDataException("O evento precisa de nome e tempo dentro do clip.");
            return new AnimationCue(cue.Name, cue.Seconds, cue.Payload);
        }).OrderBy(cue => cue.Seconds).ToArray();
    }

    /// <summary>Nome do clip.</summary>
    public string Name { get; }
    /// <summary>Duração de uma travessia em segundos.</summary>
    public double Duration { get; }
    /// <summary>Política após chegar ao fim.</summary>
    public AnimationWrap Wrap { get; }
    /// <summary>Trilhas na ordem declarada.</summary>
    public IReadOnlyList<AnimationTrack> Tracks { get; }

    /// <summary>Converte o tempo transcorrido em tempo local.</summary>
    /// <param name="elapsed">Tempo finito em segundos. Valores negativos ficam no início.</param>
    /// <returns>Tempo após aplicar a política de repetição.</returns>
    public double LocalTime(double elapsed)
    {
        if (!double.IsFinite(elapsed)) throw new ArgumentOutOfRangeException(nameof(elapsed));
        elapsed = Math.Max(elapsed, 0);
        if (Wrap == AnimationWrap.Once) return Math.Min(elapsed, Duration);
        if (Wrap == AnimationWrap.Loop) return elapsed % Duration;
        double time = elapsed % (2 * Duration);
        return time <= Duration ? time : 2 * Duration - time;
    }

    /// <summary>Enumera eventos cruzados em ordem de execução, inclusive em ciclos intermediários.</summary>
    /// <param name="after">Tempo anterior, exclusivo. Um valor negativo permite incluir eventos no instante zero.</param>
    /// <param name="through">Novo tempo finito, inclusivo.</param>
    /// <returns>Eventos cruzados. A mesma marcação pode ocorrer em vários ciclos.</returns>
    public IEnumerable<AnimationCue> EventsBetween(double after, double through)
    {
        if (!double.IsFinite(after) || !double.IsFinite(through) || through < after)
            throw new ArgumentOutOfRangeException(nameof(through));
        if (_events.Length == 0 || through < 0) yield break;
        if (Wrap == AnimationWrap.Once)
        {
            foreach (var cue in _events)
                if (cue.Seconds > after && cue.Seconds <= through) yield return cue;
            yield break;
        }
        double period = Wrap == AnimationWrap.PingPong ? 2 * Duration : Duration;
        double first = Math.Max(0, Math.Floor(after / period));
        double last = Math.Floor(through / period);
        if (last >= 4503599627370496d) throw new ArgumentOutOfRangeException(nameof(through), "Tempo excede a precisão de ciclos do clip.");
        for (double cycle = first; cycle <= last; cycle++)
        {
            double start = period * cycle;
            foreach (var cue in _events)
            {
                double at = start + cue.Seconds;
                if (at > after && at <= through) yield return cue;
            }
            if (Wrap != AnimationWrap.PingPong) continue;
            for (int i = _events.Length - 1; i >= 0; i--)
            {
                var cue = _events[i];
                if (cue.Seconds == 0 || cue.Seconds == Duration) continue;
                double at = start + period - cue.Seconds;
                if (at > after && at <= through) yield return cue;
            }
        }
    }

    internal static AnimationClip Parse(string json)
    {
        try
        {
            var source = JsonSerializer.Deserialize(json, AnimationJsonContext.Default.AnimationClipSource) ??
                throw new JsonException("Documento vazio.");
            return new AnimationClip(source);
        }
        catch (JsonException ex) { throw new InvalidDataException("JSON de animação inválido.", ex); }
    }
}

internal sealed class AnimationClipSource
{
    public int Version { get; set; }
    public string Name { get; set; } = "";
    public double Duration { get; set; }
    public AnimationWrap Wrap { get; set; }
    public AnimationTrackSource[] Tracks { get; set; } = [];
    public AnimationCueSource[] Events { get; set; } = [];
}

internal sealed record AnimationTrackSource(string Target, string Property, AnimationValueType Kind, AnimationKeySource[] Keys);
internal sealed record AnimationKeySource(double Seconds, float[] Values, bool Step, Ease Ease);
internal sealed record AnimationCueSource(double Seconds, string Name, JsonElement Payload);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AnimationClipSource))]
internal partial class AnimationJsonContext : JsonSerializerContext;
