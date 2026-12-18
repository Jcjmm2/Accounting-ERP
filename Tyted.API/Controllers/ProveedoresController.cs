using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class ProveedoresController : ControllerBase
{
    private readonly TytedContext _context;
    private readonly EmpresaAccessService _access;

    public ProveedoresController(TytedContext context, EmpresaAccessService access)
    {
        _context = context;
        _access = access;
    }

    // ====================================================================
    // 1. GET (Leer y Filtrar proveedores)
    // Endpoint: GET /api/Proveedores?rif={value}&razonsocial={value}
    // ====================================================================
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Proveedor>>> GetProveedores(
        [FromQuery] string? rif,
        [FromQuery] string? razonsocial,
        [FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
        // 1. Iniciar la consulta base (IQueryable permite construir la consulta sin ejecutarla)
        IQueryable<Proveedor> query = _context.Proveedores;

        query = query.Where(p => p.EmpresaId == empresaId);

        // 2. Aplicar filtro Razón Social (Búsqueda parcial, insensible a mayúsculas)
        if (!string.IsNullOrEmpty(razonsocial))
        {
            var termNom = IdentificacionFiscalHelper.NormalizarTextoMaestro(razonsocial);
            query = query.Where(p => (p.Razonsocial ?? "").ToUpper().Contains(termNom));
        }

        // 3. Aplicar filtro RIF (Búsqueda parcial, aplicada sobre el resultado del filtro anterior)
        if (!string.IsNullOrEmpty(rif))
        {
            var termRif = IdentificacionFiscalHelper.LimpiarParaComparacion(rif);
            query = query.Where(p => (p.RIF ?? "").Replace("-", "").Replace(".", "").ToUpper().Contains(termRif));
        }
        
        // 4. Ejecutar la consulta con todos los filtros aplicados
        return await query.ToListAsync();
    }
    
    // ====================================================================
    // 2. GET Buscador (NUEVO MÉTODO PARA DEBOUNCE DEL FRONT-END)
    // Endpoint: GET /api/Proveedores/Buscar?q={term}
    // ====================================================================
    [HttpGet("Buscar")] // << ESTO MAPEA LA RUTA /api/Proveedores/Buscar
    public async Task<ActionResult<IEnumerable<Proveedor>>> BuscarProveedores([FromQuery] string q, [FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
        // Validamos el mínimo de 3 caracteres, aunque React ya lo haga, es buena práctica del servidor.
        if (string.IsNullOrWhiteSpace(q) || q.Length < 3)
        {
            // Devolvemos 200 OK con una lista vacía para no generar error 400 en el navegador.
            return Ok(new List<Proveedor>()); 
        }

        string term = q.Trim().ToUpperInvariant();
        string termDoc = IdentificacionFiscalHelper.LimpiarParaComparacion(q);

        // Lógica de búsqueda: Busca si el término coincide en Razonsocial O en RIF
        var proveedores = await _context.Proveedores
            .Where(p => p.EmpresaId == empresaId &&
                        ((p.Razonsocial != null && p.Razonsocial.ToUpper().Contains(term)) ||
                        (p.RIF != null && termDoc.Length > 0 && p.RIF.Replace("-", "").Replace(".", "").ToUpper().Contains(termDoc)))
            )
            .ToListAsync();

        return Ok(proveedores); // Devuelve 200 OK con los resultados (o una lista vacía si no hay coincidencias)
    }

    // ====================================================================
    // 3. GET por ID (Leer un proveedor específico)
    // ====================================================================
    [HttpGet("{id}")]
    public async Task<ActionResult<Proveedor>> GetProveedor(int id)
    {
        var proveedor = await _context.Proveedores.FindAsync(id);

        if (proveedor == null)
        {
            return NotFound(); // 404
        }

        await _access.ValidarAccesoYRolAsync(User, proveedor.EmpresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
        return proveedor;
    }

    // ====================================================================
    // 4. POST (Crear un nuevo proveedor)
    // ====================================================================
    [HttpPost]
    public async Task<ActionResult<Proveedor>> PostProveedor(Proveedor proveedor)
    {
        if (proveedor == null || proveedor.EmpresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, proveedor.EmpresaId,
            "AdminEmpresa", "Contador", "AlmacenCompras");

        proveedor.Razonsocial = IdentificacionFiscalHelper.NormalizarTextoMaestro(proveedor.Razonsocial);
        proveedor.Direccion = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(proveedor.Direccion);
        proveedor.Contacto = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(proveedor.Contacto);

        if (string.IsNullOrWhiteSpace(proveedor.Razonsocial))
            return BadRequest(new { message = "La razón social del proveedor es obligatoria." });

        var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
            proveedor.RIF,
            tipoIdentificacion: "RIF",
            exigirRif: true,
            permitirClienteEventual: false);
        if (!resDoc.EsValido)
            return BadRequest(new { message = resDoc.Error, dvSugerido = resDoc.DvSugerido });

        proveedor.RIF = resDoc.Canonico;

        var rifsExistentes = await _context.Proveedores
            .AsNoTracking()
            .Where(p => p.EmpresaId == proveedor.EmpresaId && p.RIF != null)
            .Select(p => new { p.CodigoProv, p.RIF, p.Razonsocial })
            .ToListAsync();
        var duplicado = rifsExistentes.FirstOrDefault(p =>
            IdentificacionFiscalHelper.LimpiarParaComparacion(p.RIF) == proveedor.RIF);
        if (duplicado != null)
            return Conflict(new { message = $"Ya existe un proveedor registrado con el RIF {resDoc.Formateado} ({duplicado.Razonsocial})." });

        _context.Proveedores.Add(proveedor);
        await _context.SaveChangesAsync();
        
        return CreatedAtAction(nameof(GetProveedor), new { id = proveedor.CodigoProv }, proveedor);
    }

    // ====================================================================
    // 5. PUT (Actualizar un proveedor existente)
    // ====================================================================
    [HttpPut("{id}")]
    public async Task<IActionResult> PutProveedor(int id, Proveedor proveedor)
    {
        if (proveedor == null || id != proveedor.CodigoProv)
        {
            return BadRequest(); // 400
        }

        var existente = await _context.Proveedores.FirstOrDefaultAsync(p => p.CodigoProv == id);
        if (existente == null) return NotFound();
        await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "Contador", "AlmacenCompras");
        if (proveedor.EmpresaId != existente.EmpresaId)
            return BadRequest("No se puede cambiar la empresa del proveedor.");

        proveedor.Razonsocial = IdentificacionFiscalHelper.NormalizarTextoMaestro(proveedor.Razonsocial);
        proveedor.Direccion = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(proveedor.Direccion);
        proveedor.Contacto = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(proveedor.Contacto);

        if (string.IsNullOrWhiteSpace(proveedor.Razonsocial))
            return BadRequest(new { message = "La razón social del proveedor es obligatoria." });

        var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
            proveedor.RIF,
            tipoIdentificacion: "RIF",
            exigirRif: true,
            permitirClienteEventual: false);
        if (!resDoc.EsValido)
            return BadRequest(new { message = resDoc.Error, dvSugerido = resDoc.DvSugerido });

        proveedor.RIF = resDoc.Canonico;

        var rifsExistentes = await _context.Proveedores
            .AsNoTracking()
            .Where(p => p.EmpresaId == existente.EmpresaId && p.CodigoProv != id && p.RIF != null)
            .Select(p => new { p.CodigoProv, p.RIF, p.Razonsocial })
            .ToListAsync();
        var duplicado = rifsExistentes.FirstOrDefault(p =>
            IdentificacionFiscalHelper.LimpiarParaComparacion(p.RIF) == proveedor.RIF);
        if (duplicado != null)
            return Conflict(new { message = $"Ya existe otro proveedor registrado con el RIF {resDoc.Formateado} ({duplicado.Razonsocial})." });

        _context.Entry(existente).CurrentValues.SetValues(proveedor);

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!await _context.Proveedores.AnyAsync(e => e.CodigoProv == id))
            {
                return NotFound(); // 404
            }
            else
            {
                throw;
            }
        }

        return NoContent(); // 204
    }

    // ====================================================================
    // 6. DELETE (Eliminar un proveedor)
    // ====================================================================
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProveedor(int id)
    {
        var proveedor = await _context.Proveedores.FindAsync(id);
        
        if (proveedor == null)
        {
            return NotFound(); // 404
        }

        await _access.ValidarAccesoYRolAsync(User, proveedor.EmpresaId, "AdminEmpresa", "AlmacenCompras");
        _context.Proveedores.Remove(proveedor);
        await _context.SaveChangesAsync();

        return NoContent(); // 204
    }
}