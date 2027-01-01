# Conferência da primeira edição Android da Mai

O comparador avalia somente uma proposta de inclusão do produto `institution`
na Biblioteca. A decisão da identidade, a assinatura isolada e a aceitação
dos bytes pelo titular precedem essa etapa. Nada aqui inicia uma emissão
ou grava metadados do produto.

`first_channel.compare` recebe as três fontes antes e depois da proposta,
na ordem do perfil atual, da política de publicação e do registro Android.
O código e a versão são os da edição Conta. A origem deve vir de
`ecosystem.abiAndroidOrigin` na revisão aprovada. A fonte é o commit aprovado
que gerou o APK. A política é manual. A referência ao workflow descreve
somente o empacotamento sem assinatura.

As funções de leitura são fornecidas pelo operador em um processo independente.

- `review()` revalida a autorização para os bytes, o perfil, o certificado
  exclusivo e a revisão de origem. Deve interromper diante de expiração ou
  revogação.
- `decisions()` fornece as decisões atuais autenticadas, sem chaves
  repetidas. O vínculo de aprovação segue a fórmula do AbiHub.
- `observe(url, size)` realiza um GET HTTPS independente da origem com
  status 200, tipo e tamanho exatos e `no-store`, sem redirecionamento,
  compressão ou credenciais. Retorna os bytes conferidos.
- `inspect(apk, approval)` confirma com o SDK a integridade, a assinatura,
  o signatário, o pacote, a versão, o código e a arquitetura do APK recebido.

A ordem de observação é catálogo, APK e o mesmo catálogo. O digest de retorno
identifica a comparação. Ele não substitui o SHA-256 do catálogo da geração 1
nem os hashes dos objetos brutos exigidos em
[Distribuição §12](../../docs/architecture/distribution.md).
A revisão coordenada de inscrição requer as provas externas e a identidade
correspondente no piloto. Depois da inscrição, conferir também o índice antes
e depois da observação. A validação local usa dados sintéticos.

```sh
python3 -B -m unittest discover -s tools/mai-distribution -p 'test_first_channel.py' -v
```
