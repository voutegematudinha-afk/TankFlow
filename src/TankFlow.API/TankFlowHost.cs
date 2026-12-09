using System.Collections.Concurrent;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TankFlow.Application.Common.Interfaces;
using TankFlow.Application.Production.Commands;
using TankFlow.Infrastructure.Persistence;
using TankFlow.API.Endpoints;
using TankFlow.API.Services;
namespace TankFlow.API;

public static class TankFlowHost
{
    private static readonly SemaphoreSlim UserConfigurationGate = new(1, 1);
    private static readonly object ErrorLogGate = new();

    internal static void WriteCriticalError(string contentRoot, string operation, string? reference, Exception error)
    {
        // Store diagnostic metadata only: no request bodies, credentials, paths or exception text.
        try
        {
            var line = $"{DateTimeOffset.UtcNow:O} | {operation} | {reference ?? "-"} | {error.GetType().Name}{Environment.NewLine}";
            lock (ErrorLogGate) File.AppendAllText(Path.Combine(contentRoot, "tankflow-errors.log"), line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static async Task<WebApplication> BuildAsync(WebApplicationBuilder builder)
    {
        builder.Services.AddHttpClient<TankFlow.API.Intelligence.IIntentProvider,TankFlow.API.Intelligence.IndustrialIntentProvider>(client=>{
            client.BaseAddress=new Uri("http://127.0.0.1:11434/");
            client.Timeout=TimeSpan.FromSeconds(8);client.MaxResponseContentBufferSize=1024*1024;
        }).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false});
        builder.Services.AddSingleton<RestoreGate>();
        builder.Services.AddSingleton<DataBookFileAccess>();
        builder.Services.AddSingleton<DailyBackupService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<DailyBackupService>());

        builder.Services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();

        var dbProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
        var sqliteCs = builder.Configuration["Database:Sqlite"] ?? "Data Source=tankflow.db";
        var sqlServerCs = builder.Configuration["Database:SqlServer"] ?? "";
        builder.Services.AddDbContext<TankFlowDbContext>((sp, options) =>
        {
            if (string.Equals(dbProvider, "SqlServer", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(sqlServerCs))
                options.UseSqlServer(sqlServerCs);
            else
                options.UseSqlite(sqliteCs);
        });

        builder.Services.AddScoped<IApplicationDbContext>(sp =>
        {
            var options = sp.GetRequiredService<DbContextOptions<TankFlowDbContext>>();
            var dispatcher = sp.GetRequiredService<IDomainEventDispatcher>();
            return new TankFlowDbContext(options, dispatcher);
        });

        builder.Services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(typeof(CreateProductionOrderCommand).Assembly);
        });

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new() { Title = "TankFlow MES + QMS API", Version = typeof(TankFlowHost).Assembly.GetName().Version?.ToString(3) });
        });

        var app = builder.Build();

        // Uma restauração interrompida precisa ser revertida antes de aceitar requisições.
        await TankFlowBackupEndpoints.RecoverInterruptedRestoreAsync(app.Environment, app.Configuration);
        var restoreGate = app.Services.GetRequiredService<RestoreGate>();
        app.Use(async (context, next) =>
        {
            try { await next(); }
            catch (Exception ex) when (context.Request.Path.StartsWithSegments("/api")
                && !context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested
                && ex is not BadHttpRequestException)
            {
                app.Logger.LogError("Falha na API do TankFlow ({ErrorType}). Referência {TraceId}", ex.GetType().Name, context.TraceIdentifier);
                var route = (context.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint)?.RoutePattern.RawText ?? "API";
                WriteCriticalError(app.Environment.ContentRootPath, route, context.TraceIdentifier, ex);
                context.Response.Clear();
                await Results.Problem(title: "Não foi possível concluir a operação.",
                    detail: "Se o erro persistir, informe a referência ao suporte.",
                    extensions: new Dictionary<string, object?> { ["reference"] = context.TraceIdentifier })
                    .ExecuteAsync(context);
            }
        });
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api")) { await next(); return; }
            var isBackupOperation = HttpMethods.IsPost(context.Request.Method) &&
                (context.Request.Path.Equals("/api/backup/restore", StringComparison.OrdinalIgnoreCase) ||
                 context.Request.Path.Equals("/api/backup/create", StringComparison.OrdinalIgnoreCase) ||
                 context.Request.Path.Equals("/api/backup/daily", StringComparison.OrdinalIgnoreCase));
            using var lease = isBackupOperation
                ? await restoreGate.EnterWriteAsync(context.RequestAborted)
                : await restoreGate.EnterReadAsync(context.RequestAborted);
            if (restoreGate.Unavailable)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsync("Restauração incompleta. Reinicie o TankFlow para recuperar os dados.");
                return;
            }
            await next();
        });

        // User configuration is a read-modify-write file; serialize all changes, including legacy login migration.
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            var changingUsers = HttpMethods.IsPost(context.Request.Method) && path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase)
                || (HttpMethods.IsPost(context.Request.Method) && path.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase))
                || ((HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method) || HttpMethods.IsDelete(context.Request.Method))
                    && (path.StartsWithSegments("/api/admin/users") || path.Equals("/api/admin/backup-settings", StringComparison.OrdinalIgnoreCase)));
            if (!changingUsers) { await next(); return; }
            await UserConfigurationGate.WaitAsync(context.RequestAborted);
            try { await next(); }
            finally { UserConfigurationGate.Release(); }
        });

        // Sessões server-side, autorização por perfil e proteção de login.
        var tankFlowSessions = new ConcurrentDictionary<string, (string Username, string Role, DateTime ExpiresAt)>();
        var loginAttempts = new ConcurrentDictionary<string, (int Count, DateTime WindowStart)>();
        // The download cookie has no value outside this running process.
        var dataBookProtector = new EphemeralDataProtectionProvider().CreateProtector("TankFlow.DataBookDownload.v1");
        static string NormalizeRole(string role) => role.Trim().ToLowerInvariant() switch
        {
            "admin" or "administrador" or "administrator" => "Admin",
            "qualidade" or "quality" or "qa" or "qc" or "qms" or "quality manager" or "qualitymanager" or "quality control" or "qualitycontrol" or "quality assurance" or "qualityassurance" => "Qualidade",
            "operador" or "operator" or "producao" or "produção" => "Operador",
            "leitura" or "somente leitura" or "readonly" or "read-only" or "auditor" => "Somente leitura",
            _ => "Somente leitura"
        };
        static bool CanWriteRole(string role, string path, string method)
        {
            role = NormalizeRole(role); path = path.ToLowerInvariant();
            if(method=="POST" && path=="/api/intelligence/query")return true; // Authenticated read-only analysis, authorized per tool.
            if (role == "Admin") return true;
            if (path.StartsWith("/api/admin/")) return false;
            if (method == "POST" && path == "/api/auth/change-password") return true;
            if (path == "/api/custom-records/audit-log") return method == "POST" && role != "Somente leitura";
            if (path.StartsWith("/api/pending/"))
                return method == "POST" && ((role == "Operador" && path.StartsWith("/api/pending/order/"))
                    || (role == "Qualidade" && path.StartsWith("/api/pending/doc/")));
            if (role == "Qualidade") return path.StartsWith("/api/inspections") || path.StartsWith("/api/quality") || (path.StartsWith("/api/production-orders/") && path.EndsWith("/databook")) || path.StartsWith("/api/custom-records/inspection") || path.StartsWith("/api/custom-records/quality") || path.StartsWith("/api/custom-records/databook") || path.StartsWith("/api/custom-records/procedure") || path.StartsWith("/api/custom-records/lp-form") || path.StartsWith("/api/custom-records/lp-report") || path.StartsWith("/api/attachments/inspection") || path.StartsWith("/api/attachments/databook") || path.StartsWith("/api/attachments/procedure") || path.EndsWith("/reset-rework");
            if (role == "Operador") return method != "DELETE" && !path.EndsWith("/reset-rework") && (path == "/api/production-orders" || (path.StartsWith("/api/production-orders/") && !path.Contains("/databook")) || path.StartsWith("/api/custom-records/order-meta") || path.StartsWith("/api/custom-records/order-process") || path.StartsWith("/api/custom-records/order-labor") || path.StartsWith("/api/custom-records/order-material") || path.StartsWith("/api/custom-records/order-welder") || path.StartsWith("/api/custom-records/order-operation") || path.StartsWith("/api/custom-records/material-issue") || path.StartsWith("/api/attachments/floor-photo/") || path.StartsWith("/api/attachments/material") || path.StartsWith("/api/attachments/order-welder") || path.StartsWith("/api/attachments/lp-report") || path.StartsWith("/api/welding/welders"));
            return false;
        }
        app.Use(async (context, next) =>
        {
            var method = context.Request.Method.ToUpperInvariant();
            var isWrite = method is "POST" or "PUT" or "PATCH" or "DELETE";
            var path = context.Request.Path;
            if (path.StartsWithSegments("/api/auth/login") && method == "POST")
            {
                const int maxAttempts = 5;
                var window = TimeSpan.FromMinutes(15);
                var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                var now = DateTime.UtcNow;
                var attempts = loginAttempts.GetOrAdd(ip, _ => (0, now));
                if (now - attempts.WindowStart > window) { attempts = (0, now); loginAttempts[ip] = attempts; }
                if (attempts.Count >= maxAttempts)
                {
                    var retryAfter = Math.Max(1, (int)Math.Ceiling((attempts.WindowStart + window - now).TotalSeconds));
                    var minutes = (int)Math.Ceiling(retryAfter / 60.0);
                    context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    context.Response.Headers["Retry-After"] = retryAfter.ToString();
                    await context.Response.WriteAsJsonAsync(new { message = $"Muitas tentativas de login. Aguarde {minutes} min e tente novamente.", retryAfterSeconds = retryAfter });
                    return;
                }
                await next();
                // Só conta como tentativa falha quando as credenciais estavam erradas (401).
                if (context.Response.StatusCode == StatusCodes.Status200OK) loginAttempts.TryRemove(ip, out _);
                else if (context.Response.StatusCode == StatusCodes.Status401Unauthorized) loginAttempts[ip] = (attempts.Count + 1, attempts.WindowStart);
                return;
            }
            if (path.StartsWithSegments("/api/auth/logout") && method == "POST")
            {
                var logoutToken = context.Request.Headers["X-TankFlow-Session"].FirstOrDefault();
                if (string.IsNullOrWhiteSpace(logoutToken) || !tankFlowSessions.TryRemove(logoutToken, out _))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsync("Sessão inválida ou já encerrada.");
                    return;
                }
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                DataBookDownloadSession.Clear(context);
                return;
            }
            if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/auth/config-hint"))
            {
                var token = context.Request.Headers["X-TankFlow-Session"].FirstOrDefault();
                if (string.IsNullOrEmpty(token)) token = DataBookDownloadSession.Read(context.Request, dataBookProtector);
                if (string.IsNullOrWhiteSpace(token) || !tankFlowSessions.TryGetValue(token, out var session) || session.ExpiresAt <= DateTime.UtcNow)
                {
                    if (!string.IsNullOrWhiteSpace(token)) tankFlowSessions.TryRemove(token, out _);
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsync("Sessão inválida ou expirada. Faça login novamente.");
                    return;
                }
                context.Items["TankFlowSessionUsername"] = session.Username;
                context.Items["TankFlowSessionRole"] = session.Role;
                context.Items["TankFlowNormalizedRole"] = NormalizeRole(session.Role);
                if (isWrite && !CanWriteRole(session.Role, path.Value ?? "", method))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsync("Seu perfil não possui permissão para esta operação.");
                    return;
                }
            }
            await next();
        });

        // Anexos são entregues somente pela rota autenticada /api/attachments/file; nunca pelo diretório público.
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/uploads", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next();
        });
        app.UseDefaultFiles();
        app.UseStaticFiles();

        // Ensure DB + Seed
        using (var scope = app.Services.CreateScope())
        {
            var db = (TankFlowDbContext)scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            db.Database.EnsureCreated();
            db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS TankFlowCustomRecords (Id TEXT PRIMARY KEY, RecordType TEXT NOT NULL, ParentId TEXT NOT NULL, Payload TEXT NOT NULL, UpdatedAt TEXT NOT NULL)");
            db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS TankFlowAttachments (Id TEXT PRIMARY KEY, ParentType TEXT NOT NULL, ParentId TEXT NOT NULL, Category TEXT NOT NULL, FileName TEXT NOT NULL, StoredName TEXT NOT NULL, ContentType TEXT, UploadedAt TEXT NOT NULL)");
            if (db.Database.IsSqlite())
            {
                db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_CustomRecords_Type_Parent_Updated ON TankFlowCustomRecords (RecordType, ParentId, UpdatedAt DESC)");
                db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_Attachments_Type_Parent_Category ON TankFlowAttachments (ParentType, ParentId, Category)");
                var path = TankFlowBackupEndpoints.DatabasePath(app.Environment, app.Configuration);
                if (!string.IsNullOrWhiteSpace(path)) await SqliteSchemaUpgrader.ApplyAsync(path);
            }
            await DatabaseSeed.SeedAsync(db);
        }

        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        // Endpoints organizados em TankFlow.API/Endpoints
        app.MapTankFlowEndpoints(tankFlowSessions, dataBookProtector);
        app.MapTankFlowBackupEndpoints(tankFlowSessions);
        app.MapPoloQrEndpoints();
        app.MapFloor();
        app.MapPendingEndpoints();
        app.MapManagementMetrics();

        return app;
    }
}
