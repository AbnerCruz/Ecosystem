# 05 — Autoria semântica: variáveis, referências, objetos e linguagem

[Índice](00-Indice.md) · Anterior: [IDE](04-IDE-e-execucao.md) · Próximo: [Numa dinâmico](06-Numa-dinamico-e-interativo.md)

## 1. Intenção e fronteira

A expressão “linguagem de programação” foi empregada entre aspas. O proprietário quer algumas lógicas e declarações reutilizáveis em qualquer atividade, sem necessariamente entrar em modo código. Caso central: `@PersonagemA = Claudio`; editor: `@PersonagemA é branco de olhos azuis`; leitura e exportação: `Claudio é branco de olhos azuis`. Inspector semelhante ao de game engine facilita localizar, criar e manipular esses elementos; banco amplia robustez de coleções e relações.

A hipótese é um ambiente de autoria semântica e computacional, no qual informações possuem identidade e podem ser referenciadas, relacionadas, computadas e manipuladas. Não é mandato de construir uma linguagem generalista, abandonar Markdown ou obrigar escrita programática. Uma referência persiste no documento; seu valor é resolvido no contexto de leitura/saída. Alterar o nome uma vez pode atualizar 70 capítulos, quando são referências vivas. Renomear o identificador e mudar seu valor são operações diferentes.

## 2. Precedentes internos e suas limitações

| Mecanismo | O que existe | O que falta para a proposta |
|---|---|---|
| NoteProperties | Propriedades tipadas persistentes | Referência inline e integração transversal |
| NoteTemplateEngine | Placeholders `{{campo}}` | Vínculo após a geração |
| Calculator | Valores e funções em `Scope` | Compartilhamento explícito entre contextos |
| PluginScript | Variáveis, listas, expressões e condições | Contrato de valores para outros domínios |
| NoteProgress | `$propriedade`, tarefas, referência a nota | Generalização da vinculação |
| EmbedFragments | Incorporação viva de trechos | Referência a valores e objetos |
| DocumentStore | IDs persistentes, revisão, eventos | Identidade de símbolos, campos e relações |
| PropertiesPanel | Manipulação visual de propriedades | Inspector universal |
| DataQuery | Consultas de uma fonte | Relações, tipos comuns, persistência transacional |

### 2.1 Calculadora

```text
preco = 12,5
quantidade = 4
total = preco * quantidade
```

`Calculator.Scope` contém `Dictionary<string, MathValue> Values`, funções de usuário e nomes. `Run(block, scope = null)` cria escopo padrão novo e avalia linhas na ordem. `Evaluate` também aceita escopo opcional. A renderização normal de cada bloco cria seu próprio contexto; a API permite passar um escopo, mas isso não prova compartilhamento global. Resultados recalculados, não persistidos como cópia. Matemática simbólica e unidades devem ser preservadas.

### 2.2 Propriedades vinculadas a progresso

```yaml
---
paginas_lidas: 120
paginas_totais: 300
---
```

````markdown
```progresso
label: Leitura
value: $paginas_lidas
total: $paginas_totais
```
````

40%, 120/300, faltam 180. `NoteProgress` interpreta campos `label`, `value`, `total`, `source`, `note`, `section`; `$` consulta propriedade numérica; `source: tasks` conta tarefas reais, podendo referenciar outra nota por ID e seção. Rejeita campos desconhecidos/repetidos, valores inválidos, meta ≤0, progresso acima da meta, seção ambígua ou fonte ausente. Sem tarefas = 0/0, não 100%. Não executar código de exemplo como tarefa. Projeção descartável; fonte é o Markdown.

### 2.3 Templates e plugins

`NoteTemplateEngine` usa `{{nome}}`, `{{titulo}}`/`{{título}}`, `{{data}}`; campos repetidos representam uma entrada. `TryRender` exige conjunto exato de valores; substitui literalmente sem interpretar novamente os textos introduzidos. Gera um documento preenchido, não referência viva.

`PluginScript` já possui parser, `Scope` com variáveis, host, permissões e orçamento de 200.000 passos; literais, listas, indexação, aritmética, concatenação, comparações, curto-circuito lógico, condicionais, chamadas de funções e interpolação `{expressão}` (chaves duplicadas literais). O motor tem semânticas próprias, inclusive conversões permissivas e divisão por zero retornando zero em certos caminhos. Não transplantá-las automaticamente para matemática, finanças ou documentos. É um precedente, não a solução final.

## 3. Gramática ilustrativa (não aprovada)

### Nível 1 — Variáveis

```text
@Personagem = "Claudio"
@Idade = 25
@Vivo = verdadeiro
@Altura = 1.80

@Personagem tem @Idade anos.
```

