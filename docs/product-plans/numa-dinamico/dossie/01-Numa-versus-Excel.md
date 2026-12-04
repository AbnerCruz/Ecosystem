# 01 — Numa × Excel: estudo de capacidades computacionais

[Índice](00-Indice.md) · Próximo: [Numa empresarial](02-Numa-empresarial.md)

## 1. Pergunta e distinção fundamental

O Excel organiza predominantemente a computação por células, intervalos, tabelas e planilhas. O Numa organiza a informação por notas, expressões matemáticas, blocos de dados, arquivos de origem e publicações. O objetivo da comparação é identificar em quais tarefas cada modelo é apropriado, não alegar superioridade universal. O Numa não é atualmente uma planilha completa.

## 2. Capacidades observadas

| Capacidade | Excel | Numa |
|---|---|---|
| Edição tabular | Grade especializada, seleção e operações por células | Fontes CSV/TSV/JSON/Markdown e consultas; grade completa não identificada |
| Fórmulas | Referências a células, nomes, funções, LAMBDA, VBA conforme plataforma | Declarações e funções no bloco de cálculo; colunas calculadas em consultas |
| Matemática simbólica | Não é um CAS nativo; possíveis complementos | Derivadas, integrais, equações e simplificações dentro do subconjunto suportado |
| Matrizes | Funções matriciais | Avaliação matemática de matrizes |
| Unidades | Conversões e fórmulas; não equivale a análise dimensional geral | Grandezas e unidades com verificação dimensional |
| Meta/otimização | Atingir Meta/Solver | Equações; Solver geral não identificado |
| Dados | Power Query, tabelas dinâmicas, modelos e joins | Pipeline declarativo de uma fonte, filtros, agrupamentos, ordenação e colunas calculadas |
| Gráficos | Ampla variedade, personalização e dashboards | Barras, linhas, pizza e dispersão no motor de dados; gráficos de funções em outro motor |
| IA | Copilot, conforme plano e plataforma | Agentes integrados a notas, dados, cálculos e publicações |
| Publicação | Exportação e relatórios baseados em planilhas | Notas e documentos multiformato como parte central da experiência |
| Programação | VBA/Office Scripts/Python no Excel conforme plataforma e licenciamento | Editor de código, scripts de plugins, HTML/JS; execução geral incompleta, ver [04](04-IDE-e-execucao.md) |

## 3. Motor de dados do Numa

`DataReaders.cs` reconhece CSV, TSV, TXT, JSON e Markdown (primeira tabela ou primeira tabela sob um título selecionado). JSON é interpretado como array de objetos, inclusive o primeiro array de um objeto superior. Não se identificou leitura XLSX nesse motor. Limites observados: 200.000 linhas e 500 colunas, voltados à responsividade. Excel admite 1.048.576 linhas e 16.384 colunas por planilha; isso não é um benchmark nem significa que qualquer arquivo desses tamanhos seja confortável em qualquer dispositivo.

`DataBlock.cs` reconhece cercas `dados`, `data`, `tabela-dados`. A primeira linha indica `fonte: caminho.csv` ou `fonte: Nota.md#Título`. As etapas são executadas sequencialmente e a origem não é modificada. O bloco guarda a consulta, não uma segunda cópia persistente do resultado; a fonte é relida durante a renderização. Há renderização tabular em HTML e gráficos SVG com indicação de origem.

`DataQuery.cs` admite comandos de filtragem (`=`, `!=`, `>`, `<`, `>=`, `<=`, `contém`, `começa com`, `e`, `ou`), seleção de colunas, ordenação por uma ou várias colunas, agrupamento com soma, média e contagem, cálculo, limite, distintos, resumo e etapa final de gráfico. Colunas com espaços exigem tratamento por aspas. Exemplos de contratos/testes:

```text
calcular com_taxa = valor * 1,1
filtrar categoria = "Mercado" ou valor > 30
agrupar por categoria: soma(valor) como total, contar
ordenar por total desc
limitar 5
gráfico barras mes receita despesa título: Receita
grafico linhas mes receita
gráfico pizza categoria despesa
gráfico dispersão receita despesa
```

A ferramenta `query_data` da IA é de leitura: devolve consultas, dados e proveniência (linhas de origem quando aplicável, não para agregações/resumos), com saída padrão de 50 linhas e teto de 2.000. A IA pode escrever um bloco de consulta vivo por ferramentas de autoria. A existência dos testes de pipeline e exportação não significa que foram executados nesta auditoria.

## 4. Exemplo: controle financeiro mensal

| Mês | Receita | Despesa | Saldo |
|---|---:|---:|---:|
| Janeiro | 3500 | 2100 | 1400 |
| Fevereiro | 3600 | 2200 | 1400 |
| Março | 4000 | 2300 | 1700 |
| Total dos saldos | | | 4500 |

Valores ilustrativos; os saldos são os usados na comparação. No Excel, `=B2-C2` em D2, copiar para as demais linhas e `=SOMA(D2:D4)` para o total.

