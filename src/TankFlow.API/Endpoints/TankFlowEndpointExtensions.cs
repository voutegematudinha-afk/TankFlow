using TankFlow.API.Intelligence;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using System.Data.Common;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MediatR;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Application.DataBook;
using TankFlow.Application.Production.Commands;
using TankFlow.Application.Quality.Commands;
using TankFlow.Domain.Materials;
using TankFlow.Domain.Production;
using TankFlow.Domain.Quality;
using TankFlow.Domain.Welding;
using TankFlow.Infrastructure.Persistence;
using TankFlow.API.Services;

namespace TankFlow.API.Endpoints;

/// <summary>
/// Mapeamento dos endpoints HTTP do TankFlow (extraído do Program.cs).
/// Mantém o comportamento da v0.2/v0.3 com organização por arquivo.
/// </summary>
public static class TankFlowEndpointExtensions
{
    private const int PasswordIterations = 210000;
    internal sealed record OrderSchedulePatch(DateOnly DateStart, DateOnly DateEnd, string? PurchaseOrder, string? Responsible, string? CustomerName = null, string? ProductDescription = null);
    public sealed record ProductionOrderPlan(DateOnly DateStart, DateOnly DateEnd, string? PurchaseOrder, string? Responsible, string ProjectWork);
    public sealed record ProductionOrderCreateRequest(string OrderNumber, Guid ProductId, string ProductCode,
        string ProductDescription, int Quantity, string? CustomerName = null, ProductionOrderPlan? Plan = null);
    private static string HashPassword(string password)
    {
        if (password.StartsWith("pbkdf2$", StringComparison.Ordinal)) return password;
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${PasswordIterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }
    private static bool VerifyPassword(string stored, string supplied)
    {
        try
        {
            if (!stored.StartsWith("pbkdf2$", StringComparison.Ordinal)) return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stored), Encoding.UTF8.GetBytes(supplied));
            var parts = stored.Split('$');
            if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations)) return false;
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(supplied, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch { return false; }
    }
    static void DbAdd(DbCommand cmd, string name, object? value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value ?? DBNull.Value;
        cmd.Parameters.Add(p);
    }

    static bool TryAdminSession(HttpContext context, ConcurrentDictionary<string, (string Username, string Role, DateTime ExpiresAt)> sessions, out (string Username, string Role, DateTime ExpiresAt) session)
    {
        session = default;
        var token = context.Request.Headers["X-TankFlow-Session"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(token) || !sessions.TryGetValue(token, out session) || session.ExpiresAt <= DateTime.UtcNow)
        {
            if (!string.IsNullOrWhiteSpace(token)) sessions.TryRemove(token, out _);
            return false;
        }
        context.Items["TankFlowSessionUsername"] = session.Username;
        context.Items["TankFlowSessionRole"] = session.Role;
        return string.Equals(session.Role, "Admin", StringComparison.OrdinalIgnoreCase) || string.Equals(session.Role, "Administrador", StringComparison.OrdinalIgnoreCase);
    }

    static string NormalizeManagedRole(string role) => role.Trim().ToLowerInvariant() switch
    {
        "admin" or "administrador" => "Admin",
        "qualidade" or "quality" => "Qualidade",
        "operador" or "operator" or "producao" or "produção" => "Operador",
        "leitura" or "somente leitura" or "readonly" or "read-only" => "Somente leitura",
        _ => ""
    };

    static async Task SaveManagedUsers(JsonArray users, IConfiguration config, IHostEnvironment env)
    {
        foreach (var node in users)
            if (node is JsonObject userObj && userObj["Password"] is JsonValue pw && pw.TryGetValue<string>(out var password) && !string.IsNullOrEmpty(password)) userObj["Password"] = HashPassword(password);
        async Task SaveUsersTo(string file)
        {
            if (!File.Exists(file)) return;
            var root = JsonNode.Parse(await File.ReadAllTextAsync(file)) as JsonObject ?? new JsonObject();
            var auth = root["Auth"] as JsonObject ?? new JsonObject();
            auth["Users"] = JsonNode.Parse(users.ToJsonString());
            root["Auth"] = auth;
            var temp = file + ".tmp";
            await File.WriteAllTextAsync(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, true);
        }
        await SaveUsersTo(Path.Combine(env.ContentRootPath, "appsettings.json"));
        await SaveUsersTo(Path.Combine(env.ContentRootPath, "appsettings.Development.json"));
        if (config is IConfigurationRoot configRoot) configRoot.Reload();
    }

    public static void MapTankFlowEndpoints(
        this WebApplication app,
        ConcurrentDictionary<string, (string Username, string Role, DateTime ExpiresAt)> tankFlowSessions,
        IDataProtector dataBookProtector)
    {
app.MapPost("/api/auth/login", async (HttpRequest request, IConfiguration config, IHostEnvironment env) =>
{
    JsonDocument doc;
    try { doc = await JsonDocument.ParseAsync(request.Body); }
    catch (JsonException) { return Results.BadRequest(new { message = "Requisição de login inválida." }); }
    using var _loginDoc = doc;
    var root = doc.RootElement;
    if (root.ValueKind != JsonValueKind.Object) return Results.BadRequest(new { message = "Requisição de login inválida." });
    string Read(string name)
    {
        foreach (var p in root.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                return p.Value.ValueKind == JsonValueKind.String ? (p.Value.GetString() ?? "") : p.Value.ToString();
        return "";
    }
    var username = Read("username").Trim();
    var password = Read("password");
    var users = config.GetSection("Auth:Users").GetChildren()
        .Select(u => new { Username = u["Username"] ?? "", Password = u["Password"] ?? "", Role = u["Role"] ?? "Somente leitura" })
        .ToList();
    var match = users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase) && VerifyPassword(u.Password, password));
    if (match is null) return Results.Json(new { message = "Usuário ou senha inválidos" }, statusCode: 401);
    // Migra automaticamente credenciais legadas em texto puro para PBKDF2 após login válido.
    if (!match.Password.StartsWith("pbkdf2$", StringComparison.Ordinal))
    {
        try
        {
            var cfgPath = Path.Combine(env.ContentRootPath, "appsettings.json");
            var cfgRoot = JsonNode.Parse(await File.ReadAllTextAsync(cfgPath)) as JsonObject;
            var cfgUsers = cfgRoot?["Auth"]?["Users"] as JsonArray;
            var cfgUser = cfgUsers?.FirstOrDefault(x => string.Equals((string?)x?["Username"], match.Username, StringComparison.OrdinalIgnoreCase)) as JsonObject;
            if (cfgUser != null) { cfgUser["Password"] = HashPassword(match.Password); await SaveManagedUsers(cfgUsers!, config, env); }
        } catch { /* login válido não é bloqueado por falha na migração */ }
    }
    var token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    tankFlowSessions[token] = (match.Username, match.Role, DateTime.UtcNow.AddHours(8));
    DataBookDownloadSession.Issue(request.HttpContext, dataBookProtector, token);
    return Results.Ok(new { user = match.Username, role = match.Role, token });
});

app.MapPost("/api/auth/logout", () => Results.NoContent());
// Usado pelo frontend ao abrir a página para confirmar se a sessão guardada ainda é válida (o middleware já valida o token).
app.MapGet("/api/auth/me", (HttpContext context) => Results.Ok(new { user = context.Items["TankFlowSessionUsername"] as string ?? "", role = context.Items["TankFlowSessionRole"] as string ?? "" }));

// Administração de usuários e perfis (7.1). Somente Admin pode consultar ou alterar usuários.
app.MapGet("/api/admin/users", (HttpContext context, IConfiguration config) =>
{
    if (!TryAdminSession(context, tankFlowSessions, out _)) return (IResult)Results.Json(new { message = "Acesso restrito ao perfil Admin." }, statusCode: 403);
    var users = config.GetSection("Auth:Users").GetChildren().Select(u => new { username = u["Username"] ?? "", role = NormalizeManagedRole(u["Role"] ?? "Somente leitura") }).ToList();
    return (IResult)Results.Ok(users);
});
app.MapPost("/api/admin/users", async (HttpContext context, JsonElement body, IConfiguration config, IHostEnvironment env) =>
{
    if (!TryAdminSession(context, tankFlowSessions, out _)) return (IResult)Results.Json(new { message = "Acesso restrito ao perfil Admin." }, statusCode: 403);
    string Read(string key) { foreach (var p in body.EnumerateObject()) if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString(); return ""; }
    var username = Read("username").Trim(); var password = Read("password"); var role = NormalizeManagedRole(Read("role"));
    if (string.IsNullOrWhiteSpace(username) || username.Length > 40 || username.Any(char.IsControl)) return (IResult)Results.BadRequest(new { message = "Informe um usuário válido (até 40 caracteres)." });
    if (password.Length < 6) return (IResult)Results.BadRequest(new { message = "A senha deve ter pelo menos 6 caracteres." });
    if (string.IsNullOrWhiteSpace(role)) return (IResult)Results.BadRequest(new { message = "Perfil inválido. Use Admin, Qualidade, Operador ou Somente leitura." });
    var path = Path.Combine(env.ContentRootPath, "appsettings.json"); var root = JsonNode.Parse(await File.ReadAllTextAsync(path)) as JsonObject;
    var users = root?["Auth"]?["Users"] as JsonArray; if (users is null) return (IResult)Results.Problem("Configuração de usuários não encontrada.");
    if (users.Any(u => string.Equals((string?)u?["Username"], username, StringComparison.OrdinalIgnoreCase))) return (IResult)Results.Conflict(new { message = "Já existe um usuário com esse nome." });
    users.Add(new JsonObject { ["Username"] = username, ["Password"] = HashPassword(password), ["Role"] = role });
    await SaveManagedUsers(users, config, env); return (IResult)Results.Ok(new { message = "Usuário criado." });
});
app.MapPut("/api/admin/users/{username}", async (string username, HttpContext context, JsonElement body, IConfiguration config, IHostEnvironment env) =>
{
    if (!TryAdminSession(context, tankFlowSessions, out var currentSession)) return (IResult)Results.Json(new { message = "Acesso restrito ao perfil Admin." }, statusCode: 403);
    string Read(string key) { foreach (var p in body.EnumerateObject()) if (string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase)) return p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString(); return ""; }
    var role = NormalizeManagedRole(Read("role")); var password = Read("password");
    if (string.Equals(currentSession.Username, username, StringComparison.OrdinalIgnoreCase) && role != NormalizeManagedRole(currentSession.Role)) return (IResult)Results.BadRequest(new { message = "Não altere seu próprio perfil Admin por esta tela. Altere outro usuário ou peça a outro Admin." });
    if (string.IsNullOrWhiteSpace(role)) return (IResult)Results.BadRequest(new { message = "Perfil inválido." });
    if (!string.IsNullOrEmpty(password) && password.Length < 6) return (IResult)Results.BadRequest(new { message = "A senha deve ter pelo menos 6 caracteres." });
    var path = Path.Combine(env.ContentRootPath, "appsettings.json"); var root = JsonNode.Parse(await File.ReadAllTextAsync(path)) as JsonObject; var users = root?["Auth"]?["Users"] as JsonArray;
    var user = users?.FirstOrDefault(u => string.Equals((string?)u?["Username"], username, StringComparison.OrdinalIgnoreCase)) as JsonObject;
    if (user is null) return (IResult)Results.NotFound(new { message = "Usuário não encontrado." });
    user["Role"] = role; if (!string.IsNullOrEmpty(password)) user["Password"] = HashPassword(password);
    await SaveManagedUsers(users!, config, env); foreach (var entry in tankFlowSessions.Where(x => string.Equals(x.Value.Username, username, StringComparison.OrdinalIgnoreCase)).ToList()) tankFlowSessions.TryRemove(entry.Key, out _); return (IResult)Results.Ok(new { message = "Usuário atualizado. Sessões desse usuário foram encerradas." });
});
app.MapDelete("/api/admin/users/{username}", async (string username, HttpContext context, IConfiguration config, IHostEnvironment env) =>
{
    if (!TryAdminSession(context, tankFlowSessions, out var session)) return (IResult)Results.Json(new { message = "Acesso restrito ao perfil Admin." }, statusCode: 403);
    if (string.Equals(session.Username, username, StringComparison.OrdinalIgnoreCase)) return (IResult)Results.BadRequest(new { message = "Não é permitido excluir o usuário atualmente autenticado." });
    var path = Path.Combine(env.ContentRootPath, "appsettings.json"); var root = JsonNode.Parse(await File.ReadAllTextAsync(path)) as JsonObject; var users = root?["Auth"]?["Users"] as JsonArray;
    if (users is null) return (IResult)Results.Problem("Configuração de usuários não encontrada.");
    var target = users.FirstOrDefault(u => string.Equals((string?)u?["Username"], username, StringComparison.OrdinalIgnoreCase)); if (target is null) return (IResult)Results.NotFound();
    var targetRole = NormalizeManagedRole((string?)target["Role"] ?? "");
    if (targetRole == "Admin" && users.Count(u => NormalizeManagedRole((string?)u?["Role"] ?? "") == "Admin") <= 1) return (IResult)Results.BadRequest(new { message = "O último Admin não pode ser removido." });
    users.Remove(target); await SaveManagedUsers(users, config, env); foreach (var entry in tankFlowSessions.Where(x => string.Equals(x.Value.Username, username, StringComparison.OrdinalIgnoreCase)).ToList()) tankFlowSessions.TryRemove(entry.Key, out _); return (IResult)Results.Ok(new { message = "Usuário removido e sessões encerradas." });
});

