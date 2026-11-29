# Lunet IDE e Lunet Engine — delimitação dos produtos e arquitetura

**Data:** 2026-11-29  
**Natureza:** relatório de investigação e diretrizes de produto aprovadas pelo proprietário para encaminhamento ao PR de desenvolvimento.  
**Escopo desta entrega:** exclusivamente documental. A integração e reconciliação das fontes normativas cabem à missão em curso, sob a governança do Ecosystem.  
**Base examinada:** PR #1074, snapshot `7962db401317870ff032d197be952b94f2201b7c`; main `f7ef4afbfbd2faac39e3db129c8bc76f5c731333`.  
**Estado:** Lunet IDE é o produto existente. Lunet Engine é exclusivamente conceito futuro, sem autorização de implementação.

## 1. Síntese e decisão de produto

O proprietário decidiu distinguir Lunet IDE de Lunet Engine. Não se trata de dividir o aplicativo atual, reduzir a capacidade do framework ou transformar os Studios em aplicativos separados. Trata-se de preservar a natureza code-first do produto existente e reservar uma identidade distinta para uma futura ferramenta orientada à composição de mundos.

- **Lunet:** identidade tecnológica e família de produtos.
- **Lunet Framework:** fundação programável em C#, independente das ferramentas de autoria.
- **Lunet Runtime:** infraestrutura de execução e implementação dos serviços/backends.
- **Lunet IDE:** produto atual; IDE especializada no Framework, acompanhada de Studios auxiliares.
- **Lunet Engine:** conceito futuro de engine com editor de cenas, hierarquia, inspector de composição e viewport espacial do mundo.

A evolução espacial em curso permanece no escopo do IDE e do Framework. Não interromper, reverter, amputar ou reescrever a missão por causa desta distinção. O código do usuário continua a determinar a arquitetura e o comportamento do projeto.

**O Engine ainda não existe.** Não criar app, csproj, namespace, package, diretório vazio, manifesto de Product, release, roadmap operacional, UI ou contrato especulativo para ele. O uso do nome conceitual não autoriza qualquer dessas ações.

## 2. Método e limites da evidência

A investigação interna confrontou a SPEC, ADR 0007, testes de arquitetura, referências de projetos, Game/Scene2D, Inspector de execução, API espacial, Geometry Studio, Runtime e integração Android. O snapshot é experimental; presença de código não comprova funcionamento em dispositivo nem release. Não foram executados novos testes, emulador ou benchmarks nesta investigação documental.

As referências externas da seção 16 são fontes de comparação técnica a consultar na reconciliação. Não se atribuem opiniões representativas à comunidade nem se afirmam resultados de benchmarks externos não reproduzidos. O agente responsável deve confrontá-las com o código atual, seguindo o protocolo do Ecosystem.

## 3. Distinção conceitual

| Elemento | Responsabilidade |
|---|---|
| Biblioteca | Operações reutilizáveis |
| Framework | Infraestrutura, APIs e convenções de programação |
| Runtime | Execução e integração concreta com a plataforma |
| IDE | Instrumentos para escrever, compreender, executar, testar e depurar código |
| Studio | Ferramenta especializada de autoria de recursos |
| Engine | Infraestrutura de execução e modelo de composição de aplicações, incluindo abstrações de domínio |

O critério distintivo não é 2D versus 3D, nem código versus interface visual: é a autoridade sobre a arquitetura da aplicação. No IDE o usuário escolhe a composição e a estrutura. No Engine, um modelo persistente de composição visual integra-se ao código. O IDE pode ter ferramentas visuais avançadas, e o Engine poderá ter editor C# completo.

Um modelo, um mapa, uma interface ou uma composição geométrica pode ser um recurso declarativo complexo sem constituir um mundo de execução gerenciado pela aplicação de autoria.

## 4. Diagnóstico interno — dependências existentes

| Módulo | Dependências observadas no snapshot |
|---|---|
| Lunet.Framework | Nenhum ProjectReference Lunet; Box2D.NET |
| Lunet.Runtime | Framework; SharpGLTF |
| Lunet.Compiler | Roslyn; nenhum ProjectReference Lunet |
| Lunet.Editor | Compiler |
| Lunet.Core | Nenhum ProjectReference Lunet |
| Lunet.Studio | Framework e Runtime |
| Lunet.Host | Core, Compiler, Runtime e Networking |
| Lunet.Client | Host, Editor, Studio, Ai, Docs e Git |
| Lunet.Android | Cabeça da casca e integração de plataforma |
| Lunet.Desktop | Client e infraestrutura desktop |
| APK standalone | Framework, Runtime, Networking e fontes Android compartilhadas |