Leitura: “Claudio tem 25 anos.” Aspas, convenção decimal, acentos e gramática são questões abertas. O usuário pode criar visualmente sem digitar a declaração.

### Nível 2 — Objetos e campos

```text
@Claudio = {
    Nome: "Claudio",
    Idade: 25,
    Altura: 1.80,
    Olhos: "azuis",
    Vivo: verdadeiro
}

@Claudio.Nome possui olhos @Claudio.Olhos.
```

Saída: “Claudio possui olhos azuis.” Uma entidade pode oferecer projeção textual padrão (por exemplo, Nome), tornando `@Claudio` suficiente; não fixar essa regra para todo tipo. Alternativa de estrutura evita dezenas de variáveis independentes.

### Nível 3 — Tipos personalizados

```text
tipo Personagem {
    Nome: texto
    Idade: inteiro
    Altura: número
    Olhos: texto
    Vivo: booleano
}
@Protagonista: Personagem
@Antagonista: Personagem
@Rei: Personagem
```

Criar esquema e instâncias pelo Inspector; o código é uma possível representação, não obrigação. Definir constraints, tipos de referência, valores opcionais e comportamento de migração.

### Nível 4 — Campos derivados

```text
@Produto = {
    Nome: "Disco abrasivo",
    Preco: 12.50,
    Estoque: 240,
    Total: Preco * Estoque
}

Atualmente temos @Produto.Estoque unidades de
@Produto.Nome, totalizando R$ @Produto.Total.
```

Saída: 240 unidades, R$ 3.000,00. Alterar estoque recalcula Total; não persistir resultado duplicado sem necessidade. Formatação monetária não altera o valor numérico.

### Nível 5 — Funções reutilizáveis

```text
@Desconto(preco, percentual) =
    preco * (1 - percentual / 100)

O preço promocional será R$ @Desconto(150, 20).
```

Saída R$ 120. Funções matemáticas existentes podem ser adaptadas; não reimplementar CAS. Definir funções puras versus operações com efeitos e limites de execução.

## 4. Inspector, localização e manipulação

Exemplo de protótipo narrativo:

Declarações: `@PersonagemA = Claudio`, `@PersonagemB = Helena`, `@Cidade = Valdória`. Edição: `@PersonagemA encontrou @PersonagemB nas muralhas de @Cidade.` Leitura: “Claudio encontrou Helena nas muralhas de Valdória.”

Capítulo I — O viajante:

```text
@PersonagemA chegou às muralhas de @Cidade pouco antes do anoitecer.
Aos @PersonagemA.Idade anos, era @PersonagemA.Pele,
de olhos @PersonagemA.Olhos.
```

Inspector de `@PersonagemA` tipo Personagem: Nome Claudio (texto), Idade 25 (inteiro), Pele branco (texto), Olhos azuis (texto); `@Cidade` Valdória. Leitura muda quando os valores mudam. Lista de referências ilustrativa: capítulo I — O viajante; capítulo III — O encontro; capítulo VII — A guerra. O protótipo alternava Edição/Leitura e permitia alterar campos. Inspector também navega para declaração e consumidores, apresenta origem, tipo, relacionamentos, dependências, referência quebrada e operações possíveis. O Explorer localiza/seleciona. Ver [03](03-Banco-de-dados-e-Inspector.md) e [08](08-Auditoria-interna-integral-por-subsistemas.md).

## 5. Entidades e banco

| Informação | Candidato a persistência |
|---|---|
| Variável local | Markdown da nota |
| Variável compartilhada | Declaração do projeto |
| Objeto simples | Nota/arquivo estruturado |
| Tipo personalizado | Esquema persistente |
| Coleção | Banco de dados |
| Relacionamento | Referência por ID |
| Campo calculado | Expressão persistida |
| Resultado derivado | Projeção descartável/cache |

Exemplo de coleção:

| Nome | Idade | Classe | Vivo |
|---|---:|---|---|
| Claudio | 25 | Guerreiro | Sim |
| Helena | 23 | Maga | Sim |
| Arthur | 42 | Rei | Sim |
| Marcus | 38 | General | Não |

```text
@PersonagemA = Personagens.Claudio
@Sobreviventes = Personagens onde Vivo = verdadeiro
```

Sintaxe apenas ilustrativa; na prática resolver por ID, não presumir nomes únicos. A coleção resultante alimenta tabela, gráfico, publicação, cálculo ou plugin. O armazenamento não determina sozinho a forma de consumo. Banco não obrigatório para variáveis simples.

## 6. Escopos e identidade

