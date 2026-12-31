# Arquitetura, distribuição e plataforma própria

> **Autoridade:** documento de arquitetura, subordinado ao `MANIFEST.md` (em especial **NN-023**), à decisão do proprietário [ADD-0002](../governance/addenda/ADD-0002-product-shells-distribuicao-independente.md) (DEC-0006) e ao [ADR-0006](../adr/0006-product-shell-context-distribuicao-independente.md).
> **Natureza:** conceitual. **Nada aqui implementa** Distribution Profiles, Store, Library, marketplace, pagamentos, contas, servidores, identidade, catálogo ou qualquer Service. Nenhum schema definitivo é criado.
> Legenda: **[Decisão]** tomado pelo proprietário. **[Requisito]** decorre diretamente do texto do proprietário. **[Derivado]** dedução do agente a partir do texto, sujeita a ADR (MANIFEST §53: não é decisão). **[Aberto]** sem decisão.

## 1. Arquitetura não é distribuição [Decisão]

```text
o componente existe no Ecosystem        ≠        o componente é distribuído a um usuário
```

Uma Tool, Service, Workspace ou Product existir no monorepo ou no Registry **não** significa automaticamente que está: incluído em todo produto · instalado · visível · disponível publicamente · gratuito · adquirível · utilizável naquele Host.

## 2. Distribution Profile [Decisão: conceito · Aberto: nome e formato]

Mecanismo conceitual (o nome definitivo pode ser refinado por ADR) que descreve **quais componentes formam determinada edição/distribuição**. Exemplo conceitual (não é formato):

```text
lunet-public
  Product:     Lunet2D
  Bundled:     Lunet Product Shell · Lunet Framework · Runtime · Compiler · Project System · funcionalidades essenciais
  Optional:    Agent Workspace · ferramentas adicionais · plugins · packages
  Marketplace: assets · templates · plugins · packages · Tools compatíveis
  Internal:    administração geral do Ecosystem · observabilidade cross-product do proprietário · ferramentas privadas
```

Não implementado. Plano: formato e validação na **Fase 2** (ADR), packaging/distribuição na **Fase 4**.

Consequências para a arquitetura [Requisito]:

- o estado "distribuído/instalado/visível" de um componente é um dado **do perfil e do usuário**, não do componente;
- **Connections** (UX, ver [`product-model.md`](product-model.md) §5) mostra o que o perfil inclui e o que está instalado, consultando o Registry — sem modelo paralelo;
- uma capability opcional ausente nunca vira dependência essencial (MANIFEST §7, §9).

## 3. Três eixos independentes de disponibilidade [Requisito]

A arquitetura precisa suportar, **separadamente**:

| Eixo | Valores conceituais (não são contrato) |
|------|----------------------------------------|
| 1. Visibilidade | `public` · `private` · `internal` |
| 2. Forma de distribuição | `bundled` · `optional` · `marketplace` · `unavailable` |
| 3. Modelo comercial | `free` · `paid` · `subscription` · `entitlement` |

**[Aberto]** Nomes e formato concretos só serão definidos na fase de Contracts/Registry/Packaging, por ADR. Não foi adicionado nenhum campo a `ecosystem.json` nem a schemas por causa disto.

## 4. Independência de distribuição: NN-023 [Decisão]

> Um Product declarado distribuível deve poder ser empacotado, publicado, instalado, atualizado e utilizado em seu domínio essencial sem exigir que o Ecosystem Hub seja distribuído ao usuário final.

Complementa NN-003 (funcionamento) com a garantia de **distribuição**. Cenário suportado explicitamente: `Ecosystem Hub: visibility private/internal` com `Lunet2D` e `Urbe` públicos. Fiscalização: [`enforcement-matrix.json`](../governance/enforcement-matrix.json) (hoje `CHK-BOUNDARIES` sobre o grafo declarado; testes standalone, release pipeline, packaging, validação de Distribution Profile e DEVICE em fases posteriores).

