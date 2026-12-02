<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:69164ab91e3efae5ab07c5f92723f27135fdc53e802c9970b7e4f3ef1f9348ab -->

# POLO QR — etiquetas de OPs, TAGs e instrumentos

## Como funciona

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:5be3ac1aeea556fef8b0f36fbff77ae516caa554599c4aab8d6898ad198e923d -->

Abra **Produção → POLO QR**. Escolha o cadastro: Ordens de Produção, manutenção de máquinas, calibração de solda ou calibração de equipamentos e instrumentos. Busque por número da OP, descrição, TAG ou categoria conforme o cadastro. Marque até 20 registros do mesmo tipo e clique em **Gerar prévia**. Confira o servidor mostrado. Imprima ou use **Baixar PDF** para obter até dez etiquetas por folha A4. Use escala de 100% e valide uma etiqueta com o celular e a impressora da fábrica antes de produzir um lote. Sem o endereço HTTPS configurado, a prévia ainda mostra o layout, marcado como **AMOSTRA — SEM QR**. A impressão de etiquetas e o PDF ficam indisponíveis nesse modo.

<!-- /coderabbit-ai-generated:v1 -->

Para reimprimir, selecione o registro novamente. O QR leva somente a um endereço do servidor com **tipo + GUID**. O número da OP ou a TAG aparece na etiqueta, mas não é codificado. Uma mudança de nome ou status não troca o endereço. Equipamentos arquivados não aparecem na busca nem podem ser consultados pelo QR. Se o cadastro for restaurado, a mesma etiqueta volta a funcionar. A exclusão definitiva não reaproveita o QR.

A consulta usa a sessão normal do TankFlow. Para OPs, mostra situação, prazo e etapas, com atalhos para a ficha completa, Pendências e Data Book. Para equipamentos e instrumentos cadastrados, mostra a TAG, a categoria e as datas disponíveis, com acesso à ficha, aos documentos e ao histórico existentes. Nenhum QR concede acesso. O log técnico distingue prévia de PDF, mas não confirma impressão física nem mantém histórico de etiquetas.

<!-- /coderabbit-ai-generated:v1 -->

## Configuração para celulares e computadores

1. Disponibilize uma **instalação central** com os dados e as contas que serão usados na fábrica. A instalação independente do EXE escuta somente em `127.0.0.1`: nenhum celular consegue consultar o SQLite local por esse endereço. Se o EXE for usado com servidor central, o atalho existente aceita `--server https://seu-servidor`.
2. Escolha um nome DNS durável e um certificado HTTPS confiável pelos dispositivos. A rede ou VPN autorizada precisa resolver o nome e alcançar o serviço e o proxy, se houver. O POLO deve estar na raiz desse endereço; não use caminhos, endereço de prévia, credenciais, fragmentos ou parâmetros na configuração.
3. Configure **somente no servidor** `PoloQr__PublicBaseUrl=https://polo.exemplo.interno` no ambiente do processo, ou `"PoloQr": { "PublicBaseUrl": "https://polo.exemplo.interno" }` no arquivo de configuração local da instalação. Use o endereço da **mesma instalação e base** que valida as OPs da etiqueta. A emissão fica desativada sem uma URL válida. O endereço não é inferido dos cabeçalhos da requisição.
4. Em um celular autorizado, abra primeiro o endereço HTTPS no navegador e faça login. Em seguida, escaneie uma etiqueta real, compare a OP exibida com a impressa e teste uma OP concluída. Abra sem sessão para confirmar que a tela pede login. Se mudar o domínio depois de imprimir, mantenha o domínio antigo atendendo as rotas já emitidas ou substitua as etiquetas.

Este piloto não muda DNS, rede, firewall, certificado, configuração de produção ou banco. O endereço `polo.exemplo.interno` acima é meramente ilustrativo.

## Arquitetura e próximos passos

- O host ASP.NET Core 10 serve a aplicação JavaScript e os endpoints autenticados; a instalação local usa WebView2 e SQLite/EF Core. O menu abre seções pelo atributo `data-view`. A consulta mais curta usa o detalhe existente da OP (`GET /api/production-orders/{id}`); abrir a ficha completa reaproveita o componente existente.
- Cada OP tem GUID como chave; `OrderNumber` é a identificação legível. `GET /api/polo-qr/orders` devolve até 20 resultados sem carregar operações ou materiais; `GET /api/polo-qr/labels` valida no servidor uma seleção de até 20 GUIDs, elimina duplicações e devolve PNG para a prévia ou um PDF. Se uma OP não estiver disponível, o lote inteiro é recusado.
- O projeto tinha PDFsharp, mas nenhuma biblioteca de QR. A implementação usa [QRCoder 1.9.0](https://www.nuget.org/packages/QRCoder/1.9.0) para montar os códigos e o PDFsharp já presente para desenhá-los em vetor. O código tem margem livre; o documento A4 usa a identidade POLO em texto e cor. Há um único formato nesta etapa.
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:68eaad550e4c4d3ffd748afa385edd4355b4c7b2abf4a2542dfc8de1d8508cbd -->

- A TAG é um nome legível nos cadastros `machine-maintenance`, `calibration-equipment` e `equipment-calibration`. O QR usa tipo e ID, por isso o mesmo texto de TAG em dois cadastros não direciona para o equipamento errado. Instrumentos usam o cadastro atual de calibração de equipamentos; não há um novo cadastro independente. As rotas QR de ativos são suportadas na edição SQLite.
- `GET /api/polo-qr/assets/{type}` busca ativos por TAG ou categoria; `GET /api/polo-qr/assets/{type}/{id}` fornece a consulta autenticada. `GET /api/polo-qr/labels` aceita `type` quando o lote não é de OP. O endereço legado `/qr/op/{guid}` continua funcionando.

<!-- /coderabbit-ai-generated:v1 -->
