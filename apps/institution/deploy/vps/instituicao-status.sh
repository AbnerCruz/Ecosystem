#!/usr/bin/env bash
# Resumo de saúde da Instituição nesta VPS (sem segredos).
TSIP=$(tailscale ip -4 2>/dev/null | head -1)
echo "Tailscale:  ${TSIP:-desconectado} ($(tailscale status --self --json 2>/dev/null | jq -r '.Self.Online' 2>/dev/null))"
echo "Serviço:    $(systemctl is-active institution) (desde $(systemctl show institution -p ActiveEnterTimestamp --value))"
echo "Saúde:      $(curl -fsS --max-time 5 "http://$TSIP:8740/ready" 2>/dev/null || echo 'sem resposta')"
echo "Porta:      $(ss -ltn | awk '$4 ~ /:8740$/ {print $4}' | tr '\n' ' ')(deve ser só o IP 100.x)"
echo "Pós-boot:   $(tail -1 /var/log/institution-boot-check.log 2>/dev/null || echo 'ainda sem registro')"
echo "Equipe:     $([ -f /var/lib/institution/.equipe-criada ] && echo criada || echo "aguardando conexão do app ($(systemctl is-active institution-team))")"
echo "Versão:     $(/opt/institution/current/institution version 2>/dev/null)"
