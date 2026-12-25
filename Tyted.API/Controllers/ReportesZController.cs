using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ReportesZController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public ReportesZController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        [HttpGet]
        public async Task<IActionResult> GetReportesZ(
            [FromQuery] int empresaId,
            [FromQuery] DateTime? desde = null,
            [FromQuery] DateTime? hasta = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var query = _context.ReportesZFiscales
                .AsNoTracking()
                .Where(r => r.EmpresaId == empresaId);

            if (desde.HasValue)
                query = query.Where(r => r.FechaReporte.Date >= desde.Value.Date);
            if (hasta.HasValue)
                query = query.Where(r => r.FechaReporte.Date <= hasta.Value.Date);

            var lista = await query
                .OrderByDescending(r => r.FechaReporte)
                .ThenByDescending(r => r.Id)
                .ToListAsync();

            return Ok(lista);
        }

        [HttpPost]
        public async Task<IActionResult> RegistrarReporteZ([FromBody] RegistrarReporteZDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "EmpresaId es obligatorio." });
            if (string.IsNullOrWhiteSpace(dto.SerialMaquinaFiscal))
                return BadRequest(new { message = "SerialMaquinaFiscal es obligatorio." });
            if (string.IsNullOrWhiteSpace(dto.NumeroZ))
                return BadRequest(new { message = "NumeroZ es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            var serialNorm = dto.SerialMaquinaFiscal.Trim().ToUpperInvariant();
            var numeroZNorm = dto.NumeroZ.Trim();

            var duplicado = await _context.ReportesZFiscales
                .AsNoTracking()
                .AnyAsync(r => r.EmpresaId == dto.EmpresaId
                    && r.SerialMaquinaFiscal == serialNorm
                    && r.NumeroZ == numeroZNorm);
            if (duplicado)
                return Conflict(new { message = $"El Reporte Z #{numeroZNorm} del serial {serialNorm} ya fue registrado en esta empresa." });

            var fechaDia = (dto.FechaReporte ?? FechaVenezuelaHelper.AhoraVenezuela()).Date;
            var finDia = fechaDia.AddDays(1);

            var ventasDia = await _context.Ventas
                .Where(v => v.EmpresaId == dto.EmpresaId
                    && !v.IsAnulada
                    && v.EsDocumentoFiscal
                    && v.EstadoFiscal != "NO_FISCAL"
                    && v.FormatoEmision != "TICKET_NO_FISCAL"
                    && v.FechaVenta >= fechaDia
                    && v.FechaVenta < finDia
                    && (v.SerialMaquinaFiscal == serialNorm || v.FormatoEmision == "MAQUINA_FISCAL"))
                .ToListAsync();

            decimal totalErpBs = 0m;
            foreach (var v in ventasDia)
            {
                var signo = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                var totalDoc = v.TotalAPagarMonedaExt > 0m ? v.TotalAPagarMonedaExt : v.TotalMonedaExt;
                totalErpBs += signo * totalDoc;

                if (string.IsNullOrWhiteSpace(v.NumeroReporteZ))
                {
                    v.NumeroReporteZ = numeroZNorm;
                    if (string.IsNullOrWhiteSpace(v.SerialMaquinaFiscal))
                        v.SerialMaquinaFiscal = serialNorm;
                }
            }

            totalErpBs = Math.Round(totalErpBs, 2, MidpointRounding.AwayFromZero);
            var totalMaquinaBs = Math.Round(dto.TotalVentasDiariasBs, 2, MidpointRounding.AwayFromZero);
            var diferenciaBs = Math.Round(totalMaquinaBs - totalErpBs, 2, MidpointRounding.AwayFromZero);

            var facturasDia = ventasDia
                .Where(v => !string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(v.TipoDocumento, "ND", StringComparison.OrdinalIgnoreCase))
                .OrderBy(v => v.NumeroFactura)
                .ToList();
            var ncDia = ventasDia
                .Where(v => string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase))
                .OrderBy(v => v.NumeroFactura)
                .ToList();

            var usuarioId = _access.GetUsuarioId(User) ?? 1;

            var reporte = new ReporteZFiscal
            {
                EmpresaId = dto.EmpresaId,
                SerialMaquinaFiscal = serialNorm,
                NumeroZ = numeroZNorm,
                FechaReporte = fechaDia,
                FacturaDesde = !string.IsNullOrWhiteSpace(dto.FacturaDesde) ? dto.FacturaDesde.Trim() : facturasDia.FirstOrDefault()?.NumeroFactura,
                FacturaHasta = !string.IsNullOrWhiteSpace(dto.FacturaHasta) ? dto.FacturaHasta.Trim() : facturasDia.LastOrDefault()?.NumeroFactura,
                CantidadFacturas = dto.CantidadFacturas > 0 ? dto.CantidadFacturas : facturasDia.Count,
                NotaCreditoDesde = !string.IsNullOrWhiteSpace(dto.NotaCreditoDesde) ? dto.NotaCreditoDesde.Trim() : ncDia.FirstOrDefault()?.NumeroFactura,
                NotaCreditoHasta = !string.IsNullOrWhiteSpace(dto.NotaCreditoHasta) ? dto.NotaCreditoHasta.Trim() : ncDia.LastOrDefault()?.NumeroFactura,
                TotalExentoBs = Math.Round(dto.TotalExentoBs, 2, MidpointRounding.AwayFromZero),
                Base16Bs = Math.Round(dto.Base16Bs, 2, MidpointRounding.AwayFromZero),
                Iva16Bs = Math.Round(dto.Iva16Bs, 2, MidpointRounding.AwayFromZero),
                Base8Bs = Math.Round(dto.Base8Bs, 2, MidpointRounding.AwayFromZero),
                Iva8Bs = Math.Round(dto.Iva8Bs, 2, MidpointRounding.AwayFromZero),
                Base31Bs = Math.Round(dto.Base31Bs, 2, MidpointRounding.AwayFromZero),
                Iva31Bs = Math.Round(dto.Iva31Bs, 2, MidpointRounding.AwayFromZero),
                TotalIgtfBs = Math.Round(dto.TotalIgtfBs, 2, MidpointRounding.AwayFromZero),
                TotalVentasDiariasBs = totalMaquinaBs,
                TotalErpBs = totalErpBs,
                DiferenciaBs = diferenciaBs,
                UsuarioId = usuarioId,
                FechaRegistroUtc = DateTime.UtcNow
            };

            _context.ReportesZFiscales.Add(reporte);
            await _context.SaveChangesAsync();

            return Ok(reporte);
        }
    }

    public class RegistrarReporteZDto
    {
        public int EmpresaId { get; set; }
        public string SerialMaquinaFiscal { get; set; } = string.Empty;
        public string NumeroZ { get; set; } = string.Empty;
        public DateTime? FechaReporte { get; set; }
        public string? FacturaDesde { get; set; }
        public string? FacturaHasta { get; set; }
        public int CantidadFacturas { get; set; }
        public string? NotaCreditoDesde { get; set; }
        public string? NotaCreditoHasta { get; set; }
        public decimal TotalExentoBs { get; set; }
        public decimal Base16Bs { get; set; }
        public decimal Iva16Bs { get; set; }
        public decimal Base8Bs { get; set; }
        public decimal Iva8Bs { get; set; }
        public decimal Base31Bs { get; set; }
        public decimal Iva31Bs { get; set; }
        public decimal TotalIgtfBs { get; set; }
        public decimal TotalVentasDiariasBs { get; set; }
    }
}
