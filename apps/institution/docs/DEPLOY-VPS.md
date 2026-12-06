# Instalação limpa numa VPS (Console Web)

`deploy/vps/bootstrap.sh` instala a release oficial `institution-v0.1.0` com o SHA-256 de cada arquivo fixado no próprio script.

- Cria só a instância: nenhuma organização, agente, missão, provedor, gatilho ou token. O dono entra pelo app com o código de instalação de uso único e monta a empresa pelo fluxo normal.
- A API escuta só no IP 100.x do Tailscale. O login do Tailscale é feito pelo dono, no navegador.
- Não altera SSH, firewall nem senhas, e não apaga dados: se já houver uma instalação, o instalador faz backup antes de atualizar.
- Instala uma verificação de saúde a cada boot, somente leitura, e o comando `instituicao-status`.

Uso (na Console Web, como root): baixe o script pela URL "raw" fixada num commit e confira o SHA-256 antes de executar. O agente informa o commit e o checksum vigentes no handoff.
