# Mensagens na Conta Abi — proposta inativa para S2

[DEC-0077](../../../../docs/governance/responses/DEC-0077.md) estabelece um histórico compartilhado e autoridade de Mensagens. [DEC-0078](../../../../docs/governance/responses/DEC-0078.md) trata de Conta Abi e Sync. Reutilizar a instalação para Mensagens requer autorização operacional própria. Nenhum comando a seguir está autorizado para o host real por este documento.

## Proposta de cliente da Mai

Na raiz do Ecosystem, execute `python3 -ISB apps/institution/deploy/messages/mai_client.py`
para inspecionar o JSON público do cliente desativado `eco-mai-mensagens`.
A proposta fixa PKCE S256, audiência única `abi-mensagens-mai-v1`, validade
de 300 segundos e retorno `https://conta.abicruz.com.br/mai/account/callback`.
O gerador recusa argumentos e alterações na representação canônica até revisão.
O script `client.py` continua reservado ao Numa.

A saída corresponde somente ao campo `client` do contrato de identidade.
O perfil completo ainda depende de instância confirmada, certificado próprio
e App Link conferido. Não gravar a saída como `Account.review.json`.
A rotina portátil executa os testes de identidade e de admissão sem cadastrar
cliente, abrir conexão com o realm ou emitir APK.

## Proposta para a Mai na mesma instância de Mensagens

A função `messages_candidate(before, before_pin, account, account_pin)` de
`tools/mai_profile.py` recebe em memória os bytes exatos de duas entradas públicas
de configuração e os respectivos SHA-256 em hexadecimal minúsculo, confirmados
em registro independente. A primeira é a projeção do perfil do servidor com
um cliente. A segunda é a proposta completa de `Account.review.json` com o
cliente PKCE desativado. Os hashes aqui são dos arquivos inteiros, inclusive
quebras de linha. A prova de recuperação da chave usa um contrato próprio.

A função compara a origem, o emissor, a instância e o cliente anterior.
Preserva os valores da configuração inicial, acrescenta um único elemento
em `AdditionalPairs` com cliente e audiência da Mai e devolve bytes para
revisão privada. A conferência do formato da chave pública não valida a
identidade do emissor. Cabe ao operador verificar o registro vigente, a
exclusividade do certificado, a recuperação e o App Link de forma independente.
O resultado não cadastra o cliente, não é gravado no perfil e não libera acesso.
Uma reserva de instância vazia não substitui uma instalação já conferida.

Usar somente em bancada isolada para preparar as duas projeções. Antes de
uma transição real, conferir a compatibilidade do servidor com múltiplos
clientes, a política com retirada de acesso, a custódia e o plano de retorno.
Manter serviço e escritores parados. O plano de `transition.py` recusa
`.grants`, `.worker` e `.mai-worker` nos dois nomes de perfil, inclusive links
sem destino. A conferência é repetida antes do fim da transação durante
a aplicação e o retorno. Uma recusa preserva o estado anterior dos bancos.
Se já existir cópia intermediária, conservá-la para análise. Não modificar
ou retirar arquivos de controle para fazer uma migração passar.

Para reproduzir o ensaio local, execute a partir de `apps/institution`.

```sh
python3 -ISB -m unittest discover -s tools -p 'test_mai_*.py'
python3 -ISB -m unittest discover -s deploy/messages -p 'test_transition.py'
```

## Composição proposta