A base é favorável: o Framework não referencia Editor, Studio, IA nem Client. Runtime referencia Framework, não o contrário no grafo de assemblies. Compiler é independente. ArchitectureTests protege ausência de ciclos, dependências permitidas e ausência transitiva de tooling nas camadas de jogo.

Pontos de atenção, não autorização de reescrita:

1. InternalsVisibleTo do Framework e Runtime para Studio/hosts: avaliar se operações úteis a consumidores externos precisam de contratos públicos; amizade de assembly não é, por si só, dependência de compilação inversa.
2. Studio acessa representações internas de modelos; promover acesso público somente quando houver caso real e contrato adequado.
3. Standalone inclui fontes diretamente de Lunet.Android: reutilização atual válida, mas merece avaliação incremental de ownership físico se justificar.
4. Testes de ProjectReference não cobrem todo acoplamento semântico, inclusão de fontes, dependências nativas ou conteúdo empacotado.
5. Backend espacial requer distribuição nativa, ciclo de vida, diagnóstico de recursos e validação de plataforma.

## 5. Reconciliação normativa

SPEC §1 define um Product Lunet exclusivamente 2D, §2 contém “2D only”, §4 estabelece boundaries, §12 define Inspector, §13 estabelece política visual↔source e rejeita LunetEngine como nome da camada visual, §37 fixa vocabulário. ADR 0007 preserva code-first, ferramentas opcionais e independência; rejeita fragmentar IDE/Studio/Framework e usar Engine como nome do Studio.

A nova decisão **não revoga integralmente o ADR 0007**: rejeitar fragmentação do IDE e dos Studios continua correto. A nova definição de Engine é outro produto futuro, não a camada visual do IDE nem sinônimo oficial de Runtime. Reconciliar as cláusulas incompatíveis, registrar a decisão no local canônico e preservar o histórico/precedência. A remoção do limite exclusivamente 2D deve refletir a missão espacial autorizada e o seu estado real, sem anunciar capacidades não entregues.

O MANIFEST e a governança prevalecem. Não criar duas autoridades, não contornar gates, não criar componente sem consumidor, não alterar estágio de versão nem identidade estável sem necessidade e autorização. NN-001, NN-004, NN-008–011, NN-014, NN-017–022 são particularmente relevantes. O documento é entrada de consolidação, não substituto da SPEC, ADR ou MANIFEST.

## 6. Framework e Runtime: escopo

### 6.1 Fundação programável

- Matemática, vetores, matrizes, transformações, geometria, interpolação.
- Ciclo de execução, tempo, atualização e desenho; hosts e serviços de plataforma.
- Aleatoriedade determinística e procedural.
- Gráficos 2D e espaciais, câmeras, projeções, texturas, buffers, malhas e shaders.
- Áudio, entrada, toque, sensores, física, recursos, armazenamento e networking conforme suas fronteiras.
- Computação geral e processamento GPU como direção de evolução sujeita à implementação e capacidade do dispositivo.

O Framework não precisa ser uma coleção de funções de baixo nível. Conveniência e generalidade coexistem. SpriteBatch, modelos, animação, mapas, partículas, UI, física e cenas auxiliares podem permanecer, desde que não obriguem a adoção de determinada arquitetura.

### 6.2 Scene2D existente

Scene2D, Entity2D e Component2D já existem em Lunet.Scenes. O usuário chama explicitamente Update e Draw; a API não exige hierarquia persistente, serialização de cenas, nem controla a vida inteira do programa. Manter compatibilidade. Não remover ou proibir abstrações opcionais apenas porque também aparecem em engines.

### 6.3 APIs em dois níveis

A conveniência deve usar as primitivas, não o inverso:

```text
APIs convenientes (sprites, formas, modelos, materiais, partículas)
          ↓
APIs fundamentais (buffers, texturas, layouts, shaders, pipelines)
          ↓
Backends e infraestrutura de plataforma
```

A especificação pública deve ser independente de detalhes desnecessários do backend. Não esconder incompatibilidades de dispositivo. Não antecipar contratos sem requisito real nem tornar a API elementar artificialmente difícil.

