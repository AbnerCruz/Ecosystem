# Guia do proprietário: hospedar a instituição usando só o celular

O servidor precisa de um computador Linux ligado o tempo todo. **O celular é só o controle remoto.** Ele não aguenta 24 horas por dia como servidor: o Android mata processos, há bateria e calor.

## 1. Onde hospedar (sem gastar)

| Opção | Custo | Observação |
|---|---|---|
| Oracle Cloud "Always Free" (Ampere ARM, até 4 núcleos/24 GB) | grátis | Exige cadastro com cartão para verificação. **Não ative nada pago.** Use o pacote `linux-arm64`. |
| PC velho ou Raspberry Pi 4/5 (64 bits) em casa | luz | Use `linux-x64` ou `linux-arm64`. |
| VPS paga | pago | Só se você decidir. Nada aqui contrata serviço por você. |

## 2. Instalar (pelo celular, via SSH)

No Android, instale um cliente SSH (Termux com `pkg install openssh`, ou JuiceSSH). Depois rode:

Hoje os pacotes vêm como anexos desta entrega ou como artefatos do workflow `institution-ci`. Ainda não há release pública. Copie o pacote e o `install.sh` para o servidor. Pelo Termux, por exemplo:

```bash
scp institution-linux-arm64.tar.gz install.sh usuario@SEU_SERVIDOR:
ssh usuario@SEU_SERVIDOR
sha256sum institution-linux-arm64.tar.gz   # confira com o SHA256SUMS
sudo bash install.sh institution-linux-arm64.tar.gz
```

O script mostra um **código de instalação de uso único**.

## 3. Ligar o celular ao servidor sem expor nada à internet

A API não é pública. Use **Tailscale**, que é gratuito para uso pessoal:

1. Instale o Tailscale no servidor (`curl -fsSL https://tailscale.com/install.sh | sh && sudo tailscale up`) e no celular, com a mesma conta.
2. Descubra o IP do servidor com `tailscale ip -4` (algo como `100.x.y.z`).
3. Reinstale escutando só nesse endereço: `sudo bash install.sh institution-linux-arm64.tar.gz --bind 100.x.y.z`.
4. No app, digite `http://100.x.y.z:8740`. O tráfego já vai cifrado pelo túnel do Tailscale.

Alternativa sem Tailscale: deixe o servidor em `127.0.0.1` e use um túnel SSH (`ssh -L 8740:127.0.0.1:8740 servidor`), com o app apontando para `http://127.0.0.1:8740`.

## 4. Primeiro uso no app

1. Instale o APK.
2. Informe o endereço do servidor, o código de instalação e seu nome. Você passa a ser o dono, e o token fica cifrado no aparelho.
3. Em **Sede**, crie as organizações e unidades que quiser, com os nomes que quiser.
4. Em **Recursos**:
   - Adicione um provedor de modelo. Exemplos: OpenRouter (`https://openrouter.ai/api/v1`), Groq (`https://api.groq.com/openai/v1`), ou um Ollama seu.
   - A chave fica só no servidor.
   - Crie um orçamento (ex.: `instance`, `tokens`, `200000`) **antes** de usar modelos pagos.
5. Crie agentes, dê a eles concessões em **Permissões** e converse com eles ou atribua missões.

## 5. Se perder o acesso

No servidor, rode:

```bash
sudo -u institution /opt/institution/current/institution owner-token --data /var/lib/institution
```

O comando gera um novo token de dono. Os tokens antigos podem ser revogados em Gestão → Acessos.

## 6. Pausar tudo

Use Gestão → **Pausar tudo**. Execuções em andamento são interrompidas e nenhuma nova começa. Os dados ficam intactos.
