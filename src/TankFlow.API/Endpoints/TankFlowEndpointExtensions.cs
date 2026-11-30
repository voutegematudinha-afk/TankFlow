using System.Text;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using System.Data.Common;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MediatR;
using Microsoft.EntityFrameworkCore;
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
        ConcurrentDictionary<string, (string Username, string Role, DateTime ExpiresAt)> tankFlowSessions)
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
        .Select(u => new { Username = u["Username"] ?? "", Password = u["Password"] ?? "", Role = u["Role"] ?? "Admin" })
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

async Task SaveCustomRecord(string id, string type, string parentId, string payload)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    await db.Database.ExecuteSqlRawAsync("INSERT INTO TankFlowCustomRecords(Id,RecordType,ParentId,Payload,UpdatedAt) VALUES({0},{1},{2},{3},{4}) ON CONFLICT(Id) DO UPDATE SET RecordType=excluded.RecordType,ParentId=excluded.ParentId,Payload=excluded.Payload,UpdatedAt=excluded.UpdatedAt", id, type, parentId, payload, DateTime.UtcNow.ToString("O"));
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
    if(string.Equals(type,"order-material",StringComparison.OrdinalIgnoreCase)){
        if(string.IsNullOrWhiteSpace(ReadString("materialName"))) return (IResult)Results.BadRequest("Descrição do material é obrigatória.");
        if(string.IsNullOrWhiteSpace(ReadString("heatNumber"))) return (IResult)Results.BadRequest("Heat Number é obrigatório para rastreabilidade.");
    }
    var id=ReadString("id"); if(string.IsNullOrWhiteSpace(id)) id=Guid.NewGuid().ToString();
    var parent=ReadString("parentId") ?? "";
    // Equipamentos de calibração são registros independentes, não pertencem a uma OP encerrada.
    if(type!="archive-state" && type!="completed-hidden" && type!="databook-hidden" && type!="calibration-equipment" && type!="procedure" && type!="machine-category" && type!="equipment-category" && type!="lp-form" && !string.IsNullOrWhiteSpace(parent)){
        var states=await GetCustomRecords("archive-state",parent);
        if(states.Any(st=>st.TryGetProperty("status",out var status)&&string.Equals(status.GetString(),"closed",StringComparison.OrdinalIgnoreCase)))
            return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");
    }
    var payload=body.GetRawText();
    if(string.Equals(type,"audit-log",StringComparison.OrdinalIgnoreCase)){
        var actor=context.Items["TankFlowSessionUsername"] as string ?? "unknown";
        var actorRole=context.Items["TankFlowSessionRole"] as string ?? "";
        using var auditDoc=JsonDocument.Parse(payload); var root=auditDoc.RootElement;
        string ReadAudit(string key){foreach(var prop in root.EnumerateObject())if(string.Equals(prop.Name,key,StringComparison.OrdinalIgnoreCase))return prop.Value.ValueKind==JsonValueKind.String?prop.Value.GetString()??"":prop.Value.ToString();return "";}
        payload=JsonSerializer.Serialize(new { id, parentId=parent, action=ReadAudit("action"), detail=ReadAudit("detail"), user=actor, role=actorRole, at=DateTime.UtcNow.ToString("O") });
    }
    await SaveCustomRecord(id,type,parent,payload);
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
    var uploads = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath,"wwwroot"),"uploads");
    var fullPath = Path.GetFullPath(Path.Combine(uploads,storedName)); if (!fullPath.StartsWith(Path.GetFullPath(uploads)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) return (IResult)Results.BadRequest("Caminho inválido.");
    if (!File.Exists(fullPath)) return (IResult)Results.NotFound();
    return (IResult)Results.File(fullPath, contentType ?? "application/octet-stream", original, enableRangeProcessing:true);
});
app.MapGet("/api/attachments/{parentType}/{parentId}", async (string parentType,string parentId,string? category) => Results.Ok(await GetAttachmentRecords(parentType,parentId,category)));
app.MapDelete("/api/custom-records/{type}/{id}", async (string type, string id) => {
    if(!IsCustomRecordTypeAllowed(type)) return (IResult)Results.BadRequest("Tipo de registro não permitido.");
    using var scope=app.Services.CreateScope(); var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn=(DbConnection)db.Database.GetDbConnection(); if(conn.State!=System.Data.ConnectionState.Open) await conn.OpenAsync();
    string? parent=null;using(var lookup=conn.CreateCommand()){lookup.CommandText="SELECT ParentId FROM TankFlowCustomRecords WHERE RecordType=$type AND Id=$id";DbAdd(lookup, "$type",type);DbAdd(lookup, "$id",id);parent=(string?)await lookup.ExecuteScalarAsync();}if(parent!=null&&type!="archive-state"&&type!="section-hidden"){var states=await GetCustomRecords("archive-state",parent);if(states.Any(st=>st.TryGetProperty("status",out var status)&&status.GetString()=="closed"))return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");}
    using var cmd=conn.CreateCommand(); cmd.CommandText="DELETE FROM TankFlowCustomRecords WHERE RecordType=$type AND Id=$id"; DbAdd(cmd, "$type",type); DbAdd(cmd, "$id",id);
    var count=await cmd.ExecuteNonQueryAsync(); return count>0?(IResult)Results.NoContent():Results.NotFound();
});

app.MapDelete("/api/production-orders/{id:guid}", async (Guid id) => {
    using var scope=app.Services.CreateScope(); var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var order=await db.ProductionOrders.FirstOrDefaultAsync(x=>x.Id==id); if(order is null)return (IResult)Results.NotFound();
    var conn=(DbConnection)db.Database.GetDbConnection(); if(conn.State!=System.Data.ConnectionState.Open)await conn.OpenAsync();
    var childIds=new List<string>{id.ToString()}; using(var q=conn.CreateCommand()){q.CommandText="SELECT Id FROM TankFlowCustomRecords WHERE ParentId=$id";DbAdd(q, "$id",id.ToString());using var rd=await q.ExecuteReaderAsync();while(await rd.ReadAsync())childIds.Add(rd.GetString(0));}
    var stored=new List<string>(); foreach(var pid in childIds){using var q=conn.CreateCommand();q.CommandText="SELECT StoredName FROM TankFlowAttachments WHERE ParentId=$pid";DbAdd(q, "$pid",pid);using var rd=await q.ExecuteReaderAsync();while(await rd.ReadAsync())stored.Add(rd.GetString(0));}
    foreach(var pid in childIds){using var q=conn.CreateCommand();q.CommandText="DELETE FROM TankFlowAttachments WHERE ParentId=$pid; DELETE FROM TankFlowCustomRecords WHERE ParentId=$pid OR Id=$pid";DbAdd(q, "$pid",pid);await q.ExecuteNonQueryAsync();}
    var uploads=Path.Combine(app.Environment.WebRootPath??Path.Combine(app.Environment.ContentRootPath,"wwwroot"),"uploads");foreach(var file in stored){var path=Path.Combine(uploads,file);if(File.Exists(path))File.Delete(path);}
    db.ProductionOrders.Remove(order); await db.SaveChangesAsync(); return (IResult)Results.NoContent();
});

app.MapDelete("/api/attachments/{id}", async (string id, IApplicationDbContext db) => {
    using var scope=app.Services.CreateScope(); var scopedDb=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn=(DbConnection)scopedDb.Database.GetDbConnection(); if(conn.State!=System.Data.ConnectionState.Open) await conn.OpenAsync();
    string? stored=null; using(var find=conn.CreateCommand()){find.CommandText="SELECT StoredName FROM TankFlowAttachments WHERE Id=$id";DbAdd(find, "$id",id);stored=(string?)await find.ExecuteScalarAsync();}
    if(stored is null)return (IResult)Results.NotFound();string? parent=null;using(var lookup=conn.CreateCommand()){lookup.CommandText="SELECT ParentId FROM TankFlowAttachments WHERE Id=$id";DbAdd(lookup, "$id",id);parent=(string?)await lookup.ExecuteScalarAsync();}if(parent!=null){string orderParent=parent;using(var parentLookup=conn.CreateCommand()){parentLookup.CommandText="SELECT ParentId FROM TankFlowCustomRecords WHERE Id=$child";DbAdd(parentLookup, "$child",parent);var childParent=(string?)await parentLookup.ExecuteScalarAsync();if(!string.IsNullOrWhiteSpace(childParent))orderParent=childParent;}var states=await GetCustomRecords("archive-state",orderParent);if(states.Any(st=>st.TryGetProperty("status",out var status)&&status.GetString()=="closed"))return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");}
    await scopedDb.Database.ExecuteSqlRawAsync("DELETE FROM TankFlowAttachments WHERE Id={0}",id);
    var uploads=Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath,"wwwroot"),"uploads"); var filePath=Path.Combine(uploads,stored);
    if(File.Exists(filePath))File.Delete(filePath);
    return (IResult)Results.NoContent();
});
app.MapPost("/api/attachments/{parentType}/{parentId}/{category}", async (string parentType,string parentId,string category,IFormFile file) => {
    if(file is null || file.Length<=0) return (IResult)Results.BadRequest("Arquivo vazio.");
    if(file.Length>50*1024*1024) return (IResult)Results.BadRequest("Arquivo excede o limite de 50 MB.");
    var extension=Path.GetExtension(file.FileName).ToLowerInvariant();
    var allowedExtensions=new HashSet<string>(StringComparer.OrdinalIgnoreCase){".pdf",".jpg",".jpeg",".png",".webp",".gif",".bmp",".doc",".docx",".xls",".xlsx",".csv",".txt",".zip"};
    if(!allowedExtensions.Contains(extension)) return (IResult)Results.BadRequest("Tipo de arquivo não permitido.");
    using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();string orderParent=parentId;var conn=(DbConnection)db.Database.GetDbConnection();if(conn.State!=System.Data.ConnectionState.Open)await conn.OpenAsync();using(var parentLookup=conn.CreateCommand()){parentLookup.CommandText="SELECT ParentId FROM TankFlowCustomRecords WHERE Id=$child";DbAdd(parentLookup, "$child",parentId);var childParent=(string?)await parentLookup.ExecuteScalarAsync();if(!string.IsNullOrWhiteSpace(childParent))orderParent=childParent;}var states=await GetCustomRecords("archive-state",orderParent);if(states.Any(st=>st.TryGetProperty("status",out var status)&&status.GetString()=="closed"))return (IResult)Results.BadRequest("OP encerrada: edição bloqueada.");
    var uploads=Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath,"wwwroot"),"uploads"); Directory.CreateDirectory(uploads);
    var safeName=Path.GetFileName(file.FileName); var stored=Guid.NewGuid().ToString("N")+Path.GetExtension(safeName);
    await using(var fs=File.Create(Path.Combine(uploads,stored))) await file.CopyToAsync(fs);
    var id=Guid.NewGuid().ToString(); var now=DateTime.UtcNow.ToString("O");
    await db.Database.ExecuteSqlRawAsync("INSERT INTO TankFlowAttachments(Id,ParentType,ParentId,Category,FileName,StoredName,ContentType,UploadedAt) VALUES({0},{1},{2},{3},{4},{5},{6},{7})",id,parentType,parentId,category,safeName,stored,file.ContentType,now);
    return (IResult)Results.Ok(new { Id=id, FileName=safeName, Url="/api/attachments/file/"+stored });
}).DisableAntiforgery();

