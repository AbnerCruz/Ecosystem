# 04 — IDE, editor de código, prévia e execução

[Índice](00-Indice.md) · Anterior: [Banco e Inspector](03-Banco-de-dados-e-Inspector.md) · Próximo: [Autoria semântica](05-Autoria-semantica-e-linguagem.md)

## 1. Diagnóstico

Existe editor de código integrado, não IDE completa. A implementação C# usa Avalonia nativo para edição; a prévia HTML utiliza visualizador de conteúdo separado. A capacidade de editar arquivos de uma linguagem não implica compilador ou runtime correspondente.

| Função | Estado |
|---|---|
| Edição de arquivos, numeração de linhas, indicação da linha do cursor no gutter | Implementado |
| Syntax highlighting, indentação, abas, desfazer/refazer | Implementado/infraestrutura existente |
| Busca e substituição, Explorer, integração IA | Existente |
| IntelliSense, autocomplete semântico, LSP | Não identificado |
| Refatoração semântica, ir à definição, localizar referências | Não identificado |
| Depuração, terminal, gerenciamento de dependências, compilação de projetos | Não identificado |
| Execução isolada geral | Contrato parcial, executor não identificado |
| HTML/CSS/JS | Prévia ao vivo implementada, não Node.js |

## 2. Linguagens e formatos

`VaultTextFiles` centraliza extensões textuais. `CodeHighlighter.LanguageOf` mapeia famílias. Web: HTML/HTM, CSS/SCSS/LESS, JS/MJS/CJS/JSX, TS/TSX, Vue/Svelte. Aplicações: C#, Java, Kotlin, Swift, Dart. Sistemas: C/H, C++/HPP/CC, Go, Rust. Scripts: Python, Ruby, Lua, PHP, R. Dados: JSON/JSONC, XML, YAML/YML, TOML, INI, CSV/TSV. Outros: SQL, SH/Bash, PS1, BAT, Gradle, TeX, Markdown/TXT. Nem todos recebem coloração específica: CSV/TSV e texto simples não são famílias de syntax highlighting; diversas linguagens compartilham regex de família.

Exemplo do código apresentado:

```csharp
public class Produto
{
    public string Nome;
    public decimal Preco;
    public int Estoque;

    public decimal Total
        => Preco * Estoque;
}
```

A interface ilustrativa mostrava abas `index.html`, `main.cs`, `dados.json`, numeração e fonte monoespaçada. Não era screenshot do APK.

## 3. Implementação de coloração e edição

`EditorOverlay` utiliza `TextBox` para entrada e `TextBlock` sobreposto para coloração, sincronizando fonte, tamanho, espaçamento, padding e wrap. A digitação retira temporariamente a coloração; `DispatcherTimer` de 250 ms executa `ColourCode()` após pausa, tokeniza o texto inteiro e recria inlines. `CodeHighlighter` usa expressões regulares para palavras-chave, literais, strings, números, comentários, tags, atributos e propriedades. Cores encontradas: keyword #c792ea, string #a5d68a, comentário #7f8b99, número #f2a65a, literal #6fd3e3, tag #f07178, atributo #ffcb6b, demais #82aaff.

`EditorLineNumbers` calcula inícios de linhas lógicas e utiliza posições reais do `TextPresenter`, respeitando wrap e rolagem. Marca o número da linha do cursor (não confundir com realce integral da linha). Personalização: sempre, apenas código ou nunca. `EditorInput.ConfigureMultiline` configura IME e retorno corretamente; `Replace` usa seleção e `SelectedText` em vez de atribuição integral para manter operações de edição. `CodeEditing` oferece operações como indentação; existem testes UI/Core. Abas são deliberadas: abrir normalmente reutiliza a aba ativa; nova aba explícita cria outra; fluxo salva ao mudar e pode restaurar sessão.

`CodeBlockView` é visualizador de blocos, não editor geral. Possui seleção, cópia da fonte e quebra de linhas; divide texto longo em segmentos de até aproximadamente 3.000 caracteres ou 80 linhas, materializados conforme proximidade da tela. Não confundir sua virtualização com a do editor.

Risco: análise integral e reconstrução visual após pausas podem pesar em arquivos grandes; medir latência, memória, alinhamento com IME/seleção e desempenho. A documentação de verificação de 02/11 registra correções headless de Enter/IME e undo, mas não substitui Android físico. Não afirmar regressão reproduzida aqui.

## 4. HTML/CSS/JS: prévia ao vivo

`LivePreview.Build` resolve caminhos relativos ou relativos à raiz do vault, incorpora CSS (`url()` incluído), scripts, módulos JS relativos, mídias e arquivos textuais locais para `fetch()`/XHR. Usa recursos incorporados e exibe erros JavaScript na página. Não concede acesso irrestrito ao filesystem nem bridge do vault. `LiveHtmlPane` reconstrói a prévia após 300 ms de pausa, lendo o HTML aberto mesmo sem salvar; usa cache de mídias e descarta resultados antigos por versão. Em telas ≥900 px, prévia pode ficar ao lado; em telas menores alterna Código/Prévia. Desktop tem servidor local para a prévia no navegador. Mudar de arquivo encerra a prévia; dependências cíclicas de módulos não são completamente resolvidas pelo mecanismo de incorporação. Não se identificou npm, bundler, compilação TS ou servidor de aplicação. A alegação de isolamento precisa de teste de segurança; não confundir com execução de backend.

