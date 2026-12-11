# 07 — Confronto crítico e registro de decisões
Autoridade das diretrizes do proprietário: ADD-0039/DEC-0073 e 00. As decisões abaixo de engenharia são recomendações candidatas, a formalizar em ADR/DEC apropriado antes de produção estrutural. Não alterar autoridades Eco nem criar contrato paralelo.

| Tema | Alternativa recomendada e razão | Rejeitada / adiada | Evidência e condição |
|---|---|---|---|
| Produto | plataforma aberta, biblioteca e Studio próprios | biblioteca privada, obrigar Numa/Mai | D01–08; dono de plataforma não dono de todos livros |
| Web | ASP.NET Core SSR/Razor, interatividade local seletiva | SPA pesada/circuito obrigatório para cada página | S11; P1 medir SEO, acessibilidade, offline |
| Nativo | Avalonia como primeira opção em teste | MAUI como única UI (Linux experimental); PWA como substituição de apps | S10, stack Numa; P1 por plataformas |
| Conteúdo | blocos semânticos estáveis e EPUB/Markdown como interchange | HTML/JS arbitrário de autor, PDF como texto canônico | S07,S08,S14, Numa export; P3 |
| Domínio | monólito modular C# e worker/outbox | microserviços, DB único de todo Eco, fila externa sem necessidade | P5, custo e isolamento; não fixar SGBD global |
| Dados | PostgreSQL candidato servidor, SQLite local, blobs por hash | copiar arquivo SQLite ativo entre dispositivos | Eco 06/17; P2/P5, decisões transversais |
| Progresso | edição+capítulo+âncora, causalidade e conflito visível | pixel, só porcentagem, relógio cliente ou max progress | C04–06,S06–07; P2 |
| Identidade | SSO Eco, servidor autoriza recurso | Hub proxy, token em URL, cadastro paralelo permanente | Eco 17; P4/IdP pendente |
| Integração | import explícito e grants, produtos autônomos | GitHub IPC, referências diretas a Urbe.Core/Mai | NN-002/015/022; prova de fluxo real |
| Autoria | aberta com autosave/backup/preview/publicação explícita | segurança de rascunho como premium, submissão literária compulsória | S01–04; regras de risco/UGC |
| Descoberta | busca, filtros, novidades e concluídos | ranking único otimizado por vício, publicidade invasiva | C07; medir usuários reais, explicar ranking |
| Moderação | política, denúncia/ação/recurso, idade/privacidade, operador responsável | aprovar publicação sem capacidade, depender apenas de IA | S13–15, ANPD/STF atuais; G4 bloqueado sem operacionalização |
| Monetização | recomendar início gratuito sem anúncios e medir custo | vender capítulo, assinatura, repasse antes de direitos/entitlement e regras | decisão comercial do proprietário pendente |
| Primeiro livro | edição final autorizada de O Rei do Gado em volume único | importar/publicar minuta, copiar bastidor/nota de trabalho | D04/R11; Editora no zkbooks |

## Questões realmente abertas
- WB-Q01: política de acesso comercial (gratuito, pago, doação, assinatura), repasse, anúncios; nenhuma cobrança autorizada. O proprietário deve decidir direção comercial antes de implementar pagamentos; recomendar início gratuito. 
- WB-Q02: direitos de distribuição e licença offline/export de terceiros; termos/licença não exclusivos como recomendação; revisão jurídica. Acesso público não equivale a licença de redistribuição.
- WB-Q03: conteúdo permitido, IA/autoria, menores, verificação de idade, regiões, política de moderação e responsáveis/SLA; decisões legais e operacionais necessárias antes de abertura. Não condicionar autoria a seleção estética da editora do proprietário.
- WB-Q04: IdP, SGBD, storage, sync e entitlement transversais já pertencem às pendências Eco-DP correspondentes em 17; não criar duplicata, apresentar evidência e propor opções ao responsável Eco.
- WB-Q05: UI/renderer, toolchain e versões alvo, assinatura e distribuição; decidir tecnicamente após P1, preservar 6 famílias. Escolha de assinatura/estágio e contratação seguem autoridade do proprietário.
- WB-Q06: domínio, capacidade Qnax, orçamento e operação (inclusive moderação/backup), dependem de medição, cotação e autorização de gastos. 
- WB-Q07: recursos de comunidade/descoberta avançada, busca/anotações/TTS/paginação; investigar UX e priorizar com evidência, não prometer funcionalidades ainda não especificadas.

Revisão de reconstruibilidade: não executada por agente independente nesta sessão. Pesquisa interna/externa focal, fontes e rastreabilidade estão em 01; ausência de testes empíricos e acesso Qnax explícita. Dossiê entregue como fundação de produto, não aceite G1/G2. Próximo passo de estudo: aprofundar código completo/commits fixados, licenças, testes de ferramentas, concorrentes lusófonos, operação/moderação e decisões transversais, depois P1–P6 quando autorizadas. Sem alterações no livro, servidor, código ou contratação.
