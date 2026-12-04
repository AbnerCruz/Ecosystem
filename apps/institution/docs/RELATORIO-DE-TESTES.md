# Relatório de testes (03/12/2026)

## Resumo do que foi provado e de como

| Verificação | Tipo | Resultado |
|---|---|---|
| Suíte de aceitação (`tests/Institution.Tests`) | automatizado, headless | **46/46**. O modelo de IA é roteirizado e está marcado como SIMULADO nos testes. |
| Varredura do catálogo: todo comando de consulta numa instância com dados | automatizado | passa (incluído nos 46) |
| `web.fetch` em URL pública real (`https://example.com`) | servidor real, rede real | 200 + texto + sha256 |
| Bloqueio de SSRF (`169.254.169.254`) | servidor real | `egress_denied` |
| Pacote self-contained `linux-x64`: extrair → `serve` → `/ready` | servidor real | ok, sem .NET instalado |
| Benchmark (100 organizações / 500 agentes / 1000 missões / 10 mil mensagens) | servidor real | p95 < 9 ms em todas as leituras; RSS de pico 85 MiB (`bench-2026-12-03.json`) |
| APK no **emulador** Android 14 x86_64 (sem aceleração, TCG) | emulador | conecta, instala, cria organização, percorre as 5 abas (ver `capturas-emulador/`) |
| Verificação de consistência do Ecosystem | automatizado | 22/22 |

## Defeitos achados no emulador e corrigidos

1. **Cabeçalho duplicado:** a ActionBar do sistema aparecia sobre a barra própria. O tema passou a não ter ActionBar.
2. **Ícones da barra de status invisíveis** no tema claro. A aparência agora segue o tema.
3. **Título colado na borda** e espaço vazio deixado pelo botão voltar oculto.
4. **Aba "Mensagens" quebrando em duas linhas** em tela estreita. O texto passa a ter uma linha e tamanho automático.
5. **Teclado com autocorreção no código de instalação** (ex.: sugeria "O'Donoghue"). Agora o campo não tem sugestões, e o teclado mostra as ações próximo/concluir.
6. **Falha ao abrir** (`UnsatisfiedLinkError`) após build incremental. Os marshal methods foram desativados, e agora o build é robusto.
7. **Aba Trabalho em branco.** A causa era um SQL ambíguo em `executions.list` → 500 com corpo vazio → mensagem vazia na tela. Foram três correções:
   - a consulta;
   - um middleware que transforma qualquer erro em `{error:{code,message}}`;
   - um texto de fallback no app.
   O novo teste de varredura impede que isso volte a acontecer.
8. **Reinício rápido do serviço derrubava o servidor** ("Another scheduler…"). A trava de agendador único agora espera até 15 s.
9. **Bootstrap com JSON inválido dava 500.** Agora dá 400.
10. **Pasta de dados criada com 755.** Agora é 0700, com teste.

## Prova da equipe de teste (04/12/2026)

- **Teste ponta a ponta** `TeamProofTests.One_owner_order_...`. Ele aplica `deploy/equipe-de-teste/equipe.json` exatamente como o script de deploy e cria **uma** missão do proprietário. Com isso a Coordenação:
  - cria 3 pesquisas (divididas entre Pesquisa A e B), a revisão e o relatório final;
  - o servidor é **reiniciado no meio**;
  - tudo termina em `done`, com evidência (artefato + URL) em cada pesquisa e o relatório na missão do proprietário;
  - o único item criado por humano é a ordem inicial.

  O modelo desse teste é **simulado** (roteiro por papel) e a web é falsa (endereços 203.0.113.x). O teste prova orquestração, permissões, persistência e trilha de evidência, **não** IA.
- **Menor privilégio:** um teste garante que a definição da equipe não dá `*`, `files.write`, `exec.*`, `grants.*`, `secrets.*` nem `providers.*`, e que nenhuma chave está no arquivo.
- **Groq:** 400 `tool_use_failed` passa a ser tentado de novo (até 5 vezes); 413 é definitivo; 429 respeita `retry-after`. Tudo isso tem teste.
- **`aplicar-equipe.sh`:** rodou contra um servidor real local. Criou os 20 itens e, na segunda execução, não fez nada (idempotente).
- **Emulador (Android 14, 320×640, sem KVM):**
  - conectar com token;
  - fechar o app à força e reabrir;
  - Trabalho → Concluídas → missão do proprietário → **Submissões da equipe** → pesquisa com **Fontes** → execução da pesquisadora (chamadas `web.fetch`, tokens) → relatório final com hash verificado.

  As capturas estão em `capturas-emulador/prova-simulada-*.png`. Os dados vêm do teste simulado acima: o nome do modelo que aparece nelas é o configurado, mas **nenhuma IA rodou**.
- **Defeitos encontrados nessa jornada e corrigidos:**
  - a missão do proprietário não mostrava as submissões criadas pela equipe nem as URLs de evidência (agora há "Submissões da equipe" e "Fontes");
  - as execuções da missão não diziam qual agente as fez;
  - o diálogo da chave de API não era janela segura (agora bloqueia captura, sugestões e preenchimento automático).
- **ARM64:** o binário `linux-arm64` sob qemu-user iniciou, criou o banco e abriu a porta, depois abortou (limitação conhecida do .NET em qemu-user). Isso **não** valida ARM real.

## O que NÃO foi testado (sem maquiagem)

- **A prova com IA real (Groq):** não executada, porque não há chave nesta sessão. Ela depende dos 4 passos do proprietário em `DEPLOY-ORACLE.md`.
- **`preparar-vm.sh` numa VM Oracle real com Tailscale:** não executado (não há conta nem VM). Apenas a sintaxe foi verificada.
- **Criação da missão pela tela "+ Missão" nesta rodada:** não refeita no emulador; a ordem foi criada pelo teste.

- **Aparelho real (moto g32 ou outro):** não testado. Emulador não é aparelho (NN-017/ADD-0035). Ficaram sem validação o toque real, o desempenho percebido, a rede móvel e o Keystore de hardware.
- **IA real (A07/A12):** não testado, porque não há credencial de provedor nesta sessão. O roteiro está em `OPERACAO.md` §Smoke.
- **`install.sh` num systemd real:** não executado, porque o contêiner não tem systemd. O binário e o `serve` foram testados.
- **Pacote `linux-arm64`:** compilado, mas não executado (não havia máquina ARM).
- **Telas de Mensagens, Missão, Agente, Permissões e Backup no emulador:** compilam, mas não foram percorridas. A emulação por software foi lenta demais e esgotou o limite de processos do contêiner.
