# Prova E (Linux) no candidato #1108 — SHA `ae026b7784d9fcb9be31d0b9e7f3d777577fe161`

Ordem do proprietário (12/12, 06h50 BRT): Prova E no candidato atual, Linux gráfico limpo, artefato de teste, instalar/extrair como usuário, abrir com Fontconfig padrão, editar, encerrar, reabrir.

## SHA e artefato
- Head do PR #1108 e da branch `claude/festive-keller-whkoy0` puxado e conferido antes do teste: `ae026b7784d9fcb9be31d0b9e7f3d777577fe161`.
- O CI **não** publica artefato Linux do Numa (só APK de prévia e ZIP Windows). O artefato de teste é o mesmo pacote da Prova E da Mai: `dotnet publish apps/urbe/csharp/src/Urbe.Desktop/Urbe.Desktop.csproj -c Release -r linux-x64 --self-contained true`, empacotado em `Urbe-linux-x64.tar.gz` (59 074 481 bytes, sha256 `4a9331faf1d38140962b2a3c4ad6042fd0f76bc579b64bd9a571c58da9b6414a`). Não é o formato final de distribuição.

## Procedimento
1. Usuário comum novo (`eco`, não root, HOME limpo): `tar xzf` em `~/prova/app`; vault sintético com `Prova.md`.
2. Xvfb 1400x900, **Fontconfig padrão do host** (sem `FONTCONFIG_FILE`; `fc-match sans-serif` = Inter do sistema).
3. Abre sem erro (log vazio). Entrada X11 real: abre a nota, edita (com acentos), encerra por SIGTERM, reabre: texto presente.
4. Segunda edição, `kill -9`, reabre: texto presente.
5. Terceira edição, SIGTERM, reabre num display próprio (`:98`): texto presente.

## Resultado
**Passou, sem defeito de produto encontrado neste SHA.** Disco final: `Texto original. Editado na Prova E 12/12 áéç. Segunda edicao. Terceira.` Capturas em `evidence/prova-e-ae026b7/`.

## Observação
Nas capturas no display `:99` aparece um retângulo branco no canto: é do `explorer.exe` do Wine que o subagente do Windows abriu no mesmo display, não do Numa. Por isso as capturas `e07`/`e08` foram refeitas em display isolado.

## Limites
Linux/Xvfb, sem Wayland, sem host Debian 13 da Mai, sem Fontconfig sem Inter (esse caso foi coberto no PROVA-E-LINUX-FONTES.md, SHA anterior), sem aparelho. Não é validação em aparelho nem libera release.
