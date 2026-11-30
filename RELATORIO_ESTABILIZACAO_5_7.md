# TankFlow 5.7 — Rodada de estabilização (alterações e validação)

## Alterações nesta rodada
- Anexos: URLs migradas para rota autenticada `/api/attachments/file/{storedName}`; acesso direto a `/uploads` bloqueado pelo middleware HTTP.
- Pré-visualização de anexos: fetch com cabeçalho de sessão e uso de URL temporária de Blob para PDF/imagem/download.
- OP: validação de horas realizadas e quantidade/Heat Number ao baixar material.
- OP: erros de transição `InvalidOperationException` nos comandos de início/conclusão/material e conclusão de OP tratados como HTTP 409 em vez de falha genérica.
- NCR: não reativada; histórico e estrutura de banco não são apagados nesta rodada.
- CSS: não alterado.

## Validações executadas
- `node --check` em `app.main.js`, `app.legacy.js`, `auth.js`, `api.js`, `ui.js` e `utils.js`: passou.
- Integridade do ZIP de entrega: validada.
- Revisão estática dos endpoints de OP, anexos, backup e autorização.

## Limitações
- SDK/runtime .NET não está disponível neste ambiente; compilação e testes integrados do backend não foram executados.
- Não houve homologação com banco/sessão real nem teste de navegador ponta a ponta.
- A entrega é pacote de código fonte, sem banco, backups, anexos privados de amostra, `bin` ou `obj`.
- As credenciais administrativas da instalação devem ser alteradas antes de uso operacional; não reutilize senha temporária de README anterior.
