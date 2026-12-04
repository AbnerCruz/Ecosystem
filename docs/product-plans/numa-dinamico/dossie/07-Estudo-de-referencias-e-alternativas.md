# 07 — Estudo de referências externas, alternativas e riscos

[Índice](00-Indice.md) · Anterior: [Dinamismo](06-Numa-dinamico-e-interativo.md) · Próximo: [Auditoria interna](08-Auditoria-interna-integral-por-subsistemas.md)

## 1. Metodologia e conclusão provisória

Confrontar soluções existentes antes de escolher linguagem, banco ou arquitetura. Estudar mecanismos, não copiar produtos inteiros. Comparar modelos de documentos, data binding, grafos de dependência, tipos, inspeção, persistência e isolamento. Referências são precedentes de mecanismos, não prova de que uma biblioteca serve ao Android ou de que um produto externo implementa a visão inteira. A investigação anterior foi documental; não executou benchmarks nem protótipos dessas bibliotecas.

A primeira conclusão corrige a direção inicialmente sugerida: não começar por uma linguagem própria completa ou por banco central obrigatório. Existem mecanismos maduros; precisamos escolher o que aproveitar e qual contrato integra os sistemas já presentes no Numa.

## 2. Referências comparadas

| Referência | Mecanismo de interesse | Adaptação ao Numa | Limitação/contraponto |
|---|---|---|---|
| Typst | Linguagem incorporada ao documento; valores, conteúdo, funções, módulos | Referências e composição no fluxo de escrita | Não resolve sozinho edição visual de objetos persistentes nem apps operacionais |
| Coda | Documentos com fórmulas, `@` para objetos, tabelas, controles, botões e automação | Documento como superfície de interação | Arquitetura de serviço não transplantável automaticamente a arquivos local-first |
| Observable Runtime | Dataflow reativo, dependências e diagnóstico de ciclos | Recálculo dependente da fonte e não da ordem de apresentação | Contexto de execução próprio, não persistência ou semântica documental completa |
| Power Fx | Fórmulas declarativas, tipos, registros, tabelas, ações | Candidato .NET a expressões e recálculo | Peso, compatibilidade Android/AOT e semântica a validar |
| Excel | Árvore de dependências, cadeia de cálculo, invalidação | Recálculo seletivo e resultados compartilhados | Grade e referências por células não devem definir o modelo inteiro |
| Tana | Nós, campos estruturados e supertags | Entidades e esquemas emergentes | Modelo de armazenamento e UX próprios; não copiar indiscriminadamente |
| Obsidian Bases | Propriedades em arquivos Markdown, views e fórmulas | Dados estruturados sem converter tudo em SQL | Não constitui sozinho banco relacional transacional |
| Unity | Inspector, referências e serialização | Manipular objetos através de campos e descritores | Inspector pode não chamar setters C#; validações do Numa não devem ser contornadas |
| Glamorous Toolkit | Inspectores extensíveis, contextualizados por objeto | Visualizações específicas por tipo | Não impor a UI e runtime de outro ambiente |
| Ink | Variáveis, estado, condições, escolhas na narrativa | Narrativa interativa e educação adaptativa | Domínio narrativo especializado; não precisa virar linguagem única do Numa |
| Word | Controles de conteúdo vinculados a dados estruturados | Vinculação persistente no documento | Não equivale a recálculo reativo universal |
| SQLite | Banco transacional local, SQL, índices e relações | Banco do usuário e/ou índices | Restrições de concorrência, filesystem/SAF, sincronização |
| Ink & Switch | Local-first: propriedade, offline, colaboração | Preservar controle dos dados, autonomia e portabilidade | Sincronização é projeto próprio, não propriedade automática de arquivos |

### 2.1 Typst

```typst
#let personagem = "Claudio"
#let idade = 25
#personagem tem #idade anos.
```

