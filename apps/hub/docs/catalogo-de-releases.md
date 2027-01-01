# Catálogo de releases — P4-1

O Hub lê `docs/distribution/current.profile.json` e resolve o canal `github-release` primário de cada Product a partir de `source.repository`, `ecosystem.repository` ou `publicUrl` em `ecosystem.json`, conforme `locationFrom`. `ecosystem.repository` aponta explicitamente para o monorepo e é o valor usado pelos canais diretos atuais declarados no perfil. `target` descreve direção futura e não é um canal operacional. Web não vira release, canal ausente não é presumido e duas entradas primárias não são escolhidas arbitrariamente.

Consulta até 100 releases recentes do repositório, ignora rascunhos, ordena pela publicação e inclui pré-lançamentos identificados. No próprio monorepo, a Biblioteca usa os prefixos de publicação já declarados em `docs/distribution/automatic-releases.json`; um namespace nativo declarado pode ser diferente da convenção histórica `<component-id>-v…`. Se o arquivo vigente não puder ser lido ou não declarar o prefixo desse Product, a Biblioteca não presume outro canal direto nem sobrescreve o último cache íntegro. Prefixos iguais ou contidos um no outro são ambíguos: como o filtro de tags usa correspondência por prefixo, o catálogo direto rejeita essa declaração em vez de atribuir a mesma release a dois Products. Canais de repositório próprio permanecem independentes dessa declaração. O leitor técnico histórico mantém sua convenção original nesta fatia. A consulta do monorepo é reutilizada. A tela mostra até três releases por Product e quatro APKs por release, com o link do canal para consulta e recuperação.

Ao instalar, atualizar ou abrir, o Hub relê as mesmas fontes da Biblioteca e exige que o canal atual coincida integralmente com a seleção. Para releases no monorepo, o prefixo vem de `automatic-releases.json` também nessa conferência. Um prefixo ausente, ambíguo ou alterado impede a ação. O catálogo de instalação e a decisão específica continuam obrigatórios para o produto, o repositório, o canal, o pacote e o certificado.

Propriedades JSON repetidas tornam a fonte de distribuição ambígua, mesmo que o último valor seja válido. A Biblioteca recusa um perfil atual ambíguo e preserva o último cache íntegro. Se a repetição estiver apenas em `automatic-releases.json`, a falha se limita aos canais que usam os prefixos do monorepo.

Os metadados do APK vêm da API: nome, URL HTTPS, tamanho não negativo e SHA-256 quando `digest` contém `sha256:` e 64 dígitos hexadecimais. Sidecars de checksum não são APKs. Campos incompletos/URLs inválidas são explicados; checksum ausente ou inválido fica indisponível. **SHA-256 informado não significa bytes baixados/verificados, assinatura conferida ou instalação validada.** P4-1 não instala, baixa nem muda canais de atualização.

Offline continua mostrando o último snapshot marcado como antigo; releases e canais também recebem `Stale`. Cache da Fase 3, sem os novos campos, continua carregando e não fabrica metadados. Sem perfil disponível, o Hub explica a falha em vez de escolher o repositório de origem por conta própria.

Quando apenas a consulta de releases falha, o Hub preserva o histórico do mesmo canal como cache. O resumo da última release e cada linha do catálogo exibem **último estado conhecido**, mesmo sem banner global, pois os demais dados podem ter sido atualizados. Isso também vale para histórico vazio antigo e canal antigo. A falha atual permanece nos detalhes. Um catálogo vazio consultado com sucesso continua vazio; dados `NotAvailable` não exibem artefatos, mesmo que ainda contenham um valor.

## Conferência visual em aparelho

