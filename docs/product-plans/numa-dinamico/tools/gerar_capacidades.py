#!/usr/bin/env python3
"""Gera estudo/capacidades.json e estudo/E1-capacidades.md (entregável E1).

Cada capacidade agrupa as fontes do protótipo (ids CST das Consolidações 2.5/2.6 e UC do ROADMAP C#)
e as do mandato/dossiê. Campos:
  estado    estado observado no protótipo: existente | incompleta | desejada | rejeitada | congelada | legada | incerta
  destino   incorporar (escopo do Numa 1.0) | processo (regra de engenharia/qualidade, não feature)
            | rejeitado (fora do produto por decisão registrada) | historico (decisão só do protótipo, superada)
  marco     marco do plano 1.0 (M1..M15) quando o destino é incorporar/processo
  aceite    id do teste de aceite do Numa 1.0 (ACE-<cap>), a implementar no marco
A tabela abaixo é a fonte; o JSON e o MD são gerados (não editar à mão).
"""
import json, re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[4]
EST = ROOT / 'docs/product-plans/numa-dinamico/estudo'


def r(a, b, prefix='CST'):
    return [f'{prefix}-{i:03d}' if prefix == 'CST' else f'{prefix}-{i}' for i in range(a, b + 1)]


def cst(*ns):
    return [f'CST-{n:03d}' for n in ns]


def uc(*ns):
    return [f'UC-{n}' for n in ns]


