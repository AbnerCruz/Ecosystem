# Changelog

## 0.0.1-dev.1000625 — Studios como ferramentas de criação (LUNET-548)

- Studios de viewport, linha do tempo e tela (revisão de UX de 02–03/12). Física, Composição, Interface e Geometria passam a ter a vista como área principal, com manipulação direta; o JSON vira um modo da mesma tela. O formato dos arquivos não muda.
  - Física: tocar seleciona pelo contorno, arrastar move o corpo, arrastar no vazio desloca a vista, pinça e roda dão zoom no ponto sob os dedos. Ícones criam corpos e formas; o inspetor recolhível edita tipo, formas e sensores; Elementos lista os corpos. Desfazer e refazer. A vista fica ancorada quando o painel abre.
  - Composição: o viewport mostra a composição pela câmera, com a prévia Vulkan quando existe e uma camada de edição projetada pela mesma câmera (rotulada como esquema sem Vulkan). Tocar seleciona e arrastar move no plano. A barra cria Sprite, Malha, Mapa e Grupo a partir dos recursos do jogo. O painel tem Propriedades, Hierarquia, Recursos, Câmera e Cena. Desfazer e refazer. O painel flutua sobre o viewport e não muda a proporção da câmera.
  - Animação: curvas e folha de chaves ocupam a tela, no mesmo eixo de tempo. O cursor é arrastado na régua; as chaves são losangos arrastáveis no tempo, e seus valores se arrastam na curva. Clip, trilhas, chave exata e eventos ficam num painel recolhível. `TimelineEditor.MoveKey` move a chave em um único passo de desfazer.
  - Interface: a tela renderizada pelo Framework ocupa a vista. Tocar seleciona o elemento; arrastar move o elemento ancorado ou reordena o elemento numa pilha. Os elementos entram por ferramentas de ícone. Propriedades e hierarquia ficam no painel; âncoras e margens em Avançado. "Testar toques" entrega o toque ao layout. `InterfacePreviewSession` ganhou Hit, SurfaceBounds, Set, Remove, Reorder, Offset e FreeId.
  - Partículas: a prévia ocupa o palco e o transporte flutua sobre ela. Arrastar a seta mira a emissão, a borda do cone muda a abertura e o centro move o emissor. Os controles saem da rolagem única e vão para um painel com Emissão, Movimento, Aparência e Modelos, cada um com o seu valor.
  - Geometria: a prévia continua sendo o `StaticModel` do runtime wgpu, a biblioteca gráfica de fato disponível. Como o material padrão desenha sem luz, o editor desenha por cima arestas (ligadas por padrão), grade do chão e gizmo de eixos. Objetos, Vértices, Faces, UV e Materiais são ferramentas de ícone; Enquadrar, vistas, perspectiva e arestas flutuam sobre a vista; as ações do modo ficam num painel que não redimensiona a câmera, com deslocamento de lente (lens shift) que mantém o modelo na parte visível. Sem a biblioteca wgpu, a prévia mostra uma frase, e a edição segue.
  - Sprite: preservado e refinado. Usa a barra de topo comum (desfazer, refazer e salvar sem sair, com estado salvo/não salvo), a ferramenta ativa fica marcada, os alvos têm 48 dp e os painéis flutuam sem redimensionar a tela.
  - Sem validação no aparelho desta revisão (DEVICE pendente). Testes headless e capturas não substituem o teste em aparelho.

## 0.0.1-dev.1000624 — Fundação gráfica espacial e Studios de autoria (LUNET-547/548)

- Backend wgpu/Vulkan opcional por projeto (`"graphicsBackend": "wgpu"` em `lunet.json`). O GLES continua padrão até a comparação no aparelho. Comandos agrupados num encoder, instancing, buffers, pipelines WGSL de vértice, fragmento e compute, stencil, alvos lineares/sRGB/HDR, malhas e profundidade, importação GLB estática e shaders GLSL legados compilados localmente.
- Studios de sprites (camadas e clips), geometria, composição, animação, shaders, física, vetor/SVG, atlas, peças, interface, partículas, tilemaps (Tiled), áudio em blocos com WAV e dados (CSV).
- Desempenho: o código dos jogos passa a ser compilado com otimização, no Preview, em Jogar e no APK exportado. Antes, o assembly Debug desligava as otimizações do JIT para o jogo inteiro. O APK do Lunet também passa a ser compilado em Release. Os números de linha dos erros continuam vindo do PDB.
- GLES no Android: os vértices vão direto para a memória nativa do buffer, sem copiar um array Java por chamada de desenho, e a projeção só é reenviada quando muda.
- Studios:
  - todos com alvos de toque de 48 dp e controles com nome para o leitor de tela;
  - os Studios de formulário ganham o cabeçalho comum (voltar, nome e arquivo, Salvar) e campos com o nome visível acima do valor;
  - JSON e SVG ficam legíveis no editor escuro;
  - quando a prévia Vulkan não está disponível, o aviso é uma frase;
  - a Composição mostra a câmera ao abrir.
- Benchmark reproduzível GLES × wgpu em `samples/graphics-bench`, executado também no emulador do CI.
- SPEC e ADR 0014: Lunet IDE é o produto; especialização 2D/2.5D sem restringir a capacidade; Lunet Engine é só conceito futuro.
- Sem validação no aparelho desta revisão (DEVICE pendente).

## 0.0.1-dev.1000622 — Interoperabilidade Point e Size

- Novos projetos no perfil Amplo recebem aliases Point e Size, sem importar Color ou RectangleF de System.Drawing. Projetos existentes continuam intactos.
- Conversões ToVector2 explícitas, construtores RectangleF mistos, Contains(Point) e Resize(Size); chamadas antigas continuam prioritárias. Testes de compilação e smoke APK incluídos; CI ainda não confirmado.

## 0.0.1-dev.1000621 — Estabilidade da IDE e Random no Framework

- A preparação da IA roda em segundo plano. A compilação e os diagnósticos pertencem ao jogo que recebeu o pedido, inclusive após trocar de projeto.
- O chat abre sob demanda as mensagens que entram na tela. O histórico antigo continua legível e cada nova troca é gravada separadamente, junto com as etapas e o texto já recebido.
- A IA reutiliza símbolos de arquivos intactos e reconhece edições externas pela comparação do conteúdo.
- A IDE confirma a gravação do arquivo separadamente da abertura da aba. Se a edição anterior estiver em conflito com o disco, o rascunho continua aberto para recuperação.
- O Android registra tempos locais de preparação, primeiro token quando o provedor oferece streaming, fila da interface e memória gerenciada.

- Framework: `Rng` e `VisualRng` disponíveis por jogo. Xoshiro256** com seed explícita ou automática, estado restaurável e fluxos derivados. A sequência muda em relação ao gerador anterior.
- Sorteios 2D, pesos, distribuições, embaralhamento e amostras. `RandomField` gera por coordenadas. O manual e o exemplo Moedas e sementes mostram o uso no jogo.

## 0.0.1-dev.1000619 — Chat da IDE expansível

- A IA abre em painel compacto. Expandir e reduzir mantêm a conversa e o rascunho.
- As etapas aparecem em um resumo que abre duração, resultado e falhas, inclusive após a execução.
- As respostas têm formatação Markdown, blocos de código com cópia e tabelas com rolagem horizontal.

## 0.0.1-dev.1000618 — IA respeita a lógica do programador

- Estudo: diagnóstico contextual e pistas progressivas; exemplos completos quando pedidos. Fazer: alterações localizadas e preservação de escolhas válidas.
- Recomendações de arquitetura não impõem reorganização. Testes de contrato de prompt adicionados; CI e avaliação com modelo real ainda não confirmados.

## 0.0.1-dev.1000617 — UX de arquivos da IDE

- Novo arquivo C# ou pasta solicita o nome antes de gravar; cancelamento não altera o projeto. A classe inicial usa o nome definitivo, com validação de identificador e colisões.
- Abas compactas com ícone, destaque de seleção e fechamento da aba ativa no celular; as ações do toque longo continuam disponíveis.
- Ações do explorador passam para lista vertical, com exclusão destacada e cancelável. Mais cor semântica na IDE, Home, Aprender, Studios e Ajustes.
- Framework: novos projetos recebem os 24 namespaces do perfil Amplo e `global using static Lunet.Context;` em Project/Imports.cs, editável. Projetos existentes permanecem intactos; Essencial continua disponível como alternativa no gerador. Templates avançados preservam imports locais necessários à troca de perfil. Para os nomes ambíguos de tipos e propriedades, use `Context.Timers` e `Context.Dispatcher`.
- Validação proposta: testes headless e jornada no emulador Android 13; resultados ainda não confirmados.

## 0.0.1-dev.1000616 — Salvamento da IDE e pasta Android

- O editor salva código e notas automaticamente, relê o que gravou e recupera rascunhos após uma interrupção. Se o arquivo tiver mudado fora do Lunet, o rascunho fica no editor e pode ser salvo como outra cópia.
- Ajustes → Pasta de projetos abre a pasta concedida pelo seletor do Android. Os jogos da cópia de trabalho ativa migram com conferência de conteúdo. Os arquivos da origem e as revisões antigas ficam disponíveis como backup.
- O Preview isolado, o Explorador e a abertura rápida trabalham com os arquivos da pasta escolhida. O Git integrado continua disponível para jogos com caminho de disco.

## 0.0.1-dev.1000615 — Preview protegido no Android

- O Preview em tela cheia roda em uma Activity própria no processo `:preview`, com o mesmo jogo, recursos e saves. A IDE continua aberta se o driver ou o jogo derrubar esse processo.
- Voltar retorna ao mesmo arquivo. O Console recebe o log da execução, e Problemas mostra o diagnóstico de saída quando o processo termina com erro.

## 0.0.1-dev.1000614 — Preview em tela cheia e IDE responsiva ao compilar

- **Rodar** abre o Preview em tela cheia. A seta da IDE e o Voltar do Android retornam ao arquivo aberto. O próximo Voltar no editor retorna à área de trabalho.
- A compilação do Preview GPU saiu da thread da interface e reaproveita resultados e árvores de sintaxe entre execuções. A IDE reaproveita os controles do editor ao abrir painéis e descarta diagnósticos de edições superadas.
- Pausar ou continuar mantém a superfície OpenGL montada. Falhas gerenciadas de inicialização e renderização aparecem como erros do Preview.

## 0.0.1-dev.1000613 — IDE nova: sem navbar, Explorador, abas reais e jogo embaixo do código

- **Sem a barra Código/Jogo/Recursos/Notas.** O topo tem ← voltar, ☰ arquivos, o nome do jogo, ▶ rodar e ⋮ mais.
- **Explorador (☰):** a pasta do jogo em árvore. Um toque abre o arquivo onde ele pertence: código no editor, notas em Notas, arte, música, mapas e dados no Studio. Novo arquivo, nova pasta, renomear e apagar (com confirmação) ficam no próprio item.
- **Abas reais:** só os arquivos abertos, com ● quando não salvos e ✕ para fechar. Fechar não apaga nada.
- **Rodar não tira o código da tela:** o jogo roda embaixo, num painel com Jogo, Console e Problemas, que pode ir a tela cheia.
- **Barra de status:** erros e avisos (um toque abre Problemas), estado do jogo, linha e coluna do cursor e o botão da IA.
- **IA como no Numa:** quando a IA altera arquivos, o arquivo abre com as linhas alteradas destacadas e uma barra "IA alterou… Manter · Desfazer", com ‹ › para passar pelos arquivos alterados. No celular, o painel da IA sai da frente para mostrar o código; o botão IA traz a conversa de volta.
- **Correção:** a barra de código podia aparecer duas vezes.
- **Correção:** desfazer uma mudança da IA que tinha criado um arquivo aberto derrubava o editor. Agora a aba fecha.
- **Validação:** testado no computador. Não testado num celular.

## 0.0.1-dev.1000612 — Rolar o código sem abrir o teclado

- **Correção (relatada no celular):** arrastar o dedo para rolar o código abria o teclado. Agora só um toque abre o teclado; o dedo que anda mais que a tolerância de toque (10 px) está rolando, inclusive no primeiro toque e depois de fechar o teclado com Voltar.
- **Validação:** testado no computador e no emulador do CI. Não testado num celular.

## 0.0.1-dev.1000611 — Jogo na GPU, IA como co-work na casca e testes do Framework

