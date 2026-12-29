#!/usr/bin/env bash
# Integrador automático (ADR-0015, ADD-0012): efeitos colaterais da fila de integração. As DECISÕES ficam em
# `tests/consistency/Check.cs -- --integration-plan | --integration-gates | --integration-authorization` (funções puras testadas pelo
# self-test) e a POLÍTICA em docs/governance/integration-policy.json — sempre as da main (diretório `trusted`); o código do PR nunca
# é executado aqui. Escopo autorizado verde entra sozinho; governança exige review do proprietário (ADD-0034).
#
#   integrate.sh collect                 JSON com a main atual e os PRs abertos + status 'ecosystem/integration' (stdout)
#   integrate.sh prepare                 monta main+PR em ../work, classifica, roda os checks confiáveis, publica integration/pr-N
#   integrate.sh finish                  aplica o veredito: integra (push sem force do commit EXATO testado), pede autorização ou devolve ao autor
#
# Status no head do PR: "<resultado> main=<sha> combined=<sha|-> <routine|critical|->[: detalhe]" — combined é o commit exato testado.
# Variáveis: GH_TOKEN, GITHUB_REPOSITORY, GITHUB_REPOSITORY_OWNER, GITHUB_OUTPUT, RUN_URL e, conforme o passo, PR, HEAD_SHA, MAIN, ACTION,
# COMBINED, CRITICALITY, REQUIRES_OWNER, CRITICAL_CLASSES, CRITICAL_REASON, GATE_REASON, HANDOFFS, TRUSTED, TRUSTED_FAILURES, MORE,
# R_CONSISTENCY, R_URBE, R_LUNET2D, R_HUB, R_ECOSYSTEM_AI, R_TABLETOP_RPG, R_MATH_AUTHORING.
set -euo pipefail

CONTEXT="ecosystem/integration"
MARKER="<!-- ecosystem-integration -->"
POLICY="docs/governance/integration-policy.json"
repo="${GITHUB_REPOSITORY}"
owner="${GITHUB_REPOSITORY_OWNER:-${repo%%/*}}"
out="${GITHUB_OUTPUT:-/dev/null}"
trusted="$(pwd)"
LABEL="$(jq -r '.authorization.label // "integrar"' "$POLICY" 2>/dev/null || echo integrar)"

git_bot() { git -c user.name="github-actions[bot]" -c user.email="41898282+github-actions[bot]@users.noreply.github.com" "$@"; }
check() { dotnet run "$trusted/tests/consistency/Check.cs" -- "$@"; }

status() { # status <sha> <state> <resultado> <main> <combined|-> <routine|critical|-> [detalhe]
  local desc="$3 main=$4 combined=$5 $6"
  [ -n "${7:-}" ] && desc="${desc}: $7"
  gh api -X POST "repos/${repo}/statuses/$1" -f state="$2" -f context="$CONTEXT" -f description="${desc:0:139}" -f target_url="${RUN_URL:-}" >/dev/null
}

ensure_labels() {
  gh label create critico --repo "$repo" --color B60205 --description "Classificada como crítica pela política da main (ADD-0012)" --force >/dev/null
  gh label create pronto-para-integrar --repo "$repo" --color 1D76DB --description "Crítica, verde no estado combinado; aguardando autorização do proprietário" --force >/dev/null
  gh label create precisa-reconciliar --repo "$repo" --color D93F0B --description "Conflito ou checks vermelhos no estado combinado; ação do agente autor" --force >/dev/null
}

labels() { # labels <pr> <+add|-remove>...
  local pr="$1"; shift
  for l in "$@"; do
    case "$l" in
      +*) gh pr edit "$pr" --repo "$repo" --add-label "${l#+}" >/dev/null 2>&1 || true ;;
      -*) gh pr edit "$pr" --repo "$repo" --remove-label "${l#-}" >/dev/null 2>&1 || true ;;
    esac
  done
}

# Only GitHub timestamps from the integrator's own PR feedback survive a head change.
# The comment body never supplies a timestamp, decision, label, SHA or authorization.
feedback() {
  gh api "repos/${repo}/issues/$1/comments?per_page=100" --paginate \
    --jq '.[] | select(.user.login=="github-actions[bot]" and (.body | startswith("<!-- ecosystem-integration -->"))) | {id,updated_at}'
}