No Numa, criar `financas.csv` e escrever na nota:

````markdown
```dados
fonte: financas.csv
calcular saldo = receita - despesa
gráfico barras mes saldo
```
````

A tabela original permanece intacta. Para obter o total, usar uma consulta agregada compatível com as operações do motor ou somar os resultados; não confundir o gráfico por mês com o total. Excel favorece preenchimento cotidiano repetitivo e operações de grade; Numa favorece análise incorporada a um relatório.

## 5. Exemplo: orçamento como expressões

Excel: células nomeadas ou referências para salário, aluguel, alimentação e outras despesas. Numa:

````markdown
```calculo
salario = 3500
aluguel = 1000
alimentacao = 700
outros = 300
saldo = salario - aluguel - alimentacao - outros
```
````

Saldo: R$ 1.500. O protótipo apresentado permitia alterar esses valores e recalcular o saldo. Era uma simulação do conceito no chat, não uma interface de controles vinculados já existente no Numa. Para um orçamento simples, ambos os modelos são adequados; o diferencial desejado é reutilizar o valor também no texto, formulários e gráficos (ver [05](05-Autoria-semantica-e-linguagem.md)).

## 6. Exemplo: matemática e física

````markdown
```calculo
preco = 12,5
qtd = 4
total = preco * qtd
f(x) = x^2 + 1
f(3) + total
derivada de f
resolver f(x) = 10
derivada de x^3 + 2x
integral de 6x^2 - 4x + 1
resolver x^2 - 5x + 6 = 0
5 kg * 9,8 m/s² em N
```
````

Resultados ilustrativos/constantes dos testes inspecionados: total 50, f(3)+total 60, derivada de x³+2x = 3x²+2, integral = 2x³−2x²+x+C, raízes 2 e 3, força 49 N. Uma soma `3 km + 2 h` é dimensionalmente inválida. O motor distingue respostas exatas e aproximadas, possui operações numéricas e simbólicas e casos de teste para integração numérica e estimativa de erro. Não é um CAS irrestrito. Excel pode aproximar uma derivada por diferenças finitas, por exemplo `(f(x+h)-f(x-h))/(2*h)`; não oferece a mesma operação simbólica nativa. Numa favorece o estudo matemático nesse recorte, sem benchmark de precisão ou desempenho comparativo.

## 7. Exemplo: análise de vendas

````markdown
```dados
fonte: vendas.csv
calcular receita = preco * quantidade
filtrar receita > 100
agrupar por produto: soma(receita) como total
ordenar por total desc
limitar 5
gráfico barras produto total
```
````

A saída é um ranking ilustrativo dos cinco produtos com maior receita entre as linhas filtradas, sem modificar a fonte. Excel pode executar o fluxo com Power Query e tabela dinâmica; é mais maduro em joins, modelagem de dados, ETL e manipulação tabular. Numa pode apresentar a consulta, gráfico e interpretação diretamente na nota. Não afirmar equivalência de maturidade.

## 8. IA e estratégia

Ambos podem auxiliar na análise de despesas e gráficos. Numa integra ferramentas de leitura e cálculo ao fluxo fonte → nota → análise → publicação; Excel privilegia dados → planilha → análise → dashboard. Não houve benchmark de qualidade de IA. A recomendação é não clonar o Excel: desenvolver computação contextual, com capacidade tabular quando necessária.

Lacunas identificadas: grade editável completa, importação/exportação XLSX fiel, referências transversais entre tabelas/notas/blocos, joins, recálculo por dependências, formatação condicional, otimização geral à maneira do Solver, gráficos mais ricos. Oportunidades de benchmark: Excel, Mathematica, Mathcad, Jupyter, Obsidian e Power BI. As lacunas não são ordens de implementação. Uma tabela não substitui um banco transacional (ver [03](03-Banco-de-dados-e-Inspector.md)).

## 9. Fontes e limites

- [DataQuery](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Data/DataQuery.cs), [DataReaders](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Data/DataReaders.cs), [DataBlock](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Data/DataBlock.cs).
- [DataPipelineTests](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/tests/Urbe.Core.Tests/DataPipelineTests.cs), [CalculatorTests](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/tests/Urbe.Core.Tests/CalculatorTests.cs), [AssistantDataTools](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Assistant/AssistantDataTools.cs).
- [Excel: limites e especificações](https://support.microsoft.com/en-us/office/excel-specifications-and-limits-1672b34d-7043-467e-8e27-269d656771c3), [Excel: recálculo](https://learn.microsoft.com/office/client-developer/excel/excel-recalculation), [Excel ou Access para gerenciar dados](https://support.microsoft.com/en-us/excel/using-access-or-excel-to-manage-your-data).

Avaliação estática. Exemplos e gráficos não são capturas do APK. Não se executaram testes, não se verificaram licenças/planos comerciais específicos e não se mediu desempenho.
