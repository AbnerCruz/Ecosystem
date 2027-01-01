# Eco

Eco é um ecossistema de produtos independentes, com identidade, dados, colaboração e composição de capacidades compartilhadas como direção aprovada. **Hub** é a porta de entrada; **Numa**, **Lunet** (Lunet Hub, IDE code-first, lojas e launcher), **Mai**, **Fantasy** e **WeBook** são os produtos selecionados. WeBook é direção de produto em fundação, não implementação existente. Urbe e Instituição são nomes históricos. A visão e especificação estão na [fundação do Eco](docs/eco/README.md); código existente e identificadores históricos permanecem preservados. Não confundir direção com estado implementado.

> **Estado vivo não mora aqui.** Este README é navegação e explicação estável: ele **não** declara fase, status de componente nem andamento. Fontes (uma por pergunta):
>
> | Pergunta | Autoridade |
> |----------|-----------|
> | Quais componentes existem, onde vivem e em que estado (`status`) | [`ecosystem.json`](ecosystem.json) |
> | Qual fase, qual gate está aprovado, qual é a próxima tarefa | [`ROADMAP.md`](ROADMAP.md) |
> | Qual tarefa está em andamento | Issues do GitHub (`state:<estado>`) |
> | O que terminou e com que evidência | [`docs/governance/handoffs/`](docs/governance/handoffs/) |
> | O que depende do proprietário (decisões e validações pendentes) | o portal, derivado de `decisions.json` e dos handoffs |
> | Versão, releases e validação de cada build | o portal, derivado das releases e de [`docs/validation/`](docs/validation/) |
>
> Para ver tudo isso de uma vez: o portal (abaixo).

## Portal

**https://abnercruz.github.io/Ecosystem/** — portal humano de desenvolvimento, distribuição, documentação, testes e recuperação (GitHub Pages). É uma projeção gerada das fontes canônicas, não fonte de verdade, e não é o Ecosystem Hub. Veja [`docs/architecture/portal.md`](docs/architecture/portal.md).

## Onde estão os produtos

Consulte o [mapa do Abi](docs/eco/README.md#mapa-do-abi) para distinguir produto, canal de instalação, serviço e legado. A classificação técnica em `ecosystem.json` também cobre componentes preservados fora da seleção.

O código de Lunet2D e Urbe vive em `apps/lunet2d/` e `apps/urbe/` deste repositório, com o histórico preservado (`ecosystem.json` é a fonte do `status` de cada um). **Não há espelho operacional do Lunet**: todo código, PR, CI e release está somente neste Ecosystem (DEC-0064 / [ADD-0035](docs/governance/addenda/ADD-0035-lunet-sem-espelho.md)). Os repositórios antigos são apenas proveniência histórica. Consulte [`docs/migration/README.md`](docs/migration/README.md) para o histórico da importação.

## Por onde começar

| Documento | Papel |
|-----------|-------|
| [`MANIFEST.md`](MANIFEST.md) | **Constituição normativa.** Prevalece sobre todo o resto. |
| [`AGENTS.md`](AGENTS.md) | Protocolo operacional obrigatório para agentes, com as invariantes `NN-XXX`. |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Conceitos, boundaries, autoridades e o que ainda **não** foi decidido. |
| [`ROADMAP.md`](ROADMAP.md) | Fases, gates, tarefas e próxima ação. |
| [`ecosystem.json`](ecosystem.json) | Mapa canônico dos componentes, legível por máquina. |
| [`docs/adr/`](docs/adr/) | Decisões arquiteturais. |
| [`docs/governance/`](docs/governance/) | Comunicação humano↔máquina e máquina↔máquina, Definition of Done, matriz de enforcement, decisões pendentes, handoffs. |
| [`docs/contracts/`](docs/contracts/) | Contratos e schemas. |
| [`docs/design/`](docs/design/) | Linguagem visual do Ecosystem (DEC-0069): regras, tokens e o estudo que as fundamenta. |
| [Projeto A · Forja de cartas](docs/proposals/projeto-a/README.md) | Proposta visual do editor de cartas de personagem. Guia de pintura, [prompt de ilustração](docs/proposals/projeto-a/prompt.md) e molduras para criar cartas de fantasia. |
| [`docs/architecture/editor-de-texto-avalonia.md`](docs/architecture/editor-de-texto-avalonia.md) | Editor de texto em Avalonia no Android: como o teclado fala com o app, bugs confirmados (AvaloniaEdit, Avalonia, Lunet, Numa) e regras de implementação. |
| [`docs/migration/`](docs/migration/) | Estratégia de migração de Lunet2D e Urbe. |
| [`docs/architecture/portal.md`](docs/architecture/portal.md) | Portal web (GitHub Pages): papel, projeção, publicação. |
| [`docs/architecture/product-model.md`](docs/architecture/product-model.md) · [`distribution.md`](docs/architecture/distribution.md) · [`product-vision.md`](docs/architecture/product-vision.md) · [`faq.md`](docs/architecture/faq.md) | Product Shell, Context, distribuição independente, plataforma first-party, visão de Lunet2D/Urbe e perguntas-chave (ADD-0002). |
| [`site/`](site/) | Código do portal web. |

## Verificação

```bash
dotnet run tests/consistency/Check.cs                 # checks de consistência (.NET SDK 10+)
dotnet run tests/consistency/Check.cs -- --self-test  # prova que cada check detecta sua violação
```

Os mesmos comandos rodam no CI ([`.github/workflows/consistency.yml`](.github/workflows/consistency.yml)).