### 6.4 Direção gráfica

O snapshot contém Camera3D, Mesh3D, MeshVertex, MeshDrawState, GraphicsDevice.CreateMesh/DrawMesh/ClearDepth, StaticModel, leitores/escritores glTF e WgpuGraphicsBackend. O manual usa graphicsBackend=wgpu no manifesto Android; preview, superfície e standalone possuem integração experimental. Os relatórios do PR e o código evoluíram em ritmos diferentes: distinguir cada evidência e verificar o head real.

MeshVertex contém posição Vector3, UV Vector2 e cor RGBA; é útil como formato conveniente, insuficiente como único layout para um framework gráfico geral. StaticModel deve coexistir, quando justificado, com acesso granular à geometria; o importador atual possui limitações expressas de modelos estáticos (sem skin, morph e animação, entre outras). Normais importadas não equivalem automaticamente a pipeline de iluminação programável.

Investigar generalização de layout de vértices, atributos arbitrários, vertex/fragment/compute shaders, buffers, bindings, instancing, depth/stencil, render targets, múltiplas passagens, formatos de textura e pipelines. Não confundir esses objetivos com entrega já comprovada nem ampliar desordenadamente a missão atual. A nomenclatura Mesh3D merece avaliação de ergonomia/compatibilidade: uma malha pode ser usada em 2D; não renomear por estética.

A abstração espacial não deve depender de scene graph, GameObject, entidade, prefab ou Engine. A escolha de renderer por manifesto é uma questão de capacidade e portabilidade, não de identidade do produto. Verificar fallback/diagnóstico, desempenho real, compatibilidade dos shaders existentes e regressões 2D.

## 7. Lunet IDE: escopo do produto existente

**Definição:** ambiente integrado de desenvolvimento especializado em C# e no Lunet Framework, Android-first, offline-first, com autoria auxiliar, documentação, educação, execução e assistência opcional.

| Domínio | Responsabilidade |
|---|---|
| Workspace | Projetos e arquivos normais; criar/importar/exportar/configurar |
| Código | Editor, IntelliSense, navegação, refatoração, diagnósticos |
| Execução | Preview, compilação, empacotamento, distribuição e testes |
| Depuração | Variáveis, pilha, breakpoints quando disponíveis, controle de execução |
| Observabilidade | Inspector runtime, logs, profiler e diagnóstico |
| Autoria | Studios opcionais e recursos reutilizáveis |
| Aprendizado | Documentação offline, exemplos, cursos e exercícios |
| IA | Assistência opcional, permissões e edição autorizada |
| Extensibilidade | Packages para jogos, plugins para o ambiente |
| Continuidade | Git, recuperação, salvamento, propriedade dos dados |

A tabela descreve escopo e direção, não certificação de que todos os recursos estejam completos.

O Inspector existente, baseado em reflexão, inspeciona o programa em execução. Preservá-lo. Ele não se confunde com o Inspector de composição persistente de um Engine. O Preview executa o programa real; não precisa converter-se em editor de mundo para ser poderoso.

## 8. Studios auxiliares e agnósticos

| Studio | Domínio de autoria |
|---|---|
| Sprite | Imagens, sprites, paletas e animação 2D |
| Map/Tile | Mapas, tiles, camadas e dados espaciais |
| Geometry | Malhas, modelos, materiais, UV, hierarquias de recursos e transformações |
| Music/Audio | Composição, síntese e recursos sonoros |
| Data | Esquemas, tabelas, registros, CSV/JSON e integração C# |
| Shader | Autoria, experimentação, diagnóstico e preview de shaders (direção) |
| Animation/UI/Physics/Particle | Ferramentas especializadas conforme escopo e estado já registrado |

GeometryDocument representa um recurso editável; GLB é derivado consumível. Seleção, órbita, faces, extrusão, soldagem, hierarquia geométrica e materiais pertencem legitimamente ao Studio. Um modelo de cidade inteira continua podendo ser um recurso.

Agnosticismo: recursos não devem exigir GameObject, SceneManager, composição de mundo ou estrutura específica do consumidor. Devem ter contrato inspecionável, representação fonte documentada, exportação/reutilização razoável e round-trip quando viável. Preservar código arbitrário que uma ferramenta não consegue interpretar. Assets binários são legítimos; cache não é autoridade. A IDE não deve esconder lógica de jogo em metadados privados.

