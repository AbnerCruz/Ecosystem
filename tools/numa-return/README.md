# Numa Conta Abi · uma aprovação do proprietário

DEC-0083/ADR-0063 substituem os dois PRs de emissão e o disparo humano do ADR-0062. A aprovação de código e a autorização de uma publicação são distintas. A implantação começa **desabilitada**. Esta mudança não contém intenção, versão, chave, aprovação de publicação nem promoção de beta.

## Preparar a origem HTTPS antes da primeira emissão

O único destino deste protocolo é `https://abicruz.com.br/abi/urbe/current/`.
O GitHub hospeda o código, os verificadores, o despacho e o aceite dos bytes.
A escrita de tags, releases e APKs pelo receptor foi removida. As tags
anteriores são históricas. Não apagar nem substituir a 2.0.2 para testar.

Manter a admissão retirada e a assinatura delegada desligada durante a
migração. Em janela própria, preparar a raiz de distribuição independente,
o índice de controle, o catálogo e a verificação externa. Importar somente
a 2.0.2 original, código 2000086, com os 49.494.643 bytes do SHA-256 fixado
em `authorization.PREDECESSOR`, sem nova assinatura. O histórico preserva
as duas interrupções. Exigir a geração 1 confirmada na VPS, retorno HTTPS
externo e prova com o piloto atualizado do AbiHub antes de admitir a emissão.
Nunca alterar o Caddy durante a rotação de custódia.

## Preparar uma vez, após integrar os dois lados

1. Conferir os três hashes dos workflows com o controlador privado e os dois arquivos authorization.py byte a byte. GitHub Actions precisa retornar workflow_run_id na API 2026-03-10. Confirmar que o disparo pela credencial efêmera do coordenador produz o ator GitHub Actions 41898282. Nunca substituir o ator no registro.
2. Conferir o ambiente numa-account-promotion (32218457850). Revisor obrigatório User 64279184, prevent_self_review=true, can_admins_bypass=false, deployment_branch_policy com protected_branches=false e custom_branch_policies=true. Única regra de deployment permitida, tipo branch e nome literal main, sem tags. Conferir via GET do ambiente e deployment-branch-policies com o verificador administrativo do kit. Se o plano, o controle de bypass ou a prevenção de autoaprovação não permitirem essa combinação, parar sem ativar.
3. Guardar NUMA_PROMOTER_YAML_SHA256 no ambiente protegido e NUMA_ENVIRONMENT_ID no repositório. NUMA_APPROVED_RETURN_HOST é apenas o host HTTPS já admitido. Não incluir caminho, credencial ou URL temporária. Só depois de verificar custódia, Caddy e retirada da rota, admitir NUMA_ADMITTED_DEFINITION no repositório com o mesmo SHA-256 do workflow de promoção. Não criar permissão nova para o leitor.
4. DEC-0084/ADR-0064 limitam a evidência da promoção ao artefato. Os dois jobs verificam assinatura, perfis, identidade, associação declarada, versão crescente, payload e APK exato. O recibo indica `device_saf_sync=pending`. Não requer condutor Android. O consentimento para atualizar continua no aparelho.

## Por edição elegível

- A alteração revista de fonte inclui docs/distribution/numa-next.json conforme authorization.intent. base é o primeiro pai da integração, mode é numa-delegated-build-v1, previous é o último recibo de publicação, versionCode decimal é o próximo, versionName cresce, notes são públicas, expires é Unix em até sete dias. Incluir environment_id numérico, assetlinks_sha256, transfer_certificate público DER em base64 e return_cert_sha256 do destinatário de custódia. Os perfis, pacote e signer são fixos. Uma main posterior invalida o pedido. Não adicionar intenção para testar.
- Quando a integração adiciona ou altera a intenção, o integrador chama `release-reconcile.yml` com `numa_source` igual ao SHA integrado. O coordenador espera os dois checks oficiais em qualquer ordem. Somente o bot pode iniciar essa espera. Um pedido já processado permanece encerrado.
- Depois de guardar o recibo do empacotamento, o coordenador chama a mesma definição com o SHA e o ID de compilação em `numa_build`. A espera consulta o GitHub a cada 20 segundos até 100 vezes. Só faz leituras enquanto espera. Exige sucesso do único build técnico e reconfere a cadeia inteira antes de solicitar a validação privada. A validação não dispara outro acompanhamento.
- Eventos de conclusão e agendamento continuam disponíveis. Uma única fila do Numa serializa os caminhos. Se um aviso falhar, o recibo permanece válido e o agendamento pode recuperar a operação. A fila dos demais produtos ignora os avisos internos.
- Para conferir um pacote existente após perda de aviso, o proprietário pode informar os **dois** campos acima na main. A ação usa o mesmo coordenador com as mesmas verificações. Não autoriza compilação manual, repetição de tentativa ou aprovação da publicação. Uma execução sem parâmetros atende à fila geral.
- Em workflow_run o título fixado pela definição carrega o ID de origem. O coordenador compara esse ID com o evento e consulta a execução no GitHub. O receptor e a custódia repetem a consulta. Exigir execução técnica original, mesmo repositório, arquivo, main, SHA, sucesso, compromisso do pai pelo ID do filho e digest da intenção. A preparação manual continua inelegível. Execução já existente, inclusive recusada ou com erro, não é repetida. Ausência de recibo, duplicidade, divergência de versão ou tag exige reconciliação.
- A nova intenção deve incluir também `previous_generation`, inteiro positivo
  obtido do histórico verificado da VPS. A primeira passagem exige 1 e destina
  a 2.0.3 à geração 2. O coordenador recusa tags e releases concorrentes.
  Antes do build, lê o catálogo, calcula o SHA-256 do APK público anterior
  e relê o catálogo. Conferir a franquia para esse GET e as demais provas
  antes de admitir. O receptor revalida o catálogo durante os dois jobs.