| Campo | Valor e condição |
|---|---|
| Origin | `https://conta.abicruz.com.br/` por Caddy no 443 existente. Conferir ausência de colisões nas seis rotas de `routes.caddy` antes de qualquer mudança |
| Issuer | `https://conta.abicruz.com.br/realms/eco`. A descoberta, o certificado TLS e a chave pública precisam de confirmação independente |
| Client e Audience | `eco-numa-mensagens` e `abi-mensagens-numa-v1`, exclusivos desta instalação. `SyncAudience` vem do registro aprovado de Sync e deve ser diferente |
| Callback | `https://conta.abicruz.com.br/numa/account/callback`, apenas se ainda associado ao pacote e certificado aprovados. PKCE S256, estado próprio e navegador de sistema com SSO. Sem novo cadastro |
| Instance | ID imutável devolvido pelo bootstrap de **uma instância vazia dedicada**, fixado na aprovação do perfil. Nunca reutilizar o ID ou a base da Instituição |
| Autoridade | Operador de Mensagens associa o `sub` verificado ao ID de um humano ativo sem administração. O participante não recebe senha, aplicativo, poder de criar conversas ou acesso ao cofre |
| Transporte | `/run/abi-messages/service.sock` exclusivo do processo e de `eco_p11_edge`. Sem listener TCP do aplicativo, worker de IA ou coluna de dados no IdP. A validação de sessão usa TLS com SNI e certificado normais, conexão fixa ao 443 de loopback e sem redirecionamentos |
| Orçamento | Instância existente, sem serviço contratado. Limites propostos de 384 MiB e meia CPU. Conferir memória, disco e tráfego já coberto na janela. Se houver cobrança incremental, parar |

**Cliente nativo desativado.** A edição Conta Abi admite o perfil dedicado de [Mensagens no Numa](../../../../tests/P32Numa/README.md). O código de `AndroidNumaLogin.ReviewedMessagesInstance` permanece sem ID. A ativação depende da aprovação do registro real e da distribuição da edição correspondente. O perfil de Sync e as permissões do aplicativo permanecem intactos.

## Quando falta o 443 no loopback

O erro de conexão local (curl 7) ocorre antes do HTTP. Um 404 no IP externo não testa a escuta local. Não mudar o DNS, apontar para o IP público, enviar o bearer em HTTP pelo aplicativo nem expor `userinfo` no site da Conta. O serviço mantém o destino fixo em 127.0.0.1, a origem HTTPS, o SNI, a verificação do certificado, do JWT e do sujeito e a consulta de sessão ao IdP em cada acesso. Apenas validar o JWT deixaria a sessão utilizável após logout.

[session-loopback.caddy](session-loopback.caddy) é um **site separado no nível superior**, opcional e inativo no repositório. O Caddy já responsável pelo certificado termina o TLS. Encaminha somente o GET exato sem parâmetros para a mesma entrada HTTP interna do Keycloak usada pelo edge local, sem cookie e com cabeçalhos de origem fixos. O IdP decide pelo bearer. A restrição de loopback não identifica um processo nem confere acesso. O proxy de login público continua sem essa rota. Nenhuma mudança nas permissões de Sync, nas interfaces existentes ou nas opções globais.

1. Antes de qualquer alteração, verificar as demais condições de operação, a cópia exata reversível do Caddyfile e a autoridade vigente. Na própria máquina, conferir que o upstream já é o Keycloak do realm determinado, vinculado apenas a `127.0.0.1:17610` e configurado para o host e cabeçalhos da Conta. Confirmar ausência de listener em `127.0.0.1:443`, de bind curinga ou de sobreposição e presença do certificado correto no mesmo processo. Se já houver escuta local, verificar o serviço existente em vez de acrescentar o bloco. Parar em caso de dúvida ou divergência.
2. Em cópia privada no mesmo contexto de imports, anexar o bloco integral, separado por nova linha, **fora** do site da Conta. Não adicionar ainda `routes.caddy`. Validar o arquivo completo com o Caddy da instalação e o adaptador caddyfile. Comparar o JSON adaptado anterior e candidato localmente, sem o imprimir ou registrar. Só admitir uma escuta nova, TCP IPv4 local `127.0.0.1:443`, HTTP/1.1 sobre TLS, sem UDP, HTTP claro, redirecionamento, novo emissor, logging de credenciais ou alterações em outros servidores. Conferir saída de rede, limites e rollback antes da promoção.
3. Só em janela autorizada, trocar atomicamente e recarregar pelo método validado da unidade. Não habilitar administração do Caddy. Confirmar mesmo PID, sockets e continuidade dos serviços. A sonda abaixo não leva token. Exigir TLS válido, HTTP 401 e desafio Bearer. Nos IPs externo e privado pré-existentes, o mesmo caminho deve continuar fechado. Qualquer divergência exige restaurar os bytes anteriores, validar, recarregar e reconferir o estado inicial. Não continuar com grant ou tráfego antes da comprovação.

