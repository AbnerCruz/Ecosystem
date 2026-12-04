# graphics-bench — comparação GLES × wgpu/Vulkan (LUNET-547 §5.2)

Projeto Lunet comum, fora do Blank e da Home. O mesmo `Game.cs` roda nos dois backends; só muda
`"graphicsBackend"` em `lunet.json` (`"gles"` é o padrão atual, `"wgpu"` seleciona Vulkan).

## Cenários

Cada cenário faz 120 quadros de aquecimento e mede três janelas de 300 quadros.

| Cenário | Sprites | Ordenado | Texturas alternadas |
|---|---:|---|---|
| `100` | 100 | não | não |
| `2048` | 2048 | não | não |
| `2048-alt` | 2048 | não | sim |
| `2048-sorted` | 2048 | sim (Y) | não |
| `10000` | 10000 | não | não |
| `10000-alt-sorted` | 10000 | sim (Y) | sim |

Cada janela escreve uma linha no log:

```
BENCH backend=wgpu scenario=2048 sprites=2048 window=2 fps=59.9 p50=16.67 p95=17.10 p99=18.02 cpu_p95=1.84 gc0=0
```

- `p50/p95/p99`: intervalo entre quadros em ms.
- `cpu_p95`: tempo de CPU gasto em `Draw` em ms. Inclui a gravação do batch, mas não a espera pela GPU.
- `gc0`: coletas de geração 0 durante a janela. O caminho quente não deve alocar por sprite.

A detecção do backend usa `GraphicsDevice.SupportsProgrammableDrawing`, que só o Vulkan implementa.

## Roteiro no aparelho (DEVICE — executar no Moto G32 ou equivalente)

1. Na mesma versão do Lunet, importe esta pasta (ZIP) e confira que `lunet.json` tem `"graphicsBackend": "gles"`.
2. Antes de medir, deixe o aparelho em repouso por 5 min, com tela em brilho fixo, modo de economia desligado e sem carregador.
3. Rode o Preview ou Jogar até `BENCH done`. Copie o Console ou use `adb logcat -s Lunet.Gameplay`.
4. Troque para `"graphicsBackend": "wgpu"` e repita o passo 3. Depois repita GLES → wgpu mais uma vez, para ter duas séries de cada.
5. Registre modelo, Android, versão do Lunet, temperatura aproximada e as linhas `BENCH`.

Critério do relatório: regressão repetível acima de 10% no P95 em carga 2D equivalente exige investigação antes
de o wgpu virar padrão. Crash, corrupção visual ou ANR bloqueiam independentemente do FPS.

O teste `GraphicsBenchSampleTests` só prova que o projeto compila, percorre todos os cenários e reporta os
percentis no host de gravação. Ele não mede desempenho.
