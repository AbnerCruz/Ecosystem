# Numa nativo e Mensagens · P32/P33

Na edição Conta Abi, o registro nativo de confiança pode fornecer `NumaMessagesRegistration` ao criar `NumaDeviceLogin` ou ao chamar `AndroidNumaLogin.Register`. O menu existente pede a concessão ao abrir Mensagens para aquela sessão. A origem HTTPS, a instância e a audiência dedicada são fixadas pelo host. O contrato de `Resolve` exige confirmar o sujeito daquela conta, seu participante e a credencial própria do serviço. A resposta de descoberta não escolhe o destinatário. A cada operação o consumidor confere o vínculo e o servidor confere identidade, instância e direitos. Encerrar a conta invalida a conversa. Acesso a Mensagens não autoriza ler uma nota, copiar um artefato ou executar uma tarefa.

Nenhum perfil operacional vem habilitado. Para produção faltam o registro aprovado do serviço e a autoridade que vincula o sujeito verificado ao participante e emite ou renova sua credencial. Um token do Sync, um nome de exibição e uma seleção local não satisfazem esse contrato. A conversa não ganha espelho local.

## Jornada isolada

Use uma cópia descartável da árvore, .NET 10.0.405, Python 3, OpenSSL 3, Caddy 2.11.9 e os caches normais dos projetos. Linux sem privilégios com 443 de loopback livre e disponível ao usuário, sem mudar o host. O servidor v1 existente usa somente a pasta temporária. O Caddy não abre interface externa nem API administrativa. O certificado local dura até um dia, pertence exclusivamente ao laboratório e é descartado junto com a pasta. Somente os processos da prova o usam.

```bash
set -eu
work=$(mktemp -d)
python3 platform/eco-sync/tools/pack-identity.py "$work/feed"
bash tests/P11Numa/verify-feed.sh "$work"
client=apps/urbe/csharp/tests/Urbe.Client.Tests
opt=(-c Release -p:NumaIdentityPilot=true -p:EcoIdentityPackageProps="$work/IdentityPackage.props" -p:EcoIdentityFeed="$work/feed")
dotnet build "$client" "${opt[@]}" -p:RestoreSources="$work/feed"
dotnet build apps/institution/src/Institution.Server/Institution.Server.csproj -c Release --artifacts-path "$work/server"
python3 tests/P32Numa/native.py "$work/server/bin/Institution.Server/release/institution.dll" \
  "$client/bin/Release/net10.0/Urbe.Client.Tests.dll" "$(command -v caddy)"
```

O condutor não recebe endereços nem credenciais. O condutor inicia um processo de cliente novo por fase. Uma identidade de teste abre uma nota física no editor, escolhe uma linha e envia esse texto explicitamente no menu de Mensagens. Outro participante responde. A segunda abertura recupera o histórico pelo mesmo participante e o servidor confere autores, ordem, conteúdo e quantidade. O emissor OIDC e os registros são sintéticos. O serviço verifica a assinatura, aplica os vínculos e observa a retirada durante a segunda conversa. O servidor de conversas, TLS, descoberta, menu e escrita são reais em laboratório. Não há agente pago, emissão de APK ou operação externa.

## Autoridade opcional do serviço v1

A [DEC-0077](../../docs/governance/responses/DEC-0077.md) atribui o histórico a um serviço único. Esta composição usa o servidor existente e os comandos P32/P33. Não cria uma rota de cadastro, altera o esquema do banco ou ativa uma infraestrutura. Sem `--messages-profile` permanece o modo anterior. O cenário executável acima mostra os campos e o ciclo de vida com dados descartáveis.

1. O operador do serviço identifica uma instância já inicializada, um emissor confiável e uma origem HTTPS exclusiva (443). A API interna permanece em loopback, atrás do terminador TLS que preserva o host. O host nunca substitui autenticação. Não expor a API administrativa. O perfil opcional só aceita tráfego local a montante, sem `--allow-remote`.
2. O operador fornece ao processo `serve --messages-profile /caminho/absoluto/perfil.json` fora da árvore de dados. Os campos são `Origin` (HTTPS canônico com barra final), `Instance`, `Issuer`, `Client`, `Audience` (recurso exclusivo da instância), `SyncAudience` (distinta), `KeyId` e `PublicKey` (PEM de chave pública RSA). Uma rotação do perfil requer reiniciar o processo com o perfil revisado. Não confiar em endereços ou chaves indicados pelo JWT.
3. A autoridade de concessões mantém `perfil.json.grants` em diretório privado, separado de restaurações. O servidor deve ter apenas leitura. `Profile` é o SHA-256 hexadecimal minúsculo dos bytes do perfil. `Grants` lista `Subject`, `Participant`, `Session` e `TokenId`, vinculando um único humano ativo sem administração ao sujeito e aos identificadores assinados `sid` e `jti`. Permitir mais de um aparelho somente com registros explícitos e consistentes. Não incluir bearers. O operador deve garantir caminhos reais sem redirecionamentos e impedir restauração de registros antigos.
4. Cada renovação exige admissão explícita do novo identificador. Revogar retirando os registros pertinentes por substituição atômica. Um registro vazio, indisponível ou inconsistente fecha o acesso federado. O servidor relê a concessão em cada operação e dentro da transação de envio, inclusive para repetir um recibo. A retirada não desfaz uma operação já admitida nesse ponto. Não há emissor ou replicação de revogações configurado em produção.
5. O host nativo pode fornecer `NumaMessagesRegistration.FromAuthority` com o mesmo perfil público. A fonte de `NumaMessagesCredential` deve obter o sujeito verificado da sessão efetiva e acesso dedicado do emissor. A filtragem local só impede envio inadequado. O serviço valida assinatura RS256, tipo `at+jwt`, emissor, audiência única, cliente, sujeito, sessão, validade e concessão. O identificador do participante vem do serviço. O recurso expõe somente identificação pessoal, catálogo restrito e os três comandos de conversa. O envio requer uma conversa existente e chave de idempotência. Não inclui poder de convidar, anexar referências, controlar execução ou ler arquivos.

**Decisão operacional em aberto.** Confirmar instância, origem, audiência exclusiva, registro do cliente e fonte administrativa que vincula, renova e revoga em conjunto com o emissor da Conta Abi. Não usar o arquivo de ensaio, dados da antiga implantação ou a credencial de Sync. Não habilitar se a autoridade não puder garantir a atualização e impedir regressão do registro.
