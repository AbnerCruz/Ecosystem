# Teste real do conector GitHub (roteiro para o dono)

**Nada disto foi executado.** Os testes automáticos usam uma API GitHub falsa. Só rode isto com sua autorização, num repositório **descartável**, sem dado importante. Nenhum agente deve executar estes passos sem ordem explícita sua.

## O que você precisa criar
1. **Repositório descartável** numa organização sua (para testar também a criação), por exemplo `SUA-ORG/instituicao-sandbox`, com um commit inicial na `main` e **proteção de branch** ligada em `main` (exige PR).
2. **GitHub App** (Settings > Developer settings > GitHub Apps > New): sem webhook, sem callback; marque "Only on this account". Permissões de repositório: Contents (Read and write), Pull requests (Read and write), Checks (Read-only), Metadata (Read-only). Para o passo 6 acrescente Administration (Read and write) (permissão de organização/repositório conforme a tela).
3. **Gerar chave privada** (arquivo `.pem`) e anotar o **App ID**.
4. **Instalar** o App na organização com "Only select repositories" escolhendo só o repositório descartável. Anote o **Installation ID** (número no fim da URL da instalação).

## Comandos
Com a Instituição rodando (dados em `$DADOS`, token do dono em `$TOKEN`), via API/CLI do dono, na ordem:

```bash
# 1. chave: somente escrita, nunca volta
secrets.set     {"name":"github-app-key","value":"<conteúdo do .pem>"}
github.configure {"app_id":"<APP_ID>","installation_id":"<INSTALLATION_ID>"}
github.repos.available {}                                   # deve listar só o repositório descartável
github.repos.select  {"repo":"SUA-ORG/instituicao-sandbox","organization_id":"<ORG>","allowed_branches":["agent/*"]}

# 2. como agente (grants: github.repos.list, github.clone, github.push, github.pr.create, github.checks.read)
github.clone {"repo":"SUA-ORG/instituicao-sandbox"}
files.write  {"path":"instituicao-sandbox/TESTE.md","content":"teste\n"}
github.push  {"repo":"SUA-ORG/instituicao-sandbox","branch":"agent/teste-1","message":"teste do conector"}
github.pr.create {"repo":"SUA-ORG/instituicao-sandbox","head":"agent/teste-1","title":"Teste do conector"}
github.checks.read {"repo":"SUA-ORG/instituicao-sandbox","ref":"agent/teste-1"}
```

## O que deve acontecer (critérios)
- Passo 1: `available` mostra só o repositório descartável; a chave não aparece em nenhuma resposta (`secrets.list` mostra só o nome).
- `github.push` em `main` ou em `feature/x` é **recusado** (`forbidden` / `branch_not_authorized`) antes de qualquer chamada ao GitHub.
- `agent/teste-1` aparece no GitHub com autor do agente; o PR abre; `checks.read` devolve `total` (0 se não houver CI).
- Proteção real: com grant `github.push.protected` e padrão `main` selecionado, o GitHub ainda deve recusar o push direto em `main` protegida (a proteção do GitHub vale por cima da nossa).
- Passo 6 (opcional, exige Administration): grant `github.repo.create` (nome exato) e `github.repo.create {"owner":"SUA-ORG","name":"instituicao-sandbox-2"}`; confirme que o repositório novo **não** está acessível ao agente até `github.repos.select`. Se o GitHub recusar o token de instalação nesse endpoint, registre o erro: a hipótese está **não verificada**.
- Vazamento: procure o texto do token (comece pelo prefixo `ghs_`) e `BEGIN PRIVATE KEY` em `$DADOS` fora de `secrets.json`: `grep -rIl --exclude=secrets.json -e ghs_ -e "BEGIN PRIVATE KEY" $DADOS` deve voltar vazio.

## Depois
Apague o repositório descartável, desinstale o App e rode `secrets.delete {"name":"github-app-key"}`. Registre o resultado em handoff; só então o item pode deixar de constar como "não testado em GitHub real".