app.MapPost("/api/auth/change-password", async (HttpRequest request, IConfiguration config, IHostEnvironment env) =>
{
    using var doc = await JsonDocument.ParseAsync(request.Body);
    var root = doc.RootElement;
    string Read(string name)
    {
        foreach (var p in root.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                return p.Value.ValueKind == JsonValueKind.String ? (p.Value.GetString() ?? "") : "";
        return "";
    }
    var username = Read("username").Trim();
    var authenticatedUser = request.HttpContext.Items["TankFlowSessionUsername"] as string;
    if (string.IsNullOrWhiteSpace(authenticatedUser) || !string.Equals(authenticatedUser, username, StringComparison.OrdinalIgnoreCase))
        return Results.Json(new { message = "Sessão administrativa inválida para alterar esta senha." }, statusCode: 403);
    var currentPassword = Read("currentPassword");
    var newPassword = Read("newPassword");
    if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(currentPassword) || string.IsNullOrWhiteSpace(newPassword))
        return Results.BadRequest(new { message = "Preencha usuário, senha atual e nova senha." });
    if (newPassword.Length < 6)
        return Results.BadRequest(new { message = "A nova senha deve ter pelo menos 6 caracteres." });

    var path = Path.Combine(env.ContentRootPath, "appsettings.json");
    if (!File.Exists(path)) return Results.Problem("appsettings.json não encontrado.");
    var rootConfig = JsonNode.Parse(await File.ReadAllTextAsync(path)) as JsonObject;
    var usersConfig = rootConfig?["Auth"]?["Users"] as JsonArray;
    var target = usersConfig?.FirstOrDefault(x => string.Equals((string?)x?["Username"], username, StringComparison.OrdinalIgnoreCase)) as JsonObject;
    if (target is null) return Results.NotFound(new { message = "Usuário não encontrado." });
    if (!VerifyPassword((string?)target["Password"] ?? "", currentPassword)) return Results.Json(new { message = "Senha atual incorreta." }, statusCode: 401);
    target["Password"] = HashPassword(newPassword);
    await SaveManagedUsers(usersConfig!, config, env);
    foreach (var activeSession in tankFlowSessions.ToArray())
        if (string.Equals(activeSession.Value.Username, username, StringComparison.OrdinalIgnoreCase))
            tankFlowSessions.TryRemove(activeSession.Key, out _);
    return Results.Ok(new { message = "Senha alterada com sucesso. Faça login novamente." });
});

app.MapGet("/api/auth/config-hint", (IConfiguration config) =>
{
    var provider = config["Database:Provider"] ?? "Sqlite";
    return Results.Ok(new { databaseProvider = provider, backupDaily = config.GetValue("Backup:DailyEnabled", true) });
});



// ==================== ERP INTEGRATION (contrato inicial) ====================
// POST /api/erp/orders  → cria/atualiza OP a partir do ERP
// GET  /api/erp/orders/{orderNumber}/status → status para o ERP consultar
app.MapPost("/api/erp/orders", async (HttpRequest request, IApplicationDbContext db) =>
{
    using var doc = await JsonDocument.ParseAsync(request.Body);
    var root = doc.RootElement;
    string? orderNumber = null;
    foreach (var p in root.EnumerateObject())
        if (string.Equals(p.Name, "orderNumber", StringComparison.OrdinalIgnoreCase))
            orderNumber = p.Value.GetString();
    if (string.IsNullOrWhiteSpace(orderNumber)) return Results.BadRequest("OrderNumber obrigatório");
    var existing = await db.ProductionOrders.FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);
    if (existing is not null)
        return Results.Ok(new { id = existing.Id, orderNumber = existing.OrderNumber, status = existing.Status.ToString(), message = "OP já existe" });
    return Results.Accepted($"/api/erp/orders/{orderNumber}", new {
        message = "Contrato ERP recebido. Integração de criação completa pode ser ligada ao CreateProductionOrderCommand.",
        orderNumber
    });
});
app.MapGet("/api/erp/orders/{orderNumber}/status", async (string orderNumber, IApplicationDbContext db) =>
{
    var o = await db.ProductionOrders.FirstOrDefaultAsync(x => x.OrderNumber == orderNumber);
    if (o is null) return Results.NotFound();
    return Results.Ok(new {
        orderNumber = o.OrderNumber,
        status = o.Status.ToString(),
        productCode = o.ProductCode,
        customerName = o.CustomerName,
        plannedEnd = o.PlannedEndDate,
        actualEnd = o.ActualEndDate
    });
});


app.MapGet("/api/info", () => Results.Ok(new
{
    System = "TankFlow MES + QMS",
    Version = "0.2.0",
    Modules = new[] { "PCP", "SGQ", "Welding", "Materials", "DataBook", "WorkCenters" },
    Message = "PCP + SGQ integrados | Gestão de Soldagem | Heat Number | Data Book automático"
}));

// ==================== CUSTOM RECORDS / ATTACHMENTS ====================
static bool IsCustomRecordTypeAllowed(string type) => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "archive-entry", "archive-state", "audit-log", "calibration-equipment", "completed-hidden", "databook-hidden", "databook-model", "equipment-archive", "equipment-calibration", "equipment-calibration-history", "equipment-outgoing", "machine-maintenance", "labor-rates", "lp-report", "order-labor", "order-material", "order-meta", "order-process", "order-welder", "section-hidden", "section-hidden-permanent", "procedure", "machine-category", "equipment-category", "lp-form" }.Contains(type);
async Task<List<JsonElement>> GetCustomRecords(string recordType, string? parentId = null)
{
    using var scope = app.Services.CreateScope();
    var conn = (DbConnection)scope.ServiceProvider.GetRequiredService<TankFlowDbContext>().Database.GetDbConnection();
    var opened = conn.State != System.Data.ConnectionState.Open;
    if (opened) await conn.OpenAsync();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT Payload FROM TankFlowCustomRecords WHERE RecordType=$type" + (parentId == null ? "" : " AND ParentId=$parent") + " ORDER BY UpdatedAt DESC";
    DbAdd(cmd, "$type", recordType);
    if (parentId != null) DbAdd(cmd, "$parent", parentId);
    var results = new List<JsonElement>();
    using var reader = await cmd.ExecuteReaderAsync();
    while (await reader.ReadAsync()) results.Add(JsonDocument.Parse(reader.GetString(0)).RootElement.Clone());
    if (opened) await conn.CloseAsync();
    return results;
}

async Task<int> SaveCustomRecord(string id, string type, string parentId, string payload, string actor)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    await using var transaction = await db.Database.BeginTransactionAsync();
    if (id.StartsWith("floor-",StringComparison.OrdinalIgnoreCase)) return -3;
    if (Guid.TryParse(parentId,out var lockId) && type.ToLowerInvariant() is "order-process" or "order-labor" or "order-material" or "order-welder"
        && await db.ProductionOrders.AnyAsync(o=>o.Id==lockId && (o.Status==ProductionOrderStatus.Completed || o.Status==ProductionOrderStatus.Cancelled))) return -2;
    var orderTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "order-meta", "order-process", "order-labor", "order-material", "order-welder", "lp-report",
        "archive-entry", "archive-state", "completed-hidden", "databook-hidden", "databook-model",
        "section-hidden", "section-hidden-permanent"
    };
    if (orderTypes.Contains(type) &&
        (!Guid.TryParse(parentId, out var orderId) || !await db.ProductionOrders.AnyAsync(o => o.Id == orderId)))
        return -1;
    if (!new[] { "archive-state", "completed-hidden", "databook-hidden", "calibration-equipment", "procedure",
        "machine-category", "equipment-category", "lp-form" }.Contains(type, StringComparer.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(parentId))
    {
        var conn = db.Database.GetDbConnection();
        await using var check = conn.CreateCommand();
        check.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        check.CommandText = "SELECT Payload FROM TankFlowCustomRecords WHERE RecordType='archive-state' AND ParentId=$parent";
        DbAdd(check, "$parent", parentId);
        await using var reader = await check.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            using var state = JsonDocument.Parse(reader.GetString(0));
            if (state.RootElement.TryGetProperty("status", out var value) &&
                string.Equals(value.GetString(), "closed", StringComparison.OrdinalIgnoreCase)) return -2;
        }
    }
    var count = await db.Database.ExecuteSqlRawAsync(
        "INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES({0},{1},{2},{3},{4}) " +
        "ON CONFLICT(Id) DO UPDATE SET Payload=excluded.Payload,UpdatedAt=excluded.UpdatedAt " +
        "WHERE RecordType=excluded.RecordType AND ParentId=excluded.ParentId",
        id, type, parentId, payload, DateTime.UtcNow.ToString("O"));
    if (count == 1 && (type is "order-material" or "order-welder" or "order-process" or "order-labor"))
    {
        using var record=JsonDocument.Parse(payload);
        var field=type switch {"order-material"=>"materialName","order-welder"=>"welderName","order-process"=>"processName",_=>"workerName"};
        await FloorEndpoints.Append(db,parentId,type switch {"order-material"=>"Material registrado/atualizado","order-welder"=>"Soldagem registrada/atualizada","order-process"=>"Processo registrado/atualizado",_=>"Horas registradas/atualizadas"},actor,
            record.RootElement.TryGetProperty(field,out var text)?text.ToString():id,"record:"+id);
    }
    await transaction.CommitAsync();
    return count;
}

