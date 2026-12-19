using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class FacturaController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public FacturaController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        [HttpGet("imprimir/{ventaId}")]
        public async Task<IActionResult> GenerarFactura(int ventaId)
        {
            // Cargamos primero la venta para resolver su tenant; nunca usamos la primera empresa.
            var venta = await _context.Ventas
                .Include(v => v.Cliente)
                .Include(v => v.Detalles)
                .FirstOrDefaultAsync(v => v.VentaId == ventaId);

            if (venta == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, venta.EmpresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var empresa = await _context.Empresa
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == venta.EmpresaId);
            if (empresa == null) return NotFound("No se encontraron datos fiscales de la empresa de la venta.");
            if (venta.Cliente != null && venta.Cliente.EmpresaId != venta.EmpresaId)
                return BadRequest("El cliente asociado a la factura no pertenece a la empresa emisora.");

            var configMoneda = await _context.EmpresaConfigs
                .AsNoTracking()
                .Where(c => c.Clave == "ModoImpresionFactura"
                    && (c.EmpresaId == venta.EmpresaId || c.EmpresaId == null))
                .OrderByDescending(c => c.EmpresaId == venta.EmpresaId)
                .FirstOrDefaultAsync();
            string modo = configMoneda?.Valor ?? "AMBAS";

            // 4. Estructuramos el reporte para el frontend
            var reporte = new
            {
                Empresa = empresa,
                Factura = new
                {
                    venta.VentaId,
                    venta.TipoDocumento,
                    venta.EstadoFiscal,
                    venta.FacturaOrigenId,
                    venta.NumeroFactura,
                    Fecha = venta.FechaVenta,
                    // Usamos la relación para obtener datos del cliente de forma segura
                    ClienteNombre = venta.Cliente != null ? venta.Cliente.Nombre : "Cliente General",
                    ClienteRif = venta.Cliente != null ? venta.Cliente.Rif : "V000000000",
                    venta.MetodoPago,
                    venta.TasaDeCambio,
                    
                    // Aplicamos lógica de visibilidad según el modo (USD/VES/AMBAS)
                    SubtotalBase = (modo == "AMBAS" || modo == "SOLO_BASE") ? venta.SubtotalMonedaBase : (decimal?)null,
                    TotalBase = (modo == "AMBAS" || modo == "SOLO_BASE") ? venta.TotalMonedaBase : (decimal?)null,
            
                    SubtotalExt = (modo == "AMBAS" || modo == "SOLO_EXT") ? venta.SubtotalMonedaExt : (decimal?)null,
                    TotalExt = (modo == "AMBAS" || modo == "SOLO_EXT") ? venta.TotalMonedaExt : (decimal?)null,
            
                    Items = venta.Detalles.Select(d => new {
                        d.CodigoProd,
                        d.NombreUnidad, 
                        d.Cantidad,
                        Precio = (modo == "SOLO_EXT") ? d.PrecioUnitarioMonedaExt : d.PrecioUnitarioMonedaBase,
                        TotalLinea = (modo == "SOLO_EXT") ? d.TotalLineaMonedaExt : d.TotalLineaMonedaBase
                    })
                }
            };

            return Ok(reporte);
        }

        [HttpGet("reporte-ventas")]
        public async Task<IActionResult> GetReporteVentas(
            [FromQuery] DateTime desde,
            [FromQuery] DateTime hasta,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");
            // Ajustamos las fechas para cubrir el rango completo de tiempo (00:00:00 a 23:59:59)
            var fechaInicio = desde.Date;
            var fechaFin = hasta.Date.AddDays(1).AddTicks(-1);

            var ventas = await _context.Ventas
                .Include(v => v.Cliente) 
                .Include(v => v.Detalles)
                .Where(v => v.EmpresaId == empresaId && v.FechaVenta >= fechaInicio && v.FechaVenta <= fechaFin)
                .OrderByDescending(v => v.FechaVenta)
                .Select(v => new {
                    v.VentaId,
                    v.TipoDocumento,
                    v.EstadoFiscal,
                    v.FacturaOrigenId,
                    v.NumeroFactura,
                    Fecha = v.FechaVenta,
                    // Acceso corregido mediante la relación configurada en el modelo
                    Cliente = v.Cliente != null ? v.Cliente.Nombre : "Cliente General",
                    MontoTotalUSD = v.TipoDocumento == "NC" ? -v.TotalMonedaBase : v.TotalMonedaBase,
                    v.MetodoPago,
                    v.IsAnulada,
                    Articulos = v.Detalles.Count()
                })
                .ToListAsync();

            return Ok(ventas);
        }
    }
}