using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;
using System.Security.Claims;

namespace Tyted.API.Controllers.Contabilidad;

[Route("api/contabilidad")]
[ApiController]
[Authorize]
public class PeriodosContablesController : ControllerBase
{
    private readonly PeriodoContableService _service;
    private readonly EmpresaAccessService _access;
    private readonly TytedContext _context;

    public PeriodosContablesController(PeriodoContableService service, EmpresaAccessService access, TytedContext context)
    {
        _service = service;
        _access = access;
        _context = context;
    }

    [HttpGet("periodos")]
    public async Task<ActionResult<List<PeriodoContable>>> GetPeriodos([FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor");

        // Ahora pasa el empresaId al servicio para aislar la data
        var periodos = await _service.GetPeriodosAsync(empresaId);
        return Ok(periodos);
    }

    [HttpPost("periodos")]
    public async Task<ActionResult<PeriodoContable>> CrearPeriodo([FromBody] PeriodoContable periodo)
    {
        try
        {
            if (periodo is null)
                    return BadRequest(new { message = "El cuerpo de la petición no puede estar vacío." });
                if (periodo.EmpresaId <= 0)
                    return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
                await _access.ValidarAccesoYRolAsync(User, periodo.EmpresaId, "AdminEmpresa", "Contador");

            PeriodoContable creado;

            if (periodo.TipoPeriodo == "Anual")
            {
                // Ejercicio REGULAR (01/01 a 31/12) si el frontend legacy sólo
                // envía `anio` sin fechas; IRREGULAR si el frontend trae fechas
                // propias (p. ej. 01/10/2026 al 30/09/2027).
                var anioBase = periodo.Anio > 0 ? periodo.Anio : DateTime.Now.Year;
                var inicio = periodo.FechaInicio == default
                    ? new DateTime(anioBase, 1, 1)
                    : periodo.FechaInicio;
                var fin = periodo.FechaFin == default
                    ? new DateTime(anioBase, 12, 31, 23, 59, 59)
                    : periodo.FechaFin;

                creado = await _service.CrearEjercicioFiscalCompletoAsync(periodo.EmpresaId, inicio, fin, periodo.Nombre);
            }
            else
            {
                creado = await _service.CrearPeriodoAsync(periodo);
            }

            return Ok(creado);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("periodos/{periodoId}/cerrar")]
    public async Task<ActionResult<CierrePeriodoResponse>> CerrarPeriodo(int periodoId, [FromBody] PeriodoCierreRequest? request)
    {
        var periodoRes = await _context.PeriodosContables.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodoId);
        if (periodoRes == null) return NotFound(new { message = "El periodo contable no existe." });

        await _access.ValidarAccesoYRolAsync(User, periodoRes.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var usuario = User.Identity?.Name ?? User.FindFirstValue("unique_name") ?? "Usuario";
            var usuarioId = _access.GetUsuarioId(User)
                ?? throw new ForbiddenAccessException("Token sin usuario válido.");
            // Por defecto el cierre TRASLADA los saldos de activo, pasivo y
            // patrimonio al periodo siguiente (asiento de apertura de balance).
            var trasladar = request?.TrasladarSaldos ?? true;
            var respuesta = await _service.CerrarPeriodoAsync(periodoId, usuario, trasladar, usuarioId);
            return Ok(respuesta);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("periodos/{periodoId}/abrir")]
    public async Task<ActionResult<PeriodoContable>> AbrirPeriodo(int periodoId, [FromBody] PeriodoCierreRequest? request)
    {
        var periodoRes = await _context.PeriodosContables.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodoId);
        if (periodoRes == null) return NotFound(new { message = "El periodo contable no existe." });

        await _access.ValidarAccesoYRolAsync(User, periodoRes.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var usuario = User.Identity?.Name ?? User.FindFirstValue("unique_name") ?? "Usuario";
            var periodo = await _service.AbrirPeriodoAsync(periodoId, usuario);
            return Ok(periodo);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// REAPERTURA PARA CORRECCIÓN (recalcular cierre): reabre un periodo
    /// CERRADO eliminando antes el asiento «APERTURA DE BALANCE» que su cierre
    /// generó en el periodo siguiente (sólo si ese periodo y los posteriores
    /// no tienen actividad propia). Tras corregir los asientos, el usuario
    /// vuelve a ejecutar «Cerrar y Trasladar», que regenera el cierre y
    /// reemplaza el nuevo saldo inicial sin duplicarlo.
    /// </summary>
    [HttpPost("periodos/{periodoId}/reabrir-para-correccion")]
    public async Task<ActionResult<ReabrirParaCorreccionResponse>> ReabrirParaCorreccion(int periodoId, [FromBody] PeriodoCierreRequest? request)
    {
        var periodoRes = await _context.PeriodosContables.AsNoTracking().FirstOrDefaultAsync(p => p.Id == periodoId);
        if (periodoRes == null) return NotFound(new { message = "El periodo contable no existe." });

        await _access.ValidarAccesoYRolAsync(User, periodoRes.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var usuario = User.Identity?.Name ?? User.FindFirstValue("unique_name") ?? "Usuario";
            var respuesta = await _service.ReabrirParaCorreccionAsync(periodoId, usuario);
            return Ok(respuesta);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("periodos/{periodoId}/tiene-movimientos")]
    public async Task<ActionResult<object>> TieneMovimientos(int periodoId)
    {
        var empresaId = await _context.PeriodosContables
            .AsNoTracking()
            .Where(p => p.Id == periodoId)
            .Select(p => (int?)p.EmpresaId)
            .FirstOrDefaultAsync();
        if (!empresaId.HasValue) return NotFound(new { message = "El periodo contable no existe." });
        await _access.ValidarAccesoYRolAsync(User, empresaId.Value,
            "AdminEmpresa", "Contador", "Auditor");
        try
        {
            var tiene = await _service.TieneMovimientosAsync(periodoId);
            return Ok(new { tieneMovimientos = tiene });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPut("periodos/{periodoId}")]
    public async Task<ActionResult<PeriodoContable>> ModificarPeriodo(int periodoId, [FromBody] PeriodoContable periodo)
    {
        var existente = await _context.PeriodosContables.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodoId);
        if (existente == null) return NotFound(new { message = "El periodo contable no existe." });
        await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "Contador");
        if (periodo.EmpresaId != existente.EmpresaId)
            return BadRequest(new { message = "No se puede cambiar la empresa del periodo." });
        try
        {
            var modificado = await _service.ModificarPeriodoAsync(periodoId, periodo);
            return Ok(modificado);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Elimina un periodo SIN asientos (ni él ni sus subperiodos; los ejercicios
    /// anuales vacíos se eliminan en cascada con sus meses). Permite corregir
    /// en la aplicación periodos antiguos erróneos (p. ej. un mal periodo de
    /// apertura) sin intervención manual en la base de datos. Los periodos con
    /// asientos se rechazan con un mensaje claro.
    /// </summary>
    [HttpDelete("periodos/{periodoId}")]
    public async Task<ActionResult<EliminacionPeriodoResponse>> EliminarPeriodo(
        int periodoId)
    {
        var empresaId = await _context.PeriodosContables
            .AsNoTracking()
            .Where(p => p.Id == periodoId)
            .Select(p => (int?)p.EmpresaId)
            .FirstOrDefaultAsync();
        if (!empresaId.HasValue) return NotFound(new { message = "El periodo contable no existe." });
        await _access.ValidarAccesoYRolAsync(User, empresaId.Value, "AdminEmpresa", "Contador");
        try
        {
            var nombre = User.Identity?.Name ?? User.FindFirstValue("unique_name") ?? "Usuario";
            var resultado = await _service.EliminarPeriodoAsync(periodoId, nombre);
            return Ok(resultado);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = $"No se pudo eliminar el periodo: {ex.Message}" });
        }
    }
}

public class PeriodoCierreRequest
{
    public string Usuario { get; set; } = "Sistema";
    /// <summary>Id del usuario que ejecuta el cierre (auditoría y comprobantes).</summary>
    public int UsuarioId { get; set; } = 1;
    /// <summary>
    /// Genera el asiento de apertura de balance con los saldos de activo,
    /// pasivo y patrimonio en el periodo siguiente (por defecto TRUE).
    /// </summary>
    public bool TrasladarSaldos { get; set; } = true;
}