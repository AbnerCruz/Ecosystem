# P32 · composição de laboratório

A partir de apps/institution, use um servidor Institution local compilado conforme o handoff HO-20261217-eco-s1-p30-http-proof. Execute em ambiente isolado, sem credenciais reais.

```sh
out=$(mktemp -d)
dotnet build ../../tests/P32Numa -c Release --artifacts-path "$out" -p:RestoreLockedMode=true
python3 -O tests/p30-http.py --numa-pane "$out/bin/P32Numa/release/P32Numa.dll" out/linux-x64/institution
```

O script inicia o servidor em loopback e cria contas sintéticas. Cada processo Avalonia headless recebe apenas sua sessão pelo stdin. A tela só recebe a operação autenticada e o identificador da conversa. Os dados do outro consumidor servem ao oráculo de teste. O painel usa a política de leitura do Numa, o compositor e a paginação da Mai. O histórico vem do servidor. Cada instância é descartada ao sair.

O teste insere texto e clica em 320 × 480, simula confirmação ausente após o HTTP bem-sucedido, repete, confere o recibo e recria o painel. Um participante externo e uma sessão revogada abrem painéis vazios com envio bloqueado. A revogação é conferida em nova abertura. Não há teste de revogação durante uma operação.

P11 e P30 ainda são dependências. A autenticação local de Institution não demonstra sessão Eco, discovery ou autorização de trabalho. Faltam integração no aplicativo, duas interfaces instaladas, entrega observada e pedido de trabalho. O cancelamento de tarefa do #1112 está em outra base.