## 5. Store e Library são conceitos diferentes [Decisão]

```text
Store    = conteúdo disponível para adquirir/instalar
Library  = conteúdo que o usuário possui, instalou ou tem direito de usar
```

A Library do Lunet poderá conter: projetos, assets, plugins, templates, packages, Tools, conteúdo adquirido, downloads, atualizações. **Não implementado.**

## 6. Um catálogo, não duas infraestruturas [Decisão]

O Lunet poderá ter um ecossistema comercial próprio. Evitar construir duas infraestruturas separadas para `Store` e `Asset Store`:

```text
Lunet Store
├── Assets
├── Plugins
├── Templates
├── Packages
└── Tools
```

Na UX pode existir uma área "Asset Store"; tecnicamente, **Assets são uma categoria do catálogo/marketplace geral do Lunet**. Nenhum backend, marketplace ou sistema comercial é implementado agora.

## 7. Plataforma first-party própria [Decisão]

O Ecosystem deve permitir que o proprietário possua sua própria plataforma de: distribuição · downloads · atualizações · catálogo · identidade · biblioteca · entitlements/licenças · commerce · marketplace · comunidade.

> **First-party by default; external distribution by choice.**

Plataformas externas não são a autoridade arquitetural do produto. Podem, no futuro, receber uma versão Starter, de divulgação, uma edição limitada ou um canal de aquisição, enquanto a versão completa é distribuída pela infraestrutura própria.

**Requisitos decorrentes** [Derivado — sujeitos a ADR; não são decisão]:

1. **Canal ≠ produto.** O artefato de um Product é produzido uma vez pelo release pipeline e publicado em canais diferentes; nenhuma plataforma de distribuição entra no domínio essencial do Product. Uma estratégia comercial atual não pode virar dependência técnica impossível de mudar (texto do proprietário).
2. **Edições por Distribution Profile,** não por bifurcação de código: Starter/limitada/completa são perfis sobre os mesmos componentes.
3. **Identidade e entitlements não entram no domínio essencial.** Conta/licença só é exigida para funcionalidades de catálogo, commerce e comunidade. Projetos, vaults e arquivos do usuário continuam utilizáveis sem conta, sem servidor e offline (MANIFEST §40, §41).
4. **Nenhum backend obrigatório** para o domínio essencial (MANIFEST §40, §47).
5. **Autoridade única** para catálogo, entitlements e versões publicadas (NN-001): quando existirem, cada um terá uma fonte canônica; caches e índices (inclusive os do Hub ou do portal) permanecem projeções (MANIFEST §42).

## 8. Infraestrutura compartilhada, experiência própria [Decisão]

No futuro podem existir Services compartilhados: `Identity`, `Catalog`, `Commerce`, `Entitlements`, `Downloads`, `Updates`, `Reviews`, `Creator Profiles`, `Notifications`. Cada Product Shell apresenta **experiência própria**: a "Lunet Store" pode usar Catalog, Commerce e Entitlements sem o usuário conhecer esses nomes; uma futura "Urbe Store" poderia reutilizar a infraestrutura sem compartilhar catálogo, política ou identidade visual.

**Nenhum desses Services deve ser criado agora.** NN-020 e NN-022 valem integralmente: extração só acontece quando reduz a complexidade total e existem consumidores reais, contrato e ADR. Nomes citados no texto do proprietário como caminhos de exemplo (`platform/commerce`, `platform/identity`, `platform/store`, `platform/community`, `platform/entitlements`, `platform/distribution`, `tools/editor`, `tools/sprite-studio`, `workspaces/agent`) **não existem e não devem ser criados** sem implementação real.

## 9. O que ainda não está decidido [Aberto]

