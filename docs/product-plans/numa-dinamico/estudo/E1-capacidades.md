# E1 — Inventário de capacidades

Gerado por `tools/gerar_capacidades.py` (não editar à mão). Cada capacidade agrupa as fontes do protótipo (CST das Consolidações 2.5/2.6 e UC do ROADMAP C#) e do dossiê.

**Estado** é o observado no protótipo fixado. **Destino** é o tratamento no Numa 1.0: `incorporar` (escopo 1.0, reconstruído na nova arquitetura), `processo` (regra de engenharia), `historico` (decisão só do protótipo), `rejeitado` (fora do produto por decisão registrada).

| Id | Capacidade | Estado | Destino | Marco | Aceite | Fontes | Observação |
|---|---|---|---|---|---|---|---|
| CAP-001 | Requisitos consolidados numa referência única e verificável | existente | processo | G1 | ACE-001 | CST-001, CST-002, CST-131, CST-003, CST-109, UC-1, UC-2, UC-28 | Vira o próprio inventário E1 e a matriz requisito→teste do Numa. |
| CAP-002 | Diagnóstico sem conteúdo privado; retenção e controle do usuário | incompleta | incorporar | M13 | ACE-002 | CST-097 | Registro de erros local, sem texto de notas/prompts por padrão. |
| CAP-003 | Orçamentos de desempenho medidos (abertura, edição, busca, import, vaults grandes) | incompleta | incorporar | M13 | ACE-003 | CST-114, CST-137, CST-099, CST-181, UC-48, UC-60, UC-65, UC-78 | Harness de desempenho com números do emulador declarados como estimativa. |
| CAP-004 | Testes de regressão e combinação de recursos (bugs cruzados) | incompleta | processo | M13 | ACE-004 | CST-101, CST-102, CST-195, CST-192 | Cenários combinados no executor de cenários. |
| CAP-005 | Release por entregas verificadas, com lista do que entrou e do que ficou | existente | processo | M15 | ACE-005 | CST-110, CST-139, CST-125, UC-24, UC-25, UC-27, UC-91 | Numa: só a release 1.0 (decisão do proprietário); artefatos de CI por PR. |
| CAP-006 | Validação humana por superfície e no aparelho | incompleta | processo | M15 | ACE-006 | CST-100, CST-222, CST-246, UC-29 | ADD-0035: sem etapa de validação no aparelho; emulador/simulador declarados como tais; sem moto g32 disponível. |
| CAP-010 | Ciclo de vida de arquivos seguro: criar, salvar, renomear, mover, excluir, restaurar, reabrir | existente | incorporar | M1 | ACE-010 | CST-004, CST-007, UC-3, UC-9, UC-10 | Gravação atômica verificada; nunca anunciar sucesso antes de confirmar. |
| CAP-011 | Conflito com alteração externa sem sobrescrever em silêncio | incompleta | incorporar | M4 | ACE-011 | CST-005 | Revisão esperada no pipeline de operações. |
| CAP-012 | Lixeira, histórico e backup com recuperação após fechamento inesperado | existente | incorporar | M4 | ACE-012 | CST-006, CST-144 | Journal + histórico por operação; rascunhos recuperáveis. |
| CAP-013 | Exportar/importar vault (ZIP + manifesto) | existente | incorporar | M4 | ACE-013 | UC-11 |  |
| CAP-014 | Transição sem migração de metadados do protótipo; leitura das notas comuns | existente | incorporar | M4 | ACE-014 | UC-26, UC-30, UC-31, UC-32, UC-6, CST-157 | Decisão 7 do proprietário: o Numa abre a mesma pasta, ignora pastas ocultas e não migra metadados. |
| CAP-020 | Sem travamentos (ANR) ao abrir, alternar superfícies, editar e acompanhar conversas longas | incompleta | incorporar | M13 | ACE-020 | CST-011, CST-148, CST-112, CST-111, CST-244, UC-77 | UI nunca bloqueada; trabalho pesado fora da thread de UI; watchdog de travamento. |
| CAP-021 | Voltar do Android percorre a navegação e fecha a interação atual primeiro | incompleta | incorporar | M13 | ACE-021 | CST-010, UC-37 |  |
| CAP-022 | Continuidade ao minimizar/voltar e recuperação após morte do processo | incompleta | incorporar | M13 | ACE-022 | CST-013 |  |
| CAP-023 | Abertura instantânea na última nota; configuração inicial guiada | existente | incorporar | M4 | ACE-023 | CST-104, UC-58, UC-59, UC-78, UC-22 |  |
| CAP-030 | Cursor, toque duplo, seleção e alças; rolar não seleciona nem abre teclado | incompleta | incorporar | M1 | ACE-030 | CST-015, UC-73, UC-75, UC-76 | Regras R1–R8 do editor Avalonia. |
| CAP-031 | Teclado abre de forma confiável e preserva o ponto de edição; sem pulos de rolagem | incompleta | incorporar | M1 | ACE-031 | CST-016, CST-017, UC-57, UC-74 |  |
| CAP-032 | Barra de formatação junto ao teclado, estado correto, Visual e Fonte | existente | incorporar | M7 | ACE-032 | CST-018, CST-019 |  |
| CAP-033 | Código inline e blocos de código; realce; prévia HTML ao vivo | existente | incorporar | M7 | ACE-033 | CST-020, CST-141 |  |
| CAP-034 | Criar nota pelo editor e por link inexistente | existente | incorporar | M4 | ACE-034 | CST-021 |  |
| CAP-035 | Comentários em trechos e tags estilizadas (sintaxe .md) | existente | incorporar | M7 | ACE-035 | CST-022, CST-024, UC-43, UC-49 |  |
| CAP-036 | Painel fixado (pin) com rolagem independente | existente | incorporar | M7 | ACE-036 | CST-023, UC-39 |  |
| CAP-037 | Horário da última edição por bloco | existente | incorporar | M7 | ACE-037 | CST-025 |  |
| CAP-038 | Contêineres aninháveis preservados nas saídas | existente | incorporar | M7 | ACE-038 | CST-026 |  |
| CAP-039 | Legibilidade, salvar/sair rápido, fórmulas sem corte, numeração de linhas | incompleta | incorporar | M7 | ACE-039 | CST-128, CST-129, CST-142, CST-147 |  |
| CAP-040 | Fluxo de escrita protegido: nada interrompe quem escreve; sem perda de texto | incompleta | incorporar | M1 | ACE-040 | UC-61, UC-55, UC-37, UC-18, CST-143 | Rascunho persistido continuamente; nenhum modal durante a escrita. |
| CAP-041 | Operações semânticas de edição compartilhadas por usuário, agentes e plugins | desejada | incorporar | M1 | ACE-041 | CST-224, CST-154, CST-205 | Núcleo do Numa: um único pipeline de operações (dossiê 09). |
| CAP-050 | Selos de autoria IA × humano por bloco, protegidos e discretos | existente | incorporar | M11 | ACE-050 | CST-027, CST-028, CST-029, CST-030, CST-031, CST-032, CST-033, CST-035, UC-51, UC-82 | Proveniência no modelo de documento, não marca textual frágil. |
| CAP-051 | Edição humana da proposta antes de aprovar; recusa e conflito | existente | incorporar | M11 | ACE-051 | CST-034 |  |
| CAP-060 | Explorer com todos os tipos de arquivo, multisseleção, arrastar, mover com referências | existente | incorporar | M4 | ACE-060 | CST-036, CST-037, CST-038, CST-039, UC-38, UC-54, UC-83 |  |
| CAP-061 | Seletores [[ ]] e ![[ ]] por tipo; distinguir link de incorporação | existente | incorporar | M4 | ACE-061 | CST-040, CST-041 |  |
| CAP-062 | Tags e propriedades herdadas por projeto; propriedades das notas | incompleta | incorporar | M4 | ACE-062 | CST-042, CST-119 |  |
| CAP-063 | Menu radial inferior direito e launcher da IA | existente | incorporar | M4 | ACE-063 | CST-043 |  |
| CAP-064 | Aliases, links, backlinks; links Markdown preservados ao mover | existente | incorporar | M4 | ACE-064 | CST-120, CST-196 |  |
| CAP-065 | Área de trabalho com projetos em caixas personalizáveis | existente | incorporar | M4 | ACE-065 | UC-84, UC-85 |  |
| CAP-066 | Filtros de tags e abertura lateral contextual sem limitar resultados | existente | incorporar | M4 | ACE-066 | CST-197 |  |
| CAP-067 | Conexões da nota aberta e constelação do vault (céu calmo) | existente | incorporar | M4 | ACE-067 | UC-71, UC-72 | Substituto da simulação (DEC-0052); nunca a base do app. |
| CAP-070 | Modelos (templates) explícitos unificados com formulários | incompleta | incorporar | M6 | ACE-070 | CST-044, CST-045, CST-046, UC-44 | No Numa: modelo = tipo + formulário sobre o mesmo mecanismo. |
| CAP-071 | Formulários: tipos de campo, validação, condicionais, cálculos, grupos repetíveis, rascunho | existente | incorporar | M6 | ACE-071 | CST-047, CST-048, CST-049, CST-050, CST-051 |  |
| CAP-080 | Relógio, cronômetro e timer como extensão | existente | incorporar | M12 | ACE-080 | CST-052, UC-46 | Feito com o mesmo mecanismo de extensões do usuário. |
| CAP-081 | Notas rápidas com checkbox obrigatório, organização mensal | existente | incorporar | M13 | ACE-081 | CST-053, CST-054, UC-79 |  |
| CAP-082 | Captura de voz rápida, consecutiva, recuperável; widget; tela de bloqueio; Windows | incompleta | incorporar | M13 | ACE-082 | CST-055, CST-056, CST-057, CST-126, CST-127, UC-56, UC-66 |  |
| CAP-083 | Áudio longo: importar/gravar, transcrever, organizar, revisar | incompleta | incorporar | M9 | ACE-083 | CST-058, CST-210 |  |
| CAP-090 | Publicações por referência viva às notas, com ativos portáveis | existente | incorporar | M8 | ACE-090 | CST-059, CST-064, CST-150, CST-151, CST-153, CST-155, CST-156, CST-160, UC-35, UC-62 | Composição por referência ao kernel semântico. |
| CAP-091 | Estúdio de Publicações contextual, edição direta bidirecional e revisão | existente | incorporar | M8 | ACE-091 | CST-060, CST-063, CST-135, CST-152, CST-158, CST-187 |  |
| CAP-092 | Editor de Páginas legado aposentado; qualidades úteis viram recursos | existente | historico | - | — | CST-061, CST-062, CST-149, CST-159, UC-15, UC-45 | Já resolvido no protótipo; o Numa não tem Editor de Páginas. |
| CAP-093 | Composição visual livre, componentes e identidade | incompleta | incorporar | M8 | ACE-093 | CST-161 |  |
| CAP-094 | Saídas: HTML/CSS/SVG, PDF paginado, EPUB, DOCX/ODT, slides HTML/PDF, PPTX, imagens/diagramas | existente | incorporar | M8 | ACE-094 | CST-162, CST-163, CST-164, CST-165, CST-166, CST-167, CST-168, CST-169, CST-185, CST-191 |  |
| CAP-095 | Cursos e produtos educacionais; distribuição de pacotes | incompleta | incorporar | M8 | ACE-095 | CST-174, CST-175 |  |
| CAP-096 | Qualidade, inspeção visual, relatórios, acessibilidade, proveniência e direitos por formato | incompleta | incorporar | M8 | ACE-096 | CST-179, CST-180, CST-182, CST-183, CST-184, CST-189, CST-190, CST-213 |  |
| CAP-097 | Experiência móvel/offline e cache incremental das publicações | incompleta | incorporar | M8 | ACE-097 | CST-186 |  |
| CAP-100 | Documento audiovisual: cenas, timeline, trilhas, keyframes; motion graphics por código; MP4 | existente | incorporar | M9 | ACE-100 | CST-170, CST-171, CST-209, UC-90 |  |
| CAP-101 | Áudio, locução TTS, sincronização e legendas | existente | incorporar | M9 | ACE-101 | CST-172 | Voz por provedor configurado; o motor local de síntese foi retirado na beta.67 (ROADMAP C#). |
| CAP-102 | Provedores de imagem/vídeo generativo como ferramentas opcionais | incompleta | incorporar | M11 | ACE-102 | CST-173, CST-082, CST-138 |  |
| CAP-110 | Grafos livres: criar, salvar, editar, agrupar, desenhar, desfazer; incorporação navegável | existente | incorporar | M4 | ACE-110 | CST-065, CST-066, CST-067, UC-88, UC-88.1, UC-88.2, UC-88.3 |  |
| CAP-111 | Grafos operados por agentes com prévia e aprovação | incompleta | incorporar | M11 | ACE-111 | CST-068, UC-88.4 |  |
| CAP-120 | Matemática: inserir, configurar, visualizar equações; motor simbólico/numérico/científico; unidades | existente | incorporar | M3 | ACE-120 | CST-069, CST-206, UC-16 | Cálculo vira parte da linguagem do Numa (expressões tipadas com unidades). |
| CAP-121 | Pipeline programável de dados, arquivos e planilhas | desejada | incorporar | M5 | ACE-121 | CST-207 | Banco do usuário + consultas. |
| CAP-122 | Produção visual programática (SVG, Canvas, gráficos) | incompleta | incorporar | M6 | ACE-122 | CST-208 |  |
| CAP-123 | Barras de progresso nativas ligadas a checklists | existente | incorporar | M6 | ACE-123 | CST-227, CST-228 | No Numa: controle vinculado a uma expressão sobre a checklist. |
| CAP-130 | Agentes configuráveis: criação, nomes, presets, modelos, blocos de instrução, AGENTS.md | existente | incorporar | M11 | ACE-130 | CST-070, CST-071, CST-076, CST-077, UC-50, UC-81 |  |
| CAP-131 | Permissões e aprovações dos agentes aplicadas de ponta a ponta, com cancelamento | incompleta | incorporar | M11 | ACE-131 | CST-072, CST-073, CST-051, CST-219, CST-012, UC-89 |  |
| CAP-132 | Conversas: nova, retomar, excluir, isolamento, rascunhos, fila e anexos | existente | incorporar | M11 | ACE-132 | CST-074, CST-145, CST-008, CST-009, CST-014, CST-122 |  |
| CAP-133 | Plugins usados por agentes; referência das ferramentas do app para agentes | incompleta | incorporar | M12 | ACE-133 | CST-146, CST-075 |  |
| CAP-134 | Planejamento proporcional, perguntas úteis, revisão interna, entrega explicada | existente | incorporar | M11 | ACE-134 | CST-078, CST-079, CST-115, UC-63 |  |
| CAP-135 | Miniassistente e agente dentro da nota (&Nome&:) sem sequestrar o editor | existente | incorporar | M11 | ACE-135 | CST-080, UC-80 |  |
| CAP-136 | Anexos multimodais e análise de imagem com compatibilidade do modelo; extração confiável | existente | incorporar | M11 | ACE-136 | CST-081, CST-194, CST-212 |  |
| CAP-137 | Pesquisa web com citações verificáveis; painel de fontes | existente | incorporar | M11 | ACE-137 | CST-083, CST-124, CST-223, CST-243 |  |
| CAP-138 | Segurança: conteúdo externo não altera instruções nem exfiltra dados | incompleta | incorporar | M11 | ACE-138 | CST-084, CST-182, CST-245 |  |
| CAP-139 | Seleção de ferramentas e de modelos por modalidade; provedores cadastrados; custos e tokens | existente | incorporar | M11 | ACE-139 | CST-113, CST-132, CST-123, CST-220 |  |
| CAP-140 | IA local offline (modelo no aparelho) | rejeitada | rejeitado | - | — | CST-116, CST-117, CST-118, UC-86 | Retirada por ordem do proprietário em 16/11/2026 (CONSOLIDATION.md, CST-117/118: "não deu certo"). O Numa não promete IA offline; reintroduzir exige nova ordem. |
| CAP-141 | Chat: selecionar/copiar texto e código; transcript legível | existente | incorporar | M11 | ACE-141 | CST-121, CST-136 |  |
| CAP-142 | Memória dos agentes: privada/compartilhada, inspecionar, corrigir, proveniência, relações | existente | incorporar | M11 | ACE-142 | CST-085, CST-086, CST-087, CST-088, CST-089, CST-133, CST-134, UC-87, UC-87.1, UC-87.2 |  |
| CAP-143 | Delegação entre agentes com permissões próprias, encaminhamento e sem recursão descontrolada | existente | incorporar | M11 | ACE-143 | CST-090, CST-091, CST-092, CST-093, CST-217, CST-178 |  |
| CAP-144 | Observabilidade de execução: tempos, chamadas, falhas, sem inventar raciocínio; eficiência | existente | incorporar | M11 | ACE-144 | CST-094, CST-095, CST-096, CST-098, CST-216, CST-193, UC-90.1 |  |
| CAP-145 | Skills de produção compatíveis com Agent Skills; Code Mode; cliente MCP | incompleta | incorporar | M11 | ACE-145 | CST-177, CST-214, CST-202, CST-215 |  |
| CAP-146 | Experiência contextual única das tarefas de IA; impacto rastreado sem cópias canônicas | desejada | incorporar | M11 | ACE-146 | CST-225, CST-226, CST-176 |  |
| CAP-147 | Avaliação competitiva contínua da IA; paridade com o mercado | desejada | processo | M11 | ACE-147 | CST-198, CST-218, CST-188 |  |
| CAP-148 | Convergência com o runtime de agentes do Ecosystem e registry de capacidades | desejada | historico | - | — | CST-199, CST-200 | Proibido acoplar Products (NN-002, decisão 7): o Numa tem runtime próprio; registry tipado interno. |
| CAP-149 | IA no aparelho e conversas simultâneas | existente | incorporar | M11 | ACE-149 | UC-21 |  |
| CAP-150 | Execução de código isolada por plataforma; projetos reais; build, testes e depuração | incompleta | incorporar | M12 | ACE-150 | CST-201, CST-203, CST-204, CST-211, CST-221 | Sandbox por plataforma (X7). |
| CAP-160 | Contratos de fonte, leitor, localização e sessão; área de estudo integrada | incompleta | incorporar | M10 | ACE-160 | CST-229, CST-230, CST-232, CST-240 |  |
| CAP-161 | Leitores: PDF virtualizado, EPUB 2/3, PPTX/slides, documentos, imagens, quadrinhos, áudio, texto | existente | incorporar | M10 | ACE-161 | CST-231, CST-233, CST-234, CST-237, CST-238 |  |
| CAP-162 | Navegador de estudo isolado e YouTube com timestamp | incompleta | incorporar | M10 | ACE-162 | CST-235, CST-236 | Limite de plataforma possível na web (iframes/CORS); declarar. |
| CAP-163 | Destaques, marcadores, comentários e referências estáveis; progresso de leitura | existente | incorporar | M10 | ACE-163 | CST-239, CST-241, CST-242 |  |
| CAP-164 | Flashcards, quizzes, sessões, mapas, infográficos, podcasts de estudo | existente | incorporar | M10 | ACE-164 |  | Fontes no código (src/Urbe.Core/Study) e nos FeaturesCheck; ver E2/S09. |
| CAP-170 | Personalização, temas e plugins com modelo de confiança | existente | incorporar | M12 | ACE-170 | UC-20 |  |
| CAP-180 | Tutorial como documentação; descoberta sem depender do tutorial | existente | incorporar | M14 | ACE-180 | CST-103, UC-40, UC-64 |  |
| CAP-181 | Acessibilidade, contraste, foco, alvos de toque; organização visual sem caixas redundantes | incompleta | incorporar | M13 | ACE-181 | CST-105, CST-106, UC-69 | Linguagem visual v1.0 do Ecosystem + UX P1–P13. |
| CAP-182 | Identidade Numa (nome, marca) | existente | incorporar | M13 | ACE-182 | CST-107, CST-108, CST-130 | App "Numa", id app.numa (decisão 2). |
| CAP-183 | Atalhos e fluxo de trabalho validados | incompleta | incorporar | M13 | ACE-183 | CST-140 |  |
| CAP-190 | Pilha e transição do protótipo (Blazor/MAUI, esqueleto, casca, gate nativo) | legada | historico | - | — | UC-4, UC-5, UC-7, UC-8, UC-12, UC-14, UC-17, UC-33, UC-34 | Decisões do protótipo superadas; o Numa decide sua pilha em X1. |
| CAP-191 | Web/PWA | rejeitada | incorporar | M13 | ACE-191 | UC-23 | No protótipo era "não aplicável"; no Numa a web é alvo (pedido do proprietário nesta missão: Pages). |
| CAP-192 | Simulação visual: mundo, cidade, moradores, decorações, bairros | congelada | rejeitado | - | — | UC-13, UC-19, UC-36, UC-41, UC-42, UC-47, UC-52, UC-53, UC-67, UC-68, UC-70 | ADD-0028/DEC-0051: fora do produto; nada volta. |
| CAP-193 | Importação/exportação do formato 1.8.4 | legada | historico | - | — |  | Decisão 7: sem migração de metadados; ver S15. |
| CAP-200 | Identidade estável de entidades e símbolos (IDs + nomes legíveis) | desejada | incorporar | M2 | ACE-200 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-201 | Declaração e referência @Nome no texto, com escape de @ e e-mails intactos | desejada | incorporar | M2 | ACE-201 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-202 | Valores tipados, objetos e tipos definidos pelo usuário | desejada | incorporar | M3 | ACE-202 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-203 | Funções, escopos e campos derivados | desejada | incorporar | M3 | ACE-203 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-204 | Referências viva, contextual, fixada e snapshot | desejada | incorporar | M3 | ACE-204 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-205 | Grafo reativo com invalidação seletiva, ciclos diagnosticados, orçamento e cancelamento | desejada | incorporar | M3 | ACE-205 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-206 | Inspector universal (ver e editar qualquer entidade pelo mesmo pipeline) | desejada | incorporar | M2 | ACE-206 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-207 | Banco do usuário: esquemas, relações, restrições, transações, consultas, visões | desejada | incorporar | M5 | ACE-207 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-208 | Controles vinculados, ações autorizadas e automações (evento e agenda) | desejada | incorporar | M6 | ACE-208 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-209 | Documento sem perdas: Markdown comum preservado byte a byte | desejada | incorporar | M1 | ACE-209 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-210 | Diagnósticos de referência ausente, tipo e ciclo, com posição | desejada | incorporar | M2 | ACE-210 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-211 | Renomear símbolo atualiza consumidores de forma transacional | desejada | incorporar | M2 | ACE-211 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-212 | Exportação com snapshot das dependências transitivas | desejada | incorporar | M8 | ACE-212 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-213 | IA opera por IDs e operações com diff e aprovação | desejada | incorporar | M2 | ACE-213 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-214 | Multiplataforma no armazenamento do dispositivo: Android, iOS, Web, Desktop | desejada | incorporar | M1 | ACE-214 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-215 | Recursos embutidos feitos com os mesmos mecanismos do usuário ("cozinha, não receitas") | desejada | processo | M3 | ACE-215 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-216 | Uso empresarial: modelos de dados, papéis, auditoria, relatórios | desejada | incorporar | M6 | ACE-216 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |
| CAP-217 | IDE e execução: projetos de código no vault, terminal de saída, depuração | desejada | incorporar | M12 | ACE-217 | dossie | Origem: dossiê 01–10 (ver rastreio-dossie.json). |

## Totais

- Capacidades: 113.
- Por destino: processo 6, incorporar 101, historico 4, rejeitado 2.
- Fontes CST/UC citadas em mais de uma capacidade: 4.
