# Releases diretas dos Products

## Diretriz vigente de autonomia e entrega (DEC-0063 / ADD-0034)

[ADD-0034](../governance/addenda/ADD-0034-autonomia-integracao-releases.md) prevalece sobre a exigência anterior de label: PR pronto, escopo autorizado e todos os checks verdes integram automaticamente. Cada app cujo código mudou recebe release própria; estágio alfa/beta/dev/estável pertence exclusivamente ao usuário, agente apenas incrementa número. Claude tem máxima no Urbe, sem autoridade sobre governança do Ecosystem, própria concessão ou estágio. Pendência bloqueia só a ação dependente; registrar proposta de mudança da regra e avançar trabalho independente autorizado. Governança não é contornada; review do proprietário vinculada ao head substitui label quando necessária. CI não significa DEVICE.


Decisão: ADD-0015 / DEC-0031 / ADR-0019. Código em apps/<id>; builds nos workflows
da raiz. Nenhum app depende do Hub. Releases têm tags prefixadas por produto.

| Product | Pipeline | Publicação | Assinatura / estado |
|---|---|---|---|
| Lunet2D | lunet2d-release.yml | main ou dispatch, development | Mesma chave pública de desenvolvimento e pin de certificado; não é canal estável |
| Urbe | urbe-build.yml / urbe-release.yml | tag urbe-v<package.version> | Mesma chave privada obrigatória para publicação Android; pipeline preparado |
| Hub | hub-ci.yml | Somente validação no CI. Distribuição reservada à VPS Abi | Certificado de depuração conferido localmente no executor, sem upload |
| Ecosystem AI | ecosystem-ai-release.yml | Pré-release de desenvolvimento para desktop | Arquivos por plataforma com checksums |
| Atlas Forge, Math Authoring e Tabletop RPG | product-package-release.yml | Disparo com produto e revisão da main | ZIP do projeto web ou das bibliotecas e checksums |
| Instituição | institution-release.yml | main (pré-release imutável institution-v<VERSION>) | Chave beta PÚBLICA `apps/institution/tools/institution-dev.keystore` (DEC-0071; alias `institution`, senha `institution-dev`; keystore SHA-256 `9b302e28…b5ea`; certificado SHA-256 `43:89:54:1E:78:2F:AB:C4:83:9B:17:5F:C2:15:FD:AE:86:21:60:6D:21:D0:5F:34:78:C6:C4:41:DC:F4:1D:74`). Atualiza por cima; não prova autoria. |

## Conferência dos canais legados

A [política de publicação](automatic-releases.json) vale também para o disparo direto
e para repetições da fila. Lunet2D, Ecosystem AI e os três produtos de
`product-package-release.yml` usam o mesmo seletor do integrador. Para publicar,
o workflow precisa vir da `main`. A política do produto deve ser igual e automática
na revisão desse workflow, no commit de origem e na ponta da `main` consultada
pelo executor. Outro produto pode mudar de canal independentemente.

Se a origem ou a política vigente indicar `manual` ou `vps-only`, o disparo de
publicação não empacota o produto. Uma mudança detectada depois do empacotamento
interrompe a criação da release. As prévias de CI dos PRs continuam separadas.
Alterar somente a receita do workflow preserva os testes sem reemitir uma versão.
A indisponibilidade da origem ou uma política ambígua bloqueia a operação.

Para migrar um canal, primeiro aguarde o encerramento de todas as execuções
anteriores e confira a ausência de publicações em andamento. Uma definição antiga
já iniciada usa o código anterior. A última leitura da `main` e a criação de uma
release são operações distintas. Durante o corte, evite novos disparos e não
reexecute definições antigas. A inscrição do app na VPS e a inclusão no Abihub
continuam dependendo da identidade e da primeira publicação conferida.

## Hub

A política `vps-only` em `automatic-releases.json` mantém os testes, a versão e o código Android monotônico. Não cria intenções de publicação no GitHub e ignora as antigas, mesmo incompletas. Os registros históricos permanecem intactos. O arquivo `hub-release.yml` recebe chamadas residuais do integrador anterior sem executar jobs ou conceder permissões. Uma integração verde não comprova disponibilidade de APK na VPS.

## Lunet

O integrador dispara automaticamente a conferência quando o produto, a dependência
monitorada ou o workflow muda. Verifique a execução existente antes de qualquer
tentativa de recuperação.
Conferir os três jobs: test → apk → release. Downloads são standalone nas Releases
do Ecosystem, tag lunet2d-vX.Y.Z-dev.N; APK, SHA256SUMS e manifest do Product.
O versionCode e o sufixo dev passam para 1000000 + contador do workflow. A origem
estava abaixo desse piso; preserva io.lunet.studio e certificado SHA256 48:07:F9:08:
0B:F5:53:5D:20:73:44:76:E3:E3:BC:9F:E6:44:6C:70:E3:84:77:14:86:E6:AC:33:3E:DD:92:07.
Não mudar o piso/renomear o workflow sem verificar monotonicidade de versionCode.

**Canal único desde DEC-0064 / ADD-0035:** a sincronização `sync-from-ecosystem.yml` no Lunet2D legado foi desativada em 15/11/2026. Não reativar, consertar CI legado ou enviar releases para aquele repositório. Build, rollback compatível, assinatura e publicação acontecem exclusivamente no Ecosystem, respeitando versionCode e certificado.

## Urbe: corte direto, sem espelho

DEC-0039 substitui a exigência de versão-ponte e de preservar a assinatura legada para o corte do Urbe. O proprietário escolheu deliberadamente **backup/export da cidade + reinstalação** e abandono de `AbnerCruz/Urbe` como canal ativo.

