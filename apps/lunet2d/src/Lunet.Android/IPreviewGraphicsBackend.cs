using Lunet.Graphics;

namespace Lunet.Android;

/// <summary>Backend da superfície de jogo, com contadores consumidos pelo profiler Android.</summary>
internal interface IPreviewGraphicsBackend : IGraphicsBackend, IDisposable
{
    long EstimatedTextureBytes { get; }
    long PeakTextureBytes { get; }
    int LiveTextureCount { get; }
    int FrameDrawCalls { get; }
    int FrameTriangles { get; }
    void BeginProfileFrame();
    void EndProfileFrame();
}