- quando e como a plataforma first-party será construída (a direção está decidida em DEC-0021-C; fase, Services e plano não);
- quais Services existirão, com que fronteiras, e se algum será extraído;
- qual é a fonte canônica de catálogo, entitlements e identidade;
- política de edições (Starter/limitada/completa) e canais externos;
- modelo de extensões/plugins e de Tools de terceiros no catálogo (MANIFEST §29 exige ADR para o modelo de plugins).

## 10. Source × Distribution, arranjo atual e direção (P2-12, DEC-0021-C) [Fato · Decisão]

```text
SOURCE        = onde o produto é DESENVOLVIDO            → Ecosystem, apps/<id>   (ecosystem.json: components.<id>.path)
DISTRIBUTION  = por onde builds/releases/web CHEGAM      → hoje, os repositórios de origem        (docs/distribution/current.profile.json)
                ao usuário
```

**Fato (DEC-0008-A, DEC-0009-A, DEC-0016, DEC-0017-A; transitório e intencional):** o código vive **só** no Ecosystem (`apps/urbe/`, `apps/lunet2d/`). `AbnerCruz/Urbe` e `AbnerCruz/Lunet2D` **não são lugares de desenvolvimento**: são espelhos que o `sync-from-ecosystem.yml` mantém iguais a `apps/<id>` e que continuam construindo e publicando releases (e o Urbe Web, no Pages) com os pipelines e secrets que já tinham. Um commit humano que mexa fora de `.github/` nesses repositórios é deriva (o espelho para e abre uma Issue). Observação: o campo `source.repository` de `ecosystem.json` guarda esse repositório de **origem** (nome histórico); não é a fonte de desenvolvimento, que é o `path`.

O arranjo atual está descrito **como dado**, sem alterar nenhum canal, em [`docs/distribution/current.profile.json`](../distribution/current.profile.json) (Distribution Profile `current`, validado por `CHK-REGISTRY`; as localizações vêm de `ecosystem.json`, não são copiadas). Achado de P2-12: o eixo provisório `distribution` não tinha um valor para "canal externo ao Ecosystem" (GitHub Releases/Pages); foi acrescentado `external-channel` — mais uma razão para os nomes só serem congelados depois da decisão (P2-9).

### Direção decidida (DEC-0021-C) [Decisão]

O proprietário escolheu **C**: a plataforma first-party é a distribuição principal **futura**, de forma **progressiva**. Até ela existir, o arranjo atual (perfil `current`) continua valendo — nada muda para apps instalados, URLs, atualizadores, assinatura ou Urbe Web. Quando existir, cada Product migra em **item próprio**, um por vez, com versão-ponte de atualização, redirecionamento e recuperação; os repositórios antigos passam a **canal alternativo** (releases históricas, recuperação), sem serem apagados ou arquivados. A direção está registrada como dado, não operacional, em [`docs/distribution/target.profile.json`](../distribution/target.profile.json) (status `target`). Construir a plataforma não foi decidido nem planejado aqui: os Services dela só nascem com consumidor real (NN-020, NN-022; §8).

### Consequências reais por cenário (insumo de DEC-0021; escolhida: C)

