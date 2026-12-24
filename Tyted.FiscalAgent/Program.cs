using Microsoft.Extensions.Options;
using Tyted.FiscalAgent.Models;
using Tyted.FiscalAgent.Services;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

builder.Host.UseWindowsService();

builder.Services.Configure<FiscalPrinterOptions>(
    builder.Configuration.GetSection(FiscalPrinterOptions.SectionName));

var fiscalOptions = builder.Configuration
    .GetSection(FiscalPrinterOptions.SectionName)
    .Get<FiscalPrinterOptions>() ?? new FiscalPrinterOptions();

var origenes = (fiscalOptions.OrigenesPermitidos is { Length: > 0 }
        ? fiscalOptions.OrigenesPermitidos
        : ["https://tyted.net", "http://localhost:5173"])
    .Where(o => !string.IsNullOrWhiteSpace(o))
    .ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy("FiscalAgentCors", policy =>
    {
        policy.WithOrigins(origenes)
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

builder.Services.AddSingleton<TfhkaSerialClient>();
builder.Services.AddControllers();

var app = builder.Build();

// Soporte PNA (Private Network Access) para peticiones HTTPS (https://tyted.net) -> http://localhost:5180
app.Use(async (context, next) =>
{
    Tyted.FiscalAgent.PnaMiddleware.ApplyPrivateNetworkAccessHeaders(context);
    await next();
});

app.UseCors("FiscalAgentCors");

app.Use(async (context, next) =>
{
    if (!HttpMethods.IsOptions(context.Request.Method)
        && context.Request.Path.StartsWithSegments("/api/fiscal"))
    {
        var opts = context.RequestServices.GetRequiredService<IOptions<FiscalPrinterOptions>>().Value;
        if (!string.IsNullOrWhiteSpace(opts.ApiKeyLocal))
        {
            var headerKey = context.Request.Headers["X-Fiscal-Key"].FirstOrDefault();
            if (!string.Equals(headerKey, opts.ApiKeyLocal, StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { ok = false, message = "Header X-Fiscal-Key inválido o ausente." });
                return;
            }
        }
    }
    await next();
});

app.MapControllers();
app.MapMethods("/api/fiscal/{**path}", ["OPTIONS"], () => Results.NoContent()).RequireCors("FiscalAgentCors");

app.Run();

namespace Tyted.FiscalAgent
{
    public static class PnaMiddleware
    {
        public static void ApplyPrivateNetworkAccessHeaders(HttpContext context)
        {
            if (string.Equals(
                    context.Request.Headers["Access-Control-Request-Private-Network"].FirstOrDefault(),
                    "true",
                    StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Access-Control-Allow-Private-Network"] = "true";
            }
        }
    }
}