app.MapGet("/api/lp-reports", async () => Results.Ok(await GetCustomRecords("lp-report")));

// ==================== PCP ====================
app.MapPost("/api/production-orders", async (CreateProductionOrderCommand cmd, IMediator m, IApplicationDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(cmd.OrderNumber) || cmd.OrderNumber.Trim().Length > 50) return (IResult)Results.BadRequest(new { message = "Número da OP obrigatório (máximo 50 caracteres)." });
    if (string.IsNullOrWhiteSpace(cmd.ProductCode) || cmd.ProductCode.Trim().Length > 50) return (IResult)Results.BadRequest(new { message = "Código do produto obrigatório (máximo 50 caracteres)." });
    if (string.IsNullOrWhiteSpace(cmd.ProductDescription) || cmd.ProductDescription.Trim().Length > 200) return (IResult)Results.BadRequest(new { message = "Descrição do produto obrigatória (máximo 200 caracteres)." });
    if (cmd.ProductId == Guid.Empty) return (IResult)Results.BadRequest(new { message = "Identificador do produto inválido." });
    if (cmd.Quantity < 1 || cmd.Quantity > 100000) return (IResult)Results.BadRequest(new { message = "Quantidade inválida (deve ser entre 1 e 100000)." });
    if (await db.ProductionOrders.AnyAsync(x => x.OrderNumber.ToLower() == cmd.OrderNumber.Trim().ToLower())) return (IResult)Results.Conflict(new { message = "Já existe uma OP com esse número." });
    var id = await m.Send(cmd);
    return (IResult)Results.Created($"/api/production-orders/{id}", new { Id = id });
});