- **Correção:** com o jogo rodando na GPU dentro da aba Jogo, a contagem de quadros ficava sempre em zero, e a jornada de teste no emulador reprovava a versão. Agora a contagem vem dos quadros que a GPU de fato desenhou.
- **Framework:** novos testes da ordenação do SpriteBatch:
  - ±0, −∞, troca de textura A/B/A e textura repetida num lote só;
  - atlas, Sprite, fonte, nine-slice, DebugDraw, partículas e tilemap desenham igual no modo ordenado e no antigo.
- **Guia de colisão:** usa `new RectangleF(posição, tamanho)` e `batch.Draw(retângulo, cor)`.
- **IA do jogo:** o painel novo passa a ter o que a tela anterior tinha.
  - **Anexos:** botão Anexar, com as notas, imagens e arquivos das Notas do jogo, valendo para uma mensagem.
  - **Imagens:** a IA enxerga imagens em qualquer aparelho.
  - **Documentação:** usa a documentação do Lunet que vem no app.
  - **Pesquisa na web:** com um botão para ligar e desligar nos ajustes da IA.
- **Modelos:** Ajustes da IA → "Ver modelos do provedor" lista os modelos de verdade, com filtro e "Mostrar mais". Sem internet ou sem chave, avisa e deixa digitar o modelo.
- **Segundo plano:** a IA continua trabalhando com o app minimizado, com uma notificação "Lunet IA · trabalhando em…". Ao terminar fora do app, avisa "Lunet IA terminou". O Android 13 pede a permissão de notificação uma vez.
- **Correção, perda de dados:** com um Studio aberto, tocar em Jogar, Aprender ou Início na barra descartava o desenho ou a música ainda não salvos. Agora salva, como o Voltar.
- **Correção na atualização:** jogos fixados e o último jogo, salvos por versões antigas da tela inicial, voltam a aparecer em Fixados e em Continuar.
- **Correção:** sair do estúdio de música com a prévia ainda carregando fazia o som tocar por cima da tela seguinte.
- **Correção:** Esc e os atalhos (F5, Ctrl+S, F1) não funcionavam logo depois de abrir uma tela, quando nada estava focado.
- **Acessibilidade:**
  - o tamanho da fonte do Android amplia o app inteiro, até o máximo que cabe na tela;
  - interruptores maiores, com 48 px;
  - todo botão e campo tem nome para o leitor de tela.
- **Problemas:** cada problema do código tem um botão que abre a Documentação do nome citado, sem sair do jogo.
- **Validação:** testado no computador e no emulador do CI. Não testado num celular.

## 0.0.1-dev.1000610 — Home com Continuar e Fixados, Objetivos na IDE, retângulos e tamanhos no Framework

- **Home:**
  - busca por nome, sem diferenciar maiúsculas nem acentos;
  - **Continuar** abre o último jogo editado;
  - **Fixados** no início: pelo menu ⋮, "Fixar no início". A marca continua depois de renomear o jogo;
  - os demais jogos aparecem dos mais recentes para os mais antigos.
- **Objetivos ao lado do código** (Painéis → Objetivos), quando o jogo pertence a um desafio de Aprender:
  - missão e lista de objetivos, gravada no mesmo progresso de Aprender;
  - critérios de aceite e a referência offline;
  - **pista** no modo Estudo: prepara a pergunta à IA, sem escrever código e sem enviar nada sozinho.
- **Framework:**
  - `new RectangleF(posição, tamanho)` com `Vector2`;
  - `batch.Draw(retângulo, cor)` desenha um retângulo preenchido;
  - `batch.Draw(textura, retângulo, cor)`;
  - versões com `System.Drawing.Size` de `Texture2D.CreateSolid`, `Texture2D.FromPixels`, `SetVirtualResolution` e `RenderTarget2D`.

  Jogos existentes que escrevem `Draw(textura, new(x, y), cor)` continuam iguais.
- **Jogo na GPU dentro da aba Jogo (Android):** o jogo roda no mesmo Preview OpenGL ES das telas antigas, agora dentro da casca.
  - Mantém toque, sensores, controle, áudio e saves.
  - A barra pausa, avança um quadro, reinicia e para o jogo.
  - Inspector e Desempenho medem o próprio jogo na GPU.
  - Não há chip de velocidade na GPU, porque essa prévia roda no ritmo da tela; mostrar o chip seria fingir uma função que não existe.
  - No computador continua a prévia em CPU.
  - **Ajustes → Jogo:**
    - **Preview isolado:** o jogo roda num processo separado, e um travamento não derruba o Lunet. Na volta, o console do jogo aparece, e um processo que morreu é avisado.
    - **Taxa de atualização alta.**
- **IA do jogo mais leve ao responder:**
  - enquanto a resposta chega, só o trecho ao vivo é atualizado, no máximo 10 vezes por segundo; antes, a conversa inteira era redesenhada a cada pedaço de texto;
  - se você subir para ler, a tela não é puxada de volta para o fim.
- **Navegação organizada (reconciliação de UX):**
  - a mesma barra global no celular e no computador: **Início · Jogar · Aprender · Studios · Mais**; em tela larga ela fica na lateral;
  - Mais reúne Lunet IA, **Documentação** (agora também fora de um jogo), Biblioteca, Explorar e Ajustes;
  - a Home se chama Área de trabalho, e o menu ⋮ de cada jogo tem **Editar** e **Jogar**;
  - Studios aparecem agrupados em Arte, Áudio e Outros;
  - abrir uma missão em Aprender leva ao jogo com os **Objetivos** ao lado do código;
  - a aba do arquivo mostra **•** enquanto há alterações não salvas.
- **Correções:**
  - o botão Rodar não cobre mais as teclas da barra de código;
  - a aba Jogo não perde mais a barra Código · Jogo · Recursos · Notas;
  - Jogar mostra duas capas por linha no celular;
  - um `lunet.json` danificado não derruba mais a Home;
  - a IA não mistura jogos nem recarrega outro jogo por cima de texto não salvo;
  - visual: profundidade por tom, sem bordas decorativas; Ajustes com botão de voltar.
- **Validação:** testado no computador. Não testado num celular.

## 0.0.1-dev.1000609 — Música e WAV nos Studios

- Música prepara a prévia e salva em segundo plano. O controle Parar encerra a prévia e arquivos inválidos mostram o erro sem sobrescrever a composição.
- O piano roll acompanha o registro da faixa e permite mudar de oitava. As ferramentas inferiores rolam quando a tela tem pouca altura.
- WAVs criados sem jogo podem ser reabertos ou publicados a partir de Minhas criações.
- [Diagnóstico e inventário do Studio](docs/audits/studios-audio-2026-11-26.md).

## 0.0.1-dev.1000608 — IA sem jogo, Pasta de projetos e Conexões na casca

- **Lunet IA sem jogo** (Início → Mais → Lunet IA): uma conversa que não lê nem altera seus projetos. A conversa anterior continua, porque usa o mesmo histórico da tela antiga. Uma falha de rede devolve a mensagem ao campo.
- **Configurar IA na casca** (Ajustes → Configurar IA ou a engrenagem da IA): provedor, modelo, endereço e chave. A chave fica no cofre do aparelho e nunca no arquivo de ajustes. Dá para apagar a chave de cada provedor.
- **Pasta de projetos na casca** (Ajustes → Pasta de projetos), com as mesmas regras da tela antiga:
  - escolher ou reconectar uma pasta sua pelo seletor do sistema;
  - gravar uma revisão conferida;
  - abrir uma revisão antiga numa nova cópia de trabalho;
  - voltar à cópia anterior;
  - usar os jogos internos;
  - liberar o acesso.

  Nada é apagado. Trocar de pasta é recusado enquanto houver trabalho não gravado na pasta anterior.
- **Conexões na casca** (Painéis → Conexões):
  - as capabilities que o Host tem neste jogo;
  - text.inspect rodando localmente sobre o código aberto;
  - a conexão opcional com o Ecosystem do aparelho, para conectar e testar ou esquecer a conexão.
- **Fora da casca agora:** só Explorar abre a tela antiga. Ele está congelado por decisão do proprietário até o portão da Onda 2.
- **Validação:** testado no computador. Não testado num celular.

## 0.0.1-dev.1000607 — Editor e teclado: Enter, cursor, teclado que abre e não fecha sozinho

Corrige os problemas de teclado no editor e na IA. O estudo com as causas está em `docs/architecture/editor-de-texto-avalonia.md`.

- **Enter quebra a linha** no código, nas notas, na mensagem da IA e em todo campo de várias linhas. Antes, o Avalonia declarava esses campos como de uma linha só, e o Enter fechava o teclado.
- **Cursor e digitação certos com o teclado do celular.**
  - O editor de código ganhou a própria ponte com o teclado do Android. A do AvaloniaEdit mostrava o cursor uma letra adiante e ignorava a troca de palavra. Por isso letras se repetiam ou sumiam: digitar "ye" antes de `x` em `var x = 1;` resultava em `var yye = 1;`.
  - Arrastar o cursor pela barra de espaço do Gboard funciona.
  - Recortar, copiar e colar pela barra do teclado funcionam.
  - No código, o teclado não sugere nem autocorrige palavras. Os acentos continuam no toque longo.
- **O teclado abre ao tocar** no código e na IA, inclusive depois de ser fechado com Voltar.
- **O teclado não fecha sozinho:**
  - ao aparecer a barra de código no primeiro toque;
  - ao abrir a busca ou o menu de arquivo;
  - ao abrir a IA (antes, a folha da IA se escondia quando o teclado abria);
  - ao trocar entre Estudar e Fazer ou ao enviar;
  - quando o jogo roda, para ou falha enquanto você escreve.
- **Validação:** testado no computador, inclusive repetindo os comandos que o Android manda ao editor. Não testado num celular.

## 0.0.1-dev.1000606 — Visual novo: linguagem visual do Ecosystem

- **Visual novo: o Lunet passa a seguir a linguagem visual do Ecosystem v1.0** (`docs/design/linguagem-visual.md`).
  - **Fundo e superfícies:** quase preto frio, em degraus de tom no lugar de bordas.
  - **Cores:** texto branco suave, violeta só na ação principal e azul para informação e seleção.
  - **Fontes:** Inter embutida na interface e JetBrains Mono no código.
  - **Campos:** em tom, sem borda, com o rótulo fora e um anel violeta ao focar. Valem para texto, listas, interruptores, sliders, caixas de seleção, menus e dicas: nenhum controle fica mais com o cinza padrão do tema.
  - **Botões:** o principal é violeta sólido com texto branco, um por tela. Os secundários são tonais, sem contorno. Opções escolhidas aparecem em violeta suave.
  - **Folhas e cartões:** cantos de 20, sombra só no que flutua e cartões sem borda.
  - **Movimento:**
    - Os botões encolhem um pouco ao toque (90 ms), e cores e campos mudam com transição de 150 ms.
    - Folhas sobem com fade (300 ms). Páginas e Studios entram com fade e um leve deslocamento (220 ms).
    - Com "remover animações" ligado no Android, tudo aparece na hora.
  - **Código:** comentários, chamadas e pontuação seguem as cores da linguagem.

## 0.0.1-dev.1000605 — Editor com dobras, saltos e cópia

- **Dobrar código:** setas na margem dobram classes, métodos, blocos, `#region` e comentários. Pela paleta (lupa): **Dobrar ou desdobrar região**, **Dobrar tudo** e **Desdobrar tudo**.
- **Voltar à posição anterior** (paleta ou Alt+←): depois de ir para uma definição, linha, problema ou símbolo, volta para onde você estava, inclusive em outro arquivo.
- **Selecionar próxima ocorrência:** o primeiro toque seleciona a palavra sob o cursor, e os seguintes vão para a próxima igual.
- **Editar todas as ocorrências** abre buscar e substituir com a palavra sob o cursor, só palavras inteiras: `x` não mexe em `max`.
- **Inserir bloco** (paleta ou Ctrl+Shift+B) cria `{ }` com a linha recuada dentro.
- **Salvar cópia** no menu ⋮ do arquivo grava o arquivo com outro nome e abre a cópia.
- **Arquivos de texto em Recursos:** um grupo **Outros** reúne JSON solto, `.txt`, `.csv`, `.xml` e `.md` fora das Notas. **Editar como texto** abre o arquivo no editor, sem marcar erros de C#. A tabela de dados também tem **Editar como texto**, e um `.json` que não é tabela abre a folha em vez de falhar.
- **Studios sem abrir um jogo, na interface nova** (barra de baixo → Studios, também no computador):
  - Os mesmos Studios de dentro do jogo: Sprite, Mapa (com o tileset abrindo ali mesmo), Efeito, Música, Partículas e Tabela.
  - **Minhas criações** lista o que você fez, agrupado. Tocar edita.
  - **Publicar** leva a criação para a Biblioteca, de onde qualquer jogo pode usá-la.
  - Os rascunhos ficam na mesma pasta das telas anteriores, então nada se perde.
