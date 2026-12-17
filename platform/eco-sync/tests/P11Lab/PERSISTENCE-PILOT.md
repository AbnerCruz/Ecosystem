# P11 — ensaio descartável de persistência da Conta Eco

Base do ensaio automatizado em 73b4702, com o perfil estrito de 4fc5e354. Não rodar na Qnax, em cluster compartilhado ou com contas reais. #1113 7818620746 autoriza piloto isolado, não substitui requisitos de acesso/revisão, DEC-0074 nem prova. L06 do #1104 usa PGlite e L14 usa dev-mem; #1150 não restaura o banco do emissor.

## Execução automatizada local

Na pasta deste arquivo, com o projeto completo de eco-sync e os utilitários PostgreSQL da mesma versão no PATH, execute como usuário sem privilégios. A verificação da assinatura dos tokens requer OpenSSL. Use Linux com GNU coreutils e uma pasta temporária privada. Não habilite rastreamento do shell.

```sh
bash persistence-pilot.sh /caminho/keycloak-26.8.0.tar.gz
```

O script mantém o socket local de administração com trust dentro de diretórios 0700 exclusivos da bancada. O PostgreSQL escuta em porta efêmera de loopback e exige SCRAM no TCP. A role do Keycloak não pode criar bancos nem papéis e não é superusuária. A receita manual abaixo usa peer e uma porta fixa. Nenhuma destas opções de laboratório autoriza configuração de piloto externo.

Em cada fase há um novo login. A prova compara o identificador assinado ao usuário sintético habilitado no realm e verifica o banco ativo da conexão do Keycloak. Após a restauração, consulta novamente a origem. Os tempos incluem o probe e a espera de expiração. A fase seguinte inclui a parada anterior. Logs, tokens, dump e bases temporárias são descartados ao sair.

## Preparação manual em bancada descartável

- Usuário Linux sem root, PostgreSQL nativo em versão suportada pelo [Keycloak](https://www.keycloak.org/server/db), JDK 21, .NET 10.0.405, Python, curl, arquivo Keycloak 26.8.0 com SHA-256 `9e41da899f838a58cd510fc98ed4f7cadc715aed5683e42aca20a0c9a2a3980a`. Nada de Docker pago ou credenciais reais. Porta PostgreSQL 17621 e Keycloak 17610 só em 127.0.0.1, sem proxy. As etapas precisam aguardar cada retorno, abortando em erro; os diagnósticos de serviço não devem ser publicados sem sanitização.
- Em `platform/eco-sync/tests/P11Lab`, compile `dotnet build P11Lab.csproj`. Copie `probe.py` para `probe_persist.py` no checkout descartável e acrescente ao final `print("subject=" + next(iter(subjects)))`. Não use modo otimizado do Python. Esse probe faz PKCE e verifica assinatura, issuer, audiência, cliente e identidade do token; não reutilize token nem cookie entre execuções.
- Crie diretório exclusivo com `mktemp -d`, permissões 0700 e `umask 077`. Extraia o arquivo conferido nele. Em uma instância PostgreSQL criada para o teste (`initdb -D "$lab/pg" --auth-local=peer --auth-host=scram-sha-256` de um usuário sem root), inicie com `pg_ctl -D "$lab/pg" -l "$lab/pg.log" -o "-h 127.0.0.1 -p 17621 -k $lab" -w start`. Use o socket do diretório e a porta 17621 nas ferramentas pg. Crie role exclusiva sem superusuário (`createuser --no-superuser --no-createdb --no-createrole --pwprompt`) e banco `eco_identity_src` com essa role como dona; senha sintética inédita, injetada por ambiente privado.
- Reuse `realm.py` para gerar o JSON sintético na pasta data/import. Gere um log separado por fase. Primeiro inicie Keycloak em loopback com `KC_DB=postgres KC_DB_URL=jdbc:postgresql://127.0.0.1:17621/eco_identity_src KC_DB_USERNAME=eco_identity_lab` e senha em `KC_DB_PASSWORD`. Execute `kc.sh start-dev --http-host=127.0.0.1 --http-port=17610 --import-realm` **só nesta bancada sem proxy**. Aguarde discovery com timeout e confirme issuer exato. A role do PostgreSQL deve coincidir com o valor injetado.

## Prova (saídas verificáveis)

1. Execute `python3 -B probe_persist.py > baseline.txt`. O shell deve confirmar retorno zero e uma única linha subject. Confirme que a conta existe no PostgreSQL para excluir fallback ao banco em memória, por exemplo com consulta somente leitura a `user_entity` restrita ao usuário sintético de `l05_oidc.py`.
2. Encerre somente o processo Keycloak próprio, espere a porta fechar e reinicie no mesmo banco, **sem --import-realm** e com o diretório de import renomeado na bancada. Execute o probe numa nova sessão e exija o mesmo issuer e subject. Capture o tempo; fail se discovery, assinatura ou PKCE falhar.
3. Encerre Keycloak. Com ferramentas compatíveis da mesma instância, execute `pg_dump -h "$lab" -p 17621 -Fc -f "$lab/idp.dump" eco_identity_src`, calcule e confira SHA-256. Crie `eco_identity_restored` vazio, de propriedade da mesma role. Use `pg_restore -h "$lab" -p 17621 --exit-on-error --single-transaction -d eco_identity_restored "$lab/idp.dump"` sem `--clean`, nunca sobre a origem. Os comandos usam o usuário local da instância descartável.
4. Inicie Keycloak sem import, URL apontando somente ao banco restaurado e mesmo issuer/porta. Reexecute o probe e compare o subject ao original. Compare também o conjunto saneado de chaves de assinatura ativas (por kid e parâmetros públicos) antes e depois; não exporte privados, tokens ou senhas. Confirme origem ainda consultável, nenhum reimport e autenticação recusada com senha sintética errada. Um dump truncado deve ser rejeitado pelo checksum antes de restaurar.
5. Pare os dois processos próprios. Preserve só SHA/versões, estado 0 das etapas, igualdade do subject/chave sem publicar valores que possam identificar usuários e tempo observado. Descarte conteúdo do laboratório. Não inferir RPO/RTO, restauração em outro host, cadastro pelo Hub, uso na Qnax ou prontidão S1 desta prova.

## Limite antes de piloto real

Capacidade/portas e isolamento validados, serviço sem start-dev, HTTPS com emissor estável no tailnet, sem Funnel e sem rota de gestão publicada, cadastro privado controlado, sessão segura no APK Android não depurável, persistência/revogação/recuperação comprovadas, backup cifrado em domínio de falha distinto, autorização de operação (credenciais/assinatura) e reversão explícita. Nenhuma decisão de fornecedor definitivo nem alteração nos serviços existentes.