Estado operacional:

1. código canônico: `apps/urbe`;
2. Web/PWA atual: `https://abnercruz.github.io/Ecosystem/urbe/`;
3. releases Android/Windows: GitHub Releases do `AbnerCruz/Ecosystem`, tags `urbe-v<versão>`;
4. updater do app novo: Ecosystem, filtrado por tag/asset do Product; nunca `/releases/latest` global;
5. repositório `AbnerCruz/Urbe`: histórico congelado, sem `sync-from-ecosystem` e sem novas releases.

O primeiro release direto pode ser `1.8.3-beta`; ele não precisa chegar ao canal antigo. No Android, a migração desde a instalação legada é deliberadamente incompatível com atualização in-place: faça backup/export da cidade, desinstale a versão antiga, instale o APK direto e restaure o backup.

### Assinatura Android do canal beta direto

O canal beta usa `apps/urbe/tools/urbe-dev.keystore`, chave **PÚBLICA** e estável, exclusiva do Urbe no Ecosystem. Ela serve para continuidade técnica entre builds beta diretos, não para provar autoria.

- alias: `urbe`;
- senha pública do canal de desenvolvimento: `urbe-dev`;
- certificado SHA-256: `19:D9:49:32:17:4A:E7:90:82:EC:52:4C:BC:42:AD:48:A7:13:4F:AC:46:82:38:7A:50:68:15:EF:E6:5E:6C:F3`;
- hash SHA-256 do keystore: `36a597cd0f276c6118a5bc4572eb6920880c7c80891feffcfde0f795e2ccf97b`.

O CI verifica os dois hashes antes de construir e reconfere o certificado do APK. Como a chave é pública, este canal deve continuar identificado como beta/desenvolvimento; uma futura identidade estável privada exige item/decisão próprios.

### Publicação

`urbe-cutover.yml` agora possui somente o corte direto. O proprietário fornece a versão exata atual; o workflow cria a tag imutável `urbe-v<versão>` na `main` e dispara `urbe-release.yml`. Não há etapa `legacy-bridge`, tag `urbe/v*` nem chamada ao repositório antigo.

Depois da primeira release direta, validar em DEVICE:

- backup/export feito antes de remover a instalação legada;
- APK direto instala após a desinstalação deliberada;
- backup restaura a mesma cidade/vault e permanece editável;
- fechar/reabrir e funcionamento offline do domínio essencial;
- atualização posterior entre **duas builds diretas** mantém a assinatura beta e funciona sem reinstalação;
- Web/PWA abre na URL do Ecosystem.


## Urbe C# no Android: Urbe Beta 2.0 nativa (DEC-0048 / ADD-0025)

A partir de `2.0.0-beta.10`, `urbe-csharp-mobile-release.yml` publica o **cliente nativo** (`apps/urbe/csharp/src/Urbe.Android`, compilado com `-p:UrbeChannel=beta`). O canal é o mesmo das betas 2.0 anteriores: identidade `app.urbe.csharp`, tags `urbe-csharp-v*` e o mesmo certificado beta público. A interface Blazor congelada (`Urbe.App`) deixa de ser publicada. A versão do canal tem uma só fonte, `UrbeBetaVersion`/`UrbeBetaVersionCode` em `Urbe.Android.csproj`: mudá-la e integrar na `main` autoriza o **dispatch explícito** de `urbe-csharp-mobile-release.yml` pelo integrador confiável. O push à `main` feito pelo `GITHUB_TOKEN` não dispara outro workflow via `on:push`; portanto, a integração executa `gh workflow run` somente quando o estado combinado altera o `.csproj` canônico ou o workflow oficial. A verificação do integrador e os gates críticos continuam obrigatórios. O workflow mantém a tag imutável, assinatura/certificado e verificação de checksums; não reempacotar nem publicar APK manualmente. A mesma release traz o cliente para Windows (`Urbe.Desktop`, autocontido, `Urbe-CSharp-<versão>-Windows-x64.zip` com `Urbe.exe`), anexado por um segundo job; uma release já existente sem ele recebe o zip (nada já publicado é substituído). O APK de prévia dos PRs mantém a identidade de prévia. A validação no aparelho continua pendente (NN-017).

## Novo Product

Declare identidade e versão no manifest, comando de teste, workflow de build
seletivo, política de publicação e assinatura. Registre canal no Distribution
Profile e consumidores. Use prefixo <id>-v e assets/checksums próprios. Se sua
release deve sair após merge automático, acrescente dispatch seletivo ao integrador
com teste; pipelines por tag não recebem dispatch de publicação em main.

## Conferência no Android

Baixar APK direto do Lunet, conferir versão e assinatura, atualizar por cima do
Lunet existente sem desinstalar; reabrir um projeto, editar, executar e importar ZIP.
Esta validação humana está pendente e não é substituída pelo CI.

O perfil `current` usa `locationFrom: ecosystem.repository` para o canal GitHub Releases do Lunet e o histórico do Hub, derivando a localização de `ecosystem.repository` em `ecosystem.json` sem copiar URL. O mesmo locator será usado pelo canal de releases do Urbe somente depois que uma release `urbe-v*` existir e for validada. Urbe permanece no canal antigo até P4-9.

Rastreabilidade da tarefa: **P4-10**, Issue #120, handoff
`HO-20261003-releases-diretas`. O ID P4-8 foi usado por engano na
implementação/PR #123 e na resposta #126; esses registros históricos
permanecem preservados. P4-8 identifica Patch Notes (Issue #119).
Reconciliação: P4-11, Issue #128. P4-9 depende de P4-10.
