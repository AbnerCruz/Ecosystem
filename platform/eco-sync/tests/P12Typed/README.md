# P12 · tabela tipada entre duas réplicas

Em `platform/eco-sync`, com Bash, Git, tar, .NET 10 e o commit de base disponível localmente, execute

```sh
bash tests/P12Typed/run.sh
```

O ensaio optativo extrai o projeto completo Urbe.Core de Numa Dinâmico em `5cf4f51621c690c48d700935400fd2dca162d210` para uma pasta temporária. Acrescenta somente quatro fontes de Sync de `c892fe99213f6a25e9cab7dd583b4301e64e0bcc` e confere cada blob contra `sources.txt`. Se faltarem objetos Git locais, usa os arquivos pelo nome em `P12_SOURCE_DIR` quando definido ou baixa via GitHub CLI com acesso de leitura. O projeto normal não depende desses arquivos. Evite compilar simultaneamente a mesma pasta de testes. Ao trocar de configuração, permita a restauração normal do .NET.

O teste chama Commit, Sync e Open do SyncedTypedDataStore. Usa arquivos separados para A e B, HttpSyncAuthority, servidor Kestrel em loopback, histórico e grants SQLite e tokens de duas contas sintéticas assinados com chave efêmera. Exercita edição numérica com o servidor encerrado, reabertura da fila em disco, revogação e nova concessão com o mesmo token. O teste compara o estado canônico incluindo revisões, excluindo apenas o contador local de log. Uma segunda retirada com a fila vazia testa exclusivamente a leitura.

O escopo é o consumidor de dados tipados em laboratório. Não exercita interface instalada, transporte Android, login no provedor, logout remoto, conflitos simultâneos ou migração de um cofre real. A composição temporária não instala o adaptador no produto.
