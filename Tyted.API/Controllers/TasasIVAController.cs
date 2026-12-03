using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;
using System.Collections.Generic;
using System.Threading.Tasks;

[Route("api/[controller]")]
[Authorize]
[ApiController]
public class TasasIVAController : ControllerBase
{
    private readonly TytedContext _context;
    private readonly EmpresaAccessService _access;

    public TasasIVAController(TytedContext context, EmpresaAccessService access)
    {
        _context = context;
        _access = access;
    }

    // GET: /api/TasasIVA
    [HttpGet]
    public async Task<ActionResult<IEnumerable<TasaIVA>>> GetTasas([FromQuery] int empresaId)
    {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
        var list = await _context.TasasIVA.AsNoTracking().ToListAsync();
        return Ok(list);
    }
    
}
