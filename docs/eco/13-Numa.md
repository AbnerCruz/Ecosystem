# 13 — Numa: integração ao Eco

O [mandato 1.0](../product-plans/numa-dinamico/dossie/10-Mandato-Numa-1.0.md) e seu dossiê original preservam a autoridade de produto. Urbe é identidade histórica, não outro produto. Numa é ambiente de autoria, conhecimento e computação: notas, objetos, tipos, referências, banco de dados, Inspector, cálculo, documentos interativos, estudo, publicações, mídia, IA e extensibilidade. Não impor o banco ou a IA para escrever uma nota. O Eco amplia continuidade e colaboração, sem substituir o modelo semântico.

| Recurso | Semântica da integração |
|---|---|
| Vault | ID estável, arquivos reais, metadados e histórico; exportável, local/remoto por escolha |
| Nota e objeto | referência por identidade, revisão, conflito preservado, fonte/visual sem perda |
| Banco do usuário | operações tipadas, transações e validação; não copiar SQLite ativo |
| Anexo | bytes verificados, origem/licença, disponibilidade offline seletiva |
| Preferências | portáveis se semânticas; caminhos físicos, tokens e caches locais |
| Estudo e memória | pessoais por padrão; compartilhar explicitamente |
| Publicação | snapshot consistente e origem rastreável; export não reescreve história |

NUM-E01 editar offline no celular, continuar desktop; conflitos visíveis sem perda de referências. NUM-E02 restaurar vault e configuração em novo dispositivo, dependências e plugins indisponíveis diagnosticados. NUM-E03 conceder a pessoas/agentes acesso a projeto, vault ou recurso, com modalidade viva/histórica/cópia/snapshot e revogação. NUM-E04 operações de leitura/consulta/edição/export/publicação passam pelas mesmas invariantes do editor, não por escrita direta em banco. NUM-E05 transferir projeto completo para Mai mediante referência ou manifesto de recursos/revisões/dependências/direitos; destinatário resolve recursos autorizados, sem fluxo dedicado. NUM-E06 funcionamento local sem Hub; NUM-E07 preservar dados da beta 70 e reconstrução 1.0.

Sequência: selecionar projeto → preview da abrangência → escolher destinatário/direitos/modalidade → conceder ou criar snapshot → Mai recebe referência → usa capabilities autorizadas → devolve artefatos por operações genéricas. Leitura não implica escrita, nem redistribuição. Referência quebrada ou revogada é diagnosticada. A integração não autoriza interromper a reconstrução do Numa. Provar SAF, conflitos, referências, transações, snapshot e recuperação antes de escolher tecnologia.
