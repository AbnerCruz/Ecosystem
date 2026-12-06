# 13 — Mensagens Eco, autoria assistida e capabilities Lunet

**Status:** proposta documental para #1098; não é contrato publicado, aprovação de arquitetura, nem prova de execução. Direção de Mensagens foi aprovada pelo proprietário em #1095 comentário 7445443416. Governança externa e contratos compartilhados prevalecem.

## 1. Separação de responsabilidades

- **Lunet Hub** é dono de projetos, árvores de fontes, ferramentas/Studios, Framework, builds, jogos e estado de domínio Lunet. A pasta comum continua a autoridade dos arquivos do projeto.
- **Mensagens Eco** oferece conversa de humanos/agentes/grupos com autoridade e histórico únicos. Numa/Lunet não precisam manter um runtime de assistente completo, nem abrir Mai ou provisionar uma organização para conversar com uma sessão Eco autorizada.
- **Mai** organiza pessoas, agentes, missões, recursos, autoridade e orçamento; não é backend obrigatório do Lunet. SSO autentica a pessoa, mas nunca substitui autorização do recurso nem concede budget ilimitado.
- **Inferência, comunicação, organização e domínio Lunet** continuam fronteiras distintas. A conversa pode coordenar uma execução, mas capability Lunet valida audience, contexto, grant vigente, revisão do projeto, ação, cancelamento e autoria.
- O contrato comum vive em [17-Contratos](../../eco/17-Contratos.md): identidade/audience, mensagem/conversa, referência de recurso, capability, grant, artefato/blob, proveniência, estado/ack e Job quando aplicável. Não definir cópias locais de schema. IDs de capacidades abaixo são exemplos de domínio e permanecem **candidatos** até conformance e publicação.

## 2. Contrato funcional do projeto e resultado

### Criação
`lunet.project.create` deve criar um projeto novo a partir de template ou estrutura mínima versionada, em pasta/provider escolhido pelo usuário ou previamente autorizado. Entrada indica nome, template/profile, target e destino `ResourceRef`/workspace permitido; não aceita caminho físico arbitrário recebido do agente. Antes de criar: verificar grant que autoriza criação no destino e limites aplicáveis; em falha, não deixar projeto parcial. O criador humano continua dono por padrão. Se Mai/agent solicitou a criação, a identidade do solicitante e a autoria do conteúdo são proveniência; ownership organizacional, transferência e colaboração pertencem à autoridade do recurso e **não se presumem**.

### Alteração
Capabilities de leitura/outline, proposta de edição e aplicação de edição são distintas. Toda mudança usa revisão/hash base, diff revisável, cancelamento, desfazer e isolamento no projeto autorizado. Uma conversação não recebe o projeto inteiro por estar aberta: contexto explícito ou política prévia autoriza recursos mínimos e revogáveis.

### Build, testes e entrega
`lunet.build.*`, `lunet.test.run`, `lunet.run.headless`, `lunet.project.read`, `lunet.project.create` e leitura do registro de build são **superfícies lógicas propostas**, não APIs existentes. Sucesso de build precisa devolver uma referência resolvível (Blob/ResourceRef), tipo de artefato, tamanho/hash, revisão do projeto, versão da toolchain, target, diagnósticos, status de assinatura/verificação, licença/proveniência relevante e quem pode ler/retirar/compartilhar. `BuildRecord` é legível como recurso próprio. Não retorna apenas o caminho privado do worker nem diz “APK pronto” sem upload/commit verificado. APK/jogo não ganha confiança apenas por ser gerado.

Falhas tipadas incluem `FORBIDDEN`, `CONTEXT_MISMATCH`, `CONFLICT`, `UNAVAILABLE`, `CANCELLED`, `QUOTA`, `INVALID_INPUT`, `ARTIFACT_INCOMPLETE` e `HASH_MISMATCH`; estado anterior permanece recuperável. Publicação/assinatura/compra, redistribuição de asset, compartilhamento externo e mudança de ownership exigem autorização específica e política; não são herdados do grant de build.

