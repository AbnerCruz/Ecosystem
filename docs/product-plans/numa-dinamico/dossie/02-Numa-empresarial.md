# 02 — Numa empresarial: capacidades, aplicações e adaptabilidade

[Índice](00-Indice.md) · Anterior: [Excel](01-Numa-versus-Excel.md) · Próximo: [Banco e Inspector](03-Banco-de-dados-e-Inspector.md)

## 1. Posicionamento e limites

Três áreas de potencial: gestão do conhecimento, inteligência operacional e automação de processos internos. A possibilidade comercial é oferecer um ambiente configurável para a operação de empresas, não competir apenas com planilhas. A avaliação abaixo é de adequação funcional dos mecanismos encontrados, não certificação de maturidade, segurança ou disponibilidade comercial.

| Aplicação | Adequação atual estimada |
|---|---|
| Base de conhecimento corporativo, documentação técnica, procedimentos operacionais | Alta |
| Relatórios gerenciais, padronização documental, treinamento | Alta |
| Análise de dados e indicadores | Boa |
| Inspeções de qualidade, gestão de projetos, controle de produção | Adaptável |
| CRM e estoque | Adaptável |
| Gestão financeira e automação administrativa | Parcial |
| ERP completo | Insuficiente |

## 2. Capacidades de maior adequação

**Conhecimento corporativo.** Manuais, procedimentos, especificações, decisões, pesquisas, experiências. Exemplo: “Quais foram os problemas recorrentes na máquina 07 e como foram resolvidos?”. A IA dispõe de mecanismos de evidência e recuperação de notas, seções, linhas e revisões. A resposta pode indicar fontes, mas a qualidade depende de registros, permissões e verificação. Preserva conhecimento quando funcionários saem.

**Padronização.** Modelos, formulários, campos obrigatórios, propriedades, checklists. Exemplo de POP 007, revisão 03, setor acabamento:

- [x] Verificar equipamentos de proteção
- [x] Inspecionar equipamento
- [x] Conferir ordem de produção
- [ ] Verificar dimensões da peça
- [ ] Inspecionar acabamento
- [ ] Registrar conclusão

Progresso 3/6 = 50%. O Numa possui indicadores nativos baseados em checklists e modelos preenchíveis. O protótipo da conversa permitia marcar tarefas e atualizava a porcentagem. Não é uma homologação de segurança industrial nem substitui procedimentos obrigatórios.

**Inteligência operacional.** Analisar exportações de sistemas de produção, desperdício, produtividade e turnos. Exemplo:

````markdown
```dados
fonte: producao.csv
calcular perda = produzidas - aprovadas
agrupar por setor: soma(perda) como total
ordenar por total desc
gráfico barras setor total
```
````

A análise entra em uma nota com interpretação e ações. Não implica captura automática de máquinas ou integração MES já pronta.

**Treinamento.** Transformar documentação em materiais didáticos, avaliações, apresentações, flashcards e vídeos explicativos. Um recém-contratado consulta a IA e acompanha seu próprio progresso. Gestão formal de certificações, validade, matrículas e acompanhamento centralizado por funcionário exige desenvolvimento.

## 3. Adaptações por departamento

| Departamento | Adaptação possível |
|---|---|
| Produção | Registro de peças, produtividade, ordens |
| Qualidade | Inspeções e não conformidades |
| Manutenção | Histórico de máquinas e ocorrências |
| Comercial | Clientes e propostas |
| Financeiro | Receitas, despesas, orçamentos |
| RH | Fichas, integração e treinamento |
| Logística | Conferência de mercadorias |
| Engenharia | Cálculos e especificações |
| Administração | Atas, solicitações, relatórios |
| Segurança do trabalho | Checklists e registros de ocorrências |

O sistema declarativo de plugins oferece painéis, botões, comandos, estado, eventos e operações sobre notas, condicionadas a permissões. Formulários, propriedades, modelos, gráficos, consultas e plugins podem ser combinados. Nem toda configuração precisa de C#; nenhuma dessas adaptações é apresentada como produto pronto. Um fluxo de registros centralizados e relacionais necessita persistência e integração (03, 05, 08).

## 4. Caso ilustrativo: metalúrgica de 80 funcionários

Organização da área de trabalho:

```text
Metalúrgica/
  Produção/         Ordens de produção; Registros de turno; Indicadores
  Qualidade/        Inspeções; Não conformidades; Planos de ação
  Manutenção/       Máquinas; Histórico de falhas; Procedimentos
  Engenharia/       Especificações; Cálculos; Projetos
  Recursos humanos/ Treinamentos; Manuais; Integração
  Administração/    Relatórios; Reuniões; Planejamento
```

### 4.1 Operador registra a produção

| Campo | Valor ilustrativo |
|---|---|
| Operador | Operador 01 |
| Turno | Noturno (alternativa Diurno) |
| Peças produzidas | 850 |
| Peças rejeitadas | 23 |
| Ocorrência | Desgaste prematuro do disco abrasivo |
| Aprovadas | 827 |
| Taxa de rejeição | 2,71% |

