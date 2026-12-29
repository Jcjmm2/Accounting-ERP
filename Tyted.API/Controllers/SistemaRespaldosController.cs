#nullable enable
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Services;

namespace Tyted.API.Controllers;

public sealed class DescargaRespaldoRequestDto
{
    public string Archivo { get; set; } = string.Empty;
    public string Clave { get; set; } = string.Empty;
}

[Route("api/Sistema/respaldos")]
[ApiController]
[Authorize(Roles = "AdministradorSistema")]
public class SistemaRespaldosController : ControllerBase
{
    private readonly IRespaldosBdService _respaldos;
    private readonly TytedContext _context;
    private readonly ILogger<SistemaRespaldosController> _logger;

    public SistemaRespaldosController(
        IRespaldosBdService respaldos,
        TytedContext context,
        ILogger<SistemaRespaldosController> logger)
    {
        _respaldos = respaldos;
        _context = context;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> GetResumen(CancellationToken ct)
    {
        var resumen = await _respaldos.ObtenerResumenYListadoAsync(ct);
        return Ok(resumen);
    }

    [HttpGet("estado")]
    public async Task<IActionResult> GetEstado(CancellationToken ct)
    {
        var estado = await _respaldos.ObtenerEstadoAsync(ct);
        return Ok(estado);
    }

    [HttpPost("ejecutar")]
    public async Task<IActionResult> EjecutarRespaldo(CancellationToken ct)
    {
        var username = User.FindFirstValue(ClaimTypes.Name)
            ?? User.FindFirstValue("unique_name")
            ?? "AdministradorSistema";

        var ip = IpClienteHelper.ObtenerIpCliente(HttpContext);
        var res = await _respaldos.DispararRespaldoManualAsync(username, ct);

        if (res.Ok)
        {
            _logger.LogInformation(
                "AUDITORIA_RESPALDOS: Usuario {User} disparó respaldo manual desde IP {IP}.",
                username, ip);
        }

        return StatusCode(res.StatusCode, new
        {
            res.Ok,
            res.Estado,
            res.SolicitadoPor,
            res.FechaUtc,
            res.Message
        });
    }

    [HttpPost("descargar-r2")]
    public async Task<IActionResult> DescargarR2([FromBody] DescargaRespaldoRequestDto? dto, CancellationToken ct)
    {
        if (dto == null || !_respaldos.EsNombreArchivoValido(dto.Archivo))
            return BadRequest(new { message = "Nombre de archivo de respaldo inválido." });

        var authResult = await ValidarClaveAdministradorAsync(dto.Clave, ct);
        if (authResult.ErrorResult != null)
            return authResult.ErrorResult;

        var archivoLimpio = dto.Archivo.Trim();
        try
        {
            var url = await _respaldos.GenerarDescargaR2Async(archivoLimpio, ct);
            var ip = IpClienteHelper.ObtenerIpCliente(HttpContext);
            _logger.LogInformation(
                "AUDITORIA_RESPALDOS: Usuario {User} (#{UserId}) generó URL de descarga R2 para '{Archivo}' desde IP {IP}.",
                authResult.Username, authResult.UserId, archivoLimpio, ip);

            return Ok(new
            {
                url,
                expiraEnSegundos = 180,
                archivo = archivoLimpio
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("descargar-local")]
    public async Task<IActionResult> DescargarLocal([FromBody] DescargaRespaldoRequestDto? dto, CancellationToken ct)
    {
        if (dto == null || !_respaldos.EsNombreArchivoValido(dto.Archivo))
            return BadRequest(new { message = "Nombre de archivo de respaldo inválido." });

        var authResult = await ValidarClaveAdministradorAsync(dto.Clave, ct);
        if (authResult.ErrorResult != null)
            return authResult.ErrorResult;

        var archivoLimpio = dto.Archivo.Trim();
        try
        {
            var stream = _respaldos.AbrirStreamLocal(archivoLimpio);
            var ip = IpClienteHelper.ObtenerIpCliente(HttpContext);
            _logger.LogInformation(
                "AUDITORIA_RESPALDOS: Usuario {User} (#{UserId}) descargó respaldo local '{Archivo}' desde IP {IP}.",
                authResult.Username, authResult.UserId, archivoLimpio, ip);

            return File(stream, "application/gzip", archivoLimpio, enableRangeProcessing: false);
        }
        catch (FileNotFoundException)
        {
            return NotFound(new { message = $"El archivo local '{archivoLimpio}' ya no existe o fue rotado." });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private async Task<(int UserId, string Username, IActionResult? ErrorResult)> ValidarClaveAdministradorAsync(
        string? clave,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(clave))
            return (0, string.Empty, Unauthorized(new { message = "Debe confirmar su contraseña para descargar respaldos." }));

        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var usernameClaim = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue("unique_name");

        Models.Usuario? usuario = null;
        if (int.TryParse(userIdStr, out var userId) && userId > 0)
        {
            usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId && u.Activo, ct);
        }
        else if (!string.IsNullOrWhiteSpace(usernameClaim))
        {
            var uNorm = usernameClaim.Trim().ToLowerInvariant();
            usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username.ToLower() == uNorm && u.Activo, ct);
        }

        if (usuario == null || string.IsNullOrEmpty(usuario.PasswordHash))
            return (0, string.Empty, Unauthorized(new { message = "Credenciales inválidas." }));

        if (!string.Equals(usuario.Rol?.Trim(), "AdministradorSistema", StringComparison.OrdinalIgnoreCase))
            return (0, string.Empty, StatusCode(StatusCodes.Status403Forbidden, new { message = "Solo AdministradorSistema puede descargar respaldos." }));

        bool claveOk;
        try
        {
            claveOk = BCrypt.Net.BCrypt.Verify(clave, usuario.PasswordHash);
        }
        catch
        {
            claveOk = false;
        }

        if (!claveOk)
            return (0, string.Empty, Unauthorized(new { message = "Contraseña incorrecta." }));

        return (usuario.Id, usuario.Username, null);
    }
}
