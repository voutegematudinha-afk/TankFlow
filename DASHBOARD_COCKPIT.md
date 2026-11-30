# TankFlow Cockpit — evolução do Dashboard

## Implementado
- Hero de dashboard com identidade Cockpit e data atual em pt-BR.
- Bloco de Prioridades do dia calculado a partir dos dados existentes de OP: atrasadas, aguardando início e em andamento.
- Responsividade do bloco de prioridades e cabeçalho.
- Refinamento visual das cards e painéis com cantos, espaçamento e hover discreto.
- Mantidos os componentes e chamadas existentes: KPIs, obras PRT/PRL, qualidade/NCR, distribuição, atrasadas, OPs recentes, validades, equipamentos externos e custos/pendências.

## Limitações
- Os insights usam apenas dados já carregados pelo dashboard, sem inferência preditiva ou integração nova.
- Não foi possível executar build/testes .NET nesta etapa; confirmar runtime e compatibilidade no ambiente de desenvolvimento.
- Indicadores continuam dependentes dos campos e datas já existentes no sistema.