Fórmulas: `aprovadas = produzidas - rejeitadas`; `taxa = rejeitadas / produzidas * 100` (quando produzidas > 0). A simulação anterior usava campos editáveis, seleção de turno, limites 0 ≤ rejeitadas ≤ produzidas, resultado em tempo real e cópia do registro. O motor de formulários tem tipos, visibilidade e validação; a integração automática com base operacional central ainda é uma adaptação.

### 4.2 Supervisor acompanha indicadores

| Dia | Produzidas | Aprovadas |
|---|---:|---:|
| Seg | 2300 | 2240 |
| Ter | 2600 | 2510 |
| Qua | 2450 | 2398 |
| Qui | 2700 | 2620 |
| Sex | 2400 | 2350 |
| Total | 12450 | 12118 |

Rejeições: 332; qualidade 97,33%. Gráfico de barras: produzidas e aprovadas por dia. Gráfico de pizza: acabamento 156, dimensional 86, material 54, outros 36. Dados fictícios. Motor atual suporta processamento e gráficos; dashboard unificado é uma demonstração proposta.

### 4.3 IA investiga

Solicitação: “Compare os registros de produção, identifique as principais causas de rejeição, consulte o histórico de manutenção e proponha ações corretivas”. A IA pode consultar dados e documentação e produzir relatório com evidências. Não deve inventar causalidade nem executar mudanças operacionais críticas sem autorização. A arquitetura deve conectar dados autorizados, não depender de a IA reconciliar cópias manualmente.

### 4.4 Ações resultantes

Meta: rejeição de 1,5%.

| Ação | Responsável | Estado |
|---|---|---|
| Inspecionar ferramentas abrasivas | Manutenção | Concluído |
| Revisar procedimento de acabamento | Engenharia | Em andamento |
| Treinar operadores | Qualidade | Pendente |
| Medir resultado após intervenção | Produção | Pendente |

O resultado da análise torna-se documentação operacional reutilizável, em vez de ficar apenas no chat. Gestão formal de responsáveis, prazos, autorização e auditoria exige infraestrutura própria.

## 5. Pacotes empresariais sobre uma única plataforma

Propostas: Numa Industrial (produção/qualidade/manutenção), Comercial (clientes/produtos/vendas), Engenharia (projetos/inspeções/cálculos), Educação (cursos/materiais/avaliações), Escritório (documentos/projetos/processos), Financeiro (orçamentos/despesas/indicadores). Não seis bases de código, mas configurações de modelos, formulários, plugins, ferramentas, agentes e estruturas. Potencial econômico: reduzir duplicação de manutenção. Risco: criar variantes difíceis de atualizar ou configurar, exigindo contratos de extensão e versionamento.

## 6. Referências competitivas

| Sistema | Área |
|---|---|
| Notion, Confluence, SharePoint | Conhecimento, documentação e colaboração |
| ClickUp | Processos e projetos |
| Excel | Análise de dados |
| Power Apps, Airtable | Aplicações internas e registros estruturados |
| Obsidian | Conhecimento interconectado |
| Microsoft Copilot | IA empresarial |
| Moodle | Treinamento |

A comparação conceitual anterior foi Notion + Power Apps + Confluence, acrescidos de computação científica e IA operacional; não é equivalência de produtos. Ver Coda e Power Fx no [07](07-Estudo-de-referencias-e-alternativas.md).

## 7. Barreiras à adoção corporativa

| Requisito | Importância |
|---|---|
| Sincronização multiusuário confiável, identidade corporativa, permissões por departamento e cargo | Crítica |
| Auditoria centralizada, backup/recuperação de desastres, administração central | Crítica |
| Governança e privacidade da IA | Crítica |
| Banco de dados transacional, integrações externas, aprovações formais | Alta |
| Automação persistente em servidores | Alta |

Permissões locais de plugins e controles de ferramentas de agentes não equivalem a autorização multiusuário. Controlar envio de conteúdo confidencial a provedores externos. Não recomendar substituição imediata de ERP consolidado, sistema fiscal, MES ou infraestrutura crítica. Um piloto local e complementar é mais plausível.

## 8. Potencial comercial (avaliação qualitativa anterior)

| Área | Potencial /5 |
|---|---:|
| Conhecimento | 5 |
| Documentação técnica | 5 |
| Treinamento | 4 |
| Análise operacional | 4 |
| Aplicações internas personalizadas | 5 |
| Projetos | 3 |
| Substituição de ERP | 2 |

Notas subjetivas, não pesquisa de mercado ou maturidade. Segmentos iniciais sugeridos: pequenas indústrias, escritórios de engenharia, consultorias. Diferencial a testar: cada organização cria ferramentas sobre o próprio conhecimento, sem implementar um aplicativo por operação. Essa hipótese conduz ao banco, Inspector e modelo semântico.

## 9. Fontes internas

[VaultPlugin](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Plugins/VaultPlugin.cs), [Forms](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Forms.cs), [NoteTemplateEngine](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/NoteTemplateEngine.cs), [KnowledgeIndex](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/KnowledgeIndex.cs), [AssistantEvidenceTools](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Assistant/AssistantEvidenceTools.cs), [DataQuery](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Data/DataQuery.cs). Auditoria estática, sem implantação empresarial nem testes de segurança.
