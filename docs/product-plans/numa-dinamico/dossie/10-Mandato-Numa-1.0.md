# 10 — Mandato de produto e desenvolvimento: Numa Dinâmico 1.0

**Data:** 27/11/2026  
**Natureza:** orientação do proprietário consolidada a partir da conversa; requisitos de execução e critérios técnicos propostos para operacionalizá-la.  
**Projeto:** AbnerCruz/Ecosystem, `apps/urbe`.  
**Precedência:** este documento atualiza a direção de produto dos relatórios [00](00-Indice.md) a [09](09-Confronto-e-reconsolidacao-arquitetural.md). Os relatórios continuam obrigatórios como evidência, pesquisa e histórico. Suas recomendações não constituem limites ao mandato atual. Não confundir decisões do proprietário com recomendações técnicas ainda sujeitas a estudo.

## 1. Decisão do proprietário

> Numa não é um livro de receitas, é uma cozinha.

O Numa deve ser um ambiente de autoria e construção de propósito geral, dinâmico, interativo e computacional. A pessoa deve poder elaborar suas próprias estruturas, relações, regras, interfaces, documentos e fluxos de trabalho, sem depender de o desenvolvedor prever seu caso de uso. A liberdade de construção é parte do produto, não uma concessão reservada a programadores.

A versão existente será considerada a última versão prototipada. Ela é uma fonte de conhecimento sobre o produto: demonstra capacidades, registra decisões, experimentos, soluções, problemas e feedbacks. Não é uma arquitetura que a versão final seja obrigada a conservar.

A próxima versão é a primeira versão estável de lançamento do Numa Dinâmico, não outra beta nem uma demonstração parcial. O agente deve estudar o produto integralmente e, a partir desse entendimento, construir a nova implementação desde os fundamentos. A reescrita é uma decisão de direção; reutilizar uma biblioteca, algoritmo, teste, contrato, especificação ou componente comprovadamente adequado continua uma possibilidade técnica, desde que deliberada, justificada e não resulte na reprodução acrítica da arquitetura prototipada.

O proprietário delega a investigação e as escolhas técnicas ao agente. Não delega a redefinição arbitrária da finalidade do Numa nem a supressão de capacidades desejadas para facilitar a implementação.

## 2. Correção conceitual dos estudos anteriores

A expressão “dinamismo não universal”, utilizada nos relatórios anteriores, não expressa adequadamente a intenção do proprietário. Distinguem-se:

- **Universalidade de capacidade:** o sistema deve oferecer mecanismos de estruturação, referência, computação, composição, interação e transformação aplicáveis transversalmente às informações, quando fizerem sentido. O usuário decide o que construir e como combinar esses mecanismos.
- **Escolha de comportamento:** uma informação pode ser literal, referenciada, derivada, mutável, temporal, versionada, congelada ou interativa por escolha de seu autor ou de quem detenha autoridade sobre ela. Não impor uma dessas modalidades segundo a categoria de documento.
- **Integridade de execução:** definir semântica consistente, permissões explícitas, tratamento de erros, transações, recuperação e isolamento de código. Essas propriedades tornam a construção confiável; não devem ser confundidas com limitações arbitrárias de uso.

Um contrato pode ser dinâmico durante a autoria e possuir uma versão assinada imutável; um romance pode usar referências vivas, estados históricos ou ambos; um relatório pode ser congelado ou atualizar-se continuamente. Não cabe ao Numa decidir unilateralmente o comportamento com base em rótulos como “romance”, “contrato”, “financeiro” ou “científico”. Cabe fornecer os mecanismos, tornar as consequências compreensíveis e respeitar a escolha.

A leitura pode avaliar expressões e interfaces; ações que modificam estado podem existir em documentos e componentes. Sua ocorrência, autoridade, gatilho, persistência e efeitos precisam ser definidos. Não bloquear uma capacidade por ser poderosa, mas não atribuir autorização de escrita a qualquer conteúdo simplesmente por ele ter sido aberto.

Assim, as tabelas do relatório 09 que classificam informações por comportamento são exemplos de escolhas possíveis, não regras obrigatórias. A recomendação anterior de evitar reescrita integral está superada pela decisão expressa do proprietário. As fases e tecnologias sugeridas nos relatórios são hipóteses de engenharia, não ordens de implementação definitivas.

## 3. Objetivo da primeira versão

Entregar um produto coerente que realize o conjunto de capacidades efetivamente desejadas e reconciliadas a partir de toda a evidência disponível, sem se limitar à reprodução visual do protótipo nem à implementação isolada do exemplo de variáveis.

