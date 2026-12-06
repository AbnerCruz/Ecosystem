# 08 — Requisitos, testes e evidências

## 1. Convenções
**Métodos de prova:** **A** headless/roteirizado (testes unitários/contrato, fixtures); **B** servidor/processo real (IdP, Serviço Eco, instalador/processo real sem aparelho); **C** IA real ou uso real (exercício do fluxo completo por pessoa/agente); **D** humano/aparelho. Conforme ADD-0035/NN-017: nenhum requisito é marcado concluído por A/B quando depende de D, e D **não** vira pendência bloqueante; o que não foi provado no aparelho entra em `known_issues`. **Estado:** `[main]` implementado e lido; `[teste-declarado]` teste existe, não executado; `[candidata]`; `[lacuna]`. Todos os testes abaixo são para executar; nenhum foi executado nesta missão (sem .NET SDK).

**Rastreio de origem:** HUB-01..10 = [proposals/05-Hub](../../proposals/eco-foundation/05-Hub.md) (candidato); HUB-11..15 = [12-Hub](../../eco/12-Hub.md) §"Aceites HUB-11–15", individualizados aqui por ordem: **HUB-11** jornada instalação/login/abrir/retomar; **HUB-12** funcionamento independente do Hub; **HUB-13** autenticação e revogação seguras; **HUB-14** falhas e recuperação sem perda; **HUB-15** mesma conta e recursos em Android e desktop; o sexto item "UX sem painel de CI" é tratado como parte de HUB-09 (HUB-R28) — a numeração é **inferência** (12-Hub lista seis aceites para cinco IDs) e deve ser confirmada (C12).

## 2. Matriz de requisitos

