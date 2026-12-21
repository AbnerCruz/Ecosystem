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

A restauração materializa e migra o estado em uma pasta temporária no mesmo volume e só a move para a raiz final depois de todas as verificações. Banco inválido ou migração falha não deixam uma instância parcial ocupando o destino; a cópia anterior permanece intocada e a operação pode ser repetida.

## Atualização e rollback

Rodar `install.sh` com o pacote novo faz um backup e guarda a versão anterior em `/opt/institution/previous`. Para voltar, use `rollback.sh`. Se o banco já tiver sido migrado, restaure o backup pré-atualização.

## Smoke test com provedor real (A07/A12). Pendente: precisa de uma chave sua

1. Em Recursos, adicione um provedor com a sua chave e use "Testar conexão". Esse teste lista os modelos e não tem custo.
2. Crie uma conta `instance`/`tokens`/`50000`.
3. Crie um agente com o modelo escolhido e a concessão `knowledge.*` em `instance`. Converse: "registre na memória que o teste passou". A resposta deve aparecer no chat, e o registro de execução deve mostrar as chamadas de ferramenta e o uso de tokens.
4. A12: dê ao agente a concessão `web.*` e peça "busque https://example.com e resuma".

## Benchmark

`institution bench --data /tmp/b` usa um conjunto sintético de 100 organizações, 500 agentes, 1000 missões e 10 mil mensagens. O resultado de referência está em `bench-2026-12-03.json` (x64, 4 núcleos, ~85 MiB de RSS de pico, p95 abaixo de 9 ms em todas as leituras).

## Executor

`exec.run` e as ferramentas de script exigem `bubblewrap`. Rode `apt install bubblewrap`. O estado do executor aparece em Gestão → Servidor.