| Aspecto | A — manter por mais tempo | B — centralizar no Ecosystem/GitHub | C — plataforma first-party (progressivo) |
|---------|---------------------------|--------------------------------------|-------------------------------------------|
| Apps instalados | nada muda | Urbe só atualiza se a versão-ponte sair antes no canal antigo (mudança de produto, item próprio, NN-013); beta: reinstalar é aceitável (ADD-0006) | só quando a plataforma existir; precisa de versão-ponte por produto |
| URLs existentes | iguais | Urbe Web muda de `/Urbe/` para uma rota do Ecosystem; links divulgados quebram sem redirecionamento | iguais até a migração de cada produto; depois, redirecionamento a partir dos repositórios antigos |
| Canais de atualização | `releases/latest` por produto, como hoje | `releases/latest` passa a ser único para o repositório (tags prefixadas): os leitores atuais podem ler a release de outro produto | canal novo por produto; os antigos permanecem como ponte |
| Assinatura Android | chave e `versionCode` ficam onde estão (R-LUN-1/R-URB-1 eliminadas) | a chave e os secrets precisam ser levados ao Ecosystem; sem a mesma chave o APK não atualiza por cima | idem B para a plataforma que assinar/hospedar |
| Electron updater (Urbe) | lê `owner/repo` do `package.json`, sem mudança | exige mudar o repositório lido (código de produto) | exige canal compatível ou ponte |
| Urbe Web / PWA | mesmo escopo de service worker e PWAs instalados | escopo e URL do service worker mudam; PWAs instalados e o armazenamento por origem precisam ser provados antes (P1-10 já mostrou o cuidado) | depende do domínio da plataforma; mesma ressalva |
| GitHub Releases | continuam sendo o histórico e a fonte dos instaladores | histórico antigo fica no repositório de origem; novas no Ecosystem | passam a canal alternativo/espelho |
| Histórico, Issues e PRs | preservados (DEC-0013-A: Issues dos produtos ficam nas origens) | idem; nada é apagado | idem; nada é apagado |
| Redirects | desnecessários | necessários (Pages e links) | necessários na migração |
| Fallback / recuperação | o proprietário já instala a partir das releases (portal) | manter o canal antigo vivo durante a transição | manter os canais antigos como recuperação |
| Custo | latência de 10–15 min do espelho; dois repositórios vivos | mudança de produto e risco de quebra | construir a plataforma (Services especulativos são proibidos sem consumidor, NN-020/NN-022) |