async Task SaveOrderArchiveState(TankFlowDbContext db, Guid orderId, string status)
{
    var connection = db.Database.GetDbConnection();
    await using var command = connection.CreateCommand();
    command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
    var parent = orderId.ToString();
    DbAdd(command, "$parent", parent);
    command.CommandText = "SELECT Id FROM TankFlowCustomRecords WHERE RecordType='archive-state' AND ParentId=$parent ORDER BY UpdatedAt DESC LIMIT 1";
    var id = (string?)await command.ExecuteScalarAsync();
    if (id is null)
    {
        command.CommandText = "SELECT COUNT(*) FROM TankFlowCustomRecords WHERE Id=$parent";
        id = Convert.ToInt64(await command.ExecuteScalarAsync()) == 0 ? parent : Guid.NewGuid().ToString();
    }
    var now = DateTime.UtcNow.ToString("O");
    var payload = JsonSerializer.Serialize(new { id, parentId = parent, status, updatedAt = now });
    command.CommandText = "INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES($id,'archive-state',$parent,$payload,$at) " +
        "ON CONFLICT(Id) DO UPDATE SET Payload=excluded.Payload,UpdatedAt=excluded.UpdatedAt WHERE RecordType='archive-state' AND ParentId=$parent";
    DbAdd(command, "$id", id);
    DbAdd(command, "$payload", payload);
    DbAdd(command, "$at", now);
    if (await command.ExecuteNonQueryAsync() != 1) throw new InvalidOperationException("Estado de arquivo da OP não pôde ser salvo.");
}

async Task<List<object>> GetAttachmentRecords(string parentType, string parentId, string? category = null)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn = db.Database.GetDbConnection();
    if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = "SELECT Id,Category,FileName,StoredName,ContentType,UploadedAt FROM TankFlowAttachments WHERE ParentType=$pt AND ParentId=$pid" + (category == null ? "" : " AND Category=$cat") + " ORDER BY UploadedAt DESC";
    var p1=cmd.CreateParameter(); p1.ParameterName="$pt"; p1.Value=parentType; cmd.Parameters.Add(p1);
    var p2=cmd.CreateParameter(); p2.ParameterName="$pid"; p2.Value=parentId; cmd.Parameters.Add(p2);
    if(category!=null){var p3=cmd.CreateParameter();p3.ParameterName="$cat";p3.Value=category;cmd.Parameters.Add(p3);}
    var items=new List<object>(); using var rd=await cmd.ExecuteReaderAsync();
    while(await rd.ReadAsync()) items.Add(new { Id=rd.GetString(0), Category=rd.GetString(1), FileName=rd.GetString(2), Url="/api/attachments/file/"+rd.GetString(3), ContentType=rd.IsDBNull(4)?null:rd.GetString(4), UploadedAt=rd.GetString(5) });
    return items;
}

app.MapGet("/api/custom-records/{type}", async (string type, string? parentId) => !IsCustomRecordTypeAllowed(type) ? (IResult)Results.BadRequest("Tipo de registro não permitido.") : (IResult)Results.Ok(await GetCustomRecords(type, parentId)));
app.MapPost("/api/custom-records/{type}", async (string type, JsonElement body, HttpContext context) => {
    if(!IsCustomRecordTypeAllowed(type)) return (IResult)Results.BadRequest("Tipo de registro não permitido.");
    // Aceita propriedades JSON sem depender de maiúsculas/minúsculas.
    string? ReadString(string property) {
        if (body.ValueKind != JsonValueKind.Object) return null;
        foreach (var item in body.EnumerateObject())
            if (string.Equals(item.Name, property, StringComparison.OrdinalIgnoreCase))
                return item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() : item.Value.ToString();
        return null;
    }
    if (string.Equals(type,"order-process",StringComparison.OrdinalIgnoreCase) && ReadString("plannedEnd") is {Length: >0} end &&
        !DateOnly.TryParseExact(end,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _))
        return Results.BadRequest(new { message="Data prevista do processo inválida." });
    if(string.Equals(type,"order-material",StringComparison.OrdinalIgnoreCase)){
        if(string.IsNullOrWhiteSpace(ReadString("materialName"))) return (IResult)Results.BadRequest("Descrição do material é obrigatória.");
        if(string.IsNullOrWhiteSpace(ReadString("heatNumber"))) return (IResult)Results.BadRequest("Heat Number é obrigatório para rastreabilidade.");
    }
    var id=ReadString("id"); if(string.IsNullOrWhiteSpace(id)) id=Guid.NewGuid().ToString();
    var parent=ReadString("parentId") ?? "";
    var payload=body.GetRawText();
    if(string.Equals(type,"audit-log",StringComparison.OrdinalIgnoreCase)){
        id = Guid.NewGuid().ToString(); // Eventos de auditoria sempre recebem identidade do servidor.
        var actor=context.Items["TankFlowSessionUsername"] as string ?? "unknown";
        var actorRole=context.Items["TankFlowSessionRole"] as string ?? "";
        using var auditDoc=JsonDocument.Parse(payload); var root=auditDoc.RootElement;
        string ReadAudit(string key){foreach(var prop in root.EnumerateObject())if(string.Equals(prop.Name,key,StringComparison.OrdinalIgnoreCase))return prop.Value.ValueKind==JsonValueKind.String?prop.Value.GetString()??"":prop.Value.ToString();return "";}
        payload=JsonSerializer.Serialize(new { id, parentId=parent, action=ReadAudit("action"), detail=ReadAudit("detail"), user=actor, role=actorRole, at=DateTime.UtcNow.ToString("O") });
    }
    var saved = await SaveCustomRecord(id,type,parent,payload,(string)context.Items["TankFlowSessionUsername"]!);
    if (saved == -3) return Results.Conflict(new { message="Este registro é protegido pelo roteiro digital." });
    if (saved == -1) return (IResult)Results.NotFound(new { message = "A OP vinculada não existe mais. Atualize a tela." });
    if (saved == -2) return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");
    if (saved == 0) return (IResult)Results.Conflict(new { message = "Este identificador já pertence a outro registro. Atualize a tela e tente novamente." });
    return (IResult)Results.Ok(new { Id=id });
});
app.MapGet("/api/attachments/file/{storedName}", async (string storedName, HttpContext context) => {
    if (string.IsNullOrWhiteSpace(storedName) || storedName.Length > 100 || storedName != Path.GetFileName(storedName) || storedName.Contains('\\') || storedName.Contains('/')) return (IResult)Results.BadRequest("Nome de arquivo inválido.");
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn = (DbConnection)db.Database.GetDbConnection(); if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
    string? original = null; string? contentType = null;
    using (var cmd = conn.CreateCommand()) { cmd.CommandText = "SELECT FileName,ContentType FROM TankFlowAttachments WHERE StoredName=$name"; DbAdd(cmd,"$name",storedName); using var rd = await cmd.ExecuteReaderAsync(); if (await rd.ReadAsync()) { original = rd.GetString(0); contentType = rd.IsDBNull(1) ? null : rd.GetString(1); } }
    if (original is null) return (IResult)Results.NotFound();
    var uploads = TankFlowStorage.UploadsPath(app.Environment, app.Configuration);
    var fullPath = Path.GetFullPath(Path.Combine(uploads,storedName)); if (!fullPath.StartsWith(Path.GetFullPath(uploads)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) return (IResult)Results.BadRequest("Caminho inválido.");
    if (!File.Exists(fullPath)) return (IResult)Results.NotFound();
    return (IResult)Results.File(fullPath, contentType ?? "application/octet-stream", original, enableRangeProcessing:true);
});
app.MapGet("/api/attachments/{parentType}/{parentId}", async (string parentType,string parentId,string? category) => Results.Ok(await GetAttachmentRecords(parentType,parentId,category)));
app.MapDelete("/api/custom-records/{type}/{id}", async (string type, string id) => {
    if(!IsCustomRecordTypeAllowed(type)) return (IResult)Results.BadRequest("Tipo de registro não permitido.");
    using var scope=app.Services.CreateScope(); var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn=(DbConnection)db.Database.GetDbConnection(); if(conn.State!=System.Data.ConnectionState.Open) await conn.OpenAsync();
    // Materials and their certificates are one user-confirmed deletion.
    await using var transaction = await db.Database.BeginTransactionAsync();
    using var cmd=conn.CreateCommand(); cmd.Transaction=transaction.GetDbTransaction();
    DbAdd(cmd, "$type",type); DbAdd(cmd, "$id",id);
    cmd.CommandText="SELECT ParentId FROM TankFlowCustomRecords WHERE RecordType=$type AND Id=$id";
    var parent=(string?)await cmd.ExecuteScalarAsync();
    if(parent is null) return (IResult)Results.NotFound();
    if(id.StartsWith("floor-",StringComparison.OrdinalIgnoreCase) || Guid.TryParse(parent,out var orderLock) && type is "order-process" or "order-labor" or "order-material" or "order-welder" &&
        await db.ProductionOrders.AnyAsync(o=>o.Id==orderLock && (o.Status==ProductionOrderStatus.Completed || o.Status==ProductionOrderStatus.Cancelled)))
        return Results.Conflict(new {message="Registro de fabricação protegido."});
    if(type!="archive-state" && type!="section-hidden")
    {
        using var lookup=conn.CreateCommand(); lookup.Transaction=transaction.GetDbTransaction();
        lookup.CommandText="SELECT Payload FROM TankFlowCustomRecords WHERE RecordType='archive-state' AND ParentId=$parent";
        DbAdd(lookup,"$parent",parent);
        await using var reader=await lookup.ExecuteReaderAsync();
        while(await reader.ReadAsync())
        {
            using var doc=JsonDocument.Parse(reader.GetString(0));
            if(doc.RootElement.TryGetProperty("status",out var status) && status.GetString()=="closed")
                return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");
        }
    }
    var stored=new List<string>();
    if(string.Equals(type,"order-material",StringComparison.OrdinalIgnoreCase))
    {
        cmd.CommandText="SELECT StoredName FROM TankFlowAttachments WHERE ParentId=$id AND ParentType IN ('material','order-material')";
        await using(var reader=await cmd.ExecuteReaderAsync())
            while(await reader.ReadAsync()) stored.Add(reader.GetString(0));
        cmd.CommandText="DELETE FROM TankFlowAttachments WHERE ParentId=$id AND ParentType IN ('material','order-material')";
        await cmd.ExecuteNonQueryAsync();
    }
    cmd.CommandText="DELETE FROM TankFlowCustomRecords WHERE RecordType=$type AND Id=$id";
    await cmd.ExecuteNonQueryAsync();
    await transaction.CommitAsync();
    await DeleteUnreferencedFiles(stored);
    return (IResult)Results.NoContent();
});

void DeleteStoredFile(string stored)
{
    if (string.IsNullOrWhiteSpace(stored) || stored != Path.GetFileName(stored) || stored.IndexOfAny(['/', '\\', ':']) >= 0)
    {
        app.Logger.LogWarning("Referência de anexo inválida; a limpeza do arquivo foi ignorada.");
        return;
    }
    try { File.Delete(Path.Combine(TankFlowStorage.UploadsPath(app.Environment, app.Configuration), stored)); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        app.Logger.LogWarning("O arquivo de anexo excluído não pôde ser removido ({ErrorType}).", ex.GetType().Name);
        TankFlowHost.WriteCriticalError(app.Environment.ContentRootPath, "anexo-limpeza", null, ex);
    }
}
async Task DeleteUnreferencedFiles(IEnumerable<string> names)
{
    try
    {
        using var scope = app.Services.CreateScope();
        var connection = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>().Database.GetDbConnection();
        await connection.OpenAsync();
        await using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM TankFlowAttachments WHERE StoredName=$stored";
        DbAdd(check, "$stored", "");
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            check.Parameters["$stored"].Value = name;
            if (Convert.ToInt64(await check.ExecuteScalarAsync()) == 0) DeleteStoredFile(name);
        }
    }
    catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException)
    {
        app.Logger.LogWarning("Não foi possível confirmar a limpeza dos anexos ({ErrorType}).", ex.GetType().Name);
        TankFlowHost.WriteCriticalError(app.Environment.ContentRootPath, "anexo-verificacao", null, ex);
    }
}
app.MapDelete("/api/equipment-archive/{id}", async (string id) =>
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn = db.Database.GetDbConnection();
    await conn.OpenAsync();
    await using var transaction = await db.Database.BeginTransactionAsync();
    await using var command = conn.CreateCommand();
    command.Transaction = transaction.GetDbTransaction();
    DbAdd(command, "$id", id);
    command.CommandText = "SELECT Payload FROM TankFlowCustomRecords WHERE RecordType='equipment-archive' AND Id=$id";
    var payload = (string?)await command.ExecuteScalarAsync();
    if (payload is null) return (IResult)Results.NotFound();
    using var document = JsonDocument.Parse(payload);
    var record = document.RootElement;
    var originalId = record.TryGetProperty("originalId", out var original) ? original.GetString() : null;
    var type = record.TryGetProperty("originalType", out var kind) ? kind.GetString() : null;
    if (string.IsNullOrWhiteSpace(originalId) || type is not ("calibration-equipment" or "machine-maintenance" or "equipment-calibration"))
        return (IResult)Results.Conflict(new { message = "Arquivo do equipamento inválido; nenhuma informação foi excluída." });
    DbAdd(command, "$original", originalId);
    DbAdd(command, "$type", type);
    command.CommandText = "SELECT StoredName FROM TankFlowAttachments WHERE ParentType=$type AND ParentId=$original";
    var stored = new List<string>();
    await using (var reader = await command.ExecuteReaderAsync())
        while (await reader.ReadAsync()) stored.Add(reader.GetString(0));
    command.CommandText = "DELETE FROM TankFlowAttachments WHERE ParentType=$type AND ParentId=$original";
    await command.ExecuteNonQueryAsync();
    command.CommandText = "DELETE FROM TankFlowCustomRecords WHERE RecordType=$type AND Id=$original";
    await command.ExecuteNonQueryAsync();
    command.CommandText = "DELETE FROM TankFlowCustomRecords WHERE RecordType='equipment-archive' AND Id=$id";
    await command.ExecuteNonQueryAsync();
    await transaction.CommitAsync();
    await DeleteUnreferencedFiles(stored);
    return (IResult)Results.NoContent();
});

