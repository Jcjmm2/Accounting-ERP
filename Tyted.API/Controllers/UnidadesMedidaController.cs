using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class UnidadesMedidaController : ControllerBase
{
    private readonly TytedContext _context;
    private readonly EmpresaAccessService _access;

    public UnidadesMedidaController(TytedContext context, EmpresaAccessService access)
    {
        _context = context;
        _access = access;
    }

    // GET: api/UnidadesMedida
    // Endpoint simple para obtener la lista completa del catálogo
    [HttpGet]
    public async Task<ActionResult<IEnumerable<UnidadMedida>>> GetUnidadesMedida([FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
        return await _context.UnidadesMedida.ToListAsync();
    }

    private async Task ValidarGestionUnidadesAsync(int? empresaId)
    {
        if (empresaId.HasValue && empresaId.Value > 0)
        {
            await _access.ValidarAccesoYRolAsync(User, empresaId.Value, "AdminEmpresa", "AlmacenCompras");
            return;
        }

        if (await _access.EsAdminSistemaAsync(User))
            return;

        var usuarioId = _access.GetUsuarioId(User)
            ?? throw new ForbiddenAccessException("Token sin usuario válido.");

        var empresasPermitidas = await _context.UsuariosEmpresas
            .AsNoTracking()
            .Where(ue => ue.UsuarioId == usuarioId && ue.Activo)
            .Select(ue => ue.EmpresaId)
            .ToListAsync();

        foreach (var empId in empresasPermitidas)
        {
            var rol = await _access.ObtenerRolEfectivoAsync(User, empId);
            if (string.Equals(rol, "AdminEmpresa", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rol, "AlmacenCompras", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        throw new ForbiddenAccessException("Solo AdministradorSistema, AdminEmpresa o AlmacenCompras pueden gestionar unidades de medida.");
    }

    // POST: api/UnidadesMedida (Para crear GRAMO, KILO, etc.)
    [HttpPost]
    public async Task<ActionResult<UnidadMedida>> PostUnidad([FromBody] UnidadMedida unidad, [FromQuery] int? empresaId = null)
    {
        await ValidarGestionUnidadesAsync(empresaId);
        if (string.IsNullOrWhiteSpace(unidad?.NombreUnidad))
            return BadRequest(new { message = "El nombre de la unidad es obligatorio." });

        unidad.NombreUnidad = unidad.NombreUnidad.Trim().ToUpperInvariant();
        if (await _context.UnidadesMedida.AnyAsync(u => u.NombreUnidad.ToUpper() == unidad.NombreUnidad))
            return Conflict(new { message = $"La unidad {unidad.NombreUnidad} ya existe." });

        _context.UnidadesMedida.Add(unidad);
        await _context.SaveChangesAsync();
        return CreatedAtAction(nameof(GetUnidadesMedida), new { id = unidad.IdUnidad, empresaId = empresaId ?? 1 }, unidad);
    }

    // PUT: api/UnidadesMedida/5 (Modificar)
    [HttpPut("{id}")]
    public async Task<IActionResult> PutUnidad(int id, [FromBody] UnidadMedida unidad, [FromQuery] int? empresaId = null)
    {
        await ValidarGestionUnidadesAsync(empresaId);
        if (id != unidad.IdUnidad) return BadRequest();

        // REGLA: Verificar si la unidad ya está en uso en ProductosUnidad
        bool tieneMovimientos = await _context.ProductosUnidad.AnyAsync(u => u.IdUnidad == id);

        if (tieneMovimientos)
        {
            return BadRequest("No se puede modificar la unidad porque ya está asociada a productos con precios y costos.");
        }

        unidad.NombreUnidad = (unidad.NombreUnidad ?? string.Empty).Trim().ToUpperInvariant();
        _context.Entry(unidad).State = EntityState.Modified;
        await _context.SaveChangesAsync();

        return NoContent();
    }

    // DELETE: api/UnidadesMedida/5 (Anular/Eliminar)
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteUnidad(int id, [FromQuery] int? empresaId = null)
    {
        await ValidarGestionUnidadesAsync(empresaId);
        var unidad = await _context.UnidadesMedida.FindAsync(id);
        if (unidad == null) return NotFound();

        // REGLA: Verificar si tiene movimientos
        bool tieneMovimientos = await _context.ProductosUnidad.AnyAsync(u => u.IdUnidad == id);

        if (tieneMovimientos)
        {
            return BadRequest("No se puede eliminar la unidad. Está en uso en el inventario.");
        }

        _context.UnidadesMedida.Remove(unidad);
        await _context.SaveChangesAsync();

        return NoContent();
    }
}

