# 03 — Banco de dados, entidades e Inspector

[Índice](00-Indice.md) · Anterior: [Empresarial](02-Numa-empresarial.md) · Próximo: [IDE](04-IDE-e-execucao.md)

## 1. Estado atual: existe banco de dados?

Não foi identificado um banco de dados relacional de propósito geral, criável e consultável pelo usuário. Existe infraestrutura de armazenamento e análise de dados; isso não equivale a um SGBD. Reconhecer `.sql` no editor não implica executar SQL.

| Recurso | Estado observado |
|---|---|
| Arquivos locais, propriedades estruturadas, leitura CSV/JSON | Implementado |
| Consultas tabulares, filtragem, agrupamento, ordenação, colunas calculadas | Implementado |
| Indexação de conhecimento e formulários | Implementado |
| Painel de propriedades de notas | Implementado (`PropertiesPanel.cs`) |
| Criação de bancos pelo usuário, relações entre tabelas | Não identificado |
| SQL de propósito geral e SQLite integrado para usuário | Não identificado |
| Transações relacionais | Não identificado; não confundir com operações verificadas de arquivos e importação |
| Editor de esquemas, Inspector universal, grade tabular editável | A desenvolver/validar |

## 2. Banco proposto

Permitir definição de entidades, campos, tipos, restrições, relações, chaves e índices; CRUD; consultas; transações; validações; integração com notas, agentes e plugins. SQLite é candidato inicial, não decisão final. O esquema ilustrativo:

```text
Clientes(ID, Nome, Telefone)
Produtos(ID, Nome, Preço)
Pedidos(ID, Cliente → Clientes.ID, Data, Status)
ItensDoPedido(ID, Pedido → Pedidos.ID, Produto → Produtos.ID, Quantidade, Subtotal)

Clientes 1 ── N Pedidos
Pedidos  1 ── N ItensDoPedido
Produtos 1 ── N ItensDoPedido
```

O campo Subtotal pode ser calculado; em pedidos históricos, preço praticado precisa ser preservado, não apenas referenciado ao preço atual. Essa ressalva segue a distinção temporal do [07](07-Estudo-de-referencias-e-alternativas.md).

## 3. Inspector: proposta inicial e refinamento

Uma interface universal para criar, visualizar e manipular informações estruturadas: notas, arquivos, entidades, grafos, plugins e outros objetos. O painel de propriedades atual é um precursor, não o Inspector relacional. Exemplo do protótipo:

| Campo | Valor |
|---|---|
| Identidade | Produto ID 0042 |
| Nome | Disco abrasivo 115 mm |
| Categoria | Ferramentas (ou Matéria-prima/Equipamentos) |
| Preço | R$ 12,50 |
| Estoque | 240 |
| Ativo | Sim |
| Valor do estoque | R$ 3.000,00 (preço × estoque) |
| Fornecedor | Fornecedor 01 |
| Movimentações | 32 registros |

O usuário alterava preço/estoque e o valor era recalculado. É demonstração, não componente existente. O Inspector deve localizar declarações, tipos, restrições, origem, referências, dependências e diagnósticos; permitir edição e operações validadas. O Explorer localiza, organiza e seleciona; o Inspector inspeciona e manipula. Não criar uma cópia independente de cada campo.

O contrato pode admitir descritores de tipo, adaptadores e editores específicos: texto, número, booleano, seleção, relação, matriz, curva de animação, imagem. Reutilizar o `PropertiesPanel` quando adequado, sem forçar todas as interfaces a uma grade genérica. A alteração deve passar pelo mesmo caminho de operações e validação utilizado por formulários, IA e plugins; não reproduzir a particularidade do Unity de modificar campos serializados sem passar necessariamente pelo setter.

## 4. Relação com o restante do app

```text
Notas / Formulários / Inspector
               │
       Contrato semântico
               │
Banco / arquivos / fontes externas
               │
Agentes / Publicações / Plugins / Consultas
```

O desenho inicial da conversa colocava banco como centro de todas essas interfaces. A investigação posterior refinou: o núcleo comum, e não o banco, conecta as fontes. Notas permanecem arquivos reais. O banco é autoritativo apenas para os dados que lhe pertencem. Registros podem referenciar notas e vice-versa. Reusar motor de cálculo, consultas, formulários, gráficos, agentes, publicações e plugins; criar banco relacional, editor de esquema, Inspector e visualizações tabulares onde faltarem.

Com os mecanismos integrados, podem surgir aplicações de estoque, CRM, finanças, projetos, produção, manutenção, catálogos, administração e pesquisa científica. Isso caracteriza uma possível plataforma low-code, mas não garante que todos esses produtos estejam prontos.

## 5. Três usos diferentes de banco

| Uso | Natureza |
|---|---|
| Índice interno | Derivado e reconstruível; não é autoridade |
| Banco criado pelo usuário | Persistente e autoritativo para seus registros |
| Cache de resultados | Temporário/reconstruível |

Não migrar notas Markdown compulsoriamente para SQL. Variáveis simples podem morar no próprio documento; tipos e entidades podem ser arquivos estruturados; coleções relacionadas podem usar SQLite. Todas devem ser acessíveis por contratos compartilhados, sem importar onde estão armazenadas (05, 09).

## 6. Restrição Android e multiusuário

`AndroidVaultStorage` usa SAF; não presumir que URI de provedor de documentos permita as operações de arquivo, locking, journaling e fsync necessárias ao SQLite. Investigar arquivo local seguro, estratégia explícita de importação/exportação, backup consistente, recuperação, migração, conflitos e troca de vault. Não copiar um banco ativo sem protocolo apropriado. Não usar arquivo SQLite em rede como solução multiusuário; avaliar sincronização/conflitos ou arquitetura cliente-servidor conforme necessidade. Permissões, concorrência e auditoria são pré-requisitos de adoção empresarial. Ver [07](07-Estudo-de-referencias-e-alternativas.md).

## 7. Fontes internas e externas

[PropertiesPanel](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/PropertiesPanel.cs), [NoteProperties](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/NoteProperties.cs), [AndroidVaultStorage](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Android/AndroidVaultStorage.cs), [IUrbeVaultStorage](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/IUrbeVaultStorage.cs), [SQLite: usos apropriados](https://sqlite.org/whentouse.html), [SQLite sobre rede](https://sqlite.org/useovernet.html). Não houve implementação nem prova SQLite/SAF.
