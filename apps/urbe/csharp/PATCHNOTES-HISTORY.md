# Urbe — Histórico compacto de versões

A descrição detalhada da versão preparada para publicação fica em PATCHNOTES.md. Ao preparar uma nova versão, transferir a anterior para este histórico em forma compacta. Não confundir PR, build de prévia e release publicada; uma versão preparada pode ainda não estar publicada.

## 2.0.0-beta.99 — versão preparada anterior

- Na edição com Conta Abi, **Retomar Conta Abi** volta a conferir o acesso ao cofre escolhido e pode renovar a sessão antes de repetir a consulta.

## 2.0.0-beta.98 — versão preparada anterior

- A barra inferior reúne os modos de leitura, edição e fonte. O menu radial dá acesso à busca, aos arquivos e ao Assistente.
- A edição com Conta Abi permite acompanhar pedidos e, quando autorizado, cancelar um pedido em andamento.

## 2.0.0-beta.87 — versão preparada anterior
- Na primeira abertura, escolha uma pasta; o Numa cria sua própria pasta de dados. Pastas antigas são preservadas, com migração assistida e verificada.
- Tabelas incluem uma representação portátil verificável, sem expor as credenciais ou a fila privada da conta.
- Notas por modelo respeitam o cofre e o destino originais; campos literais e rascunhos de formulários ficam isolados.
- A edição separada Conta Abi prepara o fluxo Conectar, ativação automática e reconexão ao mesmo cofre autenticado. Esta beta continua somente local e não habilita a Conta Abi.
- A edição Conta Abi ainda exige seu próprio build, assinatura, distribuição e validação; nenhum lançamento é comprovado por estas notas.

## 2.0.0-beta.86 — versão preparada anterior
- Corrigido cálculo de porcentagens; importação local preserva anexos de mesmo nome sem sobrescrever conteúdo; Publicações verifica imagens locais antes da exportação.
- Beta local; a edição Conta Abi permanece separada.

## 2.0.0-beta.85 — versão preparada anterior
-  Preparação interna da edição separada com Conta Abi: ativação explícita e autônoma do cofre privado e descoberta do mesmo cofre em outro aparelho da mesma conta.
- Esta beta continua local, com notas, tabelas e anexos. Não habilita Conta Abi nem sincronização entre dispositivos.
- O recurso da Conta Abi depende da implantação do servidor e da atualização assinada da edição própria; estes passos não são comprovados pela publicação da beta.

## 2.0.0-beta.84 — versão preparada anterior
- Nome do launcher alinhado ao perfil da edição com Conta Abi. A beta permanece local e a edição com Conta Abi é separada.

## 2.0.0-beta.83 — versão preparada anterior
- Preparação interna para a futura edição com Conta Abi: cópia voluntária do cofre e tabelas, sincronização de anexos e preservação de conflitos de notas. A beta continua local, sem Conta Abi ou sincronização entre dispositivos.

## 2.0.0-beta.82 — versão preparada anterior
- O backup do cofre inclui notas, tabelas e anexos. **Restaurar em nova pasta** permite recuperar o ZIP sem substituir o cofre aberto; a cópia é local e não vincula uma Conta Abi.

## 2.0.0-beta.81 — 21/12/2026
- **Conexões** mostra os links quebrados e explica se o destino está ausente ou tem mais de uma correspondência.

## 2.0.0-beta.80 — 21/12/2026
- No cálculo, `20% de 150` vale 30. `derivada de …` continua sendo derivada.

## 2.0.0-beta.79 — 18/12/2026
- Ao importar uma nota com nome já existente, você pode manter a original e salvar a cópia com um nome livre.
- A confirmação informa quais anexos não serão copiados. Se uma nota ou anexo ocupar o lugar de uma pasta necessária, o lote é recusado antes da gravação.

## 2.0.0-beta.78 — 18/12/2026
- Com um cofre aberto, vá a **Notas → Pastas → + → Tabela de dados** para criar ou abrir tabelas, sem precisar procurar na paleta de comandos. As tabelas continuam locais neste aparelho.

## 2.0.0-beta.77 — 15/12/2026
- Formulários `formulario` adicionam linhas à tabela a partir de uma nota. A validação mantém os campos preenchidos em caso de erro; o bloco `dados` mostra as linhas salvas localmente.

## 2.0.0-beta.76 — 15/12/2026
- O Inspetor permite editar o valor de uma variável sem alterar as notas que a utilizam. Preserva a âncora e as quebras de linha do arquivo.

