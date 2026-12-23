using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers;

/// <summary>
/// API de DECLARACIONES SENIAT: genera archivos XML/TXT fiscales, pre-valida,
/// administra el cierre/reapertura mensual ISLR y emite el Comprobante Anual AR-C.
/// </summary>
[Route("api/declaraciones")]
[ApiController]
[Authorize]
public class DeclaracionesController : ControllerBase
{
    private readonly TytedContext _context;
    private readonly EmpresaAccessService _access;

    public DeclaracionesController(TytedContext context, EmpresaAccessService access)
    {
        _context = context;
        _access = access;
    }

    /// <summary>
    /// TXT de Retenciones de IVA de una quincena (Forma 99035): 16 columnas
    /// A-P separadas por TABULADOR. Se declara incluso sin retenciones (pago
    /// cero, art. 15 Providencia SNAT/2025/000054): el archivo sale sin
    /// líneas de detalle.
    /// </summary>
    [HttpGet("iva-txt")]
    public async Task<IActionResult> GetTxtIva(
        [FromQuery] int empresaId,
        [FromQuery] int anio,
        [FromQuery] int mes,
        [FromQuery] int quincena)
    {
        var error = ValidarPeriodo(empresaId, anio, mes);
        if (error != null) return BadRequest(new { message = error });
        if (quincena is not (1 or 2))
            return BadRequest(new { message = "La quincena debe ser 1 (días 1-15) o 2 (días 16-fin de mes)." });

        // AISLAMIENTO POR EMPRESA
        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");
        var empresa = await _context.Empresa.FindAsync(empresaId);
        if (empresa == null) return NotFound();

        var (fechaInicio, fechaFin) = DeclaracionesSeniatService.RangoQuincena(anio, mes, quincena);
        var retenciones = await _context.RetencionesIvaEmitidas
            .AsNoTracking()
            .Include(r => r.Compra)
            .Include(r => r.Gasto)
            .Where(r => r.EmpresaId == empresaId
                && r.Estado == "Emitida"
                && r.FechaRetencion >= fechaInicio
                && r.FechaRetencion <= fechaFin)
            .OrderBy(r => r.NumeroComprobante)
            .ToListAsync();

        try
        {
            var (contenido, nombre) = DeclaracionesSeniatService.GenerarTxtIva(empresa, retenciones, anio, mes, quincena);
            return File(contenido, "text/plain", nombre);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Pre-validador XML ISLR: audita RIF, código SENIAT de 3 dígitos, fecha
    /// dentro del período, N° control y porcentajes antes de descargar o cerrar.
    /// </summary>
    [HttpGet("islr/validar-xml")]
    public async Task<IActionResult> ValidarXmlIslr(
        [FromQuery] int empresaId,
        [FromQuery] string? periodo = null,
        [FromQuery] int? anio = null,
        [FromQuery] int? mes = null)
    {
        if (!TryResolverAnioMes(periodo, anio, mes, out int anioRes, out int mesRes, out string? errorPeriodo))
            return BadRequest(new { message = errorPeriodo });
        if (empresaId <= 0)
            return BadRequest(new { message = "Indique la empresa (empresaId)." });

        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");
        var empresa = await _context.Empresa.AsNoTracking().FirstOrDefaultAsync(e => e.Id == empresaId);
        if (empresa == null) return NotFound(new { message = "Empresa no encontrada." });

        var retenciones = await ConsultarRetencionesIslrMesAsync(empresaId, anioRes, mesRes, tracking: false);
        var periodoStr = $"{anioRes:0000}{mesRes:00}";
        var metaCierre = await LeerMetaCierrePeriodoAsync(empresaId, periodoStr);

        var resultado = DeclaracionesSeniatService.ValidarXmlIslr(
            empresa,
            retenciones,
            anioRes,
            mesRes,
            periodoCerradoEnConfig: string.Equals(metaCierre?.Estado, "DECLARADA", StringComparison.OrdinalIgnoreCase));

        if (resultado.EstadoPeriodo == "DECLARADA")
        {
            resultado.FechaDeclaracion = retenciones.Where(r => r.FechaDeclaracion.HasValue).Select(r => r.FechaDeclaracion).FirstOrDefault()
                ?? metaCierre?.FechaDeclaracion;
            resultado.NumeroPlanillaPago = metaCierre?.NumeroPlanillaPago;
        }

        return Ok(resultado);
    }

    /// <summary>
    /// XML de Retenciones de ISLR del mes (Manual Técnico SENIAT v2.3,
    /// esquema 4.1). Incluye Compras, Gastos y Liquidaciones Médicas.
    /// </summary>
    [HttpGet("islr-xml")]
    [HttpGet("islr/xml")]
    public async Task<IActionResult> GetXmlIslr(
        [FromQuery] int empresaId,
        [FromQuery] int? anio = null,
        [FromQuery] int? mes = null,
        [FromQuery] string? periodo = null)
    {
        if (!TryResolverAnioMes(periodo, anio, mes, out int anioRes, out int mesRes, out string? errorPeriodo))
            return BadRequest(new { message = errorPeriodo });
        var error = ValidarPeriodo(empresaId, anioRes, mesRes);
        if (error != null) return BadRequest(new { message = error });

        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");
        var empresa = await _context.Empresa.AsNoTracking().FirstOrDefaultAsync(e => e.Id == empresaId);
        if (empresa == null) return NotFound();

        var retenciones = await ConsultarRetencionesIslrMesAsync(empresaId, anioRes, mesRes, tracking: false);
        var activas = retenciones
            .Where(r => r.Estado == "Emitida" && r.MontoRetenidoBs > 0m)
            .ToList();

        if (activas.Count > 0)
        {
            var validacion = DeclaracionesSeniatService.ValidarXmlIslr(empresa, activas, anioRes, mesRes);
            if (!validacion.Valido)
            {
                return BadRequest(new
                {
                    message = "El archivo XML contiene errores bloqueantes para el portal SENIAT.",
                    errores = validacion.Errores
                });
            }
        }

        try
        {
            var (contenido, nombre) = DeclaracionesSeniatService.GenerarXmlIslr(empresa, activas, anioRes, mesRes);
            return File(contenido, "application/xml", nombre);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Marca el período mensual ISLR como DECLARADA / ENTERADA tras aprobar la pre-validación.
    /// </summary>
    [HttpPost("islr/cerrar-periodo")]
    public async Task<IActionResult> CerrarPeriodoIslr([FromBody] CerrarPeriodoIslrRequest request)
    {
        if (request is null || request.EmpresaId <= 0)
            return BadRequest(new { message = "EmpresaId es obligatorio." });
        if (!TryResolverAnioMes(request.Periodo, request.Anio, request.Mes, out int anioRes, out int mesRes, out string? errorPeriodo))
            return BadRequest(new { message = errorPeriodo });

        await _access.ValidarAccesoYRolAsync(User, request.EmpresaId, "AdminEmpresa", "Contador");
        var empresa = await _context.Empresa.AsNoTracking().FirstOrDefaultAsync(e => e.Id == request.EmpresaId);
        if (empresa == null) return NotFound(new { message = "Empresa no encontrada." });

        var periodoStr = $"{anioRes:0000}{mesRes:00}";
        var retenciones = await ConsultarRetencionesIslrMesAsync(request.EmpresaId, anioRes, mesRes, tracking: true);
        var activas = retenciones.Where(r => r.Estado == "Emitida" && r.MontoRetenidoBs > 0m).ToList();

        if (activas.Count == 0 && !request.ConfirmarSinMovimiento)
        {
            return BadRequest(new
            {
                message = $"No existen retenciones de ISLR vigentes en el período {periodoStr}. Active ConfirmarSinMovimiento si desea cerrar el período en cero."
            });
        }

        var validacion = DeclaracionesSeniatService.ValidarXmlIslr(empresa, activas, anioRes, mesRes);
        if (!validacion.Valido)
        {
            return BadRequest(new
            {
                message = "No se puede cerrar el período porque existen errores bloqueantes en la pre-validación XML.",
                errores = validacion.Errores
            });
        }

        var fechaDecl = request.FechaDeclaracion ?? FechaVenezuelaHelper.AhoraVenezuela();
        foreach (var r in activas)
        {
            r.EstadoDeclaracion = "DECLARADA";
            r.PeriodoEnterado = periodoStr;
            r.FechaDeclaracion = fechaDecl;
        }

        var usuarioNombre = User?.Identity?.Name ?? "Sistema";
        await GuardarMetaCierrePeriodoAsync(request.EmpresaId, periodoStr, new MetaCierrePeriodoIslr
        {
            Estado = "DECLARADA",
            FechaDeclaracion = fechaDecl,
            NumeroPlanillaPago = string.IsNullOrWhiteSpace(request.NumeroPlanillaPago) ? null : request.NumeroPlanillaPago.Trim(),
            Usuario = usuarioNombre,
            FechaRegistro = FechaVenezuelaHelper.AhoraVenezuela()
        });

        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = $"Período {periodoStr} marcado como DECLARADA ({activas.Count} comprobantes protegidos).",
            periodo = periodoStr,
            estadoPeriodo = "DECLARADA",
            totalRegistros = activas.Count,
            fechaDeclaracion = fechaDecl,
            numeroPlanillaPago = request.NumeroPlanillaPago?.Trim()
        });
    }

    /// <summary>
    /// Reapertura controlada (solo AdminEmpresa / AdministradorSistema) para Declaración Sustitutiva.
    /// </summary>
    [HttpPost("islr/reabrir-periodo")]
    public async Task<IActionResult> ReabrirPeriodoIslr([FromBody] ReabrirPeriodoIslrRequest request)
    {
        if (request is null || request.EmpresaId <= 0)
            return BadRequest(new { message = "EmpresaId es obligatorio." });
        if (!TryResolverAnioMes(request.Periodo, request.Anio, request.Mes, out int anioRes, out int mesRes, out string? errorPeriodo))
            return BadRequest(new { message = errorPeriodo });
        if (string.IsNullOrWhiteSpace(request.Motivo))
            return BadRequest(new { message = "Debe indicar un motivo obligatorio de auditoría para reabrir el período (Declaración Sustitutiva)." });

        // Solo AdminEmpresa o AdministradorSistema (EmpresaAccessService siempre permite AdministradorSistema).
        await _access.ValidarAccesoYRolAsync(User, request.EmpresaId, "AdminEmpresa");

        var periodoStr = $"{anioRes:0000}{mesRes:00}";
        var retenciones = await ConsultarRetencionesIslrMesAsync(request.EmpresaId, anioRes, mesRes, tracking: true);

        int revertidas = 0;
        foreach (var r in retenciones.Where(x => string.Equals(x.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase)))
        {
            r.EstadoDeclaracion = "PENDIENTE";
            r.PeriodoEnterado = null;
            r.FechaDeclaracion = null;
            revertidas++;
        }

        await GuardarMetaCierrePeriodoAsync(request.EmpresaId, periodoStr, new MetaCierrePeriodoIslr
        {
            Estado = "PENDIENTE",
            MotivoReapertura = request.Motivo.Trim(),
            Usuario = User?.Identity?.Name ?? "Supervisor",
            FechaRegistro = FechaVenezuelaHelper.AhoraVenezuela()
        });

        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = $"Período {periodoStr} reabierto para Declaración Sustitutiva ({revertidas} comprobantes en estado PENDIENTE).",
            periodo = periodoStr,
            estadoPeriodo = "PENDIENTE",
            revertidas,
            motivo = request.Motivo.Trim()
        });
    }

