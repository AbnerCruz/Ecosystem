# Hub Android · Conta P11, só laboratório

A opção de compilação `HubIdentityLab=true` só vale em Debug, com pacote separado
`io.ecosystem.hub.lab`. Não se instala sobre o Hub normal. O armazenamento da
sessão é somente em memória do processo; não usar credenciais reais.

1. No P11Lab, gere o realm sintético com `python3 -B realm.py <arquivo-de-import> --hub-android` e inicie Keycloak 26.8.0 em memória **somente** em 127.0.0.1:17610.
2. Na raiz do repositório, compile `dotnet build apps/hub/src/Hub.Android/Hub.Android.csproj -c Debug -p:HubIdentityLab=true -p:RuntimeIdentifier=android-x64` para um emulador x86_64. Verifique que o manifesto do APK registra o pacote de laboratório, o callback e a exceção HTTP limitada ao IP de loopback.
3. No emulador de teste, configure `adb reverse tcp:17610 tcp:17610`, instale o APK do laboratório, toque **Conectar conta (laboratório)**, conclua no navegador com a conta sintética e confirme a volta. Encerre a sessão pelo app e verifique o estado.
4. Retire a conexão reversa e encerre Keycloak após o teste. Rodar a UI ainda não prova revogação imediata no servidor Eco, cofre de credenciais, integração Numa nem autorização P12.

Sem release, autenticação padrão ou suporte a login de produção. A volta do navegador é um intent interceptável em tese; o código de autorização exige o state e o verificador PKCE deste processo. O teste não altera as regras do catálogo ou concede permissões adicionais.
