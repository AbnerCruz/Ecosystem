# WeBook — fundação e mandato de produto
**Mandato aprovado pelo proprietário em 08/12/2026**, consolidado por [ADD-0039](../../governance/addenda/ADD-0039-webook.md), DEC-0073 e [#1105](https://github.com/AbnerCruz/Ecosystem/issues/1105). Esta é a entrada do dossiê, não declaração de implementação ou G2. Base auditada preliminar: main 6e90b2c7e260f1df00495561da2aa617fcd7a668, fundação Eco, manifesto (seções de direção e invariantes consultadas), AGENTS, protocolo §10, registro de componentes, modelo de produto e contratos lógicos. WeBook não estava registrado como produto implementado nessa base. A auditoria focal de código interno e referências externas está em 01; falta auditoria integral dos caminhos críticos, provas e revisão independente.

## Dossiê de fundação — sequência de leitura
- [01 — Auditoria e referências](01-Auditoria-e-referencias.md): código interno, produtos concorrentes, fontes externas, padrões, comunidades e limites.
- [02 — Produto e UX](02-Produto-e-UX.md): superfícies, perfis, 12 jornadas, leitor, Studio, acessibilidade.
- [03 — Domínio e contratos](03-Dominio-e-contratos.md): ownership, entidades, estados, publicação, importação, integrações.
- [04 — Arquitetura, plataformas e offline](04-Arquitetura-plataformas-e-offline.md): tecnologias comparadas, distribuição e sincronização.
- [05 — Segurança, direitos e operação](05-Seguranca-direitos-e-operacao.md): ameaça, moderação, proteção de menores, privacidade, custos e operação.
- [06 — Requisitos, testes e entrega](06-Requisitos-testes-e-entrega.md): requisitos derivados, provas, testes e fatias verticais.
- [07 — Confronto e decisões](07-Confronto-e-decisoes.md): recomendações e pendências reais, sem duplicar autoridades Eco.

Escopo documental abrangente em revisão; G1 ainda não aprovado por reconstrução independente, G2 depende das provas/decisões e autorização aplicáveis. O estado vivo permanece em #1105 e PR de integração, não em checklist duplicado.

## Direção aprovada
| ID | Decisão |
|---|---|
| WB-D01 | WeBook é o produto literário do Eco; aplicação independente e integrada por contratos. |
| WB-D02 | Acesso público às obras publicadas conforme regras de disponibilidade; não abrir rascunhos, contas ou administração. |
| WB-D03 | Qualquer escritor pode publicar, sem depender de convite ou pertencer à editora do proprietário. Autenticação, direitos, regras e proteção contra abuso não são exclusividade editorial. |
| WB-D04 | Suportar tanto obras completas quanto publicação progressiva por capítulo/volume; O Rei do Gado estreia concluído, sem versões experimentais públicas. |
| WB-D05 | Leitura offline nas plataformas-alvo, com download explícito de conteúdo autorizado e retomada da leitura. |
| WB-D06 | C# como linguagem principal do produto. Web requer tecnologias de apresentação do navegador quando pertinentes. |
| WB-D07 | Web, Android, iOS, desktop. Windows/macOS/Linux são a interpretação de cobertura desktop, a validar no dossiê; mobile é Android/iOS, não uma quinta plataforma. |
| WB-D08 | Identidade Eco, independência do Hub, integração com Numa e Mai por contratos/grants, sem copiar seus domínios ou criar IA própria por padrão. |

## Visão e responsabilidades
Biblioteca pública, descoberta e busca, página de obra/edição, leitura personalizável, biblioteca pessoal, histórico, progresso, marcadores e downloads. Studio autoral: cadastro de obras/capas/sinopses, editor/insumos importados, capítulos e volumes, preview privado, versão e publicação explícita, série em andamento, correção/retirada e histórico. Área de administração e moderação separada; publicação aberta não significa poder administrativo. Conta Eco para autoria e sincronização; leitura pública sem conta é default proposto (a confirmar política de acesso/obras eventualmente pagas). Comentários, avaliações, seguidores, alertas e descoberta comunitária são candidatos a estudo, não escopo imposto nesta decisão. Não criar marketplace, publicidade ou assinatura sem decisão comercial.

Numa é autoria de conhecimento e projetos; Mai coordena equipes e missões, inclusive Editora; WeBook é autoridade de catálogo literário, edições publicadas, capítulos, preferências/progresso e operações de publicação; Hub é acesso/descoberta de produto, não proxy obrigatório. Identity Eco é autoridade de conta e sessão conforme contratos em definição. Agentes só atuam sob grants específicos, atribuíveis, revogáveis e auditáveis; publicar não é efeito implícito de editar ou importar. O repositório zkbooks guarda a produção editorial de O Rei do Gado; não migrar, copiar ou publicar manuscrito em desenvolvimento, nem usar GitHub como runtime. Importar edição concluída por pacote explícito com proveniência, direitos, revisão e autorização.

## Requisitos iniciais e aceites de direção (a decompor no G1/G2)
| ID | Requisito e comportamento de falha | Evidência esperada |
|---|---|---|
| WB-R01 | Catálogo público somente de edições e capítulos efetivamente publicados; rascunho, prévia e arquivos privados isolados. | Acesso direto, busca, cache e APIs não revelam conteúdo privado; visita sem conta vê catálogo autorizado. |
| WB-R02 | Autor cria e administra suas obras, com pseudônimo público opcional e conta autenticada; outro autor não modifica sem grant. | Dois autores independentes, isolamento e testes de acesso por recurso, revogação e auditoria. |
| WB-R03 | Publicar edição completa de modo consistente ou capítulos em série, com ordem e revisões, programação candidata; erro não torna publicação parcial visível. | Criar, revisar, publicar ambos os modelos; retry idempotente, falha e recuperação, versionamento. |
| WB-R04 | Leitor com tema, fonte, espaçamento, largura, navegação, índice e posição textual estável por edição. | Jornada responsiva, teclado/leitor de tela, alteração de fonte, retorno à mesma passagem, rede lenta. |
| WB-R05 | Baixar capítulos/livro explicitamente, validar integridade, ler e registrar posição sem rede; sync posterior sem apagar posições ou trocar edição silenciosamente. | Modo avião, reinício, atualização de edição, interrupção de download, espaço insuficiente, conflito entre dispositivos e recuperação. Web deve explicitar quotas/evicção do navegador; prever exportação portátil quando direitos permitirem. |
| WB-R06 | Aplicações mobile e desktop e site acessível direto, sem instalação do Hub. | Matriz real Web/Android/iOS/Windows/macOS/Linux com builds, testes, acessibilidade e distribuição próprios; declarar limitações, não simular paridade. |
| WB-R07 | Importação segura EPUB/Markdown candidata, sanitização, limites de tamanho, caminhos/arquivos, isolamento, direitos e rejeição transacional. | Pacotes válidos, malformados, zip traversal/zip bomb, scripts/HTML, referências ausentes, nomes Unicode, rollback. |
| WB-R08 | Conta, permissões, moderação e direitos: denúncia, triagem, retirada motivada, recurso/contestação, proteção de dados e trilha de auditoria. | Acesso indevido, abuso, spam, plágio reportado, isolamento, restauração quando cabível; não prometer DRM absoluto. |
| WB-R09 | Integrar Eco mediante contratos e adapters; disponibilidade de outros produtos não bloqueia leitura de conteúdo já baixado. | Login/sync com identidade Eco real quando disponível, falha de provider explícita, execução standalone e grants. |
| WB-R10 | Operação pública segura: HTTPS, rate limits, logs sem segredos, backup e restore, migração, quotas e monitoramento. | Threat model, testes de autorização, restauração de banco/blobs, falha de rede/servidor, métricas e evidência de publicação. |
| WB-R11 | Primeiro lançamento de O Rei do Gado somente após entrega editorial integral e aprovação de publicação; sem notas internas. | Pacote aprovado, checksum, integridade, leitura e lançamento explícito, sem exposição de minuta. |

## Hipóteses técnicas a investigar (não decisões finais)
- C#/.NET LTS, ASP.NET Core e renderização web server-side com interatividade seletiva. Comparar Razor Pages, Blazor e alternativas pertinentes. Web público precisa de URLs estáveis, conteúdo acessível e indexação conforme política; área privada não indexável.
- Clientes nativos em C# com Avalonia e/ou .NET MAUI conforme suporte e provas em Android, iOS, Windows, macOS e Linux; comparar experiência nativa, UI de leitura, acessibilidade e maturidade, reuso do Eco e manutenção. Não impor WebView ou PWA como substituto de cliente nativo sem análise. Compartilhar domínio/contratos quando justificado, não duplicar fonte de verdade. Avaliar custo de toolchain iOS/macOS, signing e distribuição em lojas.
- Monólito modular inicial candidato; domínio e API próprios, armazenamento transacional e blobs sob ownership; PostgreSQL/EF Core candidatos e SQLite local nos clientes, alinhados à plataforma Eco. Sem decisão estrutural de banco/IdP/schema/sync antes de provas. Qnax é ambiente inicial candidato, não obrigatório; capacidade, tráfego, backup e custos ainda não medidos.
- Progresso por referência de edição/capítulo/âncora estável, sync idempotente, eventos/ACK e política de conflitos; leitura offline local e exportação EPUB quando autorizada; não equiparar cache de navegador a backup ou prometer revogação de cópias já baixadas.
- Pesquisa a aprofundar: Royal Road e Wuxiaworld (publicação serial e UX), Wattpad (autoria/comunidade e políticas), AO3 (tags, filtragem e governança comunitária), Kavita (C# e biblioteca), Foliate (leitura/reflow), EPUB 3.3 e WCAG 2.2. Fontes oficiais: https://www.w3.org/TR/epub-33/ ; https://www.w3.org/TR/WCAG22/ ; https://github.com/Kareadita/Kavita ; https://github.com/johnfactotum/foliate-js ; https://learn.microsoft.com/aspnet/core/ ; https://docs.avaloniaui.net/ ; https://learn.microsoft.com/dotnet/maui/ . Abrir código e issues, comparar licenças, perfis, limitações e experiência real; lista não equivale a auditoria.
- Investigar legislação aplicável (LGPD, Marco Civil, direitos autorais, proteção de menores e regras de distribuição), termos, moderação e operação antes de abertura pública; não cristalizar interpretação legal sem verificação atual. Segurança de uploads, abuso, dados de menores, material denunciado e privacidade exigem especificação e testes.

## Próxima fase da fundação
G0: mandato registrado nesta proposta documental, integração pendente. G1: dossiê 01–07 cobre os domínios, pesquisa focal realizada; completar lacunas e obter revisão independente antes de declarar aceite. G2: requisitos rastreáveis candidatos em 06, arquitetura em 04, decisões em 07; provas críticas, ADRs e revisão independente ainda pendentes. G3: após autorização de código e G2 da fatia, testes, CI e integração governada. G4: artefatos, distribuição, restore, segurança e lançamento. Sem novo roadmap concorrente: decompor em dossiê e issues canônicos conforme protocolo §10. Sem data, custo ou release presumidos. Decisões em aberto: modelo comercial, políticas de conteúdo e direitos de distribuição/exportação, idade mínima, publicação automática vs revisão baseada em risco, tecnologia UI/IdP/storage/sync, domínio/hosting e etapas de distribuição. Abertura a qualquer escritor e suporte às plataformas são direção firme, não hipóteses.
