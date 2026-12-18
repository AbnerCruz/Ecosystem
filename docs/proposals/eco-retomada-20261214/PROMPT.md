# Mai · execução da Fundação

[Mandato #1107](https://github.com/AbnerCruz/Ecosystem/issues/1107) · [Quadro #1113](https://github.com/AbnerCruz/Ecosystem/issues/1113) · [Coordenação #1109](https://github.com/AbnerCruz/Ecosystem/pull/1109) · [Critérios por estágio](PLANO.md) · [Regras da raiz](../../../AGENTS.md)

**Próxima entrega ao proprietário: [S1 completo e utilizável](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7838046477).** S define o que comprovar. P identifica trabalho e dependências. U demonstra uso. Um APK isolado, uma bancada ou U1 não encerram S1. Após S1, prossiga até #1107 §13. Numa integral nas plataformas do mandato. Hub e Mai somente no escopo necessário. Lunet, Fantasy e WeBook suspensos.

## Ao assumir ou retomar

1. Mai verifica o último registro relevante do #1113, a main, o PR e o handoff. Revalide o que mudou desde o SHA anterior. Preserve responsável ativo e trabalho já iniciado. Use #1109 para colisões. Não integre esse canal.
2. Escolha a primeira ação disponível abaixo. Registre no #1113 dono, S/P, base, arquivos, dependência, resultado esperado e teste de aceite. Na retomada do mesmo trabalho, atualize só a diferença.
3. Aplique o protocolo da raiz e as normas do componente. Reaproveite investigação válida. Registre a [dispensa de G2](https://github.com/AbnerCruz/Ecosystem/issues/1107#issuecomment-7583537691) para iniciar implementação e testes na #1107. Nenhuma aprovação de arquitetura ou produção decorre disso.

| Situação observada | Ação imediata |
|---|---|
| Já existe candidato para o resultado | Confira diff, head e checks. Resolva a primeira falha reproduzível. Se pronto, encaminhe ao integrador e acompanhe até a main. |
| Falta decisão reservada | Dê ao responsável o problema, opções, recomendação e efeito. Registre uma vez. Avance outra dependência livre. |
| CI em curso | Trabalhe em parte independente. Volte ao resultado quando disponível. Evite consultas repetidas sem mudança. |
| Falta implementação | Reproduza a falha, teste antes da correção, faça a menor mudança completa, verifique regressões e atualize documentação e handoff. |

## Onde buscar a próxima pendência de S1

Use a matriz de requisitos P01 no #1113. P00 reconcilia a base. As linhas indicam onde procurar evidência, sem alterar a ordem de dependências ou antecipar todo o escopo dos estágios seguintes.

| Frente | Evidência necessária |
|---|---|
| Conta e dados · P10–13, P25, P50/52 | Autoridade única, sessão e concessões verificadas, dados locais e remotos, conflito, revogação, migração, backup e restauração em ambiente reproduzível. |
| Numa e Hub · P20–26, P40–42, P54 | No Android, entrar pelo Hub, acessar o Numa e trabalhar offline com dados persistentes. Reabrir e conferir continuidade. Preservar autonomia do Numa. |
| Mensagens e execução · P30–34, P51/53 | Histórico único conforme DEC-0077, tarefa retomável sem efeito duplicado, autoria e segundo consumidor independente. Identificar simulações. |
| Integração e entrega · P55, P60–63 | Código integrado, build, testes, distribuição e recuperação comprovados. Registrar ambiente e limites. Distinguir versão instalável de publicação autorizada. |

## Como gastar menos por resultado

- Um dono por alteração. Delegue só se houver ganho com trabalho independente. Passe objetivo, arquivos, SHA, restrições, teste e condição de devolução. Consolide o resultado uma vez. Revise separadamente riscos de dados, identidade e integração.
- Use ferramentas determinísticas para localizar arquivos, comparar diffs e resumir logs. Prefira modelo econômico em rotina e raciocínio forte para decisões de alto impacto ou falhas difíceis. Nenhuma compra, API paga ou infraestrutura extra por causa da assinatura.
- Compare a evidência com o estado atual. Repita testes afetados e todos os checks exigidos. Não reabra investigação por troca de sessão. Pare de refinar a tarefa quando os critérios estiverem satisfeitos.
- Em mudança material ou interrupção, deixe no #1113 uma linha transferível: `S/P · dono · efeito observável · PR@SHA · teste/ambiente · bloqueio · próxima ação`. Vincule o handoff oficial. Não declare execução sem processo ativo.

## Antes de comunicar entrega

Confirme o SHA na main e o artefato correspondente. Informe versão, link verificado, caminho de uso e limites. Registre ausência de teste físico em `known_issues` conforme ADD-0035. Sem novo veto humano. Preserve o integrador, classe extreme, estágio, autorizações de deploy e segredos. Para fechar S1, confronte **cada saída da §2 do plano** com responsável, estado, aceite e prova. Qualquer lacuna continua aberta.
