# Estudo: identidade Eco, contas e dispositivos (insumo para DEC-0074)

Status: **PROPOSTA/INFERÊNCIA**, não decisão. Não responde DEC-0074. Fatos citados vêm de fontes primárias (RFCs/specs) ou foram verificados nesta sessão; o que veio de memória ou de blogs de terceiros está marcado.

## 1. Pesquisa

### 1.1 Padrões (fontes primárias)

| Fonte | O que fixa para o Eco |
|---|---|
| RFC 8252 (OAuth 2.0 for Native Apps), <https://www.rfc-editor.org/rfc/rfc8252> | App nativo usa **navegador externo** (nunca webview embutida), redirect por loopback `http://127.0.0.1:porta` (porta livre) ou esquema privado/claimed https; PKCE obrigatório. §8.3 recomenda IP literal em vez de `localhost`. Aplicado no lab. |
| RFC 7636 (PKCE), <https://www.rfc-editor.org/rfc/rfc7636> | S256; `plain` só como legado — lab recusa. |
| RFC 9700 (BCP 240, OAuth Security BCP, 2025), <https://www.rfc-editor.org/rfc/rfc9700> | PKCE para todos os clientes de code flow; comparação exata de redirect; refresh de cliente público deve ser **rotativo com detecção de reuso** ou sender-constrained; sem implicit/ROPC. Lab implementa rotação + reuso derrubando a sessão. |
| RFC 6749 + draft OAuth 2.1 | Base; 2.1 consolida o acima. |
| OpenID Connect Core 1.0, <https://openid.net/specs/openid-connect-core-1_0.html> | `id_token`, `nonce`, discovery, userinfo. Eco só precisa de OIDC se houver login federado; para o Sync basta access token. |
| RFC 9068 (JWT access token profile), RFC 8725 (JWT BCP), RFC 7517 (JWKS) | `typ: at+jwt`, `aud` obrigatório, **alg fixado pelo verificador**, rotação por `kid`. Lab segue. |
| RFC 8628 (Device Authorization Grant), <https://www.rfc-editor.org/rfc/rfc8628> | Para dispositivos sem navegador/teclado (TV, CLI, agente headless). Não é necessário para Android/desktop (loopback/claimed link cobrem); fica como extensão. Não coberto no lab. |
| RFC 7009 (revogação), RFC 7662 (introspecção), RFC 9449 (DPoP) | Revogação explícita; introspecção dá revogação imediata a custo de ida-e-volta; DPoP liga token à chave do dispositivo (mitiga roubo de token). |
| W3C WebAuthn L2/L3, <https://www.w3.org/TR/webauthn-3/> | Passkeys como método de login primário, resistente a phishing; Android (Credential Manager) e desktop suportam. É método de autenticação do IdP, **ortogonal** ao formato de token; exige que o IdP escolhido suporte. Não coberto no lab. |

### 1.2 Refresh e revogação: o trade-off central

Access token JWT curto validado offline pelo `eco-sync` + refresh rotativo guardado no cofre do SO. Revogar = marcar a sessão do dispositivo; o resolvedor passa a recusar quando vê o feed (poll curto) ou no `exp`. **Janela medida no lab: ≤ 30 s com feed; ≤ 5 min + 30 s sem feed.** Alternativa: introspecção a cada chamada (imediata, mas o Sync passa a depender da disponibilidade do IdP em cada request, o que fere o espírito de NN-003/NN-023). O contrato do Hub já prevê "offline não permite remoção instantânea" (`docs/eco/12-Hub.md`), então janela limitada é coerente.

### 1.3 Opções de IdP (licença/operação; portabilidade)

Legenda de confiança: **[V]** verificado nesta sessão; **[M]** memória, rever antes de decidir; **[B]** blog de terceiros/vendedor de VPS (fraco).

