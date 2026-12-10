# eco-vertical-slice-lab — fatia vertical roteirizada, só loopback (missão #1107)

Escopo: **laboratório de composição**. Junta peças que já existem e prova que elas fecham juntas a cadeia

`identidade -> autenticação -> autorização -> trabalho durável -> documento editável -> recibo -> revogação`

Não altera `apps/`, `platform/`, workflows, governança, `ecosystem.json` nem `decisions.json`; não responde DEC-0074 nem DEC-0075 (ver [`LIMITES-E-CUSTO.md`](LIMITES-E-CUSTO.md)). Sem modelo real, sem gasto, sem rede além de `127.0.0.1`, só defesa. Não toca Urbe/Numa (NN-002): o "documento editável" é o registro `numa.note` como o contrato de fio e o perfil de escrita o definem.

## Aviso sobre o que isto prova (evidência parcial)

**O modelo é roteirizado** (`ScriptedModel`, o mesmo dos testes da Mai). Ele prova o encanamento e os contratos (fila durável, ferramenta, permissão, ledger, sincronização, tokens). **Não** prova comportamento, qualidade, latência, custo, segurança contra injeção de prompt nem fidelidade de nenhum modelo real; os números de tokens e custo do ledger são os do roteiro. **Não** é teste no aparelho (NN-017) e CI verde aqui não equivale a validação humana. Não é criptografia nem identidade auditadas.

## Como rodar

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd docs/proposals/eco-vertical-slice-lab
dotnet test        # 9 testes, ~2 s, tudo em 127.0.0.1
```

## Peças reaproveitadas (nenhuma foi copiada nem modificada)

| Etapa | Peça | Como entra |
|---|---|---|
| Identidade e autenticação | `docs/proposals/eco-identity-lab` (`Jwt.cs`, `Idp.cs`, `Validator.cs`) | `Compile Include` por link. Login code + PKCE S256 em listener loopback, JWT ES256 de 5 min, sessão por dispositivo, feed de revogação. |
| Autorização no servidor | `platform/eco-sync` (`EcoSyncServer`, SQLite WAL, Kestrel real) | referência de projeto; `Support/JwtSyncResolver.cs` só mapeia o resolvedor do lab para `IPrincipalResolver` (sem cache nem grants extras; falha fechada). |
| Trabalho durável | `apps/institution` (`Institution.Core`, a Mai): fila com lease/fencing, ferramenta `numa.notes.write`, grants, ledger de artefatos e custo | referência de projeto, com o `Harness.cs` dos testes dela (modelo roteirizado). |
| Documento editável | perfil `platform/eco-sync/profiles/numa-note.write-profile.v1.json` | carregado como dado pela Mai; a pessoa edita com a mesma revisão do perfil. |

Cola própria do lab (não é código de produto): `Support/Slice.cs` (mundo completo com relógio manual único), `Support/LabHost.cs`, `Support/NativeLogin.cs`, `Support/LoopbackGuard.cs` (handler que **recusa** host que não seja loopback e registra cada requisição), e o "ajudante de credencial" `Slice.RenewMaiToken()` que renova o token da Mai pelo refresh e grava no segredo dela.

## Cenários (`VerticalSliceTests.cs`)

1. **FullSlice**: login PKCE em duas sessões de dispositivo; job durável (`queued` antes de qualquer trabalho); duas notas escritas pela Mai com credencial do principal `mai-casa`; recibo da Mai (estado, artefatos, `seq`, revisão, ledger) **concorda** com o servidor (mesma `seq`, mesma revisão, autoria `mai-casa` carimbada pelo servidor a partir do token, revisão igual à regra do leitor do Numa).
2. **PersonEdits**: a pessoa edita a nota pelo token do celular (aceito, autoria `ana`); um segundo job da Mai no mesmo caminho é recusado (`keyCollision`), o job termina `failed` (honesto) e o texto da pessoa permanece.
3. **Authorization**: concessão só-leitura não escreve (403); espaço alheio e inexistente respondem igual (404); o token da Mai só vê o espaço dela; caminho fora da pasta designada e áreas reservadas recusados antes de enfileirar; agente sem grant recusado.
4. **TokenDefenses**: sem token, token lixo, audiência errada, claims adulterados com assinatura original e token vencido sem renovação: todos 401 pelo servidor real.
5. **Revogação da credencial da Mai**: ver abaixo.
6. **Revogação de dispositivo da pessoa**: o celular "perdido" é revogado; sua escrita é 401 após a janela e **não chega**; o notebook segue escrevendo; só o dono revoga; refresh do revogado falha.
7. **Revogação do vínculo (link)**: imediata dentro da Mai (job já enfileirado não escreve; novo submit recusado), em contraste com a janela do token.
8. **Durabilidade**: reinício do servidor de sincronização (mesmo arquivo e porta) e da Mai (mesmo diretório) preserva notas, `seq` e estado `done`; reenvio com a mesma chave devolve o mesmo job (`duplicate`) sem segunda escrita.
9. **Loopback e roteiro**: todas as requisições HTTP da Mai foram a `127.0.0.1`; o guard recusa `https://example.com`; o adaptador de modelo foi o roteirizado.

## Revogação: janela declarada e provada

Relógio manual único (identidade, validação e Mai), sem `sleep`.

- Limite superior duro: **`exp` do access token (5 min) + folga de 30 s**, mesmo sem feed (provado por token não renovado -> 401).
- Janela operacional: **`FeedMaxAge` = 30 s**. Qualquer escrita em `revogação + 30 s (+1 s de margem)` é rejeitada, porque o feed foi buscado no máximo na revogação (provado: Mai e celular revogados -> 401, nada gravado, job não `done`, artefato `numa_access_denied`).
- **Dentro da janela a revogação não é instantânea**, e o teste afirma isso: a 2 s da revogação a credencial antiga da Mai ainda grava. É propriedade do desenho (JWT curto + feed), não defeito do lab; trocar `IPrincipalResolver` de "sem cache, revogação imediata" (hoje em `platform/eco-sync`) para este contrato muda a garantia e pede ADR.
- Revogar o vínculo na Mai é imediato; revogar sessão no IdP é por janela. São mecanismos diferentes e o lab os separa.

## Limites

Ver [`LIMITES-E-CUSTO.md`](LIMITES-E-CUSTO.md).