app.MapGet("/api/production-orders", async (IApplicationDbContext db) =>
{
    var list = await db.ProductionOrders.ToListAsync();
    var rows = new List<object>();
    foreach (var o in list)
    {
        var meta = (await GetCustomRecords("order-meta", o.Id.ToString())).FirstOrDefault();
        string? start = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateStart", out var ds) ? ds.GetString() : null;
        string? end = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateEnd", out var de) ? de.GetString() : null;
        string? po = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("purchaseOrder", out var porder) ? porder.GetString() : null;
        string? resp = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("responsible", out var rp) ? rp.GetString() : null;
        string? projectWork = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("projectWork", out var pw) ? pw.GetString() : null;
        rows.Add(new { o.Id, o.OrderNumber, o.ProductCode, o.ProductDescription, o.CustomerName, Status=o.Status.ToString(), HoldReason=o.HoldReason.ToString(), o.HoldNotes, Operations=o.Operations.Count, DateStart=start, DateEnd=end, PurchaseOrder=po, Responsible=resp, ProjectWork=projectWork });
    }
    return Results.Ok(rows);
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

app.MapPost("/api/production-orders/{id:guid}/release", async (Guid id, IApplicationDbContext db) =>
{
    var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (order is null) return Results.NotFound();
    var meta = (await GetCustomRecords("order-meta", id.ToString())).FirstOrDefault();
    var start = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateStart", out var ds) && DateTime.TryParse(ds.GetString(), out var parsedStart) ? parsedStart : DateTime.UtcNow;
    var end = meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("dateEnd", out var de) && DateTime.TryParse(de.GetString(), out var parsedEnd) ? parsedEnd : start.AddDays(15);
    order.Plan(start, end);
    order.Release("API-USER");
    await db.SaveChangesAsync();
    return Results.Ok(new { Message = "OP liberada", Status = order.Status.ToString() });
});

app.MapPost("/api/production-orders/{id:guid}/operations/{opId:guid}/start", async (Guid id, Guid opId, StartOperationCommand body, IMediator m) =>
{
    try { await m.Send(body with { ProductionOrderId = id, OperationId = opId }); return Results.Ok(new { Message = "Operação iniciada" }); }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

app.MapPost("/api/production-orders/{id:guid}/operations/{opId:guid}/complete", async (Guid id, Guid opId, CompleteOperationCommand body, IMediator m) =>
{
    if (body.ActualHours < 0 || body.ActualHours > 100000) return (IResult)Results.BadRequest(new { message = "Horas realizadas inválidas." });
    try { await m.Send(body with { ProductionOrderId = id, OperationId = opId }); return Results.Ok(new { Message = "Operação concluída. Se requer inspeção, aguardando SGQ." }); }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

app.MapPost("/api/production-orders/{id:guid}/operations/{opId:guid}/reset-rework", async (Guid id, Guid opId, IApplicationDbContext db) =>
{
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
            order.ReleaseFromHold("UI-REWORK", "Retomado para retrabalho via interface");
        await db.SaveChangesAsync();
        return Results.Ok(new { Message = "Operação pronta para retrabalho" });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
});


app.MapPost("/api/production-orders/{id:guid}/materials", async (Guid id, IssueMaterialCommand body, IMediator m) =>
{
    if (string.IsNullOrWhiteSpace(body.HeatNumber) || body.HeatNumber.Trim().Length > 100) return (IResult)Results.BadRequest(new { message = "Heat Number obrigatório (máximo 100 caracteres)." });
    if (body.Quantity <= 0 || body.Quantity > 1000000) return (IResult)Results.BadRequest(new { message = "Quantidade de material inválida." });
    try { await m.Send(body with { ProductionOrderId = id }); return Results.Ok(new { Message = "Material baixado com Heat Number registrado" }); }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

app.MapPost("/api/production-orders/{id:guid}/reopen", async (Guid id, IApplicationDbContext db) =>
{
    var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (order is null) return Results.NotFound();
    try { order.ReopenForEditing("UI-USER"); await db.SaveChangesAsync(); return Results.Ok(new { Message = "OP reaberta", Status = order.Status.ToString() }); }
    catch (InvalidOperationException ex) { return Results.BadRequest(ex.Message); }
});

app.MapPost("/api/production-orders/{id:guid}/complete", async (Guid id, IApplicationDbContext db) =>
{
    var order = await db.ProductionOrders.FirstOrDefaultAsync(x => x.Id == id);
    if (order is null) return Results.NotFound();
    var processes = await GetCustomRecords("order-process", id.ToString());
    if (processes.Count == 0) return Results.BadRequest("Cadastre os processos de fabricação e conclua/aprove cada um antes de finalizar a OP.");
    if (processes.Any(p => !p.TryGetProperty("status", out var st) || st.GetString() != "Concluído" || !p.TryGetProperty("approval", out var ap) || ap.GetString() != "Aprovado"))
        return Results.BadRequest("Todos os processos devem estar concluídos e aprovados antes de finalizar a OP.");
    if (order.Status == ProductionOrderStatus.OnHold) return (IResult)Results.Conflict(new { message = "OP em HOLD: não é permitido concluir até que a qualidade libere o bloqueio." });
    try { order.CompleteByCustomProcesses("UI-USER"); await db.SaveChangesAsync(); return Results.Ok(new { Message = "OP concluída. Pode gerar Data Book." }); }
    catch (InvalidOperationException ex) { return (IResult)Results.Conflict(new { message = ex.Message }); }
});

// ==================== SGQ ====================
// Consulta de inspeções para rastreabilidade por OP.
app.MapGet("/api/production-orders/{id:guid}/inspections", async (Guid id, IApplicationDbContext db) =>
{
    var list = await db.Inspections.Where(x => x.ProductionOrderId == id).OrderBy(x => x.InspectedAt).ToListAsync();
    return Results.Ok(list.Select(x => new { x.Id, x.InspectionNumber, x.ProductionOrderId, x.OperationId, x.InspectionType, Result = x.Result.ToString(), x.InspectorId, x.InspectedAt, x.Notes, x.FailureDescription }));
});


app.MapPost("/api/inspections", async (PerformInspectionCommand cmd, IMediator m, IApplicationDbContext db) =>
{
    if (cmd.ProductionOrderId == Guid.Empty || string.IsNullOrWhiteSpace(cmd.InspectorId) || string.IsNullOrWhiteSpace(cmd.InspectionType)) return (IResult)Results.BadRequest(new { message = "OP, tipo de inspeção e inspetor são obrigatórios." });
    if (!await db.ProductionOrders.AnyAsync(o => o.Id == cmd.ProductionOrderId)) return (IResult)Results.BadRequest(new { message = "OP informada não existe." });
    if (cmd.OperationId.HasValue) { var orderForInspection = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == cmd.ProductionOrderId); if (orderForInspection is null || !orderForInspection.Operations.Any(o => o.Id == cmd.OperationId.Value)) return (IResult)Results.BadRequest(new { message = "Operação não pertence à OP informada." }); }
    if (!cmd.Passed && string.IsNullOrWhiteSpace(cmd.FailureDescription)) return (IResult)Results.BadRequest(new { message = "Descreva a falha da inspeção." });
    try
    {
        var id = await m.Send(cmd);
        return (IResult)Results.Created($"/api/inspections/{id}", new { Id = id, Message = "Inspeção registrada. Integração PCP disparada." });
    }
    catch (InvalidOperationException ex) { return Results.Conflict(new { message = ex.Message }); }
});

// ==================== DATA BOOK ====================

// ==================== DATA BOOK DOCUMENTS ZIP ====================
app.MapGet("/api/databook-documents/{orderId:guid}/zip", async (Guid orderId, string? categories) => {
    using var scope=app.Services.CreateScope(); var db=scope.ServiceProvider.GetRequiredService<TankFlowDbContext>();
    var conn=(DbConnection)db.Database.GetDbConnection(); if(conn.State!=System.Data.ConnectionState.Open)await conn.OpenAsync();
    var order=await db.ProductionOrders.FirstOrDefaultAsync(x=>x.Id==orderId); if(order is null)return (IResult)Results.NotFound("OP não encontrada.");
    using var memory=new MemoryStream(); using(var archive=new ZipArchive(memory,ZipArchiveMode.Create,true)){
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

        var uploads=Path.Combine(app.Environment.WebRootPath??Path.Combine(app.Environment.ContentRootPath,"wwwroot"),"uploads");var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        async Task AddFile(string folder,string original,string stored){var filePath=Path.Combine(uploads,stored);if(!File.Exists(filePath))return;var name=Path.GetFileName(original);var rel=folder+"/"+name;var stem=Path.GetFileNameWithoutExtension(name);var ext=Path.GetExtension(name);var n=2;while(!used.Add(rel)){name=$"{stem} ({n++}){ext}";rel=folder+"/"+name;}var entry=archive.CreateEntry(rel,CompressionLevel.Optimal);await using var dest=entry.Open();await using var source=File.OpenRead(filePath);await source.CopyToAsync(dest);}
        // Documentos anexados diretamente na nova aba de Data Book.
        var docs=new List<(string category,string filename,string stored)>();using(var cmd=conn.CreateCommand()){cmd.CommandText="SELECT Category,FileName,StoredName FROM TankFlowAttachments WHERE ParentType=$pt AND ParentId=$pid ORDER BY UploadedAt";DbAdd(cmd, "$pt","databook-docs");DbAdd(cmd, "$pid",orderId.ToString());using var rd=await cmd.ExecuteReaderAsync();while(await rd.ReadAsync())docs.Add((rd.GetString(0),rd.GetString(1),rd.GetString(2)));}
        foreach(var d in docs){if(!folders.TryGetValue(d.category,out var mapped))continue;await AddFile(mapped,d.filename,d.stored);}
        // Certificados de materiais já cadastrados em Materiais da OP.
        var materialIds=new List<string>();using(var cmd=conn.CreateCommand()){cmd.CommandText="SELECT Id FROM TankFlowCustomRecords WHERE RecordType='order-material' AND ParentId=$pid";DbAdd(cmd, "$pid",orderId.ToString());using var rd=await cmd.ExecuteReaderAsync();while(await rd.ReadAsync())materialIds.Add(rd.GetString(0));}
        var materialFiles=new List<(string filename,string stored)>();foreach(var materialId in materialIds){using var cmd=conn.CreateCommand();cmd.CommandText="SELECT FileName,StoredName FROM TankFlowAttachments WHERE ParentType='material' AND ParentId=$pid AND Category='certificado' ORDER BY UploadedAt";DbAdd(cmd, "$pid",materialId);using var rd=await cmd.ExecuteReaderAsync();while(await rd.ReadAsync())materialFiles.Add((rd.GetString(0),rd.GetString(1)));}if(folders.ContainsKey("certificados-materiais"))foreach(var f in materialFiles)await AddFile(folders["certificados-materiais"],f.filename,f.stored);
        // EPS/RQPS/CQS dos soldadores vinculados à OP.
        var welderIds=new List<string>();using(var cmd=conn.CreateCommand()){cmd.CommandText="SELECT Id FROM TankFlowCustomRecords WHERE RecordType='order-welder' AND ParentId=$pid";DbAdd(cmd, "$pid",orderId.ToString());using var rd=await cmd.ExecuteReaderAsync();while(await rd.ReadAsync())welderIds.Add(rd.GetString(0));}
        var welderFiles=new List<(string category,string filename,string stored)>();foreach(var welderId in welderIds){using var cmd=conn.CreateCommand();cmd.CommandText="SELECT Category,FileName,StoredName FROM TankFlowAttachments WHERE ParentType='order-welder' AND ParentId=$pid ORDER BY UploadedAt";DbAdd(cmd, "$pid",welderId);using var rd=await cmd.ExecuteReaderAsync();while(await rd.ReadAsync()){var cat=rd.GetString(0);if(cat.Equals("EPS",StringComparison.OrdinalIgnoreCase)||cat.Equals("RQPS",StringComparison.OrdinalIgnoreCase)||cat.Equals("CQS",StringComparison.OrdinalIgnoreCase))welderFiles.Add((cat,rd.GetString(1),rd.GetString(2)));}}if(folders.ContainsKey("eps-rqs-cqs-soldador"))foreach(var f in welderFiles)await AddFile(folders["eps-rqs-cqs-soldador"],f.category+" - "+f.filename,f.stored);
        // Relatórios de LP e suas imagens anexadas.
        var lpIds=new List<string>();
        using(var cmd=conn.CreateCommand()){cmd.CommandText="SELECT Id FROM TankFlowCustomRecords WHERE RecordType='lp-report' AND ParentId=$pid";DbAdd(cmd, "$pid",orderId.ToString());using var rd=await cmd.ExecuteReaderAsync();while(await rd.ReadAsync())lpIds.Add(rd.GetString(0));}
        var lpFiles=new List<(string filename,string stored)>();foreach(var lpId in lpIds){using var cmd=conn.CreateCommand();cmd.CommandText="SELECT FileName,StoredName FROM TankFlowAttachments WHERE ParentType='lp-report' AND ParentId=$pid ORDER BY UploadedAt";DbAdd(cmd, "$pid",lpId);using var rd=await cmd.ExecuteReaderAsync();while(await rd.ReadAsync())lpFiles.Add((rd.GetString(0),rd.GetString(1)));}if(folders.ContainsKey("relatorio-lp"))foreach(var f in lpFiles)await AddFile(folders["relatorio-lp"],f.filename,f.stored);
    }
    memory.Position=0;var safeOrder=string.Concat(order.OrderNumber.Select(ch=>char.IsLetterOrDigit(ch)||ch=='-'||ch=='_'?ch:'_'));return Results.File(memory.ToArray(),"application/zip",$"DataBook_OP_{safeOrder}.zip");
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
    var orders = await db.ProductionOrders.ToListAsync();
    // Contagens de produção agora são calculadas no frontend
    // (mesma lógica das abas Ordens de Produção / OPs Concluídas, incluindo atrasadas)
    return Results.Ok(new
    {
        Production = new
        {
            Total = orders.Count,
            Completed = orders.Count(o => o.Status == ProductionOrderStatus.Completed)
        }
    });
});

// SPA fallback - serves the UI for any non-API route

// ==================== BACKUP SQLITE ====================
app.MapGet("/api/backup/database", async (HttpContext context, IWebHostEnvironment env) =>
{
    if (!TryAdminSession(context, tankFlowSessions, out _)) return (IResult)Results.Json(new { message = "Acesso restrito ao Admin." }, statusCode: 403);
    var candidates = new[]
    {
        Path.Combine(env.ContentRootPath, "tankflow.db"),
        Path.Combine(Directory.GetCurrentDirectory(), "tankflow.db"),
        Path.Combine(env.ContentRootPath, "bin", "Debug", "net9.0", "tankflow.db")
    };
    var dbPath = candidates.FirstOrDefault(File.Exists);
    if (dbPath is null)
        return (IResult)Results.NotFound("Arquivo tankflow.db não encontrado.");
    var bytes = await File.ReadAllBytesAsync(dbPath);
    var name = $"tankflow_backup_{DateTime.Now:yyyyMMdd_HHmmss}.db";
    return (IResult)Results.File(bytes, "application/octet-stream", name);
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
    if (File.Exists(dest)) return (IResult)Results.Ok(new { message = "Backup diário já existe", file = Path.GetFileName(dest) });
    var uploads = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "uploads");
    await TankFlowBackupEndpoints.CreateBackupArchiveAsync(dbPath, uploads, dest);
    var actor=context.Items["TankFlowSessionUsername"] as string ?? "admin";
    await TankFlowBackupEndpoints.RecordAuditAsync(dbPath, actor, "daily_backup_created", "Backup automático diário completo criado: " + Path.GetFileName(dest));
    var retention = Math.Clamp(config.GetValue("Backup:Retention", 30), 1, 1000);
    foreach (var old in Directory.GetFiles(folder, "TankFlow_daily_*.zip").OrderByDescending(File.GetLastWriteTimeUtc).Skip(retention)) { try { File.Delete(old); } catch { } }
    return (IResult)Results.Ok(new { message = "Backup diário banco + anexos criado", file = Path.GetFileName(dest) });
});

app.MapFallbackToFile("index.html");




    }
}
