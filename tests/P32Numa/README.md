# P32 · sessão e conversas do Numa

O projeto ativa `NumaMessagesLab` no cliente compartilhado. A versão normal continua sem o perfil. Em **Explorer → Mais opções → Mensagens**, o Numa consulta as conversas da conta. Selecione uma para ler, atualizar pelo cursor e enviar texto. A lista não exige pasta, ID de conversa, host ou credencial digitados. Cada conversa tem seu próprio rascunho em memória. Uma confirmação incerta conserva a chave e o texto para repetir naquela sessão. O recibo confirma gravação.

## Execução isolada

Use Linux com SDK .NET 10, Python 3 e o executável local do serviço compilado conforme HO-20261217-eco-s1-p30-http-proof. SERVER é o caminho absoluto desse binário. O script de build extrai o projeto original Ecosystem.Identity.Client de e2e3d862 fora do checkout. Se o objeto não estiver local, obtenha a branch codex/s1-p11-hub-return-1218 pelo Git autorizado. Nenhum arquivo do Hub é compilado.

```sh
out=$(mktemp -d)
bash tests/P32Numa/build-lab.sh "$out" -p:RestoreLockedMode=true
dll="$out/bin/P32Numa/release/P32Numa.dll"
python3 -O tests/P32Numa/session.py "$dll" "$SERVER"
# Com display local, use a janela interativa em vez do controle headless
python3 -O tests/P32Numa/session.py "$dll" "$SERVER" --window
```

A fixture cria um banco e contas sintéticas em loopback. Dados de sessão passam ao processo de laboratório em memória por stdin, jamais na linha de comando. Não usar dados reais. O endpoint de renovação é simulado por HttpMessageHandler e retorna uma credencial local do servidor descartável. A leitura, seleção, escrita e conferência do outro participante usam HTTP real. A prova anterior de perda de confirmação e reenvio permanece reproduzível no checkpoint 84a70229.

## Fronteiras

- O host de confiança fornece o vínculo de origem, emissor, cliente, audiência, sujeito, instância e principal. Deve usar uma sessão dedicada, validar a credencial e o vínculo antes de liberá-la, e descartar o inbox antes de logout ou troca de conta. A sessão é renovada via AccountSession. O host de laboratório simula a verificação de emissor e audiência. Não há conversão de credenciais nem validação criptográfica do token Eco nesta prova.
- O Numa confere compatibilidade v1 por OpenAPI sem bearer e pelo catálogo autenticado, em caminhos fixos da origem fornecida. Ignora referências externas e não segue redirecionamentos. Confere instância e principal por whoami antes de usar a mesma credencial nas operações. Os nomes são apenas de apresentação. O serviço decide acesso e autoria.
- Isto descobre capacidades em origem confiável. Faltam a fonte aprovada da origem, o vínculo oficial de identidade e a aceitação do token próprio de Mensagens pelo serviço. A descoberta OIDC do emissor não resolve esse endereço. Fechar a sessão cancela operações pendentes no cliente, sem desfazer efeitos já aceitos no servidor.
- O controle headless simula dois usuários com o mesmo nome, troca de principal na renovação e incompatibilidades de perfil. Verifica seleção na MainView em 360 × 640, autoria pelo ID e fechamento da conversa no descarte da sessão. Ficam pendentes Android instalado, estado de entrega entre duas superfícies e pedido de trabalho autorizado.