app.MapDelete("/api/production-orders/{id:guid}", async (Guid id) => {
    using var scope=app.Services.CreateScope(); var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var order=await db.ProductionOrders.FirstOrDefaultAsync(x=>x.Id==id); if(order is null)return (IResult)Results.NotFound();
    var conn=(DbConnection)db.Database.GetDbConnection(); if(conn.State!=System.Data.ConnectionState.Open)await conn.OpenAsync();
    // Commit all database changes before removing any file. On interruption an orphaned
    // file can remain, but a surviving production order cannot lose its attachments.
    await using var transaction = await db.Database.BeginTransactionAsync();
    using var command = conn.CreateCommand();
    command.Transaction = transaction.GetDbTransaction();
    DbAdd(command, "$id", id.ToString());
    if(await db.ProductionOrders.AnyAsync(o=>o.Id==id && (o.Status==ProductionOrderStatus.Completed || o.Status==ProductionOrderStatus.Cancelled)))
        return Results.Conflict(new {message="OP encerrada: seu histórico está protegido."});
    const string linkedParents = "(ParentId=$id OR ParentId IN (SELECT Id FROM TankFlowCustomRecords WHERE ParentId=$id))";
    var stored = new List<string>();
    command.CommandText = "SELECT StoredName FROM TankFlowAttachments WHERE " + linkedParents;
    await using (var reader = await command.ExecuteReaderAsync())
        while (await reader.ReadAsync()) stored.Add(reader.GetString(0));
    command.CommandText = "DELETE FROM TankFlowAttachments WHERE " + linkedParents;
    await command.ExecuteNonQueryAsync();
    command.CommandText = "DELETE FROM TankFlowCustomRecords WHERE " + linkedParents + " OR Id=$id";
    await command.ExecuteNonQueryAsync();
    db.ProductionOrders.Remove(order);
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
    await DeleteUnreferencedFiles(stored);
    return (IResult)Results.NoContent();
});

app.MapDelete("/api/attachments/{id}", async (string id, IApplicationDbContext db) => {
    using var scope=app.Services.CreateScope(); var scopedDb=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn=(DbConnection)scopedDb.Database.GetDbConnection(); if(conn.State!=System.Data.ConnectionState.Open) await conn.OpenAsync();
    if(await scopedDb.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM TankFlowAttachments WHERE Id={id} AND ParentType='floor-photo'").SingleAsync()!=0)
        return Results.Conflict(new {message="Evidência do roteiro: o original não pode ser removido."});
    string? stored=null; using(var find=conn.CreateCommand()){find.CommandText="SELECT StoredName FROM TankFlowAttachments WHERE Id=$id";DbAdd(find, "$id",id);stored=(string?)await find.ExecuteScalarAsync();}
    if(stored is null)return (IResult)Results.NotFound();string? parent=null;using(var lookup=conn.CreateCommand()){lookup.CommandText="SELECT ParentId FROM TankFlowAttachments WHERE Id=$id";DbAdd(lookup, "$id",id);parent=(string?)await lookup.ExecuteScalarAsync();}if(parent!=null){string orderParent=parent;using(var parentLookup=conn.CreateCommand()){parentLookup.CommandText="SELECT ParentId FROM TankFlowCustomRecords WHERE Id=$child";DbAdd(parentLookup, "$child",parent);var childParent=(string?)await parentLookup.ExecuteScalarAsync();if(!string.IsNullOrWhiteSpace(childParent))orderParent=childParent;}var states=await GetCustomRecords("archive-state",orderParent);if(states.Any(st=>st.TryGetProperty("status",out var status)&&status.GetString()=="closed"))return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");}
    await scopedDb.Database.ExecuteSqlRawAsync("DELETE FROM TankFlowAttachments WHERE Id={0}",id);
    await DeleteUnreferencedFiles([stored]);
    return (IResult)Results.NoContent();
});
app.MapPost("/api/attachments/{parentType}/{parentId}/{category}", async (string parentType,string parentId,string category,IFormFile file,HttpContext context) => {
    if(file is null || file.Length<=0) return (IResult)Results.BadRequest("Arquivo vazio.");
    if(file.Length>50*1024*1024) return (IResult)Results.BadRequest("Arquivo excede o limite de 50 MB.");
    var extension=Path.GetExtension(file.FileName).ToLowerInvariant();
    bool photo=parentType.Equals("floor-photo",StringComparison.OrdinalIgnoreCase);
    if(photo)
    {
        if(parentType!="floor-photo" || !Guid.TryParse(parentId,out var photoOrder) || photoOrder.ToString()!=parentId ||
            !category.StartsWith("floor-",StringComparison.Ordinal) || category.Length!=38 ||
            file.Length>10*1024*1024 || extension is not (".jpg" or ".jpeg" or ".png"))
            return Results.BadRequest(new {message="Envie uma foto JPEG ou PNG de até 10 MB para uma etapa válida."});
        var header=new byte[8];
        await using var stream=file.OpenReadStream();
        if(await stream.ReadAtLeastAsync(header,8,false)<8 || !(extension==".png" ? header.SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) : header[0]==255 && header[1]==216 && header[2]==255))
            return Results.BadRequest(new {message="Formato da imagem não corresponde ao arquivo."});
    }
    var allowedExtensions=new HashSet<string>(StringComparer.OrdinalIgnoreCase){".pdf",".jpg",".jpeg",".png",".webp",".gif",".bmp",".doc",".docx",".xls",".xlsx",".csv",".txt",".zip"};
    if(!allowedExtensions.Contains(extension)) return (IResult)Results.BadRequest("Tipo de arquivo não permitido.");
    using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();string orderParent=parentId;var conn=(DbConnection)db.Database.GetDbConnection();if(conn.State!=System.Data.ConnectionState.Open)await conn.OpenAsync();using(var parentLookup=conn.CreateCommand()){parentLookup.CommandText="SELECT ParentId FROM TankFlowCustomRecords WHERE Id=$child";DbAdd(parentLookup, "$child",parentId);var childParent=(string?)await parentLookup.ExecuteScalarAsync();if(!string.IsNullOrWhiteSpace(childParent))orderParent=childParent;}var states=await GetCustomRecords("archive-state",orderParent);if(states.Any(st=>st.TryGetProperty("status",out var status)&&status.GetString()=="closed"))return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");
    var uploads=TankFlowStorage.UploadsPath(app.Environment, app.Configuration); Directory.CreateDirectory(uploads);
    var safeName=Path.GetFileName(file.FileName); var stored=Guid.NewGuid().ToString("N")+Path.GetExtension(safeName);
    var id=Guid.NewGuid().ToString(); var now=DateTime.UtcNow.ToString("O");
    try
    {
        await using (var fs = File.Create(Path.Combine(uploads, stored))) await file.CopyToAsync(fs);
        await using var transaction = await db.Database.BeginTransactionAsync();
        if(photo)
        {
            var oid=Guid.Parse(parentId);
            orderParent=parentId;
            var data=await db.Database.SqlQuery<string>($"SELECT Payload AS Value FROM TankFlowCustomRecords WHERE RecordType='order-process' AND ParentId={parentId} AND Id={category}").SingleOrDefaultAsync();
            if(data==null || JsonNode.Parse(data)?["endedAt"]!=null || !await db.ProductionOrders.AnyAsync(o=>o.Id==oid && o.Status!=ProductionOrderStatus.Completed && o.Status!=ProductionOrderStatus.Cancelled))
            {DeleteStoredFile(stored);return Results.Conflict(new {message="Etapa inexistente ou encerrada."});}
        }
        var customType = parentType.ToLowerInvariant() switch
        {
            "material" => "order-material", "order-welder" => "order-welder", "lp-report" => "lp-report",
            "procedure" => "procedure", "calibration-equipment" => "calibration-equipment",
            "machine-maintenance" => "machine-maintenance", "equipment-calibration" => "equipment-calibration",
            _ => null
        };
        bool exists = true;
        if (parentType.Equals("databook-docs", StringComparison.OrdinalIgnoreCase))
            exists = Guid.TryParse(parentId, out var orderId) && await db.ProductionOrders.AnyAsync(o => o.Id == orderId);
        else if (parentType.Equals("welder", StringComparison.OrdinalIgnoreCase))
            exists = Guid.TryParse(parentId, out var welderId) && await db.WelderQualifications.AnyAsync(w => w.Id == welderId);
        else if (customType is not null)
        {
            using var check = conn.CreateCommand();
            check.Transaction = transaction.GetDbTransaction();
            check.CommandText = "SELECT COUNT(*) FROM TankFlowCustomRecords WHERE Id=$id AND RecordType=$type";
            DbAdd(check, "$id", parentId); DbAdd(check, "$type", customType);
            exists = Convert.ToInt64(await check.ExecuteScalarAsync()) != 0;
        }
        if (!exists)
        {
            DeleteStoredFile(stored);
            return (IResult)Results.NotFound(new { message = "O registro de origem do anexo não existe mais. Atualize a tela." });
        }
        // Recheck the OP after acquiring the write lock; it may have been closed while the file was uploaded.
        using (var checkState = conn.CreateCommand())
        {
            checkState.Transaction = transaction.GetDbTransaction();
            checkState.CommandText = "SELECT Payload FROM TankFlowCustomRecords WHERE RecordType='archive-state' AND ParentId=$parent";
            DbAdd(checkState, "$parent", orderParent);
            await using var reader = await checkState.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                using var doc = JsonDocument.Parse(reader.GetString(0));
                if (doc.RootElement.TryGetProperty("status", out var status) && status.GetString()=="closed")
                {
                    DeleteStoredFile(stored);
                    return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");
                }
            }
        }
        await db.Database.ExecuteSqlRawAsync("INSERT INTO TankFlowAttachments(Id,ParentType,ParentId,Category,FileName,StoredName,ContentType,UploadedAt) VALUES({0},{1},{2},{3},{4},{5},{6},{7})",id,parentType,parentId,category,safeName,stored,photo?(extension==".png"?"image/png":"image/jpeg"):file.ContentType,now);
        if(Guid.TryParse(orderParent,out var attachmentOrder) && (photo || parentType is "databook-docs" or "material" or "order-welder" or "lp-report"))
            await FloorEndpoints.Append(db,attachmentOrder.ToString(),photo?"Foto da etapa":"Documento anexado",(string)context.Items["TankFlowSessionUsername"]!,safeName,"file:"+id);
        await transaction.CommitAsync();
    }
    catch
    {
        DeleteStoredFile(stored);
        throw;
    }
    return (IResult)Results.Ok(new { Id=id, FileName=safeName, Url="/api/attachments/file/"+stored });
}).DisableAntiforgery();

