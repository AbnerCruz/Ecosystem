namespace Lunet.Studio.Music;

/// <summary>PCM16 WAV encoding shared by the Music Studio and the sound designer.</summary>
public static class WavEncoder
{
    /// <summary>Interleaved float samples in [-1,1] to a RIFF/WAVE PCM16 file, optionally with a SMPL loop over the whole sound.</summary>
    public static byte[] Encode(ReadOnlySpan<float> interleaved, int channels, int sampleRate, bool loop = false)
    {
        if (channels is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(channels));
        int frames = interleaved.Length / channels;
        using var stream = new MemoryStream(checked(44 + frames * channels * 2 + (loop && frames > 2 ? 68 : 0)));
        using var writer = new BinaryWriter(stream);
        WriteHeader(writer, frames, channels, sampleRate, loop);
        foreach (var sample in interleaved)
            writer.Write(Quantize(sample));
        return stream.ToArray();
    }

    internal static short Quantize(float sample) =>
        (short)Math.Clamp((int)Math.Round(sample * 32767f), short.MinValue, short.MaxValue);

    internal static void WriteHeader(BinaryWriter writer, int frames, int channels, int sampleRate, bool loop)
    {
        int dataSize = checked(frames * channels * 2);
        bool marker = loop && frames > 2;
        writer.Write("RIFF"u8); writer.Write(checked(36 + dataSize + (marker ? 68 : 0)));
        writer.Write("WAVEfmt "u8); writer.Write(16); writer.Write((short)1);
        writer.Write((short)channels); writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2); writer.Write((short)(channels * 2)); writer.Write((short)16);
        if (marker)
        {
            writer.Write("smpl"u8); writer.Write(60);
            writer.Write(0); writer.Write(0); writer.Write((uint)Math.Round(1_000_000_000.0 / sampleRate));
            writer.Write(60); writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(1); writer.Write(0);
            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(frames - 1); writer.Write(0); writer.Write(0);
        }
        writer.Write("data"u8); writer.Write(dataSize);
    }
}

/// <summary>
/// Offline renderer of a <see cref="MusicSong"/> (LUNET-500): band-limited oscillators (polyBLEP), FM, ADSR, resonant
/// low-pass with envelope, vibrato and slides, synthesized drum kit, per-track pan/volume, echo and room reverb sends,
/// swing and a soft limiter. Deterministic: the same song always renders the same WAV.
/// </summary>
public sealed partial class MusicRenderer
{
    public const int DefaultSampleRate = 44_100;
    // Conservative allowance for the mix buffers, stereo output and WAV PCM copies.
    private const int EstimatedBytesPerFrame = 32;
    private const long AndroidMemoryBudget = 96 * 1024 * 1024;
    private readonly int _rate;
    private readonly long _memoryBudgetBytes;

