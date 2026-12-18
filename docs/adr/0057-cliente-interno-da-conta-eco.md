# ADR-0057 — Cliente interno da Conta Eco

## Status
Proposto para a composição técnica do pacote interno [autorizado pelo proprietário](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7853944126).

## Contexto
P11 usa a mesma implementação de sessão e descoberta OIDC entre clientes. A plataforma mantém as fontes. Cada aplicativo responde por seu cliente, audiência, retorno e cofre.

## Problema
A referência direta do Hub ao projeto de plataforma em #1164 viola a fronteira de componentes.

## Opções
Distribuir um pacote local verificável, duplicar fontes ou referenciar o projeto diretamente.

## Decisão
Gerar Ecosystem.Identity.Client 0.1.0 com o empacotador da plataforma em diretório local vazio. O consumidor fixa versão exata e SHA-256 do pacote e da DLL. Uma mudança de conteúdo exige nova versão e revisão dos hashes. Manter o consumo do Hub restrito ao piloto privado Release.

## Consequências
A restauração da identidade dispensa publicação e feed externo. A reprodução exige SDK compatível com os hashes. Continua pendente a prova do segundo consumidor. A configuração operacional segue sujeita à DEC-0074.

## Alternativas rejeitadas
Copiar fontes divide a manutenção. Referências entre árvores acoplam builds. O catálogo de aplicativos não distribui bibliotecas.

## Referências
[Missão #1107](https://github.com/AbnerCruz/Ecosystem/issues/1107) e [DEC-0074](../governance/responses/DEC-0074.md).