app.MapGet("/api/lp-reports", async () => Results.Ok(await GetCustomRecords("lp-report")));

// ==================== PCP ====================
app.MapPost("/api/production-orders", async (ProductionOrderCreateRequest cmd, IMediator m, IApplicationDbContext db, HttpContext context, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(cmd.OrderNumber) || cmd.OrderNumber.Trim().Length > 50) return (IResult)Results.BadRequest(new { message = "Número da OP obrigatório (máximo 50 caracteres)." });
    if (string.IsNullOrWhiteSpace(cmd.ProductCode) || cmd.ProductCode.Trim().Length > 50) return (IResult)Results.BadRequest(new { message = "Código do produto obrigatório (máximo 50 caracteres)." });
    if (string.IsNullOrWhiteSpace(cmd.ProductDescription) || cmd.ProductDescription.Trim().Length > 200) return (IResult)Results.BadRequest(new { message = "Descrição do produto obrigatória (máximo 200 caracteres)." });
    if (cmd.ProductId == Guid.Empty) return (IResult)Results.BadRequest(new { message = "Identificador do produto inválido." });
    if (cmd.Quantity < 1 || cmd.Quantity > 100000) return (IResult)Results.BadRequest(new { message = "Quantidade inválida (deve ser entre 1 e 100000)." });
    if (cmd.Plan is { } plan && (plan.DateStart == default || plan.DateEnd < plan.DateStart
        || plan.ProjectWork is not ("PRT" or "PRL") || plan.PurchaseOrder?.Length > 100 || plan.Responsible?.Length > 100))
        return (IResult)Results.BadRequest(new { message = "Confira as datas, a obra e o responsável pelo planejamento da OP." });
    var relational = (TankFlowDbContext)db;
    await using var transaction = await relational.Database.BeginTransactionAsync(cancellationToken);
    if (await db.ProductionOrders.AnyAsync(x => x.OrderNumber.ToLower() == cmd.OrderNumber.Trim().ToLower(), cancellationToken))
        return (IResult)Results.Conflict(new { message = "Já existe uma OP com esse número." });
    var id = await m.Send(new CreateProductionOrderCommand(cmd.OrderNumber, cmd.ProductId, cmd.ProductCode,
        cmd.ProductDescription, cmd.Quantity, cmd.CustomerName), cancellationToken);
    if (cmd.Plan is { } selected)
    {
        var metaId = Guid.NewGuid().ToString();
        var parent = id.ToString();
        var payload = JsonSerializer.Serialize(new
        {
            id = metaId, parentId = parent, dateStart = selected.DateStart, dateEnd = selected.DateEnd,
            purchaseOrder = selected.PurchaseOrder, responsible = selected.Responsible, projectWork = selected.ProjectWork
        });
        var at = DateTime.UtcNow.ToString("O");
        await relational.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES ({metaId},'order-meta',{parent},{payload},{at})",
            cancellationToken);
    }
    await FloorEndpoints.Append(relational,id.ToString(),"OP aberta",(string)context.Items["TankFlowSessionUsername"]!,cmd.OrderNumber);
    if(cmd.Plan!=null) await FloorEndpoints.Append(relational,id.ToString(),"Planejamento inicial",(string)context.Items["TankFlowSessionUsername"]!,cmd.Plan.Responsible);
    await transaction.CommitAsync(cancellationToken);
    return (IResult)Results.Created($"/api/production-orders/{id}", new { Id = id });
});

app.MapGet("/api/production-orders", async (IApplicationDbContext db) =>
{
    var list = await db.ProductionOrders.AsNoTracking().Select(o => new
    {
        o.Id, o.OrderNumber, o.ProductCode, o.ProductDescription, o.CustomerName,
        o.Status, o.HoldReason, o.HoldNotes, o.ActualEndDate, Operations = o.Operations.Count
    }).ToListAsync();
    var metadata = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
    using (var scope = app.Services.CreateScope())
    {
        var conn = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>().Database.GetDbConnection();
        await conn.OpenAsync();
        await using var query = conn.CreateCommand();
        query.CommandText = "SELECT ParentId, Payload FROM TankFlowCustomRecords WHERE RecordType='order-meta' ORDER BY UpdatedAt DESC";
        await using var reader = await query.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var parent = reader.GetString(0);
            if (metadata.ContainsKey(parent)) continue;
            using var payload = JsonDocument.Parse(reader.GetString(1));
            metadata.Add(parent, payload.RootElement.Clone());
        }
    }
    var rows = new List<object>();
    foreach (var o in list)
    {
        var meta = metadata.GetValueOrDefault(o.Id.ToString());
        string? start = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateStart", out var ds) ? ds.GetString() : null;
        string? end = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateEnd", out var de) ? de.GetString() : null;
        string? po = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("purchaseOrder", out var porder) ? porder.GetString() : null;
        string? resp = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("responsible", out var rp) ? rp.GetString() : null;
        string? projectWork = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("projectWork", out var pw) ? pw.GetString() : null;
        rows.Add(new { o.Id, o.OrderNumber, o.ProductCode, o.ProductDescription, o.CustomerName, Status=o.Status.ToString(), HoldReason=o.HoldReason.ToString(), o.HoldNotes, o.Operations, o.ActualEndDate, DateStart=start, DateEnd=end, PurchaseOrder=po, Responsible=resp, ProjectWork=projectWork });
    }
    return Results.Ok(rows);
});

app.MapPatch("/api/production-orders/{id:guid}/planning", async (Guid id, OrderSchedulePatch input, TankFlowDbContext db, HttpContext context, CancellationToken ct) =>
{
    if (input.DateStart == default || input.DateEnd < input.DateStart ||
        input.PurchaseOrder?.Length > 100 || input.Responsible?.Length > 100 ||
        input.CustomerName?.Length > 200 || input.ProductDescription?.Length > 200 ||
        (input.ProductDescription is not null && string.IsNullOrWhiteSpace(input.ProductDescription)))
        return Results.BadRequest(new { message = "Confira as datas e use até 100 caracteres na OC e no responsável." });

    await using var transaction = await db.Database.BeginTransactionAsync(ct);
    var order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == id, ct);
    if (order is null) return Results.NotFound();
    if (order.Status is ProductionOrderStatus.Completed or ProductionOrderStatus.Cancelled)
        return Results.Conflict(new { message = "OP concluída ou cancelada: o planejamento não pode ser editado." });

    await using var cmd = db.Database.GetDbConnection().CreateCommand();
    cmd.Transaction = transaction.GetDbTransaction();
    var parent = id.ToString();
    DbAdd(cmd, "$parent", parent);
    cmd.CommandText = "SELECT Payload FROM TankFlowCustomRecords WHERE RecordType='archive-state' AND ParentId=$parent";
    await using (var states = await cmd.ExecuteReaderAsync(ct))
    {
        while (await states.ReadAsync(ct))
        {
            using var state = JsonDocument.Parse(states.GetString(0));
            if (state.RootElement.TryGetProperty("status", out var value) &&
                string.Equals(value.GetString(), "closed", StringComparison.OrdinalIgnoreCase))
                return Results.Conflict(new { message = "OP encerrada: edição bloqueada." });
        }
    }
    cmd.CommandText = "SELECT Id, Payload FROM TankFlowCustomRecords WHERE RecordType='order-meta' AND ParentId=$parent ORDER BY UpdatedAt DESC LIMIT 1";
    var metaId = Guid.NewGuid().ToString();
    var payload = new JsonObject();
    await using (var reader = await cmd.ExecuteReaderAsync(ct))
    {
        if (await reader.ReadAsync(ct))
        {
            metaId = reader.GetString(0);
            payload = JsonNode.Parse(reader.GetString(1))!.AsObject();
        }
    }
    var changes = new List<string>();
    void Change(string name, string? before, string? after)
    {
        if (after is not null && !string.Equals(before ?? "", after.Trim(), StringComparison.Ordinal))
            changes.Add($"{name}: {before ?? ""} → {after.Trim()}");
    }
    Change("Cliente", order.CustomerName, input.CustomerName);
    Change("Descrição", order.ProductDescription, input.ProductDescription);
    Change("Início previsto", payload["dateStart"]?.GetValue<string>(), input.DateStart.ToString("yyyy-MM-dd"));
    Change("Fim previsto", payload["dateEnd"]?.GetValue<string>(), input.DateEnd.ToString("yyyy-MM-dd"));
    Change("Ordem de compra", payload["purchaseOrder"]?.GetValue<string>(), input.PurchaseOrder);
    Change("Responsável", payload["responsible"]?.GetValue<string>(), input.Responsible);
    if (input.CustomerName is not null || input.ProductDescription is not null)
    {
        order.UpdateDescription(input.CustomerName, input.ProductDescription,
            context.Items["TankFlowSessionUsername"] as string ?? "unknown");
        await db.SaveChangesAsync(ct);
    }
    payload["id"] = metaId;
    payload["parentId"] = parent;
    payload["dateStart"] = input.DateStart.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    payload["dateEnd"] = input.DateEnd.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    if (input.PurchaseOrder is not null) payload["purchaseOrder"] = input.PurchaseOrder.Trim();
    if (input.Responsible is not null) payload["responsible"] = input.Responsible.Trim();
    var json = payload.ToJsonString();
    var at = DateTime.UtcNow.ToString("O");
    await db.Database.ExecuteSqlInterpolatedAsync(
        $"INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES ({metaId},'order-meta',{parent},{json},{at}) ON CONFLICT(Id) DO UPDATE SET Payload=excluded.Payload, UpdatedAt=excluded.UpdatedAt", ct);
    if (changes.Count > 0)
    {
        var auditId = Guid.NewGuid().ToString();
        var audit = JsonSerializer.Serialize(new { id = auditId, parentId = parent, action = "planejamento_alterado",
            detail = string.Join("; ", changes), user = context.Items["TankFlowSessionUsername"] as string ?? "unknown",
            role = context.Items["TankFlowSessionRole"] as string ?? "", at });
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES ({auditId},'audit-log',{parent},{audit},{at})", ct);
    }
    await transaction.CommitAsync(ct);
    return Results.NoContent();
});

