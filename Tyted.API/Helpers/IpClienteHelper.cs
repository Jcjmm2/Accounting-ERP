#nullable enable
using Microsoft.AspNetCore.Http;

namespace Tyted.API.Helpers;

/// <summary>
/// Resuelve la IP real del cliente detrás de nginx / Cloudflare / Coolify
/// usando el mismo criterio de precedencia que el rate limiter en Program.cs.
/// </summary>
public static class IpClienteHelper
{
    public static string ObtenerIpCliente(HttpContext? ctx)
    {
        if (ctx == null) return "desconocida";

        var realIp = ctx.Request.Headers["X-Real-IP"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(realIp))
            return realIp.Trim();

        var cfIp = ctx.Request.Headers["CF-Connecting-IP"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(cfIp))
            return cfIp.Split(',')[0].Trim();

        var forwarded = ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
            return forwarded.Split(',')[0].Trim();

        return ctx.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
    }
}
