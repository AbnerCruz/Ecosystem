# Arquitetura de clientes da Instituição

Estado: **estudo e proposta** (INST-5). Nada aqui é decisão do proprietário. A decisão estrutural fica em [ADR-0053](../../../../docs/adr/0053-instituicao-arquitetura-de-clientes.md) (status Proposto) e em DEC-0072 (pendente), conforme NN-011.

Escopo do produto: Android, iOS, desktop e web, com a **mesma jornada** e as **mesmas permissões**, sem duplicar o servidor. Hoje existe **um** cliente: Android nativo (views .NET for Android, sem WebView). Este documento não muda isso.

## 1. O que já é compartilhado e o que não é

- **Servidor (`Institution.Server` + `Institution.Core`)** é a única autoridade de regra: permissões (concessões), aprovação, idempotência, orçamento e auditoria. Todo cliente fala `POST /api/v1/commands/<nome>`, `GET /api/v1/events` (SSE ou long-poll) e `GET /api/v1/catalog`. Um cliente novo não precisa reimplementar regra de autoridade, e **não pode** (AGENTS.md local).
- **Jornada e texto** (rótulos de estado, motivos de espera, texto de custo, validação de formulário, descrição de modelos e provedores) estavam presos às views do Android. Isso é o que seria copiado em cada cliente novo, com risco de divergência entre plataformas. O passo desta frente extrai essa parte para `src/Institution.ClientCore` (seção 5).
- **Desenho de telas** (layout, navegação, gestos, acessibilidade nativa) é da plataforma e fica no cliente.

## 2. Critérios

1. Uma jornada/lógica compartilhada sem duplicar regra do servidor.
2. Acessibilidade: leitor de tela, teclado, fonte grande.
3. Desempenho no Moto G32 (aparelho de referência do proprietário; ver `docs/autonomia/VALIDACAO-G32.md`).
4. Maturidade de iOS e web.
5. Custo de migrar o Android atual.
6. Licença.

Nenhuma medição de desempenho foi feita neste estudo (não há aparelho aqui). As afirmações de desempenho abaixo vêm de fontes públicas dos fornecedores e **não valem para o G32** até serem medidas.

## 3. Alternativas

### 3.1 .NET MAUI

