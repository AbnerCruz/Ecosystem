# Registro público candidato do Numa com Conta Abi

**Estado:** identidade/canal aprovados na DEC-0079 A, pin exato registrado no catálogo; não é canal publicado, vínculo individual ou prova de instalação. O suporte de seleção do novo canal no AbiHub permanece em #1197. A [DEC-0078 A](../../governance/responses/DEC-0078.md) aprova composição e identidade exclusiva. Registro da aprovação: https://github.com/AbnerCruz/Ecosystem/pull/1239#issuecomment-7966865592.

**Emissão observada pela operação:** Qnax, 22/12/2026 17h41 BRT; certificado DER 1027 bytes; RSA 3072, SHA384withRSA, validade 10000 dias, CN=numa-account-release,O=abi; SHA-256 público `043ECC64A4B8A71F60DAB70392C8F49C236DC6A2F2111E0D26AFC221E1C94A2E`. Custódia root-only, chave e senha separadas sem exposição. A operação de 23/12/2026 reportou assinatura na Qnax (registro abaixo). A tarefa incremental Qnax 1118872 falhou genericamente; a operação solicitou cópia completa incluída e observou início. Ainda não existe prova verificada de conclusão, recuperação ou custódia externa independente.

**Perfil candidato:** ProductId existente urbe, pacote com.abicruz.numa, distinto de app.urbe.csharp e io.ecosystem.hub.pilot. Emissor da Conta Abi, client eco-numa, audience eco-sync-numa exclusiva, retorno HTTPS /numa/account/callback no domínio do emissor, PKCE S256, cada cliente mantém sua sessão. Não copiar tokens do Hub. O perfil Sync escolhe como candidato a origem HTTPS explícita conta.abicruz.com.br, instância estável abi-sync-qnax-01, separada pela audiência e pelo prefixo /eco-sync/v1 em vez de novo domínio. A escolha não é inferida do IdP: preflight não resolveu sync.abicruz.com.br, e a origem Conta Abi já tem TLS e proxy Caddy 443. Não requer novo DNS, custo ou porta; restringir o proxy a quatro métodos/caminhos do contrato e fallback 404 em /eco-sync/*, antes do handler IdP existente. Preservar assetlinks e demais handlers; não encaminhar Cookie, registrar query/tokens/corpo nem redirecionar. O Caddy 443 e o edge 17611 usam o grupo eco_p11_edge gid 984, sem membros extras, conforme preflight. TLS e rotas Sync ainda exigem prova; não usar origem alternativa ou fallback silencioso. Pacote e perfis técnicos sujeitos à revisão dos bytes exatos.

| Arquivo candidato UTF-8 LF | SHA-256 |
| --- | --- |
| NumaAndroid.profile | `2ba420acde86012691932e9821efe3c01a60fe5c0eabb31579e27b66cacc41f6` |
| NumaSync.profile | `b2d0f4a81ade37860ccc83d72d44e5bbd510f6ebd0f8f4c85b0b14447899fbcf` |

As funções puras profile, sync_profile e representation do provisionador em 03797cbd351fc9b1b4a2d5e62ebe160372e344bf aceitaram a sintaxe e produziram registro público desativado, sem chamada ao Keycloak. A impressão difere da beta e do Hub. Estes SHA-256 identificam os arquivos candidatos; não substituem revisão independente.

**Distribuição:** canal distinto aprovado urbe-account-v, alinhado ao pin de #1197 (head 1601a1eb; MigrationTagPrefix urbe-csharp-v), sem decisão de estágio ou versão; reconciliar catálogo e seleção com #1197/#1228, sem criar Product novo. O pin exato em hub-android-products.json aplica a autorização do proprietário, [DEC-0079 A](../../governance/responses/DEC-0079.md), Issue #1244. A seleção do canal da Conta exige #1197; não tratar beta como edição de Conta. #1240 adiciona os assets dos perfis e exige decisão, recibo Android, TLS, rotas e registro exato antes da ativação; preservar esse fluxo. Manter beta.82 e dados de origem para exportação/restauração voluntária. Atualizações futuras mantêm o mesmo pacote e certificado permanente. O registro existente do Hub no assetlinks deve ser preservado; adicionar somente a identidade Numa depois da revisão. Não inventar APK, App Link verificado ou concessão individual.

## Objeto da DEC-0079 A (aprovado; pin aplicado, sem publicação)

- Fonte integrada `69fc2edbf97933cdc2121468efa3f71cde0c7d8b`, build run 51464949516 / artifact criptografado 17717673066. A operação reportou assinatura Qnax e concordância do certificado privado: com.abicruz.numa, versão 2.0.0, versionCode 2000084, 49371962 bytes, SHA-256 `b0df821883ac8fd9528f695d2737fd3f73d2b09709850f5944ea85191cdc890d`. Sem publicação ou prova instalada.
- Tupla aprovada: `["urbe","com.abicruz.numa","AbnerCruz/Ecosystem","urbe-account-v","043ECC64A4B8A71F60DAB70392C8F49C236DC6A2F2111E0D26AFC221E1C94A2E","DEC-0079","apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj","private"]`.
- SHA-256 JSON ASCII compacto, conforme InstallationPolicy.ApprovalOptionFor e activate-numa.py:

> A — Aprovar urbe, com.abicruz.numa, AbnerCruz/Ecosystem, urbe-account-v, certificado 043ECC64A4B8A71F60DAB70392C8F49C236DC6A2F2111E0D26AFC221E1C94A2E (chave privada); configuração SHA-256 B477F4762343E64EE044880EB739F7B36A4CF97C4A1D0340F1C1D9DEC801AB0B

Aceite canônico do proprietário registrado no portal em #1244. A consequência é aplicar a única linha do catálogo, byte a byte igual à proposta de #1197. Não há decisão de estágio, validação instalada, publicação ou concessão por este ato.

Preflight HTTPS da rodada anterior: assetlinks 200 apenas io.ecosystem.hub.pilot; /eco-sync/v1/me/vault 404; /info e discovery timeout. Então não havia associação do Numa ao domínio; o cliente depende de registro desativado e sonda account-installed antes de enable. Prepare o P12 com o kit e as operações em [SERVICO.md](../../../platform/eco-sync/ops/SERVICO.md) preservando o serviço existente; /info deve retornar 200 no-store e /me/vault anônimo 401 Bearer no-store.

Revisão cruzada de canal: #1197 já preserva a migração pelo prefixo anterior urbe-csharp-v e seleciona o novo canal somente mediante a DEC-0079. A decisão aprovada usa exatamente a tupla desse PR. Este recorte aplica somente o pin, sem alterar o código da Biblioteca; main anterior limita VisiblePackages a io.lunet.studio. Hash recalculado independentemente em JavaScript, verificado contra SHA-256 de abc e contra a opção existente; não abrir outra decisão.
