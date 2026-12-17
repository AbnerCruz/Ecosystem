# P25/P12 · sessão de Conta Eco no consumidor tipado

Em Linux, com o SDK .NET 10, Java 21, Python 3, Git, tar, curl e a porta 17610 livre, execute nesta pasta

```sh
bash run.sh /caminho/keycloak-26.8.0.tar.gz
```

O script verifica o SHA-256 da distribuição Keycloak e usa uma pasta temporária privada. Requer os objetos Git de eb062806 (P12, core Numa e realm de laboratório) e ca19f5c5 (AccountSession). Reutiliza o manifesto de quatro blobs de c892fe992 do P12Typed via Git local, cache P12_SOURCE_DIR ou GitHub CLI. Os testes não instalam arquivos no produto.

## O que liga os componentes

Na candidata c892fe992, MainView.NoteSync monta HttpSyncAuthority com o token manual de NoteSyncConnection. O arquivo NumaSessionSync.cs liga o mesmo transporte e o método Sync de SyncedTypedDataStore à sessão do cliente, sem salvar um bearer na configuração. O host fornece emissor, destino de loopback, espaço, conta selecionada e uma função de validação estrita. O ensaio usa o verificador P10 para conferir assinatura, emissor, audiência eco-sync, validade e tipo, mais client_id sync-lab. O verificador do consumidor não recebe grants nem a lista de revogação do servidor.

A primeira associação exige que o sujeito conferido coincida com a conta esperada pelo host. No diário existente, a chave do vínculo passa a incluir emissor, sujeito, serviço e espaço. Não há migração automática de diários com vínculo manual anterior. Não use este ensaio em cofres reais. O host deve serializar ciclos por loja e manter a escolha de conta independente da sessão corrente. Uma troca do bearer entre solicitações interrompe o ciclo. Logout concorrente a uma requisição já enviada não é cancelamento retroativo.

## Limites

O navegador do login é automatizado por Python, com redirecionamento por pipes. A troca de código PKCE, refresh, logout e solicitações HTTP são reais no loopback. Duas contas sintéticas usam o mesmo registro de cliente OIDC. Os refresh tokens ficam na memória. O ensaio usa Keycloak dev-mem descartável. A restauração PostgreSQL de 9c189326 foi demonstrada separadamente. Não há prova de integração da tela do Numa, cofre seguro Android, permanência da sessão após encerrar o processo ou propagação do logout do emissor a um JWT validado offline.
