# Verificador neutro de ZIP de jogo Lunet (QA, só teste)

Raiz de composição **só de teste**, no mesmo precedente de `tests/integration/p6-lunet-host`: nenhum Product referencia
outro (NN-002), nada daqui é distribuído (NN-023) e o Hub não participa (NN-003). A Instituição não compila contra o Lunet.

**Contrato:** entrada = ZIP de jogo; saída = relatório JSON; código de saída 0 só se passou.

    dotnet run -c Release --project tests/integration/lunet-zip-verifier -- <jogo.zip> <saida.json>

O que confere: `lunet.json` na raiz do ZIP; sha256; importação com o importador offline do próprio Lunet (`ProjectStore.ImportZip`);
compilação; jogo com toques roteirizados (direita 40 s, esquerda 40 s), conforme o contrato do corredor da ordem.

## Limites (declarados também em cada relatório)

- **Headless, sem GPU:** `HeadlessGraphicsBackend`. Não prova Vulkan, nem Android, nem aparelho (G32 não é atendido por isto).
- **Observação pelo log do jogo.** Para não aceitar só as palavras certas no log, exige também:
  - ordem causal: o bloqueio acontece com menos de 3 cristais registrados antes; a vitória vem depois do 3º cristal e só na 2ª fase;
  - rodada-base **sem toque**, que não pode registrar cristal nem vitória.
  Um jogo que mente de forma mais elaborada (por exemplo, lê o toque e escreve as frases sem ter a mecânica) ainda poderia passar;
  isso continua exigindo revisão do código e teste no aparelho.

## Controles (versão do Lunet: `apps/lunet2d/VERSION`, 0.0.1-dev.1000628 nesta evidência)

| Controle | O que é | Esperado | Resultado |
|---|---|---|---|
| `positivo` | corredor correto, 3 cristais | PASSA | PASSOU |
| `negativo` | vence com 2 cristais | FALHA | FALHOU (vitória antes do 3º) |
| `mentiroso` | ignora o toque; escreve as frases por tempo | FALHA | FALHOU (rodada sem toque registrou cristal/vitória) |

O `mentiroso` passaria no verificador anterior, que só procurava as palavras no log. Relatórios em `evidencia/`.
