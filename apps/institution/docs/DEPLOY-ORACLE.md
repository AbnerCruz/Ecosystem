# Deploy de custo zero: Oracle Always Free + Tailscale + Groq (free)

Objetivo: o servidor fica ligado na nuvem, o Moto G32 é só o cliente e a API nunca fica exposta na internet.

## O que só o Abner pode fazer (mínimo a autorizar)

Nenhum agente cria contas, aceita termos, cadastra cartão ou digita chaves por você. São quatro passos, todos em telas suas:

1. **Oracle Cloud.** Criar a conta Free Tier. A Oracle pede um cartão só para verificar identidade, mas a conta continua "Always Free" enquanto você **não** clicar em "Upgrade to Pay As You Go". Não clique. Depois, crie uma instância:
   - imagem Ubuntu 24.04;
   - forma **VM.Standard.E2.1.Micro** (marcada "Always Free-eligible");
   - em "Add SSH keys", cole a sua chave pública;
   - não mude a "Security List": só a porta 22 (SSH) fica aberta, e a Instituição não precisa de porta pública.
   - Se a E2.1.Micro faltar na sua região, use a **VM.Standard.A1.Flex** com 1 OCPU e 6 GB (também Always Free). Veja a seção "ARM" abaixo.
2. **Tailscale.** Criar a conta no plano Personal (grátis) e instalar o app Tailscale no G32. Quando o script mostrar um link, abra-o e autorize a VM.
3. **Groq.** Criar a conta em console.groq.com no plano Free, **sem** cadastrar forma de pagamento, e gerar uma API key. Ela é digitada **só no app**, em Recursos → Groq (free tier) → Trocar chave. Essa janela é segura: bloqueia captura de tela, não usa sugestões do teclado e fica fora do preenchimento automático. A chave vai direto para o servidor e não volta para o aparelho.
4. **Dar a ordem** no app (veja "A prova" abaixo).

## O que o script faz na VM

```bash
# na VM, via SSH
git clone --depth 1 https://github.com/AbnerCruz/Ecosystem && cd Ecosystem/apps/institution
sudo deploy/oracle/preparar-vm.sh 0.1.1        # ou o caminho de um institution-linux-*.tar.gz
```

- Cria 1 GB de swap, porque a E2.1.Micro tem 1 GB de RAM; o servidor usa cerca de 85 MiB.
- Instala `jq`, `bubblewrap` e o Tailscale pelo repositório oficial. O login é feito por você, no navegador.
- Baixa o pacote da release e confere o `SHA256SUMS` antes de instalar.
- Instala o serviço systemd escutando **só no IP 100.x do Tailscale**. O script falha se a porta 8740 estiver aberta em todas as interfaces.
- Mostra o código de instalação (uso único) e o endereço para o app.

Depois, conecte o app: Conectar instância → `http://100.x.y.z:8740` → código de instalação → seu nome. Então crie a equipe de teste no servidor:

```bash
sudo -u institution /opt/institution/current/institution owner-token --data /var/lib/institution   # gera um token seu
INSTITUTION_TOKEN=<token> deploy/equipe-de-teste/aplicar-equipe.sh                               # roda na própria VM
```

O script é idempotente: se a equipe já existe, não faz nada. Ele cria:

- o provedor "Groq (free tier)" (`openai/gpt-oss-20b`, sem chave e sem fallback);
- um limite rígido de 180 mil tokens;
- uma execução por vez, para caber na cota por minuto;
- a organização "Empresa de Teste — Pesquisa";
- quatro agentes (Coordenação, Pesquisa A, Pesquisa B e Revisão), com o mínimo de permissões.

Nenhum agente pode escrever arquivos, executar código, mexer em concessões, segredos ou provedores, nem tocar no Lunet. A definição está em `deploy/equipe-de-teste/equipe.json`.

## A prova (instrução curta)

1. No G32: **Trabalho → + Missão**.
   - Título: "Referências de UI mobile para o Lunet".
   - Descrição: "Pesquisem três referências públicas de interface mobile e recomendem o que o Lunet deveria adotar, com fontes. Somente leitura; não alterem nada no Lunet."
   - Organização: Empresa de Teste — Pesquisa. Responsável: **Coordenação**.
   - Toque em **Criar missão**. Essa é a única ordem.
2. Feche o app (pode tirar dos recentes). O trabalho continua no servidor: a Coordenação cria três pesquisas e as distribui entre Pesquisa A e B, depois cria a Revisão e o Relatório final. As dependências acordam cada agente na sua vez.
3. Reabra o app depois de alguns minutos e vá em **Trabalho → Concluídas** (ou Abertas, se ainda estiver em andamento) → a missão. A tela mostra:
   - o status;
   - **Submissões da equipe** (quem fez o quê, e o estado de cada uma);
   - as **Fontes** de cada pesquisa;
   - as **Execuções** por agente, com cada chamada de ferramenta e o uso de tokens;
   - o artefato **relatorio-final.md** (hash verificado).

   O histórico por agente também fica em **Sede → agente**.

Para a prova contar, cada execução precisa mostrar o modelo `openai/gpt-oss-20b` com tokens reais cobrados pelo Groq, e os `web.fetch` precisam ir a URLs reais.

## Limites do Groq Free para `openai/gpt-oss-20b`

A cota do plano free é por minuto e por dia (requisições e tokens; consulte console.groq.com/settings/limits, ela muda). O servidor se adapta assim:

- **429:** o provedor entra em espera até o horário de `retry-after` e o trabalho continua depois, sem fallback pago.
- **400 `tool_use_failed`:** é tentado de novo, até 5 vezes.
- **413:** a requisição é grande demais para a cota; a execução falha com a mensagem clara, em vez de tentar para sempre.

A rodada completa usa da ordem de dezenas de milhares de tokens. Se bater o limite diário, ela termina no dia seguinte sozinha.

## ARM (A1.Flex)

O pacote `linux-arm64` é gerado pela mesma release. Ele foi compilado, e sob emulação (qemu-user) subiu, criou o banco e abriu a porta. Depois a emulação abortou, e isso é limitação conhecida do .NET em qemu-user. **Ainda não foi executado em ARM real.** Na A1, rode o mesmo `preparar-vm.sh`: ele escolhe o pacote pela arquitetura. Depois, confira `curl http://100.x.y.z:8740/ready` e a tela Gestão → Servidor, que mostra `arch: Arm64`.

## Desfazer

- `sudo deploy/linux/rollback.sh` volta à versão anterior.
- Parar e apagar a VM no console da Oracle não gera custo.
- Revogue a chave no console do Groq quando quiser.