comment() { # comment <pr> <arquivo-com-corpo>: um único comentário do integrador por PR, atualizado a cada avaliação
  local body; body="$(printf '%s\n\n%s\n\n---\n_Integrador automático do Ecosystem (ADR-0015, ADD-0012) · [execução](%s)_\n' "$MARKER" "$(cat "$2")" "${RUN_URL:-}")"
  local id; id="$(feedback "$1" | jq -rs 'last.id // empty')"
  if [ -n "$id" ]; then gh api -X PATCH "repos/${repo}/issues/comments/${id}" -f body="$body" >/dev/null
  else gh api -X POST "repos/${repo}/issues/$1/comments" -f body="$body" >/dev/null; fi
}

identity() { # bloco de rastreabilidade (visível ≠ precisa de autorização)
  echo "| | |"
  echo "|---|---|"
  echo "| main testada | \`${MAIN}\` |"
  echo "| head do PR testado | \`${HEAD_SHA}\` |"
  echo "| estado combinado testado | \`${COMBINED:--}\` |"
  echo "| classificação | ${CRITICALITY:-?}${CRITICAL_CLASSES:+ ${CRITICAL_CLASSES}} |"
  echo "| handoff | ${HANDOFFS:-[]} |"
  echo "| checks | [execução](${RUN_URL:-}) · consistency=${R_CONSISTENCY:-?} · urbe=${R_URBE:-?} · lunet2d=${R_LUNET2D:-?} · hub=${R_HUB:-?} · ecosystem-ai=${R_ECOSYSTEM_AI:-?} · tabletop-rpg=${R_TABLETOP_RPG:-?} · math-authoring=${R_MATH_AUTHORING:-?} · atlas-forge=${R_ATLAS_FORGE:-?} · numa-dinamico=${R_NUMA_DINAMICO:-?} · confiável(main)=${TRUSTED:-?} |"
}

collect() {
  local main; main="$(git rev-parse HEAD)"
  local prs; prs="$(gh pr list --repo "$repo" --state open --limit 100 --json number,isDraft,isCrossRepository,headRefName,headRefOid,labels,createdAt)"
  local items="[]"
  while read -r pr; do
    [ -z "$pr" ] && continue
    local sha st last
    # Keep fairness per PR across pushes. Do not borrow a previous head's status.
    last=0
    if jq -e '(.isDraft or .isCrossRepository or (.headRefName | startswith("dependabot/"))) | not' <<<"$pr" >/dev/null; then
      last="$(feedback "$(jq -r .number <<<"$pr")" | jq -s 'map(.updated_at | fromdateiso8601) | max // 0')"
    fi
    sha="$(jq -r '.headRefOid' <<<"$pr")"
    st="$(gh api "repos/${repo}/commits/${sha}/status" --jq "[.statuses[] | select(.context==\"${CONTEXT}\")][0] // null")"
    # Requeue only when this head's checks turn green. Leave the stored status intact
    # so an interrupted planning run can retry the same candidate next time.
    if [[ "$(jq -r '.description // ""' <<<"$st")" == aguarda-checks\ * ]] &&
       HEAD_SHA="$sha" guard_all_checks; then
      st="$(jq '.description |= sub("^aguarda-checks "; "testando ")' <<<"$st")"
    fi
    local reviews ready=false
    reviews="$(gh api "repos/${repo}/pulls/$(jq -r .number <<<"$pr")/reviews" --paginate --jq '.[]' | jq -s .)"
    printf '%s' "$reviews" > /tmp/owner-reviews.json
    if python3 .github/integrator/lifecycle.py authorize --reviews /tmp/owner-reviews.json --owner "$owner" --head "$sha" | grep -qx authorized=true; then ready=true; fi
    pr="$(jq --arg label "$LABEL" --argjson ready "$ready" '.labels = ([.labels[] | select(.name != $label)] + (if $ready then [{name:$label}] else [] end))' <<<"$pr")"
    items="$(jq -c --argjson pr "$pr" --argjson st "${st:-null}" --argjson last "$last" '. + [{
      number: $pr.number, draft: $pr.isDraft, crossRepository: $pr.isCrossRepository, headRef: $pr.headRefName,
      headSha: $pr.headRefOid, labels: [$pr.labels[].name],
      openedAt: ($pr.createdAt | fromdateiso8601),
      lastAttempt: ([$last, (if $st.creator.login == "github-actions[bot]" then ($st.created_at | fromdateiso8601) else 0 end)] | max),
      status: (if $st == null then null else {state: $st.state, description: $st.description} end) }]' <<<"$items")"
  done < <(jq -c '.[]' <<<"$prs")
  jq -n --arg main "$main" --argjson prs "$items" '{main: $main, prs: $prs}'
}

