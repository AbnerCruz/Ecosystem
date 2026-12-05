# 03 — Pesquisa externa e comunidades

**Limitação (FATO):** o proxy da missão bloqueia a maioria dos sites de documentação (foundryvtt.com, paizo.com, dndbeyond.com, arxiv.org, pcgamer.com não resolveram na investigação anterior). Só `raw.githubusercontent.com` respondeu. Portanto há **poucas fontes primárias lidas** (grau alto) e muitas por resumo de busca (grau baixo/médio). Nenhuma delas é base suficiente para decidir; servem para formular hipóteses e requisitos a reconferir. Textos legais **não** foram lidos: nada aqui é parecer jurídico.

## 1. Fontes primárias lidas nesta missão (confiança alta)

| Fonte | O que mostra | Lição para Fantasy |
|---|---|---|
| `https://raw.githubusercontent.com/foundryvtt/dnd5e/master/system.json` (v6.1.2; lida) | Manifesto de sistema: `id`, `title`, `version`, `compatibility` (mínimo/verificado), `esmodules`, `styles`, `documentTypes` por tipo de documento (Actor: character/encounter/faction/group/npc/vehicle; ActiveEffect: condition/enchantment; campos `htmlFields` com par `biography.value` e `biography.public`), `packs` (compêndios) com `flags` | sistema = manifesto versionado + tipos de documento + compêndios; separação **conteúdo privado × público** no próprio campo de biografia; compatibilidade declarada; **mas** o sistema Foundry é código JavaScript (esmodules): regras programadas, não dado puro — a lição é o manifesto, os tipos e os pacotes, não o modelo de execução |
| `.../foundryvtt/dnd5e/master/README.md` (lida) | Atribuição: SRD 5.1 e SRD 5.2 da Wizards of the Coast sob **Creative Commons Attribution 4.0**; software sob MIT; "imagens e outros ativos sob vários termos, ver LICENSE de cada" | proveniência por item: conteúdo SRD com atribuição CC-BY, código com licença própria, ativos com licença separada; **licenciar código e conteúdo separadamente** |
| `.../foundryvtt/pf2e/master/README.md` (lida) | PF2e: marcas/direitos de Paizo "usados com permissão" por acordo com a Foundry Gaming LLC; mecânicas sob **OGL 1.0a**; HTML/CSS/JS sob Apache-2.0; ativos de arte com licença em `./packs/`; distribuição sob "Limited License Agreement for module development" da plataforma | **conteúdo com licença por parceria** não é transferível a outro produto; mecânicas em OGL são um regime distinto (e legado) do ORC/CC-BY; a plataforma tem sua própria licença de módulos |
| `.../foundryvtt/dnd5e/master/LICENSE.txt` (lida) | MIT para o software | confirma separação código × conteúdo |

## 2. VTTs e sistemas (por busca/resumo; confiança média/baixa)

- **Foundry VTT** (`https://foundryvtt.com/article/system-data-models/`, `.../system-development/`, `.../users/`): resultados de busca indicam `system.json`, `TypeDataModel` com `defineSchema` (campos tipados), `prepareBaseData/prepareDerivedData` (derivados separados do dado base) e papéis Player/Trusted Player/Assistant GM/Gamemaster com níveis de propriedade de documento. **Os artigos oficiais não foram lidos**; papéis e níveis de propriedade são de memória/busca. Lição provisória: schema declarativo versionado por tipo, derivação separada, permissão por documento.
- **Owlbear Rodeo, Roll20, Foundry** (comunidade; `enworld.org` threads, `czepeku.com` blog, `alternativeto.net`): aprovam Owlbear pela facilidade de iniciar e suporte mobile, Roll20 pela estabilidade/padrão para novatos, Foundry pela profundidade; rejeitam curva de aprendizado do Foundry, expectativas frustradas de edição de mapa em tempo real, perda de dados anedótica, desenho fraco no Roll20; desejam **revelação seletiva de mapas** (fog) como necessidade central. Confiança baixa (fóruns, anedótico).
- **Não pesquisados [lacuna]:** Tabletop Simulator, Fantasy Grounds, Let's Role, Talespire, Astral, Demiplane, Discord bots, Reddit (r/rpg, r/DMAcademy, r/FoundryVTT, r/SillyTavernAI), Roll20 ToS/API, extensões Owlbear.

