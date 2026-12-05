# 05 — Hub: experiência de produto

Hub é aplicativo de acesso e descoberta do Eco, não backend, não monólito que incorpora os outros produtos. Objetivo: entrar uma vez, encontrar produtos, instalar/abrir, continuar trabalho, acessar conta e administrar dados/dispositivos. Não apresentar CI, PR, decisões ou logs de desenvolvimento na navegação de usuário. A eventual administração do servidor é superfície distinta e autorizada, não feed cotidiano.

### Jornadas e requisitos candidatos
HUB-01 Primeiro uso: entrar ou criar conta por navegador/fluxo nativo seguro; escolher conta/servidor se suportado; recuperar sessão; mostrar erro acionável e modo local quando aplicável.
HUB-02 Biblioteca: Numa, Lunet (abre Lunet Hub), Mai, Fantasy; mostrar instalado, não instalado, atualizável, indisponível/sem rede, versão e compatibilidade reais. Não usar estado simulado.
HUB-03 Instalar/atualizar: catálogo assinado, baixar, pausar/retomar, validar hash e identidade do pacote, pedir consentimento do SO, confirmar resultado real. Dados permanecem; falha oferece recuperação. Não substituir versão legítima por pacote assinado com chave pública de dev.
HUB-04 Abrir: lançar produto nativo/deep link para recurso autorizado; login compartilhado por IdP, sem compartilhar tokens em URL ou clipboard. Retornar ao Hub não fecha trabalho do produto.
HUB-05 Continuidade: conta, dispositivos, armazenamento, status de sync por produto; exibir pendências e conflitos, não dizer tudo sincronizado sem confirmação. Preferências comuns versus específicas por dispositivo.
HUB-06 Conta: perfil, sessões, revogar dispositivo, exportar dados e solicitar exclusão; isolamento entre contas. Logout explica dados locais e permite manter/exportar/remover com consentimento.
HUB-07 Convites: notificação e link verificável para o domínio que possui a autorização; aceitar/rejeitar/expirar; não divulgar conteúdo privado antes de acesso.
HUB-08 Offline: catálogo cacheado com idade, abrir app instalado sem Hub/rede, bloquear operação remota com explicação, recuperar quando reconectar.
HUB-09 UX: navegação enxuta, biblioteca e conta como superfícies primárias, busca/descoberta conforme estudo, toque, teclado, leitor de tela, estado vazio, rede lenta e erro. Desktop e Android adaptam layout, não perdem dados. Prototipar e observar em aparelho, não decidir paleta ou menu pela ilustração do chat.
HUB-10 Segurança: não conceder acesso amplo em nome do usuário; configurações sensíveis pedem reautenticação conforme risco. Separar conta comum de administrador.

Reuso candidato: Hub atual possui política de download/cache, verificação de APK e launcher; rastrear código/testes antes de reaproveitar. O portal de desenvolvimento pode permanecer como fonte histórica/técnica separada. A definição final exige auditoria de fluxos atuais, avaliação de alternativas, wireframes e teste de usabilidade.
