# Prova E (Linux) — falha de abertura por fontes: reprodução, correção e limites

Contexto: Mai relatou (#1108, comentários 7623678761 e 7623757900; commit `277c5312`) que o pacote self-contained linux-x64 abortou na primeira diagramação com `Could not create glyphTypeface … Inter … DemiBold` (exit 134), 2/2, sob o perfil Fontconfig padrão do host, e abriu sob perfil isolado (Inter estática ou variável).

## Causa (o que se pôde estabelecer)
O app dependia do Fontconfig do host em dois pontos: a **família padrão** do Avalonia (`fc-match sans-serif`) e o arquivo **Inter do sistema** (`UiFont` listava `Inter` nua). Se o perfil do host não entrega uma face utilizável para a família padrão ou para o peso pedido, o primeiro `TextBlock` aborta o processo.

Reprodução própria (binário publicado do commit anterior, Xvfb, HOME/XDG isolados, Fontconfig por `FONTCONFIG_FILE`):

| Perfil Fontconfig | Antes | Depois |
|---|---|---|
| Sem nenhuma fonte (`sans-serif` sem resultado) | **aborta, exit 134** (`Default font family name can't be null or empty`) | abre |
| Uma única fonte (DejaVu) sem Inter, `sans-serif`→FreeSans | abre | abre |
| Inter estática só Regular+Bold + demais fontes do sistema | abre | abre |
| Perfil do sistema (`/etc/fonts/fonts.conf`) | abre | abre |
| Inter só Regular, peso forçado a regular | abre | abre |

Limite: a mensagem exata de Mai (`glyphTypeface … DemiBold`) **não** reproduziu aqui — não tenho o perfil do host dela (a família "OpenAI Sans"). A falha reproduzida é da mesma classe (a abertura depende da resolução de fontes do host), não a mesma exceção. Não afirmo que a causa dela esteja identificada, só que o caminho que a produz foi removido.

## Correção
- `Urbe.Client/UrbeFonts.cs`: `UseUrbeFonts()` registra o Inter embutido (`Avalonia.Fonts.Inter`, OFL, pacote já usado pelo Lunet, sem fonte avulsa no repositório) e o define como **família padrão** do Avalonia; `UiStack` troca o `Inter` do host pelo Inter embutido.
- `Urbe.Desktop/Program.cs` aplica `UseUrbeFonts()`. Android não foi alterado (não há como compilar/validar aqui).
- Mesmo pacote, sem ajuste de fontes: os cinco perfis acima abrem, inclusive o sem fontes.

## Regressão
`HostFontIndependenceUiTests` (Client): o Inter embutido resolve nos pesos 400/500/600/700 (inclui DemiBold) e a pilha de fontes não traz mais o `Inter` nu. Limite honesto: o teste headless não usa o Fontconfig, então **não** pega a remoção do `FontManagerOptions` (verificado por mutação: sobrevive). Essa parte só é provada pela abertura real nos perfis acima; o roteiro está em `scripts/verify-linux-distribution.sh` da Mai e neste relatório.

## O que não foi feito
Host Debian 13 limpo da Mai, Wayland, edição e reabertura sob os perfis hostis (só abertura), host mais antigo suportado, formato final de distribuição. Nada em aparelho.
