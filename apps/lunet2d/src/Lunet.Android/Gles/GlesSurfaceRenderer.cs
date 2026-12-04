using Android.Opengl;
using Javax.Microedition.Khronos.Opengles;
using EGLConfig = Javax.Microedition.Khronos.Egl.EGLConfig;

namespace Lunet.Android.Gles;

/// <summary>Liga o contexto EGL e a thread do GLSurfaceView à sessão de jogo.</summary>
internal sealed class GlesSurfaceRenderer(PreviewRenderer renderer) : Java.Lang.Object, GLSurfaceView.IRenderer
{
    public void OnSurfaceCreated(IGL10? gl, EGLConfig? config) =>
        renderer.OpenGraphics(static () => new GlesBackend(), "o OpenGL ES 3.0");

    public void OnSurfaceChanged(IGL10? gl, int width, int height) => renderer.Resize(width, height);
    public void OnDrawFrame(IGL10? gl) => renderer.RenderFrame();
}
