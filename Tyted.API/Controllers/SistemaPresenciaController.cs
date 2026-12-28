#nullable enable
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Services;

namespace Tyted.API.Controllers;

[Route("api/Sistema")]
[ApiController]
[Authorize]
public class SistemaPresenciaController : ControllerBase
{
    private readonly PresenciaUsuariosService _presencia;
    private readonly TytedContext _context;

    public SistemaPresenciaController(PresenciaUsuariosService presencia, TytedContext context)
    {
        _presencia = presencia;
        _context = context;
    }

    [HttpPost("heartbeat")]
    public IActionResult Heartbeat([FromBody] HeartbeatRequestDto? dto)
    {
        var (userId, username, rol) = LeerClaimsUsuario();
        var ip = IpClienteHelper.ObtenerIpCliente(HttpContext);

        _presencia.RegistrarHeartbeat(
            userId,
            username,
            rol,
            dto?.EmpresaId,
            dto?.EmpresaNombre,
            dto?.ModuloActual,
            ip);

        var mant = _presencia.ObtenerAvisoMantenimiento();
        return Ok(new
        {
            ok = true,
            mantenimiento = new
            {
                activo = mant.Activo,
                mensaje = mant.Mensaje,
                activadoPor = mant.ActivadoPor,
                activadoUtc = mant.ActivadoUtc
            }
        });
    }

    [HttpGet("usuarios-activos")]
    [Authorize(Roles = "AdministradorSistema")]
    public async Task<IActionResult> GetUsuariosActivos([FromQuery] int ventanaMinutos = 5)
    {
        var ventana = Math.Clamp(ventanaMinutos, 1, 60);
        var (userIdActual, usernameActual, _) = LeerClaimsUsuario();
        var ahoraUtc = _presencia.AhoraUtc();

        var todasActivas = _presencia.ObtenerActivos(ventana);
        var claveActual = PresenciaUsuariosService.ResolverClave(userIdActual, usernameActual);

        var sesiones = todasActivas.Select(s =>
        {
            var claveSesion = PresenciaUsuariosService.ResolverClave(s.UserId, s.Username);
            var esActual = !string.IsNullOrEmpty(claveActual)
                && string.Equals(claveSesion, claveActual, StringComparison.OrdinalIgnoreCase);
            var segs = Math.Max(0, (int)Math.Round((ahoraUtc - s.UltimaActividadUtc).TotalSeconds));
            return new
            {
                userId = s.UserId,
                username = s.Username,
                rol = s.Rol,
                empresaId = s.EmpresaId,
                empresaNombre = s.EmpresaNombre,
                moduloActual = s.ModuloActual,
                ultimaRutaApi = s.UltimaRutaApi,
                ip = s.Ip,
                ultimaActividadUtc = s.UltimaActividadUtc,
                segundosInactivo = segs,
                esUsuarioActual = esActual
            };
        }).ToList();

        var totalOtrosActivos = sesiones.Count(s => !s.esUsuarioActual);

        var empresasNombres = await _context.Empresa
            .AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => !string.IsNullOrWhiteSpace(e.RazonSocial) ? e.RazonSocial : $"Empresa #{e.Id}");

        var cajasRaw = await _context.CajaSesiones
            .AsNoTracking()
            .Where(c => c.IsAbierta)
            .OrderBy(c => c.FechaApertura)
            .ToListAsync();

        var ahoraLocal = DateTime.Now;
        var cajasAbiertas = cajasRaw.Select(c => new
        {
            id = c.Id,
            empresaId = c.EmpresaId,
            empresaNombre = empresasNombres.TryGetValue(c.EmpresaId, out var nom) ? nom : $"Empresa #{c.EmpresaId}",
            usuario = c.Usuario,
            fechaApertura = c.FechaApertura,
            minutosAbierta = Math.Max(0, (int)Math.Round((ahoraLocal - c.FechaApertura).TotalMinutes))
        }).ToList();

        var ultimaVentaFecha = await _context.Ventas
            .AsNoTracking()
            .OrderByDescending(v => v.FechaVenta)
            .Select(v => (DateTime?)v.FechaVenta)
            .FirstOrDefaultAsync();

        int? minutosDesdeUltimaVenta = ultimaVentaFecha.HasValue
            ? Math.Max(0, (int)Math.Round((FechaVenezuelaHelper.AhoraVenezuela() - ultimaVentaFecha.Value).TotalMinutes))
            : null;

        var mant = _presencia.ObtenerAvisoMantenimiento();

        return Ok(new
        {
            seguroParaDeploy = totalOtrosActivos == 0,
            totalOtrosActivos,
            ventanaMinutos = ventana,
            sesiones,
            cajasAbiertas,
            minutosDesdeUltimaVenta,
            mantenimiento = new
            {
                activo = mant.Activo,
                mensaje = mant.Mensaje,
                activadoPor = mant.ActivadoPor,
                activadoUtc = mant.ActivadoUtc
            }
        });
    }

    [HttpPost("aviso-mantenimiento")]
    [Authorize(Roles = "AdministradorSistema")]
    public IActionResult ConfigurarAvisoMantenimiento([FromBody] AvisoMantenimientoRequestDto? dto)
    {
        var (_, username, _) = LeerClaimsUsuario();
        var mant = _presencia.ConfigurarAvisoMantenimiento(
            dto?.Activo ?? false,
            dto?.Mensaje,
            username);

        return Ok(new
        {
            ok = true,
            mantenimiento = new
            {
                activo = mant.Activo,
                mensaje = mant.Mensaje,
                activadoPor = mant.ActivadoPor,
                activadoUtc = mant.ActivadoUtc
            }
        });
    }

    private (string? UserId, string? Username, string? Rol) LeerClaimsUsuario()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("nameid")
            ?? User.FindFirstValue("sub");
        var username = User.FindFirstValue(ClaimTypes.Name)
            ?? User.Identity?.Name
            ?? User.FindFirstValue("unique_name");
        var rol = User.FindFirstValue(ClaimTypes.Role)
            ?? User.FindFirstValue("role");
        return (userId, username, rol);
    }
}

public sealed class HeartbeatRequestDto
{
    public int? EmpresaId { get; set; }
    public string? EmpresaNombre { get; set; }
    public string? ModuloActual { get; set; }
}

public sealed class AvisoMantenimientoRequestDto
{
    public bool Activo { get; set; }
    public string? Mensaje { get; set; }
}
