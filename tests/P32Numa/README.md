# P32 · Mensagens no MainView do Numa

O projeto compila o cliente real com `NumaMessagesLab=true` e fornece uma conversa e transporte autenticado para uma única sessão em loopback. A entrada fica em **Explorer → Mais opções → Mensagens**. A versão normal não compila o painel. O cliente não recebe o token nem transmite arquivos ou contexto do cofre.

Para abrir a janela interativa, o host de laboratório deve iniciar `dotnet P32Numa.dll --window` com o objeto JSON da sessão sintética autorizada em stdin e fechar o fluxo de entrada. Campos: `url` (raiz HTTP de 127.0.0.1 com porta), `token` e `conversation`. Nunca passar segredos pela linha de comando. Cada processo atende somente essa conta e conversa. Use diretórios HOME e XDG_DATA_HOME descartáveis. O laboratório não busca sessões de outros aplicativos. A janela permite consultar o histórico, atualizar e enviar. Uma tentativa sem confirmação conserva texto e chave no processo até a confirmação. Fechar o processo encerra essa proteção.

## Prova reproduzível

Linux, SDK .NET 10, servidor de laboratório local compilado a partir das fontes de Institution de febd0514. Defina SERVER com o caminho absoluto do executável. A fixture Python de b4f64976 é usada sem importar código de outro produto no cliente. Se necessário, recupere a branch codex/s1-p32-numa-composition-1217 para disponibilizar o objeto Git.

```sh
out=$(mktemp -d)
dotnet build tests/P32Numa -c Release --artifacts-path "$out" -p:RestoreLockedMode=true
git show b4f649768705d720ee73b99748e4b1878ba617df:apps/institution/tests/p30-http.py > "$out/peer.py"
mkdir "$out/state"
XDG_DATA_HOME="$out/state" HOME="$out" python3 -O "$out/peer.py" --numa-pane "$out/bin/P32Numa/release/P32Numa.dll" "$SERVER"
```

Sem `--window`, o host usa Avalonia headless em 360 × 640, carrega a tela com notas vazias e abre o Explorer. A prova usa eventos de ponteiro nos botões reais e entrada de texto. O primeiro recibo recebido via HTTP é suprimido no transporte de teste. O segundo envio deve usar a mesma chave após fechar e reabrir o painel. O par Python confirma autoria, corpo, sequência e ausência de duplicata. Aberturas com 403 e 401 precisam ficar vazias e bloquear o envio. O botão Atualizar consulta o cursor atual. Recibo de gravação não confirma entrega ao destinatário.

Faltam a descoberta e a sessão Eco do host nativo, o pedido de trabalho autorizado e a prova em duas superfícies instaladas. O teste usa contas sintéticas de laboratório e nenhuma chamada a modelo.
