# 18 — Transição, pesquisa complementar e provas futuras

O pedido atual é documentação na main, código depois. Direção funcional e método são normativos após integração; arquitetura técnica permanece candidata. Provas e auditorias não executadas ficam explícitas. Não instalar nada na Qnax.

| Marco | Resultado |
|---|---|
| T0 | Direção, dossiê e protocolo integrados |
| T1 | Auditoria integral atualizada: código, dados, UX, CI, contratos, Qnax e concorrência |
| T2 | Provas isoladas autorizadas: SSO nativo, sync, isolamento, storage/restore, distribuição, worker e capacidade |
| T3 | Confronto, decisão técnica/ADR, schemas, requisitos rastreados, SLO medido e G2 |
| T4 | Após autorização de código, fatia Hub/identidade e integração real |
| T5 | Integrações Numa, Lunet e Mai, preservando autonomia |
| T6 | Fantasy legítimo e prova de novo produto/fluxos emergentes |
| T7 | Releases, migração, restore, segurança e operação verificados |

Sem prazo artificial. Ordem por dependência; não interromper PRs concorrentes. Não renomear repo, package IDs, paths, tags, assinatura ou dados por efeito de marca. Eco/Ecosystem, Numa/urbe+numa-dinamico, Lunet/lunet2d, Mai/institution, Fantasy/tabletop-rpg, Hub/hub são mapeamentos de identidade pública para estado técnico histórico; demais componentes preservados fora da seleção até decisão. Inventariar consumidores/CI/links/dados, backup/export, rollback e compatibilidade antes de migração.

## Pesquisa complementar verificada (05/12/2026)
- [RFC8252](https://www.rfc-editor.org/rfc/rfc8252.html) e [RFC9700](https://www.rfc-editor.org/rfc/rfc9700.html): navegador externo e PKCE, proteção de fluxo nativo; [Keycloak 26.8](https://www.keycloak.org/docs/26.8.0/server_admin/): clientes, realms e administração. Testar IdP maduro versus alternativa, não reinventar criptografia.
- [Ink & Switch local-first](https://www.inkandswitch.com/essay/local-first/), [Automerge Concepts](https://automerge.org/docs/reference/concepts/): separar transporte/storage e CRDT; comparar revisão/merge por tipo. [Nextcloud conflitos](https://docs.nextcloud.com/server/stable/user_manual/en/desktop/conflicts.html), [Syncthing syncing](https://github.com/syncthing/docs/blob/main/users/syncing.rst), [folder_sendrecv.go](https://github.com/syncthing/syncthing/blob/main/lib/model/folder_sendrecv.go): preservar divergências, testar rename/delete/case. Issues [#10590](https://github.com/syncthing/syncthing/issues/10590), [#10414](https://github.com/syncthing/syncthing/issues/10414), [#9890](https://github.com/syncthing/syncthing/issues/9890) relatam ressurreição/conflitos/rename; não assumir causa ou prevalência.
- [MCP segurança](https://github.com/modelcontextprotocol/modelcontextprotocol/blob/main/docs/specification/2026-07-28/basic/authorization/security-considerations.mdx): audience, token passthrough proibido, confused deputy. Não confundir descoberta com autoridade.
- [PostgreSQL 16 RLS](https://www.postgresql.org/docs/16/ddl-rowsecurity.html): defesa adicional por linha, testar role de app e restore; não substitui autorização.
- [Android PackageInstaller](https://developer.android.com/reference/android/content/pm/PackageInstaller.SessionParams) e [update ownership](https://source.android.com/docs/setup/create/app-ownership): consentimento e falhas reais.
- Referências Toolbox/Unity/Foundry nos documentos de produto: versão, curadoria, direitos e regras extensíveis. Leitura de documentação e trechos públicos, não auditoria integral de repositórios nem benchmark. Investigar comunidades/UX e código fixado antes de implementar.

## Cobertura e provas
Identidade/método: 01/02, protocolo e decisão. Hub: [dossiê de fundação](../product-plans/hub/00-Indice.md), 05/12. Plataforma: 06/17, E-01–07/09/11. Composição: 07/17, E-08/13–18/20. Infra: 09 e E-12, inventário Qnax, threat model, SLO/restore. Numa: [integração Eco](13-Numa.md), [dossiê 00–10](../product-plans/numa-dinamico/dossie/00-Indice.md), [reconciliação Eco](../product-plans/numa-dinamico/dossie/11-Reconciliacao-Eco.md) e [requisitos, gates e estado Eco](../product-plans/numa-dinamico/dossie/12-Requisitos-gates-e-estado-Eco.md), NUM-E01–07. Lunet: [dossiê de fundação](../product-plans/lunet2d/00-Indice.md), 14, LUN-E01–08. Mai: [dossiê de fundação](../product-plans/institution/README.md), 15, MAI-E01–08. Fantasy: [dossiê de fundação](../product-plans/tabletop-rpg/00-Indice.md), 16, FAN-E01–08. UX: E-19, protótipos e avaliação. Auditoria/pesquisa: 03/04 e complemento. A revisão documental independente está registrada em [#1101](https://github.com/AbnerCruz/Ecosystem/issues/1101); ela não equivale a prova de runtime, SSH, auditoria integral ou validação em aparelho. Nenhuma dessas provas técnicas/aparelho foi executada nesta entrega.

Decisões técnicas abertas: IdP, sync por tipo, SGBD/storage, execução remota, empacotamento/UI final, assinatura, quotas/SLO, regras programáveis, termos/licenças e comercialização. Resolver com evidência, não pedir ao proprietário cada detalhe delegado. Não tratar como bloqueio para integrar documentação; são condições da futura produção.
