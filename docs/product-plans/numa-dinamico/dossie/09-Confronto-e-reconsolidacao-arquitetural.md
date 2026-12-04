# 09 — Confronto Numa atual × Numa Dinâmico: reconsolidação arquitetural

[Índice](00-Indice.md) · Anterior: [Auditoria interna](08-Auditoria-interna-integral-por-subsistemas.md)

## 1. Conclusão fundamentada

O Numa atual já tem dinamismo especializado, mas não uma infraestrutura semântica transversal suficientemente abrangente. O problema central é interoperabilidade interna. Não é resolvido apenas com SQL, um Inspector, IA, editor de código ou uma linguagem proprietária. A proposta é conectar fontes e consumidores com identidades, tipos, referências, dependências, operações e projeções. Preservar arquivos reais, autoria comum, especializações existentes, privacidade e histórico. Não iniciar uma reescrita integral sem evidência; tampouco acrescentar mecanismos isolados indefinidamente.

## 2. Matriz de confronto

| Subsistema | Natureza atual | Integração dinâmica | Direção recomendada |
|---|---|---|---|
| VaultReader/Writer | Persistência | Parcial | Preservar contratos, testar transações entre fontes |
| Identidade de documentos | Persistente | Parcial | Generalizar IDs estáveis para elementos referenciáveis |
| DocumentStore | Estado/revisão | Parcial | Evoluir integração, separar committed/draft/projeções |
| NoteLibrary | Organização | Parcial | Preservar |
| MainView | Orquestração UI/domínio | Parcial | Reduzir responsabilidades de domínio, reunir rotas de operação |
| Editor Fonte/Visual | Interativo | Parcial | Preservar, introduzir elementos semânticos com round-trip |
| MarkdownEngine | Parser/render | Parcial | Estender contrato para referências e projeções |
| PropertiesPanel | Propriedades | Limitada | Precursor do Inspector |
| NoteTemplateEngine | Geração | Limitada | Preservar preenchimento estático; adicionar vínculo opcional |
| Forms | Declarativo/interativo | Limitada | Vincular a tipos, operações e validações |
| Calculator | Computacional | Escopo local | Preservar CAS/unidades; conectar valores |
| DataQuery | Computacional | Fonte isolada | Preservar, ampliar fontes e relações |
| GraphDocument | Visual/relacional | Parcial | Conectar entidades sem confundir associação visual e domínio |
| KnowledgeIndex | Índice | Parcial | Indexação semântica e referências reversas |
| Publicações | Composicional | Relativamente avançada | Generalizar referências; uniformizar projeções e snapshots |
| Vídeo | Temporal | Especializada | Preservar timeline e integrar bindings quando útil |
| Leitura/estudo/flashcards | Interativo/persistente | Especializada | Preservar fontes, estados pessoais e referências históricas |
| Plugins/PluginScript | Programável | Contextual | Integrar valores sem eliminar isolamento |
| Agentes | Operacional | Contratos específicos | Ferramentas semânticas, validação, revisão, privacidade |
| IDE | Autoria de código | Especializada | Integrar sem tornar obrigatória; runtime geral opcional |
| Banco | Não identificado para usuário | Ausente no recorte | Candidato SQLite, após contrato e provas |

Esta matriz reconcilia a classificação da auditoria com decisões de destino de cada componente. Não transforma toda funcionalidade listada em “pronta” nem atribui maturidade empresarial.

## 3. Problema ilustrativo: produto em cinco contextos

Hoje uma nota poderia conter `Produto: Disco abrasivo`; frontmatter `preco: 12.50`; CSV `Disco abrasivo,12.50,240`; calculadora `preco = 12.50`; plugin `estoque = 240`. Não é inevitável duplicar, pois já existem consultas e referências específicas. A arquitetura não garante, uniformemente, que todos apontem à mesma informação.

Proposta: uma entidade Produto (Nome Disco abrasivo, Preço 12,50, Quantidade 240), com total derivado R$ 3.000,00. Nota: “Possuímos 240 discos abrasivos, ao custo unitário de R$ 12,50”; calculadora: `@Produto.Preco × @Produto.Quantidade`; tabela Produto/Estoque/Total; relatório “Valor patrimonial do estoque: R$ 3.000,00”. O protótipo permitia editar preço e quantidade e atualizava todas as representações. Demonstração, não implementação. A regra de domínio deve validar números negativos, unidade/moeda e permissões. Uma venda histórica usa preço registrado, não preço vivo.