app.MapGet("/api/production-orders/{id:guid}", async (Guid id, IApplicationDbContext db) =>
{
    var o = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (o is null) return Results.NotFound();
    var metadata = (await GetCustomRecords("order-meta", o.Id.ToString())).FirstOrDefault();
    return Results.Ok(new
    {
        o.Id, o.OrderNumber, o.ProductCode, o.ProductDescription, o.Quantity,
        Status = o.Status.ToString(), HoldReason = o.HoldReason.ToString(), o.HoldNotes,
        o.CustomerName, o.PlannedStartDate, o.PlannedEndDate, o.ActualStartDate, o.ActualEndDate,
        CustomMetadata = metadata.ValueKind == JsonValueKind.Undefined ? (JsonElement?)null : metadata,
        Operations = o.Operations.Select(op => new
        {
            op.Id, op.Sequence, op.WorkCenterCode, op.Description,
            Status = op.Status.ToString(), op.RequiresInspection, op.InspectionType,
            op.StandardHours, op.ActualHours, op.OperatorId
        }),
        Materials = o.MaterialIssues.Select(m => new { m.HeatNumber, m.Quantity, m.MaterialLotId })
    });
});

app.MapPost("/api/production-orders/{id:guid}/release", async (Guid id, IApplicationDbContext application,HttpContext context) =>
{
    var db=(TankFlowDbContext)application;
    var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (order is null) return Results.NotFound();
    var meta = (await GetCustomRecords("order-meta", id.ToString())).FirstOrDefault();
    var start = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateStart", out var ds) && DateTime.TryParse(ds.GetString(), out var parsedStart) ? parsedStart : DateTime.UtcNow;
    var end = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateEnd", out var de) && DateTime.TryParse(de.GetString(), out var parsedEnd) ? parsedEnd : start.AddDays(15);
    await using var tx=await db.Database.BeginTransactionAsync();
    order.Plan(start, end);
    order.Release((string)context.Items["TankFlowSessionUsername"]!);
    await db.SaveChangesAsync();
    await FloorEndpoints.Append(db,id.ToString(),"OP liberada",(string)context.Items["TankFlowSessionUsername"]!,null);
    await tx.CommitAsync();
    return Results.Ok(new { Message = "OP liberada", Status = order.Status.ToString() });
});

