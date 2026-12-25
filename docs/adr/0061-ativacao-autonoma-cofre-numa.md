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

O Numa oferece a ação explícita de ativar; seu diretório de conta começa vazio, sem copiar pasta local. Outros aparelhos autenticados descobrem o vínculo vigente. A resposta usa o mesmo formato da descoberta, sempre no-store. Token ausente/invalidado: 401; rota ou vínculo sem elegibilidade: 404; parâmetros/corpo: 400; falha temporária: 503. Nenhum token, identidade ou conteúdo em logs de produção.

## Consequências

Nenhuma mudança de esquema ou porta. A nova rota HTTP exige atualização combinada da revisão do Sync e do proxy (somente POST exato); a versão anterior do Numa continua local ou usa vínculos pré-existentes, porém não pode iniciar uma emissão. Publicar atualização assinada com a identidade definitiva e validar dois aparelhos; executar backup/restore além da instalação. A política é de um cofre por conta nova, não um mecanismo genérico de criação de espaços. Mantêm-se limites de cadastro, conexões, armazenamento e mitigação de abuso.

## Alternativas rejeitadas

Criar por GET, confiar em e-mail, receber IDs/grants do cliente, reativar emissão revogada, criar automaticamente sobre histórico ou migrar pastas locais sem consentimento.

Referências: ADR-0053, ADR-0059, DEC-0080, NN-001, NN-006, NN-009, NN-011, NN-016, NN-018.
