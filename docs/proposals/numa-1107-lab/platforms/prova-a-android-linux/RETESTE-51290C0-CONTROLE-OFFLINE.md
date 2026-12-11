# Contraprova de isolamento no reteste 51290c0

Emulador Android 13 x86_64 (TCG), Numa Linux X11 e Eco Sync real em loopback, com espaço/cofres inteiramente novos e dois tokens de desenvolvimento efêmeros. Os três artefatos foram recompilados da revisão `51290c0a657f1396ae08fc44fb5cdf3edf13a6ab`, com verificação de SHA-256 pelo manifesto de build local; não são artefatos oficiais.

A baseline passou: o Android deixou de exibir o erro de transporte de 8fc8ed27 e o Linux mostrou na interface e no arquivo a nota enviada pelo Android. O servidor registrou a autoria `android-lab` no primeiro envio.

**Controle offline reprovado; não use este ensaio para declarar a jornada offline validada.** Após remover o listener via ADB, `adb reverse --list` não continha a porta e uma nova conexão no emulador foi recusada. Mesmo assim, ainda antes de repor a ponte, a leitura do log SQLite mostrou uma revisão da nota com o novo marcador, atribuída ao Android. A revisão ainda não aparecia no arquivo Linux no ponto observado. Uma conexão já estabelecida é hipótese, não causa comprovada; comunicação ausente não pode ser inferida só da lista de portas.

[Registro sintético saneado](reteste-51290c0-offline-control-failed.json). O próximo ensaio reaproveita os mesmos binários, mas usa nova instalação/cofres/espaço, encerra o processo Android para não carregar conexões anteriores, remove a ponte, exige recusa explícita de uma nova conexão e verifica a ausência da revisão no servidor antes de qualquer reconexão. Nenhuma alteração em #1108, CI, Qnax ou produção.