# (id, nome, estado, destino, marco, fontes, observação)
CAPS = [
    # --- Processo e qualidade (M13/M15) ---
    ('CAP-001', 'Requisitos consolidados numa referência única e verificável', 'existente', 'processo', 'G1',
     cst(1, 2, 131, 3, 109) + uc(1, 2, 28), 'Vira o próprio inventário E1 e a matriz requisito→teste do Numa.'),
    ('CAP-002', 'Diagnóstico sem conteúdo privado; retenção e controle do usuário', 'incompleta', 'incorporar', 'M13',
     cst(97), 'Registro de erros local, sem texto de notas/prompts por padrão.'),
    ('CAP-003', 'Orçamentos de desempenho medidos (abertura, edição, busca, import, vaults grandes)', 'incompleta', 'incorporar', 'M13',
     cst(114, 137, 99, 181) + uc(48, 60, 65, 78), 'Harness de desempenho com números do emulador declarados como estimativa.'),
    ('CAP-004', 'Testes de regressão e combinação de recursos (bugs cruzados)', 'incompleta', 'processo', 'M13',
     cst(101, 102, 195, 192), 'Cenários combinados no executor de cenários.'),
    ('CAP-005', 'Release por entregas verificadas, com lista do que entrou e do que ficou', 'existente', 'processo', 'M15',
     cst(110, 139, 125) + uc(24, 25, 27, 91), 'Numa: só a release 1.0 (decisão do proprietário); artefatos de CI por PR.'),
    ('CAP-006', 'Validação humana por superfície e no aparelho', 'incompleta', 'processo', 'M15',
     cst(100, 222, 246) + uc(29), 'ADD-0035: sem etapa de validação no aparelho; emulador/simulador declarados como tais; sem moto g32 disponível.'),
    # --- Vault e dados (M1/M4) ---
    ('CAP-010', 'Ciclo de vida de arquivos seguro: criar, salvar, renomear, mover, excluir, restaurar, reabrir', 'existente', 'incorporar', 'M1',
     cst(4, 7) + uc(3, 9, 10), 'Gravação atômica verificada; nunca anunciar sucesso antes de confirmar.'),
    ('CAP-011', 'Conflito com alteração externa sem sobrescrever em silêncio', 'incompleta', 'incorporar', 'M4',
     cst(5), 'Revisão esperada no pipeline de operações.'),
    ('CAP-012', 'Lixeira, histórico e backup com recuperação após fechamento inesperado', 'existente', 'incorporar', 'M4',
     cst(6, 144), 'Journal + histórico por operação; rascunhos recuperáveis.'),
    ('CAP-013', 'Exportar/importar vault (ZIP + manifesto)', 'existente', 'incorporar', 'M4',
     uc(11), ''),
    ('CAP-014', 'Transição sem migração de metadados do protótipo; leitura das notas comuns', 'existente', 'incorporar', 'M4',
     uc(26, 30, 31, 32, 6) + cst(157), 'Decisão 7 do proprietário: o Numa abre a mesma pasta, ignora pastas ocultas e não migra metadados.'),
    # --- Estabilidade e ciclo de vida (M1/M13) ---
    ('CAP-020', 'Sem travamentos (ANR) ao abrir, alternar superfícies, editar e acompanhar conversas longas', 'incompleta', 'incorporar', 'M13',
     cst(11, 148, 112, 111, 244) + uc(77), 'UI nunca bloqueada; trabalho pesado fora da thread de UI; watchdog de travamento.'),
    ('CAP-021', 'Voltar do Android percorre a navegação e fecha a interação atual primeiro', 'incompleta', 'incorporar', 'M13',
     cst(10) + uc(37), ''),
    ('CAP-022', 'Continuidade ao minimizar/voltar e recuperação após morte do processo', 'incompleta', 'incorporar', 'M13',
     cst(13), ''),
    ('CAP-023', 'Abertura instantânea na última nota; configuração inicial guiada', 'existente', 'incorporar', 'M4',
     cst(104) + uc(58, 59, 78, 22), ''),
    # --- Editor (M1/M7) ---
    ('CAP-030', 'Cursor, toque duplo, seleção e alças; rolar não seleciona nem abre teclado', 'incompleta', 'incorporar', 'M1',
     cst(15) + uc(73, 75, 76), 'Regras R1–R8 do editor Avalonia.'),
    ('CAP-031', 'Teclado abre de forma confiável e preserva o ponto de edição; sem pulos de rolagem', 'incompleta', 'incorporar', 'M1',
     cst(16, 17) + uc(57, 74), ''),
    ('CAP-032', 'Barra de formatação junto ao teclado, estado correto, Visual e Fonte', 'existente', 'incorporar', 'M7',
     cst(18, 19), ''),
    ('CAP-033', 'Código inline e blocos de código; realce; prévia HTML ao vivo', 'existente', 'incorporar', 'M7',
     cst(20, 141), ''),
    ('CAP-034', 'Criar nota pelo editor e por link inexistente', 'existente', 'incorporar', 'M4',
     cst(21), ''),
    ('CAP-035', 'Comentários em trechos e tags estilizadas (sintaxe .md)', 'existente', 'incorporar', 'M7',
     cst(22, 24) + uc(43, 49), ''),
    ('CAP-036', 'Painel fixado (pin) com rolagem independente', 'existente', 'incorporar', 'M7',
     cst(23) + uc(39), ''),
    ('CAP-037', 'Horário da última edição por bloco', 'existente', 'incorporar', 'M7',
     cst(25), ''),
    ('CAP-038', 'Contêineres aninháveis preservados nas saídas', 'existente', 'incorporar', 'M7',
     cst(26), ''),
    ('CAP-039', 'Legibilidade, salvar/sair rápido, fórmulas sem corte, numeração de linhas', 'incompleta', 'incorporar', 'M7',
     cst(128, 129, 142, 147), ''),
    ('CAP-040', 'Fluxo de escrita protegido: nada interrompe quem escreve; sem perda de texto', 'incompleta', 'incorporar', 'M1',
     uc(61, 55, 37, 18) + cst(143), 'Rascunho persistido continuamente; nenhum modal durante a escrita.'),
    ('CAP-041', 'Operações semânticas de edição compartilhadas por usuário, agentes e plugins', 'desejada', 'incorporar', 'M1',
     cst(224, 154, 205), 'Núcleo do Numa: um único pipeline de operações (dossiê 09).'),
    # --- Autoria da IA (M11) ---
    ('CAP-050', 'Selos de autoria IA × humano por bloco, protegidos e discretos', 'existente', 'incorporar', 'M11',
     r(27, 33) + cst(35) + uc(51, 82), 'Proveniência no modelo de documento, não marca textual frágil.'),
    ('CAP-051', 'Edição humana da proposta antes de aprovar; recusa e conflito', 'existente', 'incorporar', 'M11',
     cst(34), ''),
    # --- Explorer, Área de trabalho e navegação (M4/M12 UI) ---
    ('CAP-060', 'Explorer com todos os tipos de arquivo, multisseleção, arrastar, mover com referências', 'existente', 'incorporar', 'M4',
     r(36, 39) + uc(38, 54, 83), ''),
    ('CAP-061', 'Seletores [[ ]] e ![[ ]] por tipo; distinguir link de incorporação', 'existente', 'incorporar', 'M4',
     cst(40, 41), ''),
    ('CAP-062', 'Tags e propriedades herdadas por projeto; propriedades das notas', 'incompleta', 'incorporar', 'M4',
     cst(42, 119), ''),
    ('CAP-063', 'Menu radial inferior direito e launcher da IA', 'existente', 'incorporar', 'M4',
     cst(43), ''),
    ('CAP-064', 'Aliases, links, backlinks; links Markdown preservados ao mover', 'existente', 'incorporar', 'M4',
     cst(120, 196), ''),
    ('CAP-065', 'Área de trabalho com projetos em caixas personalizáveis', 'existente', 'incorporar', 'M4',
     uc(84, 85), ''),
    ('CAP-066', 'Filtros de tags e abertura lateral contextual sem limitar resultados', 'existente', 'incorporar', 'M4',
     cst(197), ''),
    ('CAP-067', 'Conexões da nota aberta e constelação do vault (céu calmo)', 'existente', 'incorporar', 'M4',
     uc(71, 72), 'Substituto da simulação (DEC-0052); nunca a base do app.'),
    # --- Modelos e formulários (M6) ---
    ('CAP-070', 'Modelos (templates) explícitos unificados com formulários', 'incompleta', 'incorporar', 'M6',
     r(44, 46) + uc(44), 'No Numa: modelo = tipo + formulário sobre o mesmo mecanismo.'),
    ('CAP-071', 'Formulários: tipos de campo, validação, condicionais, cálculos, grupos repetíveis, rascunho', 'existente', 'incorporar', 'M6',
     r(47, 51), ''),
    # --- Plugins first-party, notas rápidas, voz (M12/M9/M13) ---
    ('CAP-080', 'Relógio, cronômetro e timer como extensão', 'existente', 'incorporar', 'M12',
     cst(52) + uc(46), 'Feito com o mesmo mecanismo de extensões do usuário.'),
    ('CAP-081', 'Notas rápidas com checkbox obrigatório, organização mensal', 'existente', 'incorporar', 'M13',
     cst(53, 54) + uc(79), ''),
    ('CAP-082', 'Captura de voz rápida, consecutiva, recuperável; widget; tela de bloqueio; Windows', 'incompleta', 'incorporar', 'M13',
     r(55, 57) + cst(126, 127) + uc(56, 66), ''),
    ('CAP-083', 'Áudio longo: importar/gravar, transcrever, organizar, revisar', 'incompleta', 'incorporar', 'M9',
     cst(58, 210), ''),
    # --- Publicações (M8) ---
    ('CAP-090', 'Publicações por referência viva às notas, com ativos portáveis', 'existente', 'incorporar', 'M8',
     cst(59, 64, 150, 151, 153, 155, 156, 160) + uc(35, 62), 'Composição por referência ao kernel semântico.'),
    ('CAP-091', 'Estúdio de Publicações contextual, edição direta bidirecional e revisão', 'existente', 'incorporar', 'M8',
     cst(60, 63, 135, 152, 158, 187), ''),
    ('CAP-092', 'Editor de Páginas legado aposentado; qualidades úteis viram recursos', 'existente', 'historico', '-',
     cst(61, 62, 149, 159) + uc(15, 45), 'Já resolvido no protótipo; o Numa não tem Editor de Páginas.'),
    ('CAP-093', 'Composição visual livre, componentes e identidade', 'incompleta', 'incorporar', 'M8',
     cst(161), ''),
    ('CAP-094', 'Saídas: HTML/CSS/SVG, PDF paginado, EPUB, DOCX/ODT, slides HTML/PDF, PPTX, imagens/diagramas', 'existente', 'incorporar', 'M8',
     r(162, 169) + cst(185, 191), ''),
    ('CAP-095', 'Cursos e produtos educacionais; distribuição de pacotes', 'incompleta', 'incorporar', 'M8',
     cst(174, 175), ''),
    ('CAP-096', 'Qualidade, inspeção visual, relatórios, acessibilidade, proveniência e direitos por formato', 'incompleta', 'incorporar', 'M8',
     r(179, 180) + r(182, 184) + cst(189, 190, 213), ''),
    ('CAP-097', 'Experiência móvel/offline e cache incremental das publicações', 'incompleta', 'incorporar', 'M8',
     cst(186), ''),
    # --- Audiovisual (M9) ---
    ('CAP-100', 'Documento audiovisual: cenas, timeline, trilhas, keyframes; motion graphics por código; MP4', 'existente', 'incorporar', 'M9',
     cst(170, 171, 209) + uc(90), ''),
    ('CAP-101', 'Áudio, locução TTS, sincronização e legendas', 'existente', 'incorporar', 'M9',
     cst(172), 'Voz por provedor configurado; o motor local de síntese foi retirado na beta.67 (ROADMAP C#).'),
    ('CAP-102', 'Provedores de imagem/vídeo generativo como ferramentas opcionais', 'incompleta', 'incorporar', 'M11',
     cst(173, 82, 138), ''),
    # --- Grafos (M4) ---
    ('CAP-110', 'Grafos livres: criar, salvar, editar, agrupar, desenhar, desfazer; incorporação navegável', 'existente', 'incorporar', 'M4',
     r(65, 67) + uc(88, 88.1, 88.2, 88.3) if False else r(65, 67) + ['UC-88', 'UC-88.1', 'UC-88.2', 'UC-88.3'], ''),
    ('CAP-111', 'Grafos operados por agentes com prévia e aprovação', 'incompleta', 'incorporar', 'M11',
     cst(68) + ['UC-88.4'], ''),
    # --- Matemática e computação (M3) ---
    ('CAP-120', 'Matemática: inserir, configurar, visualizar equações; motor simbólico/numérico/científico; unidades', 'existente', 'incorporar', 'M3',
     cst(69, 206) + uc(16), 'Cálculo vira parte da linguagem do Numa (expressões tipadas com unidades).'),
    ('CAP-121', 'Pipeline programável de dados, arquivos e planilhas', 'desejada', 'incorporar', 'M5',
     cst(207), 'Banco do usuário + consultas.'),
    ('CAP-122', 'Produção visual programática (SVG, Canvas, gráficos)', 'incompleta', 'incorporar', 'M6',
     cst(208), ''),
    ('CAP-123', 'Barras de progresso nativas ligadas a checklists', 'existente', 'incorporar', 'M6',
     cst(227, 228), 'No Numa: controle vinculado a uma expressão sobre a checklist.'),
    # --- IA e agentes (M11) ---
    ('CAP-130', 'Agentes configuráveis: criação, nomes, presets, modelos, blocos de instrução, AGENTS.md', 'existente', 'incorporar', 'M11',
     cst(70, 71, 76, 77) + uc(50, 81), ''),
    ('CAP-131', 'Permissões e aprovações dos agentes aplicadas de ponta a ponta, com cancelamento', 'incompleta', 'incorporar', 'M11',
     cst(72, 73, 51, 219, 12) + uc(89), ''),
    ('CAP-132', 'Conversas: nova, retomar, excluir, isolamento, rascunhos, fila e anexos', 'existente', 'incorporar', 'M11',
     cst(74, 145, 8, 9, 14, 122), ''),
    ('CAP-133', 'Plugins usados por agentes; referência das ferramentas do app para agentes', 'incompleta', 'incorporar', 'M12',
     cst(146, 75), ''),
    ('CAP-134', 'Planejamento proporcional, perguntas úteis, revisão interna, entrega explicada', 'existente', 'incorporar', 'M11',
     cst(78, 79, 115) + uc(63), ''),
    ('CAP-135', 'Miniassistente e agente dentro da nota (&Nome&:) sem sequestrar o editor', 'existente', 'incorporar', 'M11',
     cst(80) + uc(80), ''),
    ('CAP-136', 'Anexos multimodais e análise de imagem com compatibilidade do modelo; extração confiável', 'existente', 'incorporar', 'M11',
     cst(81, 194, 212), ''),
    ('CAP-137', 'Pesquisa web com citações verificáveis; painel de fontes', 'existente', 'incorporar', 'M11',
     cst(83, 124, 223, 243), ''),
    ('CAP-138', 'Segurança: conteúdo externo não altera instruções nem exfiltra dados', 'incompleta', 'incorporar', 'M11',
     cst(84, 182, 245), ''),
    ('CAP-139', 'Seleção de ferramentas e de modelos por modalidade; provedores cadastrados; custos e tokens', 'existente', 'incorporar', 'M11',
     cst(113, 132, 123, 220), ''),
    ('CAP-140', 'IA local offline (modelo no aparelho)', 'rejeitada', 'rejeitado', '-',
     r(116, 118) + uc(86), 'Retirada por ordem do proprietário em 16/11/2026 (CONSOLIDATION.md, CST-117/118: "não deu certo"). O Numa não promete IA offline; reintroduzir exige nova ordem.'),
    ('CAP-141', 'Chat: selecionar/copiar texto e código; transcript legível', 'existente', 'incorporar', 'M11',
     cst(121, 136), ''),
    ('CAP-142', 'Memória dos agentes: privada/compartilhada, inspecionar, corrigir, proveniência, relações', 'existente', 'incorporar', 'M11',
     r(85, 89) + cst(133, 134) + uc(87, 87.1, 87.2) if False else r(85, 89) + cst(133, 134) + ['UC-87', 'UC-87.1', 'UC-87.2'], ''),
    ('CAP-143', 'Delegação entre agentes com permissões próprias, encaminhamento e sem recursão descontrolada', 'existente', 'incorporar', 'M11',
     r(90, 93) + cst(217, 178), ''),
    ('CAP-144', 'Observabilidade de execução: tempos, chamadas, falhas, sem inventar raciocínio; eficiência', 'existente', 'incorporar', 'M11',
     r(94, 96) + cst(98, 216, 193) + ['UC-90.1'], ''),
    ('CAP-145', 'Skills de produção compatíveis com Agent Skills; Code Mode; cliente MCP', 'incompleta', 'incorporar', 'M11',
     cst(177, 214, 202, 215), ''),
    ('CAP-146', 'Experiência contextual única das tarefas de IA; impacto rastreado sem cópias canônicas', 'desejada', 'incorporar', 'M11',
     cst(225, 226, 176), ''),
    ('CAP-147', 'Avaliação competitiva contínua da IA; paridade com o mercado', 'desejada', 'processo', 'M11',
     cst(198, 218, 188), ''),
    ('CAP-148', 'Convergência com o runtime de agentes do Ecosystem e registry de capacidades', 'desejada', 'historico', '-',
     cst(199, 200), 'Proibido acoplar Products (NN-002, decisão 7): o Numa tem runtime próprio; registry tipado interno.'),
    ('CAP-149', 'IA no aparelho e conversas simultâneas', 'existente', 'incorporar', 'M11',
     uc(21), ''),
    # --- Execução de código e oficina (M12) ---
    ('CAP-150', 'Execução de código isolada por plataforma; projetos reais; build, testes e depuração', 'incompleta', 'incorporar', 'M12',
     cst(201, 203, 204, 211, 221), 'Sandbox por plataforma (X7).'),
    # --- Leitura e estudo (M10) ---
    ('CAP-160', 'Contratos de fonte, leitor, localização e sessão; área de estudo integrada', 'incompleta', 'incorporar', 'M10',
     cst(229, 230, 232, 240), ''),
    ('CAP-161', 'Leitores: PDF virtualizado, EPUB 2/3, PPTX/slides, documentos, imagens, quadrinhos, áudio, texto', 'existente', 'incorporar', 'M10',
     cst(231, 233, 234, 237, 238), ''),
    ('CAP-162', 'Navegador de estudo isolado e YouTube com timestamp', 'incompleta', 'incorporar', 'M10',
     cst(235, 236), 'Limite de plataforma possível na web (iframes/CORS); declarar.'),
    ('CAP-163', 'Destaques, marcadores, comentários e referências estáveis; progresso de leitura', 'existente', 'incorporar', 'M10',
     cst(239, 241, 242), ''),
    ('CAP-164', 'Flashcards, quizzes, sessões, mapas, infográficos, podcasts de estudo', 'existente', 'incorporar', 'M10',
     [], 'Fontes no código (src/Urbe.Core/Study) e nos FeaturesCheck; ver E2/S09.'),
    # --- Personalização e extensibilidade (M12) ---
    ('CAP-170', 'Personalização, temas e plugins com modelo de confiança', 'existente', 'incorporar', 'M12',
     uc(20), ''),
    # --- UX, acessibilidade, identidade (M13/M14) ---
    ('CAP-180', 'Tutorial como documentação; descoberta sem depender do tutorial', 'existente', 'incorporar', 'M14',
     cst(103) + uc(40, 64), ''),
    ('CAP-181', 'Acessibilidade, contraste, foco, alvos de toque; organização visual sem caixas redundantes', 'incompleta', 'incorporar', 'M13',
     cst(105, 106) + uc(69), 'Linguagem visual v1.0 do Ecosystem + UX P1–P13.'),
    ('CAP-182', 'Identidade Numa (nome, marca)', 'existente', 'incorporar', 'M13',
     cst(107, 108, 130), 'App "Numa", id app.numa (decisão 2).'),
    ('CAP-183', 'Atalhos e fluxo de trabalho validados', 'incompleta', 'incorporar', 'M13',
     cst(140), ''),
    # --- Decisões e etapas só do protótipo ---
    ('CAP-190', 'Pilha e transição do protótipo (Blazor/MAUI, esqueleto, casca, gate nativo)', 'legada', 'historico', '-',
     uc(4, 5, 7, 8, 12, 14, 17, 33, 34), 'Decisões do protótipo superadas; o Numa decide sua pilha em X1.'),
    ('CAP-191', 'Web/PWA', 'rejeitada', 'incorporar', 'M13',
     uc(23), 'No protótipo era "não aplicável"; no Numa a web é alvo (pedido do proprietário nesta missão: Pages).'),
    ('CAP-192', 'Simulação visual: mundo, cidade, moradores, decorações, bairros', 'congelada', 'rejeitado', '-',
     uc(13, 19, 36, 41, 42, 47, 52, 53, 67, 68, 70), 'ADD-0028/DEC-0051: fora do produto; nada volta.'),
    ('CAP-193', 'Importação/exportação do formato 1.8.4', 'legada', 'historico', '-',
     [], 'Decisão 7: sem migração de metadados; ver S15.'),
]

