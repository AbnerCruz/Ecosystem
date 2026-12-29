# ROADMAP — Mai

## Cliente de conversas

- [x] Reunir a prévia Android, a interface e o host de testes no produto `institution`, com o SDK local de identidade verificado.
- [x] Verificar abertura de conversa, primeira missão e retomada de rascunho no host local.
- [ ] Aprovar identidade e canal próprios da edição Conta Abi antes de habilitar o perfil e liberar a distribuição.
- [ ] Validar a jornada com a autoridade de Mensagens e o perfil aprovado.

## Base técnica e cliente histórico da Instituição


- [x] Núcleo, API, fila durável, sandbox, runtime de agentes (M01–M18)
- [x] Suíte de aceitação automatizada (93 testes; baseline 2026-12-21 em `addcf51ca`: 88 passou, 5 pulados sem bubblewrap)
- [x] Cliente Android nativo completo (compila; APK gerado)
- [x] Deploy Linux (systemd, atualização com backup, rollback)
- [ ] A07/A12 com provedor real: depende de uma credencial do proprietário (roteiro em docs/OPERACAO.md §Smoke)
- [x] Assinatura beta pública do APK e pipeline de release (DEC-0071)
- [x] DEC-0070: loop próprio mantido (ADR-0052 aceito)
- [ ] Teste no aparelho (G32): não realizado