O produto deve permitir que o usuário componha seus próprios sistemas: desde uma nota simples até um universo ficcional estruturado, uma pesquisa científica, uma aplicação de controle de estoque, uma publicação, um curso ou um painel interativo. Não construir seis aplicativos verticais rígidos para simular generalidade. Construir fundamentos extensíveis, com experiências de uso acessíveis e recursos especializados quando úteis.

O exemplo mínimo do proprietário continua sendo obrigatório como prova: declarar `@PersonagemA = Claudio`; referenciar `@PersonagemA` no editor; apresentar `Claudio` na leitura e na exportação; localizar e alterar a declaração pelo Inspector; manter a vinculação e permitir reutilização em outras notas conforme o escopo escolhido. A sintaxe final e a representação persistente devem ser estudadas, mas o comportamento não pode desaparecer.

## 4. Fase obrigatória anterior à implementação: entendimento integral

Não escrever código de produto, fazer scaffolding, escolher prematuramente uma arquitetura definitiva, acrescentar dependências ou iniciar a implementação até concluir o estudo. Documentos, inventários, leitura de código, análise de histórico, execução de testes existentes e medições não invasivas são atividades de estudo. Se uma decisão depender de um experimento que exija código novo, explicitar essa incerteza no relatório; executar o experimento isolado somente após o gate de entendimento, antes de comprometer a arquitetura definitiva. Não disfarçar implementação de produto como pesquisa.

### 4.1. Fontes obrigatórias

- [ ] Ler integralmente os dez documentos anteriores, na ordem do [índice](00-Indice.md), inclusive exemplos, ressalvas e referências.
- [ ] Fixar o commit real do protótipo no início e inventariar projetos, dependências, plataformas, arquivos, configurações, ativos, documentação, testes, infraestrutura de build, release e distribuição. O hash de árvore citado no dossiê não substitui o hash de commit.
- [ ] Ler todo o código relevante do produto e seus contratos compartilhados no Ecosystem; não se limitar a nomes de arquivos ou a amostras de métodos. Identificar código ativo, legado, experimental, dependências externas e limites de plataforma.
- [ ] Reconciliar documentos de produto (incluindo consolidações 2.5 e 2.6 e decisões posteriores), ADRs, issues, PRs, changelogs, releases, relatórios de crashes, logs, testes e feedbacks que estejam efetivamente acessíveis.
- [ ] Localizar as orientações e conversas do proprietário registradas nos documentos ou disponibilizadas ao agente. Não supor acesso a conversas privadas que não foram fornecidas. Registrar qualquer fonte ausente, lacuna, contradição e impacto.
- [ ] Estudar o funcionamento real do protótipo: executar os fluxos e testes existentes onde o ambiente permitir, observar telas e interações, persistência, recuperação, desempenho e integração entre recursos. Separar evidência estática de evidência de execução.
- [ ] Pesquisar alternativas externas com fontes primárias, documentação, código aberto e experiências de uso; utilizar os estudos do dossiê como ponto de partida, não como conclusão irrevogável.
- [ ] Confrontar alternativas entre si, com os desejos do proprietário e com as restrições reais de Android, desktop, armazenamento, formatos e distribuição.

### 4.2. Entregáveis de entendimento

- [ ] Inventário de capacidades existentes, desejadas, incompletas, rejeitadas, legadas e ainda incertas, com fonte, estado e rastreabilidade.
- [ ] Mapa de cada subsistema, dependência, contrato, fonte autoritativa, projeção, evento, operação, estado de sessão e caminho de leitura e escrita.
- [ ] Mapa de UX integral: arquitetura de informação, navegação, telas, componentes, estados vazios, fluxos, teclado, gestos, foco, acessibilidade, recuperação, erros, responsividade e relação entre interfaces. O Numa não pode ser uma coleção de telas desconexas.
- [ ] Catálogo de formatos, esquemas, identidades, modelos persistentes, dados privados, dados compartilhados, caches, histórico, importação, exportação e migração.
- [ ] Matriz de feedbacks, problemas e requisitos: cada entrada recebe uma interpretação, evidência, decisão de tratamento, teste de aceite e destino na nova versão. Não marcar uma entrada como resolvida por intenção.
- [ ] Especificação do produto final, incluindo experiências comuns sem programação e mecanismos avançados de autoria e construção.
- [ ] Mapa da arquitetura-alvo, interfaces, contratos semânticos, armazenamento, runtime, renderização, operações, integração, extensibilidade e fronteiras de segurança. Explicar alternativas descartadas, custo, risco e justificativa.
- [ ] Plano executável baseado em checkboxes, dependências, critérios de conclusão, regressões e matriz de release. Não deixar componentes declarados como “disponível em breve” para substituir uma capacidade obrigatória da versão estável.

### 4.3. Gate de entendimento antes de código

