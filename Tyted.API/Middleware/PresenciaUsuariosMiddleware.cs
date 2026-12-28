#nullable enable
using System.Security.Claims;
using Tyted.API.Helpers;
using Tyted.API.Services;

namespace Tyted.API.Middleware;

/// <summary>
/// Registra actividad de usuarios autenticados en PresenciaUsuariosService sin
/// interferir ni lanzar excepciones hacia las peticiones del ERP.
/// </summary>
public class PresenciaUsuariosMiddleware
{
    private readonly RequestDelegate _next;

    public PresenciaUsuariosMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, PresenciaUsuariosService presencia)
    {
        try
        {
            var path = context.Request.Path.Value ?? string.Empty;
            if (context.User?.Identity?.IsAuthenticated == true && DebeRegistrarRuta(path))
            {
                var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? context.User.FindFirstValue("nameid")
                    ?? context.User.FindFirstValue("sub");
                var username = context.User.FindFirstValue(ClaimTypes.Name)
                    ?? context.User.Identity?.Name
                    ?? context.User.FindFirstValue("unique_name");
                var rol = context.User.FindFirstValue(ClaimTypes.Role)
                    ?? context.User.FindFirstValue("role");
                var ip = IpClienteHelper.ObtenerIpCliente(context);

                presencia.RegistrarActividadDesdeMiddleware(userId, username, rol, path, ip);
            }
        }
        catch
        {
            // El seguimiento de presencia es best-effort: nunca debe interrumpir un request real.
        }

        await _next(context);
    }

    private static bool DebeRegistrarRuta(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (!path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)) return false;
        if (path.StartsWith("/api/Sistema/heartbeat", StringComparison.OrdinalIgnoreCase)) return false;
        if (path.StartsWith("/api/Sistema/usuarios-activos", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
