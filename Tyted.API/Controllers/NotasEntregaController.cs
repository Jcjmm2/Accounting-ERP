using Microsoft.AspNetCore.Mvc;
using Tyted.API.Models;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Services;
using Tyted.API.Data;
using Microsoft.EntityFrameworkCore;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [Authorize]
    [ApiController]
    public class NotasEntregaController : ControllerBase
    {
        private readonly NotaEntregaService _notaEntregaService;
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public NotasEntregaController(
            NotaEntregaService notaEntregaService,
            TytedContext context,
            EmpresaAccessService access)
        {
            _notaEntregaService = notaEntregaService;
            _context = context;
            _access = access;
        }

        [HttpPost]
        public async Task<ActionResult<NotaEntregaCompra>> CrearNota(NotaEntregaCompra nota)
        {
            if (nota == null || nota.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, nota.EmpresaId, "AdminEmpresa", "AlmacenCompras");
            try 
            {
                var resultado = await _notaEntregaService.RegistrarEntradaAsync(nota);
                return Ok(new { mensaje = "Nota de Entrega procesada y Stock actualizado", data = resultado });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }
        [HttpDelete("{id}")]
        public async Task<IActionResult> AnularNotaEntrega(int id)
        {
            var nota = await _context.NotasEntregaCompra.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id);
            if (nota == null) return NotFound(new { message = "Nota de entrega no encontrada." });
            await _access.ValidarAccesoYRolAsync(User, nota.EmpresaId, "AdminEmpresa", "AlmacenCompras");
            try
            {
                await _notaEntregaService.AnularNotaEntregaAsync(id, nota.EmpresaId);
                return Ok(new { mensaje = "Nota de entrega anulada. El stock ha sido revertido." });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }
    }
}