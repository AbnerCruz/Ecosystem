# Correções dos defeitos do laboratório #1107 (Numa)

Origem: `docs/proposals/numa-1107-lab/platforms/README.md` (D1 a D7) e `docs/proposals/eco-sync-defensive/teste-instavel-coordenador-1108.md`. Código em `apps/urbe/csharp/`. G2 dispensado, não aprovado.

| Defeito | O que mudou | Teste de regressão |
|---|---|---|
| Coordenador: "Tudo sincronizado" antes do primeiro ciclo (#1108) | `UpToDate` exige um ciclo concluído e nenhum `Reconcile` na fila; antes disso o estado é `Pending` ("Aguardando para sincronizar") | `NoteSyncUi_NeverClaimsEverythingIsSynced_BeforeTheFirstCycleHasCompleted`; `CoordinatorOverHttpTests` (eco-sync-numa) 50 execuções, 0 falhas |
| D1 "Nada com “…”." cortado | a linha tinha margem 4 dentro de uma lista com margens laterais -8 | `Move_ThePickerSearchesExcludesInvalidPlacesAndMovesTheFolder` (posição X >= 0) |
| D2 `$x^2$` cru no cartão | `WorkspaceIndex.Snippet` usa o escâner de fórmulas do editor e `MathPlainText` (x², a/b, √x, α₁); blocos `$$` saem do resumo | `TheSnippetShowsMathAsReadableTextNotAsRawTex`, `Workspace_ANoteCardShowsItsFormulasAsReadableText` |
| D3 diálogo de sincronização | rodapé fixo (`StickyFooterBody`): campos rolam, mensagem + Sincronizar agora/Esquecer token + Fechar/Salvar ficam visíveis; "Esquecer token" passou de Ghost a Secondary (com contorno) | `AssertSyncActionsInView` (estado conflito e estado ligado, 412x860) |
| D5 sem navegador interno em Linux/macOS | o painel mostra o motivo e oferece "Abrir no navegador do sistema" e "Copiar endereço". PDF, EPUB, HTML e mídia já degradavam sozinhos (só o painel de navegador usa `CreateBrowser`) | `StudyBrowser_WithoutAnInternalBrowser_SaysSoAndOffersTheSystemBrowser` |
| D6 atualização fora do Windows | Configurações mostra "Atualização manual" com a explicação quando a plataforma não tem arquivo de atualização; a versão instalada passa a ser lida também em Linux/macOS | `Update_WhereThePlatformHasNoUpdateFile_SaysUpdatesAreManualInsteadOfShowingNothing` |
| D7 Imprimir sem `xdg-open` | `Process.Start` falhando (confirmado aqui: `Win32Exception`) vira mensagem com o caminho do arquivo salvo; os chamadores já exibem a mensagem | verificado por sonda no contêiner (sem xdg-open); `Urbe.Desktop` não tem projeto de teste |

## Recusado: D4 (fonte embutida)

Não embutida. Motivos: (1) as duas plataformas distribuídas já têm a fonte do sistema garantida na pilha (`Segoe UI` no Windows, `Roboto` no Android); uma fonte embutida só mudaria Linux e Web, que não são distribuídos; (2) para valer no Windows e no Android a fonte teria de ir à frente na pilha, o que muda a tipografia do produto inteiro, decisão de identidade (ADD-0037) e não de correção; (3) custo: 4 pesos OFL de Inter somam cerca de 2,5 MB em cada binário (APK de 48,7 MB) e exigem licença no pacote e aviso em `THIRD-PARTY-NOTICES.md`, mais a revisão de todas as larguras fixadas pelos testes de captura. Pilha atual, em ordem (`UrbeTheme.UiFont`): `Segoe UI, Roboto, Inter, Helvetica Neue, Arial, sans-serif`; mono: `Cascadia Mono, Consolas, JetBrains Mono, DejaVu Sans Mono, monospace`. O Inter, quando instalado no sistema (como nas capturas deste laboratório), é usado. Se o proprietário decidir pela fonte própria, o caminho é `avares://` com `Inter` OFL-1.1 e licença ao lado, registrado em ADR.
