# 07 — Cozinha interprodutos: recursos, capacidades e agentes

O objetivo não é criar botões codificados Numa→Mai→Lunet→Fantasy. Cada produto publica operações de domínio autorizadas, descobríveis e combináveis; agentes e usuários compõem estratégias. Um catálogo de capabilities não é autorização.

### Contratos candidatos (ECO-CAP)
ResourceRef = provider estável + tipo + ID + revisão opcional + seletor; metadados seguros, provenance e direitos. CapabilityDescriptor = ID/versão, descrição, schemas input/output, erros, efeitos (read/write/execute/publish), recurso/escopo, permissões, requisitos de runtime, idempotência, cancelamento, custo/limites, disponibilidade e compatibilidade. Registro de providers declara onde a operação executa (local, servidor, worker), saúde e versão. Descoberta retorna apenas metadados que o chamador pode ver. Invocação valida token audience, usuário/organização/agente, grant, revisão, parâmetros e quota; resposta inclui operação, estado, recurso/artefato e proveniência. Eventos: ID, origem, tipo/versão, escopo, revisão, cursor; não transportar segredos. Repetição segura, erros estruturados, cancelamento, timeout e recuperação.

MCP é candidato de interoperabilidade com agentes, não substituto de identidade, permissões ou operações de domínio. Investigar adapters para contratos atuais do Eco, recursos, ferramentas, transporte remoto, autenticação e eventos; impedir token passthrough/confused deputy. APIs para humanos, agentes e automações devem compartilhar as mesmas invariantes.

### Delegação (ECO-GRANT)
Proprietário ou autoridade com direito de delegar seleciona recurso/projeto, operações, agente/organização, duração, orçamento e condições. Delegado não expande autoridade, não concede a si mesmo, não acessa credenciais. Revalidação em execução, revogação em cascata, aprovação ligada ao hash exato de ação sensível, auditoria mínima e visível ao autorizado. Leitura de documento não autoriza executar instruções nele. Conteúdo/asset remoto é não confiável; sandbox, proteção SSRF, limites de CPU/RAM/tempo/rede, validação de arquivos e proteção contra prompt injection. Agente escolhe estratégia dentro de concessão, não recebe acesso root.

### Modalidades
Referência viva (resolve versão atual autorizada), referência histórica, cópia independente, derivação com proveniência, snapshot de execução, vinculação bidirecional explicitamente autorizada. Não transformar todas as entidades em um schema universal. Adaptadores por domínio com mapeamento explícito, schema validado, referência quebrada diagnosticada e opção de congelar resultado. Autoridade original não é sobrescrita por derivação. Acesso/licenças verificadas para redistribuição, não só leitura.

### Prova vertical de produto (ECO-COMP-01)
1. Numa possui projeto com notas, bancos, imagens, pesquisa, artigos, regras e GDD. Usuário seleciona escopo e concede leitura/snapshot ao destinatário Mai; preview e direitos visíveis.
2. Mai recebe referência ou pacote com manifesto e revisões, interpreta conteúdo e cria missão; agentes definem estrutura livre de trabalho e descobrem tools reais.
3. Agentes descobrem capacidades Lunet de criar projeto, consultar assets, editar fontes, compilar, executar/testar e produzir artefato. Concessões limitadas ao projeto, assets licenciados, orçamento e workspace. Worker remoto pode operar sem aparelho, mas runtime e ferramentas remotas exigem implementação/prova; se só local, aguardar disponibilidade sem fingir execução.
4. Agentes produzem projeto jogável, evidência de testes, documentação e resultado referenciado. Publicação/compra/alteração destrutiva exige política explícita.
5. Meses depois Fantasy descobre projeto Lunet com acesso concedido; consulta código, regras, dados e assets autorizados; agente propõe ruleset adaptado para mesa, valida schema e testes de regras, usuário revisa quando necessário. Preservar segredos do mestre e licenças. Tempo real não equivale automaticamente a turnos; derivação é autoria.
6. Jogadores recebem convites Eco, instalam Fantasy, participam da campanha; estado canônico de regras e sessão valida ações, sincroniza e retoma.

### Prova não antecipada (ECO-COMP-02)
Um avaliador escolhe fluxo diferente após publicação dos contratos (ex.: relatório de campanha para Numa ou documentação e pesquisa a partir de um projeto). Nenhuma integração específica pode ser adicionada para passar o teste. A composição deve usar operações genéricas existentes, respeitar domínio/autoridade e falhar explicitamente se capacidade ausente. Não exigir que todo recurso seja acessível; exigir desenho extensível e descoberta honesta.
