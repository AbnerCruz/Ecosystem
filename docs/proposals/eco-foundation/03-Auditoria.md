# 03 — Auditoria inicial da base

Base: [commit a677deb6dfa9eb675dca185b6bc51e1bdc69be46](https://github.com/AbnerCruz/Ecosystem/tree/a677deb6dfa9eb675dca185b6bc51e1bdc69be46). Inspeção estática de documentos, registro e diretórios; não revisão linha a linha nem execução de binários.

| Fonte observada | Fato | Consequência |
|---|---|---|
| [MANIFEST](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/MANIFEST.md), [AGENTS](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/AGENTS.md) | NN-001 autoridade única, NN-002 independência, NN-003/023 Hub não obrigatório, NN-011 decisão explícita, NN-016 concessões, NN-022 extração por evidência | Preservar princípios; reconciliar nova finalidade e serviços remotos |
| [ARCHITECTURE](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/ARCHITECTURE.md) | Product/Host/Capability/Contract e registry; C#; contratos neutros | Evoluir descoberta e operações remotas, não substituir por acoplamento |
| [Registro](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/ecosystem.json) | hub, urbe, lunet2d, institution, tabletop-rpg, atlas-forge, ecosystem-ai, math-authoring e infraestrutura; nomes/status históricos | Novo catálogo de produtos não é deleção nem renomeação automática dos IDs |
| [Hub](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/apps/hub/README.md) | Core/Android, leitura GitHub, download, instalação, lançamento e checksum | Inventariar reuso de installer, cache e registry; nova experiência de usuário |
| [Numa](https://github.com/AbnerCruz/Ecosystem/tree/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/docs/product-plans/numa-dinamico/dossie) | dossiê e mandato preservados; apps/numa-dinamico contém tools na base | Não interferir na reescrita; estabelecer adapter de sync e autorização após entender modelo |
| [Lunet](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/apps/lunet2d/README.md) | Framework/IDE/Studio, autoridade do código, projeto pasta comum, Android | IDE é núcleo de criação; Lunet Hub organiza distribuição e consumo |
| [Mai](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/apps/institution/SPEC.md) | M01–M18: tokens, grants, aprovação por hash, jobs duráveis, sandbox, eventos, orçamento, artefatos, handoff | Reusar contratos demonstrados; identidade Eco e acesso remoto ainda exigem prova |
| [Fantasy](https://github.com/AbnerCruz/Ecosystem/blob/a677deb6dfa9eb675dca185b6bc51e1bdc69be46/apps/tabletop-rpg/SPEC.md) | domínio solo, regras substituíveis, conhecimento e memória separados, multiplayer futuro | Referência e código anterior a avaliar; não presumir multiplayer pronto |
| [Protocolo](../../governance/protocolo-estudo-desenvolvimento.md) | seis etapas, evidência e gates | Consolidar extensão proposta em uma fonte |
| [Definition of Done](../../governance/definition-of-done.md) | CI, handoff, distinção DEVICE | Preservar evidências e integração |

Concorrência observada: [#1093](https://github.com/AbnerCruz/Ecosystem/pull/1093) redesign Instituição, [#1092](https://github.com/AbnerCruz/Ecosystem/pull/1092) deploy, [#1089](https://github.com/AbnerCruz/Ecosystem/pull/1089) Studios, [#521](https://github.com/AbnerCruz/Ecosystem/pull/521) RPG. Nenhum modificado. PR e estado podem evoluir. O Hub atual e painel web são distintos.

### Lacunas obrigatórias para completar G1
Auditar árvore e código dos subsistemas ativos, rotas de leitura/escrita, schema, testes, CI, releases, permissões e distribuição por produto; capturar ambiente real e baseline. Inventariar APIs e providers do host, runtime de agentes e transporte existente; não criar terceiro runtime sem prova. Estudar instalação Qnax real (CPU/RAM/disco, SO, rede, serviços, backups, firewall e usuários) com acesso autorizado e comandos somente leitura. Não há acesso SSH nesta sessão; não inferir configurações de comandos relatados. Confrontar feedback completo do proprietário, comunidades e design atual. Registrar cada fonte indisponível e seu efeito.
