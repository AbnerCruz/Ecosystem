# L15 / ECO-DP-01, DP-03 e DP-06 — autorização após restauração

**Candidata de G1, não é autorização de produção.** Restore do IdP e restore do domínio são autoridades diferentes. Uma base com checksum válido pode estar íntegra e atrasada. Um login novo prova autenticação sobre o estado atual do IdP, não que uma permissão anterior continua válida, nem que a base do IdP contém a última desativação de conta. Não ligar o tráfego externo até completar a reconciliação dos escopos que voltaram no tempo.

## Oráculo e reprodução

Base `fb67a900bf9b4688463deeff95a3551bd64f97ce`. Dois clusters PostgreSQL nativos 17.12 inicializados em diretórios distintos e portas de loopback 17631/17632; Keycloak 26.8.0 e OpenJDK 21.0.13.1 em loopback 17610. Banco do IdP separado do banco da autoridade fictícia de permissões. O processo original do IdP encerra, faz-se a cópia de seu banco e para-se o PostgreSQL original. Na instalação restaurada, sem reimportar o realm, um **novo** login PKCE verifica a identidade sintética que veio do arquivo. Não se reaproveitam cookies, tokens ou sessões e não se testa reutilização de credenciais canceladas.

A segunda parte restaura dois arquivos independentes da **autoridade fictícia de grants**: um anterior e outro posterior à revogação. O oráculo recebe o último ponto exigido de uma referência que não veio do backup; com referência ausente, escopo de identidade incerto, época processual antiga ou backup atrasado, fecha; com autoridade atual preserva o resultado revogado. Um registro novo, explícito e na época atual verifica o ramo positivo. Esta é uma política candidata exercitada em dados sintéticos, não uma autorização ou chamada de produto.

Comando com os binários nativos (não root) e instalação Keycloak recém-extraída, em host descartável:

```sh
python3 -Bu docs/proposals/eco-technical-foundation/lab/l15_recovery.py \
  /caminho/pgsql-17/bin /caminho/keycloak-26.8.0
```

Confirme portas livres, use uma extração nova do arquivo Keycloak e não aponte o script para uma instalação existente. Distribuição do ensaio: [Keycloak 26.8.0](https://github.com/keycloak/keycloak/releases/tag/26.8.0), SHA-256 `9e41da899f838a58cd510fc98ed4f7cadc715aed5683e42aca20a0c9a2a3980a`; pacotes [Debian PostgreSQL 17](https://deb.debian.org/debian/pool/main/p/postgresql-17/) amd64 `postgresql-17_17.12-0+deb13u1` e `postgresql-client-17_17.12-0+deb13u1`, SHAs `72443dcedfa0bdfa79dafdf414c18498b89929eeee1555e987c87154f3082fea` e `53466b127f3f6e95c7a30352db7fcdd7b83d2143a03efbdcd005032b5047aa83`, extraídos com `dpkg-deb -x` no mesmo diretório. Comandos e saída não contêm tokens, identidades ou dados reais.

**Resultado [observado](lab/l15-observed.txt):** o sujeito sintético pôde entrar do zero no Keycloak restaurado, mas a autoridade de ensaio manteve o snapshot antigo em quarentena. O snapshot posterior ainda negou por revogação. Reiniciar o PostgreSQL restaurado não alterou as duas decisões. Controle positivo só depois de uma concessão explícita, separada da autenticação.

**Revisão independente de leitura:** a prova de restauração lê o banco de um cluster inicializado separadamente; não há importação de configuração no destino. No oráculo, confiança em Identity e época são variáveis sintéticas e a sequência máxima serve só para a linha do tempo da fixture: não valida integridade causal, divergência, lacunas, tenant nem origem autenticada. O reinício reavalia as mesmas entradas verificadas, não demonstra protocolo distribuído, uma ação protegida ou vínculo a `auth_time`. As portas reservadas devem estar livres; o script confere o log do processo próprio antes de confiar na descoberta HTTP.

## Escolha candidata: barreira externa com reconciliação, não apenas novo login

| Alternativa | Onde ajuda | Onde não basta |
|---|---|---|
| Expirar todas as sessões, reautenticar e invalidar caches/leases da época anterior | Encurta aceitação de contexto antigo. OIDC `max_age`/ `auth_time` distingue login ativo de mera nova emissão de token. | Não restaura desativações, fatores, permissões e tombstones perdidos. Não confundir `iat` com autenticação recente. |
| Recuperar banco/arquivos e manter disponibilidade imediata | Reabertura rápida, custo operacional mais baixo no caminho feliz. | Inaceitável sem prova de que cada autoridade atingiu posição confiável; nenhum checksum dá essa informação. |
| Barreira monotônica fora do domínio de falha + replay/reconciliação autoritativa | Mantém fechado somente o escopo afetado, invalida épocas antigas e permite reabertura com evidência. | Não cria eventos que se perderam. Exige referência independente, autenticação da origem, nova época, registros por autoridade e procedimento humano se a trilha sumiu. |

**Fluxo proposto, com revisão independente de concepção:** colocar o serviço restaurado em quarentena; confirmar identidade da instância e da linha do tempo, manifesto autenticado e ponto exigido para cada autoridade (Identity e domínios); reconstituir revogações, desativações, tombstones e direitos; verificar recuperação de chaves e operadores. Incrementar época/invalidar artefatos anteriores e reabrir só escopos comprovados. Sem referência confiável, confirmar novamente com donos validados ou permanecer fechado. Não escolher pela data, nome do backup, LSN isolado ou disponibilidade do IdP. Uma correção de Identity não substitui a confirmação de grants do domínio.

Durante a quarentena não entregar dados remotos do escopo afetado, nem distribuir jobs, liberar efeitos, resultados, grants ou URLs temporárias com contexto velho. Preservar o trabalho local essencial que não consulta aquela autoridade; retomada de sincronização ocorre depois de passar a barreira. Não perder recibos de efeitos já confirmados: guardar seu estado, sem reentregar automaticamente algo que deixou de ser autorizado.

**Não provado pelo L15:** restauração de estado de sessões revogadas do próprio IdP, replay de WAL/PITR, persistência de jobs/caches em várias instâncias, restauração off-host, falha de energia e verificação independente da execução da bancada. O marcador do teste está fora dos dumps mas no mesmo host; não é serviço independente nem manifesto autenticado. O IdP em loopback não usa TLS. Numa, Mai, Hub, Lunet e Fantasy não foram rodados neste teste. Antes de G2: responsável por cada autoridade e recuperação; SLO/RPO/RTO; recuperação com dados isolados por escopo e controle negativo após reinício, offline real e falhas parciais; depois validar dupla autorização de efeito/retorno e normas de privacidade.

Fontes primárias: [Keycloak/PostgreSQL](https://www.keycloak.org/server/db), [limites da exportação de realm](https://www.keycloak.org/server/importExport), [PostgreSQL 17: arquivo contínuo, PITR e timelines](https://www.postgresql.org/docs/17/continuous-archiving.html), [OIDC Core: parâmetros de autenticação](https://openid.net/specs/openid-connect-core-1_0.html#AuthRequest), [RFC 7662: estado informado pelo servidor de autorização](https://www.rfc-editor.org/rfc/rfc7662.html#section-2.2) e [Zanzibar: consistência causal de autorização](https://research.google/pubs/zanzibar-googles-consistent-global-authorization-system/), como mecanismo de confronto e não prova de recuperação.
