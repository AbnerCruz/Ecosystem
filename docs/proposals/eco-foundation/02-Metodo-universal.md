# 02 — Método universal de fundação, investigação e produção

Registro de rationale e proposta que originou a revisão da §10 do [protocolo canônico](../../governance/protocolo-estudo-desenvolvimento.md) nesta branch. Não constitui autoridade operacional concorrente; após integração governada, a regra será exclusivamente a do protocolo e as referências em AGENTS. Até então, a main permanece vigente. O Numa 00–10 é exemplo de profundidade; o formato abaixo é cobertura, não número obrigatório de páginas.

| Etapa | Ação | Saída e prova |
|---|---|---|
| E0 Mandato | Delimitar objetivo, escopo, autoridade, não objetivos, dependências, concorrência | Registro de direção, base Git e critérios de sucesso |
| E1 Auditoria | Ler código efetivo, fluxos, testes, decisões, feedback, falhas e releases; executar baseline | Inventário com caminhos/linhas, versões, cenários, riscos e lacunas |
| E2 Pesquisa | Documentação primária, papers, concorrentes, código aberto, testes e alternativas | Fichas com mecanismo, versão, licença, custo e contraprova |
| E3 Comunidades | Issues, discussões, relatos de uso, acessibilidade e ergonomia | Aprovação/rejeição/desejo; amostra, data, viés e confiança |
| E4 Compreensão | Reconstituir domínio, jornadas, dados, UI e execução ponta a ponta | Mapas de estado, sequência, ownership, UX, falhas |
| E5 Confronto | Visão × código × referências × restrições | Incorporar/adaptar/rejeitar/investigar; ADR candidato e critérios |
| E6 Especificação | Definir produto final, contratos, riscos, requisitos, aceites e fases | Dossiê reconstruível, matriz requisito→teste, planos de migração |
| E7 Prova | Após gate de estudo, experimentos isolados de viabilidade quando necessários | Hipótese, protocolo, ambiente, resultado negativo ou positivo e decisão |
| E8 Produção | Somente com direção e gate pertinentes; TDD, incrementos verticais, integração | Código real, testes, capturas, relatórios e commits |
| E9 Verificação | Revisão independente, regressões, desempenho, segurança, recuperação | Provas rastreáveis, limitações e aceite por tipo |
| E10 Entrega/evolução | CI, release autorizada, observação, feedback e correção | Artefato, versão, migração, handoff, próxima lacuna |

### Gates
G0: mandato registrado e escopo conhecido. G1: entendimento suficiente, inventário e lacunas; permite provas isoladas autorizadas, não produto incompreendido. G2: direção clara e especificação consistente; decisão de arquitetura fundamentada, critérios de aceite e testes, riscos resolvidos ou mitigados; autoriza produção da fatia definida. G3: implementação verificada e integrada conforme política vigente. G4: lançamento com critérios de produto e evidência, sem inventar DEVICE. A etapa de teste do estudo (baseline existente) não é licença para scaffolding. Experimento novo usa dados sintéticos, ambiente isolado e não vira implementação por acidente.

Para correção localizada, usar o mesmo raciocínio proporcional: reprodução, leitura, referências relevantes, hipótese causal, teste de regressão, correção e evidência. Não exigir dossiê novo para cada vírgula; atualizar fonte canônica se mudança material. Para produto novo, reescrita, fundação, mudança de arquitetura/UX relevante, exigir cobertura integral. Se não há código, auditoria descreve referências e componentes legados, sem inventar baseline.

### Cobertura de fundação
Índice e precedência; identidade; descrição acabada; jornadas; pesquisa externa e comunidades; auditoria; domínio; subsistemas; modelo de dados; contratos; segurança; plataforma/UX; desempenho; acessibilidade; riscos; migração; confronto; requisitos; validação; roadmap; mandato. Para cada requisito: ID, origem, comportamento normal, falhas, dependências, aceite e evidência. Decisões rejeitadas e incertezas têm motivo e experimento. Não duplicar roadmap, status ou especificação concorrente.

### Teste de reconstruibilidade
Revisor independente, que não recebeu o chat original, descreve o produto acabado, realiza caminhadas de jornada e explica fluxos de dados/autoridade; cotejar com requisitos e mandato. Qualquer lacuna material retorna ao estudo. Incluir casos inesperados, não apenas happy path. Não vale aprovação pelo próprio autor. Não declarar percentual de cobertura sem denominador e matriz.

### Fiscalização
Na transição normativa, integrar as etapas ao protocolo existente, registrar decisão, ajustar AGENTS/Definition of Done e propor checks verificáveis de presença, referências, IDs e gates. Checks não provam compreensão nem substituem revisão. Não modificar integrador, permissões ou política de aprovação nesta proposta. Classificar trabalho, persistir decisão e handoff, manter autonomias e fluxos do proprietário; respeitar a proibição de Claude governar Eco sem nova autorização.