- Alvos oficiais: Android, iOS, Mac Catalyst e Windows (WinUI 3). **Linux e navegador não são oficiais**; chegam por um backend de terceiros da Avalonia, que em nov/2025 só tinha amostra pública de WebAssembly e acesso por inscrição ([The Register](https://www.theregister.com/2025/11/13/dotnet_maui_linux_avalonia/)). Suporte do MAUI 10 até 11/05/2027 ([política de suporte](https://dotnet.microsoft.com/en-us/platform/support/policy/maui)).
- Usa controles nativos: acessibilidade herda TalkBack/VoiceOver/Narrator via `SemanticProperties`, com ressalvas documentadas por plataforma (por exemplo, `Description` em `Entry` quebra ações do TalkBack; em iOS, `Description` num contêiner esconde os filhos) ([Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/accessibility)). A própria documentação diz que a melhor verificação é manual, em aparelho físico.
- Foco da versão .NET 10 é qualidade, não novos alvos ([Learn: o que há de novo](https://learn.microsoft.com/en-us/dotnet/maui/whats-new/dotnet-10)).
- Web: não cobre. Blazor Hybrid usa WebView, e o escopo do produto é nativo sem WebView.
- Migração do Android: reescrever as ~2.000 linhas de views programáticas em XAML/C#; o ClientCore é reaproveitado.
- Licença: MIT (código do .NET MAUI no GitHub). Não verificada de novo neste estudo; conferir antes de adotar.

### 3.2 Avalonia

- Alvos listados: Windows, macOS, Linux, iOS, Android e WebAssembly com uma base de código ([Avalonia 12](https://avaloniaui.net/blog/avalonia-12)). Renderiza os próprios controles (Skia), então a aparência é a mesma em todo lugar e não é nativa.
- Acessibilidade, segundo a documentação oficial: Windows, macOS e Linux "Full support"; iOS e Android "Supported"; **navegador (WASM) "Partial support"** ([docs](https://docs.avaloniaui.net/docs/app-development/accessibility)). Um PR público de 2025 ainda registra que controles em iOS não apareciam para o pipeline de acessibilidade ([PR #18016](https://github.com/AvaloniaUI/Avalonia/pull/18016)); a data e o estado atual não foram confirmados.
- Desempenho: o fornecedor cita partida no Android de ~1.960 ms para ~460 ms com NativeAOT (Avalonia 12) e grandes ganhos de FPS num benchmark de 350 mil elementos. São números de fornecedor, em hardware não informado; nada diz respeito ao G32.
- Web: WASM funciona, mas o pacote `Avalonia.Browser.Blazor` foi removido na versão 12 e a acessibilidade é parcial.
- Migração do Android: reescrever views em AXAML/C#; a pilha de dados (`Api`, `ReadCache`) migra com pouca mudança; `SecureStore` (Keystore) vira uma interface com implementação por plataforma.
- Licença: MIT, segundo o anúncio do Avalonia 12.
- Há experiência prévia da equipe com a pilha, mas isso não cria dependência entre Products (NN-002).

### 3.3 Uno Platform

- Desde a 6.0 usa renderização Skia unificada; versão 6.6 declara Native AOT em Android, iOS, Linux, macOS e Windows e partida 21% (iOS) a 61% (Android) mais rápida num exemplo próprio ([InfoQ](https://infoq.com/news/2026/08/uno-platform-6-6)).
- Leitor de tela segundo a mesma fonte: Windows, macOS e WebAssembly sim; **Android e iOS "em andamento"**; Linux planejado. Para um produto cujo cliente principal é Android, isso é o pior ponto entre as três.
- Modelo de programação é WinUI/XAML, com mais conceitos novos para a equipe.
- Licença: Apache 2.0 (segundo o site do fornecedor e a imprensa; não verificado no repositório).

### 3.4 Cliente web servido pelo próprio servidor

- O servidor já é ASP.NET Core. Um cliente web pode ser: (a) páginas estáticas + JavaScript chamando a mesma API; (b) Blazor WebAssembly standalone, que roda como PWA/offline e pode ser servido como arquivo estático; (c) Blazor Server, que exige conexão contínua, tem latência por interação e sem modo offline ([Blazor hosting models](https://learn.microsoft.com/en-us/aspnet/core/blazor/hosting-models?view=aspnetcore-10.0)).
- Vantagem: zero instalação, atualiza no recarregar, mesma origem (sem CORS), e é o único alvo que não precisa de loja. Em desktop e iOS cobre "tem tela" sem empacotar nada.
- Custos: o ClientCore em C# só roda no navegador via Blazor WASM (download de runtime maior, partida mais lenta); a opção JavaScript **duplica** a lógica de jornada (o que o ClientCore existe para evitar); o token precisa de cuidado no navegador (armazenamento, XSS) e o modelo de ameaças atual ([MODELO-DE-AMEACAS.md](../MODELO-DE-AMEACAS.md)) assume que a API só escuta em loopback ou rede privada, então servir ao navegador exige revisão desse documento.
- Acessibilidade: HTML semântico dá leitor de tela, teclado e zoom de fonte pelo navegador, com a melhor base entre as alternativas se bem escrito. É a opção em que a acessibilidade depende mais da disciplina do código do que do framework.
- O protótipo em `docs/ux/prototipo` **não é** esse cliente: é HTML de pesquisa de UX, sem sessão, sem permissões e sem servidor.

## 4. Comparação

| Critério | MAUI | Avalonia | Uno | Web servida pelo servidor |
|---|---|---|---|---|
| Lógica compartilhada (C#) | Sim | Sim | Sim | Só com Blazor WASM; com JS duplica |
| Android | Nativo | Skia | Skia | Navegador |
| iOS | Nativo | Skia (acessibilidade "Supported") | Skia (leitor de tela em andamento) | Navegador |
| Desktop | Windows e macOS oficiais; Linux de terceiros | Win/mac/Linux | Win/mac/Linux | Navegador |
| Web | Não oficial | WASM, acessibilidade parcial | WASM, leitor de tela sim | É o alvo |
| Leitor de tela | Nativo, depende de cada plataforma | Documentado; WASM parcial | Android/iOS em andamento | Depende do HTML |
| Fonte grande / teclado | Nativo | Próprio; precisa testar | Próprio; precisa testar | Navegador |
| Desempenho no G32 | Não medido | Não medido (números do fornecedor) | Não medido (números do fornecedor) | Não medido |
| Custo de migrar o Android | Alto (reescrever telas) | Alto (reescrever telas) | Alto (reescrever telas, modelo novo) | Médio, mas é cliente novo e não substitui o Android |
| Licença | MIT (a confirmar) | MIT | Apache 2.0 (a confirmar) | Sem dependência nova |

Leitura honesta: **nenhuma alternativa foi medida no Moto G32 e nenhuma foi testada com TalkBack/VoiceOver aqui.** A tabela mostra o que as fontes declaram e onde há lacuna declarada, não qual é melhor na prática.

## 5. Recomendação (proposta, não decisão)

Em ordem de reversibilidade:

1. **Manter o Android nativo como está** e continuar tratando-o como o cliente de referência do G32. Não há evidência que justifique migrá-lo, e a migração tem custo alto e ganho não medido.
2. **Concentrar a jornada em `Institution.ClientCore`** (sem UI, sem dependência do servidor além do contrato JSON), com testes. É independente da escolha de framework: serve a MAUI, Avalonia, Uno ou web em Blazor WASM. **Feito nesta frente.**
3. **Para desktop e iOS, preferir Avalonia como candidata primária, condicionada a um spike medido**, por três razões declaradas nas fontes: um só código cobre desktop, iOS e WASM; a acessibilidade desktop é "Full support"; a licença é MIT. Condições antes de adotar: testar VoiceOver em aparelho iOS real, medir partida e memória num Android de gama baixa (G32), e testar fonte grande e teclado. O ponto fraco declarado é a web, com acessibilidade parcial.
4. **Para web, tratar como cliente separado** servido pelo servidor, decidido depois do desktop: se for Blazor WASM, reaproveita o ClientCore; se for JavaScript, aceita duplicar a jornada em troca de peso menor e HTML semântico. Exige primeiro revisar o modelo de ameaças (token no navegador, exposição da API).
5. **MAUI** entra se o proprietário priorizar controles nativos no iOS e aceitar Linux/web fora do escopo oficial. **Uno** fica atrás enquanto o leitor de tela em Android e iOS estiver "em andamento".

Alternativas que as fontes não permitem descartar: usar Avalonia também no Android (uma tela só, mas acessibilidade e desempenho no G32 a medir) e manter o Android nativo para sempre com clientes só para as demais plataformas (dois conjuntos de views, ClientCore compartilhado).

## 6. O que foi implementado (passo seguro e reversível)

`src/Institution.ClientCore` (net10.0, sem dependência de UI nem do `Institution.Core`):

| Conteúdo | Antes | Agora |
|---|---|---|
| Rótulos de estado, tom semântico, motivos de espera, gatilhos | `Ui.Label/WaitLabel/Badge`, `MissionScreen.TriggerLabel` | `Labels` |
| Famílias de ações e nomes de permissão | `Choices.Families`, `ActionName` | `ToolFamilies` |
| Texto de consumo e custo (informado, estimado, grátis, desconhecido, parcial) | `CostLines` | `CostText` |
| Texto de erros da API | `ApiException.Human` | `ErrorText` |
| Modelo de formulário (`Choice`, `Q*`), validação, busca e resumo de opções | `Forms.cs` | `Choice`, `Q*`, `FormRules`, `ChoiceSearch` |
| Preço e descrição dos modelos, moedas, políticas de custo | `Choices` | `ModelChoices`, `Options` |
| Hora relativa e linha de missão | `Ui.When`, `MissionListScreen` | `TimeText`, `Rows` |

O Android referencia o ClientCore e ficou com só o desenho (cores, `TextView`, `AlertDialog`). Comportamento igual por construção (texto e regras movidos sem alteração); **não há comparação de capturas do app antes/depois**.

Testes: `tests/Institution.Tests/ClientCoreTests.cs` (33 testes na classe), escritos antes da implementação (a primeira compilação falhou por falta do projeto/tipos, ver handoff). Reverter é remover a referência de projeto e restaurar os arquivos do Android a partir do commit anterior.

Ficou **fora** do ClientCore, de propósito: HTTP (`Api`), cache de leitura e `SecureStore`, que dependem de plataforma e hoje são do Android. Extrair um `ApiClient` comum é o próximo passo natural, mas só faz sentido junto com o segundo cliente (NN-022).

## 7. Spike de desktop (rotulado como spike)

`src/Institution.Spike.Desktop`: aplicativo de console, ~40 linhas, que chama `missions.list` e imprime as missões com `Rows`, `Labels` e `ErrorText` do ClientCore. **Não é cliente de produto**: sem login, sem edição, sem acessibilidade, sem UI gráfica. Prova só que a lógica de jornada roda fora do Android contra o mesmo servidor.

Verificado em Linux, contra um servidor local de teste e dados descartáveis: lista a missão criada e, com token inválido, mostra "Sessão expirada ou revogada. Entre novamente." Um spike gráfico (Avalonia desktop/WASM) **não foi feito**.

## 8. Matriz de plataformas

Legenda: compila = `dotnet build` sem erro nesta máquina; roda = executado de fato; testado = com teste automatizado. "Aparelho" significa dispositivo físico; emulador e CI não são aparelho (NN-017).

| Plataforma | Compila | Roda | Testado | Onde |
|---|---|---|---|---|
| Servidor (Linux) | Sim | Sim (spike acima e testes) | Suíte do `Institution.Tests` (por classe) | Linux headless desta sessão; sem aparelho |
| ClientCore | Sim | Sim (via testes e spike) | 33 testes unitários | .NET 10, Linux |
| Android nativo | Sim (`-c Release`, 0 erros) | **Não executado nesta frente.** Capturas anteriores em `docs/capturas-emulador` são de emulador | Lógica de jornada: sim (ClientCore). Views, toque, TalkBack, fonte grande: **não** | Build em Linux; nenhuma execução em aparelho; Moto G32: não realizado (`ROADMAP.md`) |
| Android em tela larga | Mesmo APK | Não | Não | Não confundir com desktop: é o mesmo cliente de celular |
| Desktop | Spike de console compila | Spike de console roda em Linux | Só a lógica compartilhada | Linux; **não há cliente desktop gráfico**; Windows e macOS nunca executados |
| iOS | **Não** | **Não** | **Não** | Sem cliente, sem Mac, sem aparelho |
| Web | **Não** | **Não** | **Não** | O HTML de `docs/ux/prototipo` é protótipo de pesquisa de UX, não cliente web; servidor não serve interface |

## 9. Pendências e decisões

- DEC-0072 (pendente): qual caminho de clientes seguir (seção 5). Nenhuma implementação depende dela.
- Medir no G32: partida, memória e fluidez de um spike Avalonia Android contra o Android nativo; TalkBack com fonte grande nos dois.
- Testar VoiceOver real antes de qualquer promessa de iOS.
- Revisar o modelo de ameaças antes de qualquer cliente web.
- Confirmar licenças (MAUI, Uno) no repositório de cada um antes da decisão.
- Registrar no `ecosystem.json`/dependências o ClientCore como componente do Product, se o verificador de consistência exigir (ver handoff).

## Fontes consultadas

- Avalonia, acessibilidade: <https://docs.avaloniaui.net/docs/app-development/accessibility>
- Avalonia 12: <https://avaloniaui.net/blog/avalonia-12>
- Avalonia PR sobre acessibilidade iOS: <https://github.com/AvaloniaUI/Avalonia/pull/18016>
- .NET MAUI, acessibilidade: <https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/accessibility>
- .NET MAUI 10: <https://learn.microsoft.com/en-us/dotnet/maui/whats-new/dotnet-10> e política de suporte <https://dotnet.microsoft.com/en-us/platform/support/policy/maui>
- Backend Avalonia para MAUI (Linux/navegador): <https://www.theregister.com/2025/11/13/dotnet_maui_linux_avalonia/>
- Uno Platform 6.6: <https://infoq.com/news/2026/08/uno-platform-6-6> e visão geral <https://platform.uno/platform>
- Blazor, modelos de hospedagem: <https://learn.microsoft.com/en-us/aspnet/core/blazor/hosting-models?view=aspnetcore-10.0>

Limite da pesquisa: só documentação oficial e imprensa; **não** foram lidas issues públicas dos repositórios (só um PR do Avalonia citado por um resumo) nem feitos testes. Quem decidir deve olhar issues abertas de acessibilidade em iOS/Android de cada framework.
