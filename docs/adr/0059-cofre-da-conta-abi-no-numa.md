# ADR-0059 — Cofre da Conta Abi no Numa e retomada por revisão

## Status

Aceito no escopo da composição operacional de P11, P12, P13 e P25 pela [DEC-0078 A](../governance/responses/DEC-0078.md), com identidade própria permanente do Numa e migração voluntária. A beta mantém o perfil de desenvolvimento, sem Conta Abi. Habilitação, concessões individuais, certificado, perfis e prova de publicação continuam sujeitos aos controles aplicáveis.

**Complemento:** ADR-0061 (DEC-0080 A) substitui apenas a exigência de operação manual na primeira emissão para uma conta inédita, mantendo as verificações e proibição de reemissão.

## Contexto

O Numa precisa reconhecer a mesma pessoa em dois dispositivos e continuar útil sem conexão. O provedor confirma a identidade, o produto controla a gravação local e a autoridade de Sync decide quais dados podem circular. A aprovação de um cliente no provedor não equivale a uma concessão de espaço.

## Problema

Escolher uma pasta, copiar uma sessão de outro aplicativo ou criar um espaço a partir de um nome exibido permitiria atribuir dados à conta errada. Uma restauração também pode fazer dois históricos diferentes usarem o mesmo cursor. É preciso confirmar a origem e o vínculo antes do envio e preservar as edições sem recibo.

## Opções

1. Associar automaticamente uma pasta que o aparelho já conhece. Há risco de publicar arquivos de outra pessoa.
2. Dar ao aplicativo o poder de conceder seu primeiro acesso. Isso mistura autenticação com administração.
3. Usar uma inscrição própria, descobrir somente o vínculo já concedido no servidor e manter os dados da conta em uma área privada separada.

## Decisão

A candidata implementa a terceira opção. O registro do Numa usa o navegador do sistema, PKCE S256, retorno HTTPS próprio verificado, cliente público e audiência de Sync. Uma sessão de navegador válida pode dispensar a senha. A credencial renovável fica no cofre desse aplicativo. O provisionador prepara somente um cliente desativado em um realm existente. O operador confere o registro, o APK, a associação de domínio e os dados públicos antes de qualquer habilitação.

O operador habilitado para administrar a instância executa uma migração explícita na base de autorizações. Para vincular um cofre opaco é preciso já constar como titular do espaço, ter concessão individual de leitura e escrita e ter edição local autorizada expressamente. O vínculo registra quem o emitiu e identifica univocamente a emissão. Não há escrita por descoberta. Retirada ou redução do acesso invalida o vínculo. Restituir uma concessão, por si só, não reativa uma emissão anterior.

### Composição operacional aprovada na DEC-0078 A

A [DEC-0074 A](../governance/responses/DEC-0074.md) exige decidir identidade, persistência e hospedagem em conjunto. O [aceite do laboratório](0053-eco-sync-autoridade-de-plataforma.md) deixou em aberto o banco de produção. A [DEC-0078 A](../governance/responses/DEC-0078.md) aprovou em 22/12/2026 o conjunto abaixo e a implantação após as verificações operacionais. A aprovação não concede direitos sobre cofres por si só.

* **Identidade.** Usar o Keycloak existente da Conta Abi no realm `eco`. O PostgreSQL continua exclusivo do provedor. O Numa tem registro próprio com PKCE S256. O Sync verifica emissor, assinatura, validade, cliente e audiência e consulta a autorização vigente a cada pedido.
* **Persistência.** Uma única instância ativa grava duas bases SQLite locais dedicadas, uma de histórico e outra de autorização. A operação exige migração explícita, cópia verificada fora da VPS, recibo independente e restauração que mantenha as revogações e troque a geração. Se for necessário mais de um escritor em hosts diferentes, reavaliar a persistência antes de ampliar a implantação.
* **Hospedagem.** Usar a Qnax atual com TLS no proxy aprovado, serviço dedicado sem privilégios e socket Unix privado. O proxy encaminha apenas os metadados de versão e limites do contrato, descoberta autenticada, envio e leitura. Nenhuma porta TCP adicional. Se o proxy não puder acessar o socket de forma isolada, suspender a ativação.