| Opção | Licença | Operação em VPS pequena | Portabilidade / observações |
|---|---|---|---|
| **Biblioteca no próprio serviço: OpenIddict** (ASP.NET Core) | Apache-2.0 [M]; "free and open source" [V] | Sem processo extra; roda no mesmo host do `eco-sync`; Postgres/SQLite via EF. Você escreve login/UI, recuperação, e-mail, passkeys (via ASP.NET Identity). | Protocolo padrão (OIDC/JWKS); tokens validados por qualquer RS. C#-nativo (NN-005). Custo: **o Eco passa a ser o responsável por segurança de conta**. |
| **Keycloak** | Apache-2.0, projeto CNCF incubating [V parcial: CNCF; licença M] | JVM/Quarkus: pesado. Guia oficial de sizing existe; testes de HA usam pods de 8 GB [V]; um guia de VPS diz heap = 70% do limite + ~300 MB não-heap [B]. Realisticamente ≥ 1,5–2 GB para folga. Upgrades de major mudam config/temas [M]. | Padrão forte, SPI e admin completos, passkeys, device grant prontos. Exportável (realm JSON) e substituível por ser OIDC padrão. |
| **ORY Hydra (+ Kratos)** | Apache-2.0 [M] | Go, leve (dezenas de MB); Postgres/SQLite. **Hydra não tem login/consent UI**: você constrói. Kratos cobre contas/passkeys, mas são 2 serviços + UI própria. | Padrão; dois binários e cola. Parte de recursos corporativos é da ORY Network (paga) [M]. |
| **Authentik** | Núcleo MIT, recursos enterprise em licença própria [M] | Python + Postgres (+ worker); 2 GB+ recomendado [B]; UI de fluxos poderosa e complexa. | Bom para proteger apps sem login; excessivo para uma conta Eco única. |
| **Zitadel** | AGPL-3.0 [V página do repo]; mudança recente de Apache→AGPL [M, confirmar] | Go + Postgres ≥ 14 [V]; guias sugerem ≥ 4 GB confortáveis [B]. | AGPL: obrigações se modificar e expor como serviço; risco de política para um Eco que quer licença livre de surpresas. |
| **Dex / Authelia** | Apache-2.0 [M] | Muito leves, mas Dex é federador (sem contas próprias) e Authelia é voltado a proxy/SSO doméstico. | Não resolvem "conta Eco com dispositivos" sozinhos. |
| **SaaS (Auth0, Clerk, Cognito, Entra)** | proprietário | Zero operação | **Rejeitado pelo requisito de nenhuma dependência estrutural de fornecedor** e por custo/dados; só aceitável como *federação opcional* (login com Google/Apple), nunca como autoridade. |

