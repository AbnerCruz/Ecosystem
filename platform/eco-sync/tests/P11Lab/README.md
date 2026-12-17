# P11 · identidade em loopback

A partir desta pasta, com Java 21, SDK .NET 10, Python 3, OpenSSL, curl e a porta 17610 livre, execute

```sh
bash run.sh /caminho/keycloak-26.8.0.tar.gz
```

Use a distribuição oficial. O launcher confere o SHA-256 de L14, cria um realm em memória e encerra a instância ao sair. Não use contas ou segredos reais. Os arquivos L05 e o launcher e ensaio L14 vieram do laboratório #1104 em `4ae2ce6d68fb78addd264dbbc071232c0c741f94`. O callback L14 passou a 17613 para separar o cliente confidencial dos dois públicos. A vida útil do access token é de 15 segundos.

- Uma ferramenta Python usa cookies e lê os redirecionamentos do Keycloak. Executa Authorization Code com PKCE S256 para hub-lab e numa-lab. Verifica assinatura, emissor, audiência, expiração, state, nonce e sujeito. Não executa os aplicativos Hub ou Numa.
- Dois consumidores .NET no mesmo processo recebem tokens pelo stdin. O perfil padrão de P10 exige at+jwt ou application/at+jwt e client_id. O realm retorna JWT e azp. A prova exige a recusa pelo padrão e usa somente no teste um perfil que exige também typ Bearer no payload assinado e azp do cliente esperado. Verifica audiência cruzada, ID token, concessão de leitura e remoção em memória, revogação local por jti e expiração sem tolerância de relógio.
- L14 usa outra sessão e introspecção real para distinguir a invalidação online após logout ou revogação do refresh da validade residual offline. Não há propagação automática de revogação para P10. O teste não cobre autorização persistente, escolha de provedor ou implantação.

## P12 · autorização e sincronização local

Para incluir o terceiro cliente público sintético, use `P12_SYNC_LAB=1 bash run.sh /caminho/keycloak-26.8.0.tar.gz`. A opção precisa estar ativa tanto na geração do realm quanto na execução de probe.py. A prova usa Kestrel em porta aleatória de loopback e arquivos descartáveis distintos de autorização e histórico. O serviço recebe o resolvedor OIDC estrito com audiência exclusiva `eco-sync`. O token de identidade e os access tokens destinados às APIs Hub e Numa recebem 401. A mesma conta passa de nenhum acesso (404) a leitura (403 no push) e escrita. O teste verifica o autor no recibo, o delta no pull, a remoção e a reposição do grant e a recusa do mesmo bearer após revogar seu jti no SQLite.

Em `platform/eco-sync`, rode `dotnet test --project tests/Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj`. A classe SqliteAuthorizationTests usa duas contas com chaves de teste. Verifica isolamento entre contas e espaços, reabertura, recusa de apropriação de histórico e erro 503 sem escrita se a autorização ficar indisponível. Apenas a inicialização do operador cria o banco. Para servir, use `SqliteAuthorization.OpenExisting` com um único emissor por arquivo.

A revogação aqui é uma decisão persistida no serviço e consultada na próxima operação. Logout e revogação de refresh no provedor dependem da observação online descrita em P11. A validação offline isolada ainda admite o token até expirar. Nenhum dado baixado é apagado. O executável de desenvolvimento permanece separado. Esta prova não ativa rota operacional, aplicativos finais ou propagação automática do IdP.
