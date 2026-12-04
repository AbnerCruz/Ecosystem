using System.Diagnostics;
using System.Runtime.InteropServices;
using UiDispatcher = Avalonia.Threading.Dispatcher;
using Lunet.Runtime.Audio;
using SDL;
using static SDL.SDL3;

namespace Lunet.Desktop;

/// <summary>Desktop Studio transport over SDL's native audio stream. The UI thread owns the transport.</summary>
internal sealed class DesktopWavPlayer(Action<string> report) : IDisposable
{
    private CancellationTokenSource? _current;
    private Task _playback = Task.CompletedTask;
    private bool _initialized, _disposed;
    public bool IsActive => _current is { IsCancellationRequested: false } && !_playback.IsCompleted;

    public void Play(byte[] wav) => Start(() => new MemoryStream(wav, writable: false), null);

    public bool PlayFile(string path) => Start(() => File.OpenRead(path), path);

    private bool Start(Func<Stream> open, string? ownedPath)
    {
        if (_disposed) return false;
        Stop();
        try
        {
            if (!_initialized)
            {
                if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO)) throw AudioError();
                _initialized = true;
            }
        }
        catch (Exception e) when (e is IOException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            report("Não foi possível iniciar o áudio desktop: " + e.Message);
            return false;
        }

        var previous = _playback;
        var cancellation = new CancellationTokenSource();
        _current = cancellation;
        var token = cancellation.Token;
        _playback = Task.Run(async () =>
        {
            try
            {
                await previous.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                using var source = open();
                using var pcm = PcmWaveStream.TryRead(source) ?? throw new InvalidDataException("WAV PCM de 8 ou 16 bits esperado.");
                PlayPcm(pcm, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e)
            {
                UiDispatcher.UIThread.Post(() =>
                {
                    if (!_disposed && ReferenceEquals(_current, cancellation) && !token.IsCancellationRequested)
                        report("Não foi possível tocar o áudio: " + e.Message);
                });
            }
            finally
            {
                try { if (ownedPath is not null) File.Delete(ownedPath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                UiDispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(_current, cancellation)) _current = null;
                    cancellation.Dispose();
                });
            }
        });
        return true;
    }

    public void Stop() => _current?.Cancel();

    private static unsafe void PlayPcm(PcmWaveStream pcm, CancellationToken token)
    {
        var spec = new SDL_AudioSpec
        {
            format = pcm.BitsPerSample == 8 ? SDL_AudioFormat.SDL_AUDIO_U8 : SDL_AudioFormat.SDL_AUDIO_S16LE,
            channels = pcm.Channels,
            freq = pcm.SampleRate,
        };
        var stream = SDL_OpenAudioDeviceStream(SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &spec, null, IntPtr.Zero);
        if (stream is null) throw AudioError();
        try
        {
            int queueTarget = pcm.SampleRate * pcm.FrameBytes / 10;
            var buffer = new byte[8192];
            bool started = false;
            for (int count; (count = pcm.Read(buffer, loop: false)) > 0;)
            {
                token.ThrowIfCancellationRequested();
                if (started) WaitForQueue(stream, queueTarget, token);
                fixed (byte* data = buffer)
                    if (!SDL_PutAudioStreamData(stream, (IntPtr)data, count)) throw AudioError();
                if (!started && QueuedBytes(stream) >= queueTarget)
                {
                    if (!SDL_ResumeAudioStreamDevice(stream)) throw AudioError();
                    started = true;
                }
            }

            if (!SDL_FlushAudioStream(stream)) throw AudioError();
            if (!started && !SDL_ResumeAudioStreamDevice(stream)) throw AudioError();
            WaitForQueue(stream, 0, token);

            // Once SDL consumes the input, two device buffers allow the final mixed frames to play.
            SDL_AudioSpec deviceFormat;
            int deviceFrames;
            if (SDL_GetAudioDeviceFormat(SDL_GetAudioStreamDevice(stream), &deviceFormat, &deviceFrames) && deviceFormat.freq > 0 && deviceFrames > 0)
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2.0 * deviceFrames / deviceFormat.freq));
        }
        finally { SDL_DestroyAudioStream(stream); }
    }

    private static unsafe void WaitForQueue(SDL_AudioStream* stream, int target, CancellationToken token)
    {
        long progress = Stopwatch.GetTimestamp();
        int previous = int.MaxValue;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int queued = QueuedBytes(stream);
            if (queued <= target) return;
            if (queued < previous) progress = Stopwatch.GetTimestamp();
            else if (Stopwatch.GetElapsedTime(progress) > TimeSpan.FromSeconds(5))
                throw new IOException("O dispositivo de áudio parou de consumir amostras.");
            previous = queued;
            token.WaitHandle.WaitOne(5);
        }
    }

    private static unsafe int QueuedBytes(SDL_AudioStream* stream)
    {
        int queued = SDL_GetAudioStreamQueued(stream);
        return queued >= 0 ? queued : throw AudioError();
    }

    private static unsafe IOException AudioError() =>
        new(Marshal.PtrToStringUTF8((IntPtr)Unsafe_SDL_GetError()) ?? "Erro no dispositivo SDL.");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _playback.GetAwaiter().GetResult();
        if (_initialized) SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
    }
}
