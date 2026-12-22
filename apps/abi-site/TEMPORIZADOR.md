# Um ciclo do site do Abihub

`poll_once.py` executa uma consulta de [REGISTRO.md](REGISTRO.md) e termina.
O serviço do operador pode usar `Type=oneshot`, com um temporizador que
dispare ao iniciar a máquina e depois de cada execução. O código não instala
serviços nem cria aprovações. Não há caminhos, credenciais ou versão padrão.

Use uma unidade pertencente a root, com o código instalado em árvore
somente leitura para o publicador. Execute como usuário dedicado sem
privilégios, distinto do responsável pelas decisões. Forneça os argumentos
abaixo explicitamente ao Python do operador, sem interpolar valores de eventos.

```text
python3 -EsB /CAMINHO/poll_once.py --registry DIRETORIO_DAS_DECISOES --owner-uid UID --base PAI_DO_SITE --journal DIARIO --bench BANCADA --reader CLIENTE_EXTERNO --after-version-code PISO
```

- Use caminhos absolutos sem links. Isole entre si o pai do registro, o
  pai do site, o diário privado 0700 e a bancada. Seus ancestrais precisam
  estar protegidos contra substituição por terceiros. Sirva exclusivamente
  `PAI_DO_SITE/abi-public`. Preserve o grupo e a máscara compatíveis com
  as permissões da raiz ao criar a área de troca.
- O registro segue as permissões de REGISTRO.md. O UID é o da autoridade.
  A bancada entrega `BANCADA/<sha256>/public` já conferido pelo processo
  de [PUBLICACAO.md](PUBLICACAO.md). O piso histórico é o maior código
  anterior à adoção do diário, pelo menos 6. Nunca o deduza do evento.
- O cliente é um executável do operador, instalado separadamente. Ele e
  seus ancestrais pertencem a root, sem escrita por grupo ou terceiros.
  Não use setuid/setgid. A chamada sem shell fornece dois argumentos,
  caminho HTTP permitido e limite em bytes. O ambiente contém somente
  `PATH=/usr/bin:/bin`. O cliente deve usar o canal autenticado e executar
  `publish.https_get('abicruz.com.br', caminho, limite)` **fora da VPS**.
  Limitar a resposta na origem a `limite + 1` bytes. Em sucesso, devolver em
  stdout o status ASCII, LF e o corpo bruto. Exigir saída zero em até 30 s.
  O publicador exige 200 com tamanho exato ou, apenas para retirada do APK,
  404/410 com até um byte. O cliente não recebe o hash esperado.
- Código 0 indica ciclo concluído. A adoção da alfa 9 já publicada e a
  reconferência dos mesmos bytes também podem emitir `Verified APK`.
  Para comprovar a primeira publicação automática, exija uma versão aprovada
  com código superior a 9 e ao anterior, o registro da promoção pelo temporizador
  e os quatro GET externos do mesmo ciclo. Confira o SHA-256 de `/Abihub.apk`
  e as páginas `/`, `/docs/abihub/` e `/atualizacoes/` contra a árvore aprovada.
  Erros geram saída diferente de zero. Investigue o diário e preserve o
  histórico antes de repetir.
  O prazo da unidade deve cobrir múltiplas consultas externas, incluindo
  eventual recuperação. Não interrompa a troca entre publicação e leitura.

O temporizador não converte prova de instalação limpa em prova de atualização.
Quando já existe APK aprovado no site, a candidata precisa trazer no registro uma
nova decisão manual, com referência opaca própria e o SHA ativo. Sem ela, o ciclo
falha antes da troca e preserva a versão pública. A aprovação da candidata deve ocorrer somente depois
de testar instalação por cima, versão crescente, dados e sessão preservados.
O piso não desaparece quando o download é retirado: acima do código 9, o registro
continua obrigado a identificar o APK anterior e a nova decisão manual.
Sem APK ativo, o ciclo compara o SHA anterior com a última entrega confirmada
no diário. Se faltar a referência, preserve o site sem download e reconcilie
o histórico antes de tentar promover a atualização.

A suíte usa cliente e autoridade simulados. Antes de ativar, comprove o
canal externo e as permissões da instalação real numa área separada.

## Unidades Linux e verificação fora do servidor

Os modelos `abi-site-publish.service` e `abi-site-publish.timer` usam um processo
por vez, um minuto após o boot e dois minutos após o término de cada ciclo.
O processo não recebe privilégios e só pode escrever de forma persistente
nos dois diretórios indicados em `ReadWritePaths`. Não dê acesso ao cofre de
assinatura. A árvore de código em `/opt/abi-site` e a configuração em
`/etc/abi-site/publisher.conf` ficam sob controle de root. A configuração
tem uma atribuição por linha, sem comandos ou interpolação.

- `SITE_PARENT=/var/lib/abi-site/live`, `JOURNAL=/var/lib/abi-site/journal`.
  Se os caminhos reais diferirem, revise também `ReadWritePaths`. A raiz
  pública é exclusivamente o subdiretório `abi-public` do primeiro. A máscara
  0027 pressupõe diretórios 0750, arquivos 0640 e o mesmo dono e grupo do
  publicador. Verifique que o servidor web consegue ler os arquivos públicos.
  O diário continua 0700. O receptor rejeita trocas com permissões divergentes.
- `REGISTRY`, `OWNER_UID`, `BENCH`, `READER` e `FLOOR` correspondem aos outros
  argumentos obrigatórios descritos acima. Não configure valores vindos
  da notificação de release.
- Na outra ponta do canal autenticado, execute
  `python3 -EsB /opt/abi-site/external_read.py CAMINHO LIMITE` com os dois
  argumentos posicionais do cliente. A origem é fixa, sem redirecionamento,
  e o limite máximo por arquivo é 64 MiB. Zero serve exclusivamente para
  comprovar retirada do APK. Se o APK passar desse tamanho, reveja o limite
  antes de aprovar a próxima distribuição. Não instale esse programa como
  leitor local da VPS. O processo remoto precisa de DNS e HTTPS diretos.
- Valide com `systemd-analyze verify abi-site-publish.service abi-site-publish.timer`.
  Verifique um ciclo em área de ensaio e o retorno dos quatro GETs externos.
  Ative apenas o timer depois de conferir permissões, histórico e canal.
  Parar o timer impede o próximo ciclo. Aguarde a conclusão de qualquer
  execução iniciada antes de trocar código ou configuração.

## Primeiro ciclo após uma publicação manual

Use o maior código já tentado como piso. Para a estreia da alfa publicada
manualmente em 21/12, esse código era 9. Reconcilie eventuais tentativas
posteriores antes da instalação. Nunca reduza o piso para forçar um envio.

Se a versão ativa estiver exatamente no piso, sem cursor e sem candidata
mais nova, o primeiro ciclo exige sua decisão vigente no registro independente.
Compare a cópia privada da bancada e a raiz servida com a evidência aprovada.
O ciclo faz os quatro GETs externos, reconfere os arquivos e a decisão
e só então grava o cursor verificado. A operação mantém o diretório
público no lugar. Se a leitura falhar, o ciclo termina com erro e tenta
outra vez no próximo disparo. Revogações explícitas mantêm prioridade.

Uma candidata acima do piso segue o fluxo habitual. Uma aprovação antiga
no piso nunca reinstala um APK retirado. Um cursor já existente, inclusive
uma tentativa superior pendente, não é substituído por esta verificação.
Se o diário anterior foi perdido, recupere o histórico antes de iniciar.