### Exemplo reproduzível em três arquivos (ilustrativo)

`index.html`:

```html
<h2>Controle de estoque</h2>
<label>Preço unitário</label>
<input id="preco" type="number" value="12.5">
<label>Quantidade</label>
<input id="qtd" type="number" value="240">
<h3 id="total"></h3>
<link rel="stylesheet" href="style.css">
<script src="app.js"></script>
```

`style.css`:

```css
body { font-family: sans-serif; padding: 20px; }
input { display: block; margin: 8px 0 16px; padding: 8px; }
h3 { color: #198754; }
```

`app.js`:

```javascript
const preco = document.querySelector('#preco');
const qtd = document.querySelector('#qtd');
const total = document.querySelector('#total');
function atualizar() {
    const valor = preco.value * qtd.value;
    total.textContent = valor.toLocaleString('pt-BR', {
        style: 'currency', currency: 'BRL'
    });
}
preco.oninput = atualizar;
qtd.oninput = atualizar;
atualizar();
```

Resultado inicial: R$ 3.000,00. A prévia do chat simulava alterações; não se testou esse código no Numa. Possíveis usos: calculadoras, simuladores, dashboards e protótipos, sem prometer persistência empresarial ou integração semântica atual.

## 5. Execução geral: contrato e plano

`IAssistantCodeRunner` oferece `Languages` e `RunAsync`. `CodeRun` recebe linguagem, fonte, stdin, timeout, memória. `CodeRunResult` contém estado (ok, error, timeout, memory, unavailable), stdout, stderr, exit code, duração. Padrão: 10 s e 256 MiB, fonte até 200 mil caracteres; validação de timeout >0 e ≤2 min, memória 16 MiB–1 GiB. Comentário da mensagem menciona 1 s; condição real inspecionada é >0. Existe cancelamento. `AssistantCodeRunners.Current` inicia em `UnavailableCodeRunner`; não se encontrou runtime geral instalado. Testes verificam indisponibilidade e validação, inclusive runner fake, não execução Python real.

Plano Wasmtime de 21/11/2026 (CST-201–212, DEC-0066 B/ADR-0051): sandbox sem acesso geral ao vault ou rede, CPU/memória limitadas, Python WASI como prioridade e QuickJS como alternativa. O estudo propõe binding Wasmtime .NET, runtime opcional, cache de módulo, diretório temporário isolado e stdout/stderr. Obstáculo: pacote NuGet estudado não inclui `android-arm64`; estudo registrou artefato oficial aarch64-android C API compatível por versão, opção completa ~25,8 MB versus mínima ~1,23 MB que exige módulo pré-compilado; CPython 3.13 WASI zip ~13,7 MB. Esses tamanhos/versões são informações históricas do plano, não medidas deste dossiê. Avaliar JIT/SELinux, AOT, WASI, limits, fuel/epoch, ausência de extensões C usuais (numpy/pandas), empacotamento, hashes, cancelamento e memória real no moto g32. O plano prevê Python via WASI e código JS opcional, não execução C# geral. Não confundir com `Calculator` ou `PluginScript`. O contrato existente é menor que o plano futuro, que menciona arquivos de entrada e saída. Ver [07](07-Estudo-de-referencias-e-alternativas.md).

## 6. Numa × Lunet

| Aspecto | Numa | Lunet |
|---|---|---|
| Finalidade | Conhecimento e produtividade | Desenvolvimento de jogos |
| Código | Capacidade transversal | Atividade central |
| C# | Edição de arquivos | Desenvolvimento de jogos |
| HTML/JS | Aplicações/publicações | Não é foco |
| Matemática | Computação científica | Aplicação em jogos |
| Plugins | Personalização operacional | Extensibilidade |
| Execução | Ferramentas e computação | Projetos de jogos |

Recomendação: estudar compartilhamento da infraestrutura de edição de código, preservar runtimes e ferramentas especializados. Não duplicar dois editores sem razão; não importar todo o Lunet para Numa nem obrigar usuário a programar.

## 7. Avaliação qualitativa anterior (não benchmark)

| Área | Nota /10 |
|---|---:|
| Formatos de código | 8 |
| Edição básica | 6 |
| HTML/JS | 7 |
| Inteligência semântica de código | 2 |
| Execução geral | 2 |
| Depuração | 1 |
| Potencial IA | 8 |

Cinco pilares então sugeridos para uma plataforma low-code: Database, Inspector, IDE, Designer e Agentes. A discussão posterior corrige a hierarquia: todos são instrumentos de um núcleo semântico comum, não cinco fundações independentes. A IDE convencional é opcional, não o centro do Numa Dinâmico.

## 8. Fontes

[EditorOverlay](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/EditorOverlay.cs), [EditorLineNumbers](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/EditorLineNumbers.cs), [CodeHighlighter](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/CodeHighlighter.cs), [CodeEditing](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/CodeEditing.cs), [LivePreview](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/LivePreview.cs), [LiveHtmlPane](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/LiveHtmlPane.cs), [AssistantCodeRunner](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Execution/AssistantCodeRunner.cs), [plano Wasmtime](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/docs/csharp/WASMTIME-PLAN-20261121.md), [verificação dos editores](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/docs/csharp/EDITORS-VERIFICATION-2026-11-02.md). Auditoria estática, sem compilação, APK ou testes físicos.
