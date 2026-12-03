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
    [Authorize]
    public class CategoriasController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public CategoriasController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        // GET: api/Categorias
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Categoria>>> GetCategorias([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
            return await _context.Categorias.Where(c => c.EmpresaId == empresaId).ToListAsync();
        }

        // GET: api/Categorias/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Categoria>> GetCategoria(int id, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
            var categoria = await _context.Categorias
                .FirstOrDefaultAsync(c => c.IdCategoria == id && c.EmpresaId == empresaId);

            if (categoria == null)
            {
                return NotFound();
            }

            return categoria;
        }

        // POST: api/Categorias
        [HttpPost]
        public async Task<ActionResult<Categoria>> PostCategoria(Categoria categoria)
        {
            if (categoria == null) return BadRequest("Datos inválidos");
            if (categoria.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, categoria.EmpresaId, "AdminEmpresa", "AlmacenCompras");

            // Validar que no exista el nombre duplicado
            bool existe = await _context.Categorias
                .AnyAsync(c => c.EmpresaId == categoria.EmpresaId && c.Nombre == categoria.Nombre);
            
            if (existe)
            {
                return BadRequest(new { message = "Ya existe una categoría con ese nombre." });
            }

            _context.Categorias.Add(categoria);
            await _context.SaveChangesAsync();

            return CreatedAtAction("GetCategoria",
                new { id = categoria.IdCategoria, empresaId = categoria.EmpresaId }, categoria);
        }

        // PUT: api/Categorias/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutCategoria(int id, Categoria categoria)
        {
            if (id != categoria.IdCategoria)
            {
                return BadRequest("El ID de la URL no coincide con el cuerpo de la petición.");
            }

            var existente = await _context.Categorias.FirstOrDefaultAsync(c => c.IdCategoria == id);
            if (existente == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "AlmacenCompras");
            if (categoria.EmpresaId != existente.EmpresaId)
                return BadRequest("No se puede cambiar la empresa de la categoría.");
            _context.Entry(existente).CurrentValues.SetValues(categoria);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!CategoriaExists(id))
                {
                    return NotFound();
                }
                else
                {
                    throw;
                }
            }

            // Retornamos OK con mensaje para que el frontend pueda mostrar la alerta de éxito
            return Ok(new { message = "Categoría actualizada correctamente." });
        }

        // DELETE: api/Categorias/5
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteCategoria(int id)
        {
            var categoria = await _context.Categorias.FirstOrDefaultAsync(c => c.IdCategoria == id);
            if (categoria == null)
            {
                return NotFound();
            }

            await _access.ValidarAccesoYRolAsync(User, categoria.EmpresaId, "AdminEmpresa", "AlmacenCompras");
            // VALIDACIÓN: No borrar si hay productos usando esta categoría
            // Asume que tu tabla de productos se llama _context.Productos y tiene el campo IdCategoria
            bool enUso = await _context.Productos.AnyAsync(p => p.IdCategoria == id && p.EmpresaId == categoria.EmpresaId);
            
            if (enUso)
            {
                // Retornamos BadRequest con JSON para que el frontend lo capture
                return BadRequest(new { message = "No se puede eliminar: Hay productos asignados a esta categoría." });
            }

            _context.Categorias.Remove(categoria);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Categoría eliminada." });
        }

        private bool CategoriaExists(int id)
        {
            return _context.Categorias.Any(e => e.IdCategoria == id);
        }
    }
}
