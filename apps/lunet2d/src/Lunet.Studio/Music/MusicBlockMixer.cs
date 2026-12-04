using System.Buffers.Binary;

namespace Lunet.Studio.Music;

public sealed partial class MusicRenderer
{
    private const int BlockFrames = 2048;

    /// <summary>Writes PCM16 stereo into a seekable stream without retaining the arrangement in memory.</summary>
    /// <remarks>The caller owns the stream and should stage the output until this method succeeds.</remarks>
    public void WriteWav(Stream destination, MusicSong song, int? onlyPattern = null,
        CancellationToken cancellationToken = default, int blockFrames = BlockFrames)
    {
        if (!destination.CanSeek || !destination.CanWrite)
            throw new ArgumentException("O destino WAV precisa aceitar escrita e posicionamento.", nameof(destination));
        if (blockFrames is < 1 or > 8192) throw new ArgumentOutOfRangeException(nameof(blockFrames));

        var session = new Arrangement(song, onlyPattern, _rate);
        cancellationToken.ThrowIfCancellationRequested();
        long origin = destination.Position;
        using var writer = new BinaryWriter(destination, System.Text.Encoding.UTF8, leaveOpen: true);
        WavEncoder.WriteHeader(writer, session.LoopFrames, 2, _rate, session.LoopFrames != 0);
        long dataStart = destination.Position;
        var pcm = new byte[blockFrames * 4];
        int frames = Mix(session, blockFrames, cancellationToken, (_, samples, count) =>
        {
            for (int i = 0; i < count * 2; i++)
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), WavEncoder.Quantize(samples[i]));
            destination.Write(pcm, 0, count * 4);
        });

        long end = dataStart + frames * 4L;
        destination.SetLength(end);
        destination.Position = origin;
        WavEncoder.WriteHeader(writer, frames, 2, _rate, session.LoopFrames != 0);
        destination.Position = end;
    }

    private sealed class Arrangement
    {
        public MusicSong Song { get; }
        public int[] Order { get; }
        public int Frames { get; }
        public int LoopFrames { get; }

        public Arrangement(MusicSong song, int? onlyPattern, int rate)
        {
            song.Validate();
            Song = song;
            if (onlyPattern is { } pattern && (uint)pattern >= (uint)song.Patterns.Count)
                throw new ArgumentOutOfRangeException(nameof(onlyPattern));
            Order = onlyPattern is { } selected ? [selected] : song.Order.ToArray();
            if (Order.Length == 0) return;
            double duration = Order.Sum(i => song.Patterns[i].Steps) * song.SecondsPerStep;
            const double effectTail = 2.5;
            Frames = (int)Math.Ceiling((duration + effectTail) * rate);
            LoopFrames = song.Loop && onlyPattern is null ? (int)Math.Round(duration * rate) : 0;
        }
    }

    private int Mix(Arrangement arrangement, int blockFrames, CancellationToken token, Action<int, float[], int> consume)
    {
        if (arrangement.Frames == 0) return 0;
        int loop = arrangement.LoopFrames;
        float[] tail = new float[loop == 0 ? 0 : 2 * Math.Min(loop, arrangement.Frames - loop)];
        if (loop != 0)
        {
            // The prefix cannot be published until the tail has been mixed and its final silence trimmed.
            var rawTail = new float[(arrangement.Frames - loop) * 2];
            int last = -1;
            MixRaw(arrangement, blockFrames, arrangement.Frames, token, (start, samples, count) =>
            {
                for (int i = Math.Max(0, loop - start); i < count; i++)
                {
                    int frame = start + i - loop;
                    float left = samples[i * 2], right = samples[i * 2 + 1];
                    rawTail[frame * 2] = left;
                    rawTail[frame * 2 + 1] = right;
                    if (!(Math.Abs(left) < 1e-4f && Math.Abs(right) < 1e-4f)) last = frame;
                }
            });
            for (int frame = 0; frame <= last; frame++)
            {
                int target = frame % loop * 2;
                tail[target] += rawTail[frame * 2];
                tail[target + 1] += rawTail[frame * 2 + 1];
            }
        }

        int lastAudible = 0;
        float master = Math.Clamp(arrangement.Song.MasterVolume, 0, 1.5f);
        MixRaw(arrangement, blockFrames, loop == 0 ? arrangement.Frames : loop, token, (start, samples, count) =>
        {
            for (int i = 0; i < count; i++)
            {
                int index = i * 2;
                int frame = start + i;
                float left = samples[index], right = samples[index + 1];
                if (frame < tail.Length / 2)
                {
                    left += tail[frame * 2];
                    right += tail[frame * 2 + 1];
                }
                if (!(Math.Abs(left) < 1e-4f && Math.Abs(right) < 1e-4f)) lastAudible = frame;
                samples[index] = SoftClip(left * master);
                samples[index + 1] = SoftClip(right * master);
            }
            consume(start, samples, count);
        });
        token.ThrowIfCancellationRequested();
        return loop == 0 ? lastAudible + 1 : loop;
    }

    private void MixRaw(Arrangement arrangement, int blockFrames, int totalFrames, CancellationToken token,
        Action<int, float[], int> consume)
    {
        var song = arrangement.Song;
        bool solo = song.Tracks.Any(track => track.Solo);
        var tracks = song.Tracks.Select((track, index) => (Track: track, Index: index))
            .Where(entry => !entry.Track.Muted && (!solo || entry.Track.Solo)).ToArray();
        long echoBytes = tracks.Sum(entry => sizeof(float) * (long)EchoFrames(arrangement, entry.Track));
        if (echoBytes > _memoryBudgetBytes)
            throw new InvalidDataException("Os tempos de eco ultrapassam a memória de áudio disponível.");
        var strips = tracks.Select(entry => new MixerStrip(this, arrangement, entry.Track, entry.Index)).ToArray();

        bool hasReverb = strips.Any(strip => strip.HasReverb);
        var reverbLeft = hasReverb ? new Room(_rate, 0) : null;
        var reverbRight = hasReverb ? new Room(_rate, 23) : null;
        var samples = new float[blockFrames * 2];
        var dry = new float[blockFrames];
        var roomInput = new float[blockFrames];
        try
        {
            for (int start = 0; start < totalFrames; start += blockFrames)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(blockFrames, totalFrames - start);
                Array.Clear(samples, 0, count * 2);
                Array.Clear(roomInput, 0, count);
                foreach (var strip in strips)
                    strip.Mix(start, count, dry, samples, roomInput);

                if (reverbLeft is not null && reverbRight is not null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        samples[i * 2] += reverbLeft.Process(roomInput[i]);
                        samples[i * 2 + 1] += reverbRight.Process(roomInput[i]);
                    }
                }
                consume(start, samples, count);
            }
        }
        finally
        {
            foreach (var strip in strips) strip.Dispose();
        }
    }

    private int EchoFrames(Arrangement arrangement, MusicTrack track)
    {
        double delay = Math.Max(1, track.EchoSteps) * arrangement.Song.SecondsPerStep * _rate;
        return track.Echo > 0 && delay < arrangement.Frames ? (int)delay : 0;
    }

    private sealed record NoteEvent(int Frame, int Ordinal, MusicNote Note);

    private sealed class MixerStrip : IDisposable
    {
        private readonly MusicRenderer _renderer;
        private readonly MusicTrack _track;
        private readonly double _stepSeconds;
        private readonly float _leftGain, _rightGain, _reverbGain, _echoAmount, _echoFeedback;
        private readonly Delay _echo;
        private readonly IEnumerator<NoteEvent> _events;
        private bool _hasNext;
        private readonly List<(NoteEvent Event, IEnumerator<float> Samples)> _voices = [];

        public bool HasReverb => _reverbGain != 0;

        public MixerStrip(MusicRenderer renderer, Arrangement arrangement, MusicTrack track, int trackIndex)
        {
            _renderer = renderer;
            _track = track;
            _stepSeconds = arrangement.Song.SecondsPerStep;
            float gain = track.Volume * track.Instrument.Gain;
            double angle = (Math.Clamp(track.Pan, -1, 1) + 1) * Math.PI / 4;
            _leftGain = (float)Math.Cos(angle) * gain;
            _rightGain = (float)Math.Sin(angle) * gain;
            _reverbGain = Math.Clamp(track.Reverb, 0, 1) * gain;
            _echoAmount = Math.Clamp(track.Echo, 0, 1);
            _echoFeedback = 0.35f + _echoAmount * 0.3f;
            _echo = new Delay(renderer.EchoFrames(arrangement, track));
            _events = Events(arrangement, trackIndex, renderer._rate).GetEnumerator();
            _hasNext = _events.MoveNext();
        }

        private static IEnumerable<NoteEvent> Events(Arrangement arrangement, int track, int rate)
        {
            var song = arrangement.Song;
            var patterns = song.Patterns.Select(pattern => pattern.Notes.Select((note, index) => (Note: note, Index: index))
                .Where(entry => entry.Note.Track == track).OrderBy(entry => entry.Note.Step).ToArray()).ToArray();
            int offset = 0, ordinal = 0;
            foreach (int pattern in arrangement.Order)
            {
                foreach (var entry in patterns[pattern])
                {
                    int step = offset + entry.Note.Step;
                    double start = step * song.SecondsPerStep + (step % 2 == 1 ? song.Swing * song.SecondsPerStep : 0);
                    yield return new NoteEvent((int)(start * rate), ordinal + entry.Index, entry.Note);
                }
                offset += song.Patterns[pattern].Steps;
                ordinal += song.Patterns[pattern].Notes.Count;
            }
        }

        public void Mix(int start, int count, float[] dry, float[] samples, float[] roomInput)
        {
            Array.Clear(dry, 0, count);
            int existing = _voices.Count;
            while (_hasNext && _events.Current.Frame < start + count)
            {
                var ev = _events.Current;
                var note = ev.Note;
                double gate = Math.Max(0.02, note.Length * _stepSeconds - 0.004);
                var voice = _track.Instrument.Drums
                    ? _renderer.Drum(ev.Frame, note.Pitch, note.Velocity)
                    : _renderer.Voice(ev.Frame, gate, note.Pitch, note.Velocity, _track.Instrument);
                _voices.Add((ev, voice.GetEnumerator()));
                _hasNext = _events.MoveNext();
            }
            // A block may start notes in a different order from the document. Sum overlaps in document order.
            if (_voices.Count != existing)
                _voices.Sort(static (a, b) => a.Event.Ordinal.CompareTo(b.Event.Ordinal));
            int kept = 0;
            for (int i = 0; i < _voices.Count; i++)
            {
                var voice = _voices[i];
                int frame = Math.Max(0, voice.Event.Frame - start);
                while (frame < count && voice.Samples.MoveNext()) dry[frame++] += voice.Samples.Current;
                if (frame == count) _voices[kept++] = voice;
                else voice.Samples.Dispose();
            }
            _voices.RemoveRange(kept, _voices.Count - kept);

            for (int i = 0; i < count; i++)
            {
                var value = dry[i];
                if (_echo.Enabled)
                {
                    value += _echo.Read * _echoFeedback * _echoAmount;
                    _echo.Write(value);
                }
                if (value == 0) continue;
                samples[i * 2] += value * _leftGain;
                samples[i * 2 + 1] += value * _rightGain;
                roomInput[i] += value * _reverbGain;
            }
        }

        public void Dispose()
        {
            _events.Dispose();
            foreach (var voice in _voices) voice.Samples.Dispose();
        }
    }

    private sealed class Delay(int frames)
    {
        private readonly float[] _samples = new float[frames];
        private int _cursor;
        public bool Enabled => _samples.Length != 0;
        public float Read => _samples[_cursor];

        public void Write(float sample)
        {
            _samples[_cursor] = sample;
            if (++_cursor == _samples.Length) _cursor = 0;
        }
    }

    private sealed class Room(int rate, int spread)
    {
        private readonly Delay[] _combs = new[] { 1557, 1617, 1491, 1422 }
            .Select(size => new Delay(Math.Max(1, (int)((size + spread) * (rate / 44_100.0))))).ToArray();
        private readonly Delay[] _allPasses = new[] { 225, 556 }
            .Select(size => new Delay(Math.Max(1, (int)((size + spread / 2.0) * (rate / 44_100.0))))).ToArray();
        private readonly float[] _filter = new float[4];

        public float Process(float input)
        {
            float result = 0;
            for (int i = 0; i < _combs.Length; i++)
            {
                float sample = _combs[i].Read;
                _filter[i] = sample * 0.8f + _filter[i] * 0.2f;
                _combs[i].Write(input * 0.04f + _filter[i] * 0.84f);
                result += sample;
            }
            foreach (var delay in _allPasses)
            {
                float sample = delay.Read;
                delay.Write(result + sample * 0.5f);
                result = sample - result;
            }
            return result;
        }
    }
}
