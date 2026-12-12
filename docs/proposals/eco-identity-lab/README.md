# eco-identity-lab — laboratório de identidade/contas/dispositivos (missão #1107)

Escopo: **laboratório isolado**, só estudo e prova (protocolo E2/E3/E7). Não toca `platform/**`, `apps/**`, `ecosystem.json` nem `decisions.json`; não responde DEC-0074; sem serviço pago, sem Qnax, sem credencial real, sem deploy. O estudo e a recomendação estão em [`STUDY.md`](STUDY.md).

## Como rodar

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd docs/proposals/eco-identity-lab
dotnet run -c Release      # imprime PASS/FAIL por caso; exit code 1 se algum falhar
```

Zero pacotes NuGet (só BCL do .NET 10: `ECDsa`, `HttpListener`, `System.Text.Json`). Roda offline.

## O que o lab é

| Arquivo | Papel |
|---|---|
| `Jwt.cs` | JWS ES256 (P-256) mínimo, JWKS (só parte pública), base64url. |
| `Idp.cs` | Servidor de autorização em memória: code + PKCE S256 obrigatório, redirect loopback (RFC 8252 §7.3, literal `127.0.0.1`/`[::1]`, caminho fixo), refresh rotativo com detecção de reuso, sessões por dispositivo (listar/revogar), feed de revogação, JWKS com rotação. |
| `Validator.cs` | `JwtPrincipalResolver : IPrincipalResolver` (mesma forma de `platform/eco-sync`, copiada, não referenciada). Verificação offline com JWKS em cache; `alg`/`typ` fixados pelo verificador; `iss`, `aud == eco-sync` exato, `exp`/`nbf` com skew de 30 s; falha fechada (qualquer erro → `null`). |
| `Program.cs` | 53 verificações. O cliente é real em loopback: abre `HttpListener` em porta efêmera de `127.0.0.1`, recebe `code`+`state` e troca com o verificador PKCE. |

O claim `spaces` (`{"s1":"rw","s2":"r"}`) prova o transporte de grants até o `Principal`. Pelo contrato Eco ("SSO ≠ autorização", `docs/eco/17-Contratos.md`) ele é uma **dica de cache**; a autoridade dos grants segue sendo o domínio dono (ADR-0053). Ver limites.

## Resultado (execução de 2026-12-10)

`53 passed, 0 failed`. Cobertura:

- Fluxo feliz: login PKCE em loopback → token aceito, `aud=eco-sync`, grants `s1=rw, s2=r`, vida ≤ 5 min.
- Código/PKCE: verificador errado; redirect https/remoto, `localhost` por nome, outro caminho; método `plain`; sem `code_challenge`; código reutilizado; código expirado — todos rejeitados.
- Refresh: rotação; reapresentar token já rotacionado é rejeitado **e derruba a sessão inteira** (inclusive o token legítimo mais novo e, após o feed, o access token); token desconhecido.
- Dispositivos: duas sessões listadas por nome; outro usuário não revoga; revogar `phone` → access token do `phone` aceito só dentro da janela do feed (≤ 30 s) e rejeitado depois; `desktop` intacto; refresh do revogado falha. Sem feed algum, o limite duro é o `exp` (5 min + skew).
- Rotação de chave: token da chave 2 aceito com um único refetch do JWKS por `kid` desconhecido; sobreposição das duas chaves; após aposentar a chave 1 do JWKS, tokens dela são rejeitados; JWKS sem `d`.
- Negativos: audience errada, array de audiences com extra, audience ausente, issuer errado, expirado, `nbf` futuro, sem `exp`/`sid`, grant desconhecido, `alg=none` (com e sem assinatura), confusão HS256 com a chave pública como segredo, outro `alg` assimétrico, `typ` errado, claims adulterados com assinatura original (escalada `r`→`rw`, troca de `sub`), assinatura truncada, `kid` desconhecido, chave do atacante com `kid` nosso e com `kid` próprio, lixo/oversize.

## Limites (honestos)

- Tempo é relógio falso injetado; nenhuma medição de desempenho nem de rede real.
- IdP em memória, sem persistência, sem concorrência além de um `lock`, sem limitação de taxa, sem TLS, sem autenticação real do usuário (o "usuário" é parâmetro). Login humano (senha/passkey/e-mail) **não** está provado aqui.
- Não cobre: device authorization grant (RFC 8628, relevante para TV/consoles/CLI), DPoP/mTLS (RFC 9449, ligar token ao dispositivo), introspecção/revogação RFC 7009 sobre HTTP, discovery `.well-known`, `jti` anti-replay do access token, armazenamento do refresh no cofre do SO (DEVICE), recuperação de conta, passkeys/WebAuthn.
- Revogação tem janela limitada, não instantânea; offline o resolvedor não vê o feed. Isso é uma propriedade do desenho (JWT curto), não um defeito do lab.
- O resolvedor do lab guarda o cache do feed por instância; o `IPrincipalResolver` real de `eco-sync` hoje documenta "sem cache, revogação imediata". Trocar para JWT muda esse contrato para "revogação limitada por TTL/feed" — ponto para ADR.
- Não é teste no aparelho (NN-017) nem é criptografia auditada; ES256 vem da BCL, mas o conjunto não foi revisado por terceiros. Não usar em produção.
- Lab não afirma que a escolha de IdP está feita: ver `STUDY.md` e DEC-0074 (pendente do proprietário).
