<!-- coderabbit-ai-generated:v1 -->

# Fabricação digital · TankFlow 0.5.0

## Usar no Windows

1. Antes da atualização, gere o backup completo no TankFlow e guarde o ZIP fora da pasta de instalação. Feche o aplicativo.
2. Execute o instalador x64 ou extraia todo o pacote portátil e abra `TankFlow/TankFlow.exe`. Para atualizar uma instalação anterior, prefira o instalador. O diretório de dados do usuário é separado da pasta do programa. Não restaure o backup só para atualizar.
3. A máquina precisa do .NET Desktop Runtime 10 x64, ASP.NET Core Runtime 10 x64 e WebView2. Verifique **Diagnóstico → 0.5.0**.
4. Abra uma OP em **Ordens de Produção → Roteiro digital e histórico**, ou use **Operador → Roteiro e apontamentos**. Os mesmos registros aparecem em todos os acessos.

## Configurar e operar

Em **Adicionar etapa ao roteiro**, informe o nome e, se aplicável, o responsável, as instruções, as horas previstas, a data limite e a etapa digital anterior que precisa terminar. As dependências apontam apenas para etapas digitais já existentes da mesma OP, evitando ciclos. Não há roteiro padrão imposto pela ficha. Processos anteriores permanecem no PCP; a ficha digital os mostra e permite abrir a ficha original.

Abra a etapa para iniciar, registrar horas de trabalho, observações ou um impedimento. Para liberar um impedimento, descreva a solução. Anexe fotos **antes de concluir**: uma imagem JPEG ou PNG por envio, até 10 MB. A seção de fotos da etapa exibe evidências privadas. A conclusão da etapa e a aprovação do processo são ações separadas. A regra de fechamento da OP continua exigindo processos concluídos e aprovados. OPs concluídas ou canceladas ficam em consulta; a reabertura segue o fluxo existente. As fotos não substituem nenhum documento do Data Book, PRT ou PRL.

O QR de OP abre a ficha identificada da ordem e dá acesso ao roteiro, à qualidade pelo histórico, às pendências e ao Data Book. O QR de equipamento mantém as fichas de manutenção e calibração, com documentos, histórico e movimentações. A etiqueta usa o identificador permanente existente, e sua leitura exige sessão autenticada. O EXE individual atende somente o próprio computador. Para abrir a etiqueta física em outro dispositivo, este precisa alcançar a instalação central no HTTPS estável configurado em `PoloQr:PublicBaseUrl`. Não foi aberta nenhuma porta nem alterada a rede da fábrica.

## Como interpretar os indicadores

- **Progresso:** etapas concluídas / etapas cadastradas na OP. Cada etapa conta uma vez; não representa percentual físico ponderado.
- **Horas previstas e apontadas:** o total previsto informa quantas etapas possuem estimativa. O realizado é a soma dos lançamentos de mão de obra da OP. Horas antigas sem etapa identificada ficam no total da OP. A tela também mostra horas por dia e, em separado, os valores padrão/reais das operações nativas do PCP.
- **Índice:** horas previstas divididas pelas horas apontadas, vezes 100. Só aparece após a conclusão da etapa com ambos os dados positivos. O índice da OP exige cobertura de todas as etapas e atribuição de todos os lançamentos. Não compara pessoas ou processos diferentes.
- **Tempo decorrido:** intervalo de relógio entre início e conclusão, não horas de trabalho. **Espera:** intervalo da disponibilidade da etapa até seu início (cadastro ou liberação da predecessora, o que ocorrer por último). Inclui noites, pausas e finais de semana. **Atrasada:** prazo anterior à conclusão ou, se ainda aberta, ao dia da consulta.
- **Linha do tempo:** mostra eventos de fabricação e dados existentes de planejamento, liberação, materiais, soldagem, inspeções, anexos e conclusão. Para acervo anterior, pode existir apenas a última atualização ou não haver autor registrado. O sistema não reconstrói eventos apagados nem deduz autores.

## Persistência e permissões

Sem migração de esquema ou conversão em massa. O roteiro usa os registros existentes `order-process`, os lançamentos usam `order-labor` com vínculo opcional à etapa, eventos novos usam `floor-event` e fotografias usam `TankFlowAttachments` com tipo `floor-photo`, OP como origem e ID da etapa como categoria. O arquivo fica no armazenamento privado de anexos e participa do backup existente. O mapeamento de MaterialIssue passou a usar o GUID já criado pelo domínio, evitando tentar atualizar uma baixa que ainda não foi inserida.

Os comandos do roteiro passam pela API autenticada. Administrador e Operador registram a produção; Qualidade e Somente leitura consultam o roteiro e mantêm suas atribuições nos outros módulos. A API registra o usuário da sessão, usa revisão da etapa e transação para gravar apontamento, horas e evento juntos. Registros digitais têm proteção também nas rotas genéricas. O histórico não é um log inviolável contra alguém com acesso administrativo direto ao arquivo SQLite.

## Piloto recomendado

Use uma OP de teste para planejar duas etapas dependentes, registrar horas, anexar uma foto, concluir e aprovar. Confira as horas na ficha original e abra novamente o aplicativo. Em uma instalação com rede configurada, confirme leitura física do QR, captura da câmera e legibilidade da etiqueta. Para reverter uma atualização, preserve primeiro as alterações recentes; restaurar um backup anterior substitui os dados atuais.
