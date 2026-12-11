# Teste de 24 h (NÃO completado)

Script: `tests/autonomia/soak.py`. Ambiente: este contêiner de teste, sem rede externa, sem VPS. Modelo: stub rotulado (não é IA).

Plano: gatilho a cada 10 min; o serviço é derrubado (SIGKILL) e religado a cada 3 h; a cada 5 min são medidos CPU, RSS, disco, execuções e falhas (`soak.csv`).

Início: 05/12/2026 14:10 UTC. **Risco conhecido:** o contêiner da sessão pode ser recolhido por inatividade antes de 24 h. Se isso acontecer, o resultado registra até onde chegou, sem extrapolar.

## Resultado: não completou 24 h (registrado em 11/12/2026)

- O primeiro processo morreu junto com o shell; foi religado isolado (setsid) às 15:25 UTC de 05/12.
- O contêiner da sessão foi recolhido depois disso. Ao retomar (11/12), o `soak.csv` guardado tem só **2 amostras**, até **t = 0,083 h** (5 min): 0 execuções, 0 falhas, 0 retomadas; RSS 84,7 → 92,4 MB; disco 0,59 MB.
- Não há dados de retomada após SIGKILL nem de CPU/RSS ociosos em horas. **O teste de 24 h não conta** (regra: só vale se completar 24 h). Repetir num ambiente que não seja recolhido (máquina própria ou servidor de teste autorizado), sem VPS de produção.
- Evidência bruta: `evidencia/soak-parcial.csv`.
