# Diagnóstico do cofre Android (Debug opt-in)
Use somente o pacote separado do laboratório. Esta prova é **synthetic-only**: o domínio .invalid vincula o armazenamento ao emissor e ao cliente, mas nenhuma conexão é aberta. O login do realm loopback continua em memória.
1. Instale o APK de laboratório e toque “1. Preparar sessão sintética”. Deve confirmar gravação e isolamento do outro client_id.
2. Force-stop o pacote de laboratório e abra novamente: “2. Reabrir e renovar” tem de recuperar a sessão antiga e gravar o novo refresh sintético.
3. “3. Encerrar sem rede”: deve confirmar limpeza local e exibir revogação remota não confirmada.
4. Force-stop e abra novamente: “4. Conferir sessão ausente” deve confirmar que não voltou a sessão.
Registre SHA do código/APK, API, ABI e PID antes/depois, junto com resultados. Não usar dados reais. Não equivale a login Keycloak, revogação real, hardware backing garantido, prova de exclusão do Android Backup ou configuração do piloto. Repetir com corrupção controlada do envelope sintético e chave ausente em ambiente descartável antes de ativar a conta pessoal.