## 3. IA como mestre e solo (busca; primários não lidos; confiança baixa/média)

- Trabalhos acadêmicos: "Static vs Agentic Game Master AI for Facilitating Solo Role-Playing Experiences" (`https://arxiv.org/html/2502.19519v1`), "Narrative Adherence in LLM driven Games" (aau.dk), PC Gamer "Generative AI is dividing RPG fans". Síntese de trechos: comunidade aprova IA como parceiro **solo** e apoio ao mestre; rejeita memória inconsistente, perda de eventos antigos quando o contexto enche, dificuldade de manter recursos/decisões, gestão de combate; há arquitetura com agente separado de consistência do mundo (ChatRPG v3). Comunidade dividida, parte hostil. Desejam **consistência de estado e memória confiável**.
- **Relevância direta:** valida a separação "motor valida, modelo propõe" de RPG-I01 e expõe as lacunas [02](02-Auditoria-interna.md) §3.11/§3.12 (agente cego, GM sem memória longa).
- **AI Dungeon:** controvérsia de moderação humana e falsos positivos (2021; Vice), e hoje a empresa afirma histórias cifradas e sem leitura humana de conteúdo não publicado (help.aidungeon.com; **alegação da própria empresa**). Lição: privacidade de campanha, política de moderação e **transparência do que é enviado ao provedor** são expectativas fortes.
- **NovelAI/SillyTavern:** lorebook/World Info ativado por palavra-chave insere texto no contexto; Author's Note perto do fim do contexto; World Info ligável a personagem, persona ou chat. Lição: recuperação por gatilho é o padrão de mercado para memória longa; não é sistema de regras nem de segredo por participante.

## 4. Licenças e direitos (confiança baixa; não lido o texto legal)

- **D&D SRD 5.2:** CC-BY-4.0 com declaração de atribuição; Wizards declara irrevogável (`dndbeyond.com/srd`, `/creator-faq`, por busca). CC-BY **não** é share-alike (opinião de fórum). Confirmado por fonte primária (Foundry dnd5e README) que redistribuidores atribuem SRD 5.1/5.2 sob CC-BY 4.0.
- **ORC:** licença de mecânicas sistema-neutra, irrevogável/perpétua segundo Paizo (`paizo.com/orclicense`, por busca), redigida por Azora Law. **Não lida.**
- **OGL 1.0a:** regime anterior (usado pelo PF2e Foundry); **não** escolher como base nova sem parecer.
- **Implicação (INFERÊNCIA):** Fantasy pode empacotar conteúdo **SRD com atribuição**, mas marcas, nomes de produto, texto e arte comercial fora do SRD, não; todo item precisa de **proveniência e licença por registro** (ver [04](04-Dominio-regras-e-segredo.md) §3). Derivar regras de um projeto Lunet (FAN-E05) exige modelo próprio de direitos (grant/licença do projeto). **Parecer jurídico primário é [lacuna]** (G2 depende).

## 5. Reaproveitado do Eco

`docs/eco/18-Transicao.md`: Ink & Switch local-first, Automerge, RFC 8252/9700, PostgreSQL RLS, MCP segurança, Syncthing/Nextcloud conflitos (não reanalisados aqui; aplicam-se à sincronização, [05](05-Arquitetura-dados-integracoes-e-seguranca.md) §4).

## 6. Conclusões que alimentam requisitos (PROPOSTA, hipótese até leitura primária)

1. Manifesto de sistema versionado + tipos de documento + compêndios com licença por item (FAN-R10..R14).
2. Campos com par privado/público e visibilidade por documento (FAN-R20..R24).
3. Fog/informação por participante é necessidade central de comunidade (FAN-R40).
4. Consistência de estado e memória longa são a dor principal da IA como mestre (FAN-R31, R32).
5. Transparência do que vai ao provedor e privacidade de campanha são requisitos de confiança (FAN-R25, R33).
