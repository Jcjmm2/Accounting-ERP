using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Models;
using Tyted.API.Services;
using Tyted.API.Data;

namespace Tyted.API.Controllers.Contabilidad;

[Route("api/contabilidad")]
[ApiController]
[Authorize]
public class CuentaContableController : ControllerBase
{
    private readonly PlanCuentasService _service;
    private readonly EmpresaAccessService _access;
    private readonly TytedContext _context;

    public CuentaContableController(PlanCuentasService service, EmpresaAccessService access, TytedContext context)
    {
        _service = service;
        _access = access;
        _context = context;
    }

    [HttpGet("cuentas")]
        public async Task<ActionResult<List<CuentaContable>>> GetCuentas([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");

            // Se pasa empresaId al servicio para filtrar las cuentas de la empresa activa
            var cuentas = await _service.GetCuentasAsync(empresaId);
            return Ok(cuentas);
        }

    [HttpPost("cuentas")]
    public async Task<ActionResult<CuentaContable>> CrearCuenta([FromBody] CuentaContable cuenta)
    {
        if (cuenta == null || cuenta.EmpresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, cuenta.EmpresaId, "AdminEmpresa", "Contador");

        try
        {
            var creada = await _service.CrearCuentaAsync(cuenta);
            return Ok(creada);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // Actualización de una cuenta existente. El servicio trabaja sobre la
    // entidad rastreada (UPDATE); si la cuenta no existe responde 404 y si la
    // validación falla responde 400 con el mensaje, igual que CrearCuenta.
    [HttpPut("cuentas/{id:int}")]
    public async Task<ActionResult<CuentaContable>> ActualizarCuenta(int id, [FromBody] CuentaContable cuenta)
    {
        var existente = await _context.CuentasContables.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id);
        if (existente == null) return NotFound(new { message = "La cuenta contable no existe." });
        await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "Contador");
        if (cuenta.EmpresaId != existente.EmpresaId)
            return BadRequest(new { message = "No se puede cambiar la empresa de la cuenta contable." });

        try
        {
            var actualizada = await _service.ActualizarCuentaAsync(id, cuenta);
            return Ok(actualizada);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
