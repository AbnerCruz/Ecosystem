# ADR-0053 — Instituição: arquitetura de clientes (Android, iOS, desktop e web)

## Status

Proposto. Aguarda decisão do proprietário (DEC-0072). Nada deste ADR foi implementado além do passo reversível descrito em "Consequências".

## Contexto

O escopo da Instituição inclui Android, iOS, desktop e web, com a mesma jornada e as mesmas permissões, sem duplicar o servidor. Existe um cliente: Android nativo (.NET for Android, views programáticas, sem WebView). A autoridade de regras é o servidor (ADR-0052). Estudo e fontes: `apps/institution/docs/clientes/ARQUITETURA.md`.

## Problema

1. Como oferecer iOS, desktop e web sem copiar a jornada e os textos para cada cliente.
2. Qual framework de UI, se algum, para os alvos que o Android nativo não cobre.
3. Se o Android nativo deve ser mantido ou migrado.

## Opções

A. Manter o Android nativo; criar para iOS e desktop um cliente Avalonia (candidata primária condicionada a spike medido no G32 e a teste de VoiceOver real); web como cliente separado, depois.
B. .NET MAUI: nativo em Android, iOS, Mac Catalyst e Windows; Linux e web fora do suporte oficial; reescrever as telas do Android.
C. Uno Platform: um código para todos os alvos; leitor de tela em Android e iOS "em andamento" nas fontes consultadas.
D. Cliente web servido pelo servidor como único cliente adicional (Blazor WASM ou JavaScript), sem desktop/iOS nativos.
E. Avalonia também no Android (uma base só), condicionado a medição no G32.

## Decisão

Nenhuma. A recomendação do estudo é a opção A, condicionada às medições listadas. A escolha é do proprietário (NN-011).

## Consequências

Já aplicadas, independentes da escolha e reversíveis: `src/Institution.ClientCore` com a lógica de jornada sem UI e testes; Android passa a referenciá-la; spike de console `src/Institution.Spike.Desktop`. Qualquer opção reaproveita o ClientCore.

Se A for aceita: novo projeto de cliente, medição no G32, teste de VoiceOver e revisão do modelo de ameaças para a web. Se for extraído um cliente HTTP comum, vale NN-022 (consumidores reais) antes. Nenhuma opção cria dependência entre Products (NN-002) nem torna o Hub requisito (NN-003, NN-023).

## Alternativas rejeitadas

Nenhuma ainda; a decisão está pendente.

## Referências

NN-002, NN-011, NN-017, NN-020, NN-022; ADR-0052; `apps/institution/docs/clientes/ARQUITETURA.md`; DEC-0072.