```sh
curl -q --noproxy '*' --resolve conta.abicruz.com.br:443:127.0.0.1 --max-time 5 -sS \
  -o /dev/null -w '%{http_code} %{ssl_verify_result} %header{www-authenticate}\n' \
  https://conta.abicruz.com.br/realms/eco/protocol/openid-connect/userinfo
```

A sonda sem token é necessária, mas não comprova admissão. Testar separadamente o participante autorizado pelo socket e confirmar que logout retira o acesso antes de liberar as seis rotas. Na retirada, reverter primeiro o acesso externo de Mensagens e em seguida o bloco local se introduzido exclusivamente para este piloto.

## Custódia do vínculo no piloto

Uma opção sem contratar serviço é mídia privada cifrada já aprovada e controlada pelo titular, fora da instalação, com desbloqueio separado. Não transferir dados sem destino autorizado. Com a borda de Mensagens fechada, conferir o sujeito por registro independente e o participante não administrativo desta instância. Registrar no controle externo a decisão pendente, a instância, o pin do perfil e a revisão prevista. Aplicar a transição com `policy.py` e a revisão anterior correta. Conferir a linha de vínculo e a última decisão, guardar cópia SQLite consistente da política e anotar sua soma SHA-256 com revisão, estado e data no registro independente, sem incluir tokens. O recibo só é confirmado depois de conferir a cópia. O checksum sozinho não prova atualidade.

Em retirada, interromper o acesso imediatamente, revogar a política e encerrar as sessões do cliente. A indisponibilidade da custódia não adia a retirada. Manter fechado até registrar a nova revisão de modo independente. Na restauração comparar com o último registro externo, inclusive retiradas pendentes. Exigir o mesmo vínculo, pin, instância, revisão e digest da política atual. Uma política antiga restaurada com os dados nunca prevalece. Havendo lacuna, não reabrir. Se não há continuidade das sessões, exigir encerramento no IdP e a recuperação prevista abaixo. Não colocar dados de usuários, registros de decisão ou material de desbloqueio no repositório.

## Antes de liberar tráfego

1. Obter aprovação do perfil, papéis, domínio e custódia abaixo. Conferir o SHA do combinado, o binário do servidor e seus arquivos. Verificar restauração da Conta Abi, preservação da política vigente e reversão de Caddy. Guardar a configuração anterior e seus hashes em custódia privada.
2. Gerar `python3 apps/institution/deploy/messages/client.py` na árvore revisada. A saída é uma proposta pública **desativada**. Conferir no realm `eco` rotação de refresh, algoritmo RS256, `basic`, mapper de audiência única e `client_id`, expiração máxima 300 segundos e endpoints. Não reimportar o realm, editar o cliente de Sync ou sobrescrever um cliente divergente. Verificar que a origem real atende `userinfo` pelo 443 em loopback. Se não atender, parar. Não liberar administração do realm pelo proxy.
3. Com a borda ainda fechada, usar a instalação limpa do servidor v1 em raiz nova isolada. Somente o operador da instância usa o bootstrap local existente e `principals.create_human` para criar o participante sem acesso administrativo. Revogar o token local inicial via `tokens.list` e `tokens.revoke` antes da abertura. Não o entregar à pessoa. Conferir as associações de conversa com o responsável. Não inferir pelo e-mail, nome ou backup. Parar o bootstrap. Nunca rodar o modo comum na interface pública. Usar o mesmo binário revisado em modo isolado.
4. Em `/etc/abi-messages/profile.json` usar as seis propriedades de perfil da tabela (`Origin`, `Issuer`, `Client`, `Audience`, `SyncAudience`, `Instance`) e `KeyId`, `PublicKey` (PEM SPKI RSA de pelo menos 2048 bits). Comparar com o registro revisado do emissor. Registrar separadamente o SHA-256 dos bytes completos. Não admitir arquivo `.grants` do modo estático, links simbólicos ou política dentro dos dados. Rotação do perfil requer nova revisão, correspondência dos registros e recuperação das revogações antes de reabrir.
5. Usar identidade técnica local exclusiva `abi-messages`, sem login, sudo ou acesso às demais bases. `/opt/abi-messages` somente leitura com o executável Linux x64 e `socket-access.sh` do commit conferido. `/etc/abi-messages` privado sob controle do operador, perfil e política legíveis pelo serviço sem escrita. Dados e sessões em diretórios privados distintos `/var/lib/abi-messages/data` e `/var/lib/abi-messages/sessions`. Sem copiar chaves de assinatura ou senhas da Conta Abi.

