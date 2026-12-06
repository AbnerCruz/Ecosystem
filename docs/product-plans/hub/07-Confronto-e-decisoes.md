# 07 — Confronto crítico, decisões pendentes propostas e alternativas rejeitadas

Regra: contradições com documentos normativos são **apontadas, não resolvidas**; o que exige o proprietário vira "decisão pendente proposta" (DP). Nenhuma DP foi registrada em `decisions.json` por esta redação (arquivos fora da pasta são proibidos); a integração deve registrá-las pelo processo existente (AGENTS.md §3; DEC-0007). **Um agente nunca responde decisão por ele.**

## 1. Contradições observadas

| ID | Contradição | Lado A | Lado B | Tratamento |
|---|---|---|---|---|
| C1 | UX do Hub | `HubScreen.cs:24-33` (Passado/Agora/Próximo) e gate P3-8 (`ROADMAP.md:183`) | 12-Hub, proposals/05, ADD-0038: sem CI/PR/decisões | DP-01/DP-02 |
| C2 | Papel do Hub | `ecosystem.json:79`, MANIFEST §5.3: "Control Plane e Host geral… visualizar CI, agentes, tarefas, decisões, timeline" | 12-Hub: "aplicativo de acesso… não o backend" | **DP-01** |
| C3 | Conta | inexistente; Hub "não guarda dados do usuário" | 12-Hub exige conta Eco, SSO, dispositivos | DP-04 (arquitetura) |
| C4 | Plataforma | só Android (DEC-0022-A, ADR-0013) | 12-Hub: Android + desktop | DP-07 |
| C5 | Catálogo | derivado do GitHub, sem assinatura, todo `product` do registro | 17-Contratos: catálogo assinado; seleção Eco = 4 produtos | DP-04, DP-05 |
| C6 | Instalação | só Lunet, chave pública de dev, sem retomada, 128 MiB | HUB-03 / 12-Hub | DP-06; requisitos HUB-R12..R15 |
| C7 | Contratos | só Capability+Grant Android | 17-Contratos: 10 responsabilidades | requisitos de Fase T |
| C8 | Autoridade de decisão de confiança | confiança de instalação lida de `decisions.json` (DEC-0032) | segurança de usuário final precisa de catálogo assinado | DP-04 |
| C9 | Estado próprio | Hub "consome fontes, não inventa estado" (NN-001/NN-021) | Eco introduz conta/sync/entitlements | declarar autoridades ([01](01-Identidade-fronteiras-e-visao.md) §6) |
| C10 | Tags | `DistributionReader.cs:42` deriva `product.Id + "-v"` (para `urbe`, `urbe-v`) | workflow Urbe C# declara `urbe-csharp-v` (`.github/workflows/urbe-csharp-mobile-release.yml:84,90`, distribuição automática); 18 proíbe renomear tags | H1, REV-024, DP-05; FATO estático, não teste do leitor |
| C11 | ADR-0013 | Aceito: "Hub read-only (Fase 3)", leitura do GitHub, Past/Now/Next | ADD-0038: Hub de acesso com conta | **DP-02** |
| C12 | HUB-11..15 | citados num único parágrafo de 12-Hub (6 aceites para 5 IDs) | protocolo §10.4 exige requisito individual | [08](08-Requisitos-testes-e-evidencias.md) individualiza (candidata) |
| C13 | Doc desatualizada | `apps/hub/docs/instalar-e-abrir.md` diz "DEC-0032 está pendente" | `decisions.json`: DEC-0032 `decided` | corrigir documento de produto na fatia de código; **[lacuna]** |

## 2. Decisões pendentes propostas (para o portal; sem resposta presumida)