prepare() {
  # O head atual vem da API do PR, a mesma fonte da fila (headRefOid). A ref refs/pull/N/head é atualizada pelo GitHub em segundo
  # plano e pode ficar parada num commit antigo: comparar com ela fez a fila escolher e abortar o mesmo PR em toda execução,
  # sem nunca avaliar os outros (PR #1089, de 05/12 a 11/12/2026). Ela não decide mais nada aqui.
  local live="" try
  for try in 1 2 3; do
    live="$(gh api "repos/${repo}/pulls/${PR}" --jq '{head: .head.sha}' 2>/dev/null | jq -r '.head // empty')" && [ -n "$live" ] && break
    live=""; sleep $((try * 5))
  done
  # Falha da consulta não é "o PR mudou": a execução falha visível (nada é integrado) e a próxima tenta de novo.
  if [ -z "$live" ]; then echo "Não foi possível ler o head atual do PR #${PR} pela API; a próxima execução tenta de novo." >&2; return 1; fi
  if [ "$live" != "$HEAD_SHA" ]; then
    echo "action=none" >> "$out"; echo "O PR #${PR} mudou durante o planejamento (head ${live}); a próxima execução avalia o head novo."; return 0
  fi
  # Busca o commit EXATO pelo SHA (com novas tentativas); se o servidor não o servir assim, tenta a ref do PR. Só segue com o HEAD_SHA.
  for try in 1 2 3; do
    git fetch -q origin "$HEAD_SHA" 2>/dev/null && break
    git fetch -q origin "+refs/pull/${PR}/head:refs/remotes/pr/${PR}" 2>/dev/null || true
    git cat-file -e "${HEAD_SHA}^{commit}" 2>/dev/null && break
    sleep $((try * 5))
  done
  if ! git cat-file -e "${HEAD_SHA}^{commit}" 2>/dev/null; then
    # Falha fechada, registrada no head: a fila segue para o próximo PR em vez de travar neste. Este PR volta a ser avaliado
    # sozinho quando a main avançar (status de outra main = reavaliar) ou quando o PR receber um commit novo.
    status "$HEAD_SHA" failure bloqueado "$MAIN" - - "commit do head inacessível; reavaliado quando a main avançar ou o PR mudar"
    { echo "action=blocked"; echo "outcome=bloqueado"; echo "gate_reason=O commit do head (${HEAD_SHA}) não pôde ser obtido do GitHub depois de 3 tentativas. A fila segue para o próximo PR; este é reavaliado sozinho quando a main avançar ou o PR receber um commit novo."; } >> "$out"
    return 0
  fi
  local title; title="$(gh pr view "$PR" --repo "$repo" --json title --jq .title)"
  git worktree remove --force ../work >/dev/null 2>&1 || true; rm -rf ../work; git worktree prune
  git worktree add -q --detach ../work "$MAIN"
  if ! git_bot -C ../work merge -q --no-ff --no-commit "$HEAD_SHA" >/tmp/merge.log 2>&1; then
    git -C ../work diff --name-only --diff-filter=U > /tmp/conflicts.txt || true
    git -C ../work merge --abort || true
    status "$HEAD_SHA" failure conflito "$MAIN" - - "$(paste -sd, /tmp/conflicts.txt)"
    { echo "action=blocked"; echo "outcome=conflito"; echo "conflicts=$(paste -sd, /tmp/conflicts.txt)"; } >> "$out"
    return 0
  fi
  git -C ../work diff --cached --name-only "$MAIN" > /tmp/changed.txt
  # Increment versions in the combined candidate BEFORE any checks; never after testing.
  if ! python3 "$trusted/.github/integrator/lifecycle.py" prepare --work ../work --base "$MAIN" --head "$HEAD_SHA" --files /tmp/changed.txt > /tmp/lifecycle.txt 2>/tmp/lifecycle-error.txt; then
    git -C ../work merge --abort || true
    status "$HEAD_SHA" failure bloqueado "$MAIN" - - "versão inválida; reconciliar com a main"
    { echo "action=blocked"; echo "outcome=bloqueado"; echo "gate_reason=Versão inválida ou não monotônica; reconciliar com a main. $(tail -1 /tmp/lifecycle-error.txt)"; } >> "$out"
    return 0
  fi
  git -C ../work add -A
  git -C ../work diff --cached --name-only "$MAIN" > /tmp/changed.txt
  # Portões e criticidade: política e regras da MAIN (--base-root . = cópia confiável), aplicadas à árvore candidata.
  check --integration-gates --base-root . --combined-root ../work --files /tmp/changed.txt | grep -E '^[a-z_]+=' > /tmp/gates.txt
  if grep -qx 'requires_owner=true' /tmp/lifecycle.txt; then sed -i 's/^requires_owner=.*/requires_owner=true/' /tmp/gates.txt; fi
  cat /tmp/gates.txt >> "$out"
  grep '^release_products=' /tmp/lifecycle.txt >> "$out"
  local criticality classes handoffs
  criticality="$(sed -n 's/^criticality=//p' /tmp/gates.txt)"; classes="$(sed -n 's/^critical_classes=//p' /tmp/gates.txt)"
  handoffs="$(sed -n 's/^handoffs=//p' /tmp/gates.txt)"
  if ! grep -qx 'gate=ok' /tmp/gates.txt; then
    git -C ../work merge --abort || true
    status "$HEAD_SHA" failure bloqueado "$MAIN" - "$criticality" "$(sed -n 's/^gate_reason=//p' /tmp/gates.txt)"
    { echo "action=blocked"; echo "outcome=bloqueado"; } >> "$out"
    return 0
  fi
  # O commit combinado registra no próprio histórico de onde veio e como foi classificado (auditável sem o GitHub).
  git_bot -C ../work commit -q -m "Integrar PR #${PR}: ${title}" \
    -m "Integration-Criticality: ${criticality} ${classes}" -m "Integration-Main: ${MAIN}" -m "Integration-PR-Head: ${HEAD_SHA}" -m "Integration-Handoffs: ${handoffs}"
  local combined; combined="$(git -C ../work rev-parse HEAD)"
  # Checker confiável: os checks da MAIN sobre a árvore candidata (além dos checks do próprio candidato, que rodam depois).
  local trusted_result=success failures=""
  if ! (cd ../work && dotnet run "$trusted/tests/consistency/Check.cs") > /tmp/trusted.txt 2>&1; then
    trusted_result=failure; failures="$(grep -E '^FAIL ' /tmp/trusted.txt | awk '{print $2}' | paste -sd, || true)"
  fi
  git -C ../work push -q --force origin "${combined}:refs/heads/integration/pr-${PR}"
  status "$HEAD_SHA" pending testando "$MAIN" "$combined" "$criticality"
  { echo "action=evaluate"; echo "main_tested=${MAIN}"; echo "combined=${combined}"; echo "trusted=${trusted_result}"; echo "trusted_failures=${failures}"; } >> "$out"
}

