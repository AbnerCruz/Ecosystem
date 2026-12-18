# ADR-0057 — Cliente interno da Conta Eco

## Status

Aceito para o SDK interno compartilhado por Hub e Numa (ECO-DP-01), conforme [aceite explícito do proprietário de 18/12/2026 às 18h32 BRT](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7853944126). O aceite não autoriza ativação, publicação de pacote ou APK, implantação, escolha operacional da DEC-0074 ou fonte de concessões P25/P32.

## Contexto
P11 usa a mesma implementação de sessão e descoberta OIDC entre clientes. A plataforma mantém as fontes. Cada aplicativo responde por seu cliente, audiência, retorno e cofre.

## Problema
A referência direta do Hub ao projeto de plataforma em #1164 viola a fronteira de componentes.

## Opções
Distribuir um pacote local verificável, duplicar fontes ou referenciar o projeto diretamente.

## Decisão
Gerar Ecosystem.Identity.Client 0.1.0 com o empacotador da plataforma em diretório local vazio. A plataforma mantém o ciclo de vida e fornece junto ao pacote o arquivo IdentityPackage.props. Cada consumidor verifica o SHA-256 desse arquivo antes de importá-lo. Ele fixa a versão [0.1.0] e os hashes SHA-256 do pacote e da DLL. Uma mudança de conteúdo exige nova versão e revisão dos hashes. Manter o consumo do Hub restrito ao piloto privado Release.

## Consequências
A restauração da identidade dispensa publicação e feed externo. A reprodução exige SDK compatível com os hashes. A manutenção centralizada de descoberta OIDC, sessão e verificação de integridade evita duas implementações e correções divergentes. Cada atualização exige coordenar versão, hashes e testes nos dois clientes. Esse custo é menor que manter dois fluxos de renovação e saída. A configuração operacional segue sujeita à DEC-0074.

### Evidência de consumo (NN-022)

- [Hub portátil, 3b40052c](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7854709895). Restore em cache novo, build Release, PKCE e cancelamento. As verificações rejeitaram alterações no arquivo de build, no pacote e na DLL.
- [Numa, fixture 25719d7b com plataforma 69ae8c45](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7854819742). O grafo resolveu o mesmo pacote sem referência ao Hub ou ao projeto Identity. O modo de escopo exercitou NumaAccount. A sessão sintética separada comprovou autoria e saída na interface headless. A prova não cobre instalação Android nem autenticação operacional.

## Alternativas rejeitadas
Copiar fontes divide a manutenção. Referências entre árvores acoplam builds. O catálogo de aplicativos não distribui bibliotecas.

## Referências
[Missão #1107](https://github.com/AbnerCruz/Ecosystem/issues/1107) e [DEC-0074](../governance/responses/DEC-0074.md).
