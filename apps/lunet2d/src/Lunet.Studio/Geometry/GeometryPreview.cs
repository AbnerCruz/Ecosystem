using System.Numerics;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Runtime.Graphics;

namespace Lunet.Studio.Geometry;

public sealed record GeometryFrame(int Width, int Height, byte[] Rgba);

/// <summary>Renders the authored document using the same runtime device as a game. GPU work stays on the worker thread.</summary>
public sealed class GeometryPreview : IDisposable
{
    private sealed record Request(GeometryDocument Document, Camera3D Camera, int Width, int Height, long Sequence);
    private readonly object _gate = new();
    private readonly AutoResetEvent _updated = new(false);
    private readonly Thread _worker;
    private readonly Action<long, GeometryFrame> _received;
    private readonly Action<long, string> _failed;
    private Request? _latest;
    private bool _closed;

    public GeometryPreview(Action<long, GeometryFrame> received, Action<long, string> failed)
    {
        _received = received;
        _failed = failed;
        _worker = new Thread(Work) { IsBackground = true, Name = "Lunet Geometry" };
        _worker.Start();
    }

    public void Render(GeometryDocument document, Camera3D camera, int width, int height, long sequence)
    {
        lock (_gate)
        {
            if (_closed) return;
            _latest = new Request(document, camera, width, height, sequence);
            _updated.Set();
        }
    }

    private void Work()
    {
        WgpuGraphicsBackend? backend = null;
        GraphicsDevice? graphics = null;
        StaticModel? model = null;
        GeometryDocument? uploaded = null;
        try
        {
            while (_updated.WaitOne())
            {
                Request? request;
                lock (_gate)
                {
                    if (_closed) return;
                    request = _latest;
                    _latest = null;
                }
                if (request is null) continue;
                try
                {
                    backend ??= new WgpuGraphicsBackend();
                    graphics ??= new GraphicsDevice(backend, request.Width, request.Height);
                    backend.Resize(request.Width, request.Height);
                    if (graphics.VirtualWidth != request.Width || graphics.VirtualHeight != request.Height)
                        graphics.SetVirtualResolution(request.Width, request.Height);
                    graphics.Resize(request.Width, request.Height);

                    if (!ReferenceEquals(uploaded, request.Document))
                    {
                        var next = new StaticModel(graphics, request.Document.BuildModel());
                        model?.Dispose();
                        model = next;
                        uploaded = request.Document;
                    }

                    if (!backend.BeginFrame()) throw new InvalidOperationException("O dispositivo não abriu o quadro.");
                    try
                    {
                        graphics.Clear(new Color(23, 27, 36));
                        graphics.ClearDepth();
                        model!.Draw(request.Camera, Matrix4x4.Identity);
                    }
                    finally { backend.EndFrame(true); }
                    byte[] pixels = new byte[checked(request.Width * request.Height * 4)];
                    backend.CopyScreenRgba(pixels);
                    _received(request.Sequence, new GeometryFrame(request.Width, request.Height, pixels));
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
                    BadImageFormatException or InvalidOperationException or InvalidDataException or IOException or ArgumentException or NotSupportedException)
                {
                    // A missing native library is the environment, not the model: say it in one line, not the loader's
                    // list of probed paths. The model is still edited and saved; only the picture is missing.
                    _failed(request.Sequence, ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                        ? "Prévia Vulkan indisponível neste ambiente (biblioteca wgpu ausente). A geometria continua editável e é salva normalmente."
                        : "Prévia Vulkan indisponível: " + FirstLine(ex.Message));
                }
            }
        }
        finally
        {
            model?.Dispose();
            graphics?.ReleaseResources();
            backend?.Dispose();
            _updated.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            _latest = null;
            _updated.Set();
        }
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', 2)[0].Trim();
        return line.Length > 200 ? line[..200] + "…" : line;
    }
}
