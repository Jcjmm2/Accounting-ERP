using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tyted.API.Services;

namespace Tyted.API.Controllers.Contabilidad;

[Route("api/contabilidad")]
// Ruta alias: el frontend consume los reportes bajo /api/contabilidad/reportescontables/*
// (si no se expone, todas las llamadas devolvían 404 y la página los convertía en listas vacías).
[Route("api/contabilidad/reportescontables")]
[ApiController]
[Authorize(Roles = "AdministradorSistema,Administrador,Contador,Analista")]
public class ReportesContablesController : ControllerBase
{
    private readonly ReportesContablesService _service;
    private readonly EmpresaAccessService _access;

    public ReportesContablesController(ReportesContablesService service, EmpresaAccessService access)
    {
        _service = service;
        _access = access;
    }

    [HttpGet("resumen")]
    public async Task<ActionResult> GetResumen()
    {
        var resumen = await _service.GetResumenAsync();
        return Ok(resumen);
    }

    [HttpGet("balance-comprobacion")]
    public async Task<ActionResult<List<BalanceComprobacionDto>>> GetBalanceComprobacion(
        [FromQuery] int periodoId,
        [FromQuery] int? empresaId = null)
    {
        try
        {
            // AISLAMIENTO POR EMPRESA
            if (empresaId.HasValue)
                await _access.ValidarAccesoAsync(User, empresaId.Value);

            // empresaId (opcional) valida que el periodo pertenezca a la empresa activa
            var data = await _service.GetBalanceComprobacionAsync(periodoId, empresaId);
            return Ok(data);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Asiento temporal (en memoria) que traslada el resultado del periodo a la
    /// cuenta 3.1.3.1.02 para la presentación del Estado de Situación Financiera.
    /// Es idempotente y no modifica el libro mayor: sólo se calcula al consultar.
    /// </summary>
    [HttpGet("asiento-temporal-situacion")]
    public async Task<ActionResult<AsientoTemporalSituacionDto>> GetAsientoTemporalSituacion(
        [FromQuery] int periodoId,
        [FromQuery] int? empresaId = null)
    {
        try
        {
            // AISLAMIENTO POR EMPRESA
            if (empresaId.HasValue)
                await _access.ValidarAccesoAsync(User, empresaId.Value);

            // empresaId (opcional) valida que el periodo pertenezca a la empresa activa
            var asiento = await _service.GetAsientoTemporalSituacionFinancieraAsync(periodoId, empresaId);
            return Ok(asiento);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("libro-mayor")]
    public async Task<ActionResult<List<LibroMayorDto>>> GetLibroMayor(
        [FromQuery] int cuentaId,
        [FromQuery] DateTime? fechaInicio = null,
        [FromQuery] DateTime? fechaFin = null,
        [FromQuery] int? empresaId = null)
    {
        // AISLAMIENTO POR EMPRESA
        if (empresaId.HasValue)
            await _access.ValidarAccesoAsync(User, empresaId.Value);

        // empresaId (opcional) acota los movimientos a la empresa activa
        var data = await _service.GetLibroMayorAsync(cuentaId, fechaInicio, fechaFin, empresaId);
        return Ok(data);
    }
}
