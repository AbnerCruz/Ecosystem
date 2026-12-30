# Editor nativo e teclado de programação

## Editar com o teclado Android

Toque no código para abrir seu teclado. O Lunet acrescenta uma barra horizontal acima dele. **Desfazer** e **Refazer** ficam à esquerda, inclusive quando estão indisponíveis. Deslize o restante da barra para ver pares, pontuação, Tab, redução de recuo, cursor e busca. O Android continua cuidando do teclado, dos acentos, da composição e da seleção. O campo de código mantém a configuração existente de suprimir sugestões de prosa. Se o IME estiver compondo texto, confirme a composição antes de usar um comando que mude o buffer.

**Inserir bloco** coloca o cursor na primeira linha interna. Com seleção, envolve o trecho e acrescenta um nível de recuo. Parênteses, colchetes e aspas envolvem a seleção. Desfazer e refazer restauram o trecho e a seleção. No teclado físico, Tab e Shift+Tab usam o mesmo recuo do complemento, Ctrl+Shift+B insere bloco, Ctrl+Z desfaz e Ctrl+Y refaz.

## Assinatura, símbolos e abas

Em uma chamada C#, a faixa de assinatura destaca o parâmetro sob o cursor, encontra a chamada interna e oferece as sobrecargas, quando houver. Toque no contador para alternar e no × para fechar. **Buscar símbolo no projeto** (Ctrl+T) pesquisa tipos e membros declarados no código. F12 abre a definição no projeto ou a documentação offline disponível para aquele símbolo. Use **Voltar à posição anterior** (Alt+←) para retornar ao ponto de partida.

Tocar em um arquivo no Explorer substitui a aba padrão. Pressione o arquivo e escolha **Abrir em nova aba** para mantê-lo aberto além da padrão. Toque no × da aba ativa para fechá-la. O Lunet grava arquivo ativo, abas e seleção/rolagem por jogo. O histórico de edição de cada arquivo continua em memória ao alternar arquivos ou voltar do Preview. Ao reabrir o aplicativo, o conteúdo vem dos arquivos salvos ou do fluxo de recuperação de alterações. Um arquivo alterado externamente recebe histórico novo quando é recarregado.

## Vários cursores (LUNET-559)

Na casca Avalonia, Alt+clique acrescenta um cursor e Ctrl+D acrescenta a próxima ocorrência da seleção. Sem seleção, o primeiro Ctrl+D seleciona a palavra sob o cursor. No toque, o comando «Selecionar próxima ocorrência» fica no menu do arquivo e na paleta de comandos. Digitar, apagar, colar e as setas valem para todos os cursores. Desfazer reverte a edição inteira num passo só. Esc, um clique ou um toque no código voltam a um cursor. O autocompletar e a informação do símbolo leem só o cursor principal.

## Comparação e validação

- A base na 1000588 colocava Desfazer/Refazer e os símbolos na mesma faixa rolável de 46 dp, e inseria delimitadores isolados. A F4 reserva 48 dp e fixa os dois primeiros botões. Inserir um bloco completo com o cursor dentro passa de chaves, quebras de linha e posicionamento manuais para um toque quando a tecla está visível. A assinatura ocupa uma linha de 48 dp enquanto a chamada estiver ativa. A altura efetiva do teclado depende do IME, da orientação e da fonte.
- Acode [#2374](https://github.com/Acode-Foundation/Acode/issues/2374) descreve perda de foco em toques rápidos, e [#2540](https://github.com/Acode-Foundation/Acode/issues/2540) discute a altura do complemento. [Godot #7639](https://github.com/godotengine/godot-proposals/discussions/7639) registra a demanda por teclas acessíveis em editores móveis. Solução local: ações sem foco próprio, uma linha, insets nativos e composição sob autoridade do [InputConnection do Android](https://developer.android.com/reference/android/view/inputmethod/InputConnection). A implementação do [Sora Editor](https://github.com/Rosemoe/sora-editor) e o [AndroidIDE](https://github.com/AndroidIDEOfficial/AndroidIDE) servem de referência de integração com o IME e apresentação de assinatura.
- O [Roslyn](https://github.com/dotnet/roslyn/blob/main/src/Features/Core/Portable/SignatureHelp/ISignatureHelpProvider.cs) separa resolução semântica de apresentação. O [LSP](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/#textDocument_signatureHelp) e o [VS Code](https://code.visualstudio.com/docs/editing/intellisense) distinguem assinatura e parâmetro ativos. A F4 usa a compilação Roslyn existente em memória e compara arquivo, revisão e cursor antes de mostrar a resposta.
- Roteiro: com teclado Android ativo, selecione uma linha, insira bloco, desfaça, refaça e digite uma chamada de dois parâmetros. Confira o parâmetro nomeado e alterne a sobrecarga. Busque um método de outro arquivo, abra e retorne ao mesmo ponto. Abra uma aba extra, alterne, feche a ativa, rode o Preview e reabra o projeto. Repita com texto longo, acentos, composição, rotação, fonte de sistema grande, atalhos físicos e rede desligada.
- A bateria xUnit verifica os contratos puros. O fluxo de captura do Android 13 verifica uma chamada semântica no editor real, a presença da barra e a ocultação do IME pelo Back. Medição no moto g32, TalkBack, composição com teclado de terceiros e comparação de tempo/foco em aparelho físico não foram feitas.

## Informação do símbolo (LUNET-558)

Na casca Avalonia, parar o mouse por 500 ms sobre um identificador C# mostra a assinatura e o resumo XML-doc do símbolo. No toque, o comando «Info do símbolo» (menu do arquivo e paleta de comandos) mostra o mesmo conteúdo para o símbolo sob o cursor; Ctrl+I faz o mesmo no teclado físico. O cálculo usa o `EditorAssistant` do autocompletar, fora da thread de UI, e é cancelado ao digitar, rolar ou mover o mouse para fora do identificador. Símbolos da API do Lunet usam o resumo do catálogo de documentação offline.
