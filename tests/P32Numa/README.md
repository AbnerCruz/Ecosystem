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

O condutor não recebe endereços nem credenciais. Use um processo novo para cada fase. Uma identidade de teste abre uma nota física no editor, escolhe uma linha e envia esse texto explicitamente no menu de Mensagens. Outro participante responde. A segunda abertura recupera o histórico pelo mesmo participante e o servidor confere autores, ordem, conteúdo e quantidade. A identidade OIDC e a concessão são sintéticas. O servidor de conversas, TLS, descoberta, menu e escrita são reais em laboratório. Não há agente pago, emissão de APK ou operação externa.
