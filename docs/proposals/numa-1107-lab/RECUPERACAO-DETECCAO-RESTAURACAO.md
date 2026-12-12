# Detectar servidor restaurado sem “Tudo sincronizado” falso: prova isolada e proposta (Prova C, #1107, 12/12/2026)

**Status: proposta com evidência. Não é ADR, não está aprovada, e nenhuma correção produtiva foi feita.** Sem mudança de contrato, servidor ou código de produção; só código de teste (`tests/eco-sync-numa/RestoreDetectionProofTests.cs`, `RestoreReconcilePrototypeTests.cs`). Dados sintéticos, loopback, token de laboratório; Linux headless; sem Duet, gasto, Qnax, credencial, workflow, gate ou release.

## O problema (já provado em `RECUPERACAO-CLIENTE-NUMA.md`, testes `Gap_*`)
Com o servidor restaurado de um backup anterior ao último sync, o cliente do Numa só percebe o fato enquanto a cabeça do servidor está **abaixo** do cursor antigo (400 “cursor além da cabeça”, hoje mostrado como falha de servidor). Quando outros escritores levam a cabeça até o cursor, o 400 some e o cliente diz **“Tudo sincronizado”** com notas perdidas no servidor, exclusões perdidas e operações de outro aparelho puladas. É o bloqueador.

## Comparação de detectores (7 cenários, mesmo servidor real; `TheTwoDetectorsOnTheSameScenarios`)
Detector 1 = erro de cursor atual. Detector 2 = **geração de histórico explícita**: um id que vive **fora do arquivo do banco** (arquivo ao lado, que o procedimento de restauração substitui), enviado pelo servidor em toda resposta e guardado pelo cliente junto do cursor. Aqui um proxy de teste faz o papel do servidor ao adicionar o cabeçalho; é simulação, não achado sobre o produto.

| Cenário | Erro de cursor | Geração |
|---|---|---|
| histórico válido, outros escrevem | não (correto) | não (correto) |
| mesmo banco reaberto (reinício, Prova D) | não (correto) | não (correto) |
| restaurado, cabeça **abaixo** do cursor | sim | sim |
| restaurado, cabeça **alcançou** o cursor | **não (o falso “Tudo sincronizado”)** | **sim** |
| restaurado, operador **esqueceu** de trocar a geração | não | **não** (depende do passo do runbook) |
| restaurado, geração guardada **dentro** do conjunto de backup | não | **não** (a geração volta com o backup) |
| válido, arquivo da geração perdido | não | sim (falso positivo; direção segura, ver abaixo) |

Conclusões: (a) o erro de cursor **não** distingue histórico válido de servidor restaurado que já passou do cursor; (b) a geração distingue, **desde que** viva fora do artefato de backup e seja trocada na restauração; (c) falso positivo da geração custa uma reconciliação idempotente, não perda; falso negativo (passo esquecido) cai de volta no comportamento atual.

## Preservar pendências e conflitos sem reenviar tudo nem ressuscitar exclusões (`RestoreReconcilePrototypeTests`)
Protótipo só de teste, sobre a API pública do diário e o motor real: (1) o diário fica como está (operações pendentes, operações em conflito e cópias de conflito intactas); (2) ler o estado atual do servidor do início (pull idempotente); (3) comparar com o que o diário diz estar sincronizado e enfileirar **só as diferenças**: nota viva que o servidor perdeu é recriada; nota que o servidor tem em outra revisão segue o caminho comum de conflito (cópia visível, nunca sobrescrita); nota excluída aqui que o servidor tem viva tem a exclusão reafirmada (base = revisão do servidor); (4) descartar o cursor. Nunca confiar nos `seq` da história perdida.