O conteúdo pode ser valor passado a funções; modos de markup, código e matemática coexistem. A contribuição é integrar computação e escrita, não adotar a sintaxe literalmente. Referências de Typst por `@` são referências a rótulos, não equivalentes automaticamente ao `@Personagem` imaginado. [Scripting](https://typst.app/docs/reference/scripting/) · [Syntax](https://typst.app/docs/reference/syntax/) · [Referências](https://typst.app/docs/reference/model/ref/).

### 2.2 Coda, Tana e Obsidian

Coda usa controles nomeados, fórmulas, registros e botões em documentos. É uma referência conceitualmente próxima por combinar documento e aplicações. Tana permite supertags e campos estruturados; Obsidian Bases permite visualizar e consultar propriedades de arquivos Markdown locais. Aprendizado: distinguir a informação da representação, permitir evolução de texto simples para estruturas e não tornar banco SQL obrigatório. [Coda Help](https://help.coda.io/) · [Tana Supertags](https://tana.inc/docs/supertags) · [Obsidian Bases](https://help.obsidian.md/bases) · [Properties](https://help.obsidian.md/properties).

### 2.3 Observable e Excel

Observable define variáveis e seus inputs no runtime; mudanças invalidam dependentes e ciclos causam diagnóstico. Excel mantém árvore de dependências, cadeia de cálculo e marcação de células a recalcular. A ordem visual do documento não precisa ser a ordem de cálculo. Numa deve evitar reconstruir todo vault a cada alteração. Ainda é necessário lidar com dependências de consultas (mudança de conjunto), revisão e cancelamento. [Observable Runtime](https://github.com/observablehq/runtime) · [Excel Recalculation](https://learn.microsoft.com/office/client-developer/excel/excel-recalculation).

Exemplo de dependência:

```text
Preço (12,50) ─┐
               ├─ Valor do estoque (3.000) ─┬─ Relatório
Quantidade 240 ┘                            ├─ Gráfico
                                            └─ Publicação
```

Alteração de preço invalida os dependentes, não todo o vault. Um artefato exportado permanece congelado; uma publicação editável pode sinalizar mudança.

### 2.4 Unity, Glamorous Toolkit e Word

Unity fornece precedentes de manipulação de campos e referências entre objetos; seu Inspector pode agir diretamente sobre dados serializados sem chamar getters/setters C#. Numa deve centralizar invariantes e não reproduzir esse bypass. Glamorous Toolkit demonstra inspectores contextuais e extensíveis: matriz, personagem, mídia e objeto gráfico não exigem o mesmo editor visual. Word permite vincular controles a fontes de dados; algumas modalidades exigem ação explícita para persistir edição. [Unity: serialização](https://docs.unity.com/en-us/engine/6000.3/manual/programming-environment/code-reload-serialization/script-serialization/how-unity-uses) · [Glamorous Toolkit](https://gtoolkit.com/) · [Word/Office data binding](https://learn.microsoft.com/en-us/visualstudio/vsto/how-to-update-a-data-source-with-data-from-a-host-control?view=visualstudio).

### 2.5 Ink e local-first

Ink permite narrativa com variáveis, condições, escolhas e estado. Deve inspirar futuras narrativas e materiais adaptativos, sem obrigar a adoção de sua linguagem. A pesquisa local-first distingue controle local e colaboração: arquivos locais ajudam a portabilidade, mas não resolvem conflitos, distribuição ou controle de acesso sozinhos. [Ink](https://www.inklestudios.com/ink/) · [Ink & Switch: Local-first software](https://www.inkandswitch.com/local-first/).

## 3. Motor de expressões: alternativas

| Alternativa | Benefício | Problema |
|---|---|---|
| Expandir interpretador existente (`PluginScript` ou adaptar subconjunto) | Controle, compatibilidade, dependências menores | Crescimento de manutenção, conversões e semânticas inadequadas ao domínio |
| Power Fx | Tipos, fórmulas declarativas, registros, tabelas, recálculo | Peso, integração, AOT, escopo, segurança, dependências externas |
| NCalc | Avaliação de expressões e parâmetros relativamente leve | Não oferece sozinho modelo de tipos, reatividade, persistência ou identidade |
| Adaptar motores atuais por contrato comum | Preserva CAS, consultas e plugins especializados | Exige ponte de valores, referências, erros e invalidação |

A proposta revisada não escolhe um motor ainda. Power Fx distingue fórmulas de comportamento/ações; `RecalcEngine` oferece `UpdateVariable` e `SetFormula`. Exemplo conceitual (verificar assinatura real da versão adotada):

```csharp
var engine = new RecalcEngine();
engine.UpdateVariable("Preco", 12.5);
engine.UpdateVariable("Quantidade", 240);
engine.SetFormula("Total", "Preco * Quantidade",
    (nome, valor) => AtualizarInterface(valor));
```

[NCalc](https://ncalc.github.io/ncalc/) · [Power Fx overview](https://learn.microsoft.com/en-us/power-platform/power-fx/overview) · [RecalcEngine.cs](https://github.com/microsoft/Power-Fx/blob/main/src/libraries/Microsoft.PowerFx.Interpreter/RecalcEngine.cs).

Comparar no Numa: precisão decimal e matemática simbólica, unidades, listas/registros, nomes/acentos e locale, diagnósticos, funções puras, limites de execução, cancelamento, memória, tempo inicial, tamanho APK, trimming/AOT, licenciamento, manutenção, integração com `Calculator`, `DataQuery`, `PluginScript`, eventos e escopos. Não duplicar matemática apenas para obter fórmula inline. Não aceitar divisão por zero silenciosa em domínio financeiro/científico; não confundir a semântica permissiva de plugins com a do núcleo. Nenhuma biblioteca foi homologada.

## 4. SQLite e Android

O armazenamento atual é uma pasta selecionada via SAF. SQLite necessita garantias de arquivo/bloqueio e transações; um provedor de documentos não equivale necessariamente a filesystem POSIX local. SQLite é adequado a armazenamento local com baixa concorrência de escritores, mas o arquivo remoto compartilhado não é solução cliente-servidor; locking e falhas de rede podem comprometer integridade. [When to use SQLite](https://sqlite.org/whentouse.html) · [SQLite over a network](https://sqlite.org/useovernet.html).

Estudar: local do banco ativo, backup consistente (incluindo journal/WAL quando aplicável), import/export, troca de vault, interrupções e recuperação, migração de esquema, conflitos externos, sincronização futura, autorizações, consistência entre transação SQLite e arquivo Markdown. Tratar banco autoritativo, índice reconstruível e cache como classes distintas. Não substituir arquivos de notas.

## 5. Inspector e Explorer

O Explorer localiza e seleciona entidades; Inspector mostra tipo, origem, valor, campos, restrições, relações, dependências e operações. Exemplo: Explorer Romance → Capítulos, Personagens (Claudio, Helena), Variáveis, Funções; Inspector de Claudio mostra `@Protagonista`, nome Claudio, idade 25, 27 ocorrências e 3 relações (ilustrativos). A seleção é uma conveniência da UI, não uma nova autoridade de dados. O Inspector deve invocar serviços de mutação com validação, permissões e histórico, não escrever por fora.

## 6. Questões de semântica e comportamento

A reatividade deve distinguir referência, estado, expressão, controle, ação, automação, persistência e projeção (06). Avaliação pura não produz efeitos; leitura/export não registra vendas nem altera estoque. Estados históricos preservam idade do personagem no capítulo correto; documentos assinados e transações não mudam retroativamente. Não obrigar todas as informações a serem dinâmicas. Sintaxe `@` precisa proteger e-mail, menções literais, código, escapes, nomes similares. Referências quebradas e dependências circulares têm diagnósticos. Limites de memória, profundidade e custo evitam travamento. Usar revisões para evitar exportações inconsistentes.

## 7. Experimentos antes da decisão

| Experimento | Aceite |
|---|---|
| Referência inline | Identidade preservada em Fonte/Visual/Leitura |
| Renomeação | Referências mantidas |
| Escopo | Projetos independentes sem colisão |
| Recálculo | Invalida apenas dependentes necessários |
| Ciclos | Diagnóstico sem travamento |
| Persistência | Recuperação após interrupção |
| Exportação | PDF/DOCX/EPUB/HTML consistentes |
| Histórico | Versões anteriores preservadas |
| Inspector | Manipulação validada de múltiplos tipos |
| SQLite Android | Prova de armazenamento, segurança e recuperação |
| Power Fx/NCalc | Compatibilidade, memória, tamanho e tempo |
| Segurança | Renderização sem efeitos colaterais |

Não abandonar Markdown, não reescrever editor sem evidência, não fixar linguagem completa, não fundir todos os motores, não escolher SQLite antes dos testes. Adotar como direção de estudo referências dinâmicas, tipos comuns, reatividade transversal, Inspector, isolamento explícito de código e preservação de documentos estáticos. A implementação deve partir da auditoria interna a seguir.
