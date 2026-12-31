# Instalar, atualizar e abrir pelo Hub — P4-3

Autoridades: ADR-0018 / DEC-0030-A. Mapeamento candidato local e explícito em
`docs/architecture/hub-android-products.json`; não substitui a identidade de build do
Product. Pacote do Lunet vem de seu csproj; fingerprint é conferido por seu pipeline.
**DEC-0032 está pendente:** a política A exige aprovar esses valores específicos.
Sem o registro canônico da alternativa A exata, o fluxo permanece bloqueado.
A aprovação vincula também fonte de identidade e condição de chave pública pelo
SHA-256 da configuração; mudar qualquer valor exige nova aprovação.
O Product sem pin não tem certificado confirmado neste mapeamento e usa seu canal independente.

## Fluxo e limites

Selecione APK, baixe e confira, depois toque em Instalar/Atualizar. Uma confirmação
mostra pacote, release, versão instalada e condição de desenvolvimento. Se a fonte
não estiver permitida, o Hub oferece abrir as configurações Android. Voltar não
retoma instalação: toque novamente, repetindo as conferências. Negar bloqueia.

Antes de preparar e imediatamente antes do commit, o Hub consulta aprovação e
canal atuais: não usa aprovação do cache nem inventa permissão offline. Reconfere
bytes em cópia privada e nos bytes copiados à sessão; analisa pacote/versionCode
/signatário atual e consulta o app instalado. Assinantes múltiplos/rotação ainda
não aprovada, assinante incompatível, versão igual/anterior, metadados ausentes,
permissão revogada, erro de rede/disco e bytes alterados bloqueiam ou abandonam.

PackageInstaller.Session exige consentimento Android; REQUEST_INSTALL_PACKAGES
é restrita à UI. `package.install` e `package.open` são concessões separadas,
sem capability pública ou ferramenta de agente. Não há QUERY_ALL_PACKAGES, root,
Device Owner, desinstalação, exportação de APK, acesso a vault/projeto ou comandos
arbitrários. Visibilidade limitada a `io.lunet.studio` e ao candidato
`com.abicruz.numa`; essa visibilidade não é confiança.

Resultado só é confirmado com callback da sessão/operação correta e consulta real
do pacote/versionCode/certificado instalado. Duplicatas ou callbacks antigos não
confirmam uma operação diferente. Ao retornar, o Hub reconcilia a própria sessão;
se o resultado desapareceu, consulta a versão sem alegar sucesso. Cancelar abandona
somente a sessão própria, não remove apps/dados. Não há retomada silenciosa após
processo morto. Preparação é cancelável e limitada a cinco minutos/128 MiB.

Abrir consulta novamente aprovação, pacote/signatário e launcher pelo Android,
somente após toque. Sem aprovação atual, rede, pacote acessível ou launcher, mostra
indisponibilidade. Products continuam funcionando e sendo distribuídos sem o Hub.
Chave pública de desenvolvimento limita substituições acidentais, mas **não prova autoria**.

## Conferência em aparelho (após aprovação específica e integração)

1. Para teste no aparelho de uso diário, use a release Hub publicada após integrar
   o PR. Artifact hub-debug-apk é candidato para ambiente de teste descartável:
   CI e release usam contadores versionCode independentes, portanto o candidato
   pode impedir voltar por atualização à release. Não o instale sobre o Hub do
   dia a dia. Preserve um projeto de teste/backup do Lunet.
2. Antes de DEC-0032-A, confirme bloqueio de instalar/abrir, com download independente
   preservado. Aprovar essa decisão não aprova esta validação DEVICE.
3. Após aprovação, atualize o Hub com rede; selecione Lunet. Consulte a versão real.
   Baixe um APK posterior à instalação atual: versão igual/anterior deve ser recusada.
4. Negue a permissão de fonte. Confirme ausência de instalação/retomada automática;
   conceda por ação explícita nas configurações e volte. Toque de novo para continuar.
5. Cancele na confirmação do Hub e no instalador Android. Nenhum app/dado é removido.
   Aceite outra tentativa; confirme versão/package/signatário pelo sistema e reabra
   o projeto de teste, sem reinstalação destrutiva.
6. Durante a preparação, toque Cancelar instalação. Repita recriando a Activity e
   encerrando o processo antes/depois do envio ao Android: sem sucesso fictício ou
   retomada automática. Volte e confira sessão/versão reais; cancele sessão pendente.
7. Toque Abrir; confirme Lunet. Offline/assinante incompatível/pin pendente bloqueiam
   ações do Hub. O app instalado continua funcionando standalone sem Hub.
8. Product sem pin continua sem instalação/abertura via Hub; canal independente acessível.

P4-3 fica em review até evidência em aparelho. P4-4 é gate separado por Product e
caminho realmente disponível; esta implementação não aprova o corte do Product sem pin.

## Falhas de atualização e recuperação — HUB-204 (candidato, DEVICE pendente)

