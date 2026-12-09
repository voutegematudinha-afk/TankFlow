<!-- coderabbit-ai-generated:v1 -->

# TankFlow 0.6.0 — POLO Intelligence

## Instalar e começar

No Windows x64, faça um backup completo e feche o TankFlow. Execute TankFlow-Setup-x64-0.6.0.exe sobre a instalação existente. A alternativa portátil é extrair a pasta TankFlow inteira e abrir TankFlow.exe dentro dela. Mantenha os runtimes x64 do .NET Desktop 10 e ASP.NET Core 10 e o WebView2 usados pelo aplicativo. A instalação não exige colocar o PC em rede nem fornecer chave de IA.

Entre no TankFlow, abra **POLO Intelligence** no menu e pergunte “Quais OPs estão atrasadas?”. Confira o critério, a data de consulta e a fonte de cada linha. Use o campo de número exato para restringir a uma OP. Depois de uma resposta, “E para OP-123?” reaplica a mesma análise consultando o banco novamente. Perguntas fora das ferramentas reconhecidas pedem esclarecimento. PDF e Excel também consultam novamente: os valores podem mudar entre a tela e a exportação.

## Dados, critérios e escopo

Os 19 tipos de consulta incluem movimentação diária e semanal, atrasos, risco de prazo, OPs sem prazo, desempenho, excesso de horas, gargalos, previsão, vínculos de materiais e soldadores, inspeções, cobertura documental, calibração, manutenção e sua recorrência, pendências e reaberturas, custos de mão de obra e relatório gerencial. O resumo semanal usa uma janela de sete dias. As recomendações acompanham os fatos que as motivaram. Um vínculo de material ou soldador não atesta sua liberação nem a execução de soldagem. PRT/PRL continuam sendo classes documentais. A visão de risco identifica as OPs; não consolida por obra a partir de um identificador de obra não confirmado.

- **Horas e custos:** confronta horas previstas das operações e horas registradas, indica ausências; o custo representa os lançamentos disponíveis, não o custo total da fabricação.
- **Gargalos:** conta etapas abertas impedidas ou vencidas; não estima capacidade de máquinas. **Prazo:** sinaliza HOLD e entregas vencidas ou a até sete dias, sem atribuir uma probabilidade inventada.
- **Conclusão estimada:** usa a mediana da duração das últimas OPs comparáveis (mesmo produto e quantidade) concluídas antes do início real da OP. São necessárias pelo menos três, até trinta. Exibe tamanho da amostra, referências e confiança qualitativa; sem base suficiente ou em HOLD não fornece data. Mudanças de turno ou roteiro afetam a comparação.
- **Documentos:** verifica o modelo da OP, vínculos e disponibilidade dos arquivos usando a apuração existente do Data Book. Presença não confirma aprovação. **Recorrência:** uma pendência precisa ter reabertura registrada; várias datas de manutenção não significam necessariamente várias quebras.
- **Relatórios:** produção semanal, qualidade, pendências, manutenção, calibração, desempenho e consolidado gerencial usam as mesmas fontes da consulta. A tela e as exportações informam o total de ocorrências; detalham no máximo 100 linhas. Há limite de leitura de 10.000 por conjunto de origem da análise. Quando a fonte ultrapassa o limite, a consulta é interrompida.

## Arquitetura, privacidade e acesso

A sessão existente autentica a API. GET /api/intelligence/tools enumera o catálogo permitido; POST /api/intelligence/query seleciona uma ferramenta, verifica a autorização e executa consultas de leitura predefinidas na instalação SQLite. Não há interpretador de SQL nem ferramenta de escrita industrial. Os mesmos controles valem para PDF e para planilhas XLSX. GET /api/intelligence/history apresenta tópicos recentes do próprio usuário; GET /api/intelligence/audit é exclusivo do administrador.

| Perfil | Escopo do assistente |
|---|---|
| Operador e Somente leitura | Produção: prazos, etapas, horas, vínculos e pendências operacionais |
| Qualidade | Produção e análises de inspeção, Data Book e calibração |
| Administrador | Todas as anteriores, além de manutenção, custos, relatório consolidado e auditoria |

A conversa mantém até dez respostas na sessão; sair limpa o conteúdo. Entre sessões, o histórico traz o tipo e a data das consultas autorizadas, não uma cópia dos textos. A auditoria técnica grava em TankFlowCustomRecords apenas registros do tipo intel-audit: ator, ferramenta, horário, resultado, formato, duração, mecanismo, modelo e tokens quando informados. Não registra o texto da pergunta, resposta, senha ou token da sessão. Registros técnicos com mais de 30 dias são limpos em uma consulta posterior; backups anteriores seguem a retenção de backup existente. Nenhuma tabela nova, migração ou gravação em OP, inspeção, documento ou equipamento.

## Provedores, controle e custos

O modo padrão usa o catálogo local e regras em português: funciona offline, sem download de modelo, chave, assinatura ou cobrança por consulta. Não é um modelo generativo. O contrato IIntentProvider permite trocar o classificador sem dar acesso direto aos dados. O adaptador opcional conversa com Ollama no próprio computador: verifica a capacidade do modelo e, para uma pergunta não reconhecida pelo catálogo, envia o texto e as opções de consulta autorizadas. O modelo só pode sugerir um identificador; a API valida a sugestão e calcula o resultado. Nenhuma linha do banco ou conteúdo dos anexos é enviado. Não há integração em nuvem nesta versão.

Para configurar, mescle a seção abaixo no appsettings.json existente em %LOCALAPPDATA%\TankFlow\Data e reinicie o aplicativo. Não substitua as demais seções.

```json
{"Intelligence":{"Enabled":true,"QueriesPerMinute":12,"LocalModel":{"Enabled":false,"Name":""}}}
```

Para usar o adaptador, instale e pré-carregue por sua conta um modelo local de conclusão compatível no Ollama, configure seu nome e ative LocalModel.Enabled. Mantenha o serviço somente em loopback e use OLLAMA_NO_CLOUD=1 no processo do Ollama para desativar recursos de nuvem. O adaptador usa 127.0.0.1:11434 sem redirecionamento ou proxy; recusa modelos identificados como remotos. Consulte a [configuração do Ollama](https://docs.ollama.com/faq) e o [contrato do chat](https://docs.ollama.com/api/chat). Não há tarifa de API nos modos entregues. Hardware, energia e tempo do computador variam; não há estimativa monetária confiável sem medi-los.

Limites: 350 caracteres por pergunta, três consultas simultâneas por processo, padrão de 12 consultas por usuário por minuto (configurável de 1 a 60), tempo máximo de 15 segundos para a consulta aos dados. O modelo opcional tem limite próprio de resposta e timeout de 8 segundos por chamada. Falha do modelo gera aviso e mantém as consultas do catálogo disponíveis. Intelligence.Enabled=false desativa a API do módulo.

## Rotinas e validação na fábrica

As rotinas são opcionais e individuais: resumo diário ou semanal, prazos próximos, pendências e dados de planejamento ausentes. Executam com o aplicativo aberto, visível e com sessão ativa. Não há serviço agendado em segundo plano ou alteração automática de registros. Para conferir após instalar, compare uma OP conhecida com sua ficha, teste um perfil de operador e um de qualidade, gere PDF e XLSX e confira um caso sem histórico suficiente. Use o administrador para conferir os eventos na auditoria.
