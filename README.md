# TankFlow MES + QMS v0.2

Sistema de **Planejamento e Controle da Produção (PCP)** + **Sistema de Gestão da Qualidade (SGQ)**  
especializado para fábricas de tanques, vasos de pressão, silos e equipamentos similares.

**Sem integração CAD** (conforme solicitado).

---

## Status

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:6f138eb595424c7a8f4ade46d2d98745260e7fcb4db3658ba7c12b029862d07a -->

O projeto utiliza .NET 10. Execute os testes de integração antes de distribuir uma nova versão.

<!-- /coderabbit-ai-generated:v1 -->

### Módulos implementados

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:e919a6f178af481f8cbcf2fc11fb6f9a733ff32d20d56b2fdd5f1c3630936a81 -->

| Módulo | Destaques |
|---|---|
| PCP | Ordens, operações, apontamentos, HOLD e materiais com Heat Number |
| Qualidade | Inspeções e retrabalho integrado ao fluxo de produção |
| Soldagem e materiais | WPS, soldadores, lotes e certificados |
| Data Book | Documentos e geração para OP concluída |
| Dashboard | Indicadores de produção, prazos e pendências |

<!-- /coderabbit-ai-generated:v1 -->

---

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:8e6c20ee34703df53e8f8b990c8de736fcbd9d32d2b361580679d22b66733138 -->

## TankFlow para Windows

Veja o [guia de instalação, importação de backup e acesso a um servidor central](packaging/windows/Windows.md).

## Como rodar

<!-- /coderabbit-ai-generated:v1 -->

```bash
cd src/TankFlow.API
dotnet run
```

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:3dc71b93438014ff19dc120de2b7db06c871a7a80242b0cacc5aefb7ef0b1f25 -->

Swagger: `https://localhost:7xxx/swagger`

### Testes de integração

Na raiz do projeto, execute `dotnet test TankFlow.sln`. Os testes usam um banco e anexos temporários e verificam OPs, inspeção, retrabalho, Data Book e backup/restauração.

<!-- /coderabbit-ai-generated:v1 -->

---

## Fluxo completo de demonstração

### 1. Criar Ordem de Produção
```http
POST /api/production-orders
{
  "orderNumber": "OP-2026-001",
  "productId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "productCode": "TQ-50000L-A516",
  "productDescription": "Tanque 50.000L ASTM A516 Gr.70",
  "quantity": 1,
  "customerName": "Cliente Industrial Ltda"
}
```

### 2. Liberar a OP
```http
POST /api/production-orders/{id}/release
```

### 3. Iniciar e concluir operação (ex: solda)
```http
POST /api/production-orders/{id}/operations/{opId}/start
{ "operatorId": "SOLD-001" }

POST /api/production-orders/{id}/operations/{opId}/complete
{ "actualHours": 8.5 }
```

### 4. Registrar inspeção com FALHA
```http
POST /api/inspections
{
  "productionOrderId": "{id}",
  "operationId": "{opId}",
  "inspectionType": "Visual + LP",
  "passed": false,
  "inspectorId": "INSP-001",
  "failureDescription": "Porosidade na solda longitudinal"
}
```
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:04945aca4c440b8189d6d5adaf238763ed49589534176d35daac5e5c0ed43731 -->

A falha coloca a OP em **OnHold**.

### 5. Liberar a operação para retrabalho
```http
POST /api/production-orders/{id}/operations/{opId}/reset-rework
```
A operação deve ter falhado na inspeção e a OP deve estar em HOLD. A rota libera a OP para retrabalho.

<!-- /coderabbit-ai-generated:v1 -->

### 6. Concluir OP e gerar Data Book
```http
POST /api/production-orders/{id}/complete
POST /api/production-orders/{id}/databook
```

### 7. Dashboard
```http
GET /api/dashboard
```

---

## Endpoints principais

- **PCP**: `/api/production-orders`, release, start/complete operation, issue material, complete
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:6d8d7a6770fa4ccc4d330e11e7e61009a2974775fcf2ce48a1c769b7511844a3 -->

- **Qualidade**: `/api/inspections` e retrabalho em `/api/production-orders/{id}/operations/{opId}/reset-rework`

<!-- /coderabbit-ai-generated:v1 -->
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:f05dfe80e321e70ebff7cd41536bdfa11bc12846717f5a8f3c080620627884fa -->

- **Data Book**: `/api/production-orders/{id}/databook`, `/api/databooks` e `/api/databooks/{id}/pdf`. O PDF é um resumo gerado a partir do registro salvo; os documentos anexos são baixados separadamente em ZIP.

<!-- /coderabbit-ai-generated:v1 -->
- **Soldagem**: `/api/welding/wps`, `/api/welding/welders`
- **Materiais**: `/api/materials`, `/api/materials/lots`
- **Work Centers**: `/api/workcenters`
- **Dashboard**: `/api/dashboard`

---

## Seed automático

Na primeira execução o sistema cria:
- 7 Work Centers típicos de fábrica de tanques
- Materiais A516 e Inox 304
- Lotes com Heat Numbers reais de exemplo
- 1 WPS
- 2 Soldadores qualificados

---

## Arquitetura

