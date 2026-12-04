# 06 — Numa Dinâmico: mudança de paradigma e limites

[Índice](00-Indice.md) · Anterior: [Autoria semântica](05-Autoria-semantica-e-linguagem.md) · Próximo: [Pesquisa externa](07-Estudo-de-referencias-e-alternativas.md)

## 1. Hipótese do proprietário

O proprietário identificou “estático” como descrição da dificuldade que não conseguia formular. A construção anterior acrescentava capacidades dinâmicas sobre uma base percebida como estática, quando o Numa desejado é fundamentalmente dinâmico e interativo. Essa formulação é uma visão de produto, não uma descrição literal de todo o código existente: a auditoria posterior mostra vários subsistemas já dinâmicos. O problema técnico mais preciso é a falta de interoperabilidade semântica transversal entre esses subsistemas, não a ausência absoluta de dinamismo (08 e 09).

## 2. Mudança conceitual

| Perspectiva tradicional | Perspectiva dinâmica opcional |
|---|---|
| Texto | Informação referenciável |
| Propriedade | Valor/variável tipada |
| Nota | Documento semanticamente estruturado |
| Tabela | Coleção de objetos |
| Link | Referência semântica, quando apropriada |
| Gráfico | Projeção de dados |
| Formulário | Interface de manipulação |
| Checklist | Estado computável |
| Grafo | Rede de relacionamentos |
| Plugin | Extensão comportamental |
| Publicação | Projeção do conhecimento |
| Editor | Ambiente de autoria |
| IA | Agente operacional |

Não substituir todos os elementos à força: um link editorial pode não ser uma relação de domínio; um texto livre não precisa de tipo ou ID de cada palavra. A tabela é um contraste de possibilidades, não migração obrigatória.

## 3. Reatividade demonstrada

No protótipo industrial apresentado, controles permitiam alterar `@Produzidas` (100 a 1500, passo 10, inicial 850) e `@Rejeitadas` (0 a 100, respeitando total, inicial 23). Definições:

```text
@Aprovadas = @Produzidas - @Rejeitadas
@Qualidade = @Aprovadas / @Produzidas
```

Documento: “Durante o turno foram produzidas 850 peças, das quais 827 foram aprovadas, representando uma qualidade de 97,29%”. Dashboard: gráfico de rosca com aprovadas 827 e rejeitadas 23. Regra: se qualidade ≥98%, atende à meta; caso contrário, investigar causas. Alterar o valor atualiza fórmula, texto, gráfico e diagnóstico. O diagnóstico é resultado de regra, não inferência da IA. A demonstração era interativa no chat, não recurso comprovado do APK.

## 4. Seis princípios

1. Identidade — informações estruturadas podem ter identidade própria, independentemente de onde são exibidas.
2. Referenciabilidade — elementos autorizados podem ser consumidos por outros elementos.
3. Composição — elementos simples podem formar estruturas complexas.
4. Reatividade — mudanças de fonte invalidam dependentes, que se atualizam conforme política de avaliação.
5. Interatividade — manipulação por interfaces sem necessidade de código.
6. Projeção — diferentes representações da mesma fonte sem duplicar sua autoridade.

Diagrama inicial: informação (valores/objetos/entidades) → núcleo semântico e reativo (referências, lógica, dependências, tipos, funções, eventos) → editor, Inspector e armazenamento → experiências dinâmicas (documentos, aplicações, gráficos, IA). Refinamento posterior: armazenamento é fonte/adaptador, não interface equivalente ao Editor; a arquitetura final é proposta em 09.

## 5. Separar conceitos que estavam misturados

