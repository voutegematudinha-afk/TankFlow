# TankFlow — pacote consolidado de estabilização

Base: pacote 5.6, com os arquivos revisados da 5.8 sobrepostos.

## Limpeza do pacote
- Removidos banco de dados local, backups, uploads de usuário e artefatos bin/obj.
- Não foram incluídos dados de produção.
- CSS preservado.

## Revisões consolidadas
- Barreiras de conclusão de OP em HOLD.
- Restrições para retrabalho após falha de inspeção e HOLD.
- NCR operacional removida (não apaga histórico/tabelas).
- Inspeção falha continua aplicando HOLD; criação automática de NCR permanece desativada.
- Rotas de download de anexos via sessão, com diretório público uploads bloqueado.

## Limitações e itens pendentes de homologação
- Backend .NET não compilado neste ambiente (SDK ausente).
- Não foi possível executar end-to-end com banco ou navegador.
- Autorização de leitura e escopo por recurso/OP requer revisão adicional; middleware não substitui autorização documental.
- Testar backup/restauração, anexos e fluxos OP/inspeção/material/Data Book em ambiente de homologação antes da produção.

## Testes
- Sintaxe JavaScript verificada com Node.js.
- Assertions estáticas de regras e rotas realizadas; não são testes integrados.
