# 14 — Lunet: ecossistema de jogos

No Hub, Lunet abre **Lunet Hub**, ambiente especializado de criação, descoberta, distribuição e consumo de jogos. Dois públicos: criadores e jogadores. O foco é 2D/2.5D mobile-first, sem proibir outras capacidades. Não existe Lunet Engine separado. IDE abrange as ferramentas necessárias, com natureza code-first; Framework independente, código autoridade, Studio acelera sem esconder lógica. [README atual](../../apps/lunet2d/README.md), [SPEC](../../apps/lunet2d/docs/SPEC.md), [ROADMAP](../../apps/lunet2d/ROADMAP.md) são evidência/autoridade local preservada onde compatível.

## Superfícies
- Lunet Hub: biblioteca, abrir IDE/projeto, lojas, launcher e conta. Separação em binários é decisão técnica futura.
- IDE: projetos em pasta comum, código C#, Explorer, abas, execução/preview, compilação, diagnóstico/debug, testes/profiling, IA, ferramentas visuais de arte, geometria, animação, shader, UI, dados e áudio, publicação. Source↔Visual preserva semântica. Framework utilizável sem IDE.
- Asset Store: descoberta, filtros, prévia, autoria, licença, versão, dependências, compatibilidade, aquisição e instalação em projeto autorizado.
- Game Store: descrição, requisitos, autoria, licença, versões, catálogo e moderação; fonte privada por padrão; publicação não concede automaticamente código ou assets.
- Launcher: biblioteca de jogos, download verificado, instalação, atualização, execução e saves. Jogador não precisa IDE.

## Domínio
Project(id, owner, members, revision, source tree, framework/runtime version, asset refs, build profiles); Asset(id, publisher, versions, hash, type, dependencies, license, visibility); Entitlement(account, asset/game, rights, status); Build(project revision, toolchain, target, diagnostics, artifact hash, provenance); Listing(game, publisher, releases, requirements, moderation state); InstalledGame(device, version, verification); Save(game/account/slot, schema, revision). Direito de uso não equivale a redistribuição. Instalação e configuração física são locais. Saves sincronizam se contrato do jogo permitir. Artefato de build não é automaticamente confiável.

## Aceites
LUN-E01 abrir projeto existente em Android/desktop com fontes e recursos autorizados, histórico e conflitos. LUN-E02 criar jogo por código, usar Studio opcional, testar, depurar e executar. LUN-E03 adquirir/importar asset com licença, hash e dependências, falha não corrompe projeto. LUN-E04 build verificável e publicação controlada. LUN-E05 jogador instala/atualiza/executa sem IDE e preserva saves compatíveis. LUN-E06 Mai descobre framework/toolchain/asset/project/build/test autorizados, gera produto real no executor disponível; não usar biblioteca alternativa para maquiar resultado. LUN-E07 Fantasy consulta regras/fontes/assets autorizados; derivação sem conversor fixo. LUN-E08 catálogo tem draft/submitted/rejected/published/withdrawn e versões; moderação e direitos claros.

Referências: [JetBrains Toolbox](https://www.jetbrains.com/help/toolbox-app/introduction.html), [Unity Asset Store submission](https://assetstore.unity.com/publishing/submission-guidelines), [Steamworks community](https://partner.steamgames.com/doc/features/community). Investigar também framework, código dos Studios, Godot/MonoGame, comunidades e ergonomia mobile. Não decidir modelo comercial, pagamento, assinatura, execução de jogos ou toolchain remota sem provas. Preservar projetos, pacote/assinatura e histórico; não interromper PRs ativos.
