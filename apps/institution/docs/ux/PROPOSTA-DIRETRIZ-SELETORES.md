# Proposta de mudança na linguagem visual do Ecosystem: seletores

**Status: PROPOSTA, não aprovada.** Este texto não altera [`docs/design/linguagem-visual.md`](../../../../docs/design/linguagem-visual.md).

Ele precisa de um PR documental próprio e de decisão conforme a governança (mudança no contrato global, DEC-0069/ADD-0037). Nenhum agente o aprova em nome do proprietário.

## Lacuna encontrada

O §5 atual lista os componentes de seleção e busca, mas não diz quando usá-los. Na Instituição 0.1.0, isso produziu:

- ferramentas digitadas separadas por vírgula;
- IDs digitados;
- enumerações digitadas como texto.

As evidências estão em [`AUDITORIA-0.1.0.md`](AUDITORIA-0.1.0.md).

## Texto proposto (acréscimo ao §5)

> **Opções conhecidas são escolhidas, não digitadas.** Quando o app conhece o conjunto válido (entidades, modelos, ferramentas, enumerações, moedas), ele o apresenta como seleção com nome legível e descrição; com busca quando houver mais de ~7 itens; com estado vazio que explica como criar a primeira opção. IDs nunca são digitados pela pessoa. Texto livre fica para intenção, nomes e instruções. O valor avançado (por exemplo, um padrão de ação) pode ter campo de texto atrás de "Mais opções", com validação imediata.
