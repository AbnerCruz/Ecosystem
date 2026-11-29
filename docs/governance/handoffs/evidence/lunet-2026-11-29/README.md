# Data Studio no Lunet Desktop

Validação em Xorg, na janela do binário .NET 10 compilado a partir de `ed9fdcc1`. A revisão `1247c17b` muda somente o roteiro do emulador Android. Usado um workspace temporário com dados sintéticos. Evidência do [PR #1074](https://github.com/AbnerCruz/Ecosystem/pull/1074).

1. Home → Studios → Tabela. A tabela original recebeu somente o registro padrão `novo-1`.
2. **Importar CSV como nova tabela** abriu o seletor GTK. O CSV de teste tinha vírgula de campo, ponto e vírgula, UTF-8 e CRLF. O Studio gravou a nova tabela e o esquema JSON. A tabela original permaneceu com o registro padrão. [Confirmação](importado.png)
3. Voltar ao catálogo e reabrir a nova tabela. Os registros com vírgula, ponto e vírgula e acento foram exibidos. [Janela de 1280 × 800](dados-amplo.png)
4. Redimensionar para 412 × 915. **Exportar CSV** abriu o seletor GTK. A tela confirmou a exportação. [Janela compacta](exportado.png)
5. `cmp itens.csv saida.csv` retornou sucesso. Ambos os arquivos registraram o SHA-256 `5adbecda2bfe0dfd752caf0d5981619e5f38f2cedc88459c840728e5b067d956`.
6. Importar um CSV com o mesmo ID em dois registros. A interface informou a linha e a chave em conflito. Os nomes e SHA-256 dos quatro arquivos JSON permaneceram idênticos. [Mensagem de erro](csv-invalido.png)

A execução cobriu Linux Desktop. A transferência por SAF no Android e o gate DEVICE permanecem abertos.

## Biblioteca e execução em C#

A tabela reaberta foi publicada na Biblioteca local como `Itens CSV`, versão 1. **Usar num jogo** copiou a fonte JSON e o esquema para um jogo vazio criado no Lunet. Os dois arquivos copiados conferiram byte a byte com as origens. [Confirmação da cópia](biblioteca-copiou.png)

Em seguida, o compilador do Lunet executou o [jogo de teste](Game.cs.txt) no preview Desktop. O jogo usa `Content.LoadJson<Item[]>` e compara os dois registros com seus valores esperados. A leitura do pixel `(640,380)` na captura retornou RGB `18,177,96`. [Preview correto](preview-dados.png)

Para o controle negativo, a cópia do projeto recebeu um ID diferente. Após parar e rodar novamente, o pixel retornou RGB `210,28,19`. O arquivo de origem no Studio continuou idêntico ao original, e a cópia de teste foi restaurada. [Preview do controle negativo](preview-dados-controle.png)

## Roteiro DEVICE do recorte implementado

A validação física permanece pendente. O APK de CI `0.0.1-dev.1000622` tem ABI `arm64-v8a`, assinatura v3 e pacote `io.lunet.studio`. Os testes Android do CI usaram um emulador x86-64. [APK ARM64](https://github.com/AbnerCruz/Ecosystem/actions/runs/46222110421/artifacts/15294299703) · [Relatório e SHA-256](https://github.com/AbnerCruz/Ecosystem/pull/1074#issuecomment-7250139618)

1. No Moto G32 ou equivalente, abrir **Studios → Tabela** em modo avião. Importar [itens.csv](itens.csv) pelo seletor do Android. Voltar ao catálogo, reabrir a tabela e verificar os dois registros. Repetir a abertura em paisagem.
2. Exportar a tabela pelo seletor do Android. Conferir que o resultado contém as duas linhas, vírgula, ponto e vírgula e acento. A fixture desktop produziu bytes idênticos aos da entrada.
3. Importar [invalido.csv](invalido.csv). A tela deve indicar a chave duplicada no segundo registro. A tabela original e a importada devem continuar acessíveis ao reabrir.
4. No Sprite Studio, aproximar com dois dedos e soltar um. O dedo restante deve deslocar a imagem sem pintar. Soltar ambos e tocar novamente para pintar. Salvar, voltar e reabrir para conferir o pixel.
5. Registrar modelo, Android, ABI, versão, captura de cada resultado e logs de falhas, se houver. A prova Vulkan de CI roda em Activity de teste e os jogos continuam usando GLES.
