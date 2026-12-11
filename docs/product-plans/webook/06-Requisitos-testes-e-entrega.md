# 06 — Especificação rastreável, verificação e sequência de execução
Não é roadmap global concorrente. Os WB-R01–11 em 00 são raízes; esta é decomposição candidata de requisitos do produto para G2, com estado inicial todos especificados/propostos, não implementados. #1105 é missão de fundação. Futuras tarefas/IDs e estado vivo seguem protocolo/Issues, versão própria do Product. Gates do Eco permanecem.

## Matriz de requisitos e critérios
| ID | Fonte / dependência | Requisito normal + falha | Aceite / método de prova |
|---|---|---|---|
| WB-R01.1 | D02/S01,S04; manifest | catálogo/obra/capítulo público, busca e filtros; indisponível/retirado sem vazar draft | E2E visitante e URL direta, cache/index/robots e não indexação preview, dois estados de edição |
| WB-R01.2 | J01,02; reader | URL estável por obra/capítulo, slug mutável, paginação, busca idioma/tags/status | alterar slug, reorder, filtragem, páginas duplicadas/ausentes, tela estreita |
| WB-R02.1 | D03; Identity | cadastro autor/pseudônimo, obra privada e grants; autorização por recurso | integração com IdP real e dois autores, revogação, tentativa IDOR |
| WB-R02.2 | S02/S04; draft | editor/autosave, recuperar e exportar rascunho, edição por revisão | crash antes/depois ACK, duas edições concorrentes, export/restore, teclados mobile/desktop |
| WB-R03.1 | D04; asset/validation | preview privado, publicar edição completa de modo transacional e idempotente | injetar falha entre blob/DB/outbox, perda ACK, publicar capítulos faltantes, rollback |
| WB-R03.2 | D04/S01; publication | lançar série por capítulo, finalizar e corrigir revisão; ordem/IDs históricos | publicar 1,2,3; inserir/reorder; atualizar texto, link e localização anterior; retirada |
| WB-R03.3 | S01; worker | agendamento candidato UTC/timezone e cancelamento, grant revalidado | timezone/DST, duplicação, reinício, cancel/revoke; não essencial se adiado explicitamente |
| WB-R04.1 | D07/S03,S05,S09,C01–02 | leitura reflow, tema, fontes, margens, navegação, seleção, acessibilidade; fallback de âncora | visual regressão, zoom/320px, screen reader/teclado, fonte muda e conserva passagem |
| WB-R04.2 | S08/S07; content model | semântica de texto, imagens/alt, tabela, links; conteúdo não suportado informado | fixture EPUB/Markdown com Unicode, tabelas longas, listas, notas, CJK/RTL, links quebrados |
| WB-R05.1 | D05/S03,S12,C03 | download explícito por capítulo/edição e hash, cache local; quota/evicção/cancel | offline frio após restart, corte rede, hash errado, armazenamento cheio, retomar ou reiniciar |
| WB-R05.2 | ECO sync/S06,S07,C04–06 | posição, marcas e preferências por edição/perfil, sync causal | dois dispositivos, offline simultâneo, releitura, relógio errado, ACK perdido, tombstone, troca de conta |
| WB-R05.3 | D05/S08; licença | atualizar edição com mapeamento explícito, export autorizado e cópia portátil | revisão mudou bloco, âncora ambígua, revogação, export/reimport e histórico não perdido |
| WB-R06.1 | D07/S10,S11; toolchain | Web/Android/iOS/desktop Windows/macOS/Linux, standalone, adaptação de entrada | build e jornada funcional por família; registrar versões/tier, signing, AT e limites de dispositivo |
| WB-R07.1 | S08,S14; import | EPUB/Markdown segura, relatório e original preservado; falha atomicamente privada | zip bomb/traversal, script, MIME incorreto, XML externo, recursos ausentes, fixtures reais |
| WB-R07.2 | Numa/Eco 17; import | pacote de fonte/revisão autorizada e proveniência; não publicar metadados internos | pacote Numa real quando disponível; reimport idempotente, hash alterado e segredo não vaza |
| WB-R08.1 | D03/S13,S15; termos | direitos/licença, tags/avisos, política de conteúdo, denúncias/bloqueio e recurso | simulação completa com autor, leitor, moderador; não expor denunciante, retirar e invalidar |
| WB-R08.2 | LGPD/ECA/S15 | base legal/minimização, proteção de menores conforme escopo, export/exclusão e retenção | revisão jurídica vigente e ameaças, avaliação idade, dados pessoais/backup, política de acesso |
| WB-R08.3 | S14; auth | autenticação/audience, rate limiting, cookies/CSRF, upload sandbox e logs | integração segurança e corpus adversarial, sessão/tenant, audit trail sem segredo |
| WB-R09.1 | D08/NN-003/17 | SSO Eco, adapters Numa/Mai, grants e compatibilidade, indisponibilidade explícita | testes contrato, autenticação sem Hub, offline sem Mai, não duplicar identidade |
| WB-R09.2 | D08/NN-016 | agente prepara/edita só autorizado, publicação distinta e atribuível | edit sem publish, revoke entre preview/commit, resultado/erro auditado |
| WB-R10.1 | 05; infra | HTTPS, isolamento, observabilidade, quotas, backups, restore e migrações | ameaça/scan, restore isolado DB+blobs, rollback, carga e disco cheio, alertas acionáveis |
| WB-R10.2 | 05; distribuição | builds/releases independentes e assinados, atualização preserva cache/journal | matriz por SO/loja e atualização, falha/rollback, manifesto e checksum |
| WB-R11.1 | D04,11; Editora | O Rei do Gado final, sem bastidores/rodapé, edição completa autorizada | recibo de aprovação editorial, fonte congelada/hash, import/preview, leitura capítulo a capítulo, publicação explícita |

