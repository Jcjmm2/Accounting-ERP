using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.API.Controllers;

/// <summary>
/// API de GASTOS del módulo fiscal (Origen='Fiscal'): consulta por periodo/
/// empresa, alta y contabilización con el motor de asientos automáticos.
/// No tocan inventario ni el módulo de compras.
/// </summary>
[Route("api/gastos")]
[ApiController]
[Authorize]
public class GastosController : ControllerBase
{
    private readonly GastoService _gastoService;
    private readonly MotorAsientosAutomaticos _motor;
    private readonly TytedContext _context;
    private readonly EmpresaAccessService _access;
    private readonly BancosService? _bancos;

    public GastosController(
        GastoService gastoService,
        MotorAsientosAutomaticos motor,
        TytedContext context,
        EmpresaAccessService access,
        BancosService? bancos = null)
    {
        _gastoService = gastoService;
        _motor = motor;
        _context = context;
        _access = access;
        _bancos = bancos;
    }

    /// <summary>Gastos del periodo/empresa activos (filtros opcionales).</summary>
    [HttpGet]
    public async Task<ActionResult<List<Gasto>>> GetGastos(
        [FromQuery] int empresaId,
        [FromQuery] DateTime? fechaInicio,
        [FromQuery] DateTime? fechaFin)
    {
        // AISLAMIENTO POR EMPRESA
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");

        var lista = await _gastoService.GetListAsync(empresaId, fechaInicio, fechaFin);
        return Ok(lista);
    }

    /// <summary>Alta de un gasto fiscal (valida periodo contable abierto).</summary>
    [HttpPost]
    public async Task<ActionResult<Gasto>> CrearGasto([FromBody] CrearGastoFiscalDto gasto)
    {
        if (gasto is null)
            return BadRequest(new { message = "El cuerpo de la petición no es un gasto válido." });

        await _access.ValidarAccesoYRolAsync(User, gasto.EmpresaId,
            "AdminEmpresa", "Contador", "AlmacenCompras");

        try
        {
            var usuario = User.Identity?.Name;
            var creado = await _gastoService.CrearGastoAsync(gasto, usuario);
            return Ok(creado);
        }
        catch (DuplicadoFiscalException ex)
        {
            return Conflict(new
            {
                message = ex.Message,
                esAlertaMismoNumeroDistintoControl = ex.EsAlertaMismoNumeroDistintoControl,
                detalle = ex.Detalle
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = $"No se pudo registrar el gasto: {ex.Message}" });
        }
    }

    /// <summary>
    /// Genera el comprobante contable del gasto (Debe Gastos | Haber Caja o
    /// Proveedores) con el motor de asientos; idempotente.
    /// </summary>
    [HttpPost("{id}/contabilizar")]
    public async Task<ActionResult<MotorAsientosResponse>> ContabilizarGasto(int id)
    {
        var gasto = await _context.Gastos.FirstOrDefaultAsync(g => g.Id == id);
        if (gasto == null) return NotFound(new { message = "El gasto no existe." });
        await _access.ValidarAccesoYRolAsync(User, gasto.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var usuarioId = await ObtenerUsuarioIdAsync();
            var respuesta = await _motor.GenerarAsientoGastoAsync(gasto, usuarioId);
            if (respuesta.Generada && !gasto.EsCredito && gasto.CuentaBancariaId.HasValue && _bancos != null)
            {
                var retIvaBs = await _context.RetencionesIvaEmitidas
                    .AsNoTracking()
                    .Where(r => r.GastoId == gasto.Id && r.Estado == "Emitida")
                    .Select(r => r.MontoRetenidoBs)
                    .FirstOrDefaultAsync();
                var retIslrBs = await _context.RetencionesIslrEmitidas
                    .AsNoTracking()
                    .Where(r => r.GastoId == gasto.Id && r.Estado == "Emitida")
                    .Select(r => r.MontoRetenidoBs)
                    .FirstOrDefaultAsync();
                var totalBs = gasto.TotalMonedaExt > 0m ? gasto.TotalMonedaExt : Math.Round(gasto.MontoMonedaExt + gasto.IvaMonedaExt, 2);
                var netoBs = Math.Max(0m, Math.Round(totalBs - retIvaBs - retIslrBs, 2, MidpointRounding.AwayFromZero));
                var tasa = gasto.TasaDeCambio > 0m ? gasto.TasaDeCambio : 1m;
                if (netoBs > 0.005m)
                {
                    await _bancos.RegistrarMovimientoAutomaticoAsync(
                        gasto.EmpresaId,
                        gasto.CuentaBancariaId,
                        gasto.CuentaCajaBancoId,
                        respuesta.AsientoId,
                        gasto.Fecha,
                        "EGRESO",
                        "PAGO_PROVEEDOR",
                        gasto.ReferenciaPago ?? gasto.NumeroFactura,
                        $"Gasto contado #{gasto.NumeroFactura ?? gasto.Id.ToString()}",
                        "GASTO",
                        gasto.Id,
                        netoBs,
                        tasa,
                        null,
                        saveChanges: true);
                }
            }
            return Ok(respuesta);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("anular/{id}")]
    public async Task<IActionResult> AnularGasto(int id, [FromQuery] string? motivo = null)
    {
        var gasto = await _context.Gastos.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id);
        if (gasto == null) return NotFound(new { message = "El gasto no existe." });
        await _access.ValidarAccesoYRolAsync(User, gasto.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var usuarioId = await ObtenerUsuarioIdAsync();
            await _gastoService.AnularGastoAsync(id, usuarioId, motivo);
            return Ok(new { message = "Gasto y retenciones vinculadas anulados correctamente." });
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