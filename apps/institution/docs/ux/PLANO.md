# Plano: jornadas, plataformas e limites de QA

## Fatia 1: primeiro fluxo, de ponta a ponta (este PR, em andamento)

Servidor:

- Os comandos `providers.models` e o catálogo de ferramentas devolvem nome, descrição e preço, com a marcação `reported`, `estimated` ou `unknown`.
- A divergência entre o custo declarado e o informado aparece no uso.
- O export inclui no `MISSION.md` o resultado, a revisão e as subtarefas.
- A missão-mãe mostra o agregado das subtarefas.

Android:

- Formulários com seleção no lugar de texto: ferramentas, modelo, custo, escopo e relações.
- Assistente pessoal criado por ação explícita.
- Tela de trabalho e custo.
- Layout com trilho lateral a partir de 840 dp.

Testes de falha:

- provedor indisponível;
- preço divergente;
- usuário sem acesso;
- voltar depois de fechar o app;
- migração preservando os dados.

## Fatias seguintes

1. Convites, recuperação e troca de aparelho por QR (modelo Element X).
2. Pessoas reais com papéis e concessões editáveis (sócio, funcionário…), sem hierarquia fixa.
3. Painel de uso: tokens, custo, latência, fila, CPU, RAM e disco, cada valor com fonte declarada e sem zeros inventados.
4. Fechamento configurável de missões.
5. Incremento de dinheiro simulado: PR próprio, depois da fatia 1 (pedido de 05/12).
6. Plataformas iOS, desktop e web, dependendo do ADR de tecnologia de UI (ver CRITERIOS-E-ALTERNATIVAS).
7. Conta da Instituição e servidor hospedado: depois do beta, com decisão e serviço autorizados.

## Limites reais de QA

- Emulador sem KVM (TCG), sem GPU real: não mede desempenho percebido.
- Tela larga simulada por `wm size`: não substitui um tablet ou desktop real.
- Nenhum teste em aparelho nesta etapa: Moto G32 não conectado a esta sessão.
- IA real exige uma chave que só o proprietário insere. Nos testes automáticos, o modelo é roteirizado e não é IA real.
- Testes com pessoas: só a QA (Mai) com participantes reais. Este agente não simula esse feedback.