DOSSIE_CAPS = [
    ('CAP-200', 'Identidade estável de entidades e símbolos (IDs + nomes legíveis)', 'desejada', 'incorporar', 'M2'),
    ('CAP-201', 'Declaração e referência @Nome no texto, com escape de @ e e-mails intactos', 'desejada', 'incorporar', 'M2'),
    ('CAP-202', 'Valores tipados, objetos e tipos definidos pelo usuário', 'desejada', 'incorporar', 'M3'),
    ('CAP-203', 'Funções, escopos e campos derivados', 'desejada', 'incorporar', 'M3'),
    ('CAP-204', 'Referências viva, contextual, fixada e snapshot', 'desejada', 'incorporar', 'M3'),
    ('CAP-205', 'Grafo reativo com invalidação seletiva, ciclos diagnosticados, orçamento e cancelamento', 'desejada', 'incorporar', 'M3'),
    ('CAP-206', 'Inspector universal (ver e editar qualquer entidade pelo mesmo pipeline)', 'desejada', 'incorporar', 'M2'),
    ('CAP-207', 'Banco do usuário: esquemas, relações, restrições, transações, consultas, visões', 'desejada', 'incorporar', 'M5'),
    ('CAP-208', 'Controles vinculados, ações autorizadas e automações (evento e agenda)', 'desejada', 'incorporar', 'M6'),
    ('CAP-209', 'Documento sem perdas: Markdown comum preservado byte a byte', 'desejada', 'incorporar', 'M1'),
    ('CAP-210', 'Diagnósticos de referência ausente, tipo e ciclo, com posição', 'desejada', 'incorporar', 'M2'),
    ('CAP-211', 'Renomear símbolo atualiza consumidores de forma transacional', 'desejada', 'incorporar', 'M2'),
    ('CAP-212', 'Exportação com snapshot das dependências transitivas', 'desejada', 'incorporar', 'M8'),
    ('CAP-213', 'IA opera por IDs e operações com diff e aprovação', 'desejada', 'incorporar', 'M2'),
    ('CAP-214', 'Multiplataforma no armazenamento do dispositivo: Android, iOS, Web, Desktop', 'desejada', 'incorporar', 'M1'),
    ('CAP-215', 'Recursos embutidos feitos com os mesmos mecanismos do usuário ("cozinha, não receitas")', 'desejada', 'processo', 'M3'),
    ('CAP-216', 'Uso empresarial: modelos de dados, papéis, auditoria, relatórios', 'desejada', 'incorporar', 'M6'),
    ('CAP-217', 'IDE e execução: projetos de código no vault, terminal de saída, depuração', 'desejada', 'incorporar', 'M12'),
]


