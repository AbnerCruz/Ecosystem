# Deploy na VPS (QNAX) pela Console Web

Este ambiente de agente não tem saída SSH, então o deploy não usa SSH. É um bootstrap único que o proprietário cola na Console Web do painel. Ele:

- compila o servidor a partir de **um commit fixo** do repositório público;
- usa o .NET SDK 10.0.404 oficial, conferido por **SHA-512**;
- instala o Tailscale, com o login feito no navegador do proprietário;
- deixa a API escutando **só no IP 100.x**;
- verifica a saúde a cada boot;
- cria a equipe de teste quando o app conecta.

Não altera SSH, firewall nem senhas, e nenhum segredo passa pelo chat.

## Colar na Console Web (como root)

```bash
C=<commit>; S=<sha256 do bootstrap.sh nesse commit>
curl -fsSL https://raw.githubusercontent.com/AbnerCruz/Ecosystem/$C/apps/institution/deploy/vps/bootstrap.sh -o /root/bootstrap.sh \
 && echo "$S  /root/bootstrap.sh" | sha256sum -c - && bash /root/bootstrap.sh $C
```

O commit e o checksum vigentes ficam no handoff do trabalho e na mensagem do agente. Se o checksum não conferir, nada é executado.

## Depois

- No G32, ligue o Tailscale (mesma conta), abra o app e toque em Conectar instância. Use o endereço `http://100.x.y.z:8740` e o código de instalação mostrados no fim do bootstrap.
- Em até 1 minuto a Empresa de Teste é criada. O token temporário usado para isso é revogado.
- Para ver a saúde, rode `instituicao-status` na Console Web. Depois de reiniciar a VPS pelo painel, rode de novo: a linha "Pós-boot" mostra se o servidor voltou sozinho.
- O Groq vem por último: a chave é colada no app, em Recursos → Groq (free tier) → Trocar chave (janela segura). Depois disso, dê a ordem descrita em `DEPLOY-ORACLE.md`, §A prova.