```text
Vault
  Projeto Livro A: @Protagonista = Claudio
    Capítulo 1, Capítulo 2
  Projeto Livro B: @Protagonista = Arthur
    Capítulo 1, Capítulo 2
```

Proposta: escopo de bloco, nota, projeto e vault; importações/qualificação explícitas para elementos externos; regra de sombreamento, ambiguidades e acesso precisa ser definida. Não confundir pasta com escopo de projeto definitivo: hoje `WorkspaceIndex` usa pastas, a identidade/semântica de projeto é decisão aberta. Mover nota, copiar projeto, excluir ou restaurar elemento devem ter semântica especificada.

```csharp
// Conceitual; não fixa contrato final.
public record SemanticReference(
    string SymbolId,
    string DisplayName,
    string? Member
);
```

Separar identidade, nome de exibição, origem e revisão. IDs estáveis para símbolos, objetos e campos referenciados. Se a sintaxe visível usa somente `@Nome`, decidir como persistir vínculo por ID sem sacrificar portabilidade e legibilidade. Considerar metadados/ancoragem, referências qualificadas ou reescrita transacional dos consumidores. Não alegar que a proposta já resolve esse trade-off.

## 7. Casos de aplicação transversal

- Literatura: `@Protagonista.Nome`, `@Reino.Populacao`, `@Cidade.Localizacao` — personagens, lugares, cronologias.
- Ciência: `@Massa = 5 kg`, `@Gravidade = 9,8 m/s²`, `@Forca = @Massa * @Gravidade` — constantes e unidades.
- Indústria: `@Maquina.Modelo`, `@Producao.Total`, `@Producao.TaxaRejeicao` — equipamentos e indicadores.
- Finanças: `@Receita = 3500`, `@Despesas = 2100`, `@Saldo = @Receita - @Despesas` — saldo 1400 e projeções.
- Educação: `@Aluno.Nome`, `@Aluno.Media`, `@Aluno.Progresso` — avaliação e materiais personalizados; preservar estado pessoal.

Não criar cinco motores distintos. Conectar serviços especializados por contratos de valor e referência.

## 8. Renderização e segurança

Evitar `texto.Replace("@PersonagemA", "Claudio")`: conflita com nomes semelhantes, e-mails, código, escapes, URLs e Markdown; perde identidade e pode injetar marcação. Usar elementos sintáticos/semânticos reconhecidos pelo parser, com representação de origem preservada no editor, resolução contextual, escape adequado, diagnóstico e saída estática quando necessário. `MarkdownEngine` já reconhece links, fórmulas, código e placeholders internos; `MarkdownTree` cria árvore renderizada; `VisualMarkdown` reconstrói Markdown. Uma nova referência precisa sobreviver ao round-trip, seleção, edição, copiar/colar, undo e salvamento. Exportadores HTML, EPUB, Office e outros caminhos processam componentes separadamente; verificar todos. Fixar revisões das fontes durante exportação, inclusive dependências transitivas. Valores ausentes/ciclos devem gerar diagnóstico, não substituição silenciosa. Não permitir execução com efeitos durante leitura. Ações explícitas passam por validação e autorização.

## 9. Arquitetura conceitual e sequência inicialmente sugerida

Editor/Inspector/IA → núcleo (tipos, valores, objetos, referências, escopos, expressões, dependências) → adaptadores Markdown/JSON/YAML/banco. Leitura e publicação projetam os resultados. Primeira sequência proposta: valores/identidades; referências inline; Inspector; escopos; objetos/tipos; funções/recálculo; banco; formulários/plugins/IA; consultas/coleções/aplicações. Exportação desde a segunda etapa. O relatório [09](09-Confronto-e-reconsolidacao-arquitetural.md) refina a ordem ao identificar divergências nos caminhos de escrita: primeiro reconciliação arquitetural, depois fatia vertical.

## 10. Fontes

[NoteProperties](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/NoteProperties.cs), [NoteTemplateEngine](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/NoteTemplateEngine.cs), [Calculator](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Calculus/Calculator.cs), [PluginScript](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Plugins/PluginScript.cs), [NoteProgress](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/NoteProgress.cs), [EmbedFragments](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/EmbedFragments.cs), [DocumentModel](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/DocumentModel.cs), [MarkdownEngine](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/MarkdownEngine.cs), [PublicationSources](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/PublicationSources.cs), [PublicationOffice](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/PublicationOffice.cs). Referências externas Typst, Unity, Obsidian e Word são aprofundadas em [07](07-Estudo-de-referencias-e-alternativas.md). Nenhuma sintaxe proposta foi implementada.
