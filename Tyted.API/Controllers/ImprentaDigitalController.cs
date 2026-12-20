#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;
using Tyted.API.Services.ImprentaDigital;

namespace Tyted.API.Controllers;

public class EnviarCorreoDigitalDto
{
    public List<string>? Correos { get; set; }
}

public class GuardarConfigImprentaDigitalDto
{
    public int EmpresaId { get; set; }
    public string Proveedor { get; set; } = "TFHKA";
    public string Ambiente { get; set; } = "DEMO";
    public string? UsuarioApi { get; set; }
    /// <summary>Solo enviar cuando se desea registrar o reemplazar la contraseña API.</summary>
    public string? ClaveApi { get; set; }
    public string? Serie { get; set; }
    public string? Sucursal { get; set; }
    public string TipoDeVentaDefecto { get; set; } = "Interna";
    public string CodigoMonedaFiscal { get; set; } = "VES";
    public string FormatoIdComprador { get; set; } = "CON_GUION_DV";
    public string ModoTercerosDigital { get; set; } = "UNIFICADA_INFO_ADICIONAL";
    public bool NotificarCorreoAuto { get; set; } = true;
    public string ModoAsignacionControl { get; set; } = "AUTOMATICA";
    public string? RangoPreasignadoDesde { get; set; }
    public string? RangoPreasignadoHasta { get; set; }
    public bool Activa { get; set; } = false;
}

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class ImprentaDigitalController : ControllerBase
{
    private static readonly string[] ProveedoresValidos = ["TFHKA"];
    private static readonly string[] AmbientesValidos = ["DEMO", "PRODUCCION"];
    private static readonly string[] MonedasValidas = ["VES", "VED", "BsD"];
    private static readonly string[] FormatosIdValidos = ["CON_GUION_DV", "SIN_GUION"];
    private static readonly string[] ModosTercerosValidos = ["UNIFICADA_INFO_ADICIONAL", "SEPARAR_POR_TERCERO"];
    private static readonly string[] ModosControlValidos = ["AUTOMATICA", "PREASIGNACION"];

    private readonly TytedContext _context;
    private readonly EmpresaAccessService _access;
    private readonly TfhkaImprentaProvider _tfhkaProvider;
    private readonly ImprentaDigitalService _imprentaService;

    public ImprentaDigitalController(
        TytedContext context,
        EmpresaAccessService access,
        TfhkaImprentaProvider tfhkaProvider,
        ImprentaDigitalService? imprentaService = null)
    {
        _context = context;
        _access = access;
        _tfhkaProvider = tfhkaProvider;
        _imprentaService = imprentaService ?? new ImprentaDigitalService(context, tfhkaProvider, NullLogger<ImprentaDigitalService>.Instance);
    }

    [HttpGet("config")]
    public async Task<IActionResult> GetConfig([FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio." });

        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa");

        var cfg = await _context.ConfiguracionesImprentaDigital
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId);

        if (cfg == null)
        {
            return Ok(new
            {
                empresaId,
                proveedor = "TFHKA",
                ambiente = "DEMO",
                usuarioApi = "",
                tieneClaveConfigurada = false,
                serie = "",
                sucursal = "",
                tipoDeVentaDefecto = "Interna",
                codigoMonedaFiscal = "VES",
                formatoIdComprador = "CON_GUION_DV",
                modoTercerosDigital = "UNIFICADA_INFO_ADICIONAL",
                notificarCorreoAuto = true,
                modoAsignacionControl = "AUTOMATICA",
                rangoPreasignadoDesde = "",
                rangoPreasignadoHasta = "",
                activa = false,
                ultimaPruebaUtc = (DateTime?)null,
                ultimoEstadoConexion = (string?)null,
                ultimaRespuestaMensaje = (string?)null
            });
        }

        return Ok(ProyectarConfigSegura(cfg));
    }

    [HttpPut("config")]
    public async Task<IActionResult> GuardarConfig([FromBody] GuardarConfigImprentaDigitalDto dto)
    {
        if (dto == null || dto.EmpresaId <= 0)
            return BadRequest(new { message = "EmpresaId es obligatorio." });

        await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa");

        var proveedor = (dto.Proveedor ?? "TFHKA").Trim().ToUpperInvariant();
        if (!ProveedoresValidos.Contains(proveedor))
            return BadRequest(new { message = $"Proveedor inválido. Use: {string.Join(", ", ProveedoresValidos)}." });

        var ambiente = (dto.Ambiente ?? "DEMO").Trim().ToUpperInvariant();
        if (!AmbientesValidos.Contains(ambiente))
            return BadRequest(new { message = "Ambiente inválido. Use DEMO o PRODUCCION." });

        var moneda = (dto.CodigoMonedaFiscal ?? "VES").Trim();
        var monedaCanon = MonedasValidas.FirstOrDefault(m => string.Equals(m, moneda, StringComparison.OrdinalIgnoreCase));
        if (monedaCanon == null)
            return BadRequest(new { message = "CodigoMonedaFiscal inválido. Use VES, VED o BsD." });

        var formatoId = (dto.FormatoIdComprador ?? "CON_GUION_DV").Trim().ToUpperInvariant();
        if (!FormatosIdValidos.Contains(formatoId))
            return BadRequest(new { message = "FormatoIdComprador inválido. Use CON_GUION_DV o SIN_GUION." });

        var modoTerceros = (dto.ModoTercerosDigital ?? "UNIFICADA_INFO_ADICIONAL").Trim().ToUpperInvariant();
        if (!ModosTercerosValidos.Contains(modoTerceros))
            return BadRequest(new { message = "ModoTercerosDigital inválido. Use UNIFICADA_INFO_ADICIONAL o SEPARAR_POR_TERCERO." });

        var modoControl = (dto.ModoAsignacionControl ?? "AUTOMATICA").Trim().ToUpperInvariant();
        if (!ModosControlValidos.Contains(modoControl))
            return BadRequest(new { message = "ModoAsignacionControl inválido. Use AUTOMATICA o PREASIGNACION." });

        var sucursal = dto.Sucursal?.Trim() ?? string.Empty;
        if (sucursal.Length > 6)
            return BadRequest(new { message = "El código de sucursal no puede exceder 6 caracteres." });

        var cfg = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId);
        if (cfg == null)
        {
            cfg = new ConfiguracionImprentaDigital { EmpresaId = dto.EmpresaId };
            _context.ConfiguracionesImprentaDigital.Add(cfg);
        }

        var cambioCredenciales = !string.Equals(cfg.Ambiente, ambiente, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(cfg.UsuarioApi ?? string.Empty, dto.UsuarioApi?.Trim() ?? string.Empty, StringComparison.Ordinal)
            || !string.IsNullOrWhiteSpace(dto.ClaveApi);

        cfg.Proveedor = proveedor;
        cfg.Ambiente = ambiente;
        cfg.UsuarioApi = dto.UsuarioApi?.Trim();
        if (!string.IsNullOrWhiteSpace(dto.ClaveApi))
            cfg.ClaveApiEncriptada = _tfhkaProvider.ProtegerClave(dto.ClaveApi.Trim());

        if (cambioCredenciales)
        {
            cfg.TokenJwtCache = null;
            cfg.TokenExpiraUtc = null;
        }

        cfg.Serie = dto.Serie?.Trim();
        cfg.Sucursal = sucursal;
        cfg.TipoDeVentaDefecto = string.IsNullOrWhiteSpace(dto.TipoDeVentaDefecto) ? "Interna" : dto.TipoDeVentaDefecto.Trim();
        cfg.CodigoMonedaFiscal = monedaCanon;
        cfg.FormatoIdComprador = formatoId;
        cfg.ModoTercerosDigital = modoTerceros;
        cfg.NotificarCorreoAuto = dto.NotificarCorreoAuto;
        cfg.ModoAsignacionControl = modoControl;
        cfg.RangoPreasignadoDesde = dto.RangoPreasignadoDesde?.Trim();
        cfg.RangoPreasignadoHasta = dto.RangoPreasignadoHasta?.Trim();
        cfg.Activa = dto.Activa;

        await _context.SaveChangesAsync();
        return Ok(new { message = "Configuración de Imprenta Digital guardada correctamente.", config = ProyectarConfigSegura(cfg) });
    }

    [HttpPost("probar-conexion")]
    public async Task<IActionResult> ProbarConexion([FromQuery] int empresaId, CancellationToken cancellationToken)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio." });

        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa");

        var cfg = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId, cancellationToken);
        if (cfg == null)
            return NotFound(new { message = "Guarde primero los parámetros de Imprenta Digital antes de probar la conexión." });

        var res = await _tfhkaProvider.ProbarConexionAsync(cfg, cancellationToken);
        if (!res.Exitosa)
        {
            cfg.UltimaPruebaUtc = DateTime.UtcNow;
            cfg.UltimoEstadoConexion = "ERROR";
            cfg.UltimaRespuestaMensaje = res.Mensaje;
            await _context.SaveChangesAsync(cancellationToken);
            return BadRequest(res);
        }

        return Ok(res);
    }

    [HttpGet("estado-documento/{ventaId}")]
    public async Task<IActionResult> GetEstadoDocumento(int ventaId, [FromQuery] int empresaId)
    {
        if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

        var venta = await _context.Ventas.AsNoTracking()
            .Where(v => v.VentaId == ventaId && v.EmpresaId == empresaId)
            .Select(v => new
            {
                v.VentaId,
                v.NumeroFactura,
                v.NumeroControl,
                v.FormatoEmision,
                v.EstadoTimbradoDigital,
                v.TransaccionIdDigital,
                v.FechaAsignacionControl,
                v.HoraAsignacionControl
            })
            .FirstOrDefaultAsync();
        if (venta == null) return NotFound(new { message = "Documento no encontrado." });

        var log = await _context.DocumentosDigitalesLogs.AsNoTracking()
            .Where(l => l.VentaId == ventaId && l.EmpresaId == empresaId)
            .OrderByDescending(l => l.Id)
            .Select(l => new
            {
                l.Id,
                l.EstadoTimbrado,
                l.CodigoRespuestaApi,
                l.MensajeRespuesta,
                l.NumeroControlAsignado,
                l.RangoAsignado,
                l.Intentos,
                l.UltimoIntentoUtc,
                l.ProximoReintentoUtc,
                l.EstadoCorreo,
                l.FechaUltimoCorreoUtc
            })
            .FirstOrDefaultAsync();

        return Ok(new { venta, log });
    }

    [HttpPost("reintentar/{ventaId}")]
    public async Task<IActionResult> ReintentarTimbrado(int ventaId, [FromQuery] int empresaId, CancellationToken ct)
    {
        if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

        try
        {
            var res = await _imprentaService.ReintentarTimbradoAsync(ventaId, empresaId, validarDelay30s: true, ct);
            if (res.EnDelay30s)
                return StatusCode(429, new { message = res.Mensaje, segundosRestantes = res.SegundosRestantes, resultado = res });

            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("enviar-correo/{ventaId}")]
    public async Task<IActionResult> EnviarCorreo(
        int ventaId,
        [FromQuery] int empresaId,
        [FromBody] EnviarCorreoDigitalDto? dto,
        CancellationToken ct)
    {
        if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

        try
        {
            var res = await _imprentaService.EnviarCorreoAsync(ventaId, empresaId, dto?.Correos, ct);
            if (!res.Exitoso)
                return BadRequest(new { message = res.Mensaje, estadoCorreo = res.EstadoCorreo, codigoRespuestaApi = res.CodigoRespuestaApi });

            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("rastreo-correo/{ventaId}")]
    public async Task<IActionResult> RastrearCorreo(int ventaId, [FromQuery] int empresaId, CancellationToken ct)
    {
        if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

        try
        {
            var res = await _imprentaService.RastrearCorreoAsync(ventaId, empresaId, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("aplicar-retencion/{retencionId}")]
    public async Task<IActionResult> AplicarRetencionDigital(int retencionId, [FromQuery] int empresaId, CancellationToken ct)
    {
        if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

        try
        {
            await _imprentaService.SincronizarRetencionIvaAsync(retencionId, empresaId, ct);
            var ret = await _context.RetencionesIvaRecibidas.AsNoTracking()
                .Where(r => r.Id == retencionId && r.EmpresaId == empresaId)
                .Select(r => new
                {
                    r.Id,
                    r.NumeroComprobante,
                    r.SincronizadoImprentaDigital,
                    r.EstadoImprentaDigital,
                    r.MensajeImprentaDigital,
                    r.FechaSincronizacionDigitalUtc
                })
                .FirstOrDefaultAsync(ct);

            if (ret == null)
                return NotFound(new { message = "Retención no encontrada." });

            return Ok(ret);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private static object ProyectarConfigSegura(ConfiguracionImprentaDigital cfg) => new
    {
        cfg.Id,
        cfg.EmpresaId,
        cfg.Proveedor,
        cfg.Ambiente,
        usuarioApi = cfg.UsuarioApi ?? string.Empty,
        tieneClaveConfigurada = !string.IsNullOrWhiteSpace(cfg.ClaveApiEncriptada),
        tokenVigenteHastaUtc = cfg.TokenExpiraUtc,
        serie = cfg.Serie ?? string.Empty,
        sucursal = cfg.Sucursal ?? string.Empty,
        cfg.TipoDeVentaDefecto,
        cfg.CodigoMonedaFiscal,
        cfg.FormatoIdComprador,
        cfg.ModoTercerosDigital,
        cfg.NotificarCorreoAuto,
        cfg.ModoAsignacionControl,
        rangoPreasignadoDesde = cfg.RangoPreasignadoDesde ?? string.Empty,
        rangoPreasignadoHasta = cfg.RangoPreasignadoHasta ?? string.Empty,
        cfg.Activa,
        cfg.UltimaPruebaUtc,
        cfg.UltimoEstadoConexion,
        cfg.UltimaRespuestaMensaje
    };
}
