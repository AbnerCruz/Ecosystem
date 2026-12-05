# Critérios, alternativas e plataformas

## Critérios de aceitação da UX

| ID | Critério | Como verificar |
|---|---|---|
| C1 | Quando o app conhece as opções válidas, ele as mostra (lista, busca, alternador, segmentado). Texto livre só para intenção, nomes e instruções. Nenhum ID digitado. | Inspeção dos formulários e teste de UI que procura campos com `id`, `,` ou sintaxe `a \| b` |
| C2 | Começa simples e oferece o avançado sob demanda ("Mais opções"). | Percurso cognitivo |
| C3 | Separa três coisas: **quem sou** (conta), **onde vivem dados e trabalho** (servidor) e **quem processa o modelo** (provedor ou máquina própria). | Cada coisa aparece numa etapa própria |
| C4 | O custo mostra se é **informado**, **estimado** ou **desconhecido**, com a fonte. Desconhecido nunca vira 0. Divergência é sinalizada. O teto é preservado. | Testes de servidor + teste de tela |
| C5 | O primeiro uso leva ao assistente pessoal sem criar empresa, equipe, missão ou provedor. O assistente só é criado por ação explícita da pessoa. | Teste de instalação limpa |
| C6 | Nenhum status cru nem log técnico na visão padrão. O detalhe técnico fica em "Detalhes". | Teste de UI que busca estados crus |
| C7 | Tela estreita (< 600 dp): uma coluna com navegação inferior. Tela larga (≥ 840 dp): trilho lateral com lista e detalhe. | Capturas a 320 dp e 1280 dp |
| C8 | Feedback claro: estado de espera, sucesso e erro dizendo o que fazer. | Percurso cognitivo + testes de falha |
| C9 | Não esconde nem amplia acesso. A interface reflete as concessões e nunca as contorna. | Testes de servidor existentes + novos |

## Plataformas e tecnologia

Fato observado: a Instituição já tem um cliente **.NET for Android com views nativas** (`Institution.Android`). O servidor e o domínio são .NET 10. Outro Product do Ecosystem já usa **Avalonia** com cliente compartilhado e heads Android e desktop (ADR-0032).

| Opção | Android | iOS | Desktop | Web | Reuso do código atual | Risco |
|---|---|---|---|---|---|---|
| A. Manter as views nativas Android e criar um cliente por plataforma | ✓ (existe) | Novo (Swift ou .NET iOS) | Novo | Novo | Alto no Android; zero nos outros | Quatro interfaces para manter |
| B. Avalonia (precedente no Ecosystem, ADR-0032) | ✓ | ✓ (suporte oficial) | ✓ | ✓ (WASM, ainda menos maduro) | Reaproveita C#, modelos e cliente HTTP; as telas são reescritas | Migração de UI; o Ecosystem já tem experiência com ela |
| C. .NET MAUI | ✓ | ✓ | Windows e macOS; **Linux não** | ✗ | C# sim; as telas são reescritas | Sem Linux nem web |
| D. Web (PWA) servida pelo próprio servidor | navegador | navegador | navegador | ✓ | Nenhum reuso de UI | Expõe a superfície HTTP. A API não é pública por padrão (restrição vigente). |
| E. Flutter ou Compose Multiplatform | ✓ | ✓ | ✓ | parcial | Nenhum (outra linguagem) | Segunda linguagem no Product |

**Inferência:** B é a candidata de menor custo total para "a mesma jornada adaptada a cada tela", porque reaproveita a linguagem e há precedente no Ecosystem. Ainda assim, trocar a tecnologia de UI é uma decisão estrutural (NN-005, NN-011).

**Proposta (não decidida):** registrar um ADR com status *Proposto* e um DEC pendente para o proprietário. Até lá, o primeiro fluxo é implementado **na base Android existente**. A jornada e os contratos de servidor ficam independentes da UI, para servirem a qualquer opção. Não há evidência para descartar a base atual.

**O que falta para decidir:** uma prova mínima do fluxo de entrada em Avalonia, comparando no aparelho o tamanho do APK, a partida a frio e a acessibilidade com a base atual. Isso ainda não foi feito.

## Alternativas para o fluxo de entrada

1. **Conta da Instituição primeiro (escolhida)**: "Entrar com conta da Instituição" é o padrão. Logo abaixo vem "Usar meu próprio servidor", que conecta direto, sem conta central. Segue o modelo do Element.
2. Servidor primeiro (0.1.0): rejeitada, porque pede endereço técnico antes de qualquer valor.
3. Escolha neutra entre as duas opções, sem padrão: rejeitada, porque não há caminho simples.

**Limite real:** a conta central e o servidor hospedado **não existem**. Criá-los exige serviço, contas e exposição pública, o que não está autorizado (restrição vigente). Por isso, na fatia 1 a opção "conta da Instituição" aparece **marcada como indisponível no beta**, com explicação, e o caminho funcional é o do servidor próprio.
