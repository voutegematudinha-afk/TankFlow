# TankFlow 5.8 — Stabilização consolidada (revisão de código)

## Alterações desta consolidação
- Mantém a correção de anexos da 5.7: bloqueio de acesso direto a `/uploads` e entrega via rota autenticada.
- Mantém validações de OP, horas, quantidade e Heat Number.
- Reforça a conclusão de OP: estado HOLD é recusado no endpoint e no domínio.
- Reforça retrabalho: endpoint exige OP em HOLD e operação com falha de inspeção; perfil Operador não pode acionar essa rota, Qualidade/Admin podem.
- Removida a rota de consulta operacional `/api/non-conformances`; referências de permissão client/server para NCR removidas. Dados históricos e tabelas não são apagados.
- Falha de inspeção continua colocando OP em HOLD; geração automática de NCR continua desativada.
- CSS não foi alterado.

## Verificações executadas
- `node --check` nos scripts JS principais (`app.js`, `app.main.js`, `app.legacy.js`, `auth.js`, `api.js`, `ui.js`, `utils.js`, `config.js`): passou.
- Assertions estáticas para autorização restrita de retrabalho, rota NCR removida, HOLD bloqueando conclusão e handler de falha sem criação automática de NCR: passou.
- Pacote ZIP validado após criação.
- Distribuição sem banco de dados, uploads de usuários, backups, `bin` e `obj`.

## Não verificado
- Compilação .NET e testes automatizados/integrados não executados: SDK `dotnet` não está instalado neste ambiente.
- Não houve teste end-to-end em navegador nem com banco real.
- Não é uma declaração de homologação/produção. Recomenda-se testar em cópia e fazer backup.

## Observação de segurança
A autorização de retrabalho foi estreitada no middleware. A autorização de escrita dos demais endpoints ainda exige revisão de escopo por recurso/OP; o middleware atual não é uma autorização completa de nível de documento.