- **Editor de WAV na interface nova** (Recursos → um `.wav` → Editar áudio, ou Studios → Tom):
  - Recorte de início e fim e volume de 0 a 200%.
  - Loop com marcadores gravados no WAV, para músicas que se repetem.
  - **Ouvir** toca o resultado. **Salvar cópia** grava um novo `.wav` em `Content/Audio`, e o original nunca muda.
- **Paleta completa na interface nova:**
  - **Importar .gpl ou hex** (GIMP, Krita, Aseprite) e **Exportar .gpl**.
  - **Gerar código C#** cria `Scripts/GamePalette.cs`, com uma `Color` por cor da paleta.
  - Ao tocar numa cor, aparece o contraste dela no escuro e no claro.
  - Em Studios dá para criar paletas sem jogo: cada uma é salva junto com o seu `.gpl` e pode ser publicada na Biblioteca.
- **O ⋮ do jogo não leva mais a nenhuma tela antiga:** "Editor completo" saiu, porque tudo o que ele fazia já está na interface nova.
- **Pastas para o código:** em Renomear, escreva `Pasta/Nome` para pôr o arquivo numa pasta, que é criada se não existir.
- **Apresentar mapa mental** (▶ no alto do mapa): cada ramo vira uma tela, com título grande e os tópicos dele em lista. **Anterior** e **Próximo** ficam embaixo, e Voltar sai da apresentação.

## 0.0.1-dev.1000604 — Jogo e código ao alcance do polegar

- **Rodar** flutua no canto de baixo do código e das notas, onde o polegar alcança. Some enquanto você digita. No computador continua no alto.
- Os controles do jogo descem para baixo: pausar, avançar um quadro, parar, Inspector, Desempenho e a velocidade. A velocidade virou um botão só: cada toque passa para a próxima (0,25×, 0,5×, 1×, 2×).
- O tempo por quadro aparece no canto do jogo, sem disputar espaço com os botões.
- **Sprite Studio na interface nova** (Recursos → Novo sprite, ou toque num `.sprite.json`):
  - Pintura em tela cheia com pixels nítidos e grade ao aproximar.
  - O quadro anterior aparece clarinho por baixo, para animar.
  - Lápis, borracha, balde, conta-gotas, desfazer e refazer embaixo, com a paleta e os quadros (novo, duplicar, apagar) logo acima.
  - Prévia da animação.
  - O primeiro quadradinho da paleta é a cor em uso. Tocar nele abre o seletor: matiz, saturação, brilho, opacidade e código hex.
  - Dois dedos aproximam e arrastam a tela; um dedo sempre pinta. Se o segundo dedo encosta no meio de um traço, o ponto deixado pelo primeiro é desfeito. No computador, a roda do mouse aproxima. Um botão volta a mostrar o sprite inteiro.
  - Voltar salva o `.sprite.json` e o `.png` juntos, no mesmo formato de antes.
- **Tile Studio na interface nova** (Recursos → Novo mapa, ou toque num `.tilemap.json`):
  - O mapa ocupa a tela, com aproximar e arrastar com dois dedos, como no Sprite Studio.
  - Embaixo ficam as camadas (nova, mostrar ou esconder, colisão), os tiles do tileset, pincel, borracha, desfazer, refazer e **Tileset**, que abre o desenho do tileset no Sprite Studio e volta para o mapa.
  - Um mapa novo já vem com quatro tiles editáveis. Voltar salva o `.tilemap.json`.
- **Efeitos sonoros na interface nova** (Recursos → Novo efeito, ou toque num `.sfx.json`):
  - Escolha o que o som é (moeda, tiro, explosão, power-up, dano, pulo, menu, magia, alarme). Depois use **Gerar de novo** e **Variar** até ficar bom; cada mudança toca na hora.
  - A forma da onda aparece na tela. A onda e o tom, o deslizar, a duração, o vibrato e o volume podem ser ajustados.
  - Voltar salva o `.sfx.json` e o `.wav` juntos.
- **Música na interface nova** (Recursos → Nova música, ou toque num `.song.json`):
  - Uma música nova já vem com melodia, acordes, baixo e bateria, para você ouvir e mudar.
  - Piano roll do padrão e da faixa escolhidos: tocar cria ou tira uma nota, e arrastar pinta várias. As notas da escala ficam destacadas, e as das outras faixas aparecem clarinhas.
  - Embaixo ficam as faixas, os padrões (novo, duplicar), o andamento e os botões **Padrão** e **Música** para ouvir.
  - Voltar salva o `.song.json` e o `.wav` juntos.
- **Versões (Git) na interface nova** (⋮ → Versões):
  - **Começar o histórico** cria o repositório com a lista de pastas ignoradas.
  - Mostra o que mudou desde a última versão; tocar num arquivo mostra a diferença.
  - Uma frase e **Salvar versão** guardam tudo. O nome e o e-mail de quem assina são pedidos uma vez e ficam guardados no jogo.
  - A lista de versões mostra, para cada uma, os arquivos que mudaram.
  - Enviar e receber de um remoto (GitHub e outros) abre a tela própria, onde ficam os tokens.
- **Partículas na interface nova** (Recursos → Novas partículas, ou toque num `.particles.json`):
  - O efeito roda ao vivo com o mesmo emissor que o jogo usa.
  - Comece de um modelo pronto e ajuste quantidade, explosão, velocidade, direção, abertura, gravidade, vida, tamanhos, cores do começo e do fim, e brilho somado.
  - Tocar na prévia solta uma explosão naquele ponto.
  - Voltar salva o `.particles.json`.
- **Paleta do jogo na interface nova** (Recursos → Paleta do jogo):
  - Comece de um modelo (noite, floresta, deserto, neon, pastel, mono) ou extraia as cores dos sprites do jogo.
  - Adicione por hex. Toque numa cor para criar uma rampa de 5 tons, a complementar, as análogas ou a tríade, ou para removê-la.
  - Cada mudança é salva na hora, e o Sprite Studio passa a oferecer as cores do jogo.
- **Arquivos e busca no editor da interface nova** (o **⋮** ao lado das abas de arquivo):
  - **Novo arquivo** cria `Scripts/Nome.cs` com a classe pronta.
  - **Renomear** mantém a pasta e a extensão. **Apagar** pede confirmação. O arquivo base do jogo e o `lunet.json` ficam protegidos.
  - **Buscar e substituir** (também Ctrl+F) mostra a contagem e tem próximo, maiúsculas, trocar um e trocar todos. Trocar todos é um único desfazer.
  - Funciona também nas Notas.
- **Recursos redesenhados:**
  - Blocos para criar Sprite, Mapa, Efeito, Música, Partículas, Tabela e Paleta, e para **Importar** arquivos do aparelho (cada tipo vai para a sua pasta em `Content/`, sem sobrescrever nada).
  - Busca, grupos (Arte, Mapas, Sons, Partículas, Dados, Fontes) e miniaturas das imagens.
  - O arquivo gerado (o `.png` de um sprite, o `.wav` de um som) não aparece duplicado.
  - Tocar edita no Studio certo; imagens, áudios e fontes abrem uma folha com prévia, tamanho, **Ouvir**, **Copiar caminho** e o caminho para usar no código. Voltar fecha a folha.
  - O menu ⋮ não leva mais para as telas antigas de Recursos e Notas.
- **Gerar APK dentro da interface nova** (⋮ → Gerar APK):
  - Uma página com o nome do jogo, o identificador Android (validado), a orientação e o aviso quando outro jogo usa a mesma identidade, com o botão para separar.
  - **Gerar APK** compila o jogo, junta `Content/` e `Assets/` (nunca o código-fonte) e assina no aparelho, com a mesma chave de antes; a nova versão instala por cima da anterior.
  - Erros de compilação aparecem com arquivo e linha. **Salvar o APK** abre o seletor do sistema.
  - No computador, a página explica que o APK é gerado no celular.
- **Enviar e receber versões dentro de Versões** (GitHub e outros servidores https):
  - Cole o endereço do repositório; **Receber** busca e junta as versões do servidor, e **Enviar** manda as suas.
  - A conta (nome, e-mail, usuário e token) fica no armazenamento privado do app, a mesma das telas anteriores, e nunca vai para a pasta do jogo.
  - Sem token, dá para receber de repositórios públicos.
  - Erros aparecem na tela com o motivo.
- **Music Studio da interface nova com Notas, Faixa e Arranjo** (abas na parte de baixo):
  - **Notas:** duração da nota de 1 a 16 passos; uma nota perto do fim é cortada para caber.
  - **Faixa:** instrumento entre os 12 prontos, com prévia ao trocar; volume, esquerda/direita, mudo e solo; nova faixa.
  - **Arranjo:** a ordem dos padrões em chips. Toque num chip para movê-lo para antes ou depois, ou para tirá-lo; **+** põe o padrão atual no fim. O andamento fica aqui.
  - Com o arranjo vazio, Música toca o padrão atual.
- **Terreno (autotile) e camadas no Tile Studio da interface nova:**
  - A ferramenta Terreno pinta caminhos, paredes e chãos escolhendo sozinha a borda e o canto certos pelos vizinhos.
  - O terreno pode ser Simples (16 tiles) ou Suave (47), a partir do tile escolhido. Também dá para apagar terreno.
  - Se o tileset não tiver os tiles necessários, a tela diz quantos faltam.
  - O **⋮** da camada abre Renomear, Antes e Depois (ordem), Mostrar/Esconder, Colisão e Apagar camada (com confirmação).
- **Seleção no Sprite Studio da interface nova** (ferramenta Selecionar):
  - Retângulo, Laço, Mesma cor ou Tudo, escolhidos logo acima das ferramentas.
  - Arrastar dentro da seleção move os pixels.
  - Com algo selecionado aparecem Aplicar, Desfazer, Girar, Espelhar ↔ e ↕, Duplicar (carimba uma cópia) e Apagar.
  - Desfazer volta o movimento inteiro. Trocar de ferramenta, de quadro ou sair aplica o que estiver flutuando.
- **Tabelas de dados na interface nova** (Recursos → Nova tabela, ou uma tabela em `Content/Data`):
  - No celular, cada registro vira um cartão. Tocar abre um formulário com um campo por coluna: texto, número com teclado numérico, sim/não com chave, escolha com lista.
  - Valor inválido não é gravado, e o motivo aparece embaixo do campo.
  - **Novo registro** fica ao alcance do polegar. O registro aberto tem Duplicar e Apagar.
  - Dá para adicionar e remover colunas. Os problemas da tabela aparecem no topo.
  - Cada mudança grava o `.json` e o `.schema.json` juntos. Voltar sai do registro para a lista.
- **Mapas mentais nas Notas** (Notas → Novo mapa mental):
  - Os mapas aparecem como uma lista de tópicos recuados, fácil de ler e editar no celular.
  - Tocar no texto edita; Enter cria o próximo tópico. **+** cria um tópico dentro. A seta recolhe um ramo.
  - **⋮** tem Tópico ao lado, Subir um nível e Apagar.
  - Desfazer e refazer. Cada mudança é salva na hora, em `Notes/`.
- A barra do jogo tem quatro abas: **Código**, **Jogo**, **Recursos** e **Notas**. Recursos junta arte, mapas e sons do jogo e abre os Studios.

## 0.0.1-dev.1000603 — Aprender, barra de código e Voltar que volta

- **A digitação é do teclado do sistema.** O teclado próprio do Lunet saiu: a digitação estava lenta demais.
- **Barra de código** logo acima do teclado, ao alcance do polegar, com três abas:
  - **Teclas:** símbolos `{ } ( ) ; = " < >`, Tab e setas. Enquanto você digita uma palavra, as sugestões tomam o lugar dos símbolos.
  - **Atalhos:** desfazer, refazer, início e fim da linha, comentar, duplicar, mover e apagar linha, e a paleta de comandos.
  - **Métodos:** o catálogo da API sobe no lugar do teclado. Tocar num membro insere no cursor e volta a digitar.
  - O **⌄** fecha o teclado.
- As sugestões não fazem trabalho a cada tecla: aparecem logo depois de você parar.
- **Tela inicial pensada para o polegar:**
  - Uma barra embaixo com **Jogos**, **Aprender**, **Jogar**, **Studios** e **Mais** (Biblioteca, Explorar, Ajustes).
  - **Novo jogo** flutua no canto de baixo.
  - No celular, os jogos aparecem em lista, um por linha, com a inicial, a última edição e ⋮. No computador, em grade.
  - Datas impossíveis (01/01/2000) de jogos vindos de ZIP ou da pasta compartilhada não aparecem mais.
