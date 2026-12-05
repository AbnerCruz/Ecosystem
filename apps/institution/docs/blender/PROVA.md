# Prova: equipe da Instituição faz um farol low poly no Blender

Roteiro: `tests/blender/prova_blender.py`. Evidência: [`evidencia/`](evidencia/). Data: 05/12/2026. **RESULTADO: PASSOU.**

## O que é real e o que é simulado

- **Simulado: a inferência.** `tests/blender/equipe_stub.py` é um plano fixo, com toda resposta começando por "[stub]". **Não é IA e não é uma equipe real de IA.** O conteúdo dos scripts de cena (`farol.py`, `janela.sh`) foi escrito no plano fixo; quem o executa e registra é a Instituição.
- **Real:** instância nova e privada neste contêiner (sem VPS, sem rede externa, sem credencial); servidor da Instituição; criação da equipe pela coordenação através dos comandos do produto (agentes, permissões, missão com responsável e revisora); fila e execuções; executor isolado bwrap (sem rede, sem capacidades, uid 1000, rlimits) rodando **Blender 4.0.2** e Xvfb; captura da **janela real** do Blender (`import -window root` do servidor X dentro do executor); artefatos com SHA-256; revisão; exportação.

## Cadeia de autoria (de `resultado.json`)

| Agente | Acionado por | Ferramentas |
|---|---|---|
| Mai (coordenação) | a única mensagem do dono | agents.create ×2, grants.create ×5, missions.create |
| Modeladora | mission.assigned | files.write ×4, exec.run (Blender), artifacts.create ×5, missions.submit |
| Revisora | mission.review_requested | artifacts.list, artifacts.read (inspecao.txt), missions.review → aceita |

Todos os artefatos têm origem `principal:<Modeladora>/exec:<execução>`.

## Arquivos

- `farol.blend` (550 712 bytes): abre no Blender 4.0.2 (conferido também fora da Instituição: 10 objetos).
- `janela-blender.png`: captura da janela do Blender (interface completa, viewport em modo sólido). É captura da janela no servidor X virtual (Xvfb), não render.
- `inspecao.txt`: o `.blend` reaberto num segundo Blender: 8 malhas, 78 faces, 119 vértices.

## O que precisou mudar no produto (branch própria)

O executor limitava todo programa a 512 MB de espaço de endereçamento; o Blender não carrega assim. Agora `exec.run` aceita `memory_mb`, mas só até o teto que o dono do servidor define em `INSTITUTION_EXEC_MAX_MEMORY_MB` (sem teto: continua 512 MB). Isolamento inalterado. Teste: `AutonomyTests.Exec_memory_is_capped_by_owner_ceiling`. No app, com "executar programas" e "criar auxiliares" ligados, `exec.run` passa a ser delegável aos auxiliares (nunca além do que o assistente tem).

## Limites

- Blender instalado no contêiner pelo pacote do Ubuntu (4.0.2); a release atual da Instituição não instala Blender nem liga a uma estação remota.
- Na máquina da Mai, o bwrap não inicia: isso não foi reproduzido aqui; lá a prova precisa de bwrap funcional (pacote `bubblewrap` e user namespaces sem privilégio habilitados).
- Nada no aparelho. As capturas `app-*.png` são do **emulador** Android: missão concluída, artefatos com autoria e o PNG anexado aberto no app. Antes desta branch o app mostrava o PNG como texto quebrado; agora mostra imagens e avisa sobre arquivos binários.
