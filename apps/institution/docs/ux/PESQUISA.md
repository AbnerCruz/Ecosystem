# Pesquisa: redesign de UX da Instituição

Data: 05/12/2026. Escopo: entrada e servidor, catálogo de modelos e provedores, ferramentas e permissões, custo e uso, formulários e adaptação de tela.

Método: ler código open source e issues públicas, e não só capturas. Nenhuma pessoa foi contatada e nada foi publicado.

## 1. Entrada, convites e servidor próprio: Element X (Matrix)

Código lido em `element-hq/element-x-android`, commit `8ef70888` (04/12/2026):

- `features/login/impl/.../screens/onboarding/`
- `.../chooseaccountprovider/`
- `.../confirmaccountprovider/`
- `.../changeserver/`
- `.../qrcode/*`

Mecanismos encontrados:

- Existe um **provedor de conta padrão** e a opção "Change server". O texto da opção é: "Use a different account provider, such as your own private server or a work account."
- Um link de convite pode trazer o servidor, e o usuário não precisa digitar o endereço.
- Em empresas, uma allow-list pode forçar um provedor ou obrigar a pessoa a escolher um.
- Login por QR code serve para trocar de aparelho. Cada falha tem um estado de erro próprio: expirado, recusado, servidor incompatível.

Issues lidas:

- element-web #31641: o primeiro acesso exige cerca de 17 cliques. Lição: tirar do primeiro uso tudo o que não é essencial e pedir permissões só depois de mostrar valor.
- element-x-android #1988: o texto do convite é pesado. Lição: dizer ao convidado o que ele ganha e levá-lo direto ao onboarding real.

| Mecanismo | Decisão |
|---|---|
| Conta padrão + "usar outro servidor" | **Aproveitar** |
| Convite que carrega o servidor | **Aproveitar** |
| Troca de aparelho por QR, com erro explícito em cada caso | **Aproveitar** (fase 2) |
| Allow-list de provedores | **Adiar** até existir uma organização que precise dela |
| Exigir conta central para usar servidor próprio | **Rejeitar**: a conexão direta precisa funcionar sem ela |

## 2. Catálogo de modelos, ferramentas e acesso: Open WebUI

Código lido:

- `src/lib/components/workspace/common/AccessControl.svelte`: o acesso é definido por quem (usuário, grupo ou qualquer um) e pelo quê (leitura ou escrita), com os modos Privado e Público.
- `backend/open_webui/models/models.py`: `_has_permission` filtra o que a pessoa enxerga.
- `ModelSelector/Selector.svelte`: busca aproximada (Fuse.js) por nome e tags; a chave `provider:idx:model` separa a mesma rota em provedores diferentes.

Issues lidas:

- #6692: limites devem ser em dinheiro, não em tokens.
- #21675: proposta de analytics com requisições, tokens, taxa de erro, latência p95, janelas de 24h, 7d e 30d e uma tabela por modelo. Também propõe gravar uma linha de uso por chamada, no limite do modelo, marcada como "medido" ou "estimado".
- #34630: zero informado pelo provedor é um valor válido; totais parciais precisam vir rotulados; o custo fica num painel, não nas mensagens.

| Mecanismo | Decisão |
|---|---|
| Seletor de modelo com busca e agrupado por provedor | **Aproveitar** |
| Uma linha de uso por chamada, marcada como medido ou estimado | **Aproveitar**: já existe `usage`, falta a marcação |
| Acesso como pessoa × permissão | **Aproveitar como apresentação**. A autoridade continua sendo a concessão do servidor. |
| Públicos "qualquer um" | **Rejeitar** por padrão (deny-by-default, NN-016) |

## 3. Custo, uso e latência: Langfuse

Código lido:

- `packages/shared/src/server/pricing-tiers/calculateModelUsageCosts.ts`: um custo informado tem precedência; quando só há entrada e saída, total = entrada + saída.
- `web/.../UsageCostWarningBadge.tsx`: avisos "no cost" e "usage not submitted".
- Documentação de *model usage & cost*: usa o custo recebido; sem ele, infere o custo multiplicando o uso pelo preço do modelo casado. O casamento é por regex, com precedência projeto > organização > padrão. **Sem casamento não existe custo, e isso não é o mesmo que zero.** Uma mudança de preço só vale para gerações posteriores.

Issues lidas:

- #15109: aparecia "$0.00" quando o custo era calculado em vez de recebido. A correção foi `COALESCE(total_cost, calculated_total_cost)`. Lição: todo agregado precisa resolver o custo da mesma forma.
- #15718: preços padrão desatualizados. Lição: o custo informado explicitamente prevalece.

| Mecanismo | Decisão |
|---|---|
| Três estados de custo: informado / estimado / desconhecido | **Aproveitar** (critério C4) |
| "Desconhecido" nunca vira zero | **Aproveitar** |
| Uma única função de resolução de custo para cada linha e cada agregado | **Aproveitar** |
| Detectar divergência entre o declarado e o informado | **Criar**. Langfuse não faz; é a lacuna da falha "grátis com custo". |
| Tabela de preços padrão embutida | **Rejeitar**: preço só vem do provedor ou do usuário, nunca de um palpite |

## 4. Formulários e adaptação de tela

**GOV.UK Design System**, páginas *Question pages* e *Error summary*:

- uma pergunta por página;
- o rótulo é o título;
- link "Voltar" e botão "Continuar";
- marcar "(opcional)" sem usar asterisco;
- permitir "não sei";
- nunca perguntar a mesma coisa duas vezes;
- resumo de erros no topo ("Há um problema"), com links para os campos e foco nele.

**Android (developer.android.com, *Use window size classes*), obtido nesta pesquisa:**

| Largura | Classe |
|---|---|
| < 600 dp | compacta |
| 600–840 dp | média |
| 840–1200 dp | expandida |
| 1200–1600 dp | grande |
| ≥ 1600 dp | extra-grande |

**Material 3 e Apple HIG:** as páginas não renderizaram por esta via (Material devolveu 404; o corpo da HIG não carregou). **Não foram usadas como fonte.** Pendência: reler essas páginas antes do desenho final de iOS.

**Ecosystem:** [`docs/design/linguagem-visual.md`](../../../../docs/design/linguagem-visual.md) §5 já lista seleção (checkbox, rádio, switch, segmentado, chip, lista) e busca, e exige "Placeholder não substitui rótulo" e alvo de toque de 48 dp. **Falta** a regra "opções conhecidas pelo app são mostradas como escolha; texto livre só para intenção". Essa regra vai em [`PROPOSTA-DIRETRIZ-SELETORES.md`](PROPOSTA-DIRETRIZ-SELETORES.md), separada e não aprovada.

## 5. O que não foi comprovado

- Feedback de pessoas reais sobre a Instituição: nenhum foi coletado. O teste de compreensão é um percurso cognitivo feito por agente.
- Material e HIG: não lidos (ver acima).
- Desempenho em aparelho: não medido nesta etapa.
