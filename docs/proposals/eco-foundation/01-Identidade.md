# 01 — Identidade, composição e princípios

## Direção aprovada
Eco é o conceito e a família de produtos; Hub é a experiência unificada de acesso. Uma conta Eco permite acessar os produtos em dispositivos diferentes, recuperar dados e colaborar quando conectado. Numa, Lunet, Mai e Fantasy são os produtos selecionados. Urbe é a identidade histórica do Numa, não outro produto. Instituição passa a chamar-se Mai (sem Corp). Fantasy é RPG de mesa e prova de extensibilidade para produtos futuros. A seleção não autoriza eliminar projetos antigos.

Lunet no Hub abre o Lunet Hub: ambiente especializado para desenvolvedores e jogadores, com IDE code-first, loja de assets, loja de jogos, biblioteca/launcher. Não haverá Lunet Engine como produto separado; ferramentas visuais são parte do ambiente de autoria code-first, sem lógica oculta. Framework, IDE e Studio continuam responsabilidades distintas; empacotamento é questão de estudo. Foco histórico 2D/2.5D, sem impedir capacidades adicionais.

O Hub não é um painel de PRs, CI ou logs de desenvolvimento. O proprietário relatou não usar o Ecosystem Panel; é evidência de uma pessoa, não pesquisa populacional. Preservar GitHub e trilha de governança; estudar retirada da superfície de desenvolvimento da UX cotidiana, sem destruir ferramentas administrativas úteis.

## Princípios
- Cozinha, não receita: capacidades combináveis dentro e entre produtos; não presumir fluxos fechados.
- Independência: produtos não dependem do binário do Hub nem de outro produto para suas funções locais essenciais. A conta e rede são necessárias somente às operações que dependem do serviço remoto.
- Identidade de usuário universal não equivale a autoridade universal. Cada domínio decide quem acessa cada recurso.
- Dados pertencem ao usuário; exportação, restauração, histórico e funcionamento local onde o domínio permite.
- Composição explícita: referência, cópia, derivação, snapshot, sincronização têm significados diferentes.
- Interfaces humanas, automações e agentes usam operações de domínio canônicas; a IA não é fonte da verdade nem substitui validação.
- Nenhum trabalho de produção sem direção clara, especificação rastreável e provas pertinentes. Pesquisa não é desculpa para inércia, e protótipo não é produto.
- C# e Android de primeira classe permanecem padrões vigentes; arquitetura e UI de cada produto são próprias. Desktop é plataforma desejada; paridade de dados não significa layout idêntico.
- Qnax é primeiro ambiente de implantação, não identidade nem dependência conceitual da plataforma.

## Limites
Não prometer conversão perfeita entre domínios, sincronia instantânea sem rede ou modelos de IA ilimitados. Não confundir catálogo público e biblioteca privada, conta e organização, hub e backend, desenvolvimento e distribuição. Identificadores de pacotes, tags, caminhos antigos, dados e assinaturas não são renomeados por efeito cosmético.