## 3. Jornada exemplar — pedido de jogo em Mensagens

1. O criador abre Mensagens dentro do Lunet, escolhe pessoa/agente e pede, por exemplo, “crie um jogo de plataforma simples, teste e deixe o APK e as evidências no projeto”. Nenhum botão “conectar Mai” é necessário.
2. A tela mostra identidade e origem do agente. Se a sessão não existe, oferece entrada Eco; se não há rede ou agente, mantém projeto e trabalho local funcionais e declara a indisponibilidade.
3. O usuário seleciona ou autoriza uma pasta/projeto e as ações necessárias. A capability de criação verifica o grant de criação no destino. Um projeto novo permanece de propriedade do usuário por padrão; grant de organização Mai não o transfere.
4. O agente descobre capabilities disponíveis, cria/edita usando Framework e ferramentas Lunet autorizadas, e acompanha status, custo/modelo quando disponíveis, progresso real, cancelamento e bloqueios. Não utiliza SDK alternativo para simular resultado Lunet.
5. O agente pede build/teste; a IDE exibe execução e resultados reais. Cada diff pode ser revisado/desfeito; conflitos e cancelamento não sobrescrevem trabalho humano.
6. BuildRecord, APK, relatórios, logs limitados e capturas são salvos como recursos com origem/hash/direitos. Só após commit/verificação o chat os apresenta como anexos baixáveis/abertos pelo usuário.
7. O usuário instala/roda o jogo por ação local e decide publicação separadamente. Sem executor autorizado para alvo/ambiente necessário, o estado é `UNAVAILABLE`; não afirmar que teste ou screenshot foi feito.
8. Em outra sessão/dispositivo/Product, a conversa pode continuar se referência, sync, identidade e policy permitirem. Revogação interrompe chamadas futuras e acesso ainda não materializado; tratamento de cópias entregues segue política comum de retenção, sem apagar histórico divergente silenciosamente.

Esta jornada é um teste de composição geral para #1101, não rota hardcoded ou integração especial Mai↔Lunet.

## 4. Superfícies, continuidade e paridade

**Android:** preservar autoria mobile-first, entrada por toque/teclado próprio, seleção de pasta via SAF, estados do ciclo de vida e execução/build onde suportados. Contexto deve nomear recursos, não expor paths. Mensagem em streaming/previews não pode ocupar o teclado/viewport nem bloquear o editor. Alvos de toque, TalkBack, rotação e retomada são critérios futuros; nada nesta missão os declara validados.

**Desktop:** dossiê declara disponibilidade-alvo, mas o codebase/ROADMAP têm lacunas e níveis de maturidade distintos. Antes de alegar paridade, identificar cliente/host real, provider de pasta/execução, captura visual e cobertura de testes por OS. Não extrapolar experiência Android para desktop nem usar uma página web como substituto da IDE nativa.

**Observação visual consentida:** quando a tarefa requer usar um Studio/IDE real, a capability gráfica do executor precisa explicitar consentimento da sessão (janela, teclado, mouse/toque e duração), aplicação alvo, ações permitidas e botão/fim de revogação. Capturas periódicas ou acionadas por eventos são evidências vinculadas a sessão, plataforma, build, projeto/revisão e timestamp; só então podem ser enviadas a modelo visual autorizado para observação. Esta observação não prova entendimento nem resultado correto; o agente precisa relatar o que viu e associar conclusão a teste/artefato verificável. Sem sessão gráfica, permissão ou modelo visual, marcar bloqueado/`UNAVAILABLE`; nunca fabricar captura. Android, Android emulator e desktop têm evidências independentes.

**Standalone/local-first:** sem conta, rede, Hub ou Mai, usuário continua criando, abrindo, editando, construindo e executando o que a instalação suporta. Mensagens remota e colaboração ficam offline/indisponíveis; mensagens locais ou rascunhos não fingem sync. Históricos Eco já sincronizados continuam sob política definida em 17. Produto essencial e arquivos do projeto não dependem de serviço central.

