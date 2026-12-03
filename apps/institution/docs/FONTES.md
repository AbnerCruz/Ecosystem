# Referências estudadas e alternativas avaliadas

Fontes e decisões tomadas a partir de cada uma:

- **Orquestração durável:** Temporal, Inngest, DBOS. Adotados lease + fencing + checkpoint sobre SQLite; um servidor separado foi rejeitado.
- **Agentes:** LangGraph (checkpoint por passo), CrewAI e AutoGen (papéis fixos, rejeitados pelo princípio "sem receitas"), OpenAI Agents SDK (tool calls). Adotado o formato OpenAI `/chat/completions` como mínimo comum.
- **Autoridade:** Zanzibar/OpenFGA (relações). Adotada uma forma mais simples, concessão = ação × escopo de subárvore, suficiente para o MVP.
- **Sandbox:** bubblewrap (Flatpak), gVisor, Firecracker, nsjail. Adotado o bwrap pelo custo baixo em hosts pequenos.
- **SSRF:** OWASP SSRF Prevention Cheat Sheet.
- **SQLite em produção:** documentação de WAL e `BEGIN IMMEDIATE`; Litestream como opção futura de replicação.
- **Hospedagem gratuita:** Oracle Cloud Always Free; Tailscale para rede privada.
- **Android:** Keystore (AES-GCM) e Storage Access Framework para importar/exportar.

As referências e a análise completa estão no relatório `01-Relatorio-Plataforma-Institucional.md` fornecido pelo proprietário.