Não remover o Map Studio por permitir mapas grandes, nem Geometry por possuir viewport 3D, nem UI Studio por editar hierarquias visuais. O critério é ownership da composição de execução, não aparência, quantidade de objetos ou dimensão.

## 9. Lunet Engine: domínio exclusivamente conceitual

O futuro produto terá um modelo próprio de autoria de mundo, podendo combinar código e composição visual. Escopos conceituais, não backlog operacional:

- Editor de cenas e viewport do mundo 2D/3D.
- Hierarquia de objetos, transformações, relações e identidade persistente.
- Inspector de composição, propriedades serializadas, edição e gizmos.
- Modelo de objetos/comportamentos e composição funcional.
- Prefabs, reutilização, instanciação e serialização de cenas.
- Play mode e transição entre autoria e simulação.
- Carregamento/descarregamento de mundos e transições.
- Undo/redo transacional de alterações de mundo.
- C# para scripts, lógica e extensão.

Não escolher agora ECS, árvore de nós, componentes tradicionais, formato de projeto, serialização, ciclo de vida ou arquitetura híbrida. Essas decisões exigem estudo próprio quando houver autorização.

O Engine poderá usar Framework, Runtime, Compiler, Editor, módulos de autoria, build, Git, IA e design system, se os contratos e a governança permitirem. Não depender do aplicativo IDE instalado; não duplicar infraestrutura sem razão; não criar shared genérico; não extrair módulos apenas para um consumidor fictício.

Se o MANIFEST exigir mediação por componente/capability para reutilização entre Products, essa definição futura deverá ser registrada quando existir consumidor real. Não criar exceção hoje.

## 10. Grafo de direção de dependência

```text
Lunet IDE (existente)       Lunet Engine (conceito, não implementado)
         |                              :
         |          módulos comuns      :  (futuros consumos autorizados)
         v                              :
 Compiler / Editor / Studio / Host      :
         |                              :
         +--------------+---------------:
                        v
              Framework + Runtime
                        |
                        v
               infraestrutura nativa
```

O desenho é conceitual; não significa que Framework referencia Runtime. No código atual, Runtime → Framework. A direção fundamental é que nenhuma camada de jogo depende do IDE, Studio, IA ou Engine. Compartilhar recursos não implica compartilhar modelos de composição, formatos de projeto, lifecycle de produto ou versão.

## 11. Matriz de responsabilidade

| Capacidade | Framework/infraestrutura | IDE | Engine futuro |
|---|---|---|---|
| GPU, matemática, áudio, física, entrada | Oferece APIs/execução | Consome | Consome |
| Abstrações convenientes opcionais | Oferece | Consome livremente | Pode consumir |
| Editor, compilação, build | Serviços reutilizáveis | Integra | Poderá integrar |
| Studios e preview de recursos | Contratos | Integra | Poderá integrar |
| Inspector de runtime | Contratos auxiliares | Depuração | Poderá reutilizar |
| Cena persistente do mundo | Sem obrigatoriedade | Usuário pode programar | Autoridade própria |
| Hierarquia do mundo | Primitivas | Usuário pode programar | Composição nativa |
| Inspector de composição | Primitivas | Usuário pode criar ferramentas | Composição nativa |
| Prefab de mundo | Primitivas | Usuário pode implementar | Modelo próprio |
| Viewport de autoria do mundo | Primitivas | Sem imposição | Modelo próprio |

A matriz distribui responsabilidades de produto, não proíbe extensões opcionais. O programador do IDE pode implementar uma engine completa.

## 12. Projetos, nomenclatura e interoperabilidade

Manter o projeto existente (lunet.json, Game.cs, Code, Content, Tests, Plugins, .lunet conforme aplicável). Nenhuma migração automática para cenas. Formato do Engine permanece indefinido.

Recursos comuns (PNG, WAV, GLB, JSON, CSV etc.) e bibliotecas públicas podem ser reutilizados conforme contratos. Não prometer importação integral de um produto no outro; transferência de recursos não equivale a conversão de lógica ou cenas.

