# L12 · Arquivo local editável no Numa

O programa de laboratório referencia o projeto **real** `Urbe.Client` e usa `FolderVaultStorage`, que chama `VaultReader` e `VaultWriter.PlanOne`. O programa substitui só a escolha de pasta por um diretório temporário. Usa a implementação local de pasta, não a UI nem Android SAF. Os textos de autoria e origem são dados sintéticos fornecidos pelo ensaio; **não são uma afirmação de autoria autenticada da Mai** nem metadados não editáveis.

No diretório desta prova, com SDK .NET 10 e dependências do repositório:

```bash
dotnet build NumaLab.csproj -m:1 -p:UseSharedCompilation=false --disable-build-servers
fixture=$(mktemp -d)
trap 'rm -rf -- "$fixture"' EXIT
for phase in create edit verify; do
  dotnet bin/Debug/net10.0/NumaLab.dll "$phase" "$fixture" || exit $?
done
```

A instalação de dependências pode precisar de internet; os três processos de ensaio só usam arquivos locais. Cada fase abre uma nova instância .NET e reabre o vault depois do primeiro processo. O leitor calcula a revisão SHA-256 dos bytes. O teste confirma identidade de conteúdo e preservação da fonte separada, não IDs canônicos comuns entre produtos, retenção de revisões históricas ou assinatura digital de autoria/proveniência.

O guard de revisão local de `SaveExistingTextFileIfUnchangedAsync` é reaproveitável como controle de concorrência onde o domínio Numa for a autoridade. Chamar isso de novo efeito idempotente seria errado: a criação duplicada retorna erro de arquivo existente, não recibo consultável por chave; no ensaio não há ledger de capability, identidade de principal, grant/ref de origem emitidos por autoridade, nem recibo transacional entre uma nota e o estado Mai. Não tentar comprovar cross-product chamando Numa por fora em nome da Mai.

**Observado:** SDK 10.0.404, .NET 10.0.15, Linux x64, aplicativos do checkout `29098a425e98bfba040f3d6f4dc56a0979422e4f` (PR #1104 de docs/provas; código alvo sem alteração em relação à base). [Saída registrada](observed.txt). Criação duplicada recusada sem mudar bytes; gravação com hash da revisão anterior recusada depois da edição; novo processo reabriu o Markdown editado e o hash da nota fonte permaneceu igual. Sem Android SAF, UI, servidor Numa, autenticação, chamada Mai ou sincronização. Não há simulação de cliente em rede: o harness invoca armazenamento de pasta existente no código da aplicação.
