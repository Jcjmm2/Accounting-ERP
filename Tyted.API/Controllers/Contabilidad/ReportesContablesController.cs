using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tyted.API.Services;

namespace Tyted.API.Controllers.Contabilidad;

[Route("api/contabilidad")]
// Ruta alias: el frontend consume los reportes bajo /api/contabilidad/reportescontables/*
// (si no se expone, todas las llamadas devolvían 404 y la página los convertía en listas vacías).
[Route("api/contabilidad/reportescontables")]
[ApiController]
[Authorize]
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
    public async Task<ActionResult> GetResumen([FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor");
        var resumen = await _service.GetResumenAsync(empresaId);
        return Ok(resumen);
    }

    [HttpGet("balance-comprobacion")]
    public async Task<ActionResult<List<BalanceComprobacionDto>>> GetBalanceComprobacion(
        [FromQuery] int periodoId,
        [FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        try
        {
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");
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
        [FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        try
        {
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");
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
        [FromQuery] int empresaId,
        [FromQuery] DateTime? fechaInicio = null,
        [FromQuery] DateTime? fechaFin = null)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor");

        var data = await _service.GetLibroMayorAsync(cuentaId, fechaInicio, fechaFin, empresaId);
        return Ok(data);
    }
}