## 2.0.0-beta.75 — 15/12/2026
- Variáveis entre notas, leitura e exportação com os valores atuais. O Inspetor mostra usos e problemas e permite renomear a referência.

## 2.0.0-beta.74 — 14/12/2026
- **Tabela de dados** fica em Comandos. Dá para criar uma tabela, colunas (obrigatória, única, referência, número) e editar uma linha. Os dados ficam neste aparelho, fora da pasta do vault, e continuam lá depois de fechar e abrir de novo.
- Um bloco `dados` com `fonte: tabela:Nome` mostra essa tabela na nota. A sincronização desses dados ainda não existe.

## 2.0.0-beta.73 — 14/12/2026
- Abra **Mais opções (⋯) → Comandos** no Explorer para acessar a paleta sem depender de um atalho. **Buscar notas** continua no mesmo menu, como ação separada.
- O botão **Mais opções** agora tem um nome acessível.

## 2.0.0-beta.72 — 13/12/2026
- A barra de formatação do Numa no Android fica acima do teclado ao editar uma nota; barras do sistema não cobrem controles.
- O teste no Android emulado confirmou que o texto permanece na nota após reabrir o app.

## 2.0.0-beta.71 — 13/12/2026
- O Numa no Linux inclui uma fonte de interface para abrir mesmo sem uma fonte padrão utilizável no sistema.
- Preferência de fonte do sistema, fontes personalizadas e nomes exportados preservados. O pacote desktop inclui os avisos de licença; o Android não recebe a nova dependência.

## 2.0.0-beta.70 — versão preparada anterior
- A ação **Nova publicação** reúne Artigo, Livro, Apresentação, Curso, Vídeo e Podcast.
- Podcast usa o projeto editável, o Estúdio e fontes Markdown; roteiros `.podcast.md` novos e legados são compatíveis, com edição e narração.
- Vídeo inicia com um projeto de cenas sincronizado. O Assistente pode criar podcasts pelo contrato editorial de publicação.
- Testes de interface e persistência cobrem criação e reabertura; não substituem o uso de voz real em aparelho.

## 2.0.0-beta.69 — 21/11/2026
- IA: corrigidos crashes em JSON de planos duplicado, reabertura do painel de etapas e ciclo de vida da WebView no Android.
- Renderização incremental de chats grandes e prévias de publicações, redução de reconstruções quando o Assistente está oculto; testes de regressão adicionados.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.69

## 2.0.0-beta.68 — 21/11/2026
- Seleção de voz e vídeo com preços e amostras; geração de publicações por tema/fontes, duração configurável, podcast com narração por voz do agente e prévia de vídeo com áudio.
- Correções de flashcards e leitura de trilha do player Android, selo de autoria da IA oculto em publicações e exportação.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.68

## 2.0.0-beta.67 — 21/11/2026
- Narração por provedor, remoção do motor de voz baixável, catálogo de vídeo remoto e configuração de memória, idioma e permissões na ficha do agente.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.67

## 2.0.0-beta.66 — 21/11/2026
- Publicações são entregues por link no chat, com cenas programadas, prévia com áudio e referência visual por quadros. Seleção única de fontes e perfis de agente com herança.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.66

## 2.0.0-beta.65 — 21/11/2026
- Cenas JavaScript editáveis no Estúdio, transições entre cenas, vozes naturais locais (Kokoro e Piper), tela Dados do aplicativo e melhorias na biblioteca de Flashcards.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.65