**DP-01 — Conflito `ecosystem.json`/MANIFEST §5.3 × 12-Hub.** Objeto: a descrição e o papel do componente `hub` (Control Plane, Host geral, Registry, Launcher, visualização de CI/timeline) frente ao Hub do Eco de usuário (ADD-0038 prevalece "quanto a nomes, finalidade futura" sobre MANIFEST §5/§47, mas o texto do manifesto e do registro não foi reconciliado).
Alternativas: **A)** o `hub` passa a ser só o Hub do Eco; capacidades de Control Plane (timeline, CI) permanecem no portal (`site/`, projeção, ADD-0001) e no GitHub; descrição de `ecosystem.json` e MANIFEST §5.3 revisados por processo de governança (review do proprietário no head, ADD-0034). **B)** dividir em dois componentes: `hub` (usuário) e uma superfície administrativa/Control Plane separada ("superfície separada" 12-Hub) que herda o código do painel. **C)** manter o Hub como está e criar outro app de acesso — **desaconselhada** (duplica identidade; NN-001). Recomendação deste dossiê (PROPOSTA, não decisão): **B**, reaproveitando o painel como ferramenta do proprietário e removendo-o da UX do Hub do Eco; **A** como fallback barato. Efeitos: ecosystem.json/MANIFEST (alteração de governança, não integrada por agente), enforcement-matrix, README do Hub, current.profile.json.

**DP-02 — Destino do ADR-0013 e do código Timeline/RoadmapReader/HubScreen.** Objeto: ADR-0013 (Aceito, DEC-0022-A) e Fase 3 do ROADMAP. Alternativas: **A)** novo ADR que *supersede* o escopo de ADR-0013 (Hub de acesso do Eco; leitura GitHub vira fallback) e marca Fase 3 como histórica; **B)** ADR-0013 permanece válido só para a superfície administrativa (liga a DP-01-B); **C)** manter inalterado, o que deixa duas decisões ativas com escopo conflitante — desaconselhada (NN-001, NN-011). Recomendação: B se DP-01=B; A se DP-01=A. Também exige ADR novo para conta/identidade, catálogo assinado e sync (ver [09](09-Roadmap-mandato-e-gates.md)).

