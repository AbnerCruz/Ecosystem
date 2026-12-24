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
