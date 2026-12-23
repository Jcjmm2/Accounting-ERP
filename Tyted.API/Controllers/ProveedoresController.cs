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
    // Endpoint: GET /api/Proveedores?rif={value}&razonsocial={value}&q={term}&incluirInactivos=true
    // ====================================================================
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Proveedor>>> GetProveedores(
        [FromQuery] string? rif,
        [FromQuery] string? razonsocial,
        [FromQuery] int empresaId,
        [FromQuery] bool incluirInactivos = false,
        [FromQuery] string? q = null)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");

        IQueryable<Proveedor> query = _context.Proveedores
            .AsNoTracking()
            .Include(p => p.ConceptoIslrSugerido);

        query = query.Where(p => p.EmpresaId == empresaId);
        if (!incluirInactivos)
            query = query.Where(p => p.Activo);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var termNom = IdentificacionFiscalHelper.NormalizarTextoMaestro(q);
            var termDoc = IdentificacionFiscalHelper.LimpiarParaComparacion(q);
            query = query.Where(p =>
                ((p.Razonsocial ?? "").ToUpper().Contains(termNom)) ||
                (termDoc.Length > 0 && (p.RIF ?? "").Replace("-", "").Replace(".", "").ToUpper().Contains(termDoc)));
        }

        if (!string.IsNullOrEmpty(razonsocial))
        {
            var termNom = IdentificacionFiscalHelper.NormalizarTextoMaestro(razonsocial);
            query = query.Where(p => (p.Razonsocial ?? "").ToUpper().Contains(termNom));
        }

        if (!string.IsNullOrEmpty(rif))
        {
            var termRif = IdentificacionFiscalHelper.LimpiarParaComparacion(rif);
            query = query.Where(p => (p.RIF ?? "").Replace("-", "").Replace(".", "").ToUpper().Contains(termRif));
        }

        return await query.OrderBy(p => p.Razonsocial).ToListAsync();
    }

    // ====================================================================
    // 2. GET Buscador (RIF o Razón Social)
    // Endpoint: GET /api/Proveedores/Buscar?q={term}&empresaId={id}
    // ====================================================================
    [HttpGet("Buscar")]
    public async Task<ActionResult<IEnumerable<Proveedor>>> BuscarProveedores(
        [FromQuery] string? q,
        [FromQuery] int empresaId,
        [FromQuery] bool incluirInactivos = false)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");

        var baseQuery = _context.Proveedores
            .AsNoTracking()
            .Include(p => p.ConceptoIslrSugerido)
            .Where(p => p.EmpresaId == empresaId);

        if (!incluirInactivos)
            baseQuery = baseQuery.Where(p => p.Activo);

        if (string.IsNullOrWhiteSpace(q))
            return Ok(await baseQuery.OrderBy(p => p.Razonsocial).ToListAsync());

        string term = IdentificacionFiscalHelper.NormalizarTextoMaestro(q);
        string termDoc = IdentificacionFiscalHelper.LimpiarParaComparacion(q);

        var proveedores = await baseQuery
            .Where(p =>
                (p.Razonsocial != null && p.Razonsocial.ToUpper().Contains(term)) ||
                (p.RIF != null && termDoc.Length > 0 && p.RIF.Replace("-", "").Replace(".", "").ToUpper().Contains(termDoc)))
            .OrderBy(p => p.Razonsocial)
            .ToListAsync();

        return Ok(proveedores);
    }

    // ====================================================================
    // 3. GET por ID (Leer un proveedor específico)
    // ====================================================================
    [HttpGet("{id}")]
    public async Task<ActionResult<Proveedor>> GetProveedor(int id)
    {
        var proveedor = await _context.Proveedores
            .Include(p => p.ConceptoIslrSugerido)
            .FirstOrDefaultAsync(p => p.CodigoProv == id);

        if (proveedor == null)
        {
            return NotFound();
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

        var err = await ValidarYNormalizarProveedorAsync(proveedor, proveedor.EmpresaId);
        if (err != null) return BadRequest(err);

        var rifsExistentes = await _context.Proveedores
            .AsNoTracking()
            .Where(p => p.EmpresaId == proveedor.EmpresaId && p.RIF != null)
            .Select(p => new { p.CodigoProv, p.RIF, p.Razonsocial })
            .ToListAsync();
        var duplicado = rifsExistentes.FirstOrDefault(p =>
            IdentificacionFiscalHelper.LimpiarParaComparacion(p.RIF) == proveedor.RIF);
        if (duplicado != null)
            return Conflict(new { message = $"Ya existe un proveedor registrado con el RIF {proveedor.RIF} ({duplicado.Razonsocial})." });

        proveedor.Activo = true;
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
            return BadRequest(new { message = "Identificador de proveedor inconsistente." });

        var existente = await _context.Proveedores.FirstOrDefaultAsync(p => p.CodigoProv == id);
        if (existente == null) return NotFound();
        await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "Contador", "AlmacenCompras");
        if (proveedor.EmpresaId != existente.EmpresaId)
            return BadRequest(new { message = "No se puede cambiar la empresa del proveedor." });

        var err = await ValidarYNormalizarProveedorAsync(proveedor, existente.EmpresaId);
        if (err != null) return BadRequest(err);

        var rifCambio = IdentificacionFiscalHelper.LimpiarParaComparacion(existente.RIF) != proveedor.RIF;
        if (rifCambio && await TieneHistorialFiscalAsync(id, existente.EmpresaId))
        {
            if (!proveedor.ConfirmarCambioRifConHistorial)
            {
                return Conflict(new
                {
                    message = "Este proveedor ya tiene historial fiscal (compras, gastos o retenciones). Para modificar su RIF se requiere confirmación explícita de AdminEmpresa / AdministradorSistema.",
                    requiereConfirmacionSupervisor = true
                });
            }
            await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa");
        }

        var rifsExistentes = await _context.Proveedores
            .AsNoTracking()
            .Where(p => p.EmpresaId == existente.EmpresaId && p.CodigoProv != id && p.RIF != null)
            .Select(p => new { p.CodigoProv, p.RIF, p.Razonsocial })
            .ToListAsync();
        var duplicado = rifsExistentes.FirstOrDefault(p =>
            IdentificacionFiscalHelper.LimpiarParaComparacion(p.RIF) == proveedor.RIF);
        if (duplicado != null)
            return Conflict(new { message = $"Ya existe otro proveedor registrado con el RIF {proveedor.RIF} ({duplicado.Razonsocial})." });

        _context.Entry(existente).CurrentValues.SetValues(proveedor);

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!await _context.Proveedores.AnyAsync(e => e.CodigoProv == id))
                return NotFound();
            throw;
        }

        return Ok(existente);
    }

    [HttpPatch("{id}/estado")]
    public async Task<IActionResult> CambiarEstadoProveedor(int id, [FromBody] CambiarEstadoProveedorDto dto)
    {
        var proveedor = await _context.Proveedores.FirstOrDefaultAsync(p => p.CodigoProv == id);
        if (proveedor == null) return NotFound(new { message = "Proveedor no encontrado." });

        await _access.ValidarAccesoYRolAsync(User, proveedor.EmpresaId, "AdminEmpresa", "Contador", "AlmacenCompras");
        proveedor.Activo = dto?.Activo ?? !proveedor.Activo;
        await _context.SaveChangesAsync();

        return Ok(new
        {
            message = proveedor.Activo ? "Proveedor reactivado correctamente." : "Proveedor inactivado correctamente.",
            proveedor
        });
    }

    // ====================================================================
    // 6. DELETE (Eliminación segura / Inactivación lógica si tiene historial)
    // ====================================================================
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProveedor(int id)
    {
        var proveedor = await _context.Proveedores.FindAsync(id);
        if (proveedor == null) return NotFound();

        await _access.ValidarAccesoYRolAsync(User, proveedor.EmpresaId, "AdminEmpresa", "Contador", "AlmacenCompras");

        if (await TieneHistorialFiscalAsync(id, proveedor.EmpresaId))
        {
            proveedor.Activo = false;
            await _context.SaveChangesAsync();
            return Ok(new
            {
                message = "El proveedor posee historial fiscal (compras, gastos, CxP o retenciones); se inactivó (Activo = false) para preservar los registros.",
                inactivado = true,
                proveedor
            });
        }

        _context.Proveedores.Remove(proveedor);
        await _context.SaveChangesAsync();
        return Ok(new { message = "Proveedor eliminado definitivamente.", inactivado = false });
    }

    private async Task<bool> TieneHistorialFiscalAsync(int codigoProv, int empresaId)
    {
        if (await _context.Compras.AsNoTracking().AnyAsync(c => c.EmpresaId == empresaId && c.CodigoProv == codigoProv))
            return true;
        if (await _context.Gastos.AsNoTracking().AnyAsync(g => g.EmpresaId == empresaId && g.CodigoProv == codigoProv))
            return true;
        return await _context.CuentasPorPagar.AsNoTracking()
            .AnyAsync(c => c.EmpresaId == empresaId && ((c.Compra != null && c.Compra.CodigoProv == codigoProv) || (c.Gasto != null && c.Gasto.CodigoProv == codigoProv)));
    }

    private async Task<object?> ValidarYNormalizarProveedorAsync(Proveedor proveedor, int empresaId)
    {
        proveedor.Razonsocial = IdentificacionFiscalHelper.NormalizarTextoMaestro(proveedor.Razonsocial);
        proveedor.Direccion = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(proveedor.Direccion);
        proveedor.Contacto = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(proveedor.Contacto);
        proveedor.Telefono = string.IsNullOrWhiteSpace(proveedor.Telefono) ? null : proveedor.Telefono.Trim();
        proveedor.Email = string.IsNullOrWhiteSpace(proveedor.Email) ? null : proveedor.Email.Trim();

        if (string.IsNullOrWhiteSpace(proveedor.Razonsocial))
            return new { message = "La razón social del proveedor es obligatoria." };

        var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
            proveedor.RIF,
            tipoIdentificacion: "RIF",
            exigirRif: true,
            permitirClienteEventual: false);
        if (!resDoc.EsValido)
            return new { message = resDoc.Error, dvSugerido = resDoc.DvSugerido };
        proveedor.RIF = resDoc.Canonico;

        if (!string.IsNullOrWhiteSpace(proveedor.Email))
        {
            var emailAttr = new System.ComponentModel.DataAnnotations.EmailAddressAttribute();
            if (!emailAttr.IsValid(proveedor.Email))
                return new { message = "El formato del correo electrónico no es válido." };
        }

        if (string.IsNullOrWhiteSpace(proveedor.PersonaISLR))
        {
            var pref = proveedor.RIF.Length > 0 ? proveedor.RIF[0] : 'J';
            proveedor.PersonaISLR = (pref is 'V' or 'E') ? "PNR" : "PJD";
        }
        else
        {
            proveedor.PersonaISLR = proveedor.PersonaISLR.Trim().ToUpperInvariant();
            if (proveedor.PersonaISLR is not ("PNR" or "PNNR" or "PJD" or "PJND"))
                return new { message = "PersonaISLR debe ser PNR, PNNR, PJD o PJND." };
        }

        proveedor.CondicionIva = string.IsNullOrWhiteSpace(proveedor.CondicionIva)
            ? "Ordinario"
            : proveedor.CondicionIva.Trim();
        if (proveedor.CondicionIva is not ("Ordinario" or "Especial" or "Formal" or "EntePublico"))
            return new { message = "CondicionIva debe ser Ordinario, Especial, Formal o EntePublico." };

        if (proveedor.PorcentajeRetencionIvaHabitual.HasValue && proveedor.PorcentajeRetencionIvaHabitual.Value is not (0 or 75 or 100))
            return new { message = "El porcentaje habitual de retención IVA debe ser nulo (regla empresa), 0, 75 o 100." };

        if (proveedor.DiasCredito < 0 || proveedor.DiasCredito > 365)
            return new { message = "Los días de crédito deben estar entre 0 y 365." };

        if (proveedor.ConceptoIslrSugeridoId.HasValue)
        {
            var existeConcepto = await _context.ConceptosOperacionales.AsNoTracking()
                .AnyAsync(c => c.Id == proveedor.ConceptoIslrSugeridoId.Value && c.EmpresaId == empresaId && c.TipoOperacion == "ISLR");
            if (!existeConcepto)
                return new { message = "El concepto ISLR sugerido no existe o no pertenece al catálogo ISLR de esta empresa." };
        }

        if (proveedor.CuentaContableCxpId.HasValue)
        {
            var cta = await _context.CuentasContables.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == proveedor.CuentaContableCxpId.Value && c.EmpresaId == empresaId);
            if (cta == null || !cta.Activa || !cta.EsMovimiento)
                return new { message = "La cuenta contable CxP seleccionada debe estar activa y ser de movimiento." };
            proveedor.Cuentaasociadaconta = cta.CodigoCuenta;
        }
        else if (!string.IsNullOrWhiteSpace(proveedor.Cuentaasociadaconta))
        {
            proveedor.Cuentaasociadaconta = proveedor.Cuentaasociadaconta.Trim();
            var ctaId = await _context.CuentasContables.AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.CodigoCuenta == proveedor.Cuentaasociadaconta && c.Activa && c.EsMovimiento)
                .Select(c => (int?)c.Id)
                .FirstOrDefaultAsync();
            proveedor.CuentaContableCxpId = ctaId;
        }
        else
        {
            proveedor.Cuentaasociadaconta = null;
        }

        return null;
    }
}

public class CambiarEstadoProveedorDto
{
    public bool Activo { get; set; }
}