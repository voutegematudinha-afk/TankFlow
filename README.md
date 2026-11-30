# TankFlow MES + QMS v0.2

Sistema de **Planejamento e Controle da Produção (PCP)** + **Sistema de Gestão da Qualidade (SGQ)**  
especializado para fábricas de tanques, vasos de pressão, silos e equipamentos similares.

**Sem integração CAD** (conforme solicitado).

---

## Status

**Build anterior: Succeeded – 0 Errors (antes das alterações 8.1–8.5; build atual pendente de verificação)**

### Módulos implementados

| Módulo              | Status      | Destaques |
|---------------------|-------------|-----------|
| PCP                 | Completo    | OP, roteiro, apontamento, Hold, materiais com Heat Number |
| SGQ                 | Completo    | Inspeções, NCR automática, CAPA, disposição |
| Integração PCP↔SGQ  | Completo    | Eventos de domínio (falha → Hold + NCR / aprovação → libera / disposição → libera Hold) |
| Gestão de Soldagem  | Completo    | WPS, PQR, Qualificação de Soldadores |
| Materiais           | Completo    | Material, Lote, Heat Number, Certificados 3.1/3.2 |
| Work Centers        | Completo    | Capacidade por centro (Calandra, Solda, NDT, Hidro, Pintura...) |
| Data Book           | Completo    | Geração automática ao final da OP |
| Dashboard           | Básico      | Contadores de produção + qualidade + alertas de Hold |

---

## Como rodar

```bash
cd src/TankFlow.API
dotnet run
```

Swagger: `https://localhost:7xxx/swagger`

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
→ Sistema automaticamente:
- Coloca a OP em **OnHold**
- Cria **NCR**

### 5. Disposição da NCR (Rework)
```http
POST /api/non-conformances/{ncrId}/dispose
{
  "disposition": "Rework",
  "notes": "Retrabalho da junta",
  "user": "ENG-QUALIDADE"
}
```
→ OP é **liberada do HOLD** automaticamente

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
- **SGQ**: `/api/inspections`, `/api/non-conformances` (+ dispose, capa, close)
- **Data Book**: `/api/production-orders/{id}/databook`, `/api/databooks`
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
.NET 9 | EF Core | SQLite (demo) / SQL Server (produção)

Integração PCP ↔ SGQ é o coração do sistema:  
**qualidade não é um módulo isolado — ela controla o fluxo de produção**.


## Alterações TankFlow (interface e cadastros)

- OPs agora aceitam datas de início/fim previstas, ordem de compra e responsável pela obra.
- Lista de OPs mostra cliente, OC, produto, datas e situação calculada (em andamento, atrasada ou concluída).
- Menu SGQ renomeado para NCRs e a lista ativa oculta NCRs fechadas.
- Nova área Data Books (estrutura preparada para receber o modelo documental).
- Soldadores podem ser cadastrados pela interface e ter arquivos RQPS, EPS e CQS anexados.
- Materiais podem ser cadastrados por OP e receber certificados de qualidade anexos.
- Centros de Trabalho removido do menu.
- Nova área de Relatórios de LP, por OP, com anexos de imagens.

**Nota:** esta versão contém alterações de código-fonte. O ambiente de edição não possui SDK .NET, então a compilação da API e os testes de execução precisam ser feitos em um ambiente com .NET 9 instalado.

### Como executar a versão modificada

1. Instale o SDK .NET 9.
2. Abra um terminal dentro de `src/TankFlow.API`.
3. Execute `dotnet run`.
4. Abra o endereço local mostrado no terminal.


## Estabilização 8.1–8.5 (implementado no código; pendente de compilação/teste)

- **Organização por domínio:** os endpoints de backup/restauração foram separados em `Endpoints/TankFlowBackupEndpoints.cs`; os endpoints restantes continuam agrupados por áreas em `TankFlowEndpointExtensions.cs`.
- **Segurança:** autenticação com senha PBKDF2-SHA256, migração automática de senhas legadas no login, sessão server-side com validade de 8 horas, logout invalidando token, limite de 5 tentativas de login por IP/ janela de 15 minutos e autorização server-side por perfil.
- **Backup:** ZIP consistente do SQLite com arquivos da pasta `wwwroot/uploads`, retenção configurável, backup diário acionado no login de Admin, listagem e download de backups.
- **Restauração:** aceita ZIP completo ou banco SQLite; verifica assinatura, integridade e tabelas TankFlow; gera backup pré-restauração e registra evento na auditoria.
- **Validação:** validação server-side de OP (campos e duplicidade), inspeções (OP/operação/inspetor e descrição de falha), anexos (limite 50 MB e extensões permitidas) e tipos de registros personalizados.

**Observação de verificação:** este ambiente não possui SDK .NET 9; as alterações não puderam ser compiladas nem executadas aqui. Faça backup manual antes de testar a restauração e valide o projeto em ambiente com .NET 9 instalado.

### Backups e restauração

- O botão **Backup** gera e baixa um ZIP com uma cópia consistente do SQLite e os arquivos em `wwwroot/uploads`.
- **Backups / Restaurar** permite listar backups salvos e baixar um arquivo; a restauração aceita ZIP completo ou arquivo `.db`.
- Antes de restaurar, o TankFlow cria um backup pré-restauração. O arquivo enviado passa por validação de assinatura SQLite, integridade e tabelas essenciais.
- Backup automático diário está ligado por padrão e é acionado quando um Admin entra no sistema. A retenção padrão é de 30 arquivos diários.


### Recuperação temporária de acesso (correção de 25/11/2026)

Antes de colocar em operação, confirme as credenciais de administrador definidas no ambiente e altere a senha inicial imediatamente. Não compartilhe nem reutilize credenciais temporárias.
