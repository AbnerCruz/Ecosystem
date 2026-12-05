# Controle cego da lanterna (Blender headless)

- Geração: `tests/blender/controle_cego.py` (Blender 4.x headless, `blender -b -P`).
- Revisão: `tests/blender/revisor_lanterna.py`, verificação mecânica de base quadrada, emissão e alça separada.
- Resultado: `completa` APROVADA; `sem_alca` REPROVADA por "alca separada" (controle cego passou).
- Limite: o revisor é um script determinístico, não um agente de IA. A rodada com IA real da lanterna (`lanterna_ia_real.py`) ainda não foi executada.
- Não é prova de janela do Blender: nenhum PNG de janela foi gerado nesta etapa.
