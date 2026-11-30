namespace TankFlow.API.Services;

internal static class TankFlowStorage
{
    public static string UploadsPath(IWebHostEnvironment environment, IConfiguration configuration)
    {
        var configured = configuration["Storage:UploadsPath"];
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "uploads")
            : Path.GetFullPath(configured, environment.ContentRootPath);
    }
}
