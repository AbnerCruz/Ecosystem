# 01 — Identidade, visão do produto concluído, UX e jornadas

## 1. Identidade e propósito

**FATO [main]:** [`16-Fantasy`](../../eco/16-Fantasy.md) define Fantasy como produto legítimo para RPG de mesa, solo e compartilhado, humanos e agentes, com autoria de campanhas e regras extensíveis; "não é demo de SDK". ADD-0038 registra Fantasy como mapeamento público de `tabletop-rpg`. O SPEC local (`apps/tabletop-rpg/SPEC.md` §1) define "plataforma completa para RPG de mesa em que humanos e agentes de IA ocupam assentos", solo como modo principal. As invariantes locais RPG-I01..I10 (`apps/tabletop-rpg/AGENTS.md`) estão em vigor.

**Propósito (PROPOSTA, consistente com 16):** permitir que uma pessoa crie ou jogue campanhas de RPG com a sua própria mesa, composta de humanos e agentes, em que um motor determinístico e confiável decide o que acontece (regras, dados, estado), e a IA contribui com personagem, narração e mundo sem ser autoridade de regras nem ver o que a sua personagem não sabe.

**Pilares (INFERÊNCIA a partir de 16 + SPEC):**
1. **Motor é a autoridade** (RPG-I01): modelo propõe, runtime valida e executa.
2. **Segredo é estrutural** (RPG-I02/I03, FAN-E04): verdade do mundo, conhecimento e memória são registros distintos; o que não é autorizado nunca chega ao cliente, à API, ao cache, à busca, à IA nem ao export.
3. **Regras são dado e conteúdo, não só código** (RPG-I06, FAN-E01): sistemas próprios e homebrew sem programar; SRD/ORC como conteúdo com proveniência.
4. **Solo-first, multiplayer-ready** (RPG-I07 em tensão com FAN-E02, ver DP-FAN-01).
5. **Custo da IA é do usuário, sem teto financeiro obrigatório** (AGENTS §1.3; PR #523 [candidata]), mas sempre visível e nunca presumido grátis.
6. **Independência** (NN-002/003/023): funciona sem Hub, sem Numa/Lunet/Mai; integra por capability/contrato.

**Não-objetivos (PROPOSTA):** não fixar D&D nem outro sistema comercial; não copiar conteúdo comercial; não ser engine de jogos (isso é Lunet); não prometer multiplayer antes de autoridade remota provada; não oferecer Mestre IA que "invente" rolagens; não substituir um produto de voz/vídeo.

## 2. Visão do produto concluído (PROPOSTA; autoridade de escopo é o ROADMAP do produto)

Mestre cria campanha, escolhe/constrói sistema (ruleset), mundo, personagens; convida participantes Eco; atribui papéis e visibilidade; prepara cenas, mapas e handouts; inicia sessão; narra, rola dados, resolve ações; salva. Jogador aceita convite, cria ou assume ficha, vê só o autorizado, joga e acompanha progresso. Sessão pausa e retoma; campanha sobrevive a sessões. Solo funciona 100% local; compartilhado depende de autoridade remota. Agentes (Player Agent, Mestre IA, NPC, Director) ocupam assentos por configuração. Export/import/restore por papel, versionados. Registro e distribuição Eco sem mudança nos outros produtos. UX mobile/desktop acessível e performática.

Estado atual relativo à visão: ver [02](02-Auditoria-interna.md) (núcleo solo headless com persistência e adaptadores de IA; ausentes: ruleset-como-dado, projeção de eventos por audiência, identidade/conta, rede, mapas, UI integrada, provedor real).

## 3. Jornadas (PROPOSTA; níveis de prova em [07](07-Requisitos.md))

| Jornada | Passos normais | Falhas a especificar |
|---|---|---|
| J1 Solo com companheiros e Mestre IA (FAN-E03) | Escolher início rápido/campanha → personagem → sessão; turnos humano e agentes; Mestre IA propõe narração/revelação/rolagem; jogador aprova conforme política; salvar/retomar | provedor indisponível/sem crédito: turno do agente pausa sem perder estado; proposta obsoleta recusada; saída inválida de modelo não muta; custo desconhecido mostrado como desconhecido |
| J2 Mestre humano prepara e conduz | Criar campanha, ruleset, cena, fatos secretos, NPC; revelar fato a um personagem; nota privada | vazamento por export/log/busca = defeito crítico; edição simultânea de mestre em dois dispositivos |
| J3 Mestre + 2 jogadores remotos (FAN-E02) | Convite → conta Eco → aceitar → assumir ficha → sessão Android/desktop; ação com idempotency key; reconexão por snapshot + delta | perda de ACK reenvia sem duplicar; versão incompatível recusada; convite expirado/revogado; jogador desconectado em combate |
| J4 Regras próprias (FAN-E01) | Definir atributos, dados, ações, efeitos e restrições em editor declarativo; validar; usar na sessão; versão do ruleset fixada na campanha | ruleset inválido recusado com diagnóstico; atualização de ruleset em campanha viva exige migração explícita |
| J5 Derivar regras de projeto Lunet (FAN-E05) | Selecionar projeto Lunet autorizado → adaptar por autoria → validar → preservar origem/direitos | grant revogado; direitos incompatíveis; derivação sem conversor fixo (decisão do 14-Lunet/LUN-E07) |
| J6 Export/import/restore (FAN-E06) | Exportar campanha completa (mestre) ou visão do jogador; importar em novo dispositivo; restaurar backup | schema futuro recusado; checksum divergente; export de jogador não contém segredos |
| J7 Agente Eco externo (composição opcional) | Um agente elegível pode solicitar operação do domínio Fantasy somente por capability publicada e autorizada, se tal interface existir; Fantasy valida e persiste pelo motor | Não é integração Mai↔Fantasy mandatada nem requisito de Mai; ausência de capability/grant vira indisponibilidade explícita. Ver 17-Contratos; teste após contrato e consumidor reais |
| J8 Acessibilidade e mobile (FAN-E08) | Jogar com leitor de tela, texto grande, alvo de toque adequado, uso offline | sem evidência de aparelho; **nunca alegar DEVICE** |

## 4. UX e acessibilidade (PROPOSTA; estado: [lacuna])

- **FATO [main]:** não há UI de produto na main; `apps/tabletop-rpg` tem apenas Core/Persistence/ModelGateway/PlayerAgent/GameMaster/Director (ver [02](02-Auditoria-interna.md)). O app Android do PR #528 é [candidata] e tem "sem testes de UI, sem DEVICE" pelo próprio PR.
- **PROPOSTA:** a mesa mobile é *context-driven*: a tela mostra a cena, o que o personagem sabe, seu turno e ações disponíveis; ficha e inventário a um toque; rolagens com histórico legível (resultado real do motor, fórmula e modificadores); segredo nunca renderizado fora da visão autorizada.
- **Acessibilidade:** rótulos semânticos para leitor de tela, alvo de toque mínimo, contraste e texto escalável, nenhuma informação só por cor, sem dependência de áudio, tempos de reação configuráveis em turnos de agentes. Seguir [contrato de design global v2](../../design/linguagem-visual.md) (AGENTS §1.4): papéis semânticos, estados, acessibilidade, adaptação, evidência. Identidade visual própria de Fantasy; não copiar o Lunet.
- **Honestidade de IA na UX:** indicar quais assentos são agentes, qual provedor/modelo foi usado, custo/uso por turno ("desconhecido" quando for), e o que é enviado ao provedor (ver [05](05-Arquitetura-dados-integracoes-e-seguranca.md) §6).
- **Estudo de UX com mestres reais:** [lacuna] (nenhum feito; nível D).