# Projeção do filtro push de hub-release.yml; a simulação confere igualdade com a autoridade.
HUB_RELEASE_PATHS=(
  'apps/hub/src/**'
  'platform/text-inspection/**'
  'apps/hub/VERSION'
  'apps/hub/Directory.Build.props'
  'apps/hub/tools/**'
  '.github/workflows/hub-release.yml'
)

dispatch_hub_release() {
  local paths=() path result=0
  for path in "${HUB_RELEASE_PATHS[@]}"; do paths+=(":(glob)$path"); done
  # O diff é do estado EXATO testado, inclusive na execução land com checkout separado do prepare.
  git diff --quiet "$MAIN" "$COMBINED" -- "${paths[@]}" || result=$?
  case "$result" in
    0) return 0 ;;  # docs/testes isolados e outros Products não criam release do Hub (NN-014)
    1) gh workflow run hub-release.yml --repo "$repo" --ref "${DEFAULT_BRANCH:-main}" -f "source_sha=${COMBINED}" ;;
    *) echo "Não foi possível verificar os arquivos do Hub no estado integrado." >&2; return 1 ;;
  esac
}

# GITHUB_TOKEN merges never trigger downstream on:push workflows.
# The *native* Urbe 2.0 beta channel is versioned by its canonical Android csproj.
# Select the trusted main's publication policy before the selective automatic
# dispatch. DEC-0081 keeps the native local beta manual, including version bumps.
URBE_CSHARP_RELEASE_PATHS=(
  'apps/urbe/csharp/src/**'
  'apps/urbe/csharp/Directory.Build.props'
  'apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj'
  '.github/workflows/urbe-csharp-mobile-release.yml'
)