Na preparação inicial, fornecer `PIN` **do registro aprovado**, criar a política como operador e a base de sessões como identidade de serviço. Cada inicialização recusa substituição. Para reabrir, conservar as bases existentes. Aplicar grupo de leitura exclusivo e modo 0640 ao perfil e à política, diretório 0750. Para decisões use arquivo em armazenamento privado 0600 fora da aplicação, com apenas `subject`, `participant`, `revision` (inteiro, inicialmente 0). Não passar identificadores pessoais como argumentos.

```sh
P=/etc/abi-messages/profile.json
S=/var/lib/abi-messages/sessions/current.db
python3 policy.py init-policy "$P" "$PIN"
python3 policy.py init-sessions "$P" "$PIN" --sessions "$S"
python3 policy.py grant "$P" "$PIN" < "$DECISAO"
```

O operador deve conferir a revisão devolvida com o registro independente. Não há cadastro via HTTP. O vínculo é exclusivo e não pode ser redirecionado. A retirada exige `python3 policy.py revoke "$P" "$PIN" < "$RETIRADA"` com a revisão atual. A troca e o registro da decisão ocorrem na mesma transação. Uma nova concessão exige decisão posterior e token emitido depois dela. Manter a política atual e suas revisões em custódia independente. Nunca voltar a uma política anterior para restaurar o conteúdo.

6. Verificar a unidade com `systemd-analyze verify` e conferir acesso ao socket pelo usuário real do Caddy. A unidade não deve herdar URLs ou outras configurações de listeners. Validar o Caddyfile completo com o adaptador caddyfile antes de recarregar. Incluir apenas o trecho `routes.caddy` no host confirmado, protegendo a precedência das demais rotas. Manter a substituição de `X-Abi-Peer` pelo endereço direto no Caddy. Ela separa os limites de falhas no socket, sem aceitar o valor informado pelo cliente. Verificar também ausência de registro de cabeçalhos, corpos ou respostas no proxy e em agentes de monitoração. Se houver rota conflitante, falta de isolamento ou ausência de política, parar.
7. Somente após aceite de ativação, conferir o cliente no Keycloak e liberar o caminho. Validar escopo com identidade sintética autorizada. `whoami` verifica JWT, concessão e sessão no IdP e admite o identificador assinado. Nova emissão na mesma sessão exige `iat` estritamente maior. Em empate de segundo, a credencial diferente é recusada. Cada acesso verifica a sessão no IdP e o registro vigente. Uma falha de rede nega o acesso, sem perda de dados locais. A retirada não desfaz gravação que já passou pelo controle transacional.

## Retirada e recuperação