Uma atualização do catálogo e da confiança pode falhar por timeout, indisponibilidade
do repositório ou conteúdo inválido. Isso **não** autoriza instalar/abrir com dados
antigos: a consulta de confiança é reunida em um resultado temporário e só então
publicada, após cancelamento e verificação de lifecycle. Se falhar, a UI remove
as aprovações deste ciclo, informa que a instalação está bloqueada e preserva
apenas a projeção de leitura já exibida. O botão de atualização volta a responder
ao terminar um refresh, inclusive com erro; o término atrasado de uma requisição
cancelada não pode alterar a UI da requisição mais nova. O Hub não converte
estado de cache em confiança para instalar.

**Roteiro de regressão Android (NN-017):** iniciar o Hub normalmente; abrir
offline e atualizar; voltar à rede e atualizar novamente; alternar conexão
durante a consulta de confiança; repetir toques de atualizar em sequência
quando disponíveis; confirmar que não há fechamento do processo nem controles
travados, e que instalar/abrir permanecem bloqueados se a confiança atual
não pode ser conferida. Capturar `adb logcat` com stack trace caso o fechamento
imediato volte a acontecer. CI verde **não** substitui este teste no aparelho.

HUB-204 é um endurecimento defensivo específico. Sem stack trace e prova DEVICE,
não afirmar que ele corrigiu definitivamente o fechamento imediato anteriormente
relatado pelo proprietário.

## Nome do produto no catálogo Android da Abi

Na edição App Link, a oferta da Conta reconhecida pela
[DEC-0079](../../../docs/governance/responses/DEC-0079.md)
aparece como **Numa** na Biblioteca, na seleção de download e na confirmação
de instalação. O identificador técnico original continua nos caminhos, no registro
e nas referências de migração. O nome apresentado não intervém na validação
da assinatura, da versão, do pacote ou dos bytes. A oferta exige o
[canal Android da Abi](../../../docs/architecture/distribution.md#12-catálogo-android-na-origem-abi).

## Canal próprio de Conta e migração (proposta histórica)

O registro candidato de Conta no catálogo interprodutos
`docs/architecture/hub-android-products.json` vincula pacote, repositório, canal,
certificado exclusivo e a fonte de identidade do Android pela aprovação específica
`DEC-0079`. **Não há decisão DEC-0079 registrada nesta alteração.** O registro
não é autorização, assinatura, versão disponível, publicação nem prova Android.
O SHA-256 da tupla existente é
`B477F4762343E64EE044880EB739F7B36A4CF97C4A1D0340F1C1D9DEC801AB0B`.

O campo opcional `MigrationTagPrefix` é uma referência ao canal anterior
já declarado no registro de publicação automática, não uma aprovação nem
uma nova origem de distribuição. A Biblioteca pode selecionar o canal distinto
de Conta somente com Product/canal monorepo atuais, pin privado único de mesma
origem e prefixo distinto sem colisões, e decisão específica e atual da tupla.
Até lá, o canal automático permanece como hoje; o canal candidato não oferece
APK nem permite instalar/abrir. Se aprovado, a Biblioteca separa o canal anterior
como informação de migração (não como APK elegível do novo pacote). Mesmo que
não exista ainda release de Conta, não apresenta a beta como se fosse o novo app.
Retirada/indisponibilidade da decisão elimina a aprovação das ações. Instalar/abrir
reconsulta canal e decisão, bytes, signatário, pacote e consentimento. O Android
observa somente o pacote aprovado; não consulta, substitui ou apaga a instalação
beta anterior identificada pelo canal de migração. O usuário pode exportar os dados preservados antes de importar
voluntariamente no novo Numa.

O registro `automatic-releases.json`, workflow e tags do canal anterior não mudam.
A emissão/assinatura/publicação do canal novo ainda depende de integração
e validação próprias. Não promover beta ou chave de desenvolvimento; confirmar
instalação lado a lado e migração conforme `tests/P11Numa/README.md`.

## Edições exclusivas de Conta no piloto App Link

O arquivo [de escopo Android](../../../docs/architecture/hub-android-query-scope.json)
é dado de compilação. A lista padrão corresponde aos manifestos normais.
Somente o manifesto App Link inclui também os pacotes reservados a Conta.
Uma mudança do escopo exige nova compilação e conferência do manifesto final.
O arquivo não registra uma oferta, não fixa certificado nem dispensa a decisão.

A Biblioteca direta exige Product ativo, canal Android público na origem
da Abi, prefixo da Conta com publicação manual, certificado privado
exclusivo e aprovação atual da configuração exata. A fonte de identidade
é uma referência documental, nunca carregada como código. Sem um único APK
elegível na versão estável, o aplicativo não é oferecido. O histórico antigo
não promove uma instalação. Não se aplica a essas edições o canal de migração.
Antes do envio ao instalador continua obrigatória a reconferência de bytes,
pacote, versão, signatário e consentimento. O nome de versão lido do APK
também deve coincidir com a tag. As demais edições mantêm suas regras.
