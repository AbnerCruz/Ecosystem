# Consulta de decisões do operador em Linux

O leitor `approval_registry.open_registry(parent_fd, name, owner_uid=...)` fornece
`lookup` durante o bloco `with`. Usar o mesmo contrato no consumidor de eventos e
no receptor de [PUBLICACAO.md](PUBLICACAO.md). Cada chamada relê a decisão.

O operador fornece o descritor do diretório pai confiável aberto de antemão, o
nome de uma única subpasta e o UID da autoridade. Manter o pai fixo em disco
local, fora do site, do transporte e da bancada. A autoridade é dona de ambos
os diretórios (0750) e dos registros (0640 ou 0440). O publicador deve ser um
usuário distinto, sem privilégios ou capacidade de escrita, com leitura pelo
grupo. A autenticação depende dessa separação e da integridade do host. Uma
troca do pai exige reabrir o descritor no operador. Atualizar cada decisão por
substituição atômica, nunca editando em lugar.

Cada arquivo `<sha256>.json` em UTF-8, com até 16 KiB, contém exatamente
`status` (`approved` ou `revoked`), `reference` e `evidence` com todos os
campos de `publish.Evidence`, inclusive as duas partidas. Somente uma revogação
explícita válida devolve `None`. Ausência, troca durante a leitura e erros de
consulta interrompem a operação. O publicador continua responsável por validar
a revisão da sonda, os arquivos, a aprovação atual e a resposta HTTPS externa.

Este módulo não escreve decisões, não examina avisos do instalador e não inicia
serviço. Os testes usam registros sintéticos, identidade simulada e HTTP local.