| ID | Requisito (comportamento normal) | Falhas esperadas | Origem | Depende de | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|---|
| HUB-R01 | Biblioteca lista os produtos do Eco (Numa, Lunet, Mai, Fantasy) com estado real, versão e compatibilidade | produto desconhecido/indisponível: estado explícito, nunca simulado | HUB-02 | R10, R29, R30 | cada produto mostra um dos 10 estados de app | A, D | [lacuna] (hoje lista todos os `product`, `EcosystemReader.cs:16`) |
| HUB-R02 | Catálogo em cache com idade; funciona sem rede | cache corrompido/ausente: mensagem e retry; nunca sobrescrever bom com vazio | HUB-08, HUB-01 | R10 | offline mostra cache sinalizado e apps locais | A | [main] parcial (`SnapshotPolicy`, `Datum`) [teste-declarado] |
| HUB-R03 | Cartão do Lunet abre o Lunet Hub; o Hub do Eco não lista jogos/assets | Lunet não instalado: oferecer instalar | HUB-02, DP-03 | R16 | nenhuma superfície de loja no Hub do Eco | A, D | [candidata] |
| HUB-R04 | Entrar/criar conta Eco em fluxo nativo OIDC/PKCE, sem senha no app; a sessão autentica apenas para sua audience | IdP indisponível, usuário cancela, redirect inválido, `state` divergente; SSO nunca ignora autorização do domínio | HUB-01, direção de Mensagens Eco | IdP/identidade (DP-04, ADR); authorization/grants por domínio | login completo; token ausente de URL/log; recurso sem grant segue negado | B, D | [lacuna] |
| HUB-R05 | Modo sem conta: catálogo, instalação e abertura por canal independente | rede/conta indisponíveis: operações online bloqueadas com explicação | HUB-01, HUB-08, HUB-12 | R26 | produtos instalam e abrem sem login | A, B | [lacuna] |
| HUB-R06 | Passagem ao produto com referência opaca; cada cliente obtém sessão com sua audience e domínio revalida grants | token de produto A apresentado a B: rejeitado; SSO presente sem grant: negado | HUB-04, HUB-13; direção de Mensagens Eco | R04, autoridade do domínio | E-01 e E-07 de proposals/10; recusa comprovada sem vazar recurso | B | [lacuna] |
| HUB-R07 | Perfil, sessões, dispositivos; revogar dispositivo; trocar conta sem mesclar | offline: revogação local pendente; token revogado falha no uso seguinte | HUB-06, HUB-13 | R04 | contas isoladas; revogação efetiva | B | [lacuna] |
| HUB-R08 | Dispositivo novo: entrar, restaurar biblioteca, instalar produto, escolher recursos offline | transferência parcial: progresso real e retomada | HUB-05, HUB-11 | R04, R12 | biblioteca restaurada sem repetir configuração manual | B, C | [lacuna] |
| HUB-R09 | Detalhes do produto: descrição, versão/canal, requisitos, notas, tamanho | notas inválidas: sem executar HTML; truncar com aviso | HUB-02 | R10 | detalhes coerentes com o catálogo | A | [main] parcial (Markdig, `ReleaseNotes`) [teste-declarado] |
| HUB-R10 | Catálogo assinado (produto/versão/plataforma/artefato) verificado antes de uso, com fallback GitHub pinado | assinatura inválida/expirada: rejeitar; fonte indisponível: cache | HUB-03, 17 | DP-04 | adulterar catálogo → rejeitado | A, B | [lacuna] (hoje sem assinatura) |
| HUB-R11 | Estado de aplicação derivado de SO + catálogo (instalado, atualização, incompatível) | versão instalada desconhecida: estado explícito | HUB-02 | R10 | tabela de estados completa | A | [main] parcial (versão desconhecida; sem detecção de update) |
| HUB-R12 | Download retomável, progresso real, fila; limite derivado de espaço livre e explicado | rede cai, disco cheio, cancelar: limpar parcial, retomar | HUB-03 | — | E-04 de proposals/10 | A, B | [main] parcial (sem retomada, 128 MiB, uma por vez) [teste-declarado] (19+10) |
| HUB-R13 | Verificar SHA-256 e assinatura/pin de pacote antes de instalar | divergência: recusar e apagar | HUB-03, HUB-11 | R10, R21 | `InstallationPolicy` nega adulterado/incompatível | A | [main] parcial (Android/Lunet) [teste-declarado] 20 |
| HUB-R14 | Instalação via instalador do SO com consentimento; resultado confirmado; desinstalar explica efeito | usuário nega, permissão revogada, falha SO | HUB-03, J9 | R13 | "instalado" só após confirmação | A, D | [main] parcial (Android) |
| HUB-R15 | Detectar atualização; atualizar preservando dados, sem downgrade nem troca de assinante | assinante incompatível ou versão anterior: bloquear | HUB-03 | R10, R13 | E-10, E-11 | A, B, D | [main] parcial (bloqueios sim; detecção não) |
| HUB-R16 | Abrir produto nativo ou deep link autorizado | recurso sem grant: negar sem vazar | HUB-04 | R06 | link inválido não abre | A | [main] parcial (launch do Lunet) |
| HUB-R17 | Retornar ao Hub não fecha o trabalho do produto | produto morto: informar | HUB-04 | R16 | estado do produto preservado | C, D | [lacuna] |
| HUB-R18 | Status de sync por produto é projeção identificada por origem, idade e revisão persistida pelo domínio; Hub não sincroniza nem arbitra conflitos | ACK perdido/antigo: não anunciar sucesso; conflito preserva versões; serviço indisponível: estado desconhecido, sem sucesso inferido | HUB-05 | Sync (17); dono do contrato/transporte precisa ser designado | E-02, E-03; provar que Hub não inventa ACK nem transforma notificação em autoridade | B | [lacuna] |
| HUB-R19 | Preferências comuns × por dispositivo | conflito de preferência: última revisão confirmada com aviso | HUB-05 | R04 | separação visível | A | [lacuna] |
| HUB-R20 | Exportar dados da conta e solicitar exclusão; logout explica dados locais | exclusão pendente: estado claro | HUB-06 | R04, política (L13) | export contém a conta, sem dados de terceiros | B | [lacuna] |
| HUB-R21 | Chave de assinatura de produção, rotação e pin no catálogo | rotação não aprovada: bloquear atualização e explicar | HUB-03 | DP-06 (extreme) | atualização com rotação simulada passa/ falha conforme política | A, B | [lacuna] |
| HUB-R22 | Reautenticação por risco; conta comum separada de administrador; sem acesso amplo em nome do usuário | falha de reauth: operação negada | HUB-10, HUB-13 | R04 | ação sensível exige reauth | B | [lacuna] |
| HUB-R23 | Convites: exibir origem e papel solicitado com conteúdo mínimo; aceitar/rejeitar chama o domínio que concede; confirmar conta destinatária | expirado, revogado, domínio offline ou conta divergente; sem vazar recurso nem conceder pelo Hub | HUB-07 | Invitation (17); formato de deep link ainda é lacuna REV-018 | E do convite em 12-Hub; provar que autoridade e membership continuam no domínio | B | [lacuna] |
| HUB-R24 | UX acessível (leitor de tela, teclado, foco, contraste, fonte), adaptável Android/desktop, rede lenta | texto cortado, foco perdido | HUB-09 | linguagem v2 | checklist §9 + capturas | A (lint/semântica), D | [lacuna] |
| HUB-R25 | Falhas e recuperação sem perda de dados do usuário; diagnóstico acionável | falha de inicialização: tela acionável, não hash opaco | HUB-14, HUB-11 | — | recuperar de falha de cada etapa | A, B | [main] parcial (`HubStartupDiagnostic`, HUB-204/205 DEVICE não alegado) [teste-declarado] 3 |
| HUB-R26 | Independência: Hub, Mai, mensageria, inteligência compartilhada ou rede indisponíveis; cada produto conserva seu domínio essencial local e instala por canal independente | Hub/Mai removido, sem rede ou sem runtime remoto: produto ainda abre/edita/salva/joga localmente; colaboração remota fica explicitamente indisponível | HUB-12, NN-003/023; direção de Mensagens Eco | produto define domínio essencial e mecanismo local; prova própria de cada um | E-09; teste standalone por produto e cenários de indisponibilidade sem dependência de Hub/Mai | A, B, D | [main] parcial (matriz ARCH; prova técnica atual não reafirmada) |
| HUB-R27 | Mesma conta e recursos autorizados em Android e desktop | plataforma sem instalador: indisponível explícito | HUB-15 | DP-07 | mesma biblioteca nos dois | B, D | [lacuna] |
| HUB-R28 | Nenhum CI/PR/decisão/branch/log de desenvolvimento na navegação de usuário | — | HUB-09, 12-Hub | DP-01/02 | varredura de strings/telas | A | [lacuna] (hoje presente, `HubScreen.cs:24-33`) |
| HUB-R29 | Mapa produto público→ID técnico→prefixo de tag vem do catálogo, não derivado do id | tag fora do mapa: ignorar e relatar | HUB-02, H1 | DP-05 | releases `urbe-csharp-v…` aparecem para Numa | A | [lacuna] (provável defeito, H1) |
| HUB-R30 | Catálogo exibe só produtos selecionados do Eco; `ecosystem-ai`, `math-authoring`, `atlas-forge` fora | produto novo: entrada explícita no catálogo | HUB-02, 18 | DP-05 | lista = seleção | A | [lacuna] |
| HUB-R31 | Telemetria mínima e opt-in; sem conteúdo dos produtos | recusa: nada coletado | HUB-06, privacidade | L13 | inspeção de payload | B | [lacuna] |
| HUB-R32 | Fiscalização: nenhum produto declara Hub/Serviço Eco como obrigatório do fluxo essencial | violação: CI falha | NN-003/023 | DP-07 | CHK novo reprova caso sintético | A | [lacuna] |
| HUB-R33 | Migração do Hub atual preservando atualização (pacote/assinante) e descartando só cache | assinante diferente: atualização falha — evitar | DP-08 | DP-08 | atualização dev.N→nova passa | B, D | [lacuna] |
| HUB-R34 | Host/Grants locais: negar por padrão, revogar, uma chamada/sessão (reuso do atual) | peer não confiável: negar | NN-016 | — | testes atuais | A | [main] [teste-declarado] 25+13 |
| HUB-R35 | Desempenho: metas medidas em aparelho de referência (abrir, listar, baixar, memória) | regressão: falha de gate | HUB-09 | baseline | números medidos publicados | A (microbench), D | [lacuna] |
| HUB-R36 | Continuidade de conversa, se descoberta/entrada vier a ser responsabilidade do Hub: entregar referência opaca ao produto destino; histórico e estado canônicos pertencem ao contrato compartilhado; Hub não exige Mai nem mantém cópia paralela | grant/revisão revogada, audience ou destino inválido, rede/serviço ausente: bloquear continuidade com razão clara; não mostrar cache divergente como histórico atual | direção aprovada de Mensagens Eco (#1095 comentário 7445443416), NN-001/003/006/007 | decisão do contrato e dono único de Mensagens; pesquisa de UX antes de qualquer caixa de entrada | teste documental reconstitui continuidade autorizada entre produtos e recusa por grant revogado; standalone continua disponível | B, D | [lacuna; contrato e UX em aberto] |

## 3. Testes e evidências existentes (todos [teste-declarado], não executados)
| Área | Testes (contagem de `[Fact]/[Theory]`) | Cobre |
|---|---|---|
| Leitura/estado | HubLoader 15, EcosystemReader 9, GitHubReader 18, SnapshotPolicy 5, Datum 3 | R02, R09 parcial |
| Catálogo de releases | DistributionReader 6, ReleaseHistory 9, ReleaseNotes 10, ArtifactCatalog 4 | R09, R11 parcial; **não** cobre tags `urbe-csharp-v` |
| Download | ArtifactDownload 19, ArtifactTransferSession 10 | R12 parcial |
| Instalação | InstallationPolicy 20 | R13–R15 parcial |
| Host/IPC | LocalCapabilityHost 25, AuthenticatedHostGateway 13, HostApiConformance 1, TextInspectionContract 2 | R34 |
| Painel dev | Timeline 13, HubScreen 20 | R28 (inverso: protegem o que deve sair da UX) |
| Inicialização | HubStartupDiagnostic 3 | R25 parcial |
Total declarado: **205** atributos em 19 arquivos; **Hub.Android sem testes**. Evidência histórica de DEVICE: `docs/validation/hub/hub-v0.0.1-dev.{2,3,4,6,7}.json`, `docs/validation/P4-4-device-gate.md`, `P5-4-binder-ipc.md`, `P5-7-capability-runtime-gate.md` — registros do proprietário em outras versões; **não** são reafirmados para a main atual (NN-017).
**Baseline não executada:** CI do Hub (`hub-ci.yml`), job `android` e check de consistência não foram consultados neste estado; **[lacuna] L9**.

## 4. Provas isoladas candidatas pré-G2 (T2 de 18; exigem autorização; fora do produto)
1. Teste de H1 (nível A) — pode ser feito sem código de produção como teste isolado em branch própria.
2. SSO nativo PKCE com IdP de teste (nível B) — Qnax **não** é instalada.
3. Download retomável sobre servidor HTTP real com `Range` (B).
4. Assinatura de catálogo e rotação de pin (A/B).
5. Prova de standalone de Numa/Lunet sem Hub e sem rede (A/B/D conforme produto).
