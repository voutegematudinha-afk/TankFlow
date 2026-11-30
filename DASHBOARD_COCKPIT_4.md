# TankFlow Cockpit 4.0 — Inteligência operacional

## Novos indicadores
- **Risco de prazo:** lista OPs em Hold, vencidas ou com vencimento nos próximos 3 dias, com atalho para o detalhe da OP.
- **Tempo registrado por processo:** médias calculadas somente a partir de registros que possuem início e fim válidos; exibe quantidade de amostras e horas médias.

## Limitações de interpretação
- O painel de risco é um alerta baseado nos campos disponíveis e não substitui análise de planejamento.
- Duração é tempo decorrido entre os timestamps de início e fim, não horas efetivamente trabalhadas.
- Processos sem ambos os timestamps ou com duração inválida são excluídos.
- Indicadores utilizam dados registrados no TankFlow; não são dados simulados.

## Validação
Revisão estática realizada nos arquivos alterados. Compilação .NET e validação em navegador não executadas nesta entrega.