app.MapPost("/api/production-orders/{id:guid}/operations/{opId:guid}/start", async (Guid id, Guid opId, StartOperationCommand body, IMediator m, IApplicationDbContext application, HttpContext context) =>
{
    try {
        var db=(TankFlowDbContext)application;
        await using var tx=await db.Database.BeginTransactionAsync();
        if(await FloorEndpoints.Check(db,id,false) is {} denied) return denied;
        var order=await db.ProductionOrders.FirstAsync(o=>o.Id==id);
        var previousStart=order.ActualStartDate;
        await m.Send(body with { ProductionOrderId=id, OperationId=opId });
        var actor=(string)context.Items["TankFlowSessionUsername"]!;
        await FloorEndpoints.Append(db,id.ToString(),"Operação iniciada",actor,order.Operations.First(op=>op.Id==opId).Description,"start:"+opId);
        if(previousStart==null && order.ActualStartDate!=null) await FloorEndpoints.Append(db,id.ToString(),"Início da fabricação",actor,null,"fabrication-start");
        await tx.CommitAsync();
        return Results.Ok(new { Message = "Operação iniciada" }); }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

app.MapPost("/api/production-orders/{id:guid}/operations/{opId:guid}/complete", async (Guid id, Guid opId, CompleteOperationCommand body, IMediator m, IApplicationDbContext application, HttpContext context) =>
{
    if (body.ActualHours < 0 || body.ActualHours > 100000) return (IResult)Results.BadRequest(new { message = "Horas realizadas inválidas." });
    try {
        var db=(TankFlowDbContext)application;
        await using var tx=await db.Database.BeginTransactionAsync();
        if(await FloorEndpoints.Check(db,id,false) is {} denied) return denied;
        var order=await db.ProductionOrders.FirstAsync(o=>o.Id==id);
        var previousStart=order.ActualStartDate;
        await m.Send(body with { ProductionOrderId=id, OperationId=opId });
        var actor=(string)context.Items["TankFlowSessionUsername"]!;
        await FloorEndpoints.Append(db,id.ToString(),"Operação finalizada",actor,order.Operations.First(op=>op.Id==opId).Description,"finish:"+opId);
        if(previousStart==null && order.ActualStartDate!=null) await FloorEndpoints.Append(db,id.ToString(),"Início da fabricação",actor,null,"fabrication-start");
        await tx.CommitAsync();
        return Results.Ok(new { Message = "Operação concluída. Se requer inspeção, aguardando SGQ." }); }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

app.MapPost("/api/production-orders/{id:guid}/operations/{opId:guid}/reset-rework", async (Guid id, Guid opId, IApplicationDbContext db,HttpContext context) =>
{
    var relational=(TankFlowDbContext)db;
    await using var tx=await relational.Database.BeginTransactionAsync();
    var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (order is null) return Results.NotFound();

    var op = order.Operations.FirstOrDefault(o => o.Id == opId);
    if (op is null) return Results.NotFound();

    try
    {
        if (order.Status != ProductionOrderStatus.OnHold || op.Status != OperationStatus.InspectionFailed)
            return Results.Conflict(new { message = "Retrabalho só pode ser iniciado após falha de inspeção e OP em HOLD." });
        op.ResetForRework();
        if (order.Status == ProductionOrderStatus.OnHold)
            order.ReleaseFromHold((string)context.Items["TankFlowSessionUsername"]!, "Retomado para retrabalho via interface");
        await db.SaveChangesAsync();
        await FloorEndpoints.Append(relational,id.ToString(),"Liberada para retrabalho",(string)context.Items["TankFlowSessionUsername"]!,op.Description);
        await tx.CommitAsync();
        return Results.Ok(new { Message = "Operação pronta para retrabalho" });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
});


app.MapPost("/api/production-orders/{id:guid}/materials", async (Guid id, IssueMaterialCommand body, IMediator m, IApplicationDbContext application,HttpContext context) =>
{
    if (string.IsNullOrWhiteSpace(body.HeatNumber) || body.HeatNumber.Trim().Length > 100) return (IResult)Results.BadRequest(new { message = "Heat Number obrigatório (máximo 100 caracteres)." });
    if (body.Quantity <= 0 || body.Quantity > 1000000) return (IResult)Results.BadRequest(new { message = "Quantidade de material inválida." });
    try {
        var db=(TankFlowDbContext)application;
        await using var tx=await db.Database.BeginTransactionAsync();
        if(await FloorEndpoints.Check(db,id,false) is {} denied) return denied;
        var order=await db.ProductionOrders.FirstAsync(o=>o.Id==id);
        var before=order.MaterialIssues.Select(m=>m.Id).ToHashSet();
        await m.Send(body with { ProductionOrderId = id });
        var issue=order.MaterialIssues.Single(m=>!before.Contains(m.Id));
        await FloorEndpoints.Append(db,id.ToString(),"Material liberado",(string)context.Items["TankFlowSessionUsername"]!,issue.HeatNumber,"material:"+issue.Id);
        await tx.CommitAsync();
        return Results.Ok(new { Message = "Material baixado com Heat Number registrado" }); }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

app.MapPost("/api/production-orders/{id:guid}/archive-entry", async (Guid id, JsonElement body, IApplicationDbContext db, HttpContext context) =>
{
    if (context.Items["TankFlowSessionRole"] is not string role ||
        !(role.Equals("Admin", StringComparison.OrdinalIgnoreCase) || role.Equals("Administrador", StringComparison.OrdinalIgnoreCase)))
        return (IResult)Results.Json(new { message = "Acesso restrito ao Admin." }, statusCode: 403);
    if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("category", out var category) ||
        category.GetString() is not ("materials" or "lp" or "welding"))
        return (IResult)Results.BadRequest(new { message = "Categoria de arquivamento inválida." });
    var relational = (TankFlowDbContext)db;
    await using var transaction = await relational.Database.BeginTransactionAsync();
    if (!await db.ProductionOrders.AnyAsync(order => order.Id == id)) return (IResult)Results.NotFound();
    var states = await GetCustomRecords("archive-state", id.ToString());
    if (states.Any(st => st.TryGetProperty("status", out var value) && value.GetString() == "closed"))
        return (IResult)Results.Conflict(new { message = "OP encerrada: arquivamento bloqueado." });
    var payload = JsonNode.Parse(body.GetRawText())!.AsObject();
    var entryId = Guid.NewGuid().ToString();
    var parent = id.ToString();
    var now = DateTime.UtcNow.ToString("O");
    payload["id"] = entryId;
    payload["parentId"] = parent;
    var serialized = payload.ToJsonString();
    await relational.Database.ExecuteSqlInterpolatedAsync(
        $"INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES ({entryId},'archive-entry',{parent},{serialized},{now})");
    await SaveOrderArchiveState(relational, id, "archived");
    await transaction.CommitAsync();
    return (IResult)Results.Ok(new { id = entryId });
});

app.MapPost("/api/production-orders/{id:guid}/reopen", async (Guid id, IApplicationDbContext db,HttpContext context) =>
{
    var relational = (TankFlowDbContext)db;
    await using var transaction = await relational.Database.BeginTransactionAsync();
    var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (order is null) return Results.NotFound();
    try
    {
        order.ReopenForEditing((string)context.Items["TankFlowSessionUsername"]!);
        await db.SaveChangesAsync();
        await SaveOrderArchiveState(relational, id, "reopened");
        await FloorEndpoints.Append(relational,id.ToString(),"OP reaberta",(string)context.Items["TankFlowSessionUsername"]!,order.OrderNumber);
        await transaction.CommitAsync();
        return Results.Ok(new { Message = "OP reaberta", Status = order.Status.ToString() });
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(ex.Message); }
});

app.MapPost("/api/production-orders/{id:guid}/complete", async (Guid id, IApplicationDbContext db,HttpContext context) =>
{
    var relational = (TankFlowDbContext)db;
    await using var transaction = await relational.Database.BeginTransactionAsync();
    var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (order is null) return Results.NotFound();
    var processes = await GetCustomRecords("order-process", id.ToString());
    if (processes.Count == 0) return Results.BadRequest("Cadastre os processos de fabricação e conclua/aprove cada um antes de finalizar a OP.");
    if (processes.Any(p => !p.TryGetProperty("status", out var st) || st.GetString() != "Concluído" || !p.TryGetProperty("approval", out var ap) || ap.GetString() != "Aprovado"))
        return Results.BadRequest("Todos os processos devem estar concluídos e aprovados antes de finalizar a OP.");
    if (order.Status == ProductionOrderStatus.OnHold) return (IResult)Results.Conflict(new { message = "OP em HOLD: não é permitido concluir até que a qualidade libere o bloqueio." });
    try
    {
        order.CompleteByCustomProcesses((string)context.Items["TankFlowSessionUsername"]!);
        await db.SaveChangesAsync();
        await SaveOrderArchiveState(relational, id, "completed");
        await FloorEndpoints.Append(relational,id.ToString(),"OP concluída",(string)context.Items["TankFlowSessionUsername"]!,order.OrderNumber);
        await transaction.CommitAsync();
        return Results.Ok(new { Message = "OP concluída. Pode gerar Data Book." });
    }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

// ==================== SGQ ====================
// Consulta de inspeções para rastreabilidade por OP.
app.MapGet("/api/production-orders/{id:guid}/inspections", async (Guid id, IApplicationDbContext db) =>
{
    var list = await db.Inspections.Where(x => x.ProductionOrderId == id).OrderBy(x => x.InspectedAt).ToListAsync();
    return Results.Ok(list.Select(x => new { x.Id, x.InspectionNumber, x.ProductionOrderId, x.OperationId, x.InspectionType, Result = x.Result.ToString(), x.InspectorId, x.InspectedAt, x.Notes, x.FailureDescription }));
});


app.MapPost("/api/inspections", async (PerformInspectionCommand cmd, IMediator m, IApplicationDbContext db, HttpContext context) =>
{
    if (cmd.ProductionOrderId == Guid.Empty || string.IsNullOrWhiteSpace(cmd.InspectorId) || string.IsNullOrWhiteSpace(cmd.InspectionType)) return (IResult)Results.BadRequest(new { message = "OP, tipo de inspeção e inspetor são obrigatórios." });
    if (!await db.ProductionOrders.AnyAsync(o => o.Id == cmd.ProductionOrderId)) return (IResult)Results.BadRequest(new { message = "OP informada não existe." });
    if (cmd.OperationId.HasValue) { var orderForInspection = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == cmd.ProductionOrderId); if (orderForInspection is null || !orderForInspection.Operations.Any(o => o.Id == cmd.OperationId.Value)) return (IResult)Results.BadRequest(new { message = "Operação não pertence à OP informada." }); }
    if (!cmd.Passed && string.IsNullOrWhiteSpace(cmd.FailureDescription)) return (IResult)Results.BadRequest(new { message = "Descreva a falha da inspeção." });
    try
    {
        var id = await m.Send(cmd with { RecordedBy=(string)context.Items["TankFlowSessionUsername"]! });
        return (IResult)Results.Created($"/api/inspections/{id}", new { Id = id, Message = "Inspeção registrada. Integração PCP disparada." });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
});

// ==================== DATA BOOK ====================

// The package and the operational summary use the same attachment rules.
async Task<List<(string OrderId, string Category, string Name, string Stored)>> LoadDataBookFiles(Guid? orderId = null, bool includeUnavailable = false, int? limit=null, CancellationToken ct=default)
{
    using var scope = app.Services.CreateScope();
    var conn = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>().Database.GetDbConnection();
    await conn.OpenAsync(ct);
    await using var cmd = conn.CreateCommand();
    var directFilter = orderId.HasValue ? " AND a.ParentId=$id" : "";
    var linkedFilter = orderId.HasValue ? " AND r.ParentId=$id" : "";
    if (orderId.HasValue) DbAdd(cmd, "$id", orderId.Value.ToString());
    cmd.CommandText = """
        SELECT a.ParentId AS OrderId, a.Category, a.FileName, a.StoredName, a.UploadedAt, 0 AS SourcePriority
        FROM TankFlowAttachments a WHERE a.ParentType='databook-docs'
        """ + directFilter + """

        UNION ALL
        SELECT r.ParentId,
            CASE r.RecordType WHEN 'order-material' THEN 'certificados-materiais'
                WHEN 'order-welder' THEN 'eps-rqs-cqs-soldador' ELSE 'relatorio-lp' END,
            CASE WHEN r.RecordType='order-welder' THEN CONCAT(a.Category, ' - ', a.FileName) ELSE a.FileName END,
            a.StoredName, a.UploadedAt, 1
        FROM TankFlowAttachments a JOIN TankFlowCustomRecords r ON a.ParentId=r.Id
        WHERE ((r.RecordType='order-material' AND a.ParentType='material' AND a.Category='certificado')
           OR (r.RecordType='order-welder' AND a.ParentType='order-welder' AND UPPER(a.Category) IN ('EPS','RQPS','CQS'))
           OR (r.RecordType='lp-report' AND a.ParentType='lp-report'))
        """ + linkedFilter + " ORDER BY SourcePriority, UploadedAt, StoredName";
    if(limit.HasValue){cmd.CommandText+=" LIMIT $maximum";DbAdd(cmd,"$maximum",limit.Value+1);}
    int scanned=0;
    var uploads = TankFlowStorage.UploadsPath(app.Environment, app.Configuration);
    var files = new List<(string, string, string, string)>();
    await using var reader = await cmd.ExecuteReaderAsync(ct);
    while (await reader.ReadAsync(ct))
    {
        if(limit.HasValue && ++scanned>limit.Value)throw new AnalysisLimit();
        var stored = reader.GetString(3);
        if (includeUnavailable || (stored == Path.GetFileName(stored) && stored.IndexOfAny(['/', '\\', ':']) < 0 && File.Exists(Path.Combine(uploads, stored))))
            files.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), stored));
    }
    return files;
}

app.MapIntelligence(async ct=>(await LoadDataBookFiles(limit:10000,ct:ct)).ToLookup(f=>f.OrderId,f=>f.Category));
app.MapGet("/api/databook-documents/coverage", async () =>
{
    var files = await LoadDataBookFiles();
    return Results.Ok(files.GroupBy(f => f.OrderId, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.Select(f => f.Category.ToLowerInvariant()).Distinct().ToArray()));
});

// ==================== DATA BOOK DOCUMENTS ZIP ====================
app.MapGet("/api/databook-documents/{orderId:guid}/zip", async (Guid orderId, string? categories, DataBookFileAccess fileAccess, HttpContext context) => {
    using var scope=app.Services.CreateScope(); var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var order=await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==orderId); if(order is null)return (IResult)Results.NotFound("OP não encontrada.");
    var files = await LoadDataBookFiles(orderId, includeUnavailable: true);
    Stream? output = null;
    var handedOff = false;
    try
    {
        // Ordem padrão das categorias (labels em MAIÚSCULO)
        var allCategories=new (string key, string label)[]{
            ("indice","INDICE"),
            ("proposta-tecnica-comercial","PROPOSTA TECNICA COMERCIAL"),
            ("desenho-projeto","DESENHO DE PROJETO"),
            ("memorial-calculo","MEMORIAL DE CALCULO"),
            ("eps-rqs-cqs-soldador","EPS RQPS CQS DO SOLDADOR"),
            ("calibracao-maquina-solda","CALIBRACAO MAQUINA DE SOLDA"),
            ("certificados-materiais","CERTIFICADOS DE MATERIAIS"),
            ("consumiveis-solda","CERTIFICADO CONSUMIVEIS DE SOLDA"),
            ("relatorio-dimensional","RELATORIO DIMENSIONAL"),
            ("relatorio-lp","RELATORIO DE LP"),
            ("relatorio-hidrostatico","RELATORIO HIDROSTATICO"),
            ("relatorio-pneumatico","RELATORIO PNEUMATICO"),
            ("certificado-garantia","CERTIFICADO DE GARANTIA"),
            ("art-obra-servico","ART DE OBRA OU SERVICO"),
            ("art-projeto","ART DE PROJETO")
        };
        HashSet<string>? selected=null;
        if(!string.IsNullOrWhiteSpace(categories))
            selected=new HashSet<string>(categories.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries),StringComparer.OrdinalIgnoreCase);
        // Mantém ordem padrão e renumera apenas as selecionadas (ou todas se padrão)
        var folders=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        int n=0;
        foreach(var (key,label) in allCategories){
            if(selected!=null && !selected.Contains(key)) continue;
            folders[key]=$"{n:00} - {label}";
            n++;
        }
        var uploads=TankFlowStorage.UploadsPath(app.Environment, app.Configuration);
        var included = files.Where(file => folders.ContainsKey(file.Category)).ToList();
        var problems = new List<object>();
        bool ValidStoredName(string name) => !string.IsNullOrWhiteSpace(name) && name is not "." and not ".."
            && name == Path.GetFileName(name) && name.IndexOfAny(['/', '\\', ':', '\0']) < 0;
        string Reason(Exception ex) => ex switch
        {
            FileNotFoundException or DirectoryNotFoundException => "Anexo não encontrado",
            UnauthorizedAccessException => "Anexo inacessível",
            _ => "Anexo inacessível"
        };
        IResult Failure(string message) => Results.Json(new {
            message, orderNumber = order.OrderNumber, attachments = problems
        }, statusCode: StatusCodes.Status409Conflict);
        foreach (var file in included)
        {
            if (!ValidStoredName(file.Stored))
            {
                problems.Add(new { name = file.Name, reason = "Caminho do anexo inválido" });
                continue;
            }
            try
            {
                await using var source = fileAccess.OpenAttachment(Path.Combine(uploads, file.Stored));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                problems.Add(new { name = file.Name, reason = Reason(ex) });
            }
        }
        if (problems.Count != 0)
            return Failure("Não foi possível gerar o Data Book completo. Verifique os anexos indicados.");

        output = fileAccess.CreateTemporaryZip();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
        foreach(var folder in folders.Values)archive.CreateEntry(folder.TrimEnd('/')+"/");
        // Carimbo de geração do Data Book
        {
            var entry = archive.CreateEntry("LEIA-ME_GERACAO.txt", CompressionLevel.Optimal);
            await using (var sw = new StreamWriter(entry.Open()))
            {
                await sw.WriteLineAsync("TankFlow Data Book");
                await sw.WriteLineAsync($"OP: {order.OrderNumber}");
                await sw.WriteLineAsync($"Gerado em: {DateTime.Now:dd/MM/yyyy HH:mm}");
                await sw.WriteLineAsync($"Pastas incluídas: {folders.Count}");
                await sw.WriteLineAsync("Documento gerado automaticamente pelo TankFlow MES + QMS.");
            }
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in included)
        {
            var folder = folders[file.Category];
            var name = Path.GetFileName(file.Name);
            var rel = folder + "/" + name;
            var stem = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            var duplicateNumber = 2;
            while (!used.Add(rel)) { name = $"{stem} ({duplicateNumber++}){ext}"; rel = folder + "/" + name; }
            Stream source;
            try { source = fileAccess.OpenAttachment(Path.Combine(uploads, file.Stored)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                problems.Add(new { name = file.Name, reason = Reason(ex) });
                return Failure("Não foi possível gerar o Data Book completo. Verifique os anexos indicados.");
            }
            await using (source)
            {
                var entry = archive.CreateEntry(rel, CompressionLevel.Optimal);
                await using var dest = entry.Open();
                var buffer = new byte[81920];
                while (true)
                {
                    int count;
                    try { count = await source.ReadAsync(buffer, context.RequestAborted); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        problems.Add(new { name = file.Name, reason = "Falha na leitura do anexo" });
                        return Failure("Não foi possível gerar o Data Book completo. Verifique os anexos indicados.");
                    }
                    if (count == 0) break;
                    await dest.WriteAsync(buffer.AsMemory(0, count), context.RequestAborted);
                }
            }
        }
        }
        output.Position = 0;
        var safeOrder = string.Concat(order.OrderNumber.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_'));
        var result = Results.File(output, "application/zip", $"DataBook_OP_{safeOrder}.zip");
        handedOff = true;
        return result;
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        app.Logger.LogError(ex, "Falha na compactação do Data Book da OP {OrderId}.", orderId);
        return Results.Json(new { message = "Não foi possível gerar o Data Book completo. Falha na compactação.", orderNumber = order.OrderNumber },
            statusCode: StatusCodes.Status500InternalServerError);
    }
    finally
    {
        // A completed ZIP is handed to Results.File; failure paths must delete the temporary file.
        if (output is not null && !handedOff) await output.DisposeAsync();
    }
});

app.MapPost("/api/production-orders/{id:guid}/databook", async (Guid id, IMediator m, HttpContext context) =>
{
    var user = context.Items["TankFlowSessionUsername"] as string ?? "API-USER";
    var dataBookId = await m.Send(new GenerateDataBookCommand(id, user));
    return Results.Created($"/api/databooks/{dataBookId}", new { Id = dataBookId, Message = "Data Book gerado" });
});

app.MapGet("/api/databooks/{id:guid}", async (Guid id, IApplicationDbContext db) =>
{
    var dbk = await db.DataBooks.FirstOrDefaultAsync(x => x.Id == id);
    return dbk is null ? Results.NotFound() : Results.Ok(dbk);
});

// O PDF é gerado a partir do registro persistido, sem depender de arquivo no servidor.
app.MapGet("/api/databooks/{id:guid}/pdf", async (Guid id, IApplicationDbContext db) =>
{
    var dataBook = await db.DataBooks.FirstOrDefaultAsync(x => x.Id == id);
    if (dataBook is null) return (IResult)Results.NotFound();
    var safeOrder = string.Concat(dataBook.OrderNumber.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
    return Results.File(DataBookPdfService.Generate(dataBook), "application/pdf", $"DataBook_{safeOrder}.pdf");
});

app.MapGet("/api/production-orders/{orderId:guid}/databooks", async (Guid orderId, IApplicationDbContext db) =>
{
    var list = await db.DataBooks.Where(x => x.ProductionOrderId == orderId).OrderByDescending(x => x.GeneratedAt).ToListAsync();
    return Results.Ok(list.Select(d => new { d.Id, d.ProductionOrderId, d.OrderNumber, d.ProductCode, d.CustomerName, d.GeneratedAt, d.GeneratedBy, d.Status, d.FilePath, d.MaterialCertificates, d.WpsUsed, d.Welders, d.NdtReports, d.InspectionReports, d.HydrostaticTest, d.NonConformances }));
});

app.MapGet("/api/databooks", async (IApplicationDbContext db) =>
{
    var list = await db.DataBooks.ToListAsync();
    return Results.Ok(list.Select(d => new { d.Id, d.OrderNumber, d.ProductCode, d.Status, d.GeneratedAt, d.FilePath }));
});

// ==================== WELDING ====================
app.MapGet("/api/welding/wps", async (IApplicationDbContext db) =>
    Results.Ok(await db.WpsList.ToListAsync()));

app.MapGet("/api/welding/welders", async (IApplicationDbContext db) =>
    Results.Ok(await db.WelderQualifications.ToListAsync()));

app.MapPost("/api/welding/wps", async (WpsCreateDto dto, IApplicationDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.WpsNumber) || string.IsNullOrWhiteSpace(dto.Title) || string.IsNullOrWhiteSpace(dto.Process) || string.IsNullOrWhiteSpace(dto.BaseMaterialGroup) || string.IsNullOrWhiteSpace(dto.FillerMaterial) || string.IsNullOrWhiteSpace(dto.ThicknessRange) || string.IsNullOrWhiteSpace(dto.Position)) return (IResult)Results.BadRequest("Todos os campos principais da EPS/WPS são obrigatórios.");
    if (dto.WpsNumber.Trim().Length > 50 || dto.Title.Trim().Length > 200) return (IResult)Results.BadRequest("Número da WPS ou título excede o limite permitido.");
    var wps = Wps.Create(dto.WpsNumber.Trim(), dto.Title.Trim(), dto.Process, dto.BaseMaterialGroup,
        dto.FillerMaterial, dto.ThicknessRange, dto.Position);
    db.WpsList.Add(wps);
    await db.SaveChangesAsync();
    return (IResult)Results.Created($"/api/welding/wps/{wps.Id}", new { wps.Id });
});

app.MapDelete("/api/welding/welders/{id:guid}", async (Guid id, IApplicationDbContext db) => {
    var welder=await db.WelderQualifications.FirstOrDefaultAsync(x=>x.Id==id);
    if(welder is null)return (IResult)Results.NotFound();
    db.WelderQualifications.Remove(welder);
    await db.SaveChangesAsync();
    return (IResult)Results.NoContent();
});

app.MapPost("/api/welding/welders", async (WelderCreateDto dto, IApplicationDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.WelderId) || string.IsNullOrWhiteSpace(dto.WelderName) || string.IsNullOrWhiteSpace(dto.Process) || string.IsNullOrWhiteSpace(dto.Position) || string.IsNullOrWhiteSpace(dto.MaterialGroup) || string.IsNullOrWhiteSpace(dto.ThicknessRange)) return (IResult)Results.BadRequest("ID, nome, processo, posição, material e faixa de espessura são obrigatórios.");
    if (dto.QualificationDate == default || dto.ExpiryDate == default || dto.ExpiryDate < dto.QualificationDate) return (IResult)Results.BadRequest("Datas de qualificação inválidas: validade não pode anteceder a qualificação.");
    if (await db.WelderQualifications.AnyAsync(x => x.WelderId.ToLower() == dto.WelderId.Trim().ToLower())) return (IResult)Results.Conflict("Já existe um soldador com esse ID.");
    var w = WelderQualification.Create(dto.WelderId.Trim(), dto.WelderName.Trim(), dto.Process, dto.Position,
        dto.MaterialGroup, dto.ThicknessRange, dto.QualificationDate, dto.ExpiryDate, dto.CertificateNumber);
    db.WelderQualifications.Add(w);
    await db.SaveChangesAsync();
    return (IResult)Results.Created($"/api/welding/welders/{w.Id}", new { w.Id });
});

// ==================== MATERIALS ====================
app.MapGet("/api/materials", async (IApplicationDbContext db) =>
    Results.Ok(await db.Materials.ToListAsync()));

app.MapGet("/api/materials/lots", async (IApplicationDbContext db) =>
    Results.Ok(await db.MaterialLots.Select(l => new
    {
        l.Id, l.LotNumber, l.HeatNumber, l.Quantity, l.RemainingQuantity, l.SupplierName, l.Location
    }).ToListAsync()));

app.MapPost("/api/materials/lots", async (MaterialLotCreateDto dto, IApplicationDbContext db) =>
{
    if (dto.MaterialId == Guid.Empty || string.IsNullOrWhiteSpace(dto.LotNumber) || string.IsNullOrWhiteSpace(dto.HeatNumber) || dto.Quantity <= 0) return (IResult)Results.BadRequest("Material, lote, Heat Number e quantidade positiva são obrigatórios.");
    if (!await db.Materials.AnyAsync(m => m.Id == dto.MaterialId)) return (IResult)Results.BadRequest("Material informado não existe.");
    if (await db.MaterialLots.AnyAsync(l => l.LotNumber.ToLower() == dto.LotNumber.Trim().ToLower())) return (IResult)Results.Conflict("Já existe um lote com esse número.");
    var lot = MaterialLot.Create(dto.MaterialId, dto.LotNumber.Trim(), dto.HeatNumber.Trim(), dto.Quantity, dto.SupplierName);
    db.MaterialLots.Add(lot);
    await db.SaveChangesAsync();
    return (IResult)Results.Created($"/api/materials/lots/{lot.Id}", new { lot.Id, lot.HeatNumber });
});

// ==================== WORK CENTERS ====================
app.MapGet("/api/workcenters", async (IApplicationDbContext db) =>
    Results.Ok(await db.WorkCenters.ToListAsync()));

// ==================== DASHBOARD ====================
app.MapGet("/api/dashboard", async (IApplicationDbContext db) =>
{
    var counts = await db.ProductionOrders.GroupBy(o => 1)
        .Select(g => new { Total = g.Count(), Completed = g.Count(o => o.Status == ProductionOrderStatus.Completed) })
        .SingleOrDefaultAsync();
    return Results.Ok(new { Production = counts ?? new { Total = 0, Completed = 0 } });
});

// SPA fallback - serves the UI for any non-API route

// ==================== BACKUP SQLITE ====================
app.MapGet("/api/backup/database", async (HttpContext context, IWebHostEnvironment env, IConfiguration config) =>
{
    if (!TryAdminSession(context, tankFlowSessions, out _)) return (IResult)Results.Json(new { message = "Acesso restrito ao Admin." }, statusCode: 403);
    if (!string.Equals(config["Database:Provider"] ?? "Sqlite", "Sqlite", StringComparison.OrdinalIgnoreCase))
        return (IResult)Results.BadRequest("Backup nesta versão suporta SQLite.");
    var dbPath = TankFlowBackupEndpoints.DatabasePath(env, config);
    if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath)) return (IResult)Results.NotFound("Banco SQLite não encontrado.");
    var temporary = Path.Combine(Path.GetTempPath(), $"tankflow-export-{Guid.NewGuid():N}.db");
    try
    {
        await TankFlowBackupEndpoints.CreateDatabaseSnapshotAsync(dbPath, temporary);
        var bytes = await File.ReadAllBytesAsync(temporary);
        return (IResult)Results.File(bytes, "application/octet-stream", $"tankflow_backup_{DateTime.Now:yyyyMMdd_HHmmss}.db");
    }
    finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
});