Nome público: **Lunet IDE**. Marca: Lunet. Framework e Runtime mantêm nomes. Preservar package ID Android, assinatura, IDs de produto/projeto, namespaces, caminhos e histórico salvo necessidade real, decisão explícita e compatibilidade verificada. O nome comercial pode mudar sem alterar identidade estável. A nomenclatura técnica histórica Lunet2D pode permanecer onde mudar representaria risco ou alteração de governança não autorizada.

## 13. Riscos e mitigação

| Risco | Mitigação |
|---|---|
| Engine contaminar Framework | Contratos públicos independentes; cenas opcionais; teste de boundaries |
| Backend poderoso com API fechada | Níveis fundamental e conveniente; generalização com casos de uso |
| Engine prematuro | Nenhuma implementação antecipada |
| Duplicação | Reutilização incremental quando houver consumidores reais |
| Abstração especulativa | Benefício demonstrável e governança NN-004/020/022 |
| Purismo code-first | Manter Studios e conveniências; opção de ignorar/substituir |
| Regressão de projetos/instalações | Compatibilidade, testes, preservação de IDs e arquivos |
| Alegação de suporte espacial sem prova | Distinguir código, testes, emulador, dispositivo e release |
| Divergência de documentos | Uma autoridade por conceito, SPEC e ADR reconciliados |
| Trabalho concorrente perdido | Cherry-pick de commit documental, sem reset/force-push |

## 14. Diretrizes constitucionais propostas para reconciliação

- L01 — Framework independente dos produtos de autoria.
- L02 — IDE fundamentalmente code-first.
- L03 — Arquitetura da aplicação pertence ao programador.
- L04 — Conveniência não implica arquitetura obrigatória.
- L05 — Simplicidade não limita arbitrariamente capacidades.
- L06 — Studios opcionais e agnósticos.
- L07 — Representações de recursos inspecionáveis/documentadas.
- L08 — Execução independente das ferramentas de autoria.
- L09 — Propriedade e controle dos projetos pelo usuário.
- L10 — Android como plataforma de primeira classe; offline-first.
- L11 — IA opcional.
- L12 — Dimensão espacial não determina natureza do produto.
- L13 — Framework jamais depende do futuro Engine.
- L14 — Sem implementação antecipada exclusiva para o Engine.
- L15 — Engine permanece conceitual até autorização explícita.
- L16 — Identidade comercial não justifica quebra de compatibilidade.

Estas diretrizes devem ser reconciliadas com os documentos canônicos, não convertidas em regras concorrentes ao MANIFEST.

## 15. Critérios verificáveis e encaminhamento ao agente

Nenhum item abaixo é declarado validado por esta investigação. Aproveitar testes existentes, sem inventar novas fases/gates ou ampliar a missão autorizada. Aplicar os critérios pertinentes ao escopo atual e registrar o restante como direção de evolução, sem antecipar desenvolvimento do Engine.

- [ ] Verificar a main e o head do PR ativo, preservar todos os commits e ler este documento.
- [ ] Incorporar o commit documental ao PR de desenvolvimento, sem perder alterações concorrentes.
- [ ] Reconciliar a identidade pública Lunet IDE e a distinção conceitual do Engine na SPEC/ADR e demais fontes aplicáveis, respeitando decisões vigentes.
- [ ] Preservar a missão espacial atual, os Studios, Inspector de depuração, Scene2D e APIs compatíveis.
- [ ] Confirmar independência de Framework/Runtime/Compiler em relação à IDE, Studios e IA; mapear dependências reais.
- [ ] Confirmar jogo 2D sem Scene2D/entidades/componentes.
- [ ] Confirmar desenho espacial sem cena persistente obrigatória no recorte suportado.
- [ ] Confirmar consumo de recurso do Studio por código e compilação sem Studio.
- [ ] Confirmar APK standalone e preservação dos projetos/identidade estável quando aplicável.
- [ ] Documentar limitações de GPU, backend, shaders, modelos e dispositivos.
- [ ] Registrar direção de renderizadores customizados e APIs gerais sem declarar suporte não verificado.
- [ ] Verificar Android, regressões e checks aplicáveis à missão em curso, sem confundir CI/emulador com aparelho físico.
- [ ] Verificar que não foi criado nenhum produto, módulo, pacote ou dependência do Engine.
- [ ] Registrar handoff e confirmação de leitura na conversa do PR; integração pelo fluxo governado quando o estado combinado estiver verde.