Depois de publicada a build contendo P4-1, instale o APK de desenvolvimento do [canal do Hub](https://github.com/AbnerCruz/Ecosystem/releases), abra com internet e toque **Atualizar**. Confira **Releases e artefatos**, legibilidade de nomes/tamanhos/URLs/checksums e rolagem em tela estreita. Um Product sem canal ou APK deve explicar isso. Depois de uma carga boa, reabra offline: o aviso de último estado conhecido deve permanecer.

A evidência desta conferência está no [handoff de P4-1](../../../docs/governance/handoffs/HO-20261003-p4-1-catalogo-de-releases.json); implementação e testes do Core não a substituem (NN-017). O gate de instalar/atualizar/abrir Products continua sendo o gate da Fase 4 no ROADMAP.

## Primeira abertura no piloto da Conta Abi

A Conta Abi permanece visível acima da Biblioteca, inclusive sem resposta do catálogo. Durante a primeira consulta, sem cache, o Hub mostra o carregamento. Se nenhum aplicativo for lido ao final, a tela informa indisponibilidade e oferece Atualizar. A consulta do repositório para uso diário dispensa histórico de desenvolvimento. Downloads e ferramentas locais ficam em grupos separados. A política de assinatura continua valendo mesmo com sessão ativa.

Para a revisão em Android 13 ARM64, conferir entrada na primeira tela, retorno do navegador, saída, cache sem rede, retomada de download e legibilidade com fonte ampliada. Repetir as provas de #1182 com o novo binário antes de qualquer distribuição.

## Catálogo HTTPS do Abi para o piloto App Link

O piloto pode escolher o transporte `AbiDistribution` na compilação. O próximo
piloto vincula a decisão de identidade DEC-0079 à recuperação DEC-0088, ao
mínimo 2000086 e ao SHA-256 da primeira geração da 2.0.2. A inscrição é local
ao binário. Se o perfil ainda aponta ao canal histórico, a nova edição não
oferece o APK. Manter a versão pública do AbiHub enquanto o perfil e a
atualização assinada não estiverem prontos. A ativação exige
conferir no servidor os bytes públicos, a aprovação de cada identidade em
`docs/architecture/hub-android-products.json`, o canal vigente e o menor código
Android admitido para cada produto. O novo piloto precisa ser assinado com a
identidade existente, ter código superior ao público e passar pela prova de
atualização. A edição de desenvolvimento continua separada.

Com a lista preenchida, a Biblioteca consulta exclusivamente
`https://abicruz.com.br/abi/control/current/index.json`. O índice tem até 1 MiB e
contém `schema` igual a 1, `commit` hexadecimal de 40 caracteres, `issued` e
`expires` em segundos Unix e `files` com cinco textos JSON da mesma revisão.

- `ecosystem.json` identifica produtos ativos.
- `docs/distribution/current.profile.json` delimita os produtos públicos e
  seu canal Android. Durante a transição, o identificador técnico de GitHub
  Releases continua descrevendo a origem histórica.
- `docs/distribution/automatic-releases.json` delimita o prefixo e a publicação manual.
- `docs/architecture/hub-android-products.json` precisa coincidir com cada
  vínculo privado embarcado no piloto assinado.
- `docs/governance/decisions.json` precisa manter a aprovação específica em vigor.

O servidor deve publicar a projeção somente a partir da revisão autorizada e
renová-la antes do vencimento. O prazo máximo é 24 horas, com tolerância de
cinco minutos no início. O cliente usa a origem HTTPS fixa e o certificado do
APK vinculado no piloto. O índice depende da integridade dessa origem. Seu
campo `commit` identifica a revisão e não constitui uma assinatura destacada.

Para cada produto admitido, o Hub lê `/abi/<id>/current/catalog.json` com até
4096 bytes e exatamente oito campos. São eles `product`, `package`, `certificate`,
`version`, `code`, `generation`, `size` e `sha256`. Os dois resumos SHA-256 usam
hexadecimal minúsculo. O APK no mesmo diretório tem o nome `<sha256>.apk`.
O transporte rejeita redirecionamentos, compressão e campos repetidos. O
instalador revalida a oferta ao iniciar e antes de entregar a sessão ao Android.
As verificações locais de tamanho, bytes, identidade, signatário e versão
continuam obrigatórias. A instalação ainda requer uma decisão do usuário.

A consulta ocorre ao abrir e ao voltar depois de pelo menos 15 minutos da
última tentativa, quando não há operação sensível em curso. A Biblioteca avisa
quando o Android confirma uma versão anterior do mesmo pacote. O cache de
leitura é separado do canal legado e não contém o transporte. Indisponibilidade
ou retirada impedem a ação, sem tentar um APK de outra origem. A proteção contra
recuo de geração em memória dura até o encerramento do processo. A cadeia
persistente de recibos, revogações e códigos consumidos permanece no servidor.

O piloto vincula cada instante de emissão ao SHA-256 de todo o índice recebido.
Uma nova projeção deve avançar o instante de emissão. Um índice malformado
não avança o relógio do cliente. Produtos com identidade aprovada que ainda
não migraram podem aparecer como indisponíveis, sem download. Um produto
exclusivo de Conta permanece oculto enquanto não houver oferta válida.

Antes de enfileirar um download direto, inclusive após o diálogo de permissão
de notificações, o cliente compara a seleção atual e reconsulta sua aprovação.
Se o produto desaparecer, a lista volta a pedir uma escolha explícita.

A leitura direta exige HTTP 200, tamanho declarado, conteúdo sem compressão,
sem redirecionamento e com Cache-Control no-store. O índice e cada catálogo
usam application/json. O APK usa application/vnd.android.package-archive.
A DEC-0088 exclui as emissões 2000087 e 2000088 do Numa também no instalador
legado. A origem direta exige a 2.0.2 com o digest e o tamanho já publicados,
a 2.0.3 com código 2000089 ou uma versão posterior com código maior.

### Entrada do canal Android Abi

O piloto assinado vincula o código mínimo e o SHA-256 do primeiro catálogo
conferido de cada produto. A Mai continua fora dessa lista. O contrato de
[distribuição](../../../docs/architecture/distribution.md) mantém o domínio
fixo em todo o caminho. Um vínculo ativo exige o canal `abi-android-https` e a
mesma inscrição, inclusive nas gerações posteriores. A geração 1 exige também
que o corpo recebido tenha exatamente aquele digest. A plataforma genérica
fica fora de `current`. O leitor GitHub não usa um canal de Windows como opção
de recuperação para um APK quando consta o canal Android Abi.

### Primeira edição sem antecessor

A tabela embutida continua restrita ao Numa até a inscrição de outra edição
em uma revisão do piloto. O vínculo DEC-0079 do Numa exige o piso da recuperação
DEC-0088. O AbiHub só aceita a primeira edição sem antecessor para uma identidade
exclusiva de Conta declarada em `hub-android-query-scope.json`, com pacote, origem
de identidade, prefixo e certificado privado próprios e sem canal de migração.
A visibilidade do pacote no manifesto por si só não autoriza a instalação.

A inscrição de uma primeira edição exige a aprovação da identidade, a prova
externa do catálogo, o código da primeira versão e o SHA-256 dos bytes canônicos
da geração 1. O cliente compara ambos na primeira geração. A decisão vigente,
o canal manual e as validações do APK continuam obrigatórios em cada atualização.