- Ambos os jobs da promoção têm somente leitura de conteúdo e Actions.
  O assinador da Qnax opera uma vez sob concessão temporária, sem poder
  publicar. O job `review` recebe o candidato em envelope CMS, confere
  o APK e gera um relatório com a evidência, o hash do recibo, o hash
  da decisão de validação e o tamanho assinado. O resumo inclui a versão,
  o predecessor, a fonte, o destino, a geração, os hashes, o ambiente e o
  prazo. Após o sucesso o titular usa Review deployments uma vez, nessa
  execução. A API precisa confirmar a aprovação exclusiva do titular.
- O job `Publish <sha256>` conserva o nome para a conferência independente.
  Ele verifica novamente os mesmos bytes por outro bilhete e outro CMS.
  A política `numa-direct-v1` autoriza exclusivamente o destino fixo.
  Cada job descarta seus arquivos locais. Os três artefatos da promoção
  são os dois destinatários públicos e o relatório. Nenhum contém APK.
  O passo `Seal Qnax <sha256>` vincula o bilhete final, a política e o
  relatório. A saída `verified-awaiting-qnax` comprova apenas a verificação.
- O controlador privado precisa conferir a execução, a decisão e os recibos
  antes da entrega ao publicador isolado. Só a VPS pode trocar a geração.
  A testemunha externa deve confirmar o índice, o catálogo e o APK exato
  por GET e o controlador deve registrar a nova publicação. Confirmar também
  a oferta e a atualização pelo AbiHub. Uma troca sem confirmação exige
  conciliação da mesma operação, sem nova assinatura.
- Suspender retirando a admissão, cancelando a execução em curso, retirando a delegação e a oferta e fechando a rota. A remoção da variável não revoga sozinha um run iniciado. Conservar o histórico de recusa, autorização, rascunhos e recibos. Não repetir o disparo, a assinatura ou a publicação em caso ambíguo.

## Atualização da coordenação

Concluir o pedido anterior e confirmar o download publicado antes de trocar a main, as definições admitidas ou o controlador. Conferir as duas cópias de `authorization.py`, os três hashes dos workflows e o digest do promotor nos dois escopos do GitHub. A nova lógica só fica disponível quando as revisões estiverem alinhadas. Preservar todas as provas da edição anterior.

Executar `python3 -B -m unittest discover -s .github/integrator/tests` na raiz e `python3 -B -m unittest discover -v` na pasta dos verificadores. São testes locais sem rede. A instalação no aparelho e o funcionamento da custódia em produção precisam de evidências próprias.

## Observador do laboratório

A prova em aparelho permanece pendente e separada da promoção. Numa futura bancada autorizada com devices.py e tools/numa-lab/observer.py da mesma revisão, somente após a sonda original observar A pendente e B inalterado, o observador libera a rede de A. Só depois da confirmação nos dois editores ele permite a resposta em B. A versão final visível nos dois e a saída bem-sucedida são obrigatórias. O digest do snapshot fechado entra no vínculo das provas. Falta de sinal, ordem incorreta, caso diferente, troca de bytes ou erro invalidam a prova de bancada.

O pull de Eco Sync v1 não expõe opId nem outcome. A sequência e o conteúdo visíveis não substituem a correspondência com operações aceitas. Não usar o banco global no runner. O laboratório continua dependendo de isolamento da conta sintética, da preparação do condutor e da proveniência do recorte de recibos. Este código não provisiona esses recursos.

Verificação local sem aparelho ou autenticação por `python3 -IB tools/numa-return/test_observer.py -v`.

### Preparação do transporte local (DEC-0085)

Depois da implantação autorizada, para uma versão futura, o preparador executa no checkout verificado:

    python3 -ISB tools/numa-return/transport.py "$EXPIRACAO_UNIX"

A saída são exatamente os dois campos públicos da intenção. Revisar e fixar os valores em docs/distribution/numa-next.json junto à versão, prazo, perfis e predecessor pelo rito vigente. O comando não grava, não despacha e não admite a versão. Em STOP não substituir destinatários, não aceitar um redirecionamento nem alterar a validade. O fluxo permanece inativo até a confirmação operacional do ADR-0065.

### Recuperação específica da edição 2.0.3

Aplicar a DEC-0087 somente após conciliação privada. O par anterior e os registros de 2000087 são históricos. A intenção original não pode ser reenviada. A proposta de 2000088 exige o predecessor exato, a fonte integrada vigente, novos destinatários, artefatos e ticket. Manter a admissão suspensa durante a troca dos verificadores e dos pins. A decisão de reemitir não aprova o APK. Em caso de outra interrupção, parar e preservar a evidência.

Atualização pela DEC-0088. Reservar definitivamente também 2000088. A única transição excepcional agora é 2000086 → 2000089 após conciliação das duas interrupções. O encerramento anterior permanece intacto. Não reutilizar a intenção do repositório, os builds ou os tickets anteriores. Só integrar a intenção nova por último, sobre a main então vigente, após confirmação da instalação e dos pins.