Clean Architecture + DDD + Domain Events + MediatR  
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:116d8b6497c80bc34e6756f0772ea67c26ec9e3085cf6c595683036d2eee4d57 -->

.NET 10 | EF Core | SQLite; o uso de SQL Server requer validação específica.

<!-- /coderabbit-ai-generated:v1 -->

Integração PCP ↔ SGQ é o coração do sistema:  
**qualidade não é um módulo isolado — ela controla o fluxo de produção**.


## Alterações TankFlow (interface e cadastros)

- OPs agora aceitam datas de início/fim previstas, ordem de compra e responsável pela obra.
- Lista de OPs mostra cliente, OC, produto, datas e situação calculada (em andamento, atrasada ou concluída).
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:cde00e617d440bd4e25fe7697e12cf9580ab44ab6c8e6b86d756ff20bacfb09a -->

- A interface de qualidade mantém inspeções, documentos e Data Books.

<!-- /coderabbit-ai-generated:v1 -->
- Nova área Data Books (estrutura preparada para receber o modelo documental).
- Soldadores podem ser cadastrados pela interface e ter arquivos RQPS, EPS e CQS anexados.
- Materiais podem ser cadastrados por OP e receber certificados de qualidade anexos.
- Centros de Trabalho removido do menu.
- Nova área de Relatórios de LP, por OP, com anexos de imagens.

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:9d8acf218b4767db192481bc68c5f3364e569a2b8a864ee6a2b69eb165a4c5c3 -->

A compilação e os testes do projeto requerem o SDK .NET 10.

<!-- /coderabbit-ai-generated:v1 -->

### Como executar a versão modificada

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:32ed557128885c006bb031e5949be4d2869fc3b53762c1a04c4b3bf86929ec92 -->

1. Instale o SDK .NET 10.

<!-- /coderabbit-ai-generated:v1 -->
2. Abra um terminal dentro de `src/TankFlow.API`.
3. Execute `dotnet run`.
4. Abra o endereço local mostrado no terminal.


## Estabilização 8.1–8.5 (implementado no código; pendente de compilação/teste)

- **Organização por domínio:** os endpoints de backup/restauração foram separados em `Endpoints/TankFlowBackupEndpoints.cs`; os endpoints restantes continuam agrupados por áreas em `TankFlowEndpointExtensions.cs`.
- **Segurança:** autenticação com senha PBKDF2-SHA256, migração automática de senhas legadas no login, sessão server-side com validade de 8 horas, logout invalidando token, limite de 5 tentativas de login por IP/ janela de 15 minutos e autorização server-side por perfil.
- **Backup:** ZIP consistente do SQLite com arquivos da pasta `wwwroot/uploads`, retenção configurável, backup diário acionado no login de Admin, listagem e download de backups.
- **Restauração:** aceita ZIP completo ou banco SQLite; verifica assinatura, integridade e tabelas TankFlow; gera backup pré-restauração e registra evento na auditoria.
- **Validação:** validação server-side de OP (campos e duplicidade), inspeções (OP/operação/inspetor e descrição de falha), anexos (limite 50 MB e extensões permitidas) e tipos de registros personalizados.

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:42433a0020e6a12b7b891803f04e0829d8df97a490b4821471fed3a8035a21ed -->

**Observação histórica:** o ciclo 8.1–8.5 foi inicialmente entregue sem execução dos testes. Para validar a versão atual, use o SDK .NET 10 e execute os testes de integração em dados de teste.

<!-- /coderabbit-ai-generated:v1 -->

### Backups e restauração

- O botão **Backup** gera e baixa um ZIP com uma cópia consistente do SQLite e os arquivos em `wwwroot/uploads`.
- **Backups / Restaurar** permite listar backups salvos e baixar um arquivo; a restauração aceita ZIP completo ou arquivo `.db`.
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:176caccc7e3f34b3a3c3561028ed4cf254e9263377ae813a5bb76b86676d9fea -->

- Antes de restaurar, o TankFlow cria um backup pré-restauração. O arquivo enviado passa por validação de assinatura SQLite, integridade e tabelas essenciais.
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:e8729e4c10fd839ec7eab9103c35d4e160bcf8983578942aeca00ebb229c0268 -->

- Durante a criação de backup e a restauração, as demais chamadas à API aguardam para manter o banco e os anexos consistentes. Se uma restauração for interrompida, o sistema tenta recuperar o backup anterior ao reiniciar.

<!-- /coderabbit-ai-generated:v1 -->
- Bancos SQLite recebem um histórico de esquema. A versão zero marca o início do histórico sem remover dados antigos; futuras alterações precisam ser declaradas e testadas. Um backup com versão de esquema desconhecida é recusado e o estado anterior é recuperado.
- Quando o caminho do SQLite é relativo, o backup usa o mesmo diretório de trabalho usado pelo banco. Confira esse caminho ao mudar a forma de iniciar o aplicativo.

<!-- /coderabbit-ai-generated:v1 -->
- Backup automático diário está ligado por padrão e é acionado quando um Admin entra no sistema. A retenção padrão é de 30 arquivos diários.


### Recuperação temporária de acesso (correção de 25/11/2026)

Antes de colocar em operação, confirme as credenciais de administrador definidas no ambiente e altere a senha inicial imediatamente. Não compartilhe nem reutilize credenciais temporárias.