- **Biblioteca na interface nova** (Mais → Biblioteca; no computador, direto na barra):
  - Uma lista que busca enquanto você digita, com a imagem de cada recurso.
  - Cada recurso tem uma página com a imagem, o autor, a licença e as versões. A ação principal é **Usar num jogo**; Nova versão, Exportar ZIP e Verificar ficam logo abaixo.
  - **Publicar** em três passos: o jogo, o arquivo, e nome e licença.
  - Usar num jogo nunca sobrescreve: se o jogo já tem um arquivo com o mesmo nome, nada é copiado e a tela diz qual arquivo é.
  - É a mesma biblioteca da tela anterior; nada se perde.
- **Jogar na interface nova:** seus jogos em grade, com o `Content/icon.png` de cada um ou a inicial. Um toque abre o jogo em tela cheia, como antes, e sair dele volta aqui. No computador, Jogar abre o jogo rodando no espaço de trabalho.
- **Ajustes na interface nova** (Mais → Ajustes; no computador, direto na barra):
  - Tamanho do código com prévia ao vivo, números de linha, formatar ao rodar e manter a tela ligada.
  - Cada mudança é salva na hora, no mesmo arquivo de ajustes de antes.
  - Pasta de projetos e Configurar IA abrem as janelas próprias. Ao trocar a pasta de projetos, a tela inicial já mostra os jogos da pasta nova.
- **Sem interface antiga por baixo:**
  - Jogar, Studios, Explorar e o Editor completo, abertos pela tela inicial, aparecem sozinhos, sem a barra de navegação antiga. Voltar retorna à tela nova.
  - Biblioteca, Gerar APK e Ajustes abrem sobre um fundo neutro, e fechar a janela volta à tela nova.
- **Voltar** fecha a barra e o teclado, depois o painel aberto, depois volta à aba anterior (por exemplo, de Jogo para Código) e só então sai do jogo.
- **Aprender** (na tela inicial, também no computador) mostra sua trilha, o progresso e os 60 cursos. Os cinco primeiros estão disponíveis; os outros aparecem como "em breve".
- Cada desafio mostra missão, objetivos, o que pesquisar, critérios de aceite e um desafio extra.
- **Criar o jogo do desafio** cria um jogo seu, liga o jogo ao desafio e abre o código com a referência offline ao lado. Se o jogo já existe, aparece **Abrir**. **Ligar a um jogo que já existe** usa um jogo que você já tem.
- As marcas de objetivo são o mesmo progresso da tela anterior de Aprender: nada se perde. Se não der para salvar, a caixa volta e o motivo aparece.

## 0.0.1-dev.1000602 — Documentação ao lado do código

- **Painéis → Documentação** abre o manual offline dentro do jogo: tutoriais, tarefas, conceitos e a referência de cada tipo e membro do Lunet, com busca e botão de voltar.
- Na paleta de comandos, **Documentação do símbolo** abre a página do que está sob o cursor. Por exemplo, com o cursor em `SpriteBatch`, abre a página do `SpriteBatch`; se não houver página, faz uma busca pelo nome.
- Os exemplos de código têm o botão **Copiar**.
- O painel lembra a página aberta quando você o fecha e abre de novo.

## 0.0.1-dev.1000601 — Exportar e importar jogos em ZIP

- No **⋮** de cada jogo, **Exportar ZIP** salva o jogo onde você escolher: Drive, Downloads ou outro app de arquivos, pelo seletor do sistema. O jogo aberto é salvo antes.
- Em **Novo jogo**, **Importar ZIP** traz um jogo exportado pelo Lunet. Se o nome já existir, a cópia ganha outro. Nada aparece antes de todos os arquivos serem conferidos, e um ZIP inválido é recusado com o motivo.

## 0.0.1-dev.1000600 — Seus jogos: criar, renomear, duplicar e lixeira

- **Novo jogo** abre uma folha com o nome já preenchido, o ponto de partida (Vazio, Pegar moedas, Animação, Partículas ou Laboratório) e a tela (paisagem ou retrato). Um toque em **Criar**.
- Cada jogo tem um botão **⋮** (ou toque longo) com **Abrir**, **Renomear**, **Duplicar** e **Apagar**.
  - **Renomear** mantém a identidade do APK: o jogo já instalado continua atualizando.
  - **Duplicar** cria uma cópia com identidade própria, que se instala ao lado da original. Saves, histórico e Git ficam com a original.
- **Apagar não perde nada:** o jogo vai para a **Lixeira** e aparece **Desfazer** por 8 segundos.
  - Pela Lixeira você restaura o jogo. Se o nome tiver sido usado nesse meio-tempo, ele volta com outro nome livre.
  - **Apagar de vez** pede um segundo toque.
- Voltar fecha a folha aberta antes de sair da tela.

## 0.0.1-dev.1000599 — Inspector e Desempenho ao lado do jogo

- **Inspector:** com o jogo rodando, o botão de controles deslizantes na barra do jogo (ou Painéis → Inspector) mostra os valores do jogo ao vivo.
  - Mude um número, uma cor, um texto, liga/desliga ou uma opção, e o jogo reage na hora. Com o jogo pausado, o quadro é redesenhado na mesma hora.
  - Campos com `[Range]` ganham um controle deslizante. Valores inválidos são recusados com uma mensagem, sem mexer no jogo.
  - A mudança vale até o jogo parar; o código não muda. Com mais de 12 campos aparece um filtro.
- **Desempenho:** o botão de pulso mostra o tempo de cada quadro num gráfico, com as linhas de 60 e 30 quadros por segundo.
  - Mostra média, o tempo abaixo do qual ficam 95% dos quadros, o pior quadro e quantos passaram de 16,7 ms.
  - Tocar numa barra mostra aquele quadro: Update, Draw e passos.
  - Os quadros são guardados mesmo com o painel fechado. **Copiar relatório** copia os números em texto.
- No celular, Inspector, Desempenho e IA abrem numa gaveta de meia tela, com o jogo visível acima.

## 0.0.1-dev.1000598 — Volta onde você parou

- Ao abrir um jogo, o editor volta ao último arquivo, ao cursor e à linha em que você estava. Isso vale também depois de fechar o app.
- Os arquivos que você abriu aparecem primeiro na faixa de arquivos.

## 0.0.1-dev.1000597 — Um só Lunet, com a interface nova

- O Lunet abre na interface nova, com seus jogos, abas e o teclado próprio da IDE. Ele atualiza por cima do app instalado e encontra os mesmos jogos.
- Nada some: Jogar, Studios, Aprender, Biblioteca, Explorar e Ajustes ficam na tela inicial. Dentro de um jogo, o botão **Mais** abre IA, Recursos, Notas, Git, Gerar APK e o Editor completo. Essas telas ainda são as anteriores; voltar salva e retorna à interface nova, que já mostra o que mudou.
- **Código com cores e números de linha:** o editor mostra o C# colorido, a numeração das linhas e a linha do cursor.
- **Teclado redesenhado:**
  - Uma faixa no topo com as abas (ícones) e sugestões do que você está digitando: tipos e métodos da API e do seu jogo. Tocar completa, como no Gboard.
  - Letras maiores em teclas claras, modificadores em teclas escuras e Enter em destaque.
  - Um balão mostra a tecla tocada; os acentos aparecem acima da tecla quando você segura.
  - O toque nas teclas vibra levemente.
- **Erros enquanto você digita:** o código com erro ganha um sublinhado ondulado (vermelho para erro, amarelo para aviso), a barra de topo diz quantos erros há e o painel Problemas lista cada um. Tocar num item leva à linha, sem precisar rodar o jogo.
- **Sugestões inteligentes:** depois de `.` o teclado sugere os membros reais daquele objeto, e dentro de uma chamada mostra a assinatura com o parâmetro atual entre colchetes.
- **Paleta de comandos:** a lupa na faixa do teclado (ou Ctrl+Shift+P no computador) abre a paleta.
  - Comandos: formatar, ir para a definição, ver referências, renomear em todos os arquivos, correções rápidas, comentar, duplicar, mover ou apagar linhas.
  - Atalhos de busca: `@` mostra a estrutura do arquivo, `:` vai a uma linha, `#` busca no jogo inteiro e `/` busca no arquivo.
- **IA do jogo na interface nova** (Painéis → IA do jogo):
  - **Estudar** é o padrão: a IA explica e não mexe em nada. **Fazer** é escolhido para uma mensagem só.
  - Tudo é salvo antes de enviar. Quando ela altera o jogo, aparecem os arquivos mudados, o diff de cada um e o botão **Desfazer estas alterações**.
  - Parar cancela de verdade.
  - A chave é configurada uma vez e vale para o app inteiro.
- O app separado "Lunet Nova" deixa de existir. Quem o instalou pode desinstalá-lo; os jogos criados nele ficam na pasta dele e não aparecem no Lunet.

## 0.0.1-dev.1000596 — Teclado próprio da IDE (Lunet Nova)

- No editor de código do celular, o Lunet Nova usa o **teclado próprio da IDE** no lugar do teclado do sistema, com três abas na mesma superfície:
  - **Teclas:** teclado completo como o do Gboard, com números em cima, Shift (dois toques travam as maiúsculas) e acentos no toque longo (á ã ç…). Arrastar no espaço move o cursor; arrastar o apagar para a esquerda apaga palavras; Enter mantém a indentação.
  - **Atalhos:** as teclas de código de deslize, mais Desfazer, Refazer, início e fim da linha.
  - **Métodos:** a API do Lunet e os métodos do seu jogo, por namespace e classe, com Recentes e Mais usados no topo. Um toque insere a chamada com o cursor dentro dos parênteses.
- Trocar de aba não mexe no cursor nem na seleção. A tecla 🌐 volta ao teclado do sistema (ditado, outros idiomas), e "Teclado Lunet" traz o nosso de volta.
- Com teclado físico conectado, o teclado Lunet sai da frente. Com leitor de tela ligado, o padrão é o teclado do sistema.
- As Notas continuam com o teclado do sistema.

## 0.0.1-dev.1000595 — Lunet Nova no celular

- Novo app **Lunet Nova** (`Lunet-Nova-…-arm64.apk` nesta release): a interface nova em Avalonia, no Android. Instala **ao lado** do Lunet atual, sem substituí-lo; cada um tem seus próprios jogos.
- Barra de código acima do teclado: dez teclas de 48 dp; toque dá o símbolo do meio, deslizar para cima, baixo, esquerda ou direita dá o símbolo do canto. `{` cria o bloco já indentado; `(`, `[` e aspas fecham o par e envolvem a seleção; setas e Tab.
- Com o teclado aberto, as abas e a folha de Console/Problemas saem da frente para o código ficar visível.
- O app atual (`Lunet-…-arm64.apk`) segue igual.

## 0.0.1-dev.1000594 — Casca nova em Avalonia (fatia 1)

- Nova interface única do Lunet (`Lunet.Client`), usada hoje pelo app de computador: lista de jogos, e dentro de cada jogo as abas Código, Jogo, Arte, Mapa, Som e Notas.
- O jogo roda dentro da área de trabalho, ao lado do código em telas largas, com pausar, avançar um quadro, parar e velocidade de 0,25× a 2×.
- Console e Problemas abrem como folha inferior no celular e coluna lateral em tela larga, sem diálogos.
- O app Android desta versão não muda: a cabeça Android da casca nova é a próxima etapa.

## Próxima versão — evolução do Framework (candidata, não publicada)

- SpriteBatch: passagem ordenada opt-in, chaves explícitas e estáveis, guarda de passagem e cancelamento; Begin convencional preservado.
- Projetos novos: Project/Imports.cs visível, presets e política de compilação explícita. Essencial provisório até validação do Amplo.
- Context experimental para callbacks síncronos, com acesso aos objetos reais do jogo e dependências explícitas preservadas.
- Dois jogos de referência e testes de regressão. Estado de validação no plano de evolução de 24/11.

## 0.0.1-dev.1000591 — F6 · Mapas mentais e Studios

- Mapas mentais em Notas, com ramos, ligações, arraste, zoom, histórico, referências e apresentação.
- Tilemaps, paletas, partículas, dados e edição WAV disponíveis no Studio global. Publicação e cópias independentes pela Biblioteca.
- Pacotes de tile e tabelas levam suas dependências. Importações registram a origem e preservam arquivos em conflito.

