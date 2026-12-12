# Caminho único de mutação de notas (NUM-R16)

Item 4 do backlog da auditoria (`docs/proposals/numa-1107-lab/audit-num-r/PRIORIDADES.md`). Missão #1107; G2 dispensado, não aprovado.

## Decisão

`Urbe.Core.Mutation.NoteMutationService` (porta `INoteMutationHost`) é o caminho de escrita de texto de notas para quem não é o editor. Ordem fixa: vault gravável, caminho válido, modo (criar/atualizar), revisão esperada (SHA-256 do texto lido), autoria protegida, gravação verificada pelo host; só depois entra o registro: versão em "Versões anteriores" com o autor de quem pediu, documentos em memória, histórico gravado e evento `Mutated` (que o app liga a "nota:salva"). Recusa ou falha de gravação não muda nada (disco, memória, histórico, eventos). Não existe "apagar" na porta: `TrashAsync` delega à rota única da lixeira (`DeleteNoteAsync`), que grava a lixeira antes de remover o arquivo e guarda o último texto. As mutações são serializadas, então a guarda de revisão não sofre corrida.

Autores: pessoa = sem autor; plugin = `plugin:<id>`; Assistente = nome do agente (`assistente` quando anônimo). Autoria de IA: pessoa e Assistente sem motor usam a guarda do editor; plugin é mais estrito (não cria, move, troca nem remove selo: `AllowsUserAuthorshipEdit`); o motor do Assistente (`SealsManagedByEngine`) compõe os seus. Desfazer verificado passa só com `ExpectedUndoContent` exato.

Fiação (Client): `MainView.Mutation.cs` (host), `PluginHost.cs` (`WriteNoteAsync`), `MainView.Assistant.cs` (criar, salvar, desfazer verificado). Plugin guarda o texto que leu de cada nota e o envia como revisão esperada.

## Auditoria dos caminhos de escrita

| Caminho | Antes | Agora |
|---|---|---|
| Plugin `PluginApi.WriteNoteAsync` | sem histórico, autor, evento, documento nem guarda de conflito | roteado pelo serviço |
| Assistente criar (`IAssistantApp.CreateNoteAsync`, fora de Personalização/) | gravava e adicionava documento; sem evento | roteado |
| Assistente salvar (`SaveNoteForAssistantAsync`) | histórico só com `by`; sem revisão esperada | roteado (histórico sempre; revisão = texto do `doc` lido) |
| Assistente desfazer verificado (`WriteBackVerifiedUndoAsync`) | guarda do editor via `SaveNoteAsync`, sem histórico | roteado (`ExpectedUndoContent`) |
| Assistente lixeira | `DeleteNoteAsync(confirmed)` | inalterado (já é a rota única da lixeira) |
| Editor `SaveNoteAsync` (MainView.cs) | guarda de autoria + gravação + `RecordSaved` + evento | **não roteado** (abaixo) |
| Personalização (`WriteVaultFileAsync`, criar via assistente em Personalização/) | gravação direta | não roteado, de propósito: arquivos de configuração do app (tema, layout), não notas; têm leitura e aplicação próprias |
| Grafos (`.grafo.json`, incluindo o mapa da sessão de estudo), páginas, tutorial, recuperação de falhas, voz (Android), AtlasMap | `SaveExistingTextFileAsync` direto | não roteados, de propósito: cada um é um artefato com formato e guarda próprios (grafo aberto mantido em sincronia pelo caminho dos grafos, páginas do estúdio, texto da voz), não o texto de uma nota da pessoa; rotear criaria versões de arquivos que o histórico de notas não restaura nem exibe |
| Importação de documentos (`ImportSelectionAsync`, só caminhos novos) | `WriteVaultFileAsync`, sem evento | roteada (criar, pessoa): documento, evento; sem versão (nada é substituído; o que já existe com outro texto é mantido) |
| Reescrita de links após renomear (`RelinkAsync`) | `SaveNoteAsync` do editor, sem versão | roteada (atualizar, pessoa, revisão do texto lido): versão do texto anterior, evento |
| Sessões de estudo (`.estudo.json`: linha de base, "Marcar como revistas", novas fontes) e rascunho do podcast da sessão (`MainView.StudySessions.cs`, `MainView.Podcast.cs`) | `SaveNoteAsync` do editor: sem versão, sem "nota:salva" na criação | roteadas por `SaveNoteByPersonAsync` (pessoa; atualizar com a revisão do texto que o app tem, criar quando não existe): versão do texto anterior (salvas dentro de 5 s viram uma versão, como no editor), evento; mantém o aviso de publicações afetadas e a leitura de nova da pasta alterada fora |
| Cópia de conflito (`SaveAfterOutsideChangeAsync`, nota alterada fora do app) | `WriteVaultFileAsync` (documento, sem evento) | roteada (criar, pessoa): documento, evento; sem versão (nada é substituído). A regravação após reler a pasta usa a rota de quem pediu |
| Renomear referência semântica | já pelo serviço | inalterado |
| Dados tipados | loja própria fora do vault (ADR-0055) | não escreve notas |
| Restauração de vault/backup (`ImportTransaction`) | transação própria byte a byte | não roteada: substitui o vault inteiro, tem exclusividade e verificação próprias |
| Sync (`FolderSyncVault.Put`) | `SaveExistingTextFileAsync` | **diverge de propósito**: aplica o estado remoto já decidido pelo protocolo (com diário e conflito próprios), não é edição de um autor; histórico/autoria/evento locais não se aplicam |

