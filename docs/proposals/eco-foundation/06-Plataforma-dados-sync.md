# 06 — Plataforma: identidade, dados, sincronização e colaboração

Arquitetura lógica candidata, não topologia aprovada: clientes independentes → API/gateway autenticado → identidade e serviços transversais → backends de domínio → dados autoritativos. Qnax hospeda inicialmente quando capacidade e segurança comprovadas. Hub é cliente igual aos demais; não proxy obrigatório.

### Identidade e autorização (ECO-ID)
Conta possui ID estável não baseado em email, perfil, dispositivos e sessões. IdP autentica; domínio autoriza cada operação. Clientes nativos públicos: OIDC/OAuth com navegador externo e PKCE; tokens de acesso de vida curta, audience específica, refresh protegido no cofre do SO, revogação e rotação. Sem senha/refresh token passado de app para app. Conta offline usa estado local já autorizado, não concede novas permissões remotas. Convite tem ID, emissor, recurso, destinatário/condição, papel, expiração, status e uso idempotente. Organização da Mai, campanha de Fantasy, projeto Lunet e vault Numa possuem papéis próprios; vínculo de conta não concede acesso cruzado.

### Ownership
| Informação | Autoridade candidata | Representações |
|---|---|---|
| Conta, dispositivo, sessão | identidade Eco | cache local mínimo |
| Vault, documentos e esquema | Numa | arquivo local, réplicas/snapshots |
| Projeto e código | Lunet | pasta, commits/revisões |
| Catálogo e licença de asset/jogo | Lunet publica/possui listing e metadados de criação; titularidade comercial e emissor de entitlement permanecem [ECO-DP-07 em 17](../../eco/17-Contratos.md#pendências-técnicas-sem-duplicar-decisões) | índice de busca, bytes em storage; licença de asset não equivale a entitlement |
| Organização, missão, grants Mai e execução Mai | Mai concede apenas grants dentro da própria autoridade; grant externo sobre recurso de outro Product é emitido pelo domínio dono conforme [17 §Grant](../../eco/17-Contratos.md#resourceref-direitos-e-grants) | eventos, relatórios; Mai pode solicitar/orquestrar grants externos, não concedê-los em nome do outro domínio |
| Campanha, regras, personagem, sessão | Fantasy | projeções de jogador/mestre |
| Bytes e metadados de transferência | storage/serviço autorizado | cache local |
| Capabilities e releases | provider/registro assinado | catálogo derivado |

Um SGBD pode hospedar bancos separados; credenciais e grants distintos por domínio, backups e migrações identificáveis. Não conceder SQL remoto direto a apps. Nenhum banco universal de todos os objetos. Arquivos grandes podem permanecer em storage, com hash e metadados; não duplicar autoridade. Não sincronizar tokens, caminhos absolutos, caches, dados privados de outro usuário, nem SQLite ativo por cópia de arquivo.

### Contrato de sincronização candidato (ECO-SYNC)
Recurso: namespace/ID opaco, dono, tipo/schema, revisão, origem, classificação e ACL. Mutação: ID de operação idempotente, identidade de dispositivo, recurso, base revision/causal context, payload, origem, horário informativo. Recepção valida identidade, concessão atual, schema e invariantes; retorna aceito/rejeitado/conflito com revisão. Cursor por escopo com delta, snapshot consistente quando expirado, tombstones até política segura de retenção, retry com backoff, checksum e transferências retomáveis. Relógio do cliente não arbitra sozinho. Conflito preserva ambas as versões e exige merge específico quando necessário. Exclusão, rename, move, case/Unicode e links simbólicos são cenários explícitos. Cache e rascunho distintos de estado comprometido. Ack só depois de persistência.

| Dados | Consistência candidata |
|---|---|
| Markdown e código | revisão/merge de texto, preservar conflito e sintaxe; CRDT somente com prova |
| Assets binários | conteúdo imutável por hash, revisão e conflitos de nome |
| Preferências | por usuário/dispositivo conforme semântica |
| Registros Numa | operações tipadas, transações, validação; CRDT onde seguro |
| Mai grants/orçamento/jobs | autoridade de servidor, lease e idempotência |
| Fantasy sessões | autoridade de regras, sequência de eventos, ações autorizadas e replays |
| Histórico/publicação | snapshot explícito, não reescrever passado |

Offline permite trabalho local; operações que exigem autoridade remota ficam pendentes e são revalidadas ao conectar. Revogação impede operações futuras; dados já baixados não podem ser magicamente apagados de dispositivo desconectado. Compartilhamento precisa separar exportação independente e acesso revogável. Sincronização não é backup: manter recuperação independente, testar perda de dispositivo, falha de rede, rollback e exclusão.

### Integração
SDK candidato: autenticação, descoberta, transporte, transferência, eventos e status; não incorporar domínio de outros produtos. Contratos versionados e independentes de linguagem, compatibilidade N/N-1 conforme prova. A extração para plataforma exige consumidores reais e ADR/NN-022; estudar se serviços fundamentais explícitos constituem extensão normativa e registrar decisão antes de implementação. 