O [registro operacional](../../platform/eco-sync/ops/SERVICO.md#registro-do-aplicativo) identifica os campos que precisam coincidir entre provedor, API, aplicativo e domínio. A decisão de arquitetura não emite APK nem define seu certificado, a audiência, a origem ou a instância. O acesso de cada titular depende de concessão e vínculo explícitos. A resposta de 22/12 autorizou a identidade Android permanente exclusiva do Numa em custódia na Qnax, sem custo adicional ou senha do proprietário, e coexistência com a beta para migração sem remoção da origem. O [registro público candidato](../architecture/numa-account-candidate/README.md) contém o certificado real emitido e os perfis propostos, não uma aprovação de pin, instalação ou publicação.

O registro no realm começa desabilitado. A habilitação proposta confere o aceite da composição, a decisão específica do catálogo para o Numa, os dois perfis públicos do APK assinado, a instalação com domínio verificado, as rotas HTTPS e a configuração do UUID preparado no realm. O único campo que a ativação pode mudar é `enabled` desse cliente. A operação não cria usuários, espaços ou permissões.

### Contrato de descoberta do perfil Numa

Apenas o host composto explicitamente oferece `GET /eco-sync/v1/me/vault`. Não há parâmetros de usuário, identificadores na consulta ou redirecionamentos. O cliente fixa de antemão emissor, cliente, audiência, origem HTTPS e instância. A requisição usa o token da própria sessão. A autoridade P12 valida a assinatura, o tipo, os identificadores, a validade e as revogações. A leitura só confirma um vínculo inequívoco e vigente para o sujeito autenticado.

* A resposta 200 é JSON com `Cache-Control: no-store`. Contém `issuer`, `audience`, `client`, `serviceOrigin`, `serviceInstance`, `subject`, `vaultId`, `space`, `allowLocalEdits` verdadeiro e `historyGeneration`. Nenhum campo é uma credencial nova. A resposta não é uma autorização transferível.
* O cliente só envia a operação para a origem fixada e com a mesma sessão e o mesmo vínculo. O perfil inclui `X-Numa-Vault` e `X-Numa-History` em push e pull. A autoridade confere ambos e relê a concessão. Uma retirada concorrente com uma gravação é serializada pelo banco de autorização. O formato dos registros e dos cursores v1 permanece intacto.
* Ausência de autenticação, vínculo, acesso ou correspondência de cofre impede a operação. Mudança de geração suspende o envio. Indisponibilidade de transporte conserva a fila. Não há sessão de desenvolvimento, busca de origem alternativa ou conversão automática de pasta local.
* A restauração é offline. Na cópia de trabalho, a interseção conserva apenas a mesma emissão ativa, com o mesmo sujeito, cofre, espaço e emissor do vínculo e com elegibilidade nas duas bases. Um backup antigo sem vínculos resulta em zero vínculos ativos. Identificadores já usados ficam reservados. Um esquema desconhecido interrompe a restauração antes da publicação dos arquivos.
* A geração é um dado operacional imutável durante a execução, guardado fora do conjunto de backup. A autoridade deve trocá-la com o serviço parado antes de reabrir um histórico restaurado. O aparelho preserva a fila e o cursor anteriores.

### Reconciliação após restauração

A [DEC-0076 C, variante B2](../governance/responses/DEC-0076.md) rege a exclusão diante de uma edição que o aparelho não viu. Ao descobrir outra geração, o Numa cancela e drena o envio anterior. Só a confirmação online do mesmo sujeito, emissor, cliente, audiência, origem, instância, cofre e espaço permite ler o novo histórico. Cada leitura exige a concessão vigente. O cliente lê desde o início em uma área privada de preparação, sem usar o cursor anterior ou enviar operações. O protocolo Sync v1 permanece inalterado. O seletor privado da pasta física permanece o mesmo. A recuperação reabre essa pasta no Android ou no desktop pela referência já confirmada, sem escolher outra ou importar uma pasta local.

O diário identifica a revisão confirmada da nota antes da exclusão. Para uma cadeia pendente, cada operação deve partir da revisão anterior, até a exclusão. Se outra revisão estiver vigente após a restauração, o Numa preserva o texto removido na lixeira e exibe a última versão remota em Conflitos com a autoria recebida ou desconhecida. Uma operação pendente permanece identificada e bloqueada. Uma exclusão já confirmada não é recriada. O cliente não deduz um recibo de bytes iguais.

A troca local de geração seleciona os diários juntos por substituição atômica de um arquivo na mesma área privada. O diretório anterior continua íntegro. A cópia de conflito é verificada antes da troca e uma repetição reconhece os mesmos bytes. Se faltar a base, uma operação estiver inconclusiva, o destino já contiver outros bytes ou os dados anteriores de tabelas e anexos não puderem ser confirmados, a troca fica suspensa para conferência. Esta regra não resolve divergências de conteúdo binário ou de tabelas por preferência automática.

### Continuidade no aparelho

O perfil privado guarda a seleção previamente confirmada no registro cifrado da própria sessão. Essa seleção permite localizar a cópia local já existente quando o provedor ou o transporte está indisponível. Não cria uma pasta nova sem confirmação, não autoriza tráfego e não permite conhecer uma revogação enquanto o aparelho estiver offline. O serviço continua verificando a permissão de cada operação. A saída elimina a sessão armazenada. A recusa observada do vínculo remove a seleção e preserva a fila em sua origem.

O aplicativo registra a intenção antes de gravar a nota, mantendo apenas identidade da tentativa, caminho, tipo e hash no diretório privado do vínculo. Na retomada só o texto exato que corresponde a uma gravação nativa pode completar o registro pendente do diário. O indicador exibe o estado local até receber o recibo da operação e revisão atuais. Uma resposta atrasada não confirma uma alteração posterior.

### Cópia e conflitos no cofre confirmado

Restaurar um ZIP cria somente uma cópia local. A pessoa confirma em separado quais arquivos copiar e se deseja iniciar as tabelas da conta a partir de um snapshot verificado. O destino não herda a fila da beta, suas preferências ou credenciais. Só a transação nova de tabelas, em destino vazio, entra na fila do vínculo.

A criação de um anexo usa os registros opacos existentes do Sync v1. A fila confirma os blocos antes do manifesto e o receptor verifica ordem, autoria, tamanho e hash antes de criar o arquivo. O limite atual é 32 MiB por arquivo. Um conteúdo diferente no destino permanece intacto. A outra versão recebe um caminho determinístico em Conflitos.

Renomear ou excluir uma nota conserva a revisão anterior e a mesma identidade. Uma exclusão local em conflito com uma edição remota mantém o texto anterior na lixeira e o novo em Conflitos. A versão remota mantém a autoria recebida, quando disponível.

## Consequências

Um dispositivo novo abre a pasta privada do vínculo confirmado. Uma pasta local escolhida continua local. As notas de texto e tabelas usam o mesmo agendador. Edição offline conserva conteúdo e operação. A indicação de confirmação pertence à revisão exata. Um conflito retém o texto local e expõe a versão remota separadamente. O diário não reenfileira operações recusadas como novas edições.

Sem registro verificado, o produto continua local. A versão instalada ainda exige pacote e certificado autorizados, App Link verificado no Android, provedor e endpoint operacionais, duas sessões independentes do mesmo sujeito em aparelhos distintos, backup externo e recuperação demonstrada. A prova local não substitui esses aceites.

## Alternativas rejeitadas

Rejeitamos herdar tokens de outro aplicativo, inferir grants de um login, vincular diretórios antigos ou tratar um cursor numericamente compatível como sinal de continuidade.

## Referências

[ADR-0053](0053-eco-sync-autoridade-de-plataforma.md), [ADR-0057](0057-cliente-interno-da-conta-eco.md), [ECO-X01 e ECO-X08](../eco/17-Contratos.md), [NUM-E01 e NUM-E06](../eco/13-Numa.md), DEC-0074, DEC-0076, NN-006, NN-007, NN-011 e [plano da retomada](../proposals/eco-retomada-20261214/PLANO.md).