Retirar as rotas pelo Caddyfile anterior conferido e validar antes da recarga normal. Confirmar ausência do recurso externamente e preservar Conta Abi, Sync e os outros hosts. Desabilitar apenas o cliente dedicado, retirar suas sessões e parar a unidade isolada. Não remover registros, conversas nem arquivos do servidor anterior. Na volta, exigir perfil conferido, política e decisões vigentes, sessões sem regressão e banco da própria instância. Se a continuidade da autoridade for incerta, permanecer fechado e encerrar as sessões no IdP antes de qualquer nova concessão.

## Prova reproduzível sem produção

Compilar o servidor como em [P32Numa](../../../../tests/P32Numa/README.md). Em Linux descartável sem privilégios, usar .NET 10, Java 21, Python com requests e cryptography, OpenSSL 3, Caddy 2.11.9 e o arquivo original Keycloak 26.8.3 conferido pelo condutor. A pasta temporária precisa permitir execução e o 443 de loopback precisa estar livre e disponível. Não mudar o host para isso.

```sh
python3 -B tests/P32Numa/keycloak.py "$SERVER_DLL" "$CADDY" "$KEYCLOAK_ARCHIVE"
```

O ensaio usa H2 descartável e um único login sintético pelo navegador HTTP de laboratório. Exercita SSO sem novo formulário, PKCE, rotação, retirada, reinício e rollback do proxy. Não executa Android, produção, PostgreSQL operacional ou um modelo de IA.

## Worker de entrega P31/P33 — opção desligada

O piloto de conversas funciona sem inferência. A unidade e o proxy deste diretório continuam sem a opção de trabalho. A autorização do piloto não autoriza ligar o worker. Para cada pedido do participante selecionado na conversa reservada, o worker envia ao modelo o corpo daquele pedido e os identificadores da conversa e organização. Não envia as outras mensagens nem o conteúdo do cofre.

**Uma decisão separada antes de operar.** O responsável precisa aprovar o processamento automático nessa conversa, com os IDs e a revisão abaixo, prazo, limites, provedor/modelo local comprovadamente sem custo, ferramentas e destino autorizado. Confirmar capacidade de CPU, RAM e disco sob os limites da unidade, retenção de mensagens, artefatos e consumo, custódia e recuperação da base e revogações antes da ativação. Se não houver modelo já autorizado em loopback, manter desligado. `declared_free` é declaração do operador, não comprova gratuidade.

### Ensaio sem conta real nem provedor

Usar o preparo de [P32Numa](../../../../tests/P32Numa/README.md) em raiz temporária isolada, sem privilégios. O último comando usa Keycloak de laboratório, o servidor real, Caddy e um endereço reservado em loopback que não fornece inferência. A ausência de orçamento deve deixar um pedido em espera, sem reserva nem conexão ao endereço. O modo não executa a jornada de entrega.

```bash
dotnet build apps/institution/tests/Institution.Tests -c Release --artifacts-path "$work/worker"
dotnet "$work/worker/bin/Institution.Tests/release/Institution.Tests.dll" -class Institution.Tests.IsolatedMessageWorkerTests
python3 -B tests/P32Numa/keycloak.py "$work/server/bin/Institution.Server/release/institution.dll" \
  "$(command -v caddy)" "$KEYCLOAK_ARCHIVE" --worker-limits
```

### Preparação local reversível

1. Na instância **isolada**, usar os comandos administrativos existentes, nunca as rotas públicas, para conferir o agente ativo, a organização de origem e a conversa exclusiva. Manter apenas os participantes autorizados. O envio dispara o agente com `on_message`. Manter a lista de ferramentas em `artifacts.create` e `messages.send`. Conceder diretamente ao agente apenas `artifacts.create` e ao solicitante apenas `executions.read` e `artifacts.read`, sem delegação, em `org:<id>`. O envio depende de participação. Não converter concessão que exige aprovação em autorização automática.
2. Selecionar em `providers.list` o registro ativo `openai-chat`, com ferramentas, modelo exato, `declared_free`, sem segredo e URL canônica `http://127.0.0.1:<porta>/v1` ou HTTPS local equivalente, sem proxy ou redirecionamento. Não abrir porta nem cadastrar provedor para experimentar. Manter uma conta `resources.create_account` com `scope=agent:<id>`, `unit=tokens`, `kind=limit`, `hard=true` e saldo aprovado. Sem saldo suficiente, o pedido espera. A reserva usa a estimativa do runtime e o limite de saída, com acerto pelo uso reportado ou reserva integral se incerto. O limite não garante o custo externo de um provedor.
3. O operador mantém fora dos dados o arquivo protegido `<perfil>.worker` junto ao perfil de Mensagens. Conferir por revisão o SHA-256 dos bytes de cada arquivo. O objeto JSON estrito de até 4096 bytes usa os seguintes campos obrigatórios.