O agente deve demonstrar cobertura rastreável, e não declarar “entendi 100%” sem evidência. O gate exige que os artefatos acima estejam completos quanto às fontes disponíveis, que os fluxos essenciais estejam explicados de ponta a ponta, que os requisitos estejam reconciliados e que a arquitetura proposta seja justificável. Incertezas experimentais devem possuir método de resolução e critérios de decisão, não ser tratadas como fatos.

Se faltar um requisito essencial que não seja inferível com segurança ou se houver conflito real de direção de produto, tornar o bloqueio explícito. Questões de engenharia delegadas devem ser resolvidas com pesquisa e experimentos, não devolvidas rotineiramente ao proprietário. Não utilizar o estudo infinito como pretexto para adiar a implementação após demonstrado o entendimento necessário.

## 5. Cobertura transversal da nova arquitetura

O agente deve investigar e especificar, no mínimo, as relações entre os seguintes domínios. Esta lista não substitui o inventário integral nem determina a divisão em módulos.

| Domínio | Questão que precisa estar resolvida |
|---|---|
| Modelo de informação | Identidade, valores, tipos, entidades, coleções, relações, escopos, versões, origem e referências |
| Linguagem e expressões | Declarações, funções, regras, consultas, diagnóstico, ergonomia, extensibilidade, matemática e unidades; escolha de gramática e motores fundamentada |
| Runtime dinâmico | Dependências, invalidação, recálculo, eventos, estado, tempo, ciclos, cancelamento, isolamento, limites de recursos e ações autorizadas |
| Banco de dados | Criação pelo usuário, esquemas, integridade, relações, consultas, operações transacionais, persistência e recuperação; fronteiras entre banco, arquivos e índices |
| Vault e armazenamento | Portabilidade, identidade, alterações externas, consistência, backup, migração, falhas de I/O, Android SAF e desktop |
| Inspector e Explorer | Descoberta, criação, busca, edição, referência, dependências, tipos e inspeções especializadas; operar sobre os dados reais |
| Editor e autoria | Texto comum, referências, edição visual/fonte, código, componentes, seleção, undo/redo e preservação semântica |
| Formulários e interfaces | Controles vinculáveis, validações, ações, composição, modelos, experiências interativas e interfaces especializadas |
| Dados e matemática | Consultas, tabelas, gráficos, fórmulas, cálculo simbólico e numérico, unidades e integração de entradas/saídas |
| Conhecimento | Notas, tags, busca, backlinks, grafos, relacionamentos, incorporação e proveniência |
| Publicações | Composição, fontes, estados vivos ou fixados, fidelidade, exportação multiformato, livros, artigos, slides e outros formatos aprovados |
| Audiovisual | Motion graphics, código, cenas, propriedades, componentes, áudio, narração, transcrição, timeline, prévia e produção |
| Leitura e estudo | Leitores, seleção de fontes, anotações, progresso, flashcards, questionários, mapas, sessões e materiais adaptativos |
| IA e agentes | Ferramentas semânticas, contexto, aprovações, execução, memória, persistência, delegação, privacidade e recuperação |
| Extensibilidade | Plugins, APIs, temas, personalização, permissões, comandos, eventos e automação |
| Experiência e plataforma | Android como plataforma prioritária conforme histórico de produto, desktop conforme escopo aprovado, desempenho, acessibilidade, ergonomia e instalação |
| Operação | Testes, observabilidade, diagnóstico, documentação, atualização, distribuição e critérios de release |

Não impor SQLite, Power Fx, NCalc, Wasmtime, um formato proprietário, um modelo de classes, uma arquitetura de camadas específica ou uma divisão fixa de escopos só porque apareceram nos relatórios. São candidatos ou precedentes. A escolha final deve resultar do confronto técnico e dos requisitos. A capacidade de programação convencional é uma possível superfície do Numa, não pré-requisito para usar seus recursos dinâmicos.

## 6. Implementação do produto após o gate

- [ ] Preservar o protótipo identificável e recuperável por commit/tag e usar uma frente de desenvolvimento rastreável. Não apagar histórico, feedbacks nem dados do usuário em nome da reescrita.
- [ ] Implementar a arquitetura escolhida de forma coerente, com testes desde os fundamentos e integrações verticais que demonstrem o produto em uso. Não reproduzir cada classe antiga por obrigação; preservar capacidades, requisitos e evidências pertinentes.
- [ ] Validar cedo a referência de personagem de ponta a ponta, incluindo persistência, Inspector, edição, leitura, exportação, IA e integridade após reabertura. Esse experimento é um teste do fundamento, não a entrega final.
- [ ] Integrar todas as capacidades reconciliadas no inventário, incluindo os fluxos menos convenientes para a nova arquitetura; não substituir recursos reais por mocks ou controles sem efeito.
- [ ] Demonstrar experiências de construção abertas, não apenas modelos prontos: narrativa, cálculo e ciência, aplicações com banco de dados, documentos interativos, gráficos, formulários, agentes e produção de artefatos. Usar casos diferentes para provar generalidade, não para criar produtos verticais rígidos.
- [ ] Revisar integração, desempenho, ergonomia, segurança, recuperação e compatibilidade continuamente; registrar falhas, decisões e regressões e corrigir as causas.
- [ ] Manter os checkboxes respaldados por evidência e resultados, com commits e registros correspondentes. Não marcar concluído por existência de código ou documento de planejamento.

