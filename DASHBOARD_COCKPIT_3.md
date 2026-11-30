# TankFlow Cockpit 3.0

## Evoluções
- **Acúmulo por processo:** agrupa processos não concluídos por nome nas OPs ativas e exibe os maiores agrupamentos. A entrada permite abrir a OP exemplificada.
- **Avanço por obra:** PRT e PRL mostram a proporção de processos concluídos em relação aos processos cadastrados nas OPs abertas.
- **Base de dados:** os indicadores consultam `/api/custom-records/order-process` para cada OP ativa, sem criar ou persistir novos dados.

## Limitações e interpretação
- O acúmulo é um indicador de processos ainda não concluídos, não uma identificação automática de gargalo físico ou capacidade.
- O progresso considera somente OPs ativas com processos cadastrados; OPs sem processos não entram na proporção.
- O agrupamento usa nome de processo e estado `Concluído`; nomes inconsistentes podem dividir agrupamentos.
- As consultas são feitas por OP; em bases grandes, isso pode aumentar a carga/tempo de atualização.
- Validado nesta entrega: sintaxe JavaScript via `node --check`. Não foi possível compilar/testar a API .NET (SDK não instalado), nem executar teste visual no navegador.