## 4. Responsabilidades comuns (não necessariamente módulos)

| Responsabilidade | Contrato esperado |
|---|---|
| Identidade semântica | ID de valor, entidade, campo e escopo; referência não dependente apenas de nome |
| Sistema de tipos | Valores, estruturas, restrições, tipos especializados e adaptadores |
| Resolução | Nome/ID/contexto/revisão → valor ou diagnóstico; origem rastreável |
| Vinculação | Conecta fonte e consumidor, direção e política de edição explícitas |
| Dependências reativas | Invalidação, recálculo seletivo, ciclo, propagação de erros, cancelamento |
| Operações/transações | Validação, permissões, revisão esperada, histórico e recuperação |
| Projeção | Editor/Fonte/Visual/Leitura, tabelas/gráficos, exportadores e mídia |

Não criar sete frameworks sem necessidade. Começar pelo contrato mínimo verificável. Não tornar `MainView` o runtime semântico. Não fundir interpretadores de cálculo, plugin, SQL e timeline. Preferir adaptadores finos e serviços de domínio no Core.

## 5. Diagrama-alvo conceitual

```text
 Editor / Inspector / Explorer / IA / Formulários / Plugins
                     ↕ operações e resolução autorizadas
 Núcleo semântico: identidades, escopos, tipos, objetos, referências
                     ↕ dependências, expressões, snapshots e eventos
 Adaptadores de persistência: Markdown | JSON/YAML | SQL | fontes externas
                     ↕ valores e contratos
 Serviços especializados: matemática | consultas | estudo | vídeo | IA
                     ↕ projeções
 Leitura | gráfico | tabela | documento | aplicação | publicação/export
```

A direção das dependências de código deve ser definida nos experimentos. O diagrama é de responsabilidades e fluxo, não uma prescrição de assemblies nem hierarquia rígida. A infraestrutura semântica deve ser independente de UI, com eventos e interfaces de plataforma apropriados. Cada fonte mantém autoridade sobre dados próprios. Um índice semântico pode ser reconstruído. Banco não define toda informação.

## 6. Inspector universal e Explorer

O Explorer localiza/organiza/pesquisa/seleciona. Inspector apresenta propriedades, origem, tipo, validação, operações, dependências, referências, histórico e relação com contexto. Usar descritores e editores específicos, com caminho de mutação compartilhado. Exemplos do protótipo de inspeção:

| Seleção | Campos ilustrativos | Ocorrências |
|---|---|---:|
| Personagem `@Protagonista` | Nome Claudio; Idade 25; Olhos Azuis | 27 |
| Variável `@Gravidade` | Valor 9,8; Unidade m/s²; Grandeza física | 12 |
| Gráfico `@Vendas` | Fonte VendasMensais; Barras; agrupamento Mês | 3 |
| Elemento de vídeo `@Titulo` | Texto Introdução; Opacidade 100%; Duração 4 s | 2 |

Os números não são dados reais. Não presumir que um formulário genérico basta para matriz, curva, gráfico ou relações. Preservar interfaces especializadas e expor inspeção contextual. Campos derivados são somente leitura quando não há operação inversa definida.

## 7. Regras de comportamento e segurança

- Texto estático é válido e não precisa ser convertido. Markdown puro continua funcionando.
- Fonte de verdade única por informação; caches e projeções têm autoridade explícita e são reconstruíveis.
- Identidade é separada de nome e valor; mover/copiar/renomear/excluir/restaurar têm semântica definida.
- Resolver `@` apenas em contextos explícitos; proteger e-mails, URLs, exemplos, inline code, cercas, escapes e nomes ambíguos. Não usar substituição global de texto.
- Leitura e renderização são puras; ação com efeito colateral exige comando, validação, autorização e registro. Limitar CPU/memória/profundidade/saída.
- Valores privados não viram globais; escopo de vault, projeto, nota, bloco e sessão deve ser definido. IA não é autoridade de consistência.
- Ciclos e referências ausentes são diagnósticos, não zero ou string vazia silenciosa. Dependências dinâmicas/consultas requerem invalidação por conjunto quando muda pertinência de registros.
- Diferenciar referência viva, contextual, histórica e snapshot. Exportar com revisão consistente das dependências transitivas; artefato final permanece fixo. Não regenerar mídia automaticamente a cada mudança.
- Operações sobre fonte autoritativa devem respeitar autoria protegida, undo, revisão esperada, permissões, recuperação, conflitos externos e estado de vault. Exportadores não precisam suportar toda interatividade; quando formato é estático, materializar valores ou declarar limitação.
- SQL, plugins, JS e agentes não recebem acesso irrestrito ao vault nem podem usar renderização como canal de mutação.

