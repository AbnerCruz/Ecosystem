# Custo e limites medidos/declarados (insumo para candidatos a DEC-0074 e DEC-0075)

Este arquivo **não responde** DEC-0074 (provedor de identidade, banco e hospedagem) nem DEC-0075 (alvos Web/iOS e despesa Apple), não recomenda alternativa e não estima preço de nenhum serviço. Reúne o que o lab mediu ou declarou e o que ele **não** cobre, para quem decidir. Fonte do texto das decisões: `docs/governance/decisions.json`.

## O que foi medido ou declarado aqui (loopback, relógio manual, modelo roteirizado)

| Item | Valor | Natureza |
|---|---|---|
| Vida do access token | 5 min (`Idp.AccessTtl`) | parâmetro do lab |
| Folga de relógio na validação | 30 s | parâmetro do lab |
| Janela do feed de revogação | 30 s (`FeedMaxAge`) | parâmetro do lab; provada pelo teste de revogação |
| Pior caso de aceitação após revogar | min(janela do feed, tempo até `exp`+folga) | propriedade do desenho; provada nos dois lados |
| Vida do refresh | 30 dias, rotativo com detecção de reuso | parâmetro do lab (provado no `eco-identity-lab`, não repetido aqui) |
| Tempo total da suíte | ~2 s para 9 testes | só indica que não há custo escondido de laço; não é desempenho |
| Custo/tokens do job | números do roteiro (ex.: 240/120/240 "tokens") | **sem significado**: modelo simulado, preço zero; nenhuma estimativa de gasto real pode sair daqui |
| Orçamento por job | escopo `job:<id>` com limite duro, unidade separada do `usd`/`tokens` | contrato da Mai; aqui só se confirma que o ledger registra consumo |
| Corpo máximo de nota | 1 MiB (padrão do servidor); limite de pull 1..500 | `platform/eco-sync`, não medido de novo |
| Capacidade do servidor | referência local de `platform/eco-sync/README.md` (~300 ops/s sequencial, ~1.000 ops/s com 16 clientes, SQLite WAL, loopback) | medida de outro teste; **não** é capacidade de produção |

## Para DEC-0074 (identidade, banco, hospedagem)

Fatos que a decisão pode usar:

- O contrato de token do `eco-identity-lab` (ES256, `aud=eco-sync`, `sid` por dispositivo, claim `spaces`, feed de revogação) **fecha com o servidor eco-sync e com a Mai** sem alterar nenhum dos dois: a ligação é um adaptador de 20 linhas. Isso não prova que um IdP específico entrega esse contrato; só que o contrato é consumível.
- A revogação por JWT curto é **limitada por janela**, não imediata (acima). O servidor de hoje promete revogação imediata com tokens estáticos; adotar JWT muda essa garantia.
- Autoridade dos grants: o claim `spaces` é transporte de grants; o contrato Eco manda o domínio dono ser a autoridade. Aqui o IdP do lab é a fonte de `spaces`, o que **não** resolve quem é a autoridade em produção.
- A credencial da Mai é um segundo principal (`mai-casa`) com sessão própria e escopo de um espaço; o token vence em 5 min e alguém precisa renová-lo (aqui, um ajudante do lab). Quem renova, onde guarda o refresh da Mai e como roda isso numa hospedagem real **não** está resolvido.

Não cobertos (sem evidência aqui): login humano (senha, passkey, e-mail), recuperação de conta, TLS, rate limit, quotas por espaço/tenant, retenção do log, backup do IdP, JWKS/feed por HTTP entre processos (aqui são chamadas em processo), DPoP/mTLS, device authorization grant, múltiplas instâncias do servidor, desempenho sob carga, qualquer provedor ou hospedagem concreta, **preço** de qualquer deles.

## Para DEC-0075 (Web e iOS, despesa Apple)

Nada neste lab roda em iOS, em navegador ou em macOS: é .NET headless em contêiner Linux. O que ele informa, e só isso:

- O login do lab usa redirecionamento **loopback IP literal** (RFC 8252 7.3), o desenho de app nativo desktop. Para Web e iOS o redirecionamento e o armazenamento de refresh seriam outros mecanismos (por exemplo esquema de app/universal link, cofre do sistema), **não exercitados** aqui.
- O contrato de fio e o perfil de escrita são independentes de plataforma (HTTP + JSON); isso não equivale a ter cliente nem armazenamento de cofre nessas plataformas.
- Nenhuma estimativa de custo de conta Apple, runner macOS ou hospedagem foi feita. Qualquer número seria invenção.

## Limites do lab (leia antes de citar)

- **Modelo roteirizado**: nenhum comportamento de IA real, nenhuma injeção de prompt, nenhum custo real, nenhuma latência real.
- **Sem aparelho (DEVICE)**: nada foi validado em Android/iOS/Web/desktop real; nenhum cofre do SO; nenhum ciclo de vida de app.
- **Relógio falso**: janelas são exatas por construção; no mundo real há deriva de relógio, atrasos de rede e falha do feed (se o feed estiver inacessível, o resolvedor do lab não trata a exceção; o limite duro passa a ser só o `exp`).
- **IdP e usuário simulados**: o "usuário" é um parâmetro; sem autenticação humana, sem persistência, sem concorrência além de um `lock`.
- **Sem TLS, sem deploy**, tudo em `127.0.0.1`; o `LoopbackGuard` só governa a Mai (cliente do servidor), não é um firewall do processo.
- **Isolamento entre tenants** foi exercitado com dois principais e três espaços, não com carga nem ataque dirigido.
- **Durabilidade**: provado reinício do servidor e da Mai entre jobs. Morte de worker no meio do job, lease expirado e fencing não foram repetidos aqui (cobertos pelos testes da própria Mai).
- **Documento editável** é o registro de fio `numa.note`; edição real no editor do Numa (conflito de UI, merge) não foi exercida (cobertura em `tests/eco-sync-numa`).
- Um segundo job no mesmo caminho é recusado (`keyCollision`) em vez de `conflict`, porque o id de registro da Mai é por job; o texto da pessoa fica preservado de qualquer modo. Isso é comportamento observado, não uma decisão.
- Não é revisão independente (§10.5 do protocolo): mesma autoria e mesmo modelo.