## Por que o editor não foi roteado

O editor grava o histórico enquanto a pessoa digita (`CaptureEditorHistory`, janela de 5 s), antes do salvar; rotear o salvar pelo serviço duplicaria versões ou mudaria o agrupamento. Também tem recriação de nota apagada fora do app (CST-101) e recuperação por falha de armazenamento ligadas à interface. Regra de autoria: uma só, `NoteMutationService.RefusesAuthorship`, consultada pelo serviço e pelo salvar do editor. Equivalência no app real: `MutationPathEquivalenceUiTests` (editor, plugin, Assistente, renomeação semântica, links, importação, dados tipados) e `MutationPathEquivalence2UiTests` (sessões de estudo, rascunho do podcast, cópia de conflito; cada um provado por mutação: voltar ao salvar antigo/gravação direta o reprova). Equivalência: `NoteMutationServiceTests.TheSameMutationByEditorPluginAndAssistantLeavesTheSameAuditableRecord` compara o registro do serviço (pessoa, plugin, Assistente) com a captura que o editor faz (`LegacyHistory.Capture` sem autor): mesmo caminho, texto substituído, instante, revisão e evento; só o autor difere.

## Divergências residuais

- Editor, grafos, páginas, Personalização, restauração de vault e sync seguem com caminho próprio (tabela acima, com o motivo de cada um).
- Mudança observável: a criação do rascunho do podcast e da cópia de conflito passam a disparar "nota:salva"; as sessões de estudo ganham versão em "Versões anteriores".
- Evento: gravação de plugin não vai para "nota:salva" dos plugins (evita laço); criação pelo Assistente passou a disparar "nota:salva". Mudança de comportamento observável.
- Revisão de Assistente vem do `UrbeDocument` lido; se o editor tiver o mesmo texto não salvo, a regra anterior (recusar nota aberta com alterações) continua.
- `UrbeDocument.Revision` (contador) e `NoteRevision` (hash do texto) são conceitos distintos; só o segundo é usado pela guarda.
- Sem contrato público de capability: o serviço é a base para a futura camada (NUM-R14..R16), que depende de ADR e do contrato E/17 (G2 dispensado pelo proprietário na #1107, não aprovado).
- Não validado em aparelho; testes headless.