**DP-03 — Fronteira Hub do Eco × Lunet Hub.** Objeto: se o Lunet Hub é binário separado e quem possui conta, entitlements, instalação de jogos/assets e pagamento. Regra de fronteira candidata: Hub do Eco só lista/abre produtos; nunca decide ou duplica entitlement, loja ou launcher de jogos. Dossiês locais descrevem `Entitlement` no domínio Lunet; proposta E-06 também diz que Lunet possui catálogo/licença, mas o dossiê Lunet tem referências contraditórias a uma futura "Plataforma Eco/loja" (REV-003/004). Autoridade de entitlement/comércio segue a pergunta compartilhada [ECO-DP-07 em 17-Contratos](../../eco/17-Contratos.md#pendências-técnicas-sem-duplicar-decisões), referenciada pelo Hub e Lunet; não a replicar como decisão transversal separada. O catálogo de versões/artefatos para instalar produto é distinto de catálogo comercial e não concede direito de uso. Portanto **não** declarar a autoridade comercial como já resolvida: contrato Eco↔Lunet e serviço de comércio permanecem decisões pendentes. Alternativa de Hub listar jogos do Lunet como atalhos é desaconselhada por duplicação de superfície, não adotada.

**Referências transversais:** perguntas que afetam mais de um dossiê devem apontar para uma única entrada `ECO-DP-*` em [17-Contratos](../../eco/17-Contratos.md); os IDs de decisões deste arquivo ficam para decisões locais do Hub ou registram a referência, sem duplicar texto/alternativas. Até integração do registro transversal, o cross-link indica proposta pendente, não decisão tomada.

**DP-04 — Autoridade do catálogo.** Objeto: catálogo assinado do Serviço Eco (primário) com GitHub Releases como fallback independente (H4), ou GitHub como única fonte até haver Serviço Eco. Quem assina e onde fica a chave: classe `extreme`.

**DP-05 — Seleção e identidade de produtos no catálogo.** Distinguir identidade pública e ID distribuído (Numa→`urbe`) de caminhos históricos/de estudo (incluindo `numa-dinamico`); o segundo não implica um produto instalável separado. Lunet=`lunet2d`, cliente Mai=`institution`, Fantasy=`tabletop-rpg`; pacote Android observado do cliente Urbe C# = `app.urbe.csharp` (`apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj:55`). O reader deriva prefixo `urbe-v` mas workflow emite `urbe-csharp-v` (H1/REV-024; não executado); definir mapeamento de catálogo sem renomear tags, pacote, path ou assinatura (18). Confirmar se `ecosystem-ai`, `math-authoring`, `atlas-forge` aparecem; ficam fora até seleção explícita.

**DP-06 — Assinatura de produção, rotação e canal estável.** Objeto: chaves privadas e política de pin; decisão do proprietário (classe `extreme`, ADD-0035); estágio é dele (ADD-0034).

**DP-07 — Desktop e transporte; fiscalização de autonomia.** Objeto: tecnologia/plataforma desktop do Hub e transporte equivalente ao Binder (ADR-0027 não se estende); novo check de dependência de runtime (NN-003/NN-023) — altera gate de governança.

**DP-08 — Identidade técnica do Hub.** Objeto: manter `hub`/`applicationId`/assinante atuais (continuidade de atualização) versus novo pacote; nome público "Hub" do Eco. ADD-0038: não renomear IDs por marca.

**DP-09 — Autoridade e continuidade de Mensagens Eco.** Objeto: definir por contrato o único dono de conversas, histórico/revisões, participantes, descoberta, transporte, entrega/sync/falha e referências de continuação entre produtos. A direção aprovada (#1095 comentário 7445443416) exige Mensagens nativas em Numa/Lunet, acesso sem abrir Mai ou exigir organização, separação entre comunicação, inferência/execução, organização (Mai) e domínio de cada produto; grants e contexto são autorizados por domínio, com identidade Eco/audience por cliente. Este dossiê não decide um backend, runtime, banco, owner, protocolo nem nova caixa de entrada do Hub. **Regra para o Hub até a decisão:** não é autoridade nem proxy; não exige Hub/Mai, não duplica histórico, só poderá descobrir/encaminhar referência após contrato e pesquisa de UX. O produto destino autentica e revalida grants; indisponibilidade não bloqueia uso standalone. Próximo responsável: coordenação #1095 consolidar a pendência no registro transversal e o proprietário decidir pelo processo canônico.

## 3. Alternativas rejeitadas (com razões)
| Alternativa | Razão da rejeição (PROPOSTA) |
|---|---|
| Hub com backend embutido ("Hub é o servidor") | 12-Hub/06: Hub não é backend; NN-003/023; ponto único de falha (MANIFEST §5.3) |
| Produtos dependerem do Hub para login/sync | NN-003; produtos falam com Serviço Eco por contrato |
| Reaproveitar Past/Now/Next como "atividade" do usuário | contradiz 12-Hub/ADD-0038 (CI/PR/decisões fora da UX) |
| Hub lista e instala jogos/assets do Lunet | duplica Lunet Hub; mistura entitlements (DP-03) |
| Criar SDK/runtime compartilhado agora para o núcleo do Hub | NN-020/022: sem segundo consumidor real |
| Estender IPC Binder a desktop por analogia | ADR-0027 expressamente não se estende |
| Instalar via root/Device Owner/QUERY_ALL_PACKAGES | NN-016; docs do Hub vedam |
| Chave de assinatura privada guardada pelo agente | MANIFEST §30.2; classe `extreme` |
| Hub único e universal que roda os produtos dentro (monólito) | NN-002 |
| Atualização forçada/silenciosa | HUB-03/12-Hub: consentimento e canal reais |
| Mostrar "estado simulado" quando o catálogo cai | HUB-02: nenhum estado simulado |

## 4. Hipóteses a testar (cada uma com contraprova)
- **H1** O código deriva prefixo `urbe-v` enquanto o workflow declara `urbe-csharp-v`; por código, essas strings não coincidem. Teste A: fixture do release `urbe-csharp-v…` no reader/profile real; confirmar qual pipeline é instalado/listado antes de decidir correção. Contraprova: mostrar release corretamente apesar da diferença de prefixo. **[não executado]**.
- **H2** Um canal GitHub sem token é gargalo (60 req/h). Teste: contar chamadas por atualização e simular 403 (nível A/B).
- **H3** `Hub.Core` (downloader/política/verificação) é reaproveitável em desktop se desacoplado de GitHub e de Android. Teste: grep de dependências + protótipo isolado (G1).
- **H4** Catálogo assinado do Serviço Eco + fallback GitHub independente atende NN-023 e HUB-03. Teste: matriz de falhas (E-09, E-10 de proposals/10).
- **H5** "Serviço Eco ≠ app Hub": produtos usam o Serviço Eco sem o Hub (E-01, E-09).
- **H6** (INFERÊNCIA) A lista de produtos do Hub atual vaza componentes fora da seleção Eco. Teste: `ReadProducts` sobre o `ecosystem.json` real (EcosystemReaderTests já carrega o arquivo real, inv.).
