# TankFlow Cockpit — evolução do Dashboard

## Implementado
- Hero de dashboard com identidade Cockpit e data atual em pt-BR.
- Bloco de Prioridades do dia calculado a partir dos dados existentes de OP: atrasadas, aguardando início e em andamento.
- Responsividade do bloco de prioridades e cabeçalho.
- Refinamento visual das cards e painéis com cantos, espaçamento e hover discreto.
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:d2ded5931436ba9c81437442c23f4915dd182cd228cd414a2155c61dc1a1d9f1 -->

- Mantidos os componentes e chamadas existentes: KPIs, obras PRT/PRL, qualidade, distribuição, atrasadas, OPs recentes, validades, equipamentos externos e custos/pendências.

<!-- /coderabbit-ai-generated:v1 -->

## Limitações
- Os insights usam apenas dados já carregados pelo dashboard, sem inferência preditiva ou integração nova.
- Não foi possível executar build/testes .NET nesta etapa; confirmar runtime e compatibilidade no ambiente de desenvolvimento.
- Indicadores continuam dependentes dos campos e datas já existentes no sistema.
