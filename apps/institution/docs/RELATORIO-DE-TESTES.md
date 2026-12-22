# Relatório de testes

## Baseline atual (2026-12-21)

| Verificação | Tipo | Resultado |
|---|---|---|
| Suíte de aceitação (`tests/Institution.Tests`) | automatizado, headless | **93 total** no commit `addcf51ca` (`origin/main`): `dotnet test tests/Institution.Tests/Institution.Tests.csproj --nologo` → 88 passou, 5 pulados (`SandboxTests` ×3 e `ExtensionTests` ×2: bubblewrap indisponível neste host). O modelo de IA é roteirizado e está marcado como SIMULADO nos testes. Linux/CI ≠ aparelho Android (NN-017/ADD-0035). |
| Varredura do catálogo: todo comando de consulta numa instância com dados | automatizado | passa (incluído nos 93) |

## Histórico 03/12/2026

| Verificação | Tipo | Resultado |
|---|---|---|
| Suíte de aceitação (registro original) | automatizado, headless | Na data, o relatório citava 46 casos; o número canônico passou a ser o baseline acima. |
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

## Instalação limpa e melhorias de tela (05/12/2026)

- `CleanInstallAndViewTests`: depois do primeiro login, organizações, agentes, missões, provedores, gatilhos, conversas, metas e contas estão vazios, e o único participante é o dono.
- A release `institution-v0.1.0` (binário x64) foi executada de verdade num diretório novo. O primeiro login viu tudo vazio, e as configurações gravadas foram só `instance.id` e `triggers.event_cursor`.
- `deploy/vps/bootstrap.sh`: o download e a conferência de SHA-256 do pacote e do `install.sh` da release foram executados. O script inteiro não rodou, porque não há systemd nem Tailscale neste ambiente.

## O que NÃO foi testado (sem maquiagem)

- **Aparelho real (moto g32 ou outro):** não testado. Emulador não é aparelho (NN-017/ADD-0035). Ficaram sem validação o toque real, o desempenho percebido, a rede móvel e o Keystore de hardware.
- **IA real (A07/A12):** não testado, porque não há credencial de provedor nesta sessão. O roteiro está em `OPERACAO.md` §Smoke.
- **`install.sh` num systemd real:** não executado, porque o contêiner não tem systemd. O binário e o `serve` foram testados.
- **Pacote `linux-arm64`:** compilado, mas não executado (não havia máquina ARM).
- **Telas de Mensagens, Missão, Agente, Permissões e Backup no emulador:** compilam, mas não foram percorridas. A emulação por software foi lenta demais e esgotou o limite de processos do contêiner.