## 2.0.0-beta.64 — 21/11/2026
- Flashcards nativos com biblioteca própria (#1005) e movimento procedural nos vídeos: cópias por fórmula, texto letra a letra, brilho/sombra/desfoque/gradiente, recorte, componentes, câmera por cena e escolha da voz da narração.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.64

## 2.0.0-beta.63 — 20/11/2026
- Painel de etapas sem travar com muitas etapas (#1000) e create_video: o vídeo inteiro numa chamada.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.63

## 2.0.0-beta.62 — 20/11/2026
- O app passa a se chamar Numa (DEC-0060); pacote, pastas e dados continuam os mesmos.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.62

## 2.0.0-beta.61 — 20/11/2026
- Temas de vídeo prontos, cenas compostas (abertura, tópico, comparação, número, fórmula, gráfico, citação), cena pronta no Estúdio e erros de publicação que dizem o que corrigir.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.61

## 2.0.0-beta.60 — 20/11/2026
- Painel de etapas da IA com X fixo e páginas (sem travar com centenas de etapas), resumo do raciocínio à vista, e a última nota e conversa voltam só na mesma sessão de uso.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.60

## 2.0.0-beta.59 — 19/11/2026
- Integrais certas (a de (1+cos x)² em [0, 2π] dava 8π/3), sem limite de passos, resposta cortada continua sozinha, o Assistente pergunta o formato antes de produzir e monta vídeos cena por cena.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.59

## 2.0.0-beta.58 — 19/11/2026
- O Assistente entrega o vídeo pronto (narração, MP4 e legendas no vault), gráficos e fórmulas aparecem nos vídeos, o selo da IA não aparece na tela e não há pedido de permissão a cada quadro; curvas, traços que se desenham e grupos no motor.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.58

## 2.0.0-beta.57 — 18/11/2026
- Revisão de vídeo cena por cena pela IA, edição por toque e linha do tempo no Estúdio, narração que acompanha a cena, fontes da publicação ordenáveis e exportação conferida.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.57

## 2.0.0-beta.56 — 18/11/2026
- Barras de progresso com −/+, checklist por seção, leitura por páginas, notas de rodapé, marcação de instantes no YouTube, modo leitura e salvar página da web como nota.
- Revisão de formulários, comentários, adaptações no Estúdio, conversão de páginas em publicações e memória dos agentes. Corrigido o fechamento ao anexar PDFs ao Assistente.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.56

## 2.0.0-beta.55 — 15/11/2026
- O app é a pasta 1:1 (pastas e notas mudadas fora aparecem), gravações sem reler o vault, Restaurar tudo, multi-seleção com arquivos, Ordenar notas, botões que avisam quando falham.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.55

## 2.0.0-beta.54 — 15/11/2026
- Selecionar, copiar, recortar, colar e selecionar tudo no celular em todo o app; alças de seleção entre blocos no Visual.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.54

## 2.0.0-beta.53 — 15/11/2026
- Revisão completa do editor: teclado sem fechar/reabrir entre blocos, toque e cursor no lugar certo, texto da IA sem perda, desfazer da nota inteira, formatação e fórmulas corrigidas.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.53

## 2.0.0-beta.52 — 08/11/2026
- Popup do Assistente sobre o editor mostra a conversa completa, com rolagem própria e campo de escrita sempre acessível.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.52

## 2.0.0-beta.51 — 08/11/2026
- IA mantém a conversa ao fechar/reabrir a aba, abre histórico com menos latência, oferece esforço Instantâneo/Médio/Alto quando suportado e popup sobre o editor.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.51

## 2.0.0-beta.50 — 06/11/2026
- Publicações com DOCX, ODT, PPTX, slides HTML, quizzes, cálculo e dados; IA com ferramentas de documentos e evidências.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.50

## 2.0.0-beta.49 — 05/11/2026
- Digitação em notas longas mais leve: as alças de seleção de toque escondidas não refazem mais o texto inteiro a cada letra (Fonte ~40% mais rápido).
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.49

## 2.0.0-beta.48 — 04/11/2026
- Aba Estudo: navegador, YouTube oficial e arquivos do vault no painel de fonte ao lado da nota, com divisória arrastável.
- Livros PDF grandes ficam em Livros/ no vault e o Assistente os lê por partes, citando páginas.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.48

## 2.0.0-beta.47 — 04/11/2026
- Recuperação das regressões da beta.38–46: abertura do app mais leve (Assistente e motores de leitura só quando usados), abrir e trocar de nota ~3× mais rápido, índice do vault sem reconstrução a cada gravação (avisos de app sem resposta com a IA).
- Leitores redesenhados para o celular (tela cheia, barra embaixo, toque esconde as barras, pinça no PDF); abas só com duas ou mais; menu radial acima da barra do editor.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.47

## 2.0.0-beta.46 — 03/11/2026
- Painel fixado com escolha de arquivo; leitores de PDF, EPUB, slides, OCR local, navegador de estudo e YouTube; posição de leitura guardada.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.46

## 2.0.0-beta.45 — 02/11/2026
- Corrigido o fechamento do app ao enviar mensagem ou anexo ao Assistente (serviço Android em primeiro plano, PR #900).

## 2.0.0-beta.44 — 02/11/2026
- Leitura imersiva no próprio Urbe, hierarquia de Voltar/Escape e navegação PDF por página no Android.
- Reconhecimento de EPUB, apresentações e documentos com fallback externo explícito; não são leitores internos completos.
- Android e Windows publicados pelo workflow oficial.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.44

## 2.0.0-beta.43 — 02/11/2026
- Leitura documental pelo Assistente: inventário de PDFs, busca por página e texto, inspeção visual autorizada de uma página/imagem com multimodal, sem OCR local.
- Primeira publicação: Android nativo assinado em 02/11/2026; a distribuição Windows utiliza o mesmo tag e fluxo oficial.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.43

## 2.0.0-beta.42 — 02/11/2026
- Correção de Enter/IME multilinha nos editores; indicadores de progresso nativos, numeração de linhas e operações de undo/redo.
- Publicações com fontes por título/bloco, HTML de livros/slides, EPUB3 com validação EPUBCheck e ferramentas do Assistente.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.42

## 2.0.0-beta.41 — 01/11/2026
- Continuidade do planejamento em camadas, validação de evidências declaradas e abas mais compactas.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.41

## 2.0.0-beta.40 — 01/11/2026
- Planejamento adaptativo em camadas: grafo com dependências, critérios de aceite e revisão declarada; correção da perda de contexto na beta.41. Fonte: PATCHNOTES-beta.40.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.40

## 2.0.0-beta.39 — 01/11/2026
- Abas explícitas, editor mais confiável e estúdio de Publicações; PDF pelo diálogo de impressão. Fonte: PATCHNOTES-beta.39.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.39

## 2.0.0-beta.38 — 31/10/2026
- Correção do ciclo de impressão PDF Android e do papel de livros. Fonte: PATCHNOTES-beta.38.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.38

## 2.0.0-beta.37 — 30/10/2026
- Consolidação Numa: editor, permissões, agentes, acessibilidade, notas, tags e interface. Fonte: PATCHNOTES-beta.37.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.37

## 2.0.0-beta.36 — 28/10/2026
- Selos de autoria da IA administrados pelo Urbe, um por bloco, sem loop de remoção (PR #846). Fonte: PATCHNOTES-beta.36.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.36

## 2.0.0-beta.35 — 28/10/2026
- Mapas do Atlas incorporados nas notas, com salvar, descartar ou cancelar antes de navegar, trocar de aba ou voltar (PR #841).
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.35

## 2.0.0-beta.34 — 27/10/2026
- Anexos de texto reais no chat (HTML, código, até 384 KiB por arquivo), Desfazer e Refazer na barra e remoção do selo órfão ao apagar a linha. Fonte: PATCHNOTES-beta.34.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.34

## 2.0.0-beta.33 — 26/10/2026
- Proteção das marcas de autoria por bloqueio de gravação (substituída na beta.36 pelo motor de selos). Fonte: PATCHNOTES-beta.33.md.

## 2.0.0-beta.32 — 26/10/2026
- Edição/viewport estáveis, seleção da nota inteira e chat com posição de leitura preservada; cópia, seleção e edição de mensagens enviadas. Fonte: PATCHNOTES-beta.32.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.32

## 2.0.0-beta.31 — 25/10/2026
- Correção de crash e segundo envio do Assistente, formulários nativos, deduplicação segura de leituras/escritas e eficiência do executor. Fonte: PATCHNOTES-beta.31.md.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.31

## 2.0.0-beta.30 — 25/10/2026
- Release nativa Android/Windows publicada; descrição pública genérica, sem patchnote detalhado individual verificado.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.30

## 2.0.0-beta.29 — 25/10/2026
- Release nativa Android/Windows publicada; descrição pública genérica, sem patchnote detalhado individual verificado.
- https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.29

## 2.0.0-beta.28 — 24/10/2026
- Assistente com atividades organizadas, texto selecionável, clipboard, fontes, evidências, custos e imagens com exportação/zoom.
- Melhorias de retenção do histórico em memória e preservação de rascunhos. Fonte: PATCHNOTES-beta.28.md.

## 2.0.0-beta.27 — 24/10/2026
- Miniassistente contextual, grafos e incorporação de arquivos .grafo.json.
- Pesquisa web padrão sem chave de buscador; limitações do serviço gratuito. Fonte: PATCHNOTES-beta.27.md.

## 2.0.0-beta.26
- Restauração da linha de atividade do Assistente, perdida por regressão na beta.25; evidência no roadmap C#.

## 2.0.0-beta.25 — 24/10/2026
- Correções de foco, teclado e rolagem no editor e diagnóstico de teclado/toque. Fonte: PATCHNOTES-beta.25.md.

## Versões anteriores
- Consultar https://github.com/AbnerCruz/Ecosystem/releases?q=urbe-csharp-v.
- O catálogo remoto do aplicativo mostra as releases nativas com artefatos disponíveis para a plataforma.

