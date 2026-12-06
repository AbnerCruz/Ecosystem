# 03 — Pesquisa externa e comunidades

## 1. Método e limites
- Rede: `raw.githubusercontent.com`, `assetstore.unity.com`, `developer.android.com`, `source.android.com` e `jetbrains.com` responderam 200; `docs.godotengine.org` e a maioria dos sites de documentação foram bloqueados pelo proxy na investigação anterior e **não** foram contornados. `GDevelopApp/GDevelop` (README no ramo `master`) devolveu 404 (provável outro nome de ramo); lido o repositório de extensões.
- Confiança: **alta** = arquivo-fonte oficial lido integralmente na parte citada; **média** = página lida parcialmente ou HTML de SPA extraído; **baixa** = resumo de busca sem abrir a fonte (insumo da investigação anterior, marcado).
- **Comunidades (E3):** pesquisa pública complementar consultou threads públicas do Reddit, sem entrar em conta, participar ou contatar autor. São amostras auto-selecionadas, não pesquisa representativa; inferências de produto são candidatas e nunca prevalecem sobre código ou decisão do proprietário.

## 2. Editores e motores (referências de produto)
### 2.1 Godot, editor Android — confiança alta
Fonte: [`using_the_android_editor.rst`](https://raw.githubusercontent.com/godotengine/godot-docs/master/tutorials/editor/using_the_android_editor.rst).
- Editor Android existe desde 2023, "early access"; cria, desenvolve e exporta 2D/3D; requer Android 5+ e OpenGL 3.
- Permissões pedidas: acesso a todos os arquivos (sem ele, acesso limitado), `REQUEST_INSTALL_PACKAGES` (instalar APK exportado), áudio condicional. **Relevância:** o Lunet usa SAF (pasta concedida) em vez de "all files"; o instalador de APK de jogo é a mesma permissão sensível (`package.install` em `docs/contracts/permissions.json`).
- Recomenda teclado/mouse Bluetooth "para a melhor experiência"; para quem não tem teclado, um plugin de **blocos** (alternativa visual). **Relevância:** o Lunet tenta resolver sem hardware com teclado próprio (LUNET-534); hipótese **[candidata]**: medir se isso substitui teclado físico.
- Limitações listadas: **sem C#/Mono**, sem editor externo, "UX não otimizada para telefone", problema com teclado Samsung inserindo entradas aleatórias, não retoma bem com "Não manter atividades". **Relevância:** são exatamente os atritos que o Lunet declara resolver; também uma **lista de riscos de teclado Android** a testar (acentos, IMEs).
- Sync de projetos: via cliente Git de terceiros (Termux). **Relevância:** o Lunet tem Git em C# puro (ADR 0005), diferencial.

### 2.2 Godot, exportação Android e assinatura — confiança alta
Fonte: [`exporting_for_android.rst`](https://raw.githubusercontent.com/godotengine/godot-docs/master/tutorials/export/exporting_for_android.rst). Play exige AAB; assinatura com keystore não-debug gerada pelo criador ("remember the password and keep it in a safe place"); caminhos/senhas também por variáveis de ambiente. **Relevância:** confirma que **guardar a chave de release é responsabilidade do criador e requisito de produto**; o Lunet hoje prende a chave no Keystore do aparelho ([02](02-Auditoria-interna.md) §0) — diverge do padrão do mercado (chave exportável/backup).

### 2.3 Godot Asset Library — confiança alta
Fontes: [`submitting_to_assetlib.rst`](https://raw.githubusercontent.com/godotengine/godot-docs/master/community/asset_library/submitting_to_assetlib.rst); [README do backend](https://raw.githubusercontent.com/godotengine/godot-asset-library/master/README.md).
- Requisitos de submissão: o asset deve **funcionar**; `.gitignore` adequado; sem submódulos essenciais; **a licença listada deve coincidir com o arquivo de licença do repositório**, com texto e copyright (ano, titular); ícone por link direto; descrição em inglês.
- O backend atual está em **modo de manutenção**; será substituído por uma loja da Godot Foundation. **Relevância:** moderação/direitos são exigidos já na entrada; a loja gratuita comunitária é efêmera; preservar "conta + moderação + licença conferível".

### 2.4 Unity Asset Store — confiança média-alta
Fonte: [Submission Guidelines](https://assetstore.unity.com/publishing/submission-guidelines) (HTML de SPA extraído por texto).
- Revisão contra guidelines técnicas; pacotes **rejeitados** por conteúdo inseguro (proxy, dados sensíveis), por usar dados de desenvolvedor/cliente para treinar modelos sem consentimento, e por MCP/IA que degrade o editor (1.1.h/l/m).
- **Direitos:** arquivo "Third-Party Notices" listando fontes/áudio/componentes com licenças dependentes (1.2.a); **rejeita** licenças dependentes que obriguem a manter aberto/limitado uso comercial (GPL/LGPL/CC com atribuição) (1.2.b); SDK de serviço externo permanece sob o EULA (1.2.c); **proibido DRM/restrição de uso/pagamento extra dentro do asset** (1.4.a); chaves de API de terceiros não podem acabar no build do cliente (1.5.b); termos/custos de API no topo da listagem (1.5.c).
- Reenvio de conteúdo rejeitado sem modificação é proibido (2.1.h).
- **Relevância direta:** LUN-E03/E08: "direito de uso ≠ redistribuição", notices de terceiros, vocabulário de licenças e proibição de DRM no asset. O prazo de revisão "≥5 dias úteis" do insumo **não foi reconfirmado** (confiança baixa). [lacuna]

### 2.5 Defold — confiança média
Fontes: [README](https://raw.githubusercontent.com/defold/defold/dev/README.md), [COMPLYING_WITH_LICENSES](https://raw.githubusercontent.com/defold/defold/dev/COMPLYING_WITH_LICENSES.md). Repositório do motor, editor e CLI; licença própria derivada de Apache 2.0; **o criador é responsável por incluir as licenças exigidas no jogo**. Editor só desktop (insumo, baixa). **Relevância:** o jogo publicado precisa carregar avisos de terceiros; o jogo incorpora Framework e Runtime do Lunet, que por sua vez usam componentes de terceiros (por exemplo Box2D.NET e SharpGLTF no Framework/Runtime; inventário completo a fazer) — ver [07](07-Integracoes-seguranca-e-direitos.md) §5.

### 2.6 MonoGame — confiança média
Fonte: [README](https://raw.githubusercontent.com/MonoGame/MonoGame/develop/README.md). "Framework" multiplataforma (desktop, mobile, consoles); Android 6+ (API 23) via OpenGL; Vulkan/DX12 em preview em 3.8.5. **Relevância:** o Lunet é framework+IDE integrados; o par "Framework independente do IDE" já é o padrão de MonoGame. Referência para ergonomia de API e compatibilidade de dispositivos (min SDK do Lunet: verificar em `Lunet.Android.csproj`, não conferido).

### 2.7 Bevy — confiança média
Fonte: [README](https://raw.githubusercontent.com/bevyengine/bevy/main/README.md) (licença MIT/Apache). Sem editor oficial; insumo da investigação anterior (baixa-média): editor em construção, "o editor não substitui Rust". **Relevância:** valida "código autoridade + editor que acelera" (ADR 0007).

### 2.8 GDevelop — confiança média
Fonte: [GDevelop-extensions README](https://raw.githubusercontent.com/GDevelopApp/GDevelop-extensions/main/README.md). Extensões oficiais/experimentais, **buscadas e baixadas direto do editor**; submissão por PR revisado pela equipe; lista comunitária separada. **Relevância:** modelo de Asset Store **integrada ao editor** com camadas oficial/experimental/comunidade; mapeia a confiança de catálogo (curadoria vs moderação) para LUN-E08.

### 2.9 JetBrains Toolbox — confiança média-baixa
Fonte: [Toolbox App](https://www.jetbrains.com/help/toolbox-app/introduction.html) (texto extraído parcial): gerenciar instalação e atualização de produtos, escolher frequência de atualização, logout. **Relevância:** o Lunet Hub com "abrir IDE/projeto e atualizar" é análogo ao Toolbox; **o Hub do Eco** já gerencia instalação/atualização dos Products ([12](../../eco/12-Hub.md)), então o **Lunet Hub não deve duplicar** o gerenciamento de instalação do próprio Lunet (fronteira em [06](06-Arquitetura-dados-e-portabilidade.md) §2).

### 2.10 Steamworks — confiança baixa
Citado em 14; **não aberto**. [lacuna]. Esperado: modelo de lançador/biblioteca, depósitos e comunidade; a ser lido antes do G2 de Game Store.

## 3. Plataforma Android (instalação e propriedade de atualização) — confiança média
- [`PackageInstaller.SessionParams`](https://developer.android.com/reference/android/content/pm/PackageInstaller.SessionParams): parâmetros de sessão incluem `setRequireUserAction` (`USER_ACTION_NOT_REQUIRED`/`REQUIRED`/`UNSPECIFIED`); instalação por sessão exige consentimento do usuário na maioria dos casos. Página lida só nas referências à API (não integralmente).
- [App ownership](https://source.android.com/docs/setup/create/app-ownership): página acessível (200) mas texto principal **não extraído** (SPA); **[lacuna]**. Relevante a "update ownership" (quem pode atualizar um APK sem prompt) para o Launcher.
- **INFERÊNCIA/H3:** o Launcher do jogador provavelmente instala APKs por `PackageInstaller` (já citado em 18-Transicao) com prompt do sistema; a alternativa "executar dentro do launcher" (container/sandbox) é **hipótese sem prova** e traz risco de código remoto arbitrário; SPEC §19 já proíbe "download arbitrário de código remoto para contornar Android/Play". Ver [09](09-Confronto-e-decisoes.md) H3.

## 4. Síntese: aprovam / rejeitam / desejam (com a confiança acima)
| Aspecto | Evidência | Confiança |
|---|---|---|
| **Aprovam** editor mobile que realmente roda no aparelho e exporta | Godot publicou editor Android; Lunet já tem equivalente local | média |
| **Rejeitam** UX de desktop espremida no celular | Godot declara "UX não otimizada para telefone" | alta (documental) |
| **Rejeitam** perda de chave de assinatura | Godot: "keep it in a safe place"; chave presa ao aparelho do Lunet contraria | alta (documental) |
| **Desejam** alternativa sem teclado físico | Godot indica plugin de blocos; Lunet tem teclado próprio | média |
| **Desejam** loja integrada ao editor com camadas de confiança | GDevelop (oficial/experimental/comunidade) | média |
| **Rejeitam** assets com licença incorreta/sem notices | Godot (licença deve coincidir) e Unity (Third-Party Notices, anti-GPL) | alta |
| **Rejeitam** DRM dentro de asset e dados de usuário em treino sem consentimento | Unity 1.4.a, 1.1.l | média-alta |

## 5. Lacunas de pesquisa (registradas, não preenchidas)
1. Amostra pública de feedback (baixa confiança/representatividade):
   - [r/gamedev: “just port it to mobile” discussion](https://www.reddit.com/r/gamedev/comments/1qi3buy/just_port_it_to_mobile_yeah_and_just_add/), publicação e respostas sobre bordas seguras/recortes de tela, travamentos e divergências entre dispositivos Android. Isso apoia manter risco de fragmentação, ciclos de vida e safe area explícitos, mas não mede frequência nem comprova defeito no Lunet.
   - [r/gamedev: asset bundle e distribuição de fontes](https://www.reddit.com/r/gamedev/comments/1167n2e/i_bought_asset_bundles_from_humble_bundle_is_it/), usuários distinguem licença para uso no projeto de redistribuição das folhas-fontes/código e ressaltam conferir os termos originais. É feedback consistente com a regra de 14 “direito de uso ≠ redistribuição”; o conselho do fórum não substitui licença ou orientação jurídica.
   - Uma thread isolada não representa toda a comunidade; continuam faltando fóruns/Discords específicos Godot, Unity, GDevelop e experiência direta de criadores/jogadores Lunet. Não contatei terceiros.
2. Steamworks, Itch.io, Google Play (políticas para jogos instalados por launcher alternativo), F-Droid: não lidos.
3. Texto integral de app-ownership e PackageInstaller (SPA).
4. Prazos/estados de revisão de Unity Asset Store (§2.4).
5. Licenças de terceiros incorporadas pelo Lunet (Roslyn, Box2D.NET, SharpGLTF, AvaloniaEdit) e a forma de avisá-las no jogo: **[não testado]**, verificar em [07](07-Integracoes-seguranca-e-direitos.md) §5.
