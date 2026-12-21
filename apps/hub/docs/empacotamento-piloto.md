# Empacotamento do piloto Abihub

O [incidente #1182](https://github.com/AbnerCruz/Ecosystem/issues/1182) reproduziu uma falha nativa antes da tela de entrada em Android 13. A presença de `classes.dex` e a verificação do certificado não identificaram a regressão. No [controle de abertura](https://github.com/AbnerCruz/Eco-Hub-Transfer-P11/actions/runs/50693615745), antecipar `_CompileDex` na sequência curta bastou para abrir a interface do Hub avulso. Esse alvo também executa dependências. Não há prova de que um método isolado explique o fechamento.

## Adoção pelo empacotador privado

Ao passar para uma revisão que contém esta mudança, atualizar na **mesma revisão do workflow privado** o SHA do código e o argumento de destino do comando de empacotamento para `-t:PackageUnsignedHubPilot`. Manter a restauração verificada, o SDK fixado e as propriedades do fluxo aprovado, inclusive `Configuration=Release`, `HubIdentityPilot=true`, `AndroidBuildApplicationPackage=false` e `AndroidPackageFormats=apk`. Não passar material de assinatura. O novo destino centraliza a sequência completa, incluindo `CoreBuild` e `_CompileDex` antes de `_CopyPackage`. Instâncias internas do MSBuild podem preparar o projeto sem herdar as propriedades dos alvos externos. A conferência de sequência ocorre antes de copiar o APK na instância produtora. Uma chamada direta da lista antiga será recusada ao usar esse novo SHA, mesmo que ela inclua todos os alvos.

O teste `python3 apps/hub/tools/test-pilot-packaging.py -v` usa MSBuild real com tarefas Android simuladas. Confere a ordem declarada e as recusas de configuração, execução direta e assinatura. A convenção de entrada evita erros de operação. A autorização continua no fluxo privado e nas permissões existentes. A cada troca de SDK, validar novamente a composição com o workload Android e os alvos efetivos.

## Versão de distribuição

O piloto da Conta Abi em Release usa `apps/hub/PILOT_VERSION` para a versão do projeto e o nome da versão Android. A primeira alfa pública autorizada é `0.0.1-alpha.1`. O canal de desenvolvimento continua em `VERSION` e usa outro identificador de pacote. No fluxo privado, comparar a versão do manifesto com o arquivo da revisão fixada e conferir que o código Android supera o da instalação anterior. Uma mudança de versão exige gerar e validar outro APK.

## Aceite

1. Na bancada autorizada, conferir que o job privado gera somente o APK sem assinatura esperado, com pacote, versão crescente e arquitetura corretos. Não promover se qualquer etapa falhar.
2. Assinar no ambiente isolado. Verificar o mesmo arquivo pelo gerador de `apps/abi-site`, com duas aberturas a frio em emulador limpo API 33 compatível com ARM64. Conferir separadamente a retomada, a variação de conectividade, o retorno de login e os alertas do instalador.
3. Vincular a aprovação ao SHA-256 do arquivo assinado testado. Após a publicação autorizada, conferir os bytes baixados pela URL pública. Não restaurar a versão 6. Em caso de falha, seguir o procedimento de retirada em #1182.

A alteração do projeto não atualiza o SHA fixado pelo empacotador, não refaz a versão 7 e não muda o site.