app.MapPost("/api/backup/daily", async (HttpContext context, IWebHostEnvironment env, IConfiguration config) =>
{
    if (!config.GetValue("Backup:DailyEnabled", true)) return (IResult)Results.Ok(new { message = "Backup diário desativado pela configuração." });
    // Este endpoint é invocado no login; o middleware já exige sessão e perfil Admin.
    var folder = TankFlowBackupEndpoints.BackupFolder(env, config); Directory.CreateDirectory(folder);
    var dbPath = TankFlowBackupEndpoints.DatabasePath(env, config);
    if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath)) return (IResult)Results.NotFound("Banco SQLite não encontrado.");
    var stamp = DateTime.Now.ToString("yyyyMMdd");
    var dest = Path.Combine(folder, $"TankFlow_daily_{stamp}.zip");
    if (File.Exists(dest)) return (IResult)Results.Ok(new { message = "Backup diário já existe", file = Path.GetFileName(dest), missingAttachments = TankFlowBackupEndpoints.MissingAttachmentsInBackup(dest) });
    var uploads = TankFlowStorage.UploadsPath(env, config);
    var missingAttachments = await TankFlowBackupEndpoints.CreateBackupArchiveAsync(dbPath, uploads, dest);
    var actor=context.Items["TankFlowSessionUsername"] as string ?? "admin";
    await TankFlowBackupEndpoints.RecordAuditAsync(dbPath, actor, "daily_backup_created", (missingAttachments == 0 ? "Backup diário completo criado: " : "Backup diário com anexos ausentes ou não verificados: ") + Path.GetFileName(dest));
    var retention = Math.Clamp(config.GetValue("Backup:Retention", 30), 1, 1000);
    foreach (var old in Directory.GetFiles(folder, "TankFlow_daily_*.zip").OrderByDescending(File.GetLastWriteTimeUtc).Skip(retention)) { try { File.Delete(old); } catch { } }
    return (IResult)Results.Ok(new { message = missingAttachments == 0 ? "Backup diário banco + anexos criado" : "Backup diário criado com anexos ausentes ou não verificados", file = Path.GetFileName(dest), missingAttachments });
});

app.MapFallback("/api/{**path}", () => Results.NotFound(new { message = "Rota da API não encontrada." }));
app.MapFallbackToFile("index.html");




    }
}
