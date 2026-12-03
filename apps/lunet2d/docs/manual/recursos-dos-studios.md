# Use no jogo o que você criou nos Studios

Cada Studio grava um arquivo comum dentro de `Content/` do jogo, ou na área de criações quando você cria sem abrir um jogo. O jogo lê esse arquivo pelo `Content`, como qualquer outro recurso. Não existe cena, editor ou Studio dentro do APK: o código C# decide o que carregar, quando e como desenhar.

| Studio | Arquivo que grava | Como o jogo usa | Limites atuais |
|---|---|---|---|
| Sprite | `Textures/*.sprite.json` (fonte), `*.png` e `*.sprite-clips.json` | `Content.LoadTexture`, `Content.LoadSpriteClip(caminho, "clip")` | Camadas e clips são achatados no PNG exportado; a fonte guarda tudo. |
| Peças | `Modules/*.modules.json` → `*-montado.sprite.json` + PNG | Igual a um sprite: `LoadTexture` e `LoadSpriteClip` | A montagem lê sprites do próprio jogo. |
| Vetor | `Vectors/*.svg` → PNG | `Content.LoadTexture` | O SVG não carrega imagens nem fontes externas. |
| Atlas | `Atlases/*.atlaspack.json` → páginas PNG e `*.atlas-set.json` | `Content.LoadAtlasPages(caminho)` e as regiões por nome | Uma região maior que a página (com as margens) é recusada, não reduzida. |
| Mapa | `Data/*.tilemap.json` (troca com o Tiled) | `Content.LoadTileMap` | Camadas de tiles e colisão; um mapa do Tiled com objetos ou tiles animados é recusado na importação. |
| Animação | `Animations/*.animation.json` | `Content.LoadAnimationClip` e `Tracks[i].Sample(segundos)` | Trilhas de números, vetores e quaternions; não é animação esquelética. |
| Partículas | `Effects/*.particles.json` | `Content.LoadParticleEmitter(caminho, textura)` | Até 10.000 partículas por emissor. |
| Física | `Physics/*.physics.json` | `Content.LoadPhysicsBlueprint` e `Instantiate(mundo, origem)` | Box2D 2D; corpos, formas, sensores e juntas. |
| Interface | `Interface/*.interface.json` | `Content.LoadInterface`, `Arrange`, `Update(Input.Pointer, ...)`, `Draw` | Rótulos, botões e controles deslizantes; sem tema global. |
| Geometria | `Models/*.geometry.json` → `*.glb` | `Content.LoadStaticModel` com o backend wgpu | Modelo estático; arquivos com skins ou animações são recusados. |
| Shader e material | `Shaders/*.wgsl`, `Materials/*.material.json` | `Content.LoadGraphicsMaterial` com o backend wgpu | Exige um adaptador compatível com Vulkan. |
| Composição | `Compositions/*.composition.json` | `Content.LoadSpatialComposition` e `CreateCamera` | Desenha sprites, malhas e mapas no mesmo espaço; exige o backend wgpu. |
| Som e Música | `Audio/*.sfx.json`, `*.song.json` → `.wav` | `Content.LoadSound`, `Content.LoadMusic` | O jogo toca o WAV; a fonte fica para editar. |
| Dados | `Data/*.json` e o esquema | `Content.LoadJson<T>` com a classe gerada pelo Studio | Importa e exporta CSV. |

Recursos do grupo espacial (Geometria, Shader e Composição) dependem de `"graphicsBackend": "wgpu"` em `lunet.json`. Teste `GraphicsDevice.SupportsProgrammableDrawing` antes de carregá-los, como no exemplo, para o jogo continuar rodando no GLES.

## Um jogo que usa vários Studios

O jogo abaixo carrega um sprite, um efeito de partículas, uma interface, uma animação e um som. Toque no botão `play` da interface para soltar uma explosão e tocar o som.

```csharp full
using System;
using System.Numerics;
using Lunet;
using Lunet.Audio;
using Lunet.Content;
using Lunet.Graphics;

public sealed class MeusRecursos : Game
{
    private SpriteBatch _batch = null!;
    private Texture2D _heroi = null!;
    private ParticleEmitter _fogo = null!;
    private Lunet.UI.InterfaceLayout _hud = null!;
    private AnimationClip _porta = null!;
    private SoundEffect _som = null!;
    private double _tempo;

    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);
        _heroi = Content.LoadTexture("Textures/hero.png", TextureFilter.Point);
        _fogo = Content.LoadParticleEmitter("Effects/fogo.particles.json", Texture2D.CreateCircle(GraphicsDevice, 8, Color.White));
        _hud = Content.LoadInterface("Interface/menu.interface.json");
        _porta = Content.LoadAnimationClip("Animations/door.animation.json");
        _som = Content.LoadSound("Audio/beep.wav");
    }

    protected override void Update(GameTime time)
    {
        _tempo += time.DeltaSeconds;
        _fogo.Update(time.DeltaSeconds);
        _hud.Arrange(GraphicsDevice.SafeArea);
        _hud.Update(Input.Pointer, (id, _) =>
        {
            if (id != "play") return;
            _fogo.Burst(40, new Vector2(GraphicsDevice.VirtualWidth / 2f, GraphicsDevice.VirtualHeight / 2f));
            _som.Play();
        });
    }

    protected override void Draw(GameTime time)
    {
        GraphicsDevice.Clear(Color.Black);
        float altura = _porta.Tracks[0].Sample(_porta.LocalTime(_tempo)).X;
        _batch.Begin();
        _batch.Draw(_heroi, new Vector2(40, 200 - altura * 40), Color.White);
        _fogo.Draw(_batch);
        _hud.Draw(_batch);
        _batch.End();
    }
}
```

## Quando um arquivo falha

- O `Content` lança uma exceção com o caminho e o motivo, e o erro aparece em **Problemas** com a linha do `Game.cs`.
- Um arquivo de versão mais nova que o Lunet instalado é recusado, nunca lido pela metade.
- Editar um recurso no jogo não muda a Biblioteca. Publicar uma nova versão é uma ação separada, e outros jogos continuam com a cópia que já têm.
