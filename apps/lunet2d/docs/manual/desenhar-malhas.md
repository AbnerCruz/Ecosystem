# Desenhe malhas com câmera e profundidade

No Android, defina `"graphicsBackend": "wgpu"` em `lunet.json` e reabra o projeto. **Rodar** e o APK exportado usam essa escolha. O dispositivo precisa oferecer um adaptador compatível com Vulkan. `SupportsSpatialDrawing` indica se o backend ativo aceita malhas e profundidade.

Este exemplo cria um triângulo em coordenadas de mundo. Usa o mesmo jogo C# em que você pode desenhar sprites e carregar outros recursos.

```csharp full
using System.Numerics;
using Lunet;
using Lunet.Graphics;

public sealed class MeuTriangulo : Game
{
    private Mesh3D? _mesh;

    protected override void LoadContent()
    {
        if (!GraphicsDevice.SupportsSpatialDrawing) return;
        _mesh = GraphicsDevice.CreateMesh(
            [new(new(-0.7f, -0.5f, 0), Vector2.Zero, Color.Red.PackedRgba),
             new(new(0.7f, -0.5f, 0), Vector2.UnitX, Color.Green.PackedRgba),
             new(new(0, 0.7f, 0), Vector2.UnitY, Color.CornflowerBlue.PackedRgba)],
            [0u, 1u, 2u]);
    }

    protected override void Draw(GameTime time)
    {
        GraphicsDevice.Clear(Color.Black);
        if (_mesh is null) return;
        GraphicsDevice.ClearDepth();
        var aspect = GraphicsDevice.VirtualWidth / (float)GraphicsDevice.VirtualHeight;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(1, aspect, 0.1f, 30);
        var camera = new Camera3D(Matrix4x4.Identity, projection);
        var world = Matrix4x4.CreateRotationY((float)time.TotalSeconds) * Matrix4x4.CreateTranslation(0, 0, -2);
        GraphicsDevice.DrawMesh(_mesh, camera, world);
    }

    protected override void UnloadContent() => _mesh?.Dispose();
}
```

`Clear` limpa a cor e `ClearDepth` limpa a profundidade do alvo atual. Chame `ClearDepth` ao iniciar um novo desenho espacial que não precise reutilizar a profundidade anterior. O teste padrão deixa passar profundidades menores ou iguais e grava o resultado.

A malha aceita uma textura de qualquer origem do jogo que pertença ao mesmo dispositivo. Use `MeshDrawState` para controlar o descarte de faces, a amostragem e a mistura. Para compor com sprites, termine o lote anterior antes de desenhar a malha. Você pode começar outro lote após a malha, inclusive para desenhar a interface por cima dela.

[Carregue e desenhe um sprite](guide:desenhar-sprite)
