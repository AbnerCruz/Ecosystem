# Prova C pelo aplicativo: queda normal × restauração de snapshot antigo (Linux), 12/12/2026

**Limite (leia primeiro).** Não é validação em aparelho (NN-017, ADD-0035): `Urbe.Desktop` linux-x64 real sob Xvfb com entrada X11 real (binário publicado do código de `2bc37fd1a`), eco-sync descartável (Kestrel + SQLite, loopback, token de desenvolvimento), dados sintéticos, sem IA, sem gasto. O "outro perfil" é um motor de sincronização do Numa (Core) com diário e réplica próprios, gravando 3 notas sintéticas pela mesma API de rede; não é uma segunda janela do app. A restauração segue o runbook de `prova-c-recuperacao-e-limites.md` §3 (parar, copiar o backup SQLite online sobre o banco, apagar `-wal`/`-shm`, subir). **Não adota contrato novo nem mascara a falha**: só observa o que a pessoa vê. Amplia o checkpoint 33 (só Core) com o painel real de Sincronização. Mudança de contrato continua pendente de decisão do proprietário.

Harness opt-in: `tests/eco-sync-mai-numa/ProvaCHarness.cs` (`ECO_PROVAC_DIR`); só sobe o servidor e atende arquivos de controle (`backup`, `restore`, `server-down`, `server-up`, `other-profile`); não toca vault nem o cliente.

## Jornada (edições e leituras do painel pelo app; backup/restauração pelo operador do laboratório)
Vault com `Lab.md` e `Estudo.md`; sincronização ligada pela interface.

| # | Situação | O que a pessoa vê no painel | Servidor × local (sha256 curto) | Evidência |
|---|---|---|---|---|
| 0 | Linha de base | "Tudo sincronizado" | iguais (servidor head 2, cursor c1.2) | `srv/loc` iniciais |
| 1 | **Controle A: queda normal.** Servidor parado, `Estudo` editado no app | **"1 alteração para enviar · sem conexão"** ("As alterações estão guardadas e seguem quando a conexão voltar") | local à frente do servidor | `c03` |
| 2 | **Controle A: volta do MESMO banco** | "Tudo sincronizado às 08:55" | **iguais** (`Estudo` dfc99b8031 nos dois; head 3, cursor c1.3) → **em dia de fato** | `c04` |
| 3 | Backup (head 3); depois 2 edições pelo app (`Estudo` v3, `Lab` "só na janela perdida"), sincronizadas | "Tudo sincronizado às 08:56" | iguais (head 5, cursor c1.5) | `c06`, `srv-antes-restaurar.txt` |
| 4 | **Restauração do backup** (servidor volta ao head 3) e "Sincronizar agora" | **"Aguardando para sincronizar · sem conexão. O servidor está com problema agora (400). O Numa tenta de novo sozinho."** Persistiu após 30 s | servidor `Lab` 7681437041 / `Estudo` dfc99b8031; local `Lab` de55ff80ad / `Estudo` 25bdfb5e6e; cursor local c1.5 > head 3 | `c07`, `c08`, `srv-restaurado.txt` |
| 5 | Outro perfil grava 3 notas (servidor head 6 ≥ cursor c1.5) e "Sincronizar agora" | **"Tudo sincronizado às 08:57"** (**falso**) | **divergem**: servidor `Lab` 7681437041 e `Estudo` dfc99b8031 (a versão do backup); local `Lab` de55ff80ad e `Estudo` 25bdfb5e6e (as edições da janela perdida); `DeB1`/`DeB2` do outro perfil **nunca chegaram** (só `DeB3`); cursor c1.6 | `c09`, `srv-apos-outro-perfil.txt`, `loc-apos.txt` |

## Resultado e critério discriminante
- **Itens locais preservados:** nada local foi perdido nem sobrescrito; o servidor também não foi sobrescrito pelo cliente.
- **Estágio 4 (cabeça abaixo do cursor):** o painel **não** diz que está em dia, mas descreve a causa errada ("problema no servidor (400)") e a recusa é repetida sem fim; a pessoa não é informada de que o servidor foi restaurado.
- **Estágio 5: falso "Tudo sincronizado" confirmado no app real** (mesmo defeito que os testes `Gap_*` do checkpoint 33 pinam no Core). O painel é idêntico ao do controle em dia (`c04`); **só a comparação por nota separa os dois casos**.
- **Critério discriminante** (não exige contrato novo; é verificação externa): para cada nota, comparar o sha256 do arquivo local com o do último registro do servidor, e o cursor local com a cabeça do servidor. **Em dia de verdade (controle):** hashes iguais em todas as notas e cursor = cabeça. **Falso:** alguma nota local difere da do servidor sem "alteração para enviar", e/ou notas do servidor ausentes localmente, com cursor ≥ cabeça restaurada.
- **Controle de reconexão normal:** queda e volta do mesmo banco mostram o estado honesto ("sem conexão", "1 alteração para enviar") e terminam em "Tudo sincronizado" **verdadeiro**.

## Não adotado
Nenhuma detecção de restauração, geração de histórico ou reconciliação foi implementada ou alterada (propostas no checkpoint 34, pendentes de decisão). Nada em permissões, produção, CI, gates ou release.

## Não provado
Outro perfil como segunda instância real do app; restauração com o app fechado; anexos; Android/iOS/macOS/Windows; TLS; recuperação manual pela pessoa depois do falso estado (qual ação do usuário reenviaria as edições perdidas).
