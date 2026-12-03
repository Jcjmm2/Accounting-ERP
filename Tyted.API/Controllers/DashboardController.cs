using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{

    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class DashboardController : ControllerBase
    {
        private readonly EstadisticasService _estadisticasService;
        private readonly EmpresaAccessService _access;
        public DashboardController(EstadisticasService estadisticasService, EmpresaAccessService access)
          {
            _estadisticasService = estadisticasService;
            _access = access;
          }

        [HttpGet("resumen-gerencial")]
        public async Task<IActionResult> GetResumen([FromQuery] int empresaId)
        {
        if (empresaId <= 0)
            return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
        await _access.ValidarAccesoYRolAsync(User, empresaId,
            "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
        var data = await _estadisticasService.GetDashboardAsync(empresaId);
        return Ok(data);
        }
    }
}