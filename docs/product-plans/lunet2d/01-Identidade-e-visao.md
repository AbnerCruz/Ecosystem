# 01 — Identidade, propósito e visão do produto concluído

## 1. Identidade (FATO + decisão do proprietário)
- **Direção vigente [main]:** no Hub do Eco, Lunet abre o **Lunet Hub**, "ambiente especializado de criação, descoberta, distribuição e consumo de jogos", para **criadores** e **jogadores**; foco 2D/2.5D mobile-first sem proibir outras capacidades; **não existe Lunet Engine separado**; a IDE é code-first; Framework independente; código é autoridade; Studio acelera sem esconder lógica ([14](../../eco/14-Lunet.md); ADD-0038 diz "Lunet Hub com IDE code-first, loja de assets, loja de jogos e launcher; sem Engine separado").
- **Estado técnico [main]:** componente `lunet2d` em `ecosystem.json:18` ("Ambiente de criação de jogos 2D"), pacote `io.lunet.studio` (ADR 0014 §1), versão `0.0.1-dev.1000628` (`apps/lunet2d/VERSION`), licença proprietária provisória (`apps/lunet2d/LICENSE.md`: jogos, código e assets do usuário pertencem ao usuário; jogo pode incorporar framework/runtime do processo oficial de build).
- **Mapeamento de nomes (18-Transicao):** Lunet (público) ↔ `lunet2d` (técnico) ↔ "Lunet IDE" (ADR 0014) ↔ "Lunet Hub" (Eco). "Lunet Engine": apenas conceito rejeitado/futuro (ADR 0014 §2; 14). Nomes públicos não alteram IDs, tags, pacotes ou assinatura (ADD-0038, 18). Divergência de rótulo é decisão pendente [DP-LUN-01](09-Confronto-e-decisoes.md).

## 2. Propósito (INFERÊNCIA ancorada em 14 e no código)
Permitir que uma pessoa **crie jogos de verdade no próprio aparelho** (hoje Android, depois desktop), com código C# como autoridade, e depois **descobrir, obter, publicar, instalar e jogar** jogos e assets com direitos e proveniência claros. Dois públicos:
- **Criador:** abre/cria projeto em pasta comum, programa, testa, usa Studios opcionais, importa assets licenciados, gera build verificável, publica.
- **Jogador:** descobre jogo, baixa com verificação, instala/atualiza/executa **sem IDE**, preserva saves.

O que já existe como propósito cumprido localmente [main]: IDE, Studios, build offline de APK de jogo (ver [02](02-Auditoria-interna.md)). O que não existe: tudo que depende de conta, catálogo, rede de distribuição e consumo por jogador (§4 de 02).

## 3. Visão do produto concluído (PROPOSTA; destino, não promessa)
Lunet Hub 1.0 é **offline-first no domínio essencial** (NN-003/023): sem conta Eco, sem Hub do Eco e sem rede, o criador abre projetos, programa, compila, executa, usa Studios e gera APK assinado; a conta/rede só são necessárias para loja, sync, colaboração e aquisição/publicação (ADD-0038).

Superfícies (14):
1. **Biblioteca/entrada do Lunet Hub:** projetos locais (por GameId), jogos instalados, assets adquiridos, atualizações; abrir IDE ou jogar.
2. **IDE:** projetos em pasta, Explorer, abas, editor com teclado próprio, compilação Roslyn, execução/preview em GPU, diagnóstico, **debug**, **testes e profiling**, IA, Studios (arte, geometria, animação, shader, UI, dados, áudio), publicação. Source↔Visual preserva semântica (SPEC §13).
3. **Asset Store:** descoberta, filtros, prévia, licença, versão, dependências, compatibilidade, aquisição e instalação **em projeto autorizado**.
4. **Game Store:** listagem, requisitos, autoria, licença, versões, moderação; **fonte privada por padrão**; publicar não concede código nem assets.
5. **Launcher:** biblioteca de jogos, download verificado, instalação, atualização, execução, saves; jogador sem IDE.

**Jogos como produtos** (pedido desta frente): cada jogo publicado é um produto com identidade estável (GameId/PackageId), versões, requisitos, direitos (licença do jogo e **ledger de proveniência dos assets nele embutidos**), build verificável (hash, toolchain, revisão de origem), assinatura por chave do criador, entitlement do jogador e saves versionados por schema. Detalhe em [05](05-Dominio-e-estados.md) e [07](07-Integracoes-seguranca-e-direitos.md).

**Consumo por Mai:** agentes da Mai descobrem e invocam **capabilities** do Lunet (projeto, assets autorizados, edição de fonte, compilar, testar, executar, build), sob grants, sem dependência direta (NN-002/NN-007) e sem alegar execução quando não houver executor ([14](../../eco/14-Lunet.md) LUN-E06; [07](07-Integracoes-seguranca-e-direitos.md) §3).

## 4. Não objetivos (herdados e reafirmados)
- Lunet Engine como app/artefato (ADR 0014; 14).
- Reintroduzir `Mode2D/Mode3D`, ECS ou árvore de cenas obrigatória (ADR 0014 §3): a especialização é de experiência, não de capacidade.
- Decidir **modelo comercial, pagamento, assinatura, execução de jogos de terceiros ou toolchain remota sem provas** (14 proíbe); este dossiê só **registra alternativas e provas necessárias**.
- SPEC §14 continua sendo o requisito local vigente para plugins. A implementação de plugins está fora desta missão documental; DP-LUN-08 em [09](09-Confronto-e-decisoes.md) propõe adiamento até segundo consumidor real e modelo de permissões aprovado, mas não revoga nem resolve o requisito. Nenhuma capacidade de plugin é afirmada como implementada.
- Subordinar Framework ao Hub, ou criar dependência Lunet↔Numa/Mai/Fantasy/Urbe (NN-002).
- Renomear pacote, caminhos, tags ou assinatura por efeito de marca (ADD-0038, 18).

## 5. Critério de produto concluído (alto nível; detalhado em [10](10-Especificacao-de-requisitos.md))
Os aceites **LUN-E01..E08** de 14 satisfeitos pelos requisitos LUN-R** com prova até o nível exigido em cada um, **sem** declarar DEVICE: o que depender de aparelho é registrado como `known_issues` (ADD-0035), nunca como verificação humana pendente.
