# ADD-0040 — DEC-0075-B: Web entra no Numa sem reabrir Blazor/PWA

**Data:** 2026-12-14. **Autoridade:** escolha B do proprietário em DEC-0075, registrada pela Issue #1120.
**Escopo:** Numa (`apps/urbe/csharp`) e o mandato de plataformas #1107/#1113.
**Arquitetura derivada:** [ADR-0058](../../adr/0058-numa-web-avalonia-browser-e-vault-opfs.md).

## Decisão consolidada

1. Web volta a ser plataforma alvo do Numa.
2. O head Web usa `Avalonia.Browser` sobre `Urbe.Client`/`Urbe.Core`; a casca Blazor removida não volta e não existe PWA.
3. O vault do navegador exige armazenamento persistente real e contrato próprio; um filesystem em memória não satisfaz a decisão.
4. iOS e macOS assinado continuam adiados até existir conta Apple autorizada. A DEC-0075-B não autoriza despesa, conta,
   assinatura, runner, estágio ou publicação.
5. A entrada de Web substitui somente as proibições anteriores de **distribuição Web** em ADD-0020/ADR-0032 e nos
   contratos derivados. A exigência de uma interface Avalonia única, sem HTML/CSS como camada de UI, continua válida.

## Limites deste registro

Este adendo aplica a consequência normativa da alternativa já escolhida; não declara o head Web completo. Critérios,
riscos e provas do primeiro vertical estão no ADR-0058. Integração continua crítica por alterar uma decisão consolidada.