    // -------------------------------------------------------------------------
    // COMPROBANTE ANUAL DE RETENCIONES AR-C (Art. 24 Decreto N° 1.808)
    // -------------------------------------------------------------------------
    [HttpGet("islr/arc/beneficiarios")]
    public async Task<IActionResult> GetBeneficiariosArc(
        [FromQuery] int empresaId,
        [FromQuery] int anio)
    {
        if (empresaId <= 0) return BadRequest(new { message = "Indique la empresa (empresaId)." });
        if (anio < 2000 || anio > 2100) return BadRequest(new { message = "Indique un año fiscal válido (2000-2100)." });

        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");

        var retenciones = await ConsultarRetencionesIslrAnioAsync(empresaId, anio);
        var beneficiarios = retenciones
            .Select(r => new
            {
                Ret = r,
                Rif = ResolverRifBeneficiario(r),
                Nombre = ResolverNombreBeneficiario(r),
                TipoPersona = ResolverTipoPersonaBeneficiario(r),
                Origen = r.LiquidacionMedicoId.HasValue ? "Médico" : "Proveedor"
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.Rif))
            .GroupBy(x => x.Rif)
            .Select(g => new
            {
                rif = g.Key,
                nombreRazonSocial = g.Select(x => x.Nombre).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? g.Key,
                tipoPersona = g.Select(x => x.TipoPersona).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "PJD",
                origenes = g.Select(x => x.Origen).Distinct().OrderBy(o => o).ToList(),
                cantidadComprobantes = g.Count(),
                totalBaseBs = Math.Round(g.Sum(x => x.Ret.BaseImponibleBs), 2, MidpointRounding.AwayFromZero),
                totalRetenidoBs = Math.Round(g.Sum(x => x.Ret.MontoRetenidoBs), 2, MidpointRounding.AwayFromZero)
            })
            .OrderBy(b => b.nombreRazonSocial)
            .ToList();

        return Ok(beneficiarios);
    }