dispatch_urbe_csharp_release() {
  local mode
  mode="$(python3 .github/integrator/lifecycle.py numa-publication)" || return 1
  case "$mode" in
    manual) return 0 ;;
    automatic) ;;
    *) return 1 ;;
  esac
  local result=0 paths=() path
  for path in "${URBE_CSHARP_RELEASE_PATHS[@]}"; do paths+=(":(glob)$path"); done
  # Compare the immutable authorized base and the exact combined commit that was pushed.
  # A change to notes, assistant code, or any other product never auto-publishes an APK.
  git diff --quiet "$MAIN" "$COMBINED" -- "${paths[@]}" || result=$?
  case "$result" in
    0) return 0 ;;
    1) gh workflow run urbe-csharp-mobile-release.yml --repo "$repo" --ref "${DEFAULT_BRANCH:-main}" -f "source_sha=${COMBINED}" ;;
    *) echo "Não foi possível determinar se a versão do Urbe nativo foi modificada." >&2; return 1 ;;
  esac
}

# P4-10: GITHUB_TOKEN pushes do not trigger Product publication. The legacy
# urbe-v* release remains tag-gated (REQ-006/066). Lunet and native Urbe
# use their own *approved* versioned release workflows.
LUNET_RELEASE_PATHS=(
  'apps/lunet2d/**'
  'platform/text-inspection/**'
  '.github/workflows/lunet2d-release.yml'
)

dispatch_lunet_release() {
  local paths=() path result=0
  for path in "${LUNET_RELEASE_PATHS[@]}"; do paths+=(":(glob)$path"); done
  # Mantém a seleção em lockstep com push.paths do workflow; o self-test cobre drift.
  git diff --quiet "$MAIN" "$COMBINED" -- "${paths[@]}" || result=$?
  case "$result" in
    0) return 0 ;;
    1) gh workflow run lunet2d-release.yml --repo "$repo" --ref "${DEFAULT_BRANCH:-main}" -f "source_sha=${COMBINED}" ;;
    *) echo "Não foi possível verificar os arquivos do Lunet no estado integrado." >&2; return 1 ;;
  esac
}

redispatch() { gh workflow run integrate.yml --repo "$repo" --ref "${DEFAULT_BRANCH:-main}" >/dev/null || true; }

# --- guardas: a main só avança para o commit EXATO testado, do head ainda atual do PR, sobre a main ainda atual -----------------
guard_pr_head() { # o PR real ainda aponta para o head testado (corrida: autor enviou outro commit)
  local pr; pr="$(gh api "repos/${repo}/pulls/${PR}" --jq '{state: .state, draft: .draft, head: .head.sha}')"
  [ "$(jq -r .state <<<"$pr")" = open ] && [ "$(jq -r .draft <<<"$pr")" = false ] && [ "$(jq -r .head <<<"$pr")" = "$HEAD_SHA" ]
}
guard_combined() { # a ref de integração ainda é exatamente o commit testado (não basta ter os mesmos pais)
  git fetch -q origin "+refs/heads/integration/pr-${PR}:refs/remotes/integration/pr-${PR}" || return 1
  [ -n "$COMBINED" ] && [ "$(git rev-parse "refs/remotes/integration/pr-${PR}")" = "$COMBINED" ]
}
guard_main() { # a main atual é a main testada (primeiro pai) e o segundo pai é o head testado
  git fetch -q origin "${DEFAULT_BRANCH:-main}" || return 1
  [ "$(git rev-parse FETCH_HEAD)" = "$MAIN" ] && [ "$(git rev-parse "${COMBINED}^1")" = "$MAIN" ] && [ "$(git rev-parse "${COMBINED}^2")" = "$HEAD_SHA" ]
}
guard_authorization() {
  gh api "repos/${repo}/pulls/${PR}/reviews" --paginate --jq '.[]' | jq -s . > /tmp/owner-reviews.json
  python3 .github/integrator/lifecycle.py authorize --reviews /tmp/owner-reviews.json --owner "$owner" --head "$HEAD_SHA" > /tmp/auth.txt
  grep -qx 'authorized=true' /tmp/auth.txt
}