## 8. Ordem revisada de trabalho (proposta, não implementação aprovada)

| Fase | Entrega e gate |
|---|---|
| 0 — Reconciliação arquitetural | Mapear rotas de leitura/escrita e eventos; provar consistência Editor/IA/Plugin/Store/arquivo; separar estado committed e rascunho. |
| 1 — Identidade e referências | Contrato mínimo para símbolos, valores, escopo e resolução; identidade persistente. |
| 2 — Documentos dinâmicos | Referências inline, preservação Fonte/Visual, leitura e exportações; prova vertical com duas notas. |
| 3 — Inspector/Explorer semântico | Criar/localizar/inspecionar/alterar por serviço validado; navegação e ocorrências. |
| 4 — Reatividade | Grafo mínimo de dependências, invalidação seletiva, ciclos, erros, cancelamento, revisão. |
| 5 — Tipos e entidades | Objetos, esquemas, campos e relações; preservar valores simples. |
| 6 — Persistência estruturada | Banco do usuário, CRUD/consultas/transações, migração e recuperação; validar SQLite Android. |
| 7 — Integração transversal | Adaptadores de matemática, dados, formulários, grafos, publicações, estudo, mídia, plugins e IA. |
| 8 — Documentos e aplicações interativas | Controles, condições, ações, interfaces vinculadas e automações autorizadas. |

A sequência da conversa anterior colocava banco depois de tipos e expressão; a descoberta de divergência de caminhos impõe fase 0. Não é necessário serializar todas as frentes; o grafo real de dependências deve orientar execução. Exportações e IA entram cedo na fatia vertical, mesmo que a integração ampla seja posterior. Não declarar “concluído” por criar apenas infraestrutura sem experiência observável.

## 9. Primeiro experimento vertical

Declaração `@PersonagemA = "Claudio"`; duas notas diferentes contêm `@PersonagemA chegou à cidade.` O Inspector altera o nome. A experiência precisa atravessar o ciclo real do Numa, não ser HTML de demonstração.

- [ ] Identidade persistente independente de nome/valor.
- [ ] Editor reconhece referência e preserva a fonte.
- [ ] Inspector altera valor na fonte autorizada.
- [ ] Duas notas atualizam conforme a política de leitura/rascunho.
- [ ] Alterar valor não apaga as referências.
- [ ] Salvamento preserva bytes/semântica e autoria protegida.
- [ ] Fechar/reabrir aplicativo mantém estado.
- [ ] Renomear variável mantém consumidores; colisões são diagnosticadas.
- [ ] PDF, DOCX, EPUB e HTML mostram valor correto; expandir a ODT/PPTX e demais caminhos quando pertinente.
- [ ] IA localiza e manipula por ID mediante permissão, com revisão e diff.
- [ ] Referência inexistente gera diagnóstico explícito.
- [ ] Notas comuns, e-mails, código e Markdown existente continuam funcionando.

Todos os checkboxes são critérios ainda não verificados nesta consolidação. Se a fatia falhar, corrigir o contrato antes de escalar para esquemas, banco, funções e aplicações. Medir custo em Android real, incluindo o aparelho-alvo moto g32, e registrar evidências separadas de headless/CI. Não substituir validação por mock.

## 10. Matriz de riscos