**Compatibilidade funcional:** pode haver diferenças de toolchain, build target, sensores, GPU, touch, atalhos, storage provider e autorização do SO. Paridade significa capacidade declarada por plataforma, erro inteligível e recursos compartilhados interoperáveis, não equivalência falsa. Cada requisito traz matriz Android/desktop/standalone e prova separada.

## 5. Segurança e continuidade

Princípios: token com audience de cliente; não passar segredo entre apps; contexto mínimo; grants emitidos pela autoridade do recurso, ações explícitas, scope/revisão/expiração e revogação verificável; anexos/outputs são dados não confiáveis; prompts e artefatos não elevam privilégios; executor recebe payload mínimo e sandbox; proibição de segredos em logs; custo/limite apresentado conforme a autoridade de orçamento do grant/job/contexto (que pode ser Mai numa missão organizada nela, ou autoridade de Produto/Eco aplicável noutro fluxo); não presumir Mai obrigatória. O Hub Eco não é necessário ao loop local e não lê conteúdo privado por padrão.

Entrega de mensagem (`queued/sent/accepted/delivered/failed` conforme contrato comum) não é conclusão de missão. Estado do Job, ACK e artefato têm significado separado. Retentar só operações idempotentes; nonce/correlation ID ligam output a pedido e revisão sem duplicar conversa. Quando transporte remoto, provider e dono de executor não estão resolvidos, documentar como dependência/DP, não escolher servidor ou runtime aqui.

## 6. Evidência e limites

FATO observado na base que originou a auditoria #1101: IA existente atua no editor, com modos ensinar/fazer, ferramentas para arquivos/símbolos/compilar/assets/docs, checkpoint reversível e seleção de contexto; `LunetCapabilityHost.CreateDefault()` registrava somente `text.inspect`. Isso não demonstra a superfície de Mensagens Eco, `lunet.project.create`, criação em executor Mai, resposta de agente real, recurso persistente de APK/BuildRecord, migração cross-product, desktop equivalente ou captura visual real. Sem execução nesta missão, estes itens seguem **[lacuna]/[não testado]**.

Provas futuras (não executadas): A contrato e autorização/negação; B Host↔executor real em processos separados, falhas/revogação/cancelamento, artefato recuperável; C agente real cria/altera projeto e produz BuildRecord+APK referenciado, com pessoa revisando diff, e uma tarefa visual opera sessão gráfica autorizada, cria checkpoint real e o modelo visual autorizado o descreve; D observação humana em Android e desktop onde suportados. Screenshots exigem sessão gráfica real, timestamp, build/revisão, plataforma e checkpoint descritos; mock/render estático não prova execução visual. Android físico, Android emulator e desktop são classes de ambiente distintas. CI/headless não são uso visual real nem aparelho físico.

## 7. Fontes

- Ordem do proprietário: [#1095, comentário 7445443416](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416); extensão Lunet: [#1098, comentários 7445218454 e 7445448119](https://github.com/AbnerCruz/Ecosystem/issues/1098#issuecomment-7445448119).
- Estado prévio amostrado por revisor independente: [#1101 README / REV-007](../../eco/revisao-1095/README.md#L63), [composição Numa→Mai→Lunet→Fantasy](../../eco/revisao-1095/03-Jornadas-e-composicao.md).
- Evidência local a reconferir por SHA: [capacidades Lunet AI](../../../apps/lunet2d/src/Lunet.Ai/Knowledge/capacidades.md), [LunetCapabilityHost](../../../apps/lunet2d/src/Lunet.Android), [teste de capacidades](../../../apps/lunet2d/tests/Lunet.Tests/LunetAiCapabilitiesTests.cs), [teste da jornada de projeto](../../../apps/lunet2d/tests/Lunet.Tests/ProjectJourneyTests.cs).
- Pesquisa e feedback público independente resumidos em [03](03-Pesquisa-externa-e-comunidades.md); normas de licenças e distribuição em [07](07-Integracoes-seguranca-e-direitos.md) e referências primárias ali citadas.
