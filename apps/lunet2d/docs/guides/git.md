# Git no Lunet

O Lunet tem Git próprio, que funciona no aparelho sem instalar nada. Abra **⋯ → Ferramentas → Git**.

## Primeiros passos

1. Toque em **Iniciar repositório Git**. O Lunet cria um `.gitignore` que ignora a pasta interna `.lunet/`, `bin/` e `obj/`.
2. Em **Alterações**, toque em **Commit…**, escreva o que mudou e confirme. Na primeira vez o Lunet pede seu nome e e-mail.
3. Em **Histórico**, toque num commit para ver os arquivos alterados, reverter ou criar um ramo.

## Ramos

Crie um ramo para experimentar sem medo: **Ramos → Novo ramo…**. Troque de ramo tocando nele. Se houver mudanças não commitadas que seriam perdidas, o Lunet recusa e diz quais arquivos.

## GitHub

1. Em **Remoto**, defina o endereço, por exemplo `https://github.com/usuario/projeto.git`.
2. Crie um token no GitHub (Settings → Developer settings → Personal access tokens) com acesso ao repositório e informe em **Editar conta…**.
3. Use **Pull** para trazer novidades e **Push** para enviar.

Se o servidor tiver commits que você não tem, o push é recusado: faça **Pull** / **Receber** antes. Quando os dois lados mudam o mesmo arquivo, o Receber deixa o merge aberto: para cada conflito escolha **Manter a minha**, **Usar a do servidor** ou (em texto) **Editar manualmente** com os marcadores `<<<<<<<` / `=======` / `>>>>>>>`. **Concluir merge** só libera quando todos estiverem resolvidos; **Cancelar merge** volta ao estado anterior sem perder commits locais. Com alterações ainda não salvas em uma versão, o Receber pede para salvar antes ou cancelar.

Para baixar um projeto existente, use **Clonar do Git…** na Home da casca (ao lado de Novo jogo; também no fluxo Novo jogo). Informe a URL, a pasta de destino (padrão: pasta de projetos do app) e, se precisar, a conta Git. O repositório precisa ter o `lunet.json` na raiz.

Se a pasta de jogos for uma pasta escolhida no Android sem caminho de disco (SAF), o Lunet clona numa pasta interna temporária e copia o jogo para a pasta escolhida — o Git precisa de disco. Qualquer falha aparece no formulário e no banner de erro no topo.

## Linhas, reverter e descartar no painel Versões

No painel **Versões (Git)** da casca, **Linha atual** mostra a linha em uso. Toque em **Linhas · criar ou trocar** para ver as linhas locais, trocar de linha ou criar uma nova a partir da atual. Se houver alterações ainda não salvas em uma versão, a troca para e oferece **Salvar versão antes** ou **Cancelar**.

Abra uma versão do histórico e toque em **Reverter esta versão**. Depois da confirmação, o Lunet cria uma versão nova que desfaz aquelas mudanças, sem apagar o histórico. Se os mesmos arquivos mudaram depois, o revert é cancelado e o motivo aparece no banner de erro.

Abra um arquivo em **Mudanças** e toque em **Descartar alterações**. Depois da confirmação, o arquivo volta ao que estava na última versão.

## Receber com conflito

No painel **Versões**, **Receber** baixa e mescla o servidor. Se houver conflito, a lista de arquivos aparece no próprio painel. Arquivos de texto podem ser editados no editor (com aviso enquanto restarem marcadores). Arquivos binários só admitem a minha ou a do servidor.