| Risco | Gravidade | Verificação/mitigação |
|---|---|---|
| Divergência entre representações em memória | Crítica | Rastrear caminhos e eventos; teste cruzado plugin/editor/IA/arquivo/store |
| Perda de referência na edição visual | Crítica | Round-trip, seleção, undo, copiar/colar, edição de trechos |
| Exportadores discordam | Crítica | Snapshot e fixtures de PDF/DOCX/EPUB/HTML e outros formatos |
| Corrupção/inconsistência na persistência | Crítica | Falha/interrupção, backup, concorrência, revisão e recuperação |
| Recálculo integral de vault | Alta | Invalidação seletiva; medir tempo, memória, UI e cache |
| Ciclos | Alta | Diagnóstico, limites, teste de ciclos diretos/indiretos |
| MainView cresce como núcleo de domínio | Alta | Contratos Core e adaptadores, testes independentes de UI |
| Múltiplos interpretadores incompatíveis | Alta | Modelo de valor comum, testes de conversão e erros |
| Alterações não autorizadas de agente/plugin | Alta | Permissão, validação, revisão, auditoria; leitura sem efeitos |
| Complexidade para usuário comum | Alta | Divulgação progressiva, Inspector e escrita comum |
| Histórico reescrito retroativamente | Alta | Revisões, escopos e snapshots explícitos |
| SQLite em SAF/rede | Alta | Experimentos de locking/armazenamento, estratégia de backup e sync |

## 11. Experimentos adicionais e decisões em aberto

- [ ] Fixar versão de referência do repositório e inventariar caminhos reais de execução, incluindo componentes legados e testes existentes.
- [ ] Definir gramática, escape e suporte à sintaxe `@`; decidir como preservar identidade no Markdown sem metadados frágeis.
- [ ] Definir semântica de escopo/projeto, shadowing, imports, cópia/movimentação e colisões.
- [ ] Comparar Power Fx, NCalc, adaptadores e interpretação mínima: Android, AOT, precisão, tipo, unidades, orçamento, segurança, licença e manutenção.
- [ ] Definir estratégia de reatividade eager/lazy e política de renderização durante digitação, revisionamento e assinaturas descartáveis.
- [ ] Provar persistência transacional e recuperação no Android SAF/desktop, troca de vault e backup de registros.
- [ ] Provar referências históricas e exportação reprodutível com dependências transitivas.
- [ ] Definir como tabela/coleção, grafo e relações de domínio interoperam sem duplicar dados.
- [ ] Reconciliar planos 2.5/2.6 e bugs/pendências de estabilidade, sem marcar itens como concluídos por esta auditoria.
- [ ] Definir fronteira de UI, Designer, IDE e low-code; validar com escritores, estudantes e operação empresarial, não apenas programadores.

## 12. Decisões sugeridas versus aprovadas

O proprietário expressou desejo de dinamismo/interatividade, reutilização de declarações, Inspector e banco; não aprovou uma gramática, SQLite, Power Fx, estrutura de módulos, cronograma ou reescrita. As recomendações documentais: preservar Markdown, não impor linguagem completa, usar fontes autoritativas explícitas, reatividade e referências transversais, Inspector, integração e isolamento. São direção de estudo, não uma autorização de desenvolvimento. O estudo interno precede escolha de tecnologia. Nada foi implementado neste pacote.

## 13. Continuidade e fontes

Os relatórios 01–04 estabelecem capacidades e aplicações; 05–06 expressam intenção e invariantes; 07 traz precedentes e alternativas; 08 confronta o produto consigo mesmo; 09 transforma isso em hipóteses, decisões abertas e provas de aceite. Fontes primárias: [Consolidação Numa 2.6](https://github.com/AbnerCruz/Ecosystem/blob/main/docs/product-plans/urbe/Numa_Consolidacao_2.6.md), [Core](https://github.com/AbnerCruz/Ecosystem/tree/main/apps/urbe/csharp/src/Urbe.Core), [Client](https://github.com/AbnerCruz/Ecosystem/tree/main/apps/urbe/csharp/src/Urbe.Client), [MainView](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/MainView.cs), [PluginHost](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/PluginHost.cs), [DocumentModel](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/DocumentModel.cs), [PublicationSources](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/PublicationSources.cs), [VisualMarkdown](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/VisualMarkdown.cs), [Excel Recalculation](https://learn.microsoft.com/office/client-developer/excel/excel-recalculation), [Observable Runtime](https://github.com/observablehq/runtime). Ver fontes específicas por tema em cada documento.

**Conclusão:** a transformação deve ser medida pela capacidade de todas as ferramentas operarem sobre informação compartilhada e autorizada, mantendo responsabilidades especializadas. A infraestrutura precisa ser útil mesmo sem IA, sem SQL para notas comuns e sem código para a maioria dos usuários. O próximo passo técnico não é uma implementação massiva: é validar a fatia vertical e reconciliar os contratos internos que ela atravessa.
