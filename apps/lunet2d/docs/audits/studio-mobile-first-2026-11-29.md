# Continuação de LUNET-547 e LUNET-548

A integração local partiu da main `f7ef4afbfbd2faac39e3db129c8bc76f5c731333` e reuniu os históricos dos rascunhos [#1071](https://github.com/AbnerCruz/Ecosystem/pull/1071), [#1072](https://github.com/AbnerCruz/Ecosystem/pull/1072) e [#1073](https://github.com/AbnerCruz/Ecosystem/pull/1073). Os heads anteriores permanecem disponíveis em suas branches.

- O Data Studio global e de projeto permite exportar CSV e importar um CSV validado como nova tabela. O seletor do sistema abre o arquivo, o esquema da tabela aberta fornece os tipos e o workspace grava dados e esquema juntos. Entradas inválidas preservam a tabela. O [RFC 4180](https://www.rfc-editor.org/rfc/rfc4180) orientou aspas, CRLF e número de campos. O leitor aceita também cabeçalhos delimitados por ponto e vírgula e decimais com vírgula. A implementação do [provedor Android no Avalonia 12.1.3](https://github.com/AvaloniaUI/Avalonia/tree/12.1.3/src/Android/Avalonia.Android/Platform/Storage) encaminha os streams ao ContentResolver.
- A lista de dados cria os cartões visíveis conforme a rolagem. Um teste headless com 10.000 registros confere a janela de cartões e abre o último registro. A barra de ações quebra linha conforme o espaço disponível.
- Após a pinça, o dedo restante continua o deslocamento do canvas ampliado sem iniciar uma edição. Mouse com botão central usa o mesmo deslocamento.
- O filtro de Data Studio em Debug registrou cinco falhas novas antes da correção e 14 testes aprovados depois. O filtro do canvas registrou dois testes aprovados. A consistência do Ecosystem registrou 22 checks aprovados. O comando do Lunet Desktop `--screens` gerou 114 PNGs headless, incluindo o Data Studio em largura compacta e expandida.
- O [CI Android da fundação anterior](https://github.com/AbnerCruz/Ecosystem/actions/runs/46219012344) aprovou as jornadas existentes e gerou um APK de CI. As [capturas Android da prova Vulkan](https://github.com/AbnerCruz/Ecosystem/actions/runs/46195824509/artifacts/15283148905) mostram apresentação, resize e retorno no emulador. O renderer do jogo continua GLES. A [captura Android de UI](https://github.com/AbnerCruz/Ecosystem/actions/runs/46219012391/artifacts/15293681162) também é do PR gráfico anterior.

A inspeção do frontend GLSL confirmou um requisito pendente da integração gráfica. O adaptador C do [wgpu-native fixado](https://github.com/gfx-rs/wgpu-native/blob/6aed50955d934ac36049ba8d002034841633ae02/src/conv.rs#L728) passa o código GLSL ao Naga 29.0.3. O [parser dessa versão](https://docs.rs/crate/naga/29.0.3/source/src/front/glsl/parser.rs) aceita as versões 440, 450 e 460 e o perfil core. O preâmbulo legado do Lunet usa GLSL ES 300. A prova de WGSL no emulador ainda deixa em aberto a compatibilidade de fonte e bindings legados.

O aceite da missão continua aberto. Faltam o backend espacial em produção, a integração das ferramentas espaciais e demais jornadas completas do Studio, os benchmarks comparativos, a validação da integração em emulador e a release oficial. DEVICE segue pendente de execução em aparelho.

## Síntese em blocos e WAV

A retomada partiu de `1247c17b`. O renderizador do Music Studio mantém as vozes, linhas de atraso e filtros entre os blocos. A ordem de soma das notas segue o documento. A saída em arquivo usa PCM16 com cabeçalho RIFF atualizado após a renderização e marcador de loop quando aplicável. O Android entrega o arquivo renderizado ao MediaPlayer. O mesmo caminho sintetiza a exportação durante **Salvar e voltar**.

O salvamento prepara o WAV em arquivo temporário e grava a fonte e o derivado com o journal existente. O workspace faz cópias e verifica a recuperação por streams no disco e no SAF. O usuário pode cancelar a síntese até o ponto de publicação do par.

A suíte focada passou com 62 testes. A composição de 200 segundos foi escrita a 44.100 Hz com menos de 8 MiB de alocações gerenciadas na thread de mistura no teste. A suíte também compara os bytes dos blocos de 31, 257 e 8.192 frames, valida o cancelamento e confirma que sair do Studio impede a entrega tardia ao player.

A comparação local com o PCM produzido no commit de partida foi idêntica para a fixture a 8 kHz com swing, eco e reverb. SHA-256 sem loop `6fd38da545d75af191c1923c9d93802d927298730fb230eb3d5c60c1fac7c4b2`. Com loop `abf510129851fd2894b0c7a3efd6c5a0e6ee596b6dc303dfc9fca0244e6d059b`. Loops mais curtos que a cauda acumulam o retorno módulo a duração do loop. O custo de uma prévia em arquivo ainda inclui preparar o WAV antes de iniciar o transporte.

A extração de síntese e os estados de voz foram confrontados com o [sintetizador original do BeepBox](https://github.com/johnnesky/beepbox/blob/355e510099d230d066d95074c16d748d59fe054c/synth/synth.ts). O formato do contêiner segue a documentação [RIFF/WAVE](https://learn.microsoft.com/en-us/windows/win32/xaudio2/resource-interchange-file-format--riff-). O gate DEVICE e os demais critérios da missão continuam abertos.

O transporte Desktop usa ppy.SDL3-CS 2026.1002.1 exclusivamente no projeto desktop. O [binding fixado](https://github.com/ppy/SDL3-CS/tree/442a5a2346600f574f654e95a12d6bf4305a4732) e a [implementação SDL](https://github.com/libsdl-org/SDL/tree/ea7a2dabfd1ab6b0a5720568ffd207f5825e47f1) foram consultados para início, fila, flush e destruição do stream. O leitor PCM usado pelo Android foi movido para Lunet.Runtime, compartilhado sem dependência SDL no Android. As licenças acompanham o Desktop.

No Linux, a janela real do Lunet a 412 × 915 entregou 4.252.732 bytes não nulos à captura ALSA. A exportação pela interface salvou PCM16 estéreo a 44.100 Hz e 1.076.339 frames, no WAV com SHA-256 `075bc69a1f49a43c651d2878dc7606156879692d391bd147d4aa7f8af063e21b`. O Linux usou uma saída de captura em arquivo. A reprodução em dispositivo físico e o transporte interativo no Windows e macOS permanecem sem verificação.

No Android, o MediaPlayer solicita foco após preparar e libera o foco ao parar, terminar ou sair. Um callback que perde o foco só pode parar a geração que o originou.

A captura Android da primeira execução mostrou os rótulos do transporte cortados a 320 px. O teste da casca reproduziu `Padrão` com 52 DIP de texto a partir de x=44 em um botão de 91 DIP. Os três rótulos passam a usar todo o espaço necessário, com alvos de 52 DIP. O teste de layout verifica as três ações nessa largura.

Em Linux, uma segunda execução nativa usou a saída SDL de captura cadenciada. A saída do padrão cresceu de 45.056 para 135.168 bytes e permaneceu em 135.168 bytes após **Parar**. Na reprodução inteira, os primeiros 1.024 frames foram silêncio de saída. Os 27.648 frames seguintes conferiram com as amostras PCM16 do WAV salvo. Essa medição não inclui alto-falantes físicos.

## Retomada de 02/12/2026 (Claude, PR #1074)

O Codex parou em `f8a630a`. A retomada continuou na mesma branch, sem reset nem force-push.

| Achado | Correção | Evidência |
|---|---|---|
| Animação, Peças, Atlas e Composição não tinham teste de interface | Jornadas pela própria tela: criar, editar, salvar, reabrir e consumir pelo `ContentManager` | `StudioJourneyTests` (4) |
| A auditoria UX12 não cobria nenhum Studio | Cobre os 15. `ComboBox` e `CheckBox` subiram de 32 dp para 48 dp; as amostras de cor (28 a 36 dp) ganharam área de toque de 48 dp, com o mesmo círculo; os tiles do mapa passaram a 48 dp | `StudioAccessibilityTests` (2) |
| Os Studios de formulário tinham título solto, botões encostados na borda e campos só com placeholder | `LunetUi.StudioHeader` em nove Studios, margem lateral e o nome do campo visível acima do valor | Capturas headless a 412 dp, antes e depois |
| No editor escuro, o JSON escondia dois-pontos e vírgulas, e o XML ficava em azul-escuro | `CodeSurface.JsonHighlighting` e `XmlHighlighting` com a paleta do C# | Captura da Física |
| Sem a biblioteca wgpu, Geometria e Composição mostravam a lista de caminhos do carregador nativo | Uma frase, e a edição continua | Captura da Geometria |
| O Vetor cortava os campos de 56 dp | Área de ferramentas comporta duas linhas | Captura do Vetor |
| A Composição abria com a prévia preta | Renderiza a câmera ao abrir | — |
| A jornada integrada não consumia partículas nem som | O jogo C# carrega os dois | `ProjectJourneyTests` |
| Faltava manual de como o jogo usa cada Studio | `docs/manual/recursos-dos-studios.md`, com exemplo completo compilado | `ManualF5Tests` |

Verificado e sem mudança:
- O `SpriteBatch` não aloca com 10.000 sprites, ordenados ou não, com uma ou duas texturas.
- O laço do jogo não aloca por quadro. Isso virou `GameLoopAllocationTests`.
- Abrir e fechar os Studios 20 vezes não mostrou vazamento próprio. Até um controle trivial fica retido pelo harness headless, então a medida só serve como comparação.

Suíte completa: 1.530 testes, Debug. Nada foi testado no aparelho.
