# 09 — Mensagens Eco e composição em Fantasy

**Natureza:** requisito e teste documental de produto, subordinado a MANIFEST, ADD-0038, `docs/eco/17-Contratos.md` e à direção aprovada pelo proprietário em [#1095, comentário 7445443416](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416). Este texto esclarece a fronteira Fantasy; não decide arquitetura transversal, runtime, transporte, serviço ou migração.

## Authority map

| Conceito | Autoridade | Fantasy owns | Fantasy does not own |
|---|---|---|---|
| Identidade da conta / sessão | Identity in 17-Contratos | Campaign membership and role assignment after authentication | Identity provider, global account, universal authorization |
| Conversa e entrega de mensagem | Common Eco Messages authority (direction approved; canonical consolidation tracked by coordinator) | Domain references from a campaign/session; per-recipient projection constraints | Conversation identity/history, delivery state, cross-product continuity store |
| Agent identity / mission / work state | Common agent/Mai/Job contract as consolidated in 17 | Domain agent role, allowed context, authorized typed game capabilities | Global agent principal definition, mission state, job execution/runtime |
| Campaign, rules, turns, dice, effects, resolution | Fantasy domain | Full authority, including revisions, event sequence and secret audience | Any message, model, or external agent becoming game-rule authority |
| Cost and model use in Fantasy | Fantasy policy, provider/accounting contract | Transparent pay-as-you-go use and user-selected optional limits | Mandatory default financial ceiling, implicit free use, provider credentials |
| Resource rights/provenance | Shared ResourceRef/Grant semantics in 17; item-level source metadata remains in Fantasy content domain | Preserve provenance, source revision, stated rights and attribution through adaptation/export | Define a second ResourceRef/Grant contract or assert a legal right not granted by source |

The shared Messages/agent contract is still being consolidated in the central documents. The product requires a single authority and consumes it through discovered, authorized capabilities. Until a usable capability exists, absence is explicit (`unavailable`); the local solo product continues.

## Required behavior

1. A person can open Fantasy with an Eco identity and authorized session without installing/opening Mai or creating an organization. Identity is not permission: membership, audience, capability, grant and cost consent remain separate checks.
2. Conversation context is selected or pre-authorized by policy. The requesting participant, campaign, current ruleset revision and requested operation are explicit. A grant is checked again at execution and revocation takes effect.
3. The Fantasy engine receives only the domain projection allowed for its authorized role. Player agents see the same audience as their seat; a GM agent can receive `GmOnly` only according to Fantasy's provider disclosure and consent policy. An Eco agent or Mai operator never inherits GM authority merely by participating in a conversation.
4. Messages are not game events. A dice result, rules decision, HP update, reveal, campaign mutation or saved artifact is reported only after the Fantasy engine validates and persists it. A failed delivery does not roll back or repeat the game action; an accepted message does not prove that an action succeeded.
5. One cross-product conversation history has one owner and canonical delivery/sync state. Fantasy attaches a stable authorized reference; it does not copy and independently mutate the entire transcript. Conversation handoff between Numa, Lunet and Fantasy retains explicit references and access scope without expanding grants.
6. Solo creation/play and local saves remain available offline and standalone. Loss of Messages, Hub, Mai, account, provider, or remote session does not remove local rule authority or block manual play. Shared multiplayer may require remote authority under the separate open decision DP-FAN-01.
7. Model use reports model/provider and cost or `unknown` when available, with pay-as-you-go policy. No mandatory spending cap is inferred. Optional limits are deliberate user settings; authentication never means unlimited spending authority.
8. Rights metadata accompanies content per item through import, derivation, export and publication. An authorized Lunet project can be used only within the grant and license it declares; adaptation does not transfer ownership or permit public redistribution. Unknown or incompatible rights block public export/publication and produce a useful reason.

## Documentary composition checks

| Scenario | Expected evidence |
|---|---|
| A player asks through Messages for a new encounter in an authorized campaign | Fantasy sees only the granted campaign/rules context; validates its ruleset; persists a real encounter artifact; response links the artifact/revision. No artifact is claimed on failure. |
| A GM asks a shared Eco agent to audit a Lunet-derived rules package | Explicit project/resource grant and allowed capability; preserve source revision and rights metadata; no campaign secret sent beyond the selected projection; model/cost disclosure follows Fantasy policy. |
| Continue an authorized thread from Numa or Lunet in Fantasy | The same conversation authority and history reference are used; the user authorizes Fantasy campaign context separately; revocation blocks future access; no copied divergent transcript or silent account-to-campaign grant. |
| Messages or provider is unavailable during solo session | User continues local rules, dice, campaign and saves manually; explicit availability state; no fabricated agent result or lost local action. |
| Duplicate, delayed or failed message accompanies a remote game action | Message delivery and game resolution remain separate state machines; one `intentId` resolves once; no duplicate roll/effect from message retry. |

These are composition scenarios, not hard-coded routes. They are documentary acceptance criteria; app tests, external-service tests, UX sessions and device validation remain future evidence and are not claimed here.
