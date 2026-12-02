# ADR 0014 — Lunet IDE como produto; Lunet Engine só como conceito futuro; especialização 2D/2.5D sobre fundação espacial

**Data:** 2026-11-29 (registrado em 2026-12-02)
**Estado:** **Aceito** — ordem do proprietário no PR #1074 (comentário de 29/11/2026, "incorporar diretrizes Lunet IDE / Lunet Engine neste PR"), com o relatório [`lunet-ide-engine-delimitacao-2026-11-29.md`](../research/lunet-ide-engine-delimitacao-2026-11-29.md) (commit `78dba0b`). Missão LUNET-547/548.
**Complementa:** [ADR 0007](0007-framework-ide-studio-code-first.md). **Substitui:** o princípio "2D only" da SPEC §2.

## Contexto

A SPEC definia o Lunet como exclusivamente 2D e admitia "Engine" como nome conceitual de Framework + Runtime. A missão LUNET-547/548 entregou uma fundação gráfica geral (wgpu/Vulkan, buffers, pipelines, WGSL, profundidade, stencil, instancing, compute, GLB estático). O proprietário decidiu separar a identidade do produto atual (IDE code-first) de um futuro produto orientado à composição de mundos.

## Decisão

1. **Lunet IDE** é o único produto atual: IDE especializada no Framework C#, com Studios auxiliares opcionais e agnósticos. Package `io.lunet.studio`, assinatura e projetos existentes não mudam.
2. **Lunet Engine** é apenas um conceito futuro (editor de cenas, hierarquia, inspector de composição, viewport do mundo). **Não existe** app, csproj, namespace, pacote, diretório, manifesto, release, roadmap operacional ou contrato para ele. Framework e Runtime nunca dependem dele.
3. **Especializar a experiência, não restringir a capacidade:** o Lunet é especializado em 2D e 2.5D; a fundação gráfica é dimensionalmente agnóstica e o usuário pode fazer aplicações totalmente 3D, pipelines próprios e abstrações próprias. Não há `Mode2D/Mode3D`, `Scene3D`, ECS, árvore de cenas ou componentes obrigatórios. O código é a autoridade.
4. **Fora do escopo atual:** animação esquelética 3D, morph targets e editor de rigging. O importador GLB estático identifica skins e animações explicitamente (sem perda silenciosa), e os buffers ficam acessíveis para implementações do usuário ou externas.
5. As diretrizes L01–L16 do relatório são lidas como interpretação desta decisão sob o MANIFEST; não são regras concorrentes.

## Consequências

- SPEC §1, §2 e §13 reconciliadas no mesmo PR; ADR 0007 aponta para este ADR.
- Nenhum artefato do Engine é criado. A verificação é estrutural: nenhum projeto, namespace ou pacote com "Engine" foi adicionado (o teste de arquitetura existente sobre dependências do Framework continua valendo).
- Não promete capacidade não verificada: o estado real (backends, aparelhos, limites de shader/modelo) fica no relatório de implementação da missão.
