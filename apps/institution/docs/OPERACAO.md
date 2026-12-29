# Operação

## Arquivos

| Caminho | Conteúdo |
|---|---|
| `/var/lib/institution/institution.db` | Estado (SQLite WAL) |
| `/var/lib/institution/secrets.json` | Segredos (0600). Fica **fora** dos backups; guarde as chaves em outro lugar. |
| `/var/lib/institution/workspaces/`, `artifacts/` | Arquivos de agentes e artefatos por sha256 |
| `/var/lib/institution/backups/` | Exportações |

## Backup e restauração

```bash
sudo -u institution institution backup --data /var/lib/institution [--passphrase-file f]
institution restore arquivo.tar.gz --data /pasta/vazia [--passphrase-file f]
```

O backup é feito também pelo app, em Gestão → Backup, com senha opcional (AES-GCM, PBKDF2). A restauração só aceita uma pasta vazia e inicia com o despacho pausado. Os hashes do manifesto são verificados.

A restauração prepara e migra os dados em uma pasta temporária ao lado do destino. Só depois da validação do banco e da pausa do despacho ela move a pasta para o caminho final. Se o SQLite rejeitar o banco ou a migração falhar, o caminho continua ausente ou a pasta permanece vazia, conforme o estado inicial. Repita a operação no mesmo destino com um backup válido, sem apagar nada. Uma pasta ocupada é recusada.

O CI executa `tests/p61-operational.py` contra o binário Linux self-contained real. A prova sobe uma
instância limpa somente em loopback, cria uma identidade, produz backup online, recusa arquivo
corrompido e destino ocupado, restaura em outra raiz e confirma identidade preservada e worker
pausado. Isso prova o ciclo descartável do binário; não prova `systemd`, TLS, Qnax, backup fora do
host nem rollback de uma migração em produção.

## Atualização e rollback

Rodar `install.sh` com o pacote novo faz um backup e guarda a versão anterior em `/opt/institution/previous`. Se a build nova puder ter migrado o banco, reverta **binário e dados juntos**. Defina `BACKUP_PRE_ATUALIZACAO` com o caminho do backup completo anterior à atualização.

```bash
sudo ./rollback.sh \
  --restore "$BACKUP_PRE_ATUALIZACAO" \
  --health-url http://127.0.0.1:8740/ready
```

Para backup cifrado, acrescente `--passphrase-file /caminho/arquivo`.

O binário anterior valida e restaura o arquivo numa pasta temporária antes de parar o serviço. Só depois o script troca binário e dados, inicia a versão anterior e exige `systemd` ativo mais o endpoint de saúde. Se a saúde falhar, a compensação exige parar o candidato e repor cada diretório antes de iniciar o original. Se a parada ou alguma movimentação falhar, o script interrompe a compensação, indica os caminhos das cópias e exige conferência manual antes de reiniciar. Com os arquivos repostos, ele distingue falha de início do serviço e ausência de confirmação de estado ativo. A restauração rejeitada fica disponível para diagnóstico. O backup não contém `secrets.json`; segredos precisam continuar guardados e ser reconfigurados separadamente.

`--binary-only` é uma exceção explícita para uma atualização que comprovadamente não mudou o esquema. Sem `--restore` ou essa confirmação o rollback falha fechado. Os diretórios `failed.*` não são apagados automaticamente.

A prova Linux `tests/p61-operational.py` também executa `tests/test-rollback.sh`. A prova shell verifica a troca e a compensação com dados descartáveis e substitutos locais para o executável anterior e os serviços do host.

### Migração de esquema (R40)

- **Para voltar à versão anterior**, use o backup completo pré-atualização e o binário correspondente. Siga “Atualização e rollback”.
- **Para recuperar apenas o banco**, procure a cópia SQLite em `backups/pre-migration/`. Ela não inclui workspaces nem artefatos.

Ao abrir um `institution.db` com esquema anterior, a Instituição executa estes passos antes de iniciar o serviço.

1. Cria uma cópia consistente com `VACUUM INTO` em arquivo temporário.
2. Sincroniza o arquivo com o disco, confere a versão e executa `PRAGMA quick_check`. Só então move a cópia para o nome definitivo, `institution-pre-v{from}-to-v{to}.db`. Se essa etapa falhar, a migração não começa.
3. Aplica cada versão N → N+1 em uma transação própria.

**Retomada após falha.** O banco permanece na última versão confirmada. Na reabertura, a Instituição preserva a primeira cópia. Se o nome já existir, a nova cópia recebe o sufixo `.retry-{id}.db`. Arquivos `.tmp` não são pontos de restauração.

**Onde está a cópia?** Consulte `schema_upgrade_log.backup_path` para o passo concluído. A restauração move a pasta temporária. Nesse caso, procure o nome do arquivo registrado em `backups/pre-migration/` na raiz restaurada.

**Esquema 3.** A Instituição recusa bancos e backups com esquema mais novo que o suportado. A versão 2 não lê o histórico das orientações de missão introduzido no esquema 3. Para manter essas revisões, use uma versão compatível. Antes de restaurar, preserve separadamente os dados posteriores ao backup.

## Smoke test com provedor real (A07/A12). Pendente: precisa de uma chave sua

1. Em Recursos, adicione um provedor com a sua chave e use "Testar conexão". Esse teste lista os modelos e não tem custo.
2. Crie uma conta `instance`/`tokens`/`50000`.
3. Crie um agente com o modelo escolhido e a concessão `knowledge.*` em `instance`. Converse: "registre na memória que o teste passou". A resposta deve aparecer no chat, e o registro de execução deve mostrar as chamadas de ferramenta e o uso de tokens.
4. A12: dê ao agente a concessão `web.*` e peça "busque https://example.com e resuma".

## Benchmark

`institution bench --data /tmp/b` usa um conjunto sintético de 100 organizações, 500 agentes, 1000 missões e 10 mil mensagens. O resultado de referência está em `bench-2026-12-03.json` (x64, 4 núcleos, ~85 MiB de RSS de pico, p95 abaixo de 9 ms em todas as leituras).

## Executor

`exec.run` e as ferramentas de script exigem `bubblewrap`. Rode `apt install bubblewrap`. O estado do executor aparece em Gestão → Servidor.
