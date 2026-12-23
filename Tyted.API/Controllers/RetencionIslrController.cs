using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers;

/// <summary>
/// API de Retenciones de ISLR emitidas (Impuesto Sobre la Renta): consulta por
/// periodo/empresa y emisión del comprobante. El monto retenido se guarda y
/// devuelve YA en Bolívares (Bs.), congelado al momento de emitir (valor legal
/// SENIAT, inmutable ante cambios de tasa).
/// </summary>
[Route("api/retenciones-islr")]
[ApiController]
[Authorize]
public class RetencionIslrController : ControllerBase
{
    private readonly RetencionIslrService _service;
    private readonly EmpresaAccessService _access;

    public RetencionIslrController(RetencionIslrService service, EmpresaAccessService access)
    {
        _service = service;
        _access = access;
    }

    /// <summary>Retenciones ISLR del periodo/empresa activos (filtros opcionales).</summary>
    [HttpGet]
    public async Task<ActionResult<List<RetencionIslrEmitida>>> GetRetenciones(
        [FromQuery] int empresaId,
        [FromQuery] DateTime? fechaInicio,
        [FromQuery] DateTime? fechaFin)
    {
        // AISLAMIENTO POR EMPRESA: si se pide una empresa concreta, validar acceso.
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");

        var lista = await _service.GetListAsync(empresaId, fechaInicio, fechaFin);
        return Ok(lista);
    }

    /// <summary>Simulación pura del cálculo ISLR (Decreto 1.808 / Tarifa 2 PJND / exenciones) sin persistir.</summary>
    [HttpPost("simular")]
    public async Task<ActionResult<CalculoIslrResultado>> Simular([FromBody] SolicitudCalculoIslr solicitud)
    {
        if (solicitud is null || solicitud.EmpresaId <= 0)
            return BadRequest(new { message = "Indique la empresa activa (empresaId)." });

        await _access.ValidarAccesoYRolAsync(User, solicitud.EmpresaId,
            "AdminEmpresa", "Contador", "AlmacenCompras", "FacturacionCaja");

        try
        {
            var resultado = await _service.SimularAsync(solicitud);
            return Ok(resultado);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Emite el comprobante de retención de ISLR (base imponible en Bs.).</summary>
    [HttpPost]
    public async Task<IActionResult> Emitir([FromBody] EmitirRetencionIslrRequest request)
    {
        if (request is null)
            return BadRequest(new { message = "La petición no es válida." });
        if (request.EmpresaId <= 0)
            return BadRequest(new { message = "Indique la empresa activa (empresaId)." });
        if (request.BaseImponibleBs <= 0)
            return BadRequest(new { message = "La base imponible en Bolívares (baseImponibleBs) debe ser mayor a cero." });
        if (!request.ConceptoOperacionalId.HasValue && request.PorcentajeRetencion <= 0)
            return BadRequest(new { message = "Indique el concepto o porcentaje de retención de ISLR." });

        await _access.ValidarAccesoYRolAsync(User, request.EmpresaId, "AdminEmpresa", "Contador", "AlmacenCompras");

        try
        {
            var usuarioId = await ObtenerUsuarioIdAsync();
            var resultado = await _service.EmitirConResultadoAsync(
                request.EmpresaId,
                request.BaseImponibleBs,
                request.PorcentajeRetencion,
                request.TasaDeCambio,
                request.CompraId,
                request.GastoId,
                request.ConceptoOperacionalId,
                request.ProveedorRif,
                request.ProveedorNombre,
                request.NumeroFactura,
                request.NumeroControl,
                request.LiquidacionMedicoId,
                request.FechaOperacion,
                request.GenerarAsientoContable,
                usuarioId);

            if (!resultado.Emitida)
            {
                return Ok(new
                {
                    emitida = false,
                    montoRetenidoBs = 0m,
                    motivo = resultado.Motivo,
                    calculo = resultado.Calculo
                });
            }

            return Ok(resultado.Retencion);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Contabiliza la retención emitida (Debe Proveedores | Haber ISLR retenido
    /// por pagar) con el motor de asientos automáticos. Idempotente.
    /// </summary>
    [HttpPost("{id}/contabilizar")]
    public async Task<ActionResult<MotorAsientosResponse>> Contabilizar(int id)
    {
        var retencion = await _service.GetPorIdAsync(id);
        if (retencion == null) return NotFound(new { message = "La retención de ISLR no existe." });

        await _access.ValidarAccesoYRolAsync(User, retencion.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var usuarioId = await ObtenerUsuarioIdAsync();
            var respuesta = await _service.ContabilizarAsync(retencion, usuarioId);
            return Ok(respuesta);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Anula una retención de ISLR emitida (con motivo auditado). Si ya estaba
    /// contabilizada se genera automáticamente el comprobante de REVERSO.
    /// </summary>
    [HttpPut("{id}/anular")]
    public async Task<ActionResult<RetencionIslrEmitida>> Anular(int id, [FromBody] AnularRetencionIslrRequest? request)
    {
        var retencion = await _service.GetPorIdAsync(id);
        if (retencion == null) return NotFound(new { message = "La retención de ISLR no existe." });

        await _access.ValidarAccesoYRolAsync(User, retencion.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var usuarioId = await ObtenerUsuarioIdAsync();
            var anulada = await _service.AnularAsync(retencion, request?.Motivo, usuarioId);
            return Ok(anulada);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Id real del usuario autenticado (auditoría y comprobantes).</summary>
    private Task<int> ObtenerUsuarioIdAsync()
    {
        var usuarioId = _access.GetUsuarioId(User)
            ?? throw new ForbiddenAccessException("Token sin usuario válido.");
        return Task.FromResult(usuarioId);
    }
}

/// <summary>Solicitud de anulación de una retención de ISLR (motivo auditado).</summary>
public class AnularRetencionIslrRequest
{
    public string? Motivo { get; set; }
}

/// <summary>Solicitud de emisión de un comprobante de retención de ISLR.</summary>
public class EmitirRetencionIslrRequest
{
    public int EmpresaId { get; set; }
    /// <summary>Base imponible sujeta a retención, EXPRESADA EN BOLÍVARES (Bs.).</summary>
    public decimal BaseImponibleBs { get; set; }
    /// <summary>Porcentaje de retención ISLR (ej: 2, 3, 4, 6, 34).</summary>
    public decimal PorcentajeRetencion { get; set; }
    /// <summary>Tasa Bs./USD congelada al momento de emitir (para referencia USD).</summary>
    public decimal TasaDeCambio { get; set; } = 1m;
    /// <summary>Concepto de retención del Decreto 1.808 (aporta % y sustraendo).</summary>
    public int? ConceptoOperacionalId { get; set; }
    /// <summary>Documento de origen: compra (factura). Exclusivo con GastoId.</summary>
    public int? CompraId { get; set; }
    /// <summary>Documento de origen: gasto fiscal. Exclusivo con CompraId.</summary>
    public int? GastoId { get; set; }
    /// <summary>Documento de origen: liquidación médica (honorarios por cuenta de terceros).</summary>
    public int? LiquidacionMedicoId { get; set; }
    /// <summary>Fecha del hecho generador (opcional; default fecha del documento origen).</summary>
    public DateTime? FechaOperacion { get; set; }
    /// <summary>Si es true, contabiliza automáticamente en el mismo acto (false para LiquidacionesMedicos que ya contabilizan).</summary>
    public bool GenerarAsientoContable { get; set; } = false;
    public string? ProveedorRif { get; set; }
    public string? ProveedorNombre { get; set; }
    public string? NumeroFactura { get; set; }
    public string? NumeroControl { get; set; }
}