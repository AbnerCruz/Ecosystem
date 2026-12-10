# ADR-0054 — Perfil de escrita `numa.note`: contrato formal entre o Numa (provedor) e a Mai (escritora)

## Status

Proposto. Implementação sob a missão #1107, em que o proprietário dispensou o G2 como pré-requisito; **o G2 não foi aprovado** e este ADR não o substitui. Nenhuma decisão do proprietário é exigida por ele, mas muda responsabilidade de componente (NN-011), por isso fica Proposto.

## Contexto

A Mai (Product `institution`) entrega notas a um espaço do eco-sync para que um cofre de pasta do Numa as receba como notas comuns e editáveis (Prova B, [ADR-0053](0053-eco-sync-autoridade-de-plataforma.md)). Para o Numa aceitar o que chega, o escritor precisa honrar convenções do Numa: tipo de registro `numa.note`, revisão por conteúdo (SHA-256 sobre domínio, caminho e hash do corpo), regras de caminho e a pasta reservada de configuração do cofre. A primeira implementação as escreveu em código da Mai (`EcoSyncWriter`), e `CHK-ARCH-REFS` reprovou: Product referenciando outro Product sem contrato declarado (NN-002, NN-007).

## Problema

Como a Mai escreve notas no formato do Numa sem conhecer o Numa em código, sem o servidor de sincronização aprender o que é nota, e sem que duas cópias da convenção divirjam em silêncio (NN-001, NN-006).

## Opções

1. Mai referencia o código do Numa (proibido: NN-002).
2. Manter as convenções copiadas na Mai e tentar esconder os literais (contorna o verificador; segunda autoridade).
3. Perfil de escrita formal: dado versionado publicado do lado do provedor, esquema genérico, vetores de conformidade, e testes nos dois lados.

## Decisão

Proposta: opção 3.

- Esquema genérico `platform/eco-sync/profiles/eco-sync-write-profile.v1.schema.json` (o eco-sync continua genérico e não lê perfis).
- Perfil `numa-note.write-profile.v1.json` (id `numa.note-write`, versão 1.0.0, apoiado em `eco-sync/v1`): tipo de registro, esquema de hash e de revisão, origem da chave, regras de caminho (quais o leitor também fiscaliza), áreas reservadas e escopo de concessão (principal restrito a um espaço, leitura e escrita, pasta designada obrigatória). O **Numa é o provedor**; o arquivo mora ao lado do contrato de fio por ser contrato de dado, não código.
- Vetores de conformidade em `platform/eco-sync/profiles/conformance/` (revisões, caminhos válidos, inválidos e de borda, prefixos de pasta).
- Lado do Numa (`tests/eco-sync-numa`): o código real do Numa calcula as mesmas revisões e aceita ou recusa os mesmos caminhos (onde o leitor fiscaliza a regra).
- Lado da Mai: `WriteProfile` carrega o perfil como dado e é a única fonte de tipo, revisão, caminho e áreas reservadas; o host configura o arquivo (`--eco-sync-profile` ou `INSTITUTION_ECO_SYNC_PROFILE`); cada vínculo guarda o perfil com que foi criado; regra desconhecida é recusada, nunca ignorada; sem perfil a Mai funciona e não escreve notas. Testes da Mai usam um perfil neutro e diferente para provar que nada ficou fixo em código, e rodam os mesmos vetores.
- Teste de ponta a ponta: a Mai escreve pelo servidor real (loopback) e um cofre de pasta do Numa faz pull e recebe notas editáveis.
- `ecosystem.json`: `institution` declara dependência opcional de `eco-sync` (contrato de fio e perfis); `eco-sync` lista `institution` como consumidor.

### NN-022: respostas

1. **Complexidade removida:** a convenção do Numa deixa de existir duplicada, escondida em código da Mai; deriva vira falha de teste, não de produção.
2. **Consumidores reais:** a Mai (escritora) e o Numa (provedor, que fiscaliza ao ler).
3. **Contrato:** esquema + perfil + vetores; SemVer no perfil, sobre o fio `eco-sync/v1`.
4. **Custo novo:** um arquivo versionado e seus vetores, mais um passo de configuração do host da Mai.
5. **Saldo:** positivo enquanto o perfil for só dado. Se virar lógica ou não ganhar segundo escritor, reavaliar (NN-020).

## Consequências

- A Mai não referencia o Numa em código nem em dado; `CHK-ARCH-REFS` volta a passar sem alterar o verificador.
- Mudar a convenção do Numa exige nova versão do perfil e dos vetores; o teste do Numa falha antes de a Mai divergir.
- O perfil não é evidência de validação no aparelho: o teste usa loopback e cofre de pasta reais, não o app em Android.

## Alternativas rejeitadas

- Opção 1 (viola NN-002). Opção 2 (segunda autoridade; só esconde o problema).

## Referências

NN-001, NN-002, NN-006, NN-007, NN-011, NN-022; [ADR-0052](0052-instituicao-produto-e-runtime-proprio.md); [ADR-0053](0053-eco-sync-autoridade-de-plataforma.md); `platform/eco-sync/profiles/`; `tests/eco-sync-numa`.