**Invariante de todos os cenários:** nenhum repositório antigo é apagado ou arquivado, nenhum Pages é desligado e nenhuma release é removida por esta decisão; qualquer aposentadoria é item próprio, com plano de migração e evidência. A direção de longo prazo (Ecosystem como fonte; plataforma first-party como possível distribuição principal; repositórios antigos como espelho/canal alternativo/legado) é a de [§7](#7-plataforma-first-party-própria-decisão), sem prazo.

## 10.1 Localização canônica de canais no próprio Ecosystem [Derivado de DEC-0031]

Quando um Product continua tendo `source.repository` histórico e `publicUrl` próprio, mas passa a publicar GitHub Releases diretamente no monorepo, nenhum desses dois campos representa corretamente o novo canal. O Distribution Profile resolve isso sem duplicar URL: `locationFrom: ecosystem.repository` aponta para `ecosystem.repository`, enquanto `kind: github-release` define que o canal é a área de Releases daquele repositório.

Esse valor não cria um quarto eixo de distribuição e não altera os valores congelados em P2-9; é apenas uma origem de localização para `channels[]`. Lunet e Hub já exercitam o locator em canais reais. O Urbe só muda seu perfil `current` para esse locator depois da publicação e validação do primeiro `urbe-v*` em P4-9; até lá `source.repository` continua sendo seu canal de release primário e `publicUrl` continua sendo a PWA antiga.

## 11. Atualização decidida: builds diretos (DEC-0031)

ADD-0015 autoriza substituir o requisito de espelho por pipelines diretos por Product.
A seção 10 registra o arranjo anterior; o corte operacional é gradual, em P4-10/P4-9.
Enquanto não publicados e conferidos, os canais de current continuam os reais.
Detalhes e bloqueios: [direct-releases.md](../distribution/direct-releases.md).

## 12. Catálogo Android na origem Abi

Extensão do locator de §10.1 para o Android de Numa (`urbe`) e Mai
(`institution`). Os eixos de ADR-0012 ficam intactos. A plataforma genérica
`first-party-platform` continua vetada em `current`. A PWA preserva `publicUrl`.
Este contrato não inscreve produtos, concede assinatura ou habilita o piloto.

O campo opcional `ecosystem.abiAndroidOrigin` em `ecosystem.json` aceita somente
`https://abicruz.com.br/abi/`. A distribuição ativa exige um Product ativo,
`bundled`, `public`, `first-party`, identidade Android privada aprovada e publicação
manual. Só um canal pode conter Android, sem espelho, fallback de instalador ou
URL no perfil. Cada catálogo resolve em `<origem><component>/current/catalog.json`.
O APK é o arquivo `<sha256>.apk` ao lado. O portal projeta a localização do catálogo.
Jamais deriva desse canal uma release, um instalador ou uma consulta por tag.

| Campo do canal | Valor obrigatório |
| --- | --- |
| `id` | `<component>-abi-android` |
| `kind` | `abi-android-https` |
| `role` | `primary` |
| `locationFrom` | `ecosystem.abiAndroidOrigin` |
| `artifacts` | Apenas `android-apk` |
| `updateMechanism` | `abi-catalog` |
| `enrollmentSha256` | SHA-256 minúsculo do primeiro catálogo HTTPS verificado, geração 1 |

### Entrada por produto

1. Conferir a autorização de identidade, recuperação, vínculo da Conta e a
   autorização dos bytes exatos antes de qualquer exposição. Para o Numa, a
   importação integral de 2.0.2 usa o índice anterior com a declaração histórica
   real. Os códigos interrompidos permanecem reservados. A Mai não possui etapa
   GitHub. A identidade aprovada e os comprovantes privados da primeira
   publicação precedem a inscrição pública.
2. Na origem oficial, o observador independente confere por GET o catálogo de
   geração 1, o APK e novamente o mesmo catálogo, sem redirecionamento. Confere
   tamanho, digest, pacote, código, versão, certificado e aprovação do assinador.
   A Mai permite essa observação anterior ao índice pelo fluxo privado de
   primeira publicação. Se a autorização ou a prova faltar, manter fechado.
   Nenhuma rota nova de ensaio, credencial no perfil ou oferta fictícia.
3. Vincular uma única vez o resultado conferido ao produto em
   `AbiAndroidChannel.Observations`. Cada registro depende da prova externa.
   `FirstCatalogSha256` cobre os bytes canônicos recebidos por HTTPS.
   `IdentitySha256` e `DecisionSha256` cobrem os bytes UTF-8 dos objetos
   correspondentes em `hub-android-products.json` e `decisions.json`, de
   `{` até `}`, inclusive, conforme `JsonElement.GetRawText()`. Uma alteração
   nesses objetos invalida o vínculo. A conferência de consistência é offline.
   Somente o observador externo comprova os GETs. Registrar as provas na revisão
   de entrada e manter os recibos privados fora da origem de arquivos.
4. Registrar de forma coordenada o perfil e a origem, a identidade da Mai
   quando aplicável, a política manual, o vínculo no piloto assinado e a
   revisão exata dos cinco documentos autorizados. Projetar o índice e repetir
   o GET independente do índice, catálogo, APK, catálogo e índice. A inscrição
   histórica não comprova a disponibilidade atual nem libera APKs posteriores.
5. Preservar o digest de entrada durante as próximas gerações. Cada edição exige
   os controles próprios de continuidade, aprovação e integridade. Uma retirada
   explícita usa `availability=unavailable`, preservando o canal histórico
   comprovado. A retirada precisa chegar aos clientes mesmo com decisão revogada.
   A reativação volta a exigir a identidade e a decisão válidas.

### Inscrição histórica do Numa

Em 31/12/2026, o observador externo obteve da origem oficial o catálogo de
geração 1, o APK e novamente o mesmo catálogo. A versão 2.0.2 (2000086)
corresponde à referência de recuperação da DEC-0088. O registro em
`AbiAndroidChannel.Observations` vincula o catálogo à identidade aprovada
por DEC-0079. A declaração do perfil, o piloto compatível e a projeção dos
cinco documentos requerem validação coordenada. Essa inscrição não autoriza
outra versão, o uso da chave de assinatura ou a admissão da Mai.
