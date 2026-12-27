# Mensagens na Conta Abi — proposta inativa para S2

[DEC-0077](../../../../docs/governance/responses/DEC-0077.md) estabelece um histórico compartilhado e autoridade de Mensagens. [DEC-0078](../../../../docs/governance/responses/DEC-0078.md) trata de Conta Abi e Sync. Reutilizar a instalação para Mensagens requer autorização operacional própria. Nenhum comando a seguir está autorizado para o host real por este documento.

## Composição proposta

| Campo | Valor e condição |
|---|---|
| Origin | `https://conta.abicruz.com.br/` por Caddy no 443 existente. Conferir ausência de colisões nas seis rotas de `routes.caddy` antes de qualquer mudança |
| Issuer | `https://conta.abicruz.com.br/realms/eco`. A descoberta, o certificado TLS e a chave pública precisam de confirmação independente |
| Client e Audience | `eco-numa-mensagens` e `abi-mensagens-numa-v1`, exclusivos desta instalação. `SyncAudience` vem do registro aprovado de Sync e deve ser diferente |
| Callback | `https://conta.abicruz.com.br/numa/account/callback`, apenas se ainda associado ao pacote e certificado aprovados. PKCE S256, estado próprio e navegador de sistema com SSO. Sem novo cadastro |
| Instance | ID imutável devolvido pelo bootstrap de **uma instância vazia dedicada**, fixado na aprovação do perfil. Nunca reutilizar o ID ou a base da Instituição |
| Autoridade | Operador de Mensagens associa o `sub` verificado ao ID de um humano ativo sem administração. O participante não recebe senha, aplicativo, poder de criar conversas ou acesso ao cofre |
| Transporte | `/run/abi-messages/service.sock` exclusivo do processo e de `eco_p11_edge`. Sem listener TCP adicional, worker de IA ou coluna de dados no IdP. A validação de sessão usa TLS com SNI e certificado normais, conexão fixa ao 443 de loopback e sem redirecionamentos |
| Orçamento | Instância existente, sem serviço contratado. Limites propostos de 384 MiB e meia CPU. Conferir memória, disco e tráfego já coberto na janela. Se houver cobrança incremental, parar |

**Limite do cliente.** O Numa do #1277 compara o cliente da concessão ao cliente original de Sync em `NumaDeviceLogin.AttachMessagesAsync`. Não conectar este segundo cliente a esse registro como se tivessem o mesmo ID. Para a próxima edição autorizada, fixar separadamente o ID de recurso na composição nativa, confirmar o mesmo sujeito e emissor, associar o retorno PKCE ao estado da sessão que o iniciou e encerrar ambas no logout. Manter o cliente original, audiência, callback verificado e isolamento do Sync. A assinatura de acesso deve ser enviada somente ao seu recurso. Não há mudança de versão, UX ou APK aqui.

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
