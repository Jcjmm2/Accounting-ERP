using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "AdministradorSistema,Administrador,Cajero")]
    public class ClientesController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public ClientesController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        [HttpGet("buscar/{termino}")]
        public async Task<IActionResult> Buscar(string termino)
        {
            // Busca por RIF o Nombre para agilidad en el POS
            var clientes = await _context.Clientes
                .Where(c => c.Rif.Contains(termino) || c.Nombre.Contains(termino))
                .Take(5)
                .ToListAsync();
            return Ok(clientes);
        }
        [HttpPost]
        public async Task<IActionResult> Crear([FromBody] Cliente cliente)
        {
            if (await _context.Clientes.AnyAsync(c => c.Rif == cliente.Rif))
                return BadRequest("El RIF ya está registrado");

            _context.Clientes.Add(cliente);
            await _context.SaveChangesAsync();
            return Ok(cliente);
        }
        [HttpPut("{id}")]
        public async Task<IActionResult> Actualizar(int id, [FromBody] Cliente cliente)
        {
            if (id != cliente.Id) return BadRequest("El ID del cliente no coincide");

            _context.Entry(cliente).State = EntityState.Modified;

            try {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException) {
                if (!_context.Clientes.Any(e => e.Id == id)) return NotFound();
                else throw;
            }

            return NoContent();
        }
        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] int? empresaId, [FromQuery] bool? soloPacientes)
        {
            var query = _context.Clientes.AsQueryable();

            // Aislamiento multiempresa opcional.
            if (empresaId.HasValue)
                query = query.Where(c => c.EmpresaId == empresaId.Value);

            if (soloPacientes == true)
            {
                // Pacientes (personas naturales V-/E-/P-) y registros marcados
                // explícitamente como pacientes del módulo clínico.
                query = query.Where(c => c.EsPaciente
                    || c.Rif.StartsWith("V") || c.Rif.StartsWith("v")
                    || c.Rif.StartsWith("E") || c.Rif.StartsWith("e")
                    || c.Rif.StartsWith("P") || c.Rif.StartsWith("p"));
            }
            else
            {
                // Retorna los últimos 20 clientes registrados para que la tabla no esté vacía
                query = query.OrderByDescending(c => c.Id).Take(20);
            }

            var clientes = await query.ToListAsync();
            return Ok(clientes);
        }
        [HttpDelete("{id}")]
        public async Task<IActionResult> Eliminar(int id)
        {
            var cliente = await _context.Clientes.FindAsync(id);
    
            if (cliente == null)
            {
                return NotFound("El cliente no existe.");
            }

            try
            {
                _context.Clientes.Remove(cliente);
                await _context.SaveChangesAsync();
                return Ok(new { message = "Cliente eliminado correctamente" });
            }
            catch (DbUpdateException)
            {
                // Esto ocurre si el cliente ya tiene facturas o ventas asociadas
                return BadRequest("No se puede eliminar el cliente porque tiene registros relacionados (facturas/ventas).");
            }
        }
    }
}