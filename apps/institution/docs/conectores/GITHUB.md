# Conector GitHub da Instituição

Estado: implementado e testado contra uma API GitHub **falsa** em processo (nenhuma chamada ao GitHub real). Código: `src/Institution.Core/Execution/GitHub.cs`, `src/Institution.Core/Application/Commands.GitHub.cs`; testes: `tests/Institution.Tests/GitHubTests.cs`. Roteiro de teste real (depende do dono): [GITHUB-TESTE-REAL.md](GITHUB-TESTE-REAL.md).

Normas consideradas: NN-006 (capability é contrato: cada ação abaixo tem nome estável, entradas validadas por esquema e permissão própria), NN-016 (permissões antes de autonomia, negar por padrão), AGENTS.md da Instituição (segredos só em `secrets.json`/`INSTITUTION_SECRET_*`; execução sem rede).

## 1. Pesquisa (documentação oficial e agentes existentes)

**GitHub App x OAuth App x PAT fine-grained.** Fontes: [Deciding when to build a GitHub App](https://docs.github.com/en/apps/creating-github-apps/about-creating-github-apps/deciding-when-to-build-a-github-app), [Installation access token](https://docs.github.com/en/rest/apps/apps#create-an-installation-access-token-for-an-app), [Authenticating as an app installation](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/authenticating-as-a-github-app-installation), [Generating a JWT](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-a-json-web-token-jwt-for-a-github-app).

| | GitHub App | OAuth App | PAT fine-grained |
|---|---|---|---|
| Permissões | granulares (contents, pull_requests, checks, administration...) | escopos largos (`repo` lê e escreve tudo) | granulares, mas atrelado a uma pessoa |
| Repositórios | quem instala escolhe; o token ainda pode ser reduzido a repositórios e permissões | todos os que o usuário autorizador enxerga | escolhidos na criação |
| Token | de instalação, **1 hora**, emitido sob demanda | do usuário, longo (ou expirável) | longo, expira em data escolhida |
| Identidade | o próprio app (bot) | o usuário | o usuário |
| Revogação | desinstalar o app | revogar a autorização | apagar o token |

Escolha: **GitHub App**. Motivos: tokens curtos que a plataforma emite por operação, redução por chamada (`repositories` e `permissions` no corpo de `POST /app/installations/{id}/access_tokens`; sem corpo o token herda tudo que o app tem, e nunca mais do que isso), repositórios escolhidos pelo dono na instalação, ações atribuídas ao app e não a uma pessoa. PAT e OAuth deixam um segredo longo e amplo no servidor.

**Fluxo.** (1) O dono cria o App (permissões mínimas, sem webhook no início). (2) Instala na conta/organização, selecionando "Only select repositories". (3) O servidor assina um **JWT RS256** com a chave privada do App (`iss` = App ID, `iat` 60 s no passado, `exp` ≤ 10 min). (4) Com o JWT chama `POST /app/installations/{id}/access_tokens` pedindo **um repositório e as permissões mínimas da ação**; resposta 201 com `token` e `expires_at` (1 h). (5) Usa o token na API e no git por HTTPS (usuário `x-access-token`). Observação da documentação atual: o formato do token está mudando (`ghs_APPID_JWT` desde abril/2026) e não se deve supor 40 caracteres; o código trata o token como opaco.

**Permissões do App usadas:** `contents` (read para clone, write para push), `pull_requests` (write), `checks` (read), `metadata` (read, implícita) e `administration` (write) **somente** se o dono quiser `github.repo.create`. Merge, exclusão, branch protection, secrets, workflows e webhooks ficam fora do escopo.

**Criação de repositório.** Exige permissão de administração e não é restrita a um repositório existente (o repositório ainda não existe), então o token dessa ação é o único não limitado a um repositório. Em contas de organização usa `POST /orgs/{org}/repos`. A documentação de REST consultada só descreve escopos clássicos para esse endpoint e não confirma o suporte a tokens de instalação em conta pessoal; **não verificado**: tratar `github.repo.create` como válido só para organizações até o teste real (GITHUB-TESTE-REAL.md, passo 6).

**Webhooks.** Não usados nesta fase: o agente consulta `github.checks.read` por demanda. Quando houver necessidade de reagir a eventos (check concluído, PR comentado), receber `check_run`/`pull_request` num endpoint do servidor validando a assinatura HMAC SHA-256 do cabeçalho de assinatura do webhook; fica como extensão, sem desenho de código agora.

**Como outros fazem** (leitura de documentação, não de código):
- [OpenHands Cloud](https://docs.openhands.dev/openhands/usage/cloud/github-installation): o usuário escolhe organização e repositórios específicos ("Install & Authorize"); tokens curtos (8 h) com Contents/Pull requests/Issues/Actions/Workflows em escrita. É mais amplo do que o nosso desenho (inclui workflows e actions) e o agente roda com o token dentro do ambiente.
- [Copilot coding agent](https://docs.github.com/en/copilot/concepts/coding-agent/about-copilot-coding-agent): sem acesso de escrita a sessão é só leitura; trabalha um branch por vez e abre um PR por tarefa; rulesets e proteção de branch podem impedi-lo; firewall com lista de destinos. A documentação não detalha o tratamento de credenciais. Lição aproveitada: PR em vez de push em branch protegida, e a proteção do GitHub continua valendo por cima da nossa.
- Sweep e similares: não consultados nesta rodada (não afirmo nada sobre eles).

Divergência deliberada: nesses produtos o ambiente do agente tende a ter rede e/ou token. Aqui o executor não tem rede e o agente nunca vê credencial: **o servidor** faz o git.

## 2. Desenho

```
Dono ──secrets.set(chave PEM)──► servidor (secrets.json 0600)
Dono ──github.configure / repos.select──► configuração (settings) + seleção de repositórios e branches
Agente ──github.clone/push/pr.create/checks.read──► servidor
                                                       │ JWT (9 min) ─► token de instalação (1 repo, perm. mínima, 1 h, só em memória)
                                                       ├─ API GitHub
                                                       └─ git (processo do servidor, fora do sandbox)
Workspace do agente ◄── apenas arquivos (sem .git) / ──► arquivos do workspace viram commit no servidor
```

### Ações (cada uma é permissão separada; `Auth.Grant`, negadas por padrão)

| Ação | Quem | O que faz | Permissão do token |
|---|---|---|---|
| `github.configure`, `github.repos.available`, `github.repos.select`, `github.repos.unselect` | só o dono (não são ferramentas de agente) | configura o App; lista o que a instalação alcança; seleciona repositório + padrões de branch permitidos | metadata:read |
| `github.repos.list` | agente com grant | lista só repositórios selecionados e os branches permitidos | nenhuma chamada externa |
| `github.clone` | grant | servidor busca o repositório e copia os arquivos para o workspace | contents:read, 1 repositório |
| `github.push` | grant | commit dos arquivos do diretório do workspace e push **sem force**, só em branch autorizada | contents:write, 1 repositório |
| `github.push.protected` | grant com esse **nome exato** | necessária além de `github.push` quando o branch é o padrão do repositório ou protegido segundo a API | (mesmo token do push) |
| `github.pr.create` | grant | abre PR de um branch autorizado | pull_requests:write + contents:read |
| `github.checks.read` | grant | lê check runs de um branch/commit | checks:read |
| `github.repo.create` | grant com esse **nome exato** | cria repositório numa organização; o novo repositório **não** fica selecionado | administration:write, sem restrição de repositório |

Fora do escopo inicial e **inexistentes** (teste garante `github.pr.merge` ausente): merge, fechar/apagar, branch protection, configurações de admin, workflows, secrets, webhooks.

### Regras de autoridade
- O dono escolhe, por repositório, o escopo (organização da Instituição) e os **padrões de branch** onde agentes podem escrever (por exemplo `agent/*`). Sem seleção nada é alcançável; com grant de organização um repositório não selecionado sequer é alvo válido.
- `github.push`: branch fora dos padrões ⇒ `branch_not_authorized` antes de qualquer chamada a GitHub. Branch padrão ou protegido ⇒ também `github.push.protected`, e **grants curinga (`github.*`, `*`) não valem** para `github.push.protected` nem `github.repo.create`; o padrão de branch do dono também precisa incluí-lo. Grants com aprovação nessas duas ações ainda não são suportados (recusados).
- Nomes de branch são validados (sem `..`, sem `-` inicial, sem `.lock`). O push nunca usa `--force`.
- Cada comando passa por `Platform.Execute`: autorização recomputada, auditoria (`audit`), idempotência.

### Onde ficam os segredos
- **Chave privada do App**: só no `secrets.json` do servidor (0600), gravada com `secrets.set` (somente escrita), referenciada por nome (`github-app-key`). Lida apenas para assinar o JWT; nunca em banco, log, evento, backup, APK, prompt ou sandbox.
- **JWT**: 9 minutos, na memória, usado apenas para emitir tokens de instalação.
- **Token de instalação**: emitido **por operação**, restrito a um repositório e à permissão mínima, nunca persistido. No git viaja só no ambiente do processo (`GIT_CONFIG_*` com `http.extraheader`), nunca em argv, URL de remoto nem `.git/config`. Mensagens de erro de API e saída do git passam por limpeza do valor do token.
- O agente e o sandbox (bwrap, sem rede, sem ver processos do host) nunca recebem credencial. Limitação: o token fica no ambiente de um processo `git` do servidor durante segundos; quem tiver o mesmo usuário Unix no host o enxergaria. Mitigação: servidor dedicado, token de 1 repositório e 1 hora.

### Clone e push (o servidor faz o git)
1. **Clone**: servidor mantém, fora dos workspaces (`<dados>/github/repos/<hash>`), um clone de trabalho. `fetch` com o token de leitura; `checkout --detach origin/<branch>`; copia os arquivos para o diretório pedido do workspace, **sem `.git`**, ignorando links simbólicos, com limite de 5000 arquivos/200 MB. Diretório de destino precisa estar vazio.
2. O agente edita arquivos no workspace (ferramentas comuns e `exec.run` sem rede).
3. **Push**: servidor valida a branch, mint do token de escrita, consulta o repositório e a proteção do branch, atualiza o clone de trabalho (`origin/<branch>`, ou `origin/<base>` se for branch nova), substitui a árvore pelo conteúdo do diretório do workspace, `git add -A`, commit com o nome do agente (`<id>@institution.invalid`), `git push origin HEAD:refs/heads/<branch>`. Sem mudanças ⇒ `pushed:false`. Semântica de instantâneo: vale o conteúdo do workspace sobre a ponta atual do branch; mudanças concorrentes no mesmo branch são sobrescritas pela árvore do agente, então branches de agente devem ser exclusivos. Ganchos do git desativados (`core.hooksPath=/dev/null`).
4. O endereço de clone vem da API e só é aceito se for `https` no host configurado (`git_host`), salvo `allow_local_remotes` (apenas para teste).

### Configuração
`github.configure {app_id, installation_id, key_secret?, api_url?, git_host?}`. `api_url` é configurável (a API falsa dos testes e GitHub Enterprise); fora de testes exige `https` e o cliente HTTP recusa destinos privados (mesmo filtro de saída do `web.fetch`; GitHub Enterprise em rede privada exigirá decisão própria).

## 3. Outros serviços oficiais e navegador isolado (somente desenho, nada implementado)

Padrão para qualquer serviço: **um conector = um conjunto de ações nomeadas `servico.recurso.acao`, cada uma com grant próprio** (NN-006/NN-016); credenciais só no servidor (`secrets.set`), de preferência OAuth/app com tokens curtos e escopo mínimo; o servidor chama a API e devolve resultado filtrado ao agente; auditoria por chamada; seleção explícita de recursos pelo dono (como a seleção de repositórios); ações destrutivas ou financeiras em ações separadas, com grant de nome exato e, quando a aprovação for suportada, aprovação por parâmetros (já existente em `CheckApproval`). A API do serviço fica atrás do mesmo filtro de saída pública e de um cliente injetável para teste com servidor falso. Serviços candidatos: e-mail/agenda/arquivos do dono via OAuth do próprio provedor (leitura primeiro), gerenciadores de tarefas, CI. Cada um exige seu próprio estudo de permissões antes de código.

**Sessão isolada de navegador autorizada pelo dono** (capacidade separada, `browser.session.*`): o dono abre uma sessão (perfil descartável num contêiner/bwrap próprio **com** rede, distinto do executor sem rede) e entra nas contas por conta própria; o servidor guarda cookies só dentro desse perfil, nunca os entrega ao agente. O agente comanda ações de alto nível (abrir URL, ler texto da página, clicar, preencher) por ações auditadas, sujeitas a lista de domínios escolhida pelo dono, tempo de vida curto, aprovação para envio de formulários, e botão do dono para encerrar e apagar o perfil. Captura de tela/DOM devolvidos passam por limpeza. Não substitui conectores oficiais: só para o que não tem API. Riscos a tratar antes de implementar: injeção de prompt vinda de páginas, exfiltração por navegação, sessões de contas reais.