    [HttpGet("islr/arc/detalle")]
    public async Task<IActionResult> GetDetalleArc(
        [FromQuery] int empresaId,
        [FromQuery] int anio,
        [FromQuery] string rif)
    {
        if (empresaId <= 0) return BadRequest(new { message = "Indique la empresa (empresaId)." });
        if (anio < 2000 || anio > 2100) return BadRequest(new { message = "Indique un año fiscal válido (2000-2100)." });
        var rifBuscado = DeclaracionesSeniatService.NormalizarRif(rif);
        if (string.IsNullOrWhiteSpace(rifBuscado))
            return BadRequest(new { message = "Indique el RIF del beneficiario." });

        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");
        var empresa = await _context.Empresa.AsNoTracking().FirstOrDefaultAsync(e => e.Id == empresaId);
        if (empresa == null) return NotFound(new { message = "Empresa no encontrada." });

        var retencionesAnio = await ConsultarRetencionesIslrAnioAsync(empresaId, anio);
        var delRif = retencionesAnio
            .Where(r => string.Equals(ResolverRifBeneficiario(r), rifBuscado, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.FechaRetencion)
            .ThenBy(r => r.NumeroComprobante)
            .ToList();

        if (delRif.Count == 0)
            return NotFound(new { message = $"No se encontraron retenciones ISLR vigentes en {anio} para el RIF {rifBuscado}." });

        var nombresMeses = new[]
        {
            "Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio",
            "Julio", "Agosto", "Septiembre", "Octubre", "Noviembre", "Diciembre"
        };

        var meses = new List<object>(12);
        decimal acumPagado = 0m;
        decimal acumRetenido = 0m;
        for (int m = 1; m <= 12; m++)
        {
            var delMes = delRif.Where(r => r.FechaRetencion.Month == m).ToList();
            var baseMes = Math.Round(delMes.Sum(r => r.BaseImponibleBs), 2, MidpointRounding.AwayFromZero);
            var sustMes = Math.Round(delMes.Sum(r => r.SustraendoBs), 2, MidpointRounding.AwayFromZero);
            var retMes = Math.Round(delMes.Sum(r => r.MontoRetenidoBs), 2, MidpointRounding.AwayFromZero);
            acumPagado = Math.Round(acumPagado + baseMes, 2, MidpointRounding.AwayFromZero);
            acumRetenido = Math.Round(acumRetenido + retMes, 2, MidpointRounding.AwayFromZero);

            var pcts = delMes.Select(r => Math.Round(r.PorcentajeRetencion, 2)).Distinct().ToList();
            var pctDetalle = pcts.Count == 0
                ? "0%"
                : (pcts.Count == 1 ? $"{pcts[0]:0.##}%" : string.Join(" / ", pcts.Select(p => $"{p:0.##}%")));

            meses.Add(new
            {
                mes = m,
                nombreMes = nombresMeses[m - 1],
                montoPagadoAbonadoBs = baseMes,
                porcentajePromedioODetalle = pctDetalle,
                sustraendoBs = sustMes,
                impuestoRetenidoBs = retMes,
                acumuladoPagadoBs = acumPagado,
                acumuladoRetenidoBs = acumRetenido
            });
        }

        var provDb = delRif.Select(r => r.Compra?.Proveedor ?? r.Gasto?.Proveedor).FirstOrDefault(p => p != null);
        var origenes = delRif.Select(r => r.LiquidacionMedicoId.HasValue ? "Médico" : "Proveedor").Distinct().OrderBy(o => o).ToList();

        var comprobantes = delRif.Select(r => new
        {
            id = r.Id,
            numeroComprobante = r.NumeroComprobante,
            fecha = r.FechaRetencion,
            origen = r.LiquidacionMedicoId.HasValue ? "Médico" : (r.GastoId.HasValue ? "Gasto" : "Compra"),
            documento = r.LiquidacionMedicoId.HasValue
                ? (!string.IsNullOrWhiteSpace(r.LiquidacionMedico?.NumeroFacturaMedico) ? r.LiquidacionMedico.NumeroFacturaMedico : r.NumeroFactura)
                : r.NumeroFactura,
            numeroControl = r.NumeroControl ?? "NA",
            codigoConcepto = r.CodigoConcepto ?? r.ConceptoOperacional?.CodigoSeniat ?? "—",
            concepto = r.ConceptoOperacional?.NombreConcepto ?? "Retención ISLR",
            baseBs = Math.Round(r.BaseImponibleBs, 2, MidpointRounding.AwayFromZero),
            porcentaje = Math.Round(r.PorcentajeRetencion, 2),
            sustraendoBs = Math.Round(r.SustraendoBs, 2, MidpointRounding.AwayFromZero),
            retenidoBs = Math.Round(r.MontoRetenidoBs, 2, MidpointRounding.AwayFromZero),
            estadoDeclaracion = r.EstadoDeclaracion
        }).ToList();

        return Ok(new
        {
            anio,
            agenteRetencion = new
            {
                razonSocial = empresa.RazonSocial,
                rif = DeclaracionesSeniatService.NormalizarRif(empresa.RIF),
                direccion = empresa.Direccion ?? "—",
                telefono = empresa.Telefono ?? "—",
                tipoContribuyente = empresa.TipoContribuyente
            },
            beneficiario = new
            {
                rif = rifBuscado,
                nombreRazonSocial = delRif.Select(ResolverNombreBeneficiario).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? rifBuscado,
                tipoPersona = delRif.Select(ResolverTipoPersonaBeneficiario).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "PJD",
                origenes,
                direccion = provDb?.Direccion ?? "—",
                telefono = provDb?.Telefono ?? "—",
                email = provDb?.Email ?? "—"
            },
            meses,
            totalesAnuales = new
            {
                cantidadComprobantes = delRif.Count,
                totalPagadoAbonadoBs = acumPagado,
                totalSustraendoBs = Math.Round(delRif.Sum(r => r.SustraendoBs), 2, MidpointRounding.AwayFromZero),
                totalImpuestoRetenidoBs = acumRetenido
            },
            comprobantes
        });
    }

    // -------------------------------------------------------------------------
    // AUXILIARES PRIVADOS
    // -------------------------------------------------------------------------
    private async Task<List<RetencionIslrEmitida>> ConsultarRetencionesIslrMesAsync(int empresaId, int anio, int mes, bool tracking)
    {
        var fechaInicio = new DateTime(anio, mes, 1);
        var fechaFin = new DateTime(anio, mes, DateTime.DaysInMonth(anio, mes), 23, 59, 59);

        var query = _context.RetencionesIslrEmitidas
            .Include(r => r.Compra).ThenInclude(c => c!.Proveedor)
            .Include(r => r.Gasto).ThenInclude(g => g!.Proveedor)
            .Include(r => r.LiquidacionMedico).ThenInclude(l => l!.Medico)
            .Include(r => r.ConceptoOperacional)
            .Where(r => r.EmpresaId == empresaId
                && r.Estado == "Emitida"
                && r.MontoRetenidoBs > 0m
                && r.FechaRetencion >= fechaInicio
                && r.FechaRetencion <= fechaFin)
            .OrderBy(r => r.NumeroComprobante);

        return tracking ? await query.ToListAsync() : await query.AsNoTracking().ToListAsync();
    }

    private async Task<List<RetencionIslrEmitida>> ConsultarRetencionesIslrAnioAsync(int empresaId, int anio)
    {
        var fechaInicio = new DateTime(anio, 1, 1);
        var fechaFin = new DateTime(anio, 12, 31, 23, 59, 59);

        return await _context.RetencionesIslrEmitidas
            .AsNoTracking()
            .Include(r => r.Compra).ThenInclude(c => c!.Proveedor)
            .Include(r => r.Gasto).ThenInclude(g => g!.Proveedor)
            .Include(r => r.LiquidacionMedico).ThenInclude(l => l!.Medico)
            .Include(r => r.ConceptoOperacional)
            .Where(r => r.EmpresaId == empresaId
                && r.Estado == "Emitida"
                && r.MontoRetenidoBs > 0m
                && r.FechaRetencion >= fechaInicio
                && r.FechaRetencion <= fechaFin)
            .OrderBy(r => r.FechaRetencion)
            .ThenBy(r => r.NumeroComprobante)
            .ToListAsync();
    }

    private static string ResolverRifBeneficiario(RetencionIslrEmitida r)
    {
        var raw = r.LiquidacionMedico?.Medico?.Rif;
        if (string.IsNullOrWhiteSpace(raw)) raw = r.Compra?.Proveedor?.RIF;
        if (string.IsNullOrWhiteSpace(raw)) raw = r.Gasto?.Proveedor?.RIF;
        if (string.IsNullOrWhiteSpace(raw)) raw = r.ProveedorRif;
        return DeclaracionesSeniatService.NormalizarRif(raw);
    }

    private static string ResolverNombreBeneficiario(RetencionIslrEmitida r)
    {
        if (!string.IsNullOrWhiteSpace(r.LiquidacionMedico?.Medico?.NombreCompleto))
            return r.LiquidacionMedico.Medico.NombreCompleto.Trim();
        if (!string.IsNullOrWhiteSpace(r.Compra?.Proveedor?.Razonsocial))
            return r.Compra.Proveedor.Razonsocial.Trim();
        if (!string.IsNullOrWhiteSpace(r.Gasto?.Proveedor?.Razonsocial))
            return r.Gasto.Proveedor.Razonsocial.Trim();
        return (r.ProveedorNombre ?? string.Empty).Trim();
    }

    private static string ResolverTipoPersonaBeneficiario(RetencionIslrEmitida r)
    {
        if (!string.IsNullOrWhiteSpace(r.LiquidacionMedico?.Medico?.TipoPersonaISLR))
            return r.LiquidacionMedico.Medico.TipoPersonaISLR.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(r.Compra?.Proveedor?.PersonaISLR))
            return r.Compra.Proveedor.PersonaISLR.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(r.Gasto?.Proveedor?.PersonaISLR))
            return r.Gasto.Proveedor.PersonaISLR.Trim().ToUpperInvariant();
        var rif = ResolverRifBeneficiario(r);
        return rif.StartsWith("J") || rif.StartsWith("G") ? "PJD" : "PNR";
    }

    private async Task<MetaCierrePeriodoIslr?> LeerMetaCierrePeriodoAsync(int empresaId, string periodo)
    {
        var clave = $"ISLR_CIERRE_{periodo}";
        var cfg = await _context.EmpresaConfigs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Clave == clave);
        if (cfg == null || string.IsNullOrWhiteSpace(cfg.Valor)) return null;
        try { return JsonSerializer.Deserialize<MetaCierrePeriodoIslr>(cfg.Valor); }
        catch { return null; }
    }

    private async Task GuardarMetaCierrePeriodoAsync(int empresaId, string periodo, MetaCierrePeriodoIslr meta)
    {
        var clave = $"ISLR_CIERRE_{periodo}";
        var cfg = await _context.EmpresaConfigs
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Clave == clave);
        var json = JsonSerializer.Serialize(meta);
        if (cfg == null)
        {
            _context.EmpresaConfigs.Add(new EmpresaConfig
            {
                EmpresaId = empresaId,
                Clave = clave,
                Valor = json
            });
        }
        else
        {
            cfg.Valor = json;
        }
    }

    private static bool TryResolverAnioMes(string? periodo, int? anio, int? mes, out int anioRes, out int mesRes, out string? error)
    {
        anioRes = 0;
        mesRes = 0;
        error = null;
        if (!string.IsNullOrWhiteSpace(periodo))
        {
            var p = periodo.Trim();
            if (p.Length != 6 || !int.TryParse(p[..4], NumberStyles.None, CultureInfo.InvariantCulture, out anioRes)
                || !int.TryParse(p[4..6], NumberStyles.None, CultureInfo.InvariantCulture, out mesRes)
                || anioRes < 2000 || anioRes > 2100 || mesRes < 1 || mesRes > 12)
            {
                error = "El parámetro periodo debe tener formato AAAAMM válido (ej. 202612).";
                return false;
            }
            return true;
        }

        if (!anio.HasValue || !mes.HasValue)
        {
            error = "Indique periodo (AAAAMM) o anio y mes.";
            return false;
        }

        anioRes = anio.Value;
        mesRes = mes.Value;
        if (anioRes < 2000 || anioRes > 2100 || mesRes < 1 || mesRes > 12)
        {
            error = "Año (2000-2100) o mes (1-12) inválido.";
            return false;
        }
        return true;
    }

    /// <summary>Valida los parámetros comunes de periodo de una declaración.</summary>
    private static string? ValidarPeriodo(int empresaId, int anio, int mes)
    {
        if (empresaId <= 0) return "Indique la empresa (empresaId).";
        if (anio < 2000 || anio > 2100) return "Indique un año válido (2000-2100).";
        if (mes is < 1 or > 12) return "Indique un mes válido (1-12).";
        return null;
    }
}

public class CerrarPeriodoIslrRequest
{
    public int EmpresaId { get; set; }
    public string? Periodo { get; set; }
    public int? Anio { get; set; }
    public int? Mes { get; set; }
    public DateTime? FechaDeclaracion { get; set; }
    public string? NumeroPlanillaPago { get; set; }
    public bool ConfirmarSinMovimiento { get; set; } = false;
}

public class ReabrirPeriodoIslrRequest
{
    public int EmpresaId { get; set; }
    public string? Periodo { get; set; }
    public int? Anio { get; set; }
    public int? Mes { get; set; }
    public string Motivo { get; set; } = string.Empty;
}

internal class MetaCierrePeriodoIslr
{
    public string Estado { get; set; } = "PENDIENTE";
    public DateTime? FechaDeclaracion { get; set; }
    public string? NumeroPlanillaPago { get; set; }
    public string? MotivoReapertura { get; set; }
    public string? Usuario { get; set; }
    public DateTime FechaRegistro { get; set; }
}