Experiência da comunidade (limitada: a busca nesta sessão devolveu apenas comparativos de blogs de VPS [B], <https://www.ssdnodes.com/learn/keycloak-vs-authentik-vs-zitadel>, <https://computingforgeeks.com/keycloak-vs-authentik-vs-zitadel-vs-authelia/>, <https://contabo.com/blog/authentik-vs-keycloak-authelia/>, e nenhum relato de primeira mão). Temas recorrentes que **não** verifiquei em issues: consumo de memória do Keycloak/Zitadel em VPS de 1–2 GB; upgrade de major do Keycloak quebrando temas/configuração; Hydra exigir construir a UI; Authentik com curva de fluxos. Antes de decidir, o proprietário/agente deve ler issues e discussions dos repositórios (labels `upgrade`, `memory`) — lacuna declarada.

### 1.4 Portabilidade (o critério decisivo)

O Eco não deve ter dependência estrutural de fornecedor. O que isso exige, independente do IdP escolhido:

1. **O contrato de fio é nosso**: access token JWT `at+jwt`, ES256, `aud` por Product (`eco-sync`), `sid`, claims mínimos, JWKS público. O `eco-sync` valida isso; nada de SDK do IdP no resolvedor.
2. **ID de conta estável e opaco, não e-mail** (`docs/product-plans/hub/05`), gerado pelo Eco e mapeado para o IdP; trocar de IdP é migrar credenciais, não identidades.
3. **Export/Import de contas** (hash de senha em formato portável ou re-enrolamento de passkeys) como requisito de aceite.
4. Refresh/sessões por dispositivo modelados como entidade Eco (`DeviceSession`), não como detalhe do produto de IdP.

## 2. Comparação e recomendação (para DEC-0074; não é a decisão)

**Recomendação (proposta): começar com identidade como biblioteca fina dentro de um serviço Eco próprio (OpenIddict sobre ASP.NET Core, mesmo Postgres), emitindo o contrato de token provado no lab; manter o IdP atrás de uma fronteira de contrato para poder trocar por Keycloak se a superfície de conta (recuperação, passkeys, MFA, admin) crescer além do que vale manter.**

Racional:
- Mínimo de processos e RAM numa VPS pequena (nenhum JVM, nenhum segundo serviço); coerente com C# como padrão (NN-005) e NN-020 (não aumentar complexidade total).
- Sem dependência estrutural: o contrato é o token padrão, validável por qualquer RS; a biblioteca é substituível.
- O lab mostra que o *lado do recurso* (a parte que o Eco sempre possui) é pequeno (~120 linhas) e independente do emissor. Ou seja, a escolha fica reversível.
- Custo reconhecido: o Eco assume responsabilidade de segurança de conta (recuperação, abuso, rate limit, passkeys, e-mail). Isso **não é pequeno** e o lab não o prova.

Alternativas rejeitadas (por ora):
- **Keycloak já**: forte e completo, mas pesa em VPS pequena e traz upgrade/ops de um sistema Java inteiro antes de haver usuários. É o *plano B natural* se o escopo de conta crescer; a fronteira de contrato torna a troca possível.
- **Hydra/Kratos**: leve, mas é "montar IdP" em dois serviços mais UI; ganho pequeno sobre a biblioteca.
- **Authentik**: orientado a SSO de apps de terceiros, desproporcional.
- **Zitadel**: AGPL-3.0 e peso de Postgres; risco de licença para um ecossistema que quer liberdade de licenciar.
- **SaaS (Auth0 etc.)**: viola portabilidade e traz custo/dados externos; só como federação opcional.

Banco e hospedagem (contexto, sem decidir): o requisito de identidade só pede um armazém transacional para contas, sessões, refresh (hash) e revogações; Postgres e SQLite-WAL servem em tamanhos diferentes. O lab não restringe nenhum dos dois.

### O mínimo que o proprietário precisa decidir

1. **Construir ou adotar**: aceitar que o Eco opere a própria conta (biblioteca) ou preferir um IdP pronto (Keycloak) pagando RAM/ops.
2. **Métodos de login do dia 1**: e-mail+código, senha, passkey, e/ou federação (Google/Apple). Define o escopo de segurança de conta.
3. **Janela de revogação aceitável**: ≤ 30 s com feed (proposto) vs. imediata com introspecção (custo de disponibilidade).
4. (Adiado até haver implantação) banco de produção e hospedagem — itens já listados em DEC-0074.

Pontos que exigem ADR antes de código de produção (NN-011): mudar o contrato do `IPrincipalResolver` de "sem cache" para "TTL/feed"; o claim `spaces` como dica de cache vs. consulta de grant no domínio dono; modelo `DeviceSession`; política de rotação de chaves e sobreposição ≥ TTL de access.

## 3. O que o lab prova e o que não prova

Ver [`README.md`](README.md). Em resumo: prova que o lado do recurso (aud, expiração, alg pinning, adulteração, rotação de chave, revogação por dispositivo com janela limitada) e o fluxo code+PKCE+refresh rotativo funcionam com BCL pura e são independentes de fornecedor; **não** prova login humano, passkeys, device grant, DPoP, desempenho, operação real nem validação no aparelho.