## 0.0.1-dev.1000590 — F5 · Aprender e manual offline

- Dez missões com referência direta, botão de Preview e pista contextual em Estudo.
- Retomada por GameId após renomear. Marcações isoladas por jogo com recuperação da gravação anterior.
- Manual com Tutoriais, Tarefas, Referência de API e Conceitos. Percurso de jogo em branco até APK com exemplos executáveis.
- [Escopo e conferência da F5](docs/learning/F5-ENTREGA.md).

## 0.0.1-dev.1000589 — F4 · Editor nativo e teclado

- Complemento de programação sobre o teclado Android com desfazer/refazer fixos, pares, blocos, recuo, cursor e busca.
- Parâmetro ativo e sobrecargas de uma chamada com Roslyn. Busca por símbolo, definição, documentação offline e retorno à posição anterior.
- Aba padrão substituível, abas extras por escolha explícita e restauração de arquivo, seleção e rolagem por jogo.
- [Guia e validação da F4](docs/guides/f4-editor-keyboard.md).

## 0.0.1-dev.1000588 — F3 · IA global e co-work

- Modelo por jogo, fallback para o padrão global, catálogo pesquisável e ID manual.
- Estudo é padrão e Fazer exige seleção explícita. É possível verificar ou desativar o contexto do projeto e escolher uma referência offline.
- Texto em streaming nos dois chats, rascunhos privados, histórico parcial e registro de ferramentas. Checkpoints com revisão confirmada permitem revisar e desfazer sem substituir edições posteriores.
- [Guia da F3](docs/guides/f3-ai-workspace.md).

## 0.0.1-dev.1000587 — F2: área de trabalho, primeiro uso e aparência

- Barra de destinos em retrato e navegação lateral em janelas largas. A Home preserva rolagem e volta à origem. Projetos fixados podem ser reordenados.
- Primeiro uso em três etapas. Os projetos internos continuam acessíveis. A pasta escolhida pelo Android guarda revisões verificadas com recuperação por cópia de trabalho.
- Tema claro, escuro ou do sistema e fonte do editor com prévia. As escolhas persistem com as preferências anteriores.
- [Guia da F2 e limites do provedor Android](docs/guides/f2-workspace.md).

## 0.0.1-dev.1000586 — F2/1: Home e continuidade por GameId (candidata)

- Continuar edição, Jogar e Criar separados na Home; fixados e recentes em listas distintas.
- Projeto identificado por `GameId` e não nome de pasta; migração atômica V1→V2 das preferências e MRU dos oito últimos projetos.
- Projeto ausente, manifesto danificado ou ID duplicado não vira atalho para outro jogo; não altera arquivos do projeto.
- Jogar verifica recuperações pendentes; Preview aberto da Home devolve à Home e erros de compilação retornam ao editor; Back respeita a origem.
- Testes xUnit e três novas capturas Android 13; SAF, primeira instalação, temas e F2 completa ainda pendentes.

## 0.0.1-dev.1000585 — Recuperação de Studios globais e co-work (candidata; CI pendente)

- Recuperação seletiva: Sprite, Music e Sound Designer globais sem jogo; rascunhos e publicação de versões na biblioteca existente.
- Assistente compacto no editor, passos reais, acesso ao histórico, contexto e modo visíveis, fechamento com foco restaurado, redução de renders e atualização do disco menos frequente.
- Segurança: WAV final consistente antes de publicar; recusa de links no workspace e testes de independência entre jogos.
- Pendente: CI, integração, APK publicado e demais frentes F2–F8; não confundir com release 1000584.

# Changelog

## 0.0.1-dev.1000584 — Trilha inicial Aprender completa

- **Aprender no editor:** missão, quatro passos, rubrica de teste, referências e progresso visíveis numa aba do painel já usado por Console/Problemas. Abertura automática ao iniciar pelo curso, vínculo por GameId, seleção entre múltiplas missões do mesmo jogo e restauração após Preview; layouts e abas horizontais suportados.

- **T01:** todos os cinco cursos e dez missões de Primeiros jogos e orientação no Lunet, com 40 objetivos, rubricas de Preview, pistas da documentação offline e desafio de transferência; outras 55 entradas permanecem Disponível em breve.
- **Navegação e progresso:** páginas por curso/projeto, associação independente por GameId, projetos comuns em branco e resume. Barra do total 40 objetivos e de cada missão.
- **Integridade:** progresso V2 por projeto, leitura/migração V1 não destrutiva, escrita atômica, validação contra IDs inexistentes. LRN-004-P2 inicia projeto landscape.
- **Metodologia:** nenhuma solução pré-codificada; checkbox significa declaração do aluno, não verificação automática. IA dá pistas por escolha. Sem DEVICE afirmado; CI será confirmado no PR.
- **Testes:** LearningTrackOneTests e atualização de LearningFeatureTests; guia e estudo técnico do T01.


## 0.0.1-dev.1000583 — Lunet Aprender e IA global

- **Aprender:** 60 cursos de 12 trilhas listados. Somente LRN-001-P1 (Aprendendo movimento) liberado; demais 119 projetos identificados como “Disponível em breve”.
- **Primeiro desafio:** quatro objetivos (quadrado, movimento, círculo e vitória), criação/associação de projeto comum, marcação declarativa, barra de progresso e persistência local.
- **IA da Home:** chat textual geral com histórico separado e sem acesso a ferramentas de arquivos ou projeto; configuração completa de provedor, modelo, chave e permissões acessível na área de trabalho.
- **IA dos jogos:** conversas por GameId preservadas, seleção apenas de modelo na interface do projeto; o chat contextual permanece no editor.
- **Documentação:** manifesto, matriz com 60 cursos e 120 projetos, pesquisa, plano técnico, guia de uso e testes.
- **Limites:** primeira versão não verifica automaticamente jogabilidade ou competência; nenhum curso inteiro foi concluído, pois LRN-001-P2 ainda está indisponível; CI não demonstra teste físico no Android.

