# P11 · identidade em loopback

A partir desta pasta, com Java 21, SDK .NET 10, Python 3, OpenSSL, curl e a porta 17610 livre, execute

```sh
bash run.sh /caminho/keycloak-26.8.0.tar.gz
```

Use a distribuição oficial. O launcher confere o SHA-256 de L14, cria um realm em memória e encerra a instância ao sair. Não use contas ou segredos reais. Os arquivos L05 e o launcher e ensaio L14 vieram do laboratório #1104 em `4ae2ce6d68fb78addd264dbbc071232c0c741f94`. O callback L14 passou a 17613 para separar o cliente confidencial dos dois públicos. A vida útil do access token é de 15 segundos.

- Uma ferramenta Python usa cookies e lê os redirecionamentos do Keycloak. Executa Authorization Code com PKCE S256 para hub-lab e numa-lab. Verifica assinatura, emissor, audiência, expiração, state, nonce e sujeito. Não executa os aplicativos Hub ou Numa.
- Dois consumidores .NET no mesmo processo recebem tokens pelo stdin. O perfil padrão de P10 exige at+jwt ou application/at+jwt e client_id. O realm retorna JWT e azp. A prova exige a recusa pelo padrão e usa somente no teste um perfil que exige também typ Bearer no payload assinado e azp do cliente esperado. Verifica audiência cruzada, ID token, concessão de leitura e remoção em memória, revogação local por jti e expiração sem tolerância de relógio.
- L14 usa outra sessão e introspecção real para distinguir a invalidação online após logout ou revogação do refresh da validade residual offline. Não há propagação automática de revogação para P10. O teste não cobre autorização persistente, escolha de provedor ou implantação.
