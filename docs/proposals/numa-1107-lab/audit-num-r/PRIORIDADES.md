# Backlog priorizado das lacunas (caminho crítico para um Numa 1.0 usável)

Base: [MATRIZ.md](MATRIZ.md) (HEAD `88d7450`). Ordem = valor ao usuário no caminho crítico; **proposta de engenharia [prop]**, não decisão. Tamanho: S (dias), M (1-2 semanas), L (várias semanas). "Congelado" refere-se a: ADD-0028 (simulação visual fora do produto; `TheSimulationIsNotInTheProduct`), hashes congelados 1.8.4 (`apps/urbe/csharp/legacy-v184-visual.lock.json`, 4/4 intactos; `apps/urbe/` fora de `csharp/` não se toca), `.urbe/mapa.json` e `.urbe/mundo.json` nunca reescritos, e a regra ADD-0033 (recursos novos de escrita são sintaxe `.md`; sem limitadores). Itens que mudam persistência, protocolo ou tecnologia estrutural exigem ADR (NN-011) e, no que toca direção, decisão do proprietário (ver DECISOES.md).

| # | Lacuna (req/escopo) | Valor ao usuário | Tam. | Depende de | Conflito com congelados? |
|---|---|---|---|---|---|
| 1 | **Fatia vertical de variáveis e referências** (`@PersonagemA = Claudio`): sintaxe `.md`, identidade estável, reconhecimento no editor, leitura e exportação (PDF/DOCX/EPUB/HTML), reabrir, renomear, diagnóstico de inexistente. S03, R04 | Máximo: é o exemplo-prova obrigatório (10 §3) e a base de tudo que é "dinâmico" | L | ADR de sintaxe/persistência (NN-011); DP-NUM-03 (autoridade de ID) | Não, se a declaração viver no `.md` (ADD-0033). Não pode tocar `mapa/mundo`. Não reintroduz simulação. |
| 2 | **Inspector semântico**: localizar declaração, alterar valor, listar consumidores. S06 | Alto: torna #1 manipulável sem editar texto | M-L | #1 | Não |
| 3 | **Runtime reativo mínimo**: grafo de dependências entre notas/blocos, invalidação, ciclos, erro, cancelamento (hoje cada bloco ` ```calculo `/`dados`/form calcula isolado). S02 | Alto: "documentos dinâmicos" só existem de verdade com isso | L | #1; reaproveita `Calculus/*` | Não |
| 4 | **Um só caminho de mutação com as invariantes do editor** (histórico, autoria protegida, eventos) para editor, plugin, IA e futura capability; corrigir `PluginHost.WriteNoteAsync` (`PluginHost.cs:174-185`, sem histórico/evento) e testar equivalência. R16 (precedente), S10, S12 | Alto, barato: evita perda silenciosa e é pré-requisito de capabilities | S-M | nenhuma (local ao Numa) | Não |
| 5 | **Diagnóstico de referência de primeira classe** (alvo ausente / incompatível / revogado) e API de links quebrados em `KnowledgeIndex`; cobrir F4. R07, R24 | Alto: referência quebrada hoje é invisível fora do assistente | S-M | pode preceder #1; ganha estados com R02 | Não |
| 6 | **Restauração diagnostica plugins/dependências ausentes** (F5) e **abrir vault com nomes só de caixa** (F3: hoje recusa inteiro) . R23, R21 | Médio-alto: recuperação confiável; F3 também é "limitador" (ADD-0033) | S (F5), M (F3) | F3 exige escolha de comportamento (somente leitura/aviso) | Não; F3 deve preservar bytes e `mapa/mundo` |
| 7 | **Fixture completa da beta 70 e teste de abrir/fechar/reabrir idêntico**, com backup antes de migrar. R11 | Alto para quem já tem vault (todo usuário) | M | #1/#8 definem o novo formato | Não toca arquivos de cidade; fixture só leitura |
| 8 | **Entidades/tipos/campos/derivados + banco do usuário** (SQLite ou outro; transações; snapshot por operação tipada; prova SAF Android). R06, R12, R22, S04, S05 | Alto, mas depois de #1-#3: "aplicação de estoque" do mandato | L | ADR de tecnologia (nenhuma imposta por 10 §5); #1-#3; prova T2 (E/18:49); Android real não alegado | Não; **mudança estrutural** (NN-005/NN-011) |
| 9 | **Sandbox de execução de código** (Wasmtime planejado; hoje `UnavailableCodeRunner`). S11 | Médio: IDE "executa" código; hoje só edita e prévia HTML | L | ADR; plano `WASMTIME-PLAN-20261121.md` | Não |
| 10 | **Defeito no servidor eco-sync**: `ServerTests.InvalidAndOversizedPayloads_...` falha 3/3 aqui (`ServerTests.cs:259`, `HttpIOException`). Diagnosticar se é ambiente (proxy) ou 413 com corpo não lido | Alto para a confiança do sync; pode ser só ambiente | S | nenhuma; dono é `platform/eco-sync` (fora do meu escopo de escrita) | Não |
| 11 | **Concessões e capabilities no Numa**: preview de abrangência, revalidação por operação, contrato versionado de capability com teste em 2 hosts. R14-R16, R02 (modalidades) | Médio hoje (um usuário); alto quando houver compartilhamento/IA externa | L | G2 e contrato E/17; DEC-0074 (IdP); #4 | Não |
| 12 | **Sync de preferências e de estudo por tipo** (classificar campos, teste negativo de segredo/caminho; estudo pessoal por padrão, grant explícito). R09, R10 | Médio: continuidade entre aparelhos sem expor segredo | M | DEC-0074; grants (#11) | Não; `.urbe/*` hoje é recusado no sync de propósito |
| 13 | **Anexos com origem/licença e disponibilidade offline seletiva**; "sem espaço". R08 | Médio | M | R28 (proveniência de direitos) | Não |
| 14 | **Publicação como snapshot de dependências transitivas**, com falha explícita por dependência revogada. R13 | Médio | M | #1, #5, R02 | Não |
| 15 | **Manifesto de projeto Numa->Mai** (recursos, revisões, dependências, direitos) no lugar de pasta+caminhos esperados; IA real. R17 | Médio | M-L | #11; IA real e IdP (DEC-0074) | Não |
| 16 | **Suíte com rede desligada e empacotamento sem Hub** como teste. R18 | Baixo (já atendido por desenho) | S | nenhuma | Não |
| 17 | Documentação: matriz feedbacks/requisitos, IDs para requisitos de 10 §3/§5, mapa de UX e acessibilidade (G-01..G-09). R03, R19, R20 | Médio (gate de entendimento) | M | nenhuma | Não |

## Caminho crítico sugerido [prop]
`#4 + #5 + #10` (curtos, independentes, endurecem o que existe) em paralelo com `ADR de sintaxe` -> `#1` -> `#2` -> `#3`; `#7` assim que o formato de #1 estiver fixado; `#8` só depois do gate. `#11-#15` ficam sujeitos a G2/DEC-0074.

## O que NÃO fazer (congelados/regras)
- Nenhuma tarefa acima reintroduz mundo, cidade, mapa, vida, clima ou decoração (ADD-0028). A constelação UC-71/72 (`Constellation.cs`) já existe como substituto e não deve virar base do app.
- Não modificar `apps/urbe/src/**`, `apps/urbe/index.html` (hash congelado) nem reescrever `.urbe/mapa.json`/`mundo.json`.
- Não declarar "validado em aparelho" nenhum item (ADD-0035); entra em `known_issues`.
- Não afirmar que a 1.0 é "estável": o estágio é do proprietário (ADD-0034; DP-NUM-01).
