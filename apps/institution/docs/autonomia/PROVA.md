# Prova curta de autonomia: resultado

Script: `tests/autonomia/prova.py`. Evidência: [`evidencia/`](evidencia/). **RESULTADO: PASSOU** (05/12/2026).

- **Real:** o processo do servidor, SQLite, gatilho de 60 s, fila com lease, SIGKILL do serviço com `exec.run` em andamento e reinício, executor bwrap com python3 unittest, artefatos com SHA-256, revisão e exportação ZIP.
- **Simulado:** a inferência. `planner_stub.py` segue um plano fixo, rotulado "[stub]". **Não é IA.** Nenhuma credencial usada.
- **Não feito:** aparelho físico (ver VALIDACAO-G32.md), capturas do app reaberto e o teste de 24 h.

Fatos medidos: 1 ordem do dono; a programação, o código e a revisora foram criados pelo assistente; 1 ferramenta interrompida e refeita uma vez; 3 artefatos todos em v1; 1 submissão; 1 aceite pela revisora com base em `relatorio-testes.txt`; depois da entrega o gatilho foi desligado pelo próprio assistente.