    public MusicRenderer(int sampleRate = DefaultSampleRate, long? memoryBudgetBytes = null)
    {
        if (sampleRate is < 8000 or > 96_000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        _rate = sampleRate;
        _memoryBudgetBytes = memoryBudgetBytes ?? (OperatingSystem.IsAndroid() ? AndroidMemoryBudget : long.MaxValue);
    }

    /// <summary>Renders the song (or one pattern looped once when <paramref name="onlyPattern"/> is set) to interleaved stereo floats.</summary>
    public float[] Render(MusicSong song, int? onlyPattern = null, CancellationToken cancellationToken = default)
    {
        var session = new Arrangement(song, onlyPattern, _rate);
        cancellationToken.ThrowIfCancellationRequested();
        if ((long)session.Frames * EstimatedBytesPerFrame > _memoryBudgetBytes)
            throw new InvalidDataException("Esta renderização é grande demais para a memória de áudio disponível. Ouça um padrão ou exporte o WAV.");
        var output = new float[checked(session.Frames * 2)];
        int frames = Mix(session, BlockFrames, cancellationToken,
            (start, samples, count) => samples.AsSpan(0, count * 2).CopyTo(output.AsSpan(start * 2)));
        Array.Resize(ref output, frames * 2);
        return output;
    }

    public byte[] RenderWav(MusicSong song, int? onlyPattern = null, CancellationToken cancellationToken = default) =>
        WavEncoder.Encode(Render(song, onlyPattern, cancellationToken), 2, _rate, loop: song.Loop && onlyPattern is null);

    /// <summary>Linear below 0.6, then compresses smoothly toward ±1 (never clips hard).</summary>
    private static float SoftClip(float x)
    {
        if (!float.IsFinite(x)) return 0;
        if (x is > -0.6f and < 0.6f) return x;
        float magnitude = 0.6f + 0.4f * MathF.Tanh((Math.Abs(x) - 0.6f) / 0.4f);
        return Math.Sign(x) * magnitude;
    }

    // ---------- Oscillators ----------

    private static double PolyBlep(double t, double dt)
    {
        if (t < dt) { t /= dt; return t + t - t * t - 1; }
        if (t > 1 - dt) { t = (t - 1) / dt; return t * t + t + t + 1; }
        return 0;
    }

    private static double Osc(Waveform wave, double phase, double dt, ref uint noise)
    {
        switch (wave)
        {
            case Waveform.Sine: return Math.Sin(2 * Math.PI * phase);
            case Waveform.Triangle: return 1 - 4 * Math.Abs(phase - 0.5);
            case Waveform.Saw: return 2 * phase - 1 - PolyBlep(phase, dt);
            case Waveform.Noise:
                noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
                return noise / (double)uint.MaxValue * 2 - 1;
            default:
            {
                double width = wave switch { Waveform.Pulse25 => 0.25, Waveform.Pulse12 => 0.125, _ => 0.5 };
                double v = phase < width ? 1 : -1;
                v += PolyBlep(phase, dt);
                v -= PolyBlep((phase - width + 1) % 1, dt);
                return v * 0.8;
            }
        }
    }

    private IEnumerable<float> Voice(int start, double gate, int pitch, float velocity, Instrument instrument)
    {
        double attack = Math.Max(0.001, instrument.Attack), decay = Math.Max(0.001, instrument.Decay);
        double sustain = Math.Clamp(instrument.Sustain, 0, 1), release = Math.Max(0.005, instrument.Release);
        int total = (int)((gate + release) * _rate);
        double baseFrequency = MusicTheory.Frequency(pitch);
        double phase1 = 0, phase2 = 0, fmPhase = 0;
        double ratio2 = Math.Pow(2, instrument.Octave2 + instrument.DetuneCents / 1200.0);
        uint noise = 0x9E3779B9u ^ (uint)(pitch * 7919 + start);
        double low = 0, band = 0;
        double resonance = Math.Clamp(instrument.Resonance, 0, 0.95);
        double releaseLevel = 0;
        for (int i = 0; i < total; i++)
        {
            double t = i / (double)_rate;
            double env;
            if (t < gate)
            {
                env = t < attack ? t / attack : t < attack + decay ? 1 - (1 - sustain) * (t - attack) / decay : sustain;
                releaseLevel = env;
            }
            else env = releaseLevel * Math.Max(0, 1 - (t - gate) / release);
            if (env <= 0 && t >= gate) break;

            double slide = instrument.SlideSemitones != 0 && t < instrument.SlideTime
                ? instrument.SlideSemitones * (1 - t / Math.Max(0.001, instrument.SlideTime)) : 0;
            double vibrato = instrument.VibratoCents > 0 && t > 0.12
                ? instrument.VibratoCents / 100.0 * Math.Sin(2 * Math.PI * instrument.VibratoHz * t) * Math.Min(1, (t - 0.12) / 0.2) : 0;
            double frequency = baseFrequency * Math.Pow(2, (slide + vibrato) / 12.0);
            double dt = frequency / _rate;

            double sample;
            if (instrument.Wave == Waveform.Fm)
            {
                fmPhase = (fmPhase + dt * instrument.FmRatio) % 1;
                sample = Math.Sin(2 * Math.PI * phase1 + instrument.FmDepth * (0.3 + 0.7 * env) * Math.Sin(2 * Math.PI * fmPhase));
            }
            else sample = Osc(instrument.Wave, phase1, dt, ref noise);
            if (instrument.Mix2 > 0)
                sample = sample * (1 - instrument.Mix2 * 0.5) + Osc(instrument.Wave2, phase2, dt * ratio2, ref noise) * instrument.Mix2 * 0.5;
            phase1 = (phase1 + dt) % 1;
            phase2 = (phase2 + dt * ratio2) % 1;

            if (instrument.Cutoff < 19_000 || instrument.FilterEnvelope > 0)
            {
                double cutoff = instrument.Cutoff + instrument.FilterEnvelope * env * 8000;
                double f = 2 * Math.Sin(Math.PI * Math.Min(cutoff, _rate / 6.5) / _rate);
                double q = 1 - resonance;
                low += f * band;
                double high = sample - low - q * band;
                band += f * high;
                sample = low;
            }
            yield return (float)(sample * env * velocity);
        }
    }

    // ---------- Drums ----------

    private IEnumerable<float> Drum(int start, int pitch, float velocity)
    {
        uint noise = 0x2545F491u ^ (uint)(pitch * 31 + start);
        double phase = 0, hp = 0, lastNoise = 0;
        (double length, Func<double, double, double, double> sound) = pitch switch
        {
            36 or 35 => (0.45, (Func<double, double, double, double>)((t, n, ph) => Math.Sin(2 * Math.PI * ph) * Math.Exp(-t * 9) + n * 0.05 * Math.Exp(-t * 80))),
            38 or 40 => (0.25, (t, n, ph) => n * 0.7 * Math.Exp(-t * 18) + Math.Sin(2 * Math.PI * ph) * 0.35 * Math.Exp(-t * 25)),
            39 => (0.3, (t, n, _) => n * 0.8 * (Math.Exp(-((t % 0.012) * 300)) * (t < 0.036 ? 1 : 0) + Math.Exp(-(t - 0.036) * 20) * (t >= 0.036 ? 1 : 0))),
            42 or 44 => (0.07, (t, n, _) => n * 0.45 * Math.Exp(-t * 60)),
            46 => (0.4, (t, n, _) => n * 0.4 * Math.Exp(-t * 8)),
            49 or 57 => (1.4, (t, n, _) => n * 0.45 * Math.Exp(-t * 2.8)),
            _ => (0.35, (t, n, ph) => Math.Sin(2 * Math.PI * ph) * Math.Exp(-t * 10)),
        };
        int frames = (int)(length * _rate);
        bool highPassed = pitch is 42 or 44 or 46 or 49 or 57 or 38 or 40 or 39;
        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)_rate;
            double frequency = pitch switch
            {
                36 or 35 => 45 + 110 * Math.Exp(-t * 30),
                38 or 40 => 185,
                _ => 80 + 60 * Math.Exp(-t * 20),
            };
            phase = (phase + frequency / _rate) % 1;
            noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
            double n = noise / (double)uint.MaxValue * 2 - 1;
            if (highPassed) { hp = 0.92 * (hp + n - lastNoise); lastNoise = n; n = hp; }
            yield return (float)(sound(t, n, phase) * velocity);
        }
    }

}