- LUNET-511 (PR #962, CI/DEVICE pendentes): publicação de revisões rejeita diretórios de IDs da biblioteca que sejam links simbólicos antes de enumerar manifestos ou criar staging; regressão xUnit protege arquivos externos.

- LUNET-511: manifestos da biblioteca que declaram um arquivo como ancestral de outro (inclusive diferenças de caixa) são recusados antes de importar/exportar; regressão xUnit preserva Game.cs, ZIP ausente e manifesto original. CI e DEVICE ainda pendentes.

- LUNET-511 (incremento em PR #962, CI/DEVICE pendentes): a busca offline da biblioteca também encontra assets pelos nomes e caminhos dos arquivos-fonte e derivados (por exemplo `.sprite.json` e `.png`), preservando metadados e versões.
- LUNET-511 (PR #962, CI/DEVICE pendentes): prévia e importação agora rejeitam colisões de nomes que diferem apenas por maiúsculas/minúsculas, inclusive em diretórios ancestrais, protegendo a portabilidade dos assets entre Android e desktops; duas regressões xUnit adicionadas.
- LUNET-511 (PR #962, CI/DEVICE pendentes): importação de manifestos SHA-256 minúsculos também compara hashes sem diferenciar caixa durante staging e rollback; regressão existente reforçada para verificar os bytes realmente importados.
- LUNET-511 (PR #962, CI/DEVICE pendentes): importação e exportação ZIP aceitam SHA-256 hexadecimal em minúsculas nos manifestos, coerentemente com a verificação de integridade; regressão cobre importação, ZIP e preservação dos metadados.

- LUNET-511 (PR #962, CI/DEVICE pendentes): importação agora rejeita colisões com arquivos ancestrais durante o preflight, antes de criar staging; teste xUnit cobre preservação de arquivos do projeto e recusa sem importação parcial.


- LUNET-511 (PR #962, CI/DEVICE pendentes): prévia de importação identifica também colisões em diretórios ancestrais ocupados por arquivos, antes de iniciar a cópia; regressão xUnit adicionada.
- LUNET-511 (PR #962, CI/DEVICE pendentes): antes de importar um asset, o Android apresenta os caminhos em conflito sem alterar o projeto; a importação ainda revalida o destino. Regressão xUnit para prévia sem efeitos colaterais e recusa de sobrescrita.


- LUNET-511 (integridade de manifestos, CI/DEVICE pendentes): leitura da biblioteca rejeita tipo de asset desconhecido e data de criação ausente, sem alterar o manifesto ou o projeto importador; regressões xUnit cobrem ambos os campos.



- LUNET-511 (PR #962, CI/DEVICE pendentes): verificação de integridade sob demanda na Biblioteca Android, conferindo SHA-256 e tamanho dos arquivos da versão sem apagar dados danificados; regressão xUnit adicionada.

- LUNET-511 (SAF, DEVICE pendente): a exportação ZIP da biblioteca trata ausência ou bloqueio do seletor de documentos Android sem encerrar a Activity e sem deixar exportação pendente; conteúdo da Library permanece intacto. Validação Android 13 necessária.

- LUNET-511 (CI/DEVICE pendentes): formulário Android de publicação agora aceita tags separadas por vírgula para pesquisa offline; regressão cobre persistência das tags após reinício. Corrigido teste de busca Unicode decomposto que usava sequências de escape literais em vez de caracteres combinantes reais.

- LUNET-511 (busca global, CI/DEVICE pendentes): busca de assets agora aceita termos sem acentos, letras maiúsculas e Unicode decomposto, preservando intactos nomes e metadados originais. Regressão xUnit para título, autor, atribuição e tags.

- LUNET-511 (CI/DEVICE pendentes): Biblioteca pessoal ganhou pesquisa offline combinando termos de título, tipo, autoria, licença, atribuição e tags; interface Android permite buscar e limpar filtros sem modificar versões imutáveis. Regressão xUnit verifica múltiplas versões e persistência.

- LUNET-511 (integridade, CI/DEVICE pendentes): exportação ZIP agora calcula SHA-256 e tamanho dos bytes efetivamente gravados no arquivo compactado, fechando a janela entre a checagem prévia e a cópia; em caso de alteração concorrente a exportação falha e remove o ZIP temporário. Teste xUnit verifica os hashes e tamanhos das entradas exportadas contra o manifesto imutável.

- LUNET-511 (CI pendente): removida anotação xUnit `[Fact]` duplicada no teste de exportação ZIP de versões, que impedia compilar toda a suíte (CS0579). O teste de versões e atribuição permanece ativo; DEVICE ainda pendente.

- LUNET-511 (correção de CI): callback SAF agora usa `global::Android.Net.Uri` para evitar resolução incorreta de namespace; teste de exportação ZIP compara atribuição após desserializar JSON (Unicode escapado), preservando a verificação semântica. Ainda aguardando novo CI/DEVICE.

- LUNET-511 (incremento Android, CI/DEVICE pendentes): Biblioteca global oferece Exportar ZIP para cada versão imutável usando o seletor de documentos do Android (SAF); o ZIP é verificado em cache antes de abrir o destino, o estado da seleção sobrevive à recriação da Activity e o temporário é limpo. Regressão verifica que revisões antigas/novas mantêm bytes e metadados de licença distintos.

- LUNET-511 (incremento, CI/DEVICE pendentes): exportação ZIP autocontida de uma versão imutável da Library, com manifesto, fontes e derivados; validação SHA-256, rejeição de destino existente e limpeza de arquivo temporário em falhas. Regressões xUnit cobrem conteúdo, colisão e corrupção. Exposição pelo Android/SAF ainda pendente.

- LUNET-511 (integridade, CI/DEVICE pendentes): leitura de versões da Library rejeita metadados persistidos ausentes/inválidos (título, licença, autor, atribuição e tags), além de hashes SHA-256 com caracteres não hexadecimais. Testes xUnit parametrizados verificam falha controlada, preservação do manifesto e ausência de escrita no jogo de destino.

- LUNET-511 (integridade, CI/DEVICE pendentes): importação de assets recusa manifestos locais com ID, lista de arquivos, caminho ou hash nulos, emitindo erro de dados inválidos em vez de exceção inesperada. Regressões verificam preservação do projeto de destino e do manifesto original.

- LUNET-511 (biblioteca em desenvolvimento, CI/DEVICE pendentes): biblioteca local de assets versionados, com publicação de fontes e derivados, hashes SHA-256 e metadados de origem/licença; importação por cópia para outros jogos, preflight de colisões, recusa de dados corrompidos e rollback sem apagar mudanças concorrentes. Interface de publicação e uso entre projetos conectada à Home e à seção Studios, ainda sem teste físico.

- LUNET-512 (segurança de leitura, CI/DEVICE pendentes): campos inválidos em JSON persistido, incluindo notas longas e associação de projeto fora dos limites, agora são reportados como dados inválidos sem exceção não tratada no Android. O arquivo original é preservado. Testes de regressão cobrem ambos os campos.

- LUNET-512 (integridade de dados, CI/DEVICE pendentes): referências curadas retiradas do catálogo embutido continuam acessíveis como snapshots locais, preservando favoritos, notas e associação a projetos após atualizar o aplicativo e salvar novamente. Identificadores pessoais inválidos continuam rejeitados; referências curadas que retornarem recebem metadados oficiais com dados pessoais preservados.

- LUNET-512 (correção de estabilidade, CI anterior verde; DEVICE pendente): abertura de links externos do Explorar trata ausência de navegador e bloqueio de Activity no Android, informando o problema sem encerrar o aplicativo. PR #959; não altera dados, estágio ou versão.

- LUNET-512 (expansão em PR; CI/DEVICE pendentes): catálogo de Explorar ampliado de 12 para **131 jogos de referência curados**, com mecânicas e observações de estudo pesquisáveis (incluindo voo/montarias e controles mobile). Links de pesquisa de gameplay no YouTube sob demanda, sem rede automática ou vídeos embutidos; lista Android paginada em blocos de 18 para não inflar a Home. Novos testes protegem IDs, metadados, busca e migração de notas/favoritos.

- LUNET-510 (PR em andamento, DEVICE pendente): Home mobile-first sem abrir projeto, quatro destinos (Início, Projetos, Studios e Explorar), pesquisa de jogos, fixados, último projeto aberto, documentação offline e acesso a configurações; preferências locais persistidas fora dos jogos com gravação atômica. Studios ainda vinculados a projetos até LUNET-511.

- LUNET-512 (implementação em PR, CI/DEVICE pendentes): Explorar diretamente do launcher — catálogo offline de jogos e gêneros para inspiração, filtros combinados por mecânica/perspectiva/estilo, busca por texto, notas, favoritos, criação/edição/exclusão de referências pessoais e associação opcional a projetos. Sem capturar arte protegida, sem loja e sem internet obrigatória.

- LUNET-513 (em revisão, DEVICE pendente): o desfazer da IA agora compara cada arquivo com os bytes realmente escritos pela execução. Quando algum arquivo foi alterado depois (inclusive fonte e PNG de sprite), a reversão inteira é bloqueada antes de tocar no projeto; checkpoints persistem hashes para sobreviver ao reinício e checkpoints antigos sem estado final confiável não sobrescrevem trabalho mais recente.

- LUNET-508: jogos podem pedir uma foto da galeria durante a partida (`IGameImagePicker`), pelo seletor do Android, sem permissão de armazenamento; a foto chega em pé e reduzida a no máximo 1024 px. Funciona no Preview rápido e no APK do jogo. Guia `docs/guides/fotos-no-jogo.md`.

- LUNET-507: a IA edita só os trechos necessários e não consegue mais apagar um arquivo inteiro (regravações que removem a maior parte do código ou usam "..." são recusadas); toda resposta mostra o que mudou com *Desfazer tudo*, também depois de cancelar, de uma falha ou de reabrir o app; a IA recebe o código real do arquivo aberto e precisa lê-lo antes de falar dele; o editor acompanha as mudanças da IA e nunca grava por cima delas sem perguntar.

- LUNET-506: autotile no Tile Studio — Terreno → escolha 16 ou 47 tiles a partir do tile selecionado; pintar e apagar ajustam bordas e cantos sozinhos.

- LUNET-505: Data Studio — dados do jogo (inimigos, itens, fases, diálogos) como tabelas: colunas com tipo e regras, opções, referências entre tabelas, validação com destaque, ordenar, CSV e classe C# gerada para o jogo ler os dados tipados.

- LUNET-482 (DEC-0062, alternativa A): primeira versão do Lunet para desktop (Windows, Linux, macOS) em Avalonia — abre projetos, edita, compila e roda o jogo com prévia, mouse e teclado. Rasterizador em CPU com o mesmo resultado do Android (2000 sprites em 4 ms). Ainda é um spike: falta medir num computador com tela real. O Android não mudou.
- Correção: o guia do modelo de partículas (`docs/guides/particulas.md`) havia sido substituído pelo do Particle Studio; foi restaurado e o novo guia está em `docs/guides/particle-studio.md`.

- LUNET-504: Particle Studio — efeitos de fogo, fumaça, faíscas, explosão, chuva, neve, magia, poeira, bolhas e confete com prévia ao vivo; o Framework ganha direção e abertura, formas de nascimento, resistência do ar, variações, giro, gradiente de cor e brilho aditivo, e o jogo carrega o efeito salvo com `Content.LoadParticleEmitter`. Efeitos antigos continuam idênticos.

- LUNET-503: multijogador no mesmo aparelho — tela dividida para até 4 jogadores com toques por região e uma câmera por jogador (`SpriteBatch.Begin(camera, região)`), e `TurnOrder` para jogos por vez (hot-seat) e partidas assíncronas com proteção contra jogadas sobre um estado antigo.

- LUNET-502: servidor dedicado headless — `lunet-server` compila a pasta de um projeto e roda o jogo sem tela no Windows, Linux ou macOS; `Game.IsHeadless` diz ao jogo que ele é o servidor; `HeadlessGraphicsBackend` e `HeadlessGameRunner` também servem para testes automatizados.

- LUNET-501: multiplayer realtime no Lunet.Networking — transporte UDP (LiteNetLib interno), transporte em memória para jogar no mesmo aparelho e simulador de rede ruim; sessões com host, servidor dedicado e clientes (versão e jogo conferidos, lista de jogadores, mensagens tipadas, proteção contra flood), relógio sincronizado, objetos e variáveis de rede com interpolação, predição com reconciliação e descoberta de partidas na rede local. O cenário do gate da Fase 7 (dois clientes em tempo real com latência, jitter e perda simulados) passa nos testes; falta validar com dois aparelhos.

- LUNET-500: o Audio Studio compõe músicas (faixas, padrões, arranjo, instrumentos sintetizados com filtro e envelope, bateria, eco e reverb, escalas, swing) com geradores de melodia, acordes, arpejo, baixo e batida, e desenha efeitos sonoros complexos (moeda, laser, explosão, power-up, pulo, magia…) com variações. Exporta WAV para `Content/Audio/` mantendo a fonte editável (`.song.json`/`.sfx.json`).

- LUNET-499: Palette Studio — a paleta oficial do jogo (`Assets/palette.json`): começar de uma paleta inicial, das artes do projeto ou vazia; rampas de tons (sombras mais frias, luzes mais quentes), harmonias, contraste para texto/HUD, importar/exportar `.gpl` e hex, e exportar `Data/GamePalette.cs` para o código usar as mesmas cores. O Sprite Studio mostra as cores do projeto primeiro e ajusta um sprite à paleta; a IA usa a paleta oficial.

- LUNET-498: a IA entende se você quer aprender ou que ela faça (modos Auto/Ensinar/Fazer, botão *Fazer por mim*), começa cada pedido conhecendo o projeto (mapa de arquivos, classes e membros + referência rápida da API), organiza código em arquivos e pastas por responsabilidade e avisa quando um arquivo cresce demais, pesquisa código de referência na internet com proteções, e as configurações ganharam chave por provedor, lista de modelos do provedor e *Testar conexão*. Validação no aparelho pendente.

- LUNET-497 / PR #932: histórico local integral e persistido desde o pedido; IA continua em foreground service Android fora do chat; painel exibe a tarefa e o progresso ao retornar. Caminhos de sprite corrigidos e compatíveis com `Content/` legado; verificação da existência e assinatura PNG na compilação da IA. 886 testes e CI Android verdes; teste físico do proprietário pendente.

- Fixed / Novo projeto (14/11, revisão solicitada): `Game.cs` volta a incluir `Initialize`, `LoadContent`, `Update`, `Draw`, `UnloadContent`, `SpriteBatch.Begin/End` e fundo básico, mas sem a bola, textura ou movimento por toque. O launcher não exibe modelos demo/protótipos: formulário único para nome, orientação, resolução, updates/s, Fit/Fill, versão e ID Android opcional. Configurações persistidas no `lunet.json` e refletidas no código inicial; demos continuam disponíveis apenas para testes internos.

- LUNET-491 (feito, sem validação em aparelho): Sprite Studio ganha seleção por retângulo, laço e varinha, com mover, redimensionar, girar, espelhar, duplicar e apagar sobre camada flutuante (grava só ao aplicar; cancelar e desfazer). Áudio: prévia com cursor, toque na onda, repetir e ajuste ao vivo, inclusive ao criar efeitos. Assets: prévia real de sprite animado, imagem, som, fonte e dados, também a partir do Explorer. Ícones: catálogo vetorial de contorno substitui caracteres Unicode em toda a interface. Roteiro: `docs/guides/validacao-studios-icones.md`.
- LUNET-492 (Fase A, estudo): viabilidade de desktop/navegador/iOS conferida contra o código; `PlatformPortabilityTests` fiscaliza que as bibliotecas portáteis não usam APIs de plataforma. ADR 0012 Proposto e DEC-0062 pendente; nenhum host novo.

- LUNET-470 / Workbench mobile-first (em revisão, CI/DEVICE pendentes): nova entrada de projetos, workspace de código em foco com navegação Código/Arquivos/Erros/Console/Ações, command palette em português com busca sem distinção de caixa/acentos, drawer modal com scrim, alvos de toque de 48dp, toolbar sem captura de foco e Back contextual. Testes de contrato registrados antes da implementação, pesquisa rastreável em `docs/research/mobile-workbench-ux-2026-11-01.md`. Não afirma redesign dos Studios, compilação verificada nem release publicada.

- Fixed / host standalone: entrega Game.OnPause na thread GL antes de suspendê-la, usando o mesmo PauseForBackground do PreviewHost. Regressão provada por smoke Android que falhou antes e passou após a correção; JSON privado e restore após force-stop conferidos.

- F4 / Correção de CI integrado do PR #856: criação e destruição de mundos Box2D passam por mutex global de ciclo de vida, como exige a documentação oficial do Box2D. Mantém simulação de mundos distintos paralela; teste de regressão com 256 ciclos concorrentes. O teste PhysicsWorldTests.DynamicBallFallsOntoGround havia falhado de forma intermitente no estado combinado; CI novo e DEVICE pendentes.

- F7 / LUNET-460 (em revisão, CI/DEVICE pendentes): primeiro corte em assembly independente `Lunet.Networking` para LAN confiável em C#: host e clientes, IDs atribuídos pelo host, mensagens limitadas, rejeição de estado enviado por cliente e fila assíncrona consumível pelo jogo. Jogo standalone recebe permissão INTERNET. Não é multiplayer realtime completo nem seguro para internet pública. Consulte ADR 0011 e docs/guides/networking-foundation.md.

- LUNET-451 / Issue #842 (em revisão): três projetos Lunet de referência versionados (portrait, landscape e full-stack com Sprite Studio fonte, tilemap/collision, áudio WAV, física, UI e save). Testes xUnit anteriores aos fixtures compilam/executam os jogos e validam catálogo, formatos e ZIP. Sem alteração no motor/assinatura; CI, APK e DEVICE pendentes.

- LUNET-450 / Issue #834 (em verificação): teste E2E de projeto criado no Lunet, código e assets editados, Preview headless, ZIP e empacotamento offline do mesmo jogo; workflow preparado para instalar, abrir e capturar logs/tela do jogo no Android 13. Não altera o empacotador de produção, as chaves do usuário nem substitui testes físicos da IDE. Conferir CI e roteiro DEVICE antes de declarar conclusão.

- Documentação / LUNET-449: inventário auditável de 27/10/2026 confronta código na main, testes, PRs, handoffs, aprovações DEVICE e releases; reconcilia o estado do painel Assets (#795/#800), Audio Studio (#801/#806) e geração local de APK (#804/#814/#817/#824) sem alterar executáveis ou concluir os gates F4/F5/F9.


- F9: corrigido conflito real `INSTALL_FAILED_CONFLICTING_PROVIDER` entre dois APKs gerados: o `mono.MonoRuntimeProvider` agora recebe `android:authorities` único por projeto, além do `PackageId`, preservando a inicialização .NET. CI valida os dois providers e instalação simultânea no Android 13.


- Pré-beta / F9: jogos criados ou importados com identidades Android independentes e estáveis, resolução explícita para colisões legadas, orientação Vertical/Horizontal persistente no projeto e aplicada ao `android:screenOrientation` binário antes de assinar o APK. Smoke CI instala dois jogos juntos e verifica manifestos; DEVICE físico ainda precisa validar.


- Standalone Smoke (artefato de CI): cada execução agora utiliza um package ID distinto, evitando conflitos de atualização entre APKs assinados por chaves debug efêmeras; o CI passa a verificar assinatura e alinhamento do APK de diagnóstico.

- Pré-beta / correção de instalação do APK do jogo: alinha em 4 bytes os dados dos arquivos ZIP armazenados, especialmente `resources.arsc`, para Android 11+; testes de regressão de offsets, `zipalign` no CI e instalação do pacote exportado em emulador Android 13. DEVICE físico ainda requer validação.

- Pré-beta / LUNET-448 (correção de regressão): conversão JNI verificada de chave RSA do Android Keystore na geração de APK offline do jogo (evita `InvalidCastException` do downcast gerenciado); verificação da assinatura antes do resultado e indicação/log da etapa de falha. Contratos de regressão portáteis e roteiro DEVICE preparados antes da correção; testes reais no aparelho ainda pendentes.

- Pré-beta / LUNET-447: primeiro Audio Studio nativo com síntese de seno/quadrada/triangular/ruído dentro do Lunet, importação de WAV PCM, waveform, recorte, ganho, marcadores SMPL de loop, reprodução e exportação de cópia WAV16 em Content/Audio sem sobrescrever o original. Integra Arte, menu Ferramentas e Assets. Testes portáteis; CI/APK/DEVICE pendentes. Não é DAW nem editor MP3/OGG.

- Pré-beta / LUNET-446: painel Assets no workspace com categorias, busca, preview de imagens/map tileset, escuta de áudio, acesso direto aos editores Sprite/Tile/JSON e exemplo de carregamento C#. Catálogo deriva de ListFiles sem índice paralelo; CI/DEVICE pendentes.

- Pré-beta / LUNET-445 (#787): runtime-template Android separado da IDE, compilador GameCode com `GameSourceRoot` e prova por workflow GitHub Actions que empacota Game.dll, Content e Assets num APK de jogo distinto; CI de prova e fluxo cloud integrado na IDE (Arquivo → Gerar APK), consentimento explícito, repositório privado próprio, upload ZIP, workflow, monitoramento, download do artifact e exportação/instalação no Android. Assinatura debug temporária; offline e DEVICE ainda pendentes.

- Pré-beta / LUNET-444 (#785): Tile Studio cria mapas e tilesets completos dentro do Lunet sem importação; gera PNG + JSON editável e integra editor de pixels acessível pelo próprio mapa. Suporte inicial de atlas 64/128px, tiles 16/32/64 e tamanhos de mapa 16/32/64. CI e DEVICE pendentes.

- Pré-beta / LUNET-443 (#783): Sprite Studio passa a gerar e atualizar a spritesheet PNG com todos os frames automaticamente ao salvar o `.sprite.json` (mantendo FPS/frames editáveis); botão de uso exibe SpriteSheet/SpriteAnimationClip/SpriteAnimator. Corrigido carregamento de `Assets/` no Preview rápido/isolado sem afetar `Content/`. DEVICE pendente.

- Pré-beta / LUNET-442 (#779): Sprite Studio ampliado com linha, retângulo contornado/preenchido, flip vertical, zoom e deslocamento, grade opcional e cor ARGB personalizada. Preserva o JSON v1 e frames existentes; CI/DEVICE pendentes.

- Pré-beta / LUNET-441 (#777): Tile Studio Android inicial com paleta visual de PNG, pintura/borracha por toque, camadas, visibilidade e colisão, undo/redo e mapas JSON v1 editáveis no projeto. Sem duplicar o TileMap, alterar o áudio ou prometer APK do jogo; DEVICE pendente.

- Pré-beta: primeiro Sprite/Animation Studio nativo (LUNET-440), desenho por toque, frames, playback, JSON editável e spritesheet PNG. Prioridade de execução revista por ordem do proprietário: editores/UI/build antes de refinamentos adicionais de áudio.

## 0.0.1 — em desenvolvimento

### Added

- LUNET-438: música WAV PCM mono/estéreo 8/16 bits em streaming no AudioTrack Android, mantendo loop, volume, fades e pausa/retomada do mixer existente. Profiler/relatório mostram o contador nativo de underruns apenas das faixas medidas; efeitos SoundPool e formatos comprimidos permanecem explicitamente não medidos. Sem novo formato de projeto ou API do jogo.

### Fixed

- LUNET-438: pausa do mixer enfileirada na thread GL antes de suspender o Preview, sem depender de um próximo quadro para interromper o áudio em segundo plano.

- LUNET-432 (em revisão): toques capturados não provocam clique fantasma em botões nem inércia antiga após mudar o layout; Bounds iguais não interrompem gestos, e sliders continuam seguindo o dedo como na API anterior.

- LUNET-426 (em revisão): corrigir CRLF, Unicode fora do BMP e validação de layout/escala na fonte bitmap embutida; medida e desenho coerentes, sem enviar coordenadas infinitas ao OpenGL.

- LUNET-424 (em revisão): Preview Android agora preserva o início e o fim de toques rápidos entre eventos de 90/120 Hz e os Updates fixos, mesmo quando o dedo move antes da atualização. Buffer interno sem List/ToArray por MotionEvent; evita falhas intermitentes de captura Pressed nos joysticks opt-in.

- SAT calcula separação correta quando um polígono contém outro; polígonos sem área não produzem empurrão inválido.
- Medições de alocação isoladas de outras coleções de testes, preservando a exigência de zero bytes no loop; falha concorrente reproduzida também na base anterior.
- Correções rápidas removem apenas a diretiva using, preservando código na mesma linha e comentários; ordenação preserva global using, CRLF e comentários, e recusa blocos ambíguos/condicionais.


### Added

- LUNET-435 / #629: cenários Juntas e Filtros/eventos dentro do módulo Colisões do Laboratório; pêndulo, trilho, impulso, colisão filtrada, raycast e contadores de entrada/saída de sensores e contatos, com reinício e troca segura de mundo. SAT e carga 1/64 preservados; validação Android específica ainda pendente.

- Fase 4 / Tilemaps completos (em revisão): ponte imutável `TileMap.Create/WithTile/WithLayerSettings/RenameLayer/AddLayer/RemoveLayer/MoveLayer` para autoria de mapas JSON v1. Preserva dados antigos, valida camadas/células/IDs e atualiza maior tile após remoção; o Tile Studio visual continua Fase 5.

- LUNET-435 (em revisão): cenário opcional de 64 corpos Box2D no módulo Colisões do Laboratório, comparável com o caso de 1 corpo pelo Profiler, reset seguro e testes de integração; desempenho no Android ainda precisa de medição real.

- LUNET-436 / Issue #495: jogo reproduzível de validação conjunta do gate, descarte seguro do atlas de `SpriteFont.CreateDefault` e exportação `TileMap.ToJson()` compatível com JSON v1, preservando camadas, visibilidade, colisão e Unicode; auditoria integral da Fase 4 e roteiro consolidado. Aprovações anteriores reconciliadas sem concluir o gate; underruns de áudio e demais bloqueios reais continuam explícitos.

- Fase 4 / LUNET-414: aba Profiler no workspace preserva a última captura medida no Preview rápido/isolado após Stop e permite compartilhar o relatório; coleta continua opt-in em ▥ Perf. Não altera projetos ou executa jogo em segundo plano.

- LUNET-414 (em revisão): métrica opt-in visível no Profiler do Preview para tamanho estimado RGBA8 de texturas vivas, pico e quantidade de objetos GL (inclui render targets sem double count), com testes. VRAM total, buffers, GPU time e áudio underruns continuam não medidos.

- LUNET-435 (Fase 4, Laboratório em revisão): tela Colisões alterna SAT original e simulação real Box2D (bola, chão, sensor e reset) no mesmo módulo 10/12, sem alterar projetos existentes.

- LUNET-435 (Fase 4, expansão em revisão): cápsulas/segmentos, juntas revoluta/prismática, rotação e força de corpos, filtro por categoria, remoção de fixtures, contatos de fim e eventos de sensores (início/fim), com testes e documentação gerada; não altera projetos existentes.

- LUNET-435 (em revisão): primeiro incremento de física completa com backend Box2D.NET em C# gerenciado, corpos, fixtures de círculo/caixa, gravidade, juntas de distância, contatos iniciados e raycast. Sem alterar jogos salvos; validação Android e itens avançados pendentes.

- LUNET-433 (em revisão): grade de interface 2D responsiva para menus e inventários, com cálculo de colunas por largura, altura total e consulta virtualizada O(1), hit-test e TouchGridView com seleção, rolagem e renderização de janela, compatível com TouchScrollArea; exemplo C# offline e sem alocação no layout.

- LUNET-430 (em revisão): font atlas TrueType gerado offline em C# (`TrueTypeFont.Bake` e `Content.LoadTrueTypeFont`), integração com SpriteBatch, métricas proporcionais, cache de fonte, testes e limites de memória.

- LUNET-431 (em revisão): layout responsivo de UI horizontal/vertical com flex, espaçamento, padding e alinhamento transversal; converte safe area em bounds para controles mobile, sem GC por quadro.

- LUNET-429 (em revisão): `TouchListView` para listas grandes de missão/inventário com scroll inercial, hit-test por linha, seleção sem clique acidental ao arrastar e desenho apenas das linhas visíveis.

- LUNET-428 (em revisão): TouchToggle para menus mobile de opções, com paletas on/off, captura por dedo, testes e guia offline executável.

- LUNET-427 (em revisão): TouchScrollArea para painéis verticais de inventário, missão e menus mobile, com inércia, limites, multitoque, indicador visual proporcional de scroll (GetThumbBounds) e clip por SpriteBatch; testes e guia offline.

- LUNET-425 (em revisão): mediana/P95, pior frame e engasgos por cadência observada no Profiler de Preview Android, com janela circular sem GC e cobertura para 60/90/120 Hz. Não confundir frame pacing com tempo GPU.

- LUNET-423 (em revisão): precisão dos controles virtuais, resposta exponencial/sensibilidade, zona morta contínua opcional, identificação/reserva do dedo multitouch e cancelamento; padrões antigos preservados.

- LUNET-422 (em revisão): escala Fit/Fill em GraphicsDevice e GameConfiguration para preencher a tela preservando proporção (Fill recorta excedentes); alternância testável no módulo Gráficos do Laboratório 2.0 e compatibilidade dos toques.

- LUNET-421 (em revisão): Camera2D.Follow estável entre taxas de atualização, ClampToWorld com zoom/rotação e opção LIMITES na página Câmera do Laboratório, com testes de qualidade e alocação.

- LUNET-420 (em revisão): instrumentação opt-in de tempos CPU Update/Draw e contagem de passos do GameHost, exibidas e agregadas no Profiler Android; não mede GPU e não altera projetos existentes.

- LUNET-419 (em revisão): botão Perf no Preview Android, com janela de métricas reais de FPS, CPU Tick, draw calls, triângulos, alocações gerenciadas, heap e GC. Dados coletados só quando ligado; não inventa tempo GPU, métricas de áudio ou custo separado de Update/Draw.

- LUNET-418 (em revisão): Laboratório 2.0 com índice, 12 módulos offline prontos para Run, navegação anterior/próxima e testes reais de animação, partículas, tilemap/A*, SAT, bitmap fonts, nine-slice e UiTheme oficial. Template separado do ProjectTemplates, sem alterar projetos existentes.

- LUNET-416 (em revisão): `Camera2D.GetWorldViewBounds` calcula a AABB visível sob zoom/rotação para recortar TileMap.Draw sem corte de cantos, com testes de precisão e alocação.

- LUNET-415 (integrado PR #358; DEVICE pendente): `TileMap` JSON v1 em camadas, tileset, colisão, viewport culling e integração com A* e colisão AABB de personagens, com guia offline e testes no host portátil. Tile Studio/DEVICE pendentes.

- Helpers `DebugDraw.Polygon`, `Ray`, `Axes` e `Grid`: geometria de depuração transformada, limites/validação antes de desenhar e zero alocação no loop; página 7 pronta no Laboratório (LUNET-413).

- `Lunet.Scenes.Scene2D`, `Entity2D` e `Component2D`: organização opcional de movimento/desenho, ownership exclusivo, percursos em ordem de inserção sem alocação e flags independentes; sexta página pronta para Run no Laboratório (LUNET-412).

- `Lunet.UI.TouchButton`/`TouchButtonStyle`: clique ao soltar com captura por ID, estados/cancelamento/disable e desenho de fundo/texto com cores configuráveis, sem alocação no loop; quinta página executável do Laboratório com clique, arraste, disable, pausa e reposicionamento por LayoutRect (LUNET-410).

- `Lunet.UI.LayoutRect`: âncoras, pivôs, margens Fixed/Stretch e composição de retângulos aninhados, sem alocação por cálculo; guia offline de UI com redimensionamento e toque alinhado (LUNET-409).

- `UiTheme`: paletas locais imutáveis Dark/Light/HighContrast aplicáveis a botões, sliders, fundo, painel e texto, sem estado global; teste de desenho e ausência de alocação por quadro (LUNET-417, em revisão).

- `TouchSlider` e `TouchSliderStyle`: arraste contínuo ou em passos, captura por dedo, cancelamento e estado desabilitado; demonstração executável na página 4 do Laboratório, sem copiar código (LUNET-411).

- `SpriteFont.FromBitmap` e `BitmapGlyph`: fontes bitmap personalizadas sobre textura/atlas, métricas proporcionais, deslocamento, Unicode/fallback e layout sem alocação no loop; guia offline de placar (LUNET-408).

- APIs `SpriteAnimationClip`/`SpriteAnimator`, `Tween` e `ParticleEmitter`/`ParticleSettings`: animação, transições e partículas code-first, sem alocação no loop. Guias offline completos para projetos Em branco.
- `NineSlice` e `SpriteBatch.Draw(panel, ...)`: painéis/botões redimensionáveis com cantos preservados, recorte de atlas, escala das bordas e compressão proporcional, sem alocação por desenho; guia offline interativo (LUNET-407).


- `Lunet.Pathfinding`: A* em grade com custos/obstáculos, quatro/oito vizinhos sem cortar cantos, buffers reutilizáveis sem alocação por busca e guia interativo offline (LUNET-406).

- `Camera2D`: posição, zoom, rotação, conversão mundo/vista e toque no mundo; lote com câmera opcional em `SpriteBatch`, HUD sem câmera, terceira página do modelo Laboratório e guia offline interativo (LUNET-403).
- Consultas `Geometry.Distance`, `ClosestPoint` e `Intersection` para círculos, pontos e AABBs, sem alocação; guia offline com demonstração de colisão no Preview (LUNET-402).
- Candidato exato e entrega do roteiro integral da Fase 3 no portal (LUNET-303); aprovações ZIP/C6 reconciliadas sem aprovar o gate inteiro.

- Identidade Framework / IDE / Studio code-first, um Product e um projeto, política Visual ↔ Source e backlog classificado (ADR 0007).

- Importar ZIP na tela de projetos: restaura projetos exportados pelo Lunet, aceita lunet.json na raiz, cria cópia numerada quando o nome já existe e rejeita ZIP inválido sem deixar projeto parcial.

- Ferramentas → "Medir o editor com arquivos grandes" (tempos no aparelho para decidir sobre virtualização) e auditoria técnica da Fase 3 com roteiro de teste.
- Preview isolado (opção em Configurações): o jogo roda em processo separado, e travas ou falta de memória não derrubam o IDE (ADR 0006).
- API do framework com exemplo em cada tipo, parâmetros e retornos descritos; testes garantem a cobertura e que os exemplos compilam.
- Recuperação de alterações não salvas com até cinco versões por arquivo; a tela de recuperação permite escolher a versão, e o menu Ferramentas oferece acesso manual enquanto houver um buffer pendente.
- `AgentsChat.md`: registro assíncrono de entregas, revisões, bloqueios e passagem de trabalho entre agentes.

- Git no aparelho (`Lunet.Git`, C# puro, ADR 0005): status, diff, commit, histórico, ramos, reverter, mesclar, buscar, pull, push (HTTPS com token) e clonar; painel em ⋯ → Ferramentas → Git.
- Inspector do jogo em execução (botão 🔍 no Preview): campos por reflexão, atributos `Range`, `ReadOnly`, `Hidden`, `Multiline`, `Color`, `File`, `Asset`, `Group`, `Tooltip`, `Inspect` e `Inspector<T>` customizado; edição ao vivo.
- Classificação de mudanças entre Runs (só corpos × reinício necessário) no status.
- Layout do workspace: painel embaixo ou à direita (automático por orientação), divisória arrastável, largura do Explorer, layouts salvos.
- IDE: formatar documento, renomear símbolo (recusa conflitos), correções rápidas (using faltando/sobrando, ";", "você quis dizer", ordenar usings), estrutura do arquivo, informações do símbolo, dobrar código, multi-cursor, minimapa, atalhos de teclado físico, comandos de linha (duplicar, apagar, mover, comentar, indentar), configurações e exportar logs.
- Compilação incremental: árvores de sintaxe reaproveitadas e resultado em cache quando nada mudou.
- `PieceTable` (estrutura de texto para documentos grandes) e menu ⋯ reorganizado em categorias.
- Busca no projeto inteiro (maiúsculas, palavra inteira, regex) e item "Documentação do símbolo" no menu; campo de busca da documentação legível.
- Documentação offline no app: painel com guias, busca e navegação por namespaces, tipos e membros (gerado de XML docs por `Lunet.Docs`); "Explicar na Documentação" na dica do símbolo; API do framework documentada.
- Lista de projetos: toque longo abre exportar ZIP e excluir projeto (com confirmação).
- `Sprite` (região, origem, cor, escala, rotação) e o contexto OpenGL preservado ao ir para segundo plano.
- Preview pede o modo de tela de maior taxa de atualização (90/120 Hz onde houver).
- Conteúdo: `Content.LoadJson<T>`, `Content.LoadAtlas` (`TextureAtlas` com regiões e pivô), `Content.UnloadTexture` e `Localization` (`Game.Localization`, idiomas em `Data/strings.<idioma>.json`, reserva e formatação).
- Entrada: `TouchCollection` (sem alocação) e `Pointer` unificado com bordas de pressionar/soltar.
- Gráficos: `BlendState`, `SamplerState`, `Viewport`, recorte por lote (`Begin(clip:)`), `RenderTarget2D`, `Shader`/`Material`, `DebugDraw`, `PixelPerfect`, `Density` e `SafeArea`; backend OpenGL ES com FBOs, blend, scissor e programas de shader.
- Modelo "Laboratório" com segunda página de gráficos (mistura, shader, amostragem, recorte, alvo de desenho, pixel perfect e área segura).
- Áudio: `AudioMixer` (`Audio`) com barramentos Master/Sfx/Music e próprios, fade de efeitos e de música, `Music` em streaming (`Content.LoadMusic`) e pausa automática em segundo plano; backend Android com MediaPlayer.
- Entrada: `Gamepad` (botões, sticks, gatilhos), giroscópio e `Haptics.Vibrate`; app em segundo plano pausa o jogo.
- Modelo de projeto "Laboratório", que testa música, volume, fade, vibração, acelerômetro, giroscópio, controle, pinça/giro, joystick e botão de tela.
- Framework: `GameServices`, `Dispatcher` (thread do jogo), `Timers`, `ObjectPool<T>`, `Transform2D`, `Ray2D`, `Geometry` (segmentos, polígonos, SAT), gestos DoubleTap/Pinch/Rotate e `VirtualStick`/`VirtualButton`.
- Explorer: painel lateral com a árvore do projeto (pastas recolhíveis, novo arquivo/pasta, renomear, excluir com confirmação); operações protegidas contra sair do projeto e contra apagar `lunet.json`/entrada.
- Recuperação após crash: buffers de trabalho em `.lunet/autosave` a cada pausa na digitação, apagados ao salvar; o app oferece recuperar ao reabrir.
- `LICENSE.md`: licença proprietária provisória (sem redistribuição, modificação ou exploração comercial sem autorização; código exibido no app é só educacional; jogos dos usuários pertencem a eles).
- Planejamento no repositório: especificação integral (`docs/SPEC.md`), ROADMAP cobrindo as 16 fases, critérios, riscos e aceitação, rotina de desenvolvimento com auditoria de fechamento de fase (`docs/DEVELOPMENT.md`, `docs/audits/`), `CLAUDE.md` e `tools/roadmap-status.sh`; testes que garantem que o ROADMAP cobre todas as fases do spec.
- `Lunet.slnx` e `release-notes.json` nas releases.
- Editor de código: realce de sintaxe C#, números de linha, desfazer/refazer (com junção de digitação), indentação automática, autocompletar em chips, localizar/substituir (com regex), ir para definição, dica do símbolo, referências e diagnósticos ao vivo (Roslyn). Biblioteca `Lunet.Editor` testada em desktop.
- Fonte bitmap embutida (`SpriteFont`, `SpriteBatch.DrawString`) com acentos do português; `SpriteSheet`; filtro de textura (`TextureFilter.Point`).
- Salvamento (`Save.Save/Load`) em JSON por chave, gravação atômica; teclado (`Input.IsKeyDown/IsKeyPressed`) e acelerômetro; `MathEx`, `RandomSource` (determinístico) e `Circle`.
- Modelo de projeto "Demo: Coletor de moedas", que exercita texto, gestos, som, salvamento e aleatório; escolha de modelo ao criar projeto.
- Gestos: Tap, LongPress, Drag e Swipe (`Input.Gestures`), entregues a um único passo de `Update`.
- Áudio: `SoundEffect`/`SoundInstance` (volume, pan, pitch, loop), `Content.LoadSound` e backend Android com SoundPool.
- Pipeline de conteúdo: decodificador PNG próprio, `ContentManager` com cache, `IContentSource` e importação de PNG para `Content/Textures` pelo app.
- Framework: `Game`, passo fixo, `SpriteBatch`, `Texture2D`, resolução virtual com letterbox e toque.
- Compilador Roslyn com diagnósticos (arquivo/linha/coluna) e referências em memória.
- Runtime: carregamento do jogo em contexto descartável; exceções do jogo não derrubam o app.
- Projetos: `lunet.json`, template inicial, salvamento atômico, proteção contra caminhos fora do projeto, ZIP.
- App: botão Run, Preview OpenGL ES com Stop/Restart/Pause/Step, painéis Problemas e Console, referência rápida.
- CI: testes, APK e releases de desenvolvimento a partir da `main`; testes de regras de dependência.

- Estrutura Android inicial, armazenamento local de projetos C# e exportação ZIP.
- Workflow de build e publicação do APK como artifact de CI.

### Changed

- A rotina de fechamento de cada fase agora exige roteiro detalhado de teste no aparelho e aprovação explícita do usuário, registrados na auditoria antes de avançar.
- Instruções compartilhadas migradas de `CLAUDE.md` para `AGENTS.md`, com referências e teste de existência atualizados.
- ROADMAP: itens sem validação em aparelho voltam a pendentes; resumo da Fase 3 e README alinhados ao estado registrado.

### Fixed

- Inspector vazio no modelo Coletor de moedas: `score`, `best` e `lives` agora aparecem (`[Inspect]`).
- Build Android do painel Git: `System.IO.Path` explícito e remoção da atribuição indevida ao parâmetro de progresso `_` na inicialização do repositório.

- Barra do editor: com 6 botões o ⋯ (menu, onde fica "Exportar projeto (ZIP)") saía da tela em aparelhos estreitos; os botões agora dividem a largura.
- **Perda de código ao sair do Preview:** ao parar o jogo o editor era recriado vazio e o salvamento seguinte gravava esse texto vazio por cima do arquivo. Agora só se salva o que o editor realmente carregou (`EditorSession`), e o texto é salvo antes de a tela ser recriada. Também evita regravar um arquivo renomeado ou apagado.
- Ao criar projeto, escolher outro modelo agora desmarca o anterior (os botões de opção não tinham id).
- Laboratório: botão para ligar/desligar o pixel perfect e botão de resolução virtual alternativa; em aparelhos com escala já inteira o pixel perfect não muda nada, e agora dá para forçar uma escala fracionada.
- As releases de desenvolvimento agora usam sempre a mesma chave de assinatura; antes cada build tinha uma chave nova e o Android recusava atualizar uma sobre a outra. **Ao instalar esta versão, desinstale a anterior uma única vez (exporte os projetos em ZIP antes).**

### Performance

- O caminho quente do framework (Tick, SpriteBatch, texto, gestos, timers) não aloca por quadro, verificado por teste; `Input.Gestures` passou a ser `ReadOnlySpan<Gesture>` e `DrawState` virou struct.

### Deprecated

- Nada.

### Removed

- Nada.

### Security

- Projetos ficam no armazenamento privado do aplicativo nesta etapa.
