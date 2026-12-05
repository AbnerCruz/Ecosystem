# Teste de 24 h (em andamento)

Script: `tests/autonomia/soak.py`. Ambiente: este contêiner de teste, sem rede externa, sem VPS. Modelo: stub rotulado (não é IA).

Plano: gatilho a cada 10 min; o serviço é derrubado (SIGKILL) e religado a cada 3 h; a cada 5 min são medidos CPU, RSS, disco, execuções e falhas (`soak.csv`).

Início: 05/12/2026 14:10 UTC. **Risco conhecido:** o contêiner da sessão pode ser recolhido por inatividade antes de 24 h. Se isso acontecer, o resultado registra até onde chegou, sem extrapolar.