O agente deve continuar a missão já atribuída. O relatório não autoriza reescrita estrutural, alteração global de governança, troca de estágio de versão ou criação de novo produto. Não criar PR paralelo de implementação nem integrar o PR de APK experimental marcado NÃO INTEGRAR.

## 16. Referências

### Internas (snapshot imutável)

- [SPEC](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/docs/SPEC.md)
- [ADR 0007](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/docs/adr/0007-framework-ide-studio-code-first.md)
- [ArchitectureTests](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/tests/Lunet.Tests/ArchitectureTests.cs)
- [Scene2D](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/src/Lunet.Framework/Scenes/Scene2D.cs)
- [Framework.csproj](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/src/Lunet.Framework/Lunet.Framework.csproj)
- [Runtime.csproj](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/src/Lunet.Runtime/Lunet.Runtime.csproj)
- [GeometryDocument](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/src/Lunet.Studio/Geometry/GeometryDocument.cs)
- [StaticModel](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/src/Lunet.Framework/Content/StaticModel.cs)
- [WgpuGraphicsBackend](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/src/Lunet.Runtime/Graphics/WgpuGraphicsBackend.cs)
- [Manual de malhas](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/docs/manual/desenhar-malhas.md)
- [Auditoria Studio](https://github.com/AbnerCruz/Ecosystem/blob/7962db401317870ff032d197be952b94f2201b7c/apps/lunet2d/docs/audits/studio-mobile-first-2026-11-29.md)
- [PR #1071](https://github.com/AbnerCruz/Ecosystem/pull/1071), [PR #1074](https://github.com/AbnerCruz/Ecosystem/pull/1074)
- MANIFEST.md, AGENTS.md raiz e local, protocolo de estudo, ADD-0034/0035 e ADR 0013: ler as versões vigentes antes da implementação.

### Externas — comparação de paradigmas e contratos

| Fonte | Questão de comparação |
|---|---|
| [MonoGame](https://docs.monogame.net/articles/) e [código](https://github.com/MonoGame/MonoGame) | Framework programável, game loop e ferramentas |
| [raylib](https://github.com/raysan5/raylib) | Ergonomia gráfica 2D/3D sem cenas obrigatórias |
| [FNA](https://github.com/FNA-XNA/FNA) | Reimplementação de API gráfica e separação de plataforma |
| [Nez](https://github.com/prime31/Nez) | Cenas/componentes opcionais sobre frameworks |
| [libGDX](https://github.com/libgdx/libgdx) | Conveniência e subsistemas opcionais |
| [Godot SceneTree](https://docs.godotengine.org/en/stable/classes/class_scenetree.html) | Composição por árvore e ciclo de vida |
| [Unity manual](https://docs.unity3d.com/Manual/UsingTheInspector.html) | Inspector de composição e objetos |
| [Stride](https://github.com/stride3d/stride) | Modularidade C#, runtime e ferramentas |
| [Blender glTF](https://docs.blender.org/manual/en/latest/addons/scene_gltf2.html) | Autoria de recursos sem impor runtime |
| [glTF](https://registry.khronos.org/glTF/) | Interoperabilidade de modelos e hierarquias |
| [WebGPU](https://www.w3.org/TR/webgpu/) e [WGSL](https://www.w3.org/TR/WGSL/) | Pipelines, buffers e shaders programáveis |
| [wgpu-native](https://github.com/gfx-rs/wgpu-native) | Implementação nativa e limites de backend |
| [Comunidade MonoGame](https://community.monogame.net/) | Experiência e trade-offs de liberdade arquitetural |
| [Discussões raylib](https://github.com/raysan5/raylib/discussions) | Ergonomia e necessidades dos consumidores |

As referências externas são insumos de estudo; conclusões específicas de comunidade devem apontar discussões e evidências verificáveis, não generalizações estatísticas.

## 17. Parecer final

Não cancelar a fundação espacial, não remover Studios/Inspector/cenas opcionais, não reescrever o IDE e não começar o Engine. Consolidar a identidade Lunet IDE e aperfeiçoar o Framework para os consumidores reais existentes. A futura capacidade de construir uma engine sobre o Framework é um teste de extensibilidade, não uma obrigação de desenvolver essa engine agora.

**Lunet IDE fornece instrumentos para construir uma aplicação. Lunet Engine poderá oferecer uma maneira estruturada de compô-la. Lunet Framework deve sustentar ambos sem pertencer exclusivamente a nenhum deles.**
