# ADR-0058 — Head Web do Numa em Avalonia.Browser com vault persistente em OPFS

## Status

Proposto para aplicar a **DEC-0075-B** (decisão do proprietário em 14/12/2026; resposta em
[`DEC-0075.md`](../governance/responses/DEC-0075.md)). Este ADR é crítico: não autoriza integração, estágio, publicação nem release.

## Contexto

A DEC-0043/ADR-0032 retirou a casca Blazor/PWA e escolheu uma única interface Avalonia em C#. Essa decisão continua
válida. Depois, o mandato de plataformas de #1107 levou a DEC-0075; o proprietário escolheu a alternativa B: Web entra,
enquanto iOS e macOS assinado ficam adiados até existir conta Apple autorizada.

O laboratório histórico provou que `Urbe.Client` desenha em `Avalonia.Browser`, mas seu filesystem Emscripten era volátil.
Um espelho experimental em IndexedDB sobrevivia a reload, porém gravava por varredura periódica e não era um contrato de
storage do produto. Publicá-lo como vault seria afirmar durabilidade que ele não garantia.

## Decisão

1. O head Web é `Urbe.Browser`, `net10.0-browser`, sobre o mesmo `Urbe.Client` e `Urbe.Core`. Não existe segunda UI.
2. `Avalonia.Browser` desenha a interface num canvas. O HTML é apenas bootstrap do runtime; não entram Razor, Blazor,
   DOM como UI, WebView, service worker, manifesto instalável nem PWA.
3. O primeiro vault Web é privado à origem e persistido no **Origin Private File System (OPFS)**. Cada gravação:
   - ocorre sob Web Locks quando a API está disponível;
   - compara os bytes lidos pelo cliente com os bytes atuais, recusando atualização perdida entre abas;
   - fecha o `FileSystemWritableFileStream` e relê os bytes antes de concluir.
4. O storage é a fronteira de plataforma `BrowserVaultStorage`; o Core continua canônico para leitura, validação e planos
   dos sidecars. JavaScript só adapta OPFS e bytes, sem regras de domínio.
5. Este primeiro vertical prova **criar → salvar → reabrir** Markdown e os metadados necessários ao editor. Não afirma
   paridade do head, suporte a anexos/importação/lixeira/movimentos, matriz de navegadores ou prontidão para publicação.

## Consequências e limites

- O vault sobrevive a reload e a uma nova instância na mesma origem e perfil. Ele não é uma pasta escolhida no sistema,
  não aparece ao lado dos arquivos do usuário e não é Eco Sync.
- Limpar “dados do site”, política de retenção/quota ou perder a origem remove o vault. Antes de qualquer distribuição,
  o produto precisa de exportação/backup e ensaio de quota, pressão de armazenamento e fechamento abrupto.
- OPFS exige contexto seguro (HTTPS, exceto loopback) e navegador compatível. Safari/Firefox/mobile ainda não estão
  validados; CI em Chromium não substitui essas provas nem validação humana (NN-017).
- A URL/origem é identidade de dados: mover a aplicação para outra origem não migra o vault automaticamente.
- O head não é PWA e não promete uso offline após esvaziar cache. Offline/distribuição são decisões futuras separadas.
- O projeto entra no build portátil e ganha um contrato Node do adaptador. Publish e E2E Chromium pertencem ao próximo
  incremento antes de qualquer release.

## Alternativas rejeitadas

- **Ressuscitar `Urbe.Web`/Blazor PWA:** duplica UI e contraria ADR-0032 e UC-34.
- **Filesystem Emscripten em memória:** perde dados no reload.
- **Espelho periódico do filesystem em IndexedDB:** pode perder a última edição e não confirma durabilidade por escrita.
- **File System Access API como única opção:** oferece pasta visível, mas não é interoperável o bastante para ser a base
  inicial. Pode entrar depois como outro storage, sem substituir o OPFS silenciosamente.

## Provas exigidas para avançar

1. contrato automatizado e Chromium real criam, salvam, reabrem OPFS e recusam conflito sem alterar os bytes;
2. `dotnet publish` do head e testes Core/Client verdes no CI;
3. E2E Chromium editando pela UI e reabrindo o mesmo perfil;
4. ensaio de fechamento abrupto, quota, exportação/recuperação e browsers suportados;
5. validação humana separada; nenhum destes itens autoriza publicação sozinho.

## Referências

DEC-0075-B; ADR-0032; ADD-0020; `docs/governance/responses/DEC-0075.md`; #1107; #1113; MANIFEST NN-002,
NN-003, NN-009, NN-011, NN-017, NN-018, NN-022 e NN-023.
