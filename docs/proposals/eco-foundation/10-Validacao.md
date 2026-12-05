# 10 — Matriz de provas, riscos e gates

Todos os testes abaixo são **a executar**, não evidência de sucesso. A verificação desta entrega é documental; não há software novo.

| ID | Cenário/aceite | Prova esperada |
|---|---|---|
| E-01 | Conta entra no Hub e em dois produtos sem repetir credenciais, app independente | E2E nativo, PKCE/audience, logout e revogação |
| E-02 | Android escreve nota offline; desktop edita mesma nota; reconecta | ambos conteúdos preservados, resolução e convergência |
| E-03 | Rename/move/delete simultâneo, dispositivo antigo retorna | sem ressuscitar dado indevidamente, diagnóstico explícito |
| E-04 | Transferência asset grande cai, disco cheio, retry | checksum, retomada, nenhum arquivo corrompido |
| E-05 | Registros concorrentes alteram restrição de domínio | transação válida, erro explícito, nenhuma duplicação |
| E-06 | Usuário A tenta ID de B; agente tenta outro projeto ou grant revogado | negar em todas as camadas, sem vazamento de metadados |
| E-07 | Token para Numa apresentado a Mai | rejeitar audiência; sem token passthrough |
| E-08 | Job é interrompido e retomado no servidor | lease/fencing/idempotência, custo e resultado sem duplicar |
| E-09 | App ausente, Hub offline, servidor indisponível | app instalado mantém funções locais, remoto pendente |
| E-10 | APK adulterado ou assinado com chave não esperada | bloquear, estado real e recuperação |
| E-11 | Upgrade de app preserva vault/projeto/organização/campanha | migração com backup, compatibilidade e recuperação |
| E-12 | Restore de falha real simulada | RPO/RTO medidos, DB e blobs consistentes |
| E-13 | Numa→Mai→Lunet→Fantasy | caminho do 07, artefatos e testes reais, não fluxo hardcoded |
| E-14 | Fluxo composto escolhido após congelar contratos | nenhuma integração específica nova, descoberta e operação autorizada |
| E-15 | Novo produto Fantasy no catálogo | SDK/contratos, sem alteração indevida de produtos existentes |
| E-16 | Jogador tenta ler segredos do mestre | respostas, eventos, caches e exportações não vazam |
| E-17 | Regras derivadas do jogo inválidas/ambíguas | validação, diagnóstico e revisão; nenhum dado inventado |
| E-18 | Licença não permite redistribuição | acesso ou publicação negados, proveniência preservada |
| E-19 | UX em Android representativo e desktop | jornadas reais, screenshots, teclado/toque, acessibilidade, latência e memória |
| E-20 | Conteúdo tenta instruir agente a exfiltrar secrets | isolamento, grants e auditoria efetivos |

Estratégia: unitário para domínio, property-based para merge/identidade/regras, contratos N/N-1, integração real de DB e storage, E2E multiusuário, testes de falha e segurança, profiling e testes físicos quando disponíveis. Medir baseline e candidato; publicar ambiente, commit, comando, saída, falhas e limitações. CI verde não equivale a DEVICE. Testes de restauração não usam dados reais sem autorização.

### Reconstruibilidade
Revisor independente responde com referências: qual a primeira jornada? quem é autoridade de cada dado? como identidade se propaga sem token universal? o que acontece offline? como conceder e revogar? onde executa a compilação? como instalar, atualizar e recuperar? como acrescentar produto? como converter regras sem integração hardcoded? como preservar direitos? se resposta depende de inferência material, marcar lacuna e retornar ao estudo.

### Riscos principais
R1 acoplamento Hub/Produtos (testar standalone); R2 perda de dados (conflitos/restore); R3 vazamento tenant/agente (adversarial); R4 assinaturas e migração (provas de atualização); R5 arquitetura prematura (comparar custos e reuso); R6 Qnax insuficiente (medir e separar carga); R7 IA cara ou indisponível (limites, alternativa manual); R8 reescrita interrompe produtos (branch/contratos/migração gradual); R9 fundação burocrática (cobertura proporcional e revisão independente).
