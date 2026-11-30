using TankFlow.API;

var app = await TankFlowHost.BuildAsync(WebApplication.CreateBuilder(args));
await app.RunAsync();

// Permite testes de integração com o mesmo pipeline HTTP da aplicação.
public partial class Program { }
