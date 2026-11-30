# TankFlow Cockpit 2.0

## Implementado
- Previsão de término das OPs em gráfico semanal de seis semanas, com base em dateEnd planejado e status não concluído.
- Filtro interativo PRT/PRL/todas as obras.
- Gráfico atualiza localmente com dados já carregados; não cria API adicional.
- Datas e números de OPs apresentados por semana.
- Layout responsivo.

## Interpretação
O gráfico representa distribuição de datas planejadas de término (forecast), não produção real concluída nem previsão estatística. A primeira semana é a semana corrente. As seis colunas abrangem semana corrente e as cinco seguintes.

## Validação
Não executado build/testes runtime. Validar visualmente no navegador e confirmar campos dateEnd/status/projectWork.
