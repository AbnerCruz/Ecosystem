# P61 — operação verificável dos serviços Eco (estado e procedimento)

> Estado deste documento: runbook de laboratório/implantação futura. Não autoriza nem afirma uma mudança em produção.
> Base observada: `447fb25a` (21/12/2026). Autoridade de tarefa: #1113 P61; decisões DEC-0074 e ADR-0053.

## Estado que o repositório consegue provar

| Serviço | Implementação presente | Sonda verificável | Limite atual |
|---|---|---|---|
| Conta Abi | O cliente OIDC/PKCE valida discovery, issuer e endpoints; o IdP não é implantado por este repositório | discovery público do issuer é uma verificação externa separada | sem IaC/runbook canônico do IdP aqui; não inferir saúde interna, e-mail ou backup pelo discovery |
| Eco Sync | Kestrel + SQLite WAL, histórico e autorização separados, backup/restauração offline verificados em testes | `/health/live` e `/health/ready` | entrada executável continua exclusivamente de desenvolvimento/loopback; DEC-0074 impede escolher e implantar isoladamente IdP, banco e hospedagem |
| Mai (`apps/institution`) | servidor Linux, worker durável, backup/restore e unidade systemd | `/health` (processo) e `/ready` (instância pronta); `instituicao-status` no instalador Linux/VPS | não equivale à Conta Abi nem ao serviço de Mensagens Eco; provedor/modelo e credencial real continuam configuração própria |

O conjunto ainda não satisfaz P61 integral: não existe composição operacional versionada de Conta → Sync → Mai worker,
nem exercício conjunto de migração, backup/restore e rollback num host limpo. As sondas abaixo evitam o falso verde do
Sync quando sua autoridade persistente some, mas não removem esse bloqueio.

## Contrato de supervisão

1. **Liveness** responde apenas “o processo atende HTTP”. Nunca use para encaminhar tráfego.
2. **Readiness** precisa falhar fechado quando dados ou autorização não podem ser lidos. Não recria arquivo ausente.
3. O balanceador/supervisor retira uma instância ao receber `503`; clientes preservam operações locais e repetem somente
   operações idempotentes.
4. Respostas públicas não contêm caminho, SQL, issuer, token, grant, conteúdo ou stack trace. Diagnóstico detalhado fica
   no log privado do serviço, sem segredos.

Exemplo local, depois de iniciar uma composição autorizada:

```bash
curl --fail --silent --show-error http://127.0.0.1:5077/health/live
curl --fail --silent --show-error http://127.0.0.1:5077/health/ready
```

`/health/live` verde com `/health/ready` em `503` significa processo vivo e dependência indisponível; reiniciar em ciclo
não corrige autoridade ausente. Pare o encaminhamento, preserve os arquivos e investigue offline.

## Migração e atualização

### Eco Sync

1. Recuse binário cujo `SyncStore.SchemaVersion` não suporte o marcador `meta.schema` existente.
2. Antes de trocar binário, pare novas requisições e crie um conjunto offline com
   `VerifiedSyncHost.BackupOffline`; guarde recibo e hash do manifesto separadamente.
3. Verifique o conjunto fora da raiz ativa. Não copie só `history.db`: grants e revogações são outra autoridade e fazem
   parte do conjunto.
4. Inicie o candidato apontando para uma cópia privada. Só encaminhe tráfego após readiness e prova de push/pull
   idempotente com dados sintéticos.
5. Se falhar, mantenha a raiz candidata em quarentena e volte ao binário + raiz anteriores juntos. Não faça downgrade de
   schema in-place.

### Mai

O instalador `apps/institution/deploy/linux/install.sh` para o serviço, executa `institution backup`, conserva o binário
anterior e só então troca `current`. O rollback fica em `deploy/linux/rollback.sh`. Uma atualização futura deve preservar
essa ordem e conferir `/ready`; health verde sozinho não basta.

## Restauração

1. Isole a instância e mantenha clientes sem escrita.
2. Restaure o Sync somente com `VerifiedSyncHost.RestoreOffline` para **nova raiz vazia**, com a autoridade atual ainda
   acessível para carregar revogações e reduzir grants. Nunca sobrescreva a raiz ativa.
3. Confira o conjunto, os espaços sem owner, o marcador de schema e readiness antes de qualquer tráfego.
4. Reabra clientes sem cursor quando um cursor vier de história posterior; eles refazem pull. Reenvio usa a mesma chave
   idempotente.
5. Restaure Mai por sua CLI para diretório vazio conforme `apps/institution/docs/OPERACAO.md`; segredos não pertencem ao
   backup e precisam continuar no cofre/ambiente operacional.
6. Registre RPO/RTO observados e hashes. Teste local/CI não é prova de restauração na VPS.

## Portabilidade e próximo gate

Sync recebe uma raiz privada absoluta e não conhece Qnax; Mai distribui binários Linux x64/arm64 e unidade systemd. Isso
reduz dependência do fornecedor, mas não prova portabilidade operacional. O próximo incremento P61 precisa, sem tocar
produção, montar uma composição descartável em host Linux limpo, com configuração externa e dados sintéticos, e provar:

- Conta/issuer fixo e audience correta;
- Sync deixa de estar ready quando histórico ou autorização somem;
- Mai worker retoma uma execução após reinício sem repetir efeito;
- backup, migração, restore para raiz nova e rollback do conjunto;
- nenhum segredo em artefato, log ou handoff.

Escolher a topologia operacional e ativá-la continua subordinado à aplicação conjunta da DEC-0074. Não contornar essa
decisão publicando o executável de tokens estáticos atrás de TLS: ele continua modo de desenvolvimento.
