# ADR-0053 — Eco Sync: autoridade de sincronização como componente de plataforma

## Status

Aceito para o recorte P00 de laboratório, conforme [aceite explícito do proprietário](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7821415914) de 17/12/2026. Não é aprovação de G2, de revisão extreme, de implantação ou de DEC-0074.

## Contexto
Os produtos precisam poder compartilhar sincronização sem depender de Hub ou de outro produto. O Numa permanece capaz de trabalhar localmente, inclusive sem esta autoridade. Há protótipos de clientes HTTP fora da main; a candidata não os importa como parte do runtime.

## Problema
Guardar e ordenar o histórico canônico por espaço, com idempotência e isolamento, sem anexar ao servidor o significado dos registros de um produto.

## Opções
1. Manter uma autoridade própria em cada produto.
2. Autoridade de plataforma com contrato versionado e registros opacos.
3. Escolher um serviço externo integrado neste passo.

## Decisão
Opção 2. O desenho de plataforma é aceito; este passo só prepara código e testes locais. Contrato JSON sobre HTTP em `/eco-sync/v1`; o servidor guarda revisões opacas e não depende de produtos, proíbe startup externo com tokens estáticos e recusa configuração operacional junto ao modo de laboratório. SQLite WAL é implementação do experimento, não escolha de banco de produção. Os testes próprios e o MiniClient independente exercem o contrato sem dependência de Numa, Hub ou outro Product. O MiniClient é consumidor real de **laboratório**, não Product instalado nem consumidor operacional registrado.

## Consequências
Nenhum IdP, banco de produção ou hospedagem escolhido (DEC-0074); nenhuma conta real, TLS operacional, deploy, Qnax ou exposição externa. P10–P13 permanecem frentes distintas. O registro lista `urbe` somente porque o ensaio HTTP de laboratório usa o VaultWriter e VaultReader da biblioteca Urbe.Core real para editar e reabrir cofres descartáveis, com o adaptador HTTP proveniente do Core compilado somente no projeto de teste (blobs preservados da candidata 0048704e), sem referência do Product ao servidor e sem ligação ao runtime padrão, UI, Android, SSO ou release. A candidata exige revisão independente e provas no SHA combinado antes de promoção.

## Alternativas rejeitadas
Um servidor por produto repete ordenação, idempotência e isolamento. Escolher um serviço externo agora anteciparia decisões operacionais fora deste aceite.
