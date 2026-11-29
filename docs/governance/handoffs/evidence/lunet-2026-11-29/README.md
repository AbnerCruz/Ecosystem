# Data Studio no Lunet Desktop

Validação em Xorg, na janela do binário .NET 10 compilado a partir de `ed9fdcc1`. A revisão `1247c17b` muda somente o roteiro do emulador Android. Usado um workspace temporário com dados sintéticos. Evidência do [PR #1074](https://github.com/AbnerCruz/Ecosystem/pull/1074).

1. Home → Studios → Tabela. A tabela original recebeu somente o registro padrão `novo-1`.
2. **Importar CSV como nova tabela** abriu o seletor GTK. O CSV de teste tinha vírgula de campo, ponto e vírgula, UTF-8 e CRLF. O Studio gravou a nova tabela e o esquema JSON. A tabela original permaneceu com o registro padrão. [Confirmação](importado.png)
3. Voltar ao catálogo e reabrir a nova tabela. Os registros com vírgula, ponto e vírgula e acento foram exibidos. [Janela de 1280 × 800](dados-amplo.png)
4. Redimensionar para 412 × 915. **Exportar CSV** abriu o seletor GTK. A tela confirmou a exportação. [Janela compacta](exportado.png)
5. `cmp itens.csv saida.csv` retornou sucesso. Ambos os arquivos registraram o SHA-256 `5adbecda2bfe0dfd752caf0d5981619e5f38f2cedc88459c840728e5b067d956`.
6. Importar um CSV com o mesmo ID em dois registros. A interface informou a linha e a chave em conflito. Os nomes e SHA-256 dos quatro arquivos JSON permaneceram idênticos. [Mensagem de erro](csv-invalido.png)

A execução cobriu Linux Desktop. A transferência por SAF no Android e o gate DEVICE permanecem abertos.