Resultado no cenário (cerca de 10 notas vivas: 1 edição offline pendente, 1 conflito prévio, 1 exclusão e 1 nota na janela perdida, 1 nota editada na janela, 6 notas de outro aparelho): 3 diferenças enfileiradas (+1 pendente), não “tudo”; a edição offline chegou; o conflito anterior e sua cópia ficaram intactos; a nota perdida voltou uma vez; a exclusão **não** ressuscitou localmente e ficou como lápide no servidor; o texto v2 da nota editada na janela ficou como cópia de conflito visível e o texto canônico do servidor não foi sobrescrito; as 6 notas do outro aparelho não foram tocadas; uma segunda passada não enfileira nada novo.
**Contraprova:** (i) só descartar o cursor (`ResettingTheCursorAlone_IsNotEnough…`) deixa a nota perdida fora do servidor, a exclusão perdida (outros aparelhos ainda veem a nota) e v2 só no aparelho; (ii) mutação temporária (não recriar a nota perdida como criação) fez o teste falhar (a nota virou conflito); (iii) os testes `Gap_*` seguem verdes e fixam o problema sem a detecção.

## Opções e recomendação
| Opção | Detecta restauração com a cabeça já além do cursor? | Observação |
|---|---|---|
| A. Só erro de cursor (hoje) | não | falso “Tudo sincronizado”; 400 mostrado como falha de servidor |
| **B. Geração de histórico fora do banco (recomendada)** | **sim**, se trocada na restauração | aditiva e opcional no contrato; depende do runbook (cenário “esqueceu”) |
| C. Geração embutida no cursor opaco | não provada aqui | mesma ideia; o cliente já trata o cursor como opaco, mas muda o formato |

**Recomendação:** B, mais uma proteção do servidor **não provada aqui**: guardar no mesmo arquivo lateral a cabeça vista por último e trocar a geração sozinho na partida se a cabeça do banco estiver abaixo dela (restauração de backup mais antigo vira detectável sem depender do operador). Mais a reconciliação acima, com a política de exclusão explicitada (ver decisão).

## Compatibilidade
- Contrato: campo/cabeçalho **aditivo e opcional** (mesmo padrão de `author`); clientes antigos ignoram; servidor antigo não envia, e o cliente novo trata “sem geração” como “não sei” (cai no erro de cursor, comportamento atual).
- Diário do Numa: um campo opcional a mais ao lado do cursor. App antigo que regrava o diário o perde; o app novo então registra a geração no próximo contato **sem** reconciliar (primeira vez), então não há reconciliação espúria.
- Dados: nada é apagado; toda divergência vira cópia visível ou recriação de nota ausente.

## Decisão normativa que ainda falta (não decidida; dono do contrato eco-sync e do Numa)
1. Estender o contrato `eco-sync-wire.v1` de forma aditiva com uma **geração de histórico** (fora do arquivo do banco; trocada pelo passo de restauração do runbook; opcionalmente auto-trocada na partida pela regra da cabeça), e registrar o campo opcional no diário do Numa. Exige ADR do contrato (NN-006, NN-011).
2. Fixar a **política de reconciliação do cliente**, em especial: (a) exclusão local reafirmada com a revisão atual do servidor (“a exclusão do usuário vence” sobre uma edição de outro aparelho que o cliente nunca viu) ou exclusão tratada como conflito; (b) divergência de revisão sempre vira cópia de conflito.
3. Atualizar o runbook (passo de restauração troca a geração) e a mensagem ao usuário (“o servidor voltou a um estado anterior”, em vez de “problema no servidor (400)”).
Até essa decisão, a correção produtiva fica **pendente**; o comportamento atual (sem perda local, falso “Tudo sincronizado” possível) permanece e está fixado pelos testes `Gap_*`.

## Limites
Simulação do lado do servidor por proxy de teste; um aparelho mais motor sem interface em loopback, só notas (sem pastas, anexos ou renomeações), sem TLS, sem Android; Linux headless, não é aparelho. O protótipo usa a API pública do diário para editar o estado do teste; não é um comportamento do produto. Reproduzir: `dotnet test --project tests/eco-sync-numa/Ecosystem.Sync.NumaTests.csproj -c Release --filter-class "*RestoreDetectionProofTests"` e `"*RestoreReconcilePrototypeTests"`.
