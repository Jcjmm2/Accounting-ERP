using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class CasheaController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly CasheaService _cashea;

        public CasheaController(TytedContext context, EmpresaAccessService access, CasheaService cashea)
        {
            _context = context;
            _access = access;
            _cashea = cashea;
        }

        [HttpGet("config")]
        public async Task<IActionResult> GetConfig([FromQuery] int empresaId)
        {
            if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            var cfg = await _cashea.EnsureConfigAsync(empresaId);
            return Ok(cfg);
        }

        [HttpPut("config")]
        public async Task<IActionResult> GuardarConfig([FromBody] CasheaConfigEmpresa dto)
        {
            if (dto == null || dto.EmpresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            var cfg = await _cashea.EnsureConfigAsync(dto.EmpresaId);
            cfg.CasaBolsaNombre = dto.CasaBolsaNombre;
            cfg.CasaBolsaRif = dto.CasaBolsaRif;
            cfg.CuentaCxcCasheaCodigo = string.IsNullOrWhiteSpace(dto.CuentaCxcCasheaCodigo) ? cfg.CuentaCxcCasheaCodigo : dto.CuentaCxcCasheaCodigo.Trim();
            cfg.CuentaCxcReintegroCodigo = string.IsNullOrWhiteSpace(dto.CuentaCxcReintegroCodigo) ? cfg.CuentaCxcReintegroCodigo : dto.CuentaCxcReintegroCodigo.Trim();
            cfg.CuentaGastoComisionCodigo = string.IsNullOrWhiteSpace(dto.CuentaGastoComisionCodigo) ? cfg.CuentaGastoComisionCodigo : dto.CuentaGastoComisionCodigo.Trim();
            cfg.CuentaGastoFactoringCodigo = string.IsNullOrWhiteSpace(dto.CuentaGastoFactoringCodigo) ? cfg.CuentaGastoFactoringCodigo : dto.CuentaGastoFactoringCodigo.Trim();
            cfg.CuentaDiferencialIngresoCodigo = string.IsNullOrWhiteSpace(dto.CuentaDiferencialIngresoCodigo) ? cfg.CuentaDiferencialIngresoCodigo : dto.CuentaDiferencialIngresoCodigo.Trim();
            cfg.CuentaDiferencialGastoCodigo = string.IsNullOrWhiteSpace(dto.CuentaDiferencialGastoCodigo) ? cfg.CuentaDiferencialGastoCodigo : dto.CuentaDiferencialGastoCodigo.Trim();
            cfg.CuentaAjusteRedondeoCodigo = string.IsNullOrWhiteSpace(dto.CuentaAjusteRedondeoCodigo) ? cfg.CuentaAjusteRedondeoCodigo : dto.CuentaAjusteRedondeoCodigo.Trim();
            cfg.PorcentajeIslrComision = dto.PorcentajeIslrComision;
            cfg.AplicaRetencionIva = dto.AplicaRetencionIva;
            cfg.PorcentajeRetencionIva = dto.PorcentajeRetencionIva;
            await _context.SaveChangesAsync();
            return Ok(cfg);
        }

        [HttpGet("planes")]
        public async Task<IActionResult> GetPlanes([FromQuery] int empresaId)
        {
            if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            await _cashea.EnsureConfigAsync(empresaId);
            var planes = await _context.PlanesCashea
                .AsNoTracking()
                .Where(p => p.EmpresaId == empresaId)
                .OrderBy(p => p.Id)
                .ToListAsync();
            return Ok(planes);
        }

        [HttpPost("planes")]
        public async Task<IActionResult> CrearPlan([FromBody] PlanCashea dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || string.IsNullOrWhiteSpace(dto.Nombre))
                return BadRequest(new { message = "EmpresaId y Nombre del plan son obligatorios." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            if (Math.Abs(dto.PorcentajeInicial + dto.PorcentajeFinanciado - 100m) > 0.01m)
                return BadRequest(new { message = "Inicial + Financiado debe sumar 100%." });
            if (Math.Abs(dto.PorcentajeAsumeClinica + dto.PorcentajeAsumeMedico - 100m) > 0.01m)
                return BadRequest(new { message = "El prorrateo Clínica + Médico debe sumar 100%." });

            dto.Id = 0;
            dto.Nombre = dto.Nombre.Trim();
            _context.PlanesCashea.Add(dto);
            await _context.SaveChangesAsync();
            return Ok(dto);
        }

        [HttpPut("planes/{id}")]
        public async Task<IActionResult> ActualizarPlan(int id, [FromBody] PlanCashea dto)
        {
            var existente = await _context.PlanesCashea.FirstOrDefaultAsync(p => p.Id == id);
            if (existente == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "Contador");

            if (Math.Abs(dto.PorcentajeInicial + dto.PorcentajeFinanciado - 100m) > 0.01m)
                return BadRequest(new { message = "Inicial + Financiado debe sumar 100%." });
            if (Math.Abs(dto.PorcentajeAsumeClinica + dto.PorcentajeAsumeMedico - 100m) > 0.01m)
                return BadRequest(new { message = "El prorrateo Clínica + Médico debe sumar 100%." });

            existente.Nombre = dto.Nombre.Trim();
            existente.PorcentajeInicial = dto.PorcentajeInicial;
            existente.PorcentajeFinanciado = dto.PorcentajeFinanciado;
            existente.PorcentajeComisionTec = dto.PorcentajeComisionTec;
            existente.AplicaIvaComision = dto.AplicaIvaComision;
            existente.PorcentajeDescuentoFactoring = dto.PorcentajeDescuentoFactoring;
            existente.PorcentajeAsumeClinica = dto.PorcentajeAsumeClinica;
            existente.PorcentajeAsumeMedico = dto.PorcentajeAsumeMedico;
            existente.ModoProrrateo = string.IsNullOrWhiteSpace(dto.ModoProrrateo) ? existente.ModoProrrateo : dto.ModoProrrateo;
            existente.FechaVigenciaDesde = dto.FechaVigenciaDesde;
            existente.FechaVigenciaHasta = dto.FechaVigenciaHasta;
            existente.Activo = dto.Activo;
            await _context.SaveChangesAsync();
            return Ok(existente);
        }

        [HttpGet("ordenes")]
        public async Task<IActionResult> GetOrdenes([FromQuery] int empresaId, [FromQuery] string? estado = null)
        {
            if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var q = _context.OrdenesCashea
                .AsNoTracking()
                .Include(o => o.Venta)
                .ThenInclude(v => v!.Cliente)
                .Include(o => o.PlanCashea)
                .Where(o => o.EmpresaId == empresaId);

            if (!string.IsNullOrWhiteSpace(estado))
                q = q.Where(o => o.Estado == estado);

            var ordenes = await q.OrderByDescending(o => o.FechaEmision).ToListAsync();
            return Ok(ordenes);
        }

        [HttpGet("lotes")]
        public async Task<IActionResult> GetLotes([FromQuery] int empresaId)
        {
            if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");

            var lotes = await _context.LotesLiquidacionCashea
                .AsNoTracking()
                .Include(l => l.Detalles)
                .Where(l => l.EmpresaId == empresaId)
                .OrderByDescending(l => l.FechaLiquidacion)
                .ToListAsync();
            return Ok(lotes);
        }

        [HttpPost("lotes/importar")]
        public async Task<IActionResult> PrevisualizarLote([FromBody] ImportarLoteCasheaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");
            var res = await _cashea.PrevisualizarLoteAsync(dto.EmpresaId, dto);
            return Ok(res);
        }

        [HttpPost("lotes/liquidar")]
        public async Task<IActionResult> LiquidarLote([FromBody] LiquidarLoteCasheaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");
            try
            {
                var usuarioId = _access.GetUsuarioId(User) ?? 1;
                var lote = await _cashea.LiquidarLoteSemanalAsync(dto.EmpresaId, dto, usuarioId);
                return Ok(lote);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("revaluar-cierre-mes")]
        public async Task<IActionResult> RevaluarCierreMes([FromBody] RevaluarCierreCasheaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");
            try
            {
                var usuarioId = _access.GetUsuarioId(User) ?? 1;
                var res = await _cashea.RevaluarCierreMesAsync(dto.EmpresaId, dto.FechaCierre, dto.TasaCierreBCV, usuarioId);
                return Ok(res);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("reportes/rentabilidad")]
        public async Task<IActionResult> GetRentabilidad(
            [FromQuery] int empresaId,
            [FromQuery] DateTime? desde = null,
            [FromQuery] DateTime? hasta = null)
        {
            if (empresaId <= 0) return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");
            var rep = await _cashea.GetReporteRentabilidadAsync(empresaId, desde, hasta);
            return Ok(rep);
        }
    }

    public class RevaluarCierreCasheaDto
    {
        public int EmpresaId { get; set; }
        public DateTime FechaCierre { get; set; }
        public decimal TasaCierreBCV { get; set; }
    }
}
