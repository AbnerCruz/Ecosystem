# ADR-0061 — Ativação autônoma do primeiro cofre privado do Numa

## Status

Aceito pela DEC-0080 A. Complementa ADR-0059 e substitui exclusivamente a regra que exige operação manual para a primeira emissão de um titular sem autoridade prévia. ADR-0060 está reservado à frente Web em curso.

## Contexto

A Conta Abi e o Sync possuem autoridades distintas. A identidade autenticada não equivale a acesso a dados. O produto precisa permitir que uma pessoa que acabou de se cadastrar inicie a sincronização sem assistência administrativa.

## Problema

O primeiro vínculo exigia três atos manuais. A descoberta somente leitura não cria nada e não distingue uma conta inédita de uma permissão retirada.

## Opções

1. Emitir automaticamente pelo GET de descoberta, sem consentimento: rejeitada.
2. Estender o Sync com uma ação autenticada separada, idempotente e exclusiva da primeira emissão.
3. Continuar com o operador manual: rejeitada pela DEC-0080 para o acesso inicial.

## Decisão

A opção 2 usa POST /eco-sync/v1/me/vault/activate, sem query nem corpo, apenas no perfil Numa. O servidor verifica o emissor, assinatura, tipo de access token, audience, client_id, sub, validade e revogações. Não recebe do cliente identidade, permissão, espaço, caminho ou ID de cofre. Uma transação de escrita na autoridade, que revalida autenticação antes de mutar e serializa revogações, cria proprietário, grant explicitamente rw e vínculo ativo com IDs opacos diferentes. Os IDs são novos e verificados contra autoridade e histórico; histórico desconhecido recusa a emissão. A descoberta GET e todas as verificações de push/pull permanecem sem mutação de autorização.

A mesma ativação concorrente retorna o mesmo vínculo vigente. A presença de qualquer vínculo anterior, inclusive inativo/reservado, de titularidade ou grant anterior impede criação automática. Um acesso retirado, reduzido ou restaurado sem continuidade não é reemitido. Restauração preserva a reserva na interseção já existente. A operação do administrador continua disponível para casos excepcionais autorizados, sem expor administração ou tokens a outros componentes.

A resposta de ativação usa o mesmo formato da descoberta, sempre no-store. Token ausente/invalidado: 401; rota ou vínculo sem elegibilidade: 404; parâmetros/corpo: 400; falha temporária: 503. Nenhum token, identidade ou conteúdo em logs de produção.

### Evolução da jornada local (25/12/2026)

**Direção de produto do proprietário, 25/12 entre 16h02 e 16h05 BRT:** na primeira abertura escolher uma pasta no dispositivo, criar a pasta Numa e oferecer **Conectar** à Conta Abi; ao autenticar, iniciar a sincronização sem uma segunda ação de ativação. A autorização de emissão permanece a da DEC-0080; não se altera o contrato do servidor.

A implementação candidata aplica essa direção:

- A seleção inicial, por si só, não abre a autenticação e não concede acesso. O botão Conectar é a manifestação explícita da intenção da DEC-0080; somente depois da sessão verificada chama o POST existente. Retomada passiva e revalidação continuam somente GET. Não se infere a elegibilidade por ausência ou falha do GET. Uma falha transitória durante a primeira ativação pode ser retomada, no mesmo processo, quando retorna a rede e ainda coincidem a instância autenticada da sessão, pasta e geração da seleção. Não se persiste intenção solta para repetir a emissão depois de reiniciar ou trocar a conta. Recusa do vínculo, retirada, troca ou histórico incompatível interrompem a retomada. O app não conecta em nome de quem escolheu somente o uso local sem se autenticar.
- Em Android, o seletor SAF concede acesso persistente à árvore-pai do provedor de armazenamento local; cria uma pasta nova `Numa` com `Local` e um filho distinto para cada cofre de conta confirmado. IDs de documentos são tratados como opacos. A associação privada fixa a árvore, o filho e uma testemunha aleatória não secreta de criação, de modo que reutilizar um nome ou ID de pasta não seja prova de identidade. Uma pasta homônima preexistente não é adotada silenciosamente. O cofre autenticado recebe somente seu conteúdo, nunca uma cópia implícita da pasta Local.
- A autoridade segue sendo a Conta Abi e o Sync. Tokens, seleção confirmada, associação do cofre/histórico, cursor, recibos e operações pendentes ficam em armazenamento privado. A existência de arquivos compartilhados ou de uma testemunha de pasta não dá acesso, não reemite vínculo nem reconstitui o diário. Se a pasta deixa de estar acessível, a entrega local não é considerada confirmada e o Sync do conteúdo não segue uma pasta alternativa.
- Em instalação existente, o cofre privado descrito no ADR-0059 permanece válido até escolha explícita de migrar. O app suspende as edições e drena a sessão anterior, copia notas, anexos, arquivos de metadados e pastas, publica a cópia portátil de tabelas descrita no ADR-0055, verifica bytes e inventário novamente sem cache, e troca atomicamente a associação privada. Mantém a origem, a fila e a geração; após a troca, o armazenamento antigo não pode receber o vínculo ativo. Interrupção antes da troca deixa a origem ativa, e uma cópia parcial só é retomada se corresponder exatamente aos arquivos originais. Reiniciar a migração mantém a tentativa anterior e cria outra pasta.
- Em reinstalação ou recuperação, abrir uma pasta antiga é uma escolha explicitamente **somente local**; jamais infere um sujeito ou vínculo a partir dos arquivos. Conectar depois requer a pasta gerenciada e o vínculo autenticado; arquivos recuperados de outra origem não entram automaticamente na conta. Outros aparelhos autenticados descobrem o mesmo vínculo vigente, sem copiar ou adotar pastas locais de outra conta.

**Limite do aceite atual:** código candidato com testes locais, sem afirmar funcionamento da jornada em Android físico ou publicação. O caminho gerenciado depende do provedor local do Android e de sua permissão persistente de leitura e gravação; não promete acesso offline em provedor de nuvem. O conteúdo visível no gerenciador de arquivos permanece acessível pelo sistema conforme suas permissões, mesmo após a saída da Conta Abi; sair não apaga esses dados.

## Consequências

Nenhuma mudança de esquema ou porta. A introdução da rota HTTP exigiu atualização combinada da revisão do Sync e do proxy (somente POST exato); versões do cliente anteriores à emissão autônoma continuam locais ou usam vínculos pré-existentes, mas não iniciam uma emissão. A evolução de jornada acima usa a rota de ativação existente e não exige uma nova rota. Promover atualização assinada com a identidade definitiva somente pelo fluxo oficial. Diferenciar headless, emulador e aparelho físico (NN-017); comprovar instalação, duas sessões independentes e sincronização/reconexão, e executar o roteiro de backup/restore além da instalação. A política é de um cofre por conta nova, não um mecanismo genérico de criação de espaços. Mantêm-se limites de cadastro, conexões, armazenamento e mitigação de abuso.

## Alternativas rejeitadas

Criar por GET, confiar em e-mail, receber IDs/grants do cliente, reativar emissão revogada, criar automaticamente sobre histórico ou migrar pastas locais sem consentimento.

Referências: ADR-0053, ADR-0059, DEC-0080, NN-001, NN-006, NN-009, NN-011, NN-016, NN-018.