guard_all_checks() {
  gh api "repos/${repo}/commits/${HEAD_SHA}/check-runs?per_page=100" --paginate --jq '.check_runs[]' | jq -s . > /tmp/head-checks.json || return 1
  gh api "repos/${repo}/commits/${HEAD_SHA}/statuses?per_page=100" --paginate --jq '.[]' | jq -s . > /tmp/head-statuses.json || return 1
  python3 .github/integrator/lifecycle.py checks --checks /tmp/head-checks.json --statuses /tmp/head-statuses.json --repo "$repo" --integrator-run "${GITHUB_RUN_ID}"
}

land() {
  local body=/tmp/comment.md
  if ! guard_pr_head; then
    status "$HEAD_SHA" success obsoleto "$MAIN" "$COMBINED" "$CRITICALITY" "o PR mudou depois do teste; o head novo é avaliado"
    { echo "**Avaliação obsoleta.** O PR mudou durante os checks."; echo; identity; } > "$body"
    comment "$PR" "$body"
    redispatch; return 0
  fi
  if ! guard_combined; then
    status "$HEAD_SHA" pending testando "$MAIN" "$COMBINED" "$CRITICALITY" "ref de integração diferente do commit testado; retestando"
    redispatch; return 0
  fi
  if ! guard_main; then
    status "$HEAD_SHA" pending testando "$MAIN" "$COMBINED" "$CRITICALITY" "a main mudou durante o teste; reavaliando"
    redispatch; return 0
  fi
  if [ "${REQUIRES_OWNER}" = "true" ] && ! guard_authorization; then
    local why; why="$(sed -n 's/^authorization_reason=//p' /tmp/auth.txt)"
    labels "$PR" "-$LABEL"   # label inválida não fica: evita laço e deixa claro que precisa ser posta de novo pelo proprietário
    status "$HEAD_SHA" success pronto "$MAIN" "$COMBINED" "$CRITICALITY" "aguardando autorização válida"
    { echo "**Autorização inválida — não integrado.** ${why}"; echo; identity; } > "$body"
    comment "$PR" "$body"; return 0
  fi
  if ! guard_all_checks; then
    status "$HEAD_SHA" pending aguarda-checks "$MAIN" "$COMBINED" "$CRITICALITY" "checks adicionais do head pendentes ou falhos"
    { echo "**Aguardando checks do head.** A fila continua nos outros PRs."; echo; identity; } > "$body"
    comment "$PR" "$body"
    [ "${MORE}" = "true" ] && redispatch
    return 0
  fi
  if ! git push -q origin "${COMBINED}:refs/heads/${DEFAULT_BRANCH:-main}"; then
    status "$HEAD_SHA" pending testando "$MAIN" "$COMBINED" "$CRITICALITY" "push recusado; reavaliando"
    redispatch; return 0
  fi
  local by=""; [ "${REQUIRES_OWNER}" = "true" ] && by=" — $(sed -n 's/^authorization_reason=//p' /tmp/auth.txt)"
  status "$HEAD_SHA" success integrado "$MAIN" "$COMBINED" "$CRITICALITY"
  {
    if [ "${REQUIRES_OWNER}" = "true" ]; then echo "**Integrado** (crítico${by})."
    else echo "**Integrado automaticamente** (rotina): nenhum toque humano necessário (ADD-0012)."; fi
    echo
    echo "A \`main\` agora é exatamente o estado combinado testado."
    echo
    identity
  } > "$body"
  labels "$PR" "-pronto-para-integrar" "-precisa-reconciliar" "-$LABEL"
  comment "$PR" "$body"
  git push -q origin --delete "integration/pr-${PR}" || true
  gh workflow run pages.yml --repo "$repo" --ref "${DEFAULT_BRANCH:-main}" >/dev/null || true
  gh workflow run consistency.yml --repo "$repo" --ref "${DEFAULT_BRANCH:-main}" >/dev/null || true
  local publication_result=0
  if ! dispatch_hub_release; then
    publication_result=1
    echo "::error::Código integrado, mas dispatch de hub-release falhou; publicação do APK pendente."
    echo >> "$body"
    echo "**Publicação do APK pendente:** falhou o dispatch de hub-release. O código foi integrado; execute o workflow na main e confira a release antes de declarar publicação." >> "$body"
    comment "$PR" "$body"
  fi
  if ! dispatch_lunet_release; then
    publication_result=1
    echo "::error::Código integrado, mas dispatch de lunet2d-release falhou."
    echo "**Publicação do Lunet pendente:** execute lunet2d-release na main e confira a release." >> "$body"
    comment "$PR" "$body"
  fi
  if ! dispatch_urbe_csharp_release; then
    publication_result=1
    echo "::error::Falha ao avaliar a distribuição nativa do Numa."
    echo "**Numa:** confira a política de distribuição na main antes de qualquer operação manual." >> "$body"
    comment "$PR" "$body"
  fi
  if ! python3 .github/integrator/lifecycle.py dispatch --repo "$repo" --sha "$COMBINED"; then
    publication_result=1
    echo "::error::Publicação pendente na fila persistente; o reconciliador tentará novamente."
  fi
  redispatch  # a main mudou: os outros PRs precisam ser reavaliados contra ela, mesmo se publicação falhar
  return "$publication_result"
}