| Conceito | Exemplo | Comportamento |
|---|---|---|
| Referência | `@Personagem.Nome` | Resolve identidade/valor |
| Estado | Quantidade atual | Persiste ou vive na sessão |
| Expressão | Preço × quantidade | Produz valor derivado |
| Reatividade | Atualiza quando preço muda | Invalidação/recálculo |
| Interatividade | Controle de preço | Entrada explícita do usuário |
| Condicional | Aviso de estoque | Projeção dependente de estado |
| Ação | Registrar venda | Altera estado mediante operação |
| Automação | Relatório periódico | Evento/agenda explícita |
| Persistência | Salvar venda | Compromisso de estado durável |
| Projeção | Gráfico de vendas | Apresentação do valor |

Modalidades ilustrativas:

```text
@Personagem = "Claudio"
@Total = @Preco * @Quantidade
@Status = se(@Estoque > 0, "Disponível", "Esgotado")
@Produtos = Estoque onde Quantidade > 0
@GraficoVendas = Grafico(@Vendas)
@Quantidade = ControleNumerico(0, 1000)
RegistrarVenda(@Produto, @Quantidade)
```

A última linha é operação com efeito colateral, não expressão para executar ao renderizar. O controle não deveria ser confundido com o valor de domínio: é uma representação que lê/escreve por um contrato. O exemplo não fixa sintaxe.

## 6. Tempo, história e contexto

Um personagem tem 25 anos no primeiro capítulo e 60 no último. Se ambos usarem a idade atual como referência viva, ao mudar o valor ambos passam a dizer 60. O protótipo permitia variar idade de 25 a 80, inicial 60; duas referências vivas acompanhavam o valor; referência contextualizada mantinha 25 no capítulo I e atual no XII. Mesmo problema em contratos, relatórios financeiros, registros médicos e industriais. Precisamos distinguir:

- referência viva, resolvida conforme estado atual;
- referência contextual (escopo ou instante narrativo/operacional);
- referência fixada em revisão ou valor histórico;
- exportação congelada, reprodutível.

Não construir banco temporal complexo por antecipação; começar por escopo e revisão explícitos e definir semântica de retenção. Uma publicação final deve poder permanecer congelada mesmo que a fonte evolua.

| Informação | Comportamento adequado |
|---|---|
| Nome de personagem em desenvolvimento | Vivo se desejado |
| Saldo atual | Reativo |
| Contrato assinado | Congelado |
| Relatório histórico | Revisão correspondente |
| Documento externo | Preservado e verificável |
| Progresso de estudo | Pessoal |
| Vídeo exportado | Artefato produzido |
| Memória privada de agente | Acesso controlado |
| Consulta | Atualizável |
| Transação concluída | Histórico auditável |

## 7. Consequências e contrapontos

Não jogar fora o editor, calculadora, plugins, grafos, formulários, publicações e mídia. Preservar suas responsabilidades e criar infraestrutura de integração. Não automatizar todas as regenerações: gerar vídeo/áudio é operação cara e pode exigir confirmação; indicar artefato desatualizado em vez de regenerar automaticamente. Não expor estados privados globalmente. Não exigir IA para consistência. Não impor modo código para escrever; acesso progressivo às capacidades. Manter notas Markdown como fonte e banco como fonte dos registros que possui.

Definição de produto sugerida na conversa: ambiente de autoria, organização e manipulação dinâmica do conhecimento, no qual informações podem ser estruturadas, relacionadas, computadas e transformadas em experiências interativas. A definição “editor de notas” é estreita para a ambição, mas mudança de identidade comercial não é pré-requisito técnico. IDE, banco e Inspector são instrumentos, não visão final. A hipótese deve ser submetida a testes, não aplaudida automaticamente.

## 8. Critério de avaliação

Para uma nova funcionalidade, perguntar: precisa de fonte de verdade própria? Que valores lê? O que altera? Que dependentes invalida? Como se representa em editor/leitura/export? Como respeita escopo, segurança, revisão e limites de custo? Se só adiciona um novo mecanismo independente, há risco de perpetuar a fragmentação. Se impõe dinamismo a conteúdo que deveria ser estático, há risco de alterar história ou de complicar o uso comum. Ver os experimentos e gates em 07 e 09.
