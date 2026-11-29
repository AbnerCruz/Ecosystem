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

## Crie e reutilize no Studio de Geometria

Abra **Studios → Geometria** ou **Arte → Geometria** dentro de um projeto. Comece de uma malha vazia ou gere uma forma. Arraste para orbitar, use dois dedos para deslocar ou aproximar e toque na malha para selecionar. Alterne entre **Objetos**, **Vértices**, **Faces**, **UV** e **Materiais**. Use os campos numéricos para mover, girar e escalar. A opção **Seleção múltipla** permite juntar vértices para uma face, soldar vértices ou editar várias faces.

Em **Faces**, selecione uma face e use **Extrudir**. Informe a distância no mesmo painel. **Desfazer** e **Refazer** operam sobre a fonte, incluindo alterações de geometria e material. Em **UV**, a projeção e a transformação atuam sobre os vértices selecionados. Em **Materiais**, use cor, PNG, máscara ou mistura e aplique o material às faces selecionadas.

Salvar grava o par `Content/Models/*.geometry.json` e `*.glb` na mesma transação. Publique a fonte pela Biblioteca para copiar o par aos projetos. O jogo pode usar `Content.LoadStaticModel("Models/geometria-1.glb")` em `LoadContent` e chamar `modelo.Draw(camera, mundo)` entre `ClearDepth` e o lote de sprites da interface.

A importação estática aceita triângulos glTF 2.0, nós e hierarquia da cena padrão, UV0, normais, cores, materiais sem iluminação e PNG. Use GLB para transportar uma criação completa. Se um glTF referencia arquivos externos, coloque-os em `Content/Models` antes de abrir o importador. O código não busca URLs. O importador rejeita animações, skin, morph targets, recursos obrigatórios sem suporte e caminhos fora dessa pasta, preservando o arquivo de origem. A prévia exige Vulkan wgpu e informa falhas do dispositivo.

Os valores `virtualWidth`, `virtualHeight`, `updatesPerSecond` e `viewportScaling` de `lunet.json` inicializam o jogo. Uma atribuição explícita a `Configuration` no C# substitui o campo correspondente. Templates novos usam os valores do manifesto. Em projetos antigos, confira o método `Initialize` ao alterar o manifesto.