| Campos | Fonte |
|---|---|
| `AuthoritySha256` | SHA-256 minúsculo do perfil de Mensagens |
| `Participant`, `Revision` | Participante e revisão inteira vigente da associação explícita na autoridade independente |
| `Conversation`, `Organization`, `Agent` | IDs existentes da conversa, organização e agente |
| `Provider`, `BaseUrl`, `Model` | ID, URL e modelo efetivo do registro aprovado |
| `MaxSteps`, `MaxOutputTokens` | Inteiros positivos, até 100 e 2048. O limite do agente não pode exceder o primeiro |
| `Expires` | Data e hora UTC ISO 8601 da expiração da decisão |

4. Somente na instância aprovada, acrescentar ao comando isolado de `serve` os argumentos `--messages-deliveries --messages-worker "$sha256_worker_revisado"`. Não recalcular esse valor como autorização no arranque. Seguir a revisão das duas consultas já descrita em P32Numa. Sem worker geral, há uma execução por vez, sem agendamentos e sem outras filas. Só pedidos novos autenticados com o mesmo perfil podem ser retomados. Nenhuma credencial do participante vai ao worker.
5. Manter separada a [autorização do destino local](../../../../tests/P32Numa/README.md). O worker não escreve em cofre.

### Suspensão e recuo

Suspender o orçamento por `resources.adjust` ou retirar a autorização do worker removendo o arquivo de política. Para retirar o acesso à conversa, usar a revogação do vínculo conforme este roteiro. Revogar também a autorização do cofre. Uma chamada já enviada pode consumir tokens. Conferir os registros de uso e de entrega antes de qualquer retomada. Para um bloqueio exclusivamente orçamentário, corrigir a conta sob decisão válida e usar `resources.adjust` para despertar a mesma fila. Nunca reenviar o pedido como recuperação.

Retirar os argumentos opcionais e as duas consultas do proxy, reiniciar apenas a unidade isolada e verificar o histórico. Preservar fila, recibos e notas. Não iniciar o servidor geral sobre essa base nem retornar a binário antigo com tarefas pendentes. A revisão retirada não é reaproveitada por uma concessão nova. Cancelar tarefas obsoletas pelo comando administrativo `executions.cancel`. Na queda entre a chamada externa e o registro durável, permanece a incerteza de execução externa prevista em P31.

### Cancelar o próprio pedido no Numa (opcional, desligado)

A proposta [ADR-0066](../../../../docs/adr/0066-cancelamento-do-proprio-pedido-em-mensagens.md) não altera o piloto, a unidade ou o Caddy. Manter o padrão até revisão específica. A opção `--messages-cancel-own` exige o worker isolado e `--messages-deliveries`. Somente nesse perfil considerar o POST exato de `/api/v1/commands/executions.cancel`. Preservar os demais limites e o bloqueio da API geral.

Antes de habilitar, verificar a autoridade do participante, a organização isolada e se a concessão direta de `executions.cancel` nessa organização é aceitável. Se o participante também puder acessar a API geral nessa instância, manter desligado. Ler andamento, pertencer à conversa ou confirmar na tela não concede essa permissão. Na retirada, revogar a concessão, retirar o POST e a opção, preservando o histórico, a fila e os recibos. Tarefas já canceladas não voltam a executar.
