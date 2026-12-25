# Modelo de ameaças

| Ameaça | Mitigação |
|---|---|
| API exposta à internet | Escuta só em loopback. Outro endereço exige `--allow-remote`, recomendado apenas em rede privada (Tailscale/WireGuard). Falhas de autenticação têm limite de taxa. |
| Roubo do token no celular | Token cifrado com uma chave AES-GCM não exportável do Android Keystore. Revogação imediata por Acessos. Os tokens são guardados como hash no servidor. |
| Agente se dá mais poder | Autoelevação é recusada. Delegação só dentro de uma concessão delegável. A revogação cai em cascata e vale para trabalho já enfileirado. |
| Regra de evento perde autorização depois de entrar na fila | No início de cada etapa da regra de evento, inclusive na retomada, o executor consulta o criador original, verifica a concessão atual de `triggers.fire` e revalida a participação exigida na conversa. Sem autorização, a execução aguarda antes de chamar o modelo ou retomar ferramentas. Isso não cancela uma operação já despachada. |
| Prompt injection via web/arquivos | Conteúdo externo é dado, não autoridade. Toda ação passa pela verificação de concessão. Ações sensíveis podem exigir aprovação ligada aos parâmetros exatos. |
| Código malicioso em ferramenta | bwrap sem rede, com todos os namespaces, uid sem privilégio, `/usr` somente leitura, ambiente limpo, limites de CPU/memória/tempo/saída, kill da árvore. Ativar uma ferramenta passa por política/aprovação. |
| SSRF | Só IP público. A conexão fica fixada no IP verificado, e cada redirect é revalidado. Esquemas e portas são restritos. |
| Vazamento de segredos | Ficam em arquivo 0600 ou em variável de ambiente. São retirados de logs e saídas, e excluídos de backup, exportação e prompt. O APK não contém segredos. |
| Gasto descontrolado | Reserva antes de cada chamada. Custo desconhecido bloqueia. Uso não reportado consome a reserva inteira. Contas rígidas e suspensão. 429 gera espera com cooldown. |
| Duplicação por retry | Chaves de idempotência na API e nos efeitos de ferramenta. Um efeito interrompido fica marcado como indeterminado e não é repetido às cegas. |
| Adulteração de auditoria | Tabela append-only, com gatilhos que recusam UPDATE e DELETE. |
| Dois workers no mesmo trabalho | Lease com fencing token. Um lock de arquivo garante um único agendador. |
| TLS desativado | Nunca. Provedores exigem HTTPS, exceto em loopback (Ollama local). |