## Estratégia de testes
TDD a partir de invariantes de domínio: duas obras de autores distintos, duas revisões e manifest, ordem/ID, regras de disponibilidade, direitos e grants, opId, transição inválida, publish atomic, withdraw, tombstone; unidade sem HTTP/DB. Integração com DB real da opção escolhida, storage em diretório temporário, IdP de teste compatível, transação/concorrência, migrations/restart, HTTP e autorização. Fixtures sintéticas com licenças claras, EPUB com 28+ capítulos, livro de grande porte e série com milhares de capítulos, sem publicar manuscrito privado. Property-based/fuzz de import/Unicode e eventos, limites de recursos, corpus sem código executável no host. Contratos versionados e consumer/provider; build de referência em ambiente isolado. xUnit candidato; Playwright .NET para web, testes nativos de UI e acessibilidade conforme framework. UI screenshots reais e execução manual independente de qualidade quando disponível; não alegar DEVICE por emulador/CI. Teste de usabilidade com leitores/autores/moderadores reais voluntários e dados consentidos é desejável, não substituído por agentes. CI: build, lint, unidade, integração, segurança/SCA/licenças, checks boundary, consistency + self-test, verificação de artefatos e migração, testes por plataforma.
Performance: medir baseline antes de fixar SLO. Alvos candidatos para prova: p95 API leitura/cache quente <300 ms em ambiente de carga declarado, LCP web <2,5 s em perfil de rede/dispositivo declarado, nenhuma perda de posição confirmada, sem ANR no perfil Android de referência. Medir cold/warm, TTFB/LCP, scroll fluido e memória, tempo de import/descarga, latência de sync, concurrency, custo; não apresentar alvo como desempenho medido. Limites de arquivo/capítulo/quotas devem vir de testes de capacidade/abuso e ser explícitos, não arbitrários. Ensaios: 10/100/500 leitores concorrentes sintéticos escalonados, busca, import paralelo, deploy, fila e degradação controlada; interromper por saturação/erro, documentar hardware e dados. Segurança bloqueia G4 mesmo com CI verde.

## Sequência de fatias verticais
A ordem é proposta por dependência/risco, não aprovação de início de código. Todas as plataformas permanecem alvo; prova e entrega podem ser escalonadas sem eliminar nenhuma.
| Fatia | Resultado observável | Dependência e aceite |
|---|---|---|
| F0 Fundação | dossiê, pesquisa, reconstrução independente, decisões e provas isoladas autorizadas | G0–G2; fechar identity, UI/renderer, storage, sync e políticas relevantes |
| F1 Obra completa ponta a ponta | dois autores, draft, import seguro, preview e publish, catálogo e leitor Web com dados de teste | R01/02/03/04/07/08 essenciais, domínio e segurança desde início; não abrir público |
| F2 Série, revisão e biblioteca | capítulos lançados individualmente, correção/retirada, busca, favoritos, marcadores e retomada | F1, R03/05/08, invariantes de revisão e invalidation |
| F3 Offline e nativo | cliente Avalonia candidato + web offline, sync, cache/manifest/âncoras; builds Android/iOS/desktop | provas por plataforma e conta; F1–2, R05/06/09; sem substituir clientes por PWA |
| F4 Studio e integrações Eco | edição recuperável, pacote Numa, agentes Mai com grants, identidade e acesso Hub | contratos reais Identity/Grant/Resource/Sync, R02/07/09; sem backend paralelo |
| F5 Operação pública | moderação/denúncia/recurso, direitos/privacidade/menores, suporte, distribuição, restore, segurança e capacidade | F1–4, R08/10; responsável operacional e políticas aprovadas; G3/G4 |
| F6 Estreia | publicar O Rei do Gado final em edição única, jornada real em plataformas suportadas | R11, G4, aprovação editorial; release e conteúdo são decisões distintas |
| F7 Evolução | comunidade (comentários, avaliações, alertas), agendamento, anotações, monetização se aprovada | análise risco/custo e decisões comerciais; não bloquear núcleo se independentes |

## Provas críticas antes de G2
P1: UI/renderer nativo vs alternativa — mesmo corpus, reflow, seleção, fontes, Unicode/RTL, links, tabelas, acessibilidade, Android/iOS/Windows/macOS/Linux; build real, custos de toolchain; web SSR e PWA testados separadamente.
P2: edição/âncora e sync — simular concorrência, tombstone, perda ACK, relógio incorreto, revisão e modo avião; medir restauração de ponto e preservação do original.
P3: import e segurança — corpus válido/adversarial, sandbox, quotas e rollback; conferir pacote Numa e EPUB validator, nenhuma execução/egresso não autorizado.
P4: Identity/grants/isolamento — IdP e contratos Eco reais quando disponíveis; dois autores, moderador, agente, preview e CDN; revalidação e revogação.
P5: persistência/operar — prova DB/storage, concorrência, restore DB+blobs, migração/rollback e dimensionamento da Qnax; revisar políticas de loja e jurídicas.
P6: reconstruibilidade — revisor independente recebe somente fontes canônicas e reconstrói produto, estados, ownership, falhas e aceites; registrar divergências e corrigir. Não simular revisor ou marcar testes não executados.
G0 mandatado, PR ainda em integração; G1 dossiê inicial abrangente e pesquisa focal, lacunas explícitas; G2 não aprovado, provas/decisões/review pendentes; G3/G4 não iniciados. Não produzir scaffold/código sem G2 da fatia e autorização aplicável. Não registrar WeBook como active no ecosystem.json antes de comportamento e registro técnico coerentes. Releases e estágios conforme governança. A ausência de prova de dispositivo não impede integração autorizada conforme ADD-0035, mas não inventar validação.
