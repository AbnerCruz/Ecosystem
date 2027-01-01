# Identidade da Mai com Conta Abi

Em 1 de janeiro de 2027, o titular escolheu a alternativa A da DEC-0089
em resposta à consulta sobre a identidade permanente do aplicativo.

> A — Aprovo essa identidade exata da Mai no Abihub

A [proposta de identidade](identity.json) conserva os valores apresentados
na consulta. O pacote é `com.abicruz.mai`, o canal é `institution-account-v`
e o repositório é `AbnerCruz/Ecosystem`. A impressão digital pública do
certificado é `0C300AB4D04CC9DB5F9BDB6AD27B3E978A93047D308DB472670EC827B26E3238`.

O vínculo calculado com os oito campos de
[InstallationPolicy](../../../apps/hub/src/Hub.Core/InstallationPolicy.cs)
é `18E1C2DF6E7BE075C60A0DC6CFD136C1EFC97EF6A07187ED04C92B82AAEEB8AA`.
Alterar um dos campos exige nova conferência. A proposta fica fora
do catálogo que o aplicativo incorpora.

## Registro pelo portal

A escolha do titular está documentada acima. O Abihub e a
[conferência da primeira publicação](../../../tools/mai-distribution/first_channel.py)
exigem a resposta autenticada pelo portal. O [registrador](../../../.github/scripts/apply-decision.cs)
só aceita a resposta inicial se a fila do portal ainda marcar a decisão
como pendente e o arquivo de resposta estiver livre. Preencher o resultado
manualmente impediria o registro autenticado.

Quando a consulta estiver na revisão principal, o titular poderá formalizar
a escolha pelo portal. O código da alternativa A conferido com o texto
e a consequência é `1138b37929cd`. O registro depende da autoria
do titular no GitHub.

A conferência independente da custódia, o perfil da Conta, a sessão de
Mensagens e a autorização sobre os bytes da primeira edição permanecem
separados. Só acrescentar a identidade ao catálogo ativo junto com a
evidência da primeira geração publicada, preservando as demais entradas.
