Modelo: Sonnet 5.5 (claude-sonnet-5-5, conforme o prompt do sistema). Esforço de raciocínio: não verificável pelo agente (o contexto traz apenas um marcador numérico "5", sem escala conhecida por mim).

# Revisão independente de coerência transversal — Issue #1101 (missão #1095)

Base: main 69838fca778c9f46d09de7b7577e37d4a96384b8 (merge do PR #1094). Revisão somente leitura. Não consultei nenhum arquivo do scratchpad de outros investigadores. Li: MANIFEST §0.1, §5.3, §47; AGENTS.md; ecosystem.json; docs/eco/README e 12–18; ADD-0038; DEC-0072 e DEC-0063..0071; protocolo §10; Issue #1095. Para sondar remissões, consultei também docs/proposals/eco-foundation/05, 06, 07, 10 (o README de docs/eco os chama de "candidatos"), ADR-0052 e ADD-0016.
Legenda: F = fato observado; I = inferência minha; P = proposta.

## 0. Achados mais graves (ordem de severidade)
1. (F) Não há fonte única do contrato transversal dentro de docs/eco: os critérios E-01..E-20, ECO-CAP, ECO-GRANT, ECO-COMP-01/02, HUB-01..10 vivem só em docs/proposals/eco-foundation (candidato, README.md:6), enquanto docs/eco/18-Transicao.md:27 e 12-Hub.md:21 os usam como cobertura/aceite "normativo". Normativo depende de candidato. Risco NN-001.
2. (F) HUB-11–15 são citados em um único parágrafo, sem texto individual (12-Hub.md:21; grep mostra que não existem em outro lugar). O protocolo §10.4 (linha 119) exige identificador, fonte, falhas, aceite e método de prova por requisito.
3. (F) Registro técnico não reflete a direção: ecosystem.json:79 ainda define o Hub como "Control Plane, Host geral, Registry e Launcher" e MANIFEST §5.3 (linhas 724-751) ainda lista "visualizar CI, tarefas, decisões pendentes, reconstruir a timeline", contrariando 12-Hub.md:3. ADD-0038:11 resolve por precedência, mas as duas descrições seguem vivas. Os nomes Mai/Fantasy/Numa/Lunet Hub e o mapeamento só existem em prosa (18-Transicao.md:16), não em ecosystem.json.
4. (F) Concept "Grant" e "Provenance/Rights" têm definições múltiplas sem autoridade declarada (seção 2).
5. (F) Duplicidade pré-existente de ID: dois arquivos ADD-0035 (ver seção 4).
6. (I) Execução remota/servidor: vários aceites (MAI-E02, E-08) exigem servidor e worker, mas a decisão está aberta (18-Transicao.md:29) e nenhum doc diz quem hospeda e opera o executor nem o que significa "Mai standalone" (NN-023).

## 1. Reconstrução de cada produto somente a partir de docs/eco

### 1.1 Hub (12-Hub.md, README, ADD-0038, 17)
Reconstruível: público (usuário final), superfícies lógicas (biblioteca, descoberta, conta, atividade; 12:5), nove jornadas com falha (12:7-17), três máquinas de estado (12:19), regras "sem ACK não anunciar sync" (12:19), SSO sem token em URL (12:11, 17:21), independência (12:3, 12:21).
Ambíguo ou impossível:
- Identidade técnica: Hub é "cliente igual aos demais; não proxy obrigatório" só no 06 (proposta, 06-Plataforma:3), não em docs/eco. O que o Hub possui como dado (biblioteca, dispositivos)? Nenhuma entidade de domínio do Hub existe (contraste com 14:13, 15:9, 16:9, que têm domínio).
- Autoridade do catálogo: 17:7 diz "catálogo assinado" sem dizer quem assina, onde as chaves vivem, nem como isso se relaciona com a classe `extreme` de chaves de assinatura (AGENTS.md, diretriz ADD-0035).
- Dois catálogos/launchers sem relação declarada: Catálogo de produtos do Hub (12:5, 17:7) e Asset Store/Game Store/Launcher do Lunet (14:8-10). Nome colidente: "Hub" abre "Lunet Hub" (14:3), que também tem "biblioteca, conta, launcher" (14:6). Qual conta/biblioteca é a autoridade?
- Modo sem conta: "Primeira abertura: criar/entrar em conta" (12:9) vs NN-003/NN-023. Só diz que há "apps locais disponíveis" sem rede (12:9); não diz se o Hub é usável sem conta, nem se produtos exigem conta no primeiro uso (15:6 diz que Mai "autentica conta/conecta instância").
- Canal de distribuição alternativo ao Hub (NN-023): não afirmado em docs/eco; só o catálogo do Hub é descrito. O canal direto existe em docs/distribution/direct-releases.md mas não é citado em docs/eco.
- Convites (12:14): "aceitar no domínio dono" não diz como o Hub encaminha (deep link? token?) quando o produto dono não está instalado.
- Plataformas: "Android e desktop" (12:21), mas nada sobre desktop de instalação (sem PackageInstaller); Windows? Linux? Não reconstruível.
- Plano de reuso "downloader/installer/cache atuais" (12:21): sem inventário do que existe em apps/hub; a auditoria (T1) não foi feita (18:27).

### 1.2 Numa (13-Numa.md + dossiê original por remissão)
Reconstruível apenas a camada de integração: tabela de semântica de sync/grant (13:5-13), aceites NUM-E01..07, sequência Numa→Mai (13:17).
Impossível sem o dossiê original (13:3 delega autoridade a docs/product-plans/numa-dinamico/dossie/10-Mandato-Numa-1.0.md): o que o Numa é como produto. Isto é aceitável pelo protocolo §10.5 (fontes canônicas incluem o dossiê), mas o teste de reconstrução do produto deve incluir esse dossiê explicitamente.
Ambíguo:
- "Projeto" é a unidade de NUM-E03/E05 e da sequência (13:15-17), mas a tabela só tem Vault, Nota, Banco, Anexo, Preferências, Estudo, Publicação (13:5-13). O que é "projeto" no Numa? Pasta dentro do vault? Subconjunto?
- "manifesto de recursos/revisões/dependências/direitos" (13:15): sem estrutura nem owner do schema.
- "destinatário resolve recursos autorizados, sem fluxo dedicado" (13:15): como o destinatário Mai alcança um vault que é local ("arquivos reais", 13:5) quando o aparelho está desligado? Falta dizer que snapshot/grant remoto implica réplica remota e onde ela fica.
- Identidade do produto no registro: "Numa/urbe+numa-dinamico" (18:16), mas ecosystem.json não tem componente numa-dinamico (só "urbe", linhas 52-57, language javascript, descrição "Workspace de conhecimento ... mundo e organização", que o ADD-0028 já aposentou parcialmente). apps/numa-dinamico contém só tools/ (keystore de dev). Onde está o código do Numa? (I: apps/urbe/csharp, segundo AGENTS.md §1.2; docs/eco não diz.)
- NUM-E07 "dados da beta 70" (13:15): sem referência estável ao que é a beta 70.

### 1.3 Lunet (14-Lunet.md)
Reconstruível: duas audiências, cinco superfícies (Lunet Hub, IDE, Asset Store, Game Store, Launcher; 14:5-10), domínio de sete entidades (14:13), oito aceites (14:15-16), não-decisões (14:18).
Ambíguo:
- Relação com o Lunet2D existente: ecosystem.json:24 descreve "framework, IDE, Studio e Runtime"; 14:3 diz que IDE é code-first e Studio acelera, e que não há Engine separado; ADD-0036 (casca única Avalonia, DEC-0068) não é citado em docs/eco. Não sei se Studio é parte da IDE ou produto à parte (14:3 vs 14:7).
- Entitlement/moderação/papel de "publisher" (14:13) sem fluxo de autenticação do publicador, nem política de takedown ou de DMCA/licença; modelo comercial deliberadamente aberto (14:18). Para um produto "acabado" a descrição de loja sem a regra de preço/gratuidade é lacuna declarada, aceitável sob G1, bloqueante sob G2.
- "Executor disponível" (14:16 LUN-E06) e "toolchain remota" não decidida (14:18): sem contrato de Build remoto, a parte "Mai opera Lunet" não é reconstruível.
- Capabilities do Lunet não enumeradas: 14 não lista as operações (criar projeto, listar assets, compilar, testar, publicar) que Mai/Fantasy devem descobrir (LUN-E06/E07). Os nomes aparecem só em 07-Composicao (proposta).
- Saves: "sincronizam se contrato do jogo permitir" (14:13): qual contrato? Quem declara? Sem schema.

### 1.4 Mai (15-Mai.md)
Reconstruível: experiência (15:5-6), domínio de onze entidades (15:9), máquinas de estado de missão e execução (15:11), oito aceites (15:13), preservação do ADR-0052 (15:15).
Ambíguo:
- Posição de Mai frente ao backend Eco: 15:3 "não o backend central", mas 17 assume serviços Eco (Identity, Sync, Job...) e 09-Seguranca fala de "servidor Mai" e Tailscale. Quem executa Job (17:15 "executor autorizado")? Servidor Mai (apps/institution já tem servidor SQLite + fila + sandbox, ecosystem.json:327-328) ou serviço Eco novo? Isso define se Mai é standalone (NN-023) e o que é "cliente desligado" (MAI-E02).
- Identidade de agente: Participant(human account ou agent id) (15:9). Quem emite agent id e como ele se vincula à conta Eco (17 Identity só fala em authenticate/refresh/revoke/profile/device)? Falta.
- Primeiro uso "autentica conta/conecta instância autorizada" (15:6): "instância" = servidor autohospedado? Multi-instância não explicada.
- Orçamento/custo: Mai tem Budget e custo (15:9, 15:11), "não confundir assinatura de chat com API", mas sem origem do crédito, pagamento ou provedor de modelo. Compatível com "não decidir comercialização" (18:29), mas não reconstruível.
- Convergência com ecosystem-ai / ADD-0027 / ADR-0033: 15:15 manda estudar apenas por NN-022. Três runtimes/assistentes (Urbe, ecosystem-ai, Mai) sem mapa de estado em docs/eco.
- Grant do Mai (15:9) vs Grant da plataforma (17:11) vs NUM-E03 (13:15): ver seção 2.

### 1.5 Fantasy (16-Fantasy.md)
Reconstruível: experiência de mestre/jogador (16:5-6), domínio de doze entidades (16:9), regras de segredo (16:11), sessão remota (16:13), oito aceites (16:15).
Ambíguo:
- Sessão compartilhada exige "autoridade remota" (16:6, 16:13) sem dizer quem a hospeda. Se o servidor for do próprio Fantasy, o produto não é standalone para o modo compartilhado (aceitável pelo ADD-0038:11 "rede/conta necessárias somente para operações online"); mas deveria dizer isso explicitamente.
- Prova de extensibilidade: o que é "SDK/contratos" que Fantasy prova (FAN-E07; E-15)? 17:25 só diz "novo produto declara identidade, requirements, capabilities...". Não há template de declaração, nem contra o que é verificado.
- Ruleset (16:9) não tem campo de proveniência/origem/direitos, embora FAN-E05 exija "preservar origem/direitos" ao derivar de projeto Lunet; Item e Resolution têm proveniência/origem, Ruleset não. Lacuna de domínio concreta.
- Estado do código: ecosystem.json:144 e ADD-0016 (MVP solo, multiplayer "requisito do produto final") são compatíveis, mas docs/eco não cita ADD-0016; FAN-E02 (mestre + 2 jogadores) é novo aceite sobre um motor que hoje é solo.
- "Regras programáveis, se adotadas" (16:11) e "formato" ainda em estudo (16:17): produto final inexato na parte mais crítica (linguagem de regras).
- Voz/áudio "conforme pertinência" (16:11): vago.

## 2. Temas transversais da #1095

| Tema | Onde está definido | Fonte única? | Contradições / lacunas |
|---|---|---|---|
| Identidade Eco única | ADD-0038:6; README:3; 12:9; 17:6 (Identity); 18:16; proposals/01:4 | Duplicada (ADD, README, 01, 12, 17 repetem), mas sem conflito de texto | ADD-0038:11 sobrepõe MANIFEST §47 ("criar sistema de conta", linha ~2395 do manifesto) sem emendar §47: duas autoridades literais até alguém ler a precedência (NN-001). IdP em aberto (18:29). Falta: vínculo agente-conta, modo sem conta por produto, contas de organização vs usuário (proposals/01:22 diz "não confundir", docs/eco não repete). |
| Hub usuário final e standalone | 12:3, 12:21; 17:25; ADD-0038:11 | Parcial: ecosystem.json:79 e MANIFEST §5.3 mantêm outra finalidade | Contradição de registro (achado 3). NN-003 e NN-023 afirmados, mas sem a prova de distribuição fora do Hub descrita em docs/eco. |
| Sincronização por semântica | 13:5-13; 16:13; 17:21 (sequência); 12:19 (estados); semântica por tipo só em proposals/06:27-30 | Duplicada/dispersa. "sync por tipo" está como decisão aberta (18:29) e a tabela por tipo está em doc candidato | Falta tabela de política por tipo dentro de docs/eco para Lunet (código, assets, saves; 14:13 LUN-E01 "conflitos" sem política), Mai (organizações, mensagens) e Fantasy (campanha). 16:13 proíbe CRDT arbitrário em combate; 13:8 "conflito preservado" — políticas diferentes sem regra geral comum. |
| Catálogos/licenças | 17:7; 14:8-9, 14:13, 14:16 (LUN-E08); 12:5; E-18 em proposals/10 | Duplicada: Hub catalog vs Asset Store vs Game Store | Não há responsabilidade "Rights/License" na tabela 17:5-16. Licença aparece em 13:11 (Anexo), 14:13 (Asset), 15:9 (Artifact rights), 16:9 (Item provenance); "direito de uso não equivale a redistribuição" só em 14:13. Termos/licenças em aberto (18:29). |
| Recursos e proveniência | 17:18 (ResourceRef em prosa); proposals/07 (definição completa); 13:11, 14:13 (Build), 15:9 (Artifact), 16:9 | Duplicada; ResourceRef definido em 17:18 e 07 | Proveniência: não existe contrato comum. Cada produto inventa campos (origin, provenance, rights). 17:5-16 não tem responsabilidade Provenance. |
| Permissões delegáveis | 17:11, 17:21, 17:25; 15:9 (Grant, Approval); 13:15 (NUM-E03); proposals/07 (ECO-GRANT) | Triplicada: Grant em 15:9, 17:11, proposals/07 | Quem é autoridade da entidade "Grant" quando concedente é Numa e delegado é agente Mai? 17:11 diz "autoridade do recurso"; 15:9 dá a Mai uma entidade Grant com parent (cascata). Não está dito se Mai armazena uma cópia derivada ou só referencia. Approval(action hash) só em 15:9/07, ausente de 17. Cascata de revogação: 07 diz sim; 17 não. NN-016 deny-by-default: afirmado em 17:25 e 12:11. |
| APIs/capabilities descobríveis | 17:9; 15:9 (Tool descriptor); 16 FAN-E07; proposals/07 (CapabilityDescriptor) | Duplicada (17 e 07; 15 Tool descriptor) | NN-006 exige ID, versão, provider, inputs, outputs, erros, permissões, lifecycle, política de compatibilidade; 17:5-18 não lista lifecycle e adia wire format (17:3). ecosystem.json só registra "provides: text.inspect@1.0.0" (linhas ~44-49, 94-99); nenhuma capability dos produtos selecionados está registrada. NN-007: nada em 14/15/16 impede lógica por nome de host, apenas 17:25 em termos gerais. NN-022: 17 cria dez responsabilidades compartilhadas sem dizer onde residem (platform/? serviço? ADR); ADD-0038:11 repete que "extração exige justificativa", mas 17 já assume as extrações. |
| Execução remota autorizada | 15:6, 15:11; 17:15, 17:21 (sequência Job); 16:13; 14:18; proposals/07 item 3, 09 | Dispersa | Aceites dependem de worker remoto (MAI-E02; E-08), a decisão técnica está em aberto (18:29), e o 14:18 diz explicitamente "não decidir execução de jogos ou toolchain remota sem provas" enquanto LUN-E06 exige "gerar produto real no executor disponível". Não é contradição se executor "disponível" for local, mas a leitura não está explicitada. Qnax (README:3; ADD-0038:6) é só "ambiente pretendido". |
| Composição emergente | 17:25, 15 MAI-E08, 16 FAN-E07; proposals/07 ECO-COMP-01/02; proposals/10 E-13/E-14; 18:27 | Duplicada entre docs/eco e proposals | Teste emergente "após contratos congelados" (17:25) mas os contratos estão marcados "exemplares, não API publicada" (17:3): o teste só vale depois do congelamento, e o critério de congelamento não existe. |

NN/MANIFEST: não encontrei violação direta de NN-002 (nenhum doc impõe dependência direta Numa↔Lunet; a ligação é por contratos) nem de NN-003/NN-023 (afirmadas em 12:3, 17:25, ADD-0038:11). Tensões a tratar: NN-001 (achados 1, 3, e duplicidade de Grant), NN-006/007 (capabilities sem registro e sem lifecycle), NN-020/022 (ver linha de capabilities), NN-017/NN-018 e ADD-0035 (E-19 em proposals/10:25 "Android representativo, screenshots" e E-10 pedem validação em aparelho, enquanto ADD-0035/AGENTS.md proíbem etapa de validação no aparelho e mandam registrar em `known_issues`; docs/eco/18-Transicao.md não esclarece isso).
ADD-0038:11 lista NN-001/002/003/016/020/022/023; omite NN-006, NN-007, NN-017, NN-018, que são centrais ao 17 (não é violação; é lista incompleta que pode induzir a leitura de que as demais não se aplicam).

## 3. Teste documental de jornadas

### 3.1 Numa→Mai→Lunet→Fantasy (proposals/07 ECO-COMP-01 + docs/eco 13-16-17)
1. Numa concede (13:17 "selecionar projeto → preview → destinatário/direitos/modalidade"). Lacuna: "projeto" não existe como entidade em 13:5-13; destinatário é "pessoa ou agente" (13:15) mas o destinatário de Mai é uma Organization/Agent (15:9) e Grant.subject (15:9) é genérico. Sem regra de quem emite o grant quando o vault é local e o aparelho está offline: modalidade snapshot implica réplica remota; docs/eco não diz.
2. Mai recebe referência e cria missão (15:13 MAI-E03). Contrato suficiente em termos de nomes (ResourceRef 17:18), insuficiente em: formato do manifesto (13:15), resolução quando referência revogada no meio da execução (17:21 "revalidar em cada operação" cobre; checkpoint do Job 17:21 não diz o que acontece com resultado parcial calculado com dado agora revogado).
3. Mai opera Lunet. Lacuna: capabilities do Lunet não enumeradas (14:15-16); executor e toolchain remotos em aberto (14:18); direitos de uso de asset por agente: Entitlement(account, asset/game, rights, status) (14:13) é por conta, e o agente age em nome de qual conta? 15:9 diz que papel organizacional não dá acesso a credenciais; falta a regra de "agente usa o direito do concedente" ou da organização.
4. Resultado devolvido (13:17 "devolve artefatos por operações genéricas"): quem é owner do novo Project do Lunet (14:13 owner) e do Artifact (15:9 rights)? Transferência de propriedade Organization→usuário não definida. Escrita de volta ao Numa exige grant de escrita: "leitura não implica escrita" (13:17), correto, mas não é dito quando o grant de escrita é pedido (na missão ou no início).
5. Fantasy deriva regras (16:15 FAN-E05; 14:16 LUN-E07). Meses depois: grants têm expiração (15:9) e retenção é "regra explícita" ainda não definida (17:23). Ruleset sem campo de proveniência/direitos (16:9) embora FAN-E05 exija preservá-los. Derivação "sem conversor fixo" (14:16) exclui contrato de saída; a validação do ruleset derivado é o único portão (16:9 "Ruleset(schema...)").
6. Jogadores recebem convite e instalam via Hub (12:14, 17:16): suficiente. Catálogo de Fantasy: quem assina o registro (17:7) quando Fantasy "registra sem mudança nos outros produtos" (FAN-E07)? Sem processo de publicação de produto no catálogo Hub.
Veredito: o fluxo é descrito em nível lógico e a ordem de dependências está correta; as lacunas são (a) projeto/manifesto Numa, (b) capabilities Lunet, (c) ownership do resultado, (d) proveniência do Ruleset, (e) catálogo de produto e quem o assina, (f) retenção/expiração.

### 3.2 Uso não previsto escolhido por mim
Cenário: o criador de um jogo Lunet, já publicado na Game Store, quer que o jogo mostre, em runtime, fatos públicos do mundo de uma campanha Fantasy (WorldFact com escopo público), sempre atualizados, para jogadores que podem não ter conta Eco, sem expor fatos secretos do mestre.
O que o contrato cobre: ResourceRef + modalidade "referência viva" (07), WorldFact(canonical, secret scope) (16:9), regra "segredo não chega a API, cache, busca, IA ou export" (16:11, FAN-E04), publicação não concede código/assets (14:9).
Onde não basta:
- Sujeito do grant: Grant.subject (15:9) e 17:11 pressupõem conta/agente; um jogo distribuído e seus jogadores anônimos não são sujeito. Não há "grant a um artefato publicado" nem "projeção pública anônima".
- Projeção pública filtrada: 16:11 proíbe vazamento, mas nenhuma capability de leitura "somente escopo público" é prevista (16:11-13 só falam de projeção autorizada por participante, 16:13).
- Revogação após distribuição: 12:16 reconhece que bytes baixados não são revogáveis; para um jogo já instalado o contrato não diz que modalidade usar (snapshot embutido com proveniência é a saída segura, mas nenhum texto escolhe isso).
- Direitos de redistribuição do conteúdo Fantasy dentro de um jogo Lunet: não há contrato de Rights (seção 2); só E-18 como teste (proposals/10).
- Quota/custo: leitura em runtime a partir de milhões de clientes não é considerada (nem em 17:18 "quota", que é geral).
- Dependência de rede: o jogo precisaria de modo offline com cache do último snapshot; 17:23 lista estado de referência (resolvível/ausente/...) mas não regras de cache para consumidor sem conta.
Conclusão: o contrato lógico de 17 não basta; exige (1) princípio de sujeito não-conta (artefato publicado/chave de leitura), (2) capability de projeção pública, (3) contrato de Rights/License comum, (4) política de cache/offline. Sem eles, a única solução honesta pela documentação é "snapshot na build com proveniência", o que contradiz a intenção de "ao vivo".

## 4. Conflitos de IDs e nomes
- ADD-0035 duplicado (pré-existente): docs/governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md (DEC-0065) e ADD-0035-lunet-sem-espelho.md (DEC-0064); decisions.json registra cada um pelo `record` do caminho. AGENTS.md linhas 6-8 cita "ADD-0035" para automação plena; qualquer outro texto que cite "ADD-0035" sozinho é ambíguo. (P: citar sempre pelo caminho ou pelo DEC.)
- Numeração de decisão/adendo: DEC-0072 e ADD-0038 coerentes (decisions.json, DEC-0072.record = ADD-0038). Não achei DEC-0073+, ADD-0039 ou ADR-0053 no repositório. Não consegui listar PRs abertos (GraphQL bloqueado), portanto concorrência de IDs com PRs abertos não foi verificada.
- ADR-0052 e DEC-0070/0071 usam "Instituição"; docs/eco usa "Mai (antes Instituição)" (15:3). ADD-0038 não registra explicitamente DEC-0070/ADR-0052 como parcialmente renomeados, nem que o título/slug (adr/0052-instituicao-...) permanece. 18:16 cobre o mapeamento por prosa.
- IDs de produto: ecosystem.json: lunet2d, urbe, hub, institution, tabletop-rpg (+ecosystem-ai, math-authoring, atlas-forge). Nomes Eco: Lunet, Numa, Hub, Mai, Fantasy. Mapeamento só em 18-Transicao.md:16. Numa não tem id próprio; "numa-dinamico" é pasta de apps/ e de docs/product-plans, não componente. "Ecosystem" é o id da raiz (ecosystem.json:5) e o nome de "Ecosystem AI" e "Ecosystem Hub": risco de ambiguidade com "Eco". "Plataforma Institucional" (ecosystem.json:325) vs Mai.
- Colisões de prefixo: "E0..E10" (passos do protocolo §10.2), "E-01..E-20" (proposals/10), "NUM-E01", "LUN-E01"... (sufixo E) e "ECO-CAP/GRANT/COMP". "HUB-01..10" (proposals/05) e "HUB-11–15" (12:21) formam uma série sem tabela de rastreio.
- "Hub" designa (a) o app de acesso (12), (b) "Lunet Hub" (14), (c) "Control Plane" (MANIFEST §5.3, ecosystem.json:79), (d) portal `site/` e "Ecosystem Panel" (12:3, 18:...), (e) "Hub" no ADD-0038:6 como "aplicativo de acesso". Cinco usos.
- ADD-0038:6 diz "produtos escolhidos: Numa, Lunet, Mai e Fantasy" (quatro), DEC-0072 opção A diz "quatro produtos selecionados", enquanto a Issue #1095 e o README:3 falam em cinco (com Hub). Contagem de "produtos" inconsistente (Hub é produto em ecosystem.json:75 `type: product`).
- README:16 "quando integrada" já está desatualizado (a main contém o merge, 69838fc).
- 18-Transicao.md:3 diz que "direção funcional e método são normativos após integração; arquitetura técnica candidata"; mas 12-Hub.md:21, 14:15-16, 15:13, 16:15 trazem aceites com IDs e 17 traz estados, e nenhum doc marca quais partes são normativas e quais candidatas.

## 5. Checklist de critérios para cada dossiê de produto (Hub, Numa, Lunet, Mai, Fantasy)
Cada item: passa/falha, com evidência por caminho:linha.
A. Estrutura (protocolo §10.4, linha 117-119)
 1. Índice, precedência (inclusive ADD-0038, MANIFEST §5, ADDs/DECs que o produto já tem), histórico e fontes.
 2. Identidade e propósito; nome público x id técnico x pacote x caminho, com ponteiro para 18-Transicao.md:16 (sem duplicar).
 3. Visão do produto acabado verificável por um leitor sem outras fontes; público; não objetivos; produtos adjacentes.
 4. Auditoria interna por subsistema com commit visto (o dossiê deve dizer qual SHA e o que NÃO foi visto) e baseline/impedimento (protocolo §9, linha 71).
 5. Pesquisa externa e comunidades com grau de confiança e limitações de licença; sem benchmark falso.
 6. Jornadas com falhas, estados e UX/acessibilidade; sem exigir layout/paleta (12:5; ADD-0037).
 7. Domínio com entidades, regras, estados, e proveniência/direitos quando houver conteúdo (corrige a lacuna Ruleset 16:9).
 8. Arquitetura, ownership, dependências; boundaries (NN-002/003/007/023).
 9. Dados, persistência, sync por tipo (tabela completa), migração, backup/restore; compatibilidade com dados já existentes do produto (ex.: beta 70, vault).
 10. Offline/online: o que funciona sem Hub, sem conta, sem rede, sem servidor; o que exige remoto e por quê (NN-003/023).
 11. Segurança, privacidade, grants, segredos; deny-by-default (NN-016).
 12. Extensibilidade e capabilities: lista concreta de capabilities/operações do produto com ID, versão, efeitos, erros, permissões, lifecycle (NN-006), sem lógica por host (NN-007).
 13. Distribuição, canal, atualização, assinatura; fora do Hub também (NN-023); não prometer chaves.
 14. Matriz de capacidades e requisitos rastreáveis: ID, fonte, comportamento normal/falha, dependências, aceite, método de prova, estado (observado/documentado/proposto/testado/pendente) (protocolo §10.4).
 15. Validação e roadmap sem criar autoridade concorrente (NN-001); decisões rejeitadas com razão.
 16. Mandato e gates G0-G4 (§10.3) com o que falta para G2 da fatia.
B. Coerência transversal exigida de cada dossiê
 17. Citar uma fonte para: Grant, ResourceRef, Capability, Rights/Proveniência, Job, Invitation; não redefinir (corrigir 15:9 vs 17:11).
 18. Mapear seus aceites (XXX-E0n) aos E-01..E-20 e a ECO-COMP-01/02 em tabela de rastreio.
 19. Declarar o que consome e fornece nas jornadas Numa→Mai→Lunet→Fantasy e no cenário 3.2; declarar o princípio para sujeito não-conta se aplicável.
 20. Registrar o que depende de aparelho como `known_issues` e não como aceite (ADD-0035/NN-017).
 21. Não afirmar que há prova de runtime, DEVICE, independente ou G2 (18-Transicao.md:27).
C. Específico por produto
 - Hub: entidades de domínio do Hub; autoridade/assinatura do catálogo; relação com Lunet Hub; modo sem conta; texto individual de HUB-11–15; reconciliar MANIFEST §5.3/ecosystem.json:79.
 - Numa: definir "projeto", manifesto, réplica remota para grants, estado do vault local; ponteiro explícito ao dossiê original; mapear urbe/numa-dinamico/pacote.
 - Lunet: relação com Lunet2D/ADD-0036; Studio dentro ou fora da IDE; capabilities de Mai/Fantasy; contrato de Build remoto ou declaração de ausência; modelo de publicador/moderação; política de saves.
 - Mai: relação com servidor próprio (ADR-0052) e com serviços Eco; emissão de agent id; fonte do orçamento; mapa de convergência com ecosystem-ai/Urbe sob NN-022; o que é Mai standalone.
 - Fantasy: servidor da sessão compartilhada; contrato do SDK provado; proveniência do Ruleset; linguagem/regras programáveis ou decisão explícita de adiar; reconciliação com ADD-0016.
D. Revisão de reconstrução (protocolo §10.5, linha 121-123): revisor com só as fontes canônicas responde jornadas, regras, dados, autoridade, integrações, falhas, aceites; lacunas registradas antes de G2.

## 6. Recomendações de correção na fundação (P, nenhuma aplicada)
1. Promover para docs/eco uma tabela de rastreio de requisitos (HUB-01..15, XXX-E0n, E-01..20, ECO-*) com owner e estado, e dizer qual doc é normativo.
2. Escrever HUB-11–15 individualmente.
3. Atualizar texto de ecosystem.json:79 e MANIFEST §5.3/§47 ou registrar remissão a ADD-0038 nesses pontos (decisão de governança, fora do meu escopo).
4. Adicionar a 17 as responsabilidades Rights/Provenance, Approval, Registro de produto/Catálogo de assinatura, e nomear o dono de cada um (NN-022).
5. Esclarecer sujeito do grant (conta, agente, organização, artefato publicado) e cascata de revogação.
6. Resolver os cinco sentidos de "Hub" e a contagem de "produtos" (quatro vs cinco).
7. Citar ADD-0035 por caminho/DEC; corrigir a duplicidade em decisão própria.
8. README:16 "quando integrada": atualizar.