## 7. Gate de lançamento: Numa 1.0

A versão 1.0 não é apenas uma alteração no número da versão. A nomenclatura estável corresponde a um produto funcional, verificável e entregável.

- [ ] Todos os requisitos obrigatórios reconciliados possuem implementação e teste de aceitação; desvios de escopo são explícitos e não decididos por conveniência do agente.
- [ ] Fluxos transversais funcionam em integração: criar, editar, referenciar, manipular, computar, consultar, salvar, fechar, reabrir, recuperar e exportar.
- [ ] Integridade de dados testada, incluindo migração do protótipo quando aplicável, backups, reversão, gravações interrompidas, conflitos e referências quebradas. Não modificar dados reais do usuário durante testes.
- [ ] Testes unitários, integração, interface, regressão e desempenho executados nas plataformas e ambientes efetivamente disponíveis. Resultados, falhas, limites e cobertura documentados.
- [ ] Verificação Android com instalação e uso do APK; teste em aparelho representativo do perfil pretendido, quando disponível. Emulação não deve ser apresentada como teste físico.
- [ ] Interface avaliada por fluxos completos, com evidência visual e interação real; nenhum controle central meramente decorativo ou fluxo essencial inacabado.
- [ ] Documentação de uso, referência de linguagem e extensibilidade, notas de release, instruções de atualização/migração, limitações conhecidas e procedimentos de recuperação entregues.
- [ ] Build reproduzível e verificações de distribuição aprovados; APK instalável publicado conforme o fluxo de integração e releases autorizado do Ecosystem. Versão estável, sem sufixo beta ou alpha, conforme a direção expressa do proprietário.
- [ ] Relatório final vincula requisitos, testes, evidências, commits, release e artefatos. Não declarar lançamento validado quando uma prova obrigatória estiver indisponível.

Se algum gate não puder ser verificado por falta de credenciais, ambiente, dispositivo ou decisão essencial, registrar o impedimento com precisão e continuar as frentes independentes possíveis. Não falsificar evidência, não esconder limitações e não alterar o escopo unilateralmente para produzir uma release que só pareça completa. O `/goal` determina continuidade até o resultado verificável, não autoriza ignorar bloqueios objetivos.

## 8. Texto sugerido para o /goal

```text
/goal Entregue a primeira versão estável e lançável do Numa Dinâmico, Numa 1.0, conforme o mandato 10-Mandato-Numa-1.0.md e todos os relatórios 00 a 09 do dossiê anexo. Considere a versão atual o último protótipo e reconstrua o produto a partir de seus fundamentos, usando o protótipo como evidência, não como arquitetura obrigatória. Antes de escrever qualquer código de produto, leia integralmente o dossiê, estude todo o código atual e suas relações internas, reconcilie decisões, feedbacks, erros e requisitos, pesquise alternativas e estabeleça a especificação integral do produto, da UX à persistência e ao runtime. Documente o entendimento e satisfaça o gate de estudo antes da implementação. O Numa é uma cozinha, não um livro de receitas: forneça mecanismos de construção gerais, dinâmicos, interativos e combináveis; não imponha limitações de uso por conveniência técnica. Preserve a liberdade de escolha do usuário e a integridade do sistema. Execute o plano completo, com rastreabilidade, testes e correções, sem parar em uma demonstração, fase parcial ou beta. Finalize somente com a release estável e o APK verificável, conforme os critérios de lançamento; se houver bloqueio objetivo, registre-o e avance em tudo que for independente, sem simular conclusão.
```

## 9. Registro de alcance

A decisão de reescrever e tratar a implementação anterior como protótipo vem do proprietário. Os gates, matrizes, critérios de rastreabilidade e a proposta de preservação do protótipo são uma operacionalização técnica, não afirmações de que a nova arquitetura já foi decidida. A existência de feedbacks e estudos substanciais não prova que todos os requisitos estejam completos; a primeira obrigação do agente é justamente verificar a cobertura. Este documento não modifica código, não executa o agente nem cria uma release.
