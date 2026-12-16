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
            return await _context.Categorias
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId)
                .OrderBy(c => c.Nombre)
                .ToListAsync();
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

            var errFiscal = await NormalizarYValidarCategoriaFiscalAsync(categoria);
            if (errFiscal != null)
                return BadRequest(new { message = errFiscal });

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

            var errFiscal = await NormalizarYValidarCategoriaFiscalAsync(categoria, id);
            if (errFiscal != null)
                return BadRequest(new { message = errFiscal });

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

        private async Task<string?> NormalizarYValidarCategoriaFiscalAsync(Categoria categoria, int? idActual = null)
        {
            var modosPermitidos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "DETALLADO",
                "AGRUPADO_CATEGORIA",
                "INTEGRADO_A_SERVICIO"
            };

            var modo = string.IsNullOrWhiteSpace(categoria.ModoImpresionFiscal)
                ? "AGRUPADO_CATEGORIA"
                : categoria.ModoImpresionFiscal.Trim().ToUpperInvariant();

            if (!modosPermitidos.Contains(modo))
                return "ModoImpresionFiscal inválido. Valores permitidos: DETALLADO, AGRUPADO_CATEGORIA o INTEGRADO_A_SERVICIO.";

            categoria.ModoImpresionFiscal = modo;
            categoria.EtiquetaFiscalResumen = string.IsNullOrWhiteSpace(categoria.EtiquetaFiscalResumen)
                ? null
                : categoria.EtiquetaFiscalResumen.Trim();
            categoria.CategoriaPadreFiscal = null;

            if (categoria.CategoriaPadreFiscalId.HasValue && categoria.CategoriaPadreFiscalId.Value > 0)
            {
                if (idActual.HasValue && categoria.CategoriaPadreFiscalId.Value == idActual.Value)
                    return "Una categoría no puede asignarse a sí misma como categoría padre fiscal.";

                var existePadre = await _context.Categorias
                    .AsNoTracking()
                    .AnyAsync(c => c.IdCategoria == categoria.CategoriaPadreFiscalId.Value && c.EmpresaId == categoria.EmpresaId);
                if (!existePadre)
                    return "La categoría padre fiscal seleccionada no pertenece a esta empresa.";
            }
            else
            {
                categoria.CategoriaPadreFiscalId = null;
            }

            if (modo == "INTEGRADO_A_SERVICIO")
                categoria.EsInsumoDescartable = true;

            return null;
        }
    }
}