def main():
    caps = []
    for cid, nome, estado, destino, marco, fontes, obs in CAPS:
        caps.append({'id': cid, 'nome': nome, 'estado': estado, 'destino': destino, 'marco': marco,
                     'fontes': fontes, 'aceite': f'ACE-{cid[4:]}' if destino in ('incorporar', 'processo') else None,
                     'observacao': obs})
    for cid, nome, estado, destino, marco in DOSSIE_CAPS:
        caps.append({'id': cid, 'nome': nome, 'estado': estado, 'destino': destino, 'marco': marco,
                     'fontes': ['dossie'], 'aceite': f'ACE-{cid[4:]}', 'observacao': 'Origem: dossiê 01–10 (ver rastreio-dossie.json).'})
    ids = [c['id'] for c in caps]; assert len(ids) == len(set(ids)), 'id duplicado'
    todas = [f for c in caps for f in c['fontes'] if f != 'dossie']
    dup = sorted({f for f in todas if todas.count(f) > 1})
    out = {'gerado_por': 'docs/product-plans/numa-dinamico/tools/gerar_capacidades.py',
           'fontes_em_mais_de_uma_capacidade': dup, 'capacidades': caps}
    (EST / 'capacidades.json').write_text(json.dumps(out, ensure_ascii=False, indent=1) + '\n', encoding='utf-8')
    lines = ['# E1 — Inventário de capacidades', '',
             'Gerado por `tools/gerar_capacidades.py` (não editar à mão). Cada capacidade agrupa as fontes do protótipo (CST das Consolidações 2.5/2.6 e UC do ROADMAP C#) e do dossiê.',
             '', '**Estado** é o observado no protótipo fixado. **Destino** é o tratamento no Numa 1.0: `incorporar` (escopo 1.0, reconstruído na nova arquitetura), `processo` (regra de engenharia), `historico` (decisão só do protótipo), `rejeitado` (fora do produto por decisão registrada).',
             '', '| Id | Capacidade | Estado | Destino | Marco | Aceite | Fontes | Observação |', '|---|---|---|---|---|---|---|---|']
    for c in caps:
        lines.append(f"| {c['id']} | {c['nome']} | {c['estado']} | {c['destino']} | {c['marco']} | {c['aceite'] or '—'} | {', '.join(c['fontes'])} | {c['observacao']} |")
    from collections import Counter
    lines += ['', '## Totais', '', f'- Capacidades: {len(caps)}.',
              '- Por destino: ' + ', '.join(f'{k} {v}' for k, v in Counter(c['destino'] for c in caps).items()) + '.',
              f'- Fontes CST/UC citadas em mais de uma capacidade: {len(dup)}.', '']
    (EST / 'E1-capacidades.md').write_text('\n'.join(lines), encoding='utf-8')
    print(len(caps), 'capacidades;', len(set(todas)), 'fontes distintas')


if __name__ == '__main__':
    main()