critical_explanation() {
  echo "**Mudança na autoridade do Ecosystem: aguarda decisão do proprietário.**"
  echo
  echo "Todos os checks passaram. A autonomia de produto não permite modificar governança, concessões ou estágio por conta própria (ADD-0034)."
  echo "Para autorizar este head: review APPROVED do proprietário no PR. Nenhuma label é necessária."
  echo "Enquanto isso, o agente registra a proposta e continua trabalho independente autorizado."
  echo
  echo "Motivo: ${CRITICAL_REASON:-mudança fora do escopo autônomo}"
  identity
}

finish() {
  local body=/tmp/comment.md
  ensure_labels
  if [ "${ACTION}" = "blocked" ]; then
    if [ "${OUTCOME:-}" = "conflito" ]; then
      {
        echo "**Não integrado: conflito com a \`main\` atual** (\`${MAIN:0:12}\`)."
        echo
        echo "Os mesmos trechos mudaram aqui e na \`main\`. A reconciliação é **semântica** e cabe ao agente autor: faça merge da \`main\` nesta branch, resolva pelo conteúdo (nunca \`--ours/--theirs\` às cegas em arquivo normativo), rode os checks e envie; o integrador reavalia sozinho a cada push."
        echo
        echo "Arquivos em conflito: \`${CONFLICTS:-?}\`"
      } > "$body"
    else
      echo "**Não integrado: ${GATE_REASON:-portão não atendido}** (estado combinado com \`main@${MAIN:0:12}\`). Corrija e envie; o integrador reavalia a cada push." > "$body"
    fi
    labels "$PR" +precisa-reconciliar -pronto-para-integrar
    comment "$PR" "$body"
    [ "${MORE}" = "true" ] && redispatch
    return 0
  fi

  if [ "${ACTION}" = "evaluate" ]; then
    # Reclassificado como rotina (ex.: avaliação anterior crítica): labels de crítico não ficam penduradas no PR.
    [ "${REQUIRES_OWNER}" = "true" ] || labels "$PR" -critico -pronto-para-integrar
    local failed=""
    # A skipped/missing job is not success for a selected Product.
    local product result
    while read -r product; do
      case "$product" in
        urbe) result="${R_URBE:-missing}" ;; lunet2d) result="${R_LUNET2D:-missing}" ;;
        hub) result="${R_HUB:-missing}" ;; ecosystem-ai) result="${R_ECOSYSTEM_AI:-missing}" ;;
        tabletop-rpg) result="${R_TABLETOP_RPG:-missing}" ;; math-authoring) result="${R_MATH_AUTHORING:-missing}" ;;
        atlas-forge) result="${R_ATLAS_FORGE:-missing}" ;; numa-dinamico) result="${R_NUMA_DINAMICO:-missing}" ;;
        institution) result="${R_INSTITUTION:-missing}" ;; *) result=missing ;;
      esac
      [ "$result" = success ] || failed="${failed} $product($result)"
    done < <(jq -r '.[]' <<<"${PRODUCTS:-[]}")
    [ "${R_CONSISTENCY}" = "success" ] || failed="${failed} consistency(${R_CONSISTENCY})"
    case "${R_URBE}" in success|skipped|"") ;; *) failed="${failed} urbe-checks(${R_URBE})" ;; esac
    case "${R_LUNET2D}" in success|skipped|"") ;; *) failed="${failed} lunet2d-ci(${R_LUNET2D})" ;; esac
    case "${R_HUB:-}" in success|skipped|"") ;; *) failed="${failed} hub-ci(${R_HUB})" ;; esac
    case "${R_ECOSYSTEM_AI:-}" in success|skipped|"") ;; *) failed="${failed} ecosystem-ai-ci(${R_ECOSYSTEM_AI})" ;; esac
    case "${R_TABLETOP_RPG:-}" in success|skipped|"") ;; *) failed="${failed} tabletop-rpg-ci(${R_TABLETOP_RPG})" ;; esac
    case "${R_MATH_AUTHORING:-}" in success|skipped|"") ;; *) failed="${failed} math-authoring-ci(${R_MATH_AUTHORING})" ;; esac
    case "${R_ATLAS_FORGE:-}" in success|skipped|"") ;; *) failed="${failed} atlas-forge-ci(${R_ATLAS_FORGE})" ;; esac
    case "${R_NUMA_DINAMICO:-}" in success|skipped|"") ;; *) failed="${failed} numa-dinamico-ci(${R_NUMA_DINAMICO})" ;; esac
    case "${R_INSTITUTION:-}" in success|skipped|"") ;; *) failed="${failed} institution-ci(${R_INSTITUTION})" ;; esac
    # Rotina: os checks da main sobre o candidato também precisam passar. Crítico: a divergência vira informação para o proprietário.
    [ "${TRUSTED:-success}" = success ] || failed="${failed} confiável-main(${TRUSTED_FAILURES:-?})"
    if [ -n "$failed" ]; then
      status "$HEAD_SHA" failure falhou "$MAIN" "$COMBINED" "$CRITICALITY" "${failed# }"
      { echo "**Não integrado: checks vermelhos no estado combinado** (este PR + \`main@${MAIN:0:12}\`):${failed}. Corrija e envie — o integrador reavalia a cada push."; echo; identity; } > "$body"
      labels "$PR" +precisa-reconciliar -pronto-para-integrar
      comment "$PR" "$body"
      [ "${MORE}" = "true" ] && redispatch
      return 0
    fi
    if [ "${REQUIRES_OWNER}" != "true" ]; then land; return 0; fi
    # Owner review is checked against this exact head; labels never authorize.
    if guard_authorization; then land; return 0; fi
    status "$HEAD_SHA" success pronto "$MAIN" "$COMBINED" "$CRITICALITY" "aguardando autorização do proprietário"
    { critical_explanation; } > "$body"
    labels "$PR" +critico +pronto-para-integrar -precisa-reconciliar
    comment "$PR" "$body"
    gh workflow run pages.yml --repo "$repo" --ref "${DEFAULT_BRANCH:-main}" >/dev/null || true  # "Precisa de você" no portal
    [ "${MORE}" = "true" ] && redispatch
    return 0
  fi

  # land: crítico já testado contra esta main e com a label; COMBINED vem do status do PR (o commit exato testado).
  land
}

case "${1:-}" in
  collect) collect ;;
  prepare) prepare ;;
  finish) finish ;;
  *) echo "uso: integrate.sh collect|prepare|finish" >&2; exit 2 ;;
esac
