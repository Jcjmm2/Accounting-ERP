using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;
using Tyted.API.Helpers;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ReportesController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly IReportService _reportService;
        private readonly EmpresaAccessService _access;

        public ReportesController(TytedContext context, IReportService reportService, EmpresaAccessService access)
        {
            _context = context;
            _reportService = reportService;
            _access = access;
        }

        [HttpGet("cierre-caja-hoy")]
        public async Task<IActionResult> GetCierreCaja([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            var ahoraVzla = DateHelper.GetVenezuelaTime();
            var hoyInicio = ahoraVzla.Date;
            var hoyFin = hoyInicio.AddDays(1).AddTicks(-1);
            var empresa = await _context.Empresa.FirstOrDefaultAsync(e => e.Id == empresaId);

            // IMPORTANTE: Incluimos Detalles y Producto para poder armar el Top Productos
            var ventasHoy = await _context.Ventas
                .Include(v => v.Detalles)
                    .ThenInclude(d => d.Producto)
                .Where(v => v.EmpresaId == empresaId
                    && v.FechaVenta >= hoyInicio && v.FechaVenta <= hoyFin && !v.IsAnulada)
                .ToListAsync();

            if (ventasHoy == null || !ventasHoy.Any())
            {
                return Ok(new { message = "No hay ventas registradas el día de hoy." });
            }

            var reporte = new
            {
                Empresa = empresa,
                FechaReporte = hoyInicio.ToString("dd/MM/yyyy"),
                CantidadOperaciones = ventasHoy.Count,
        
                // Totales USD (NC resta)
                TotalUSD = Math.Round(ventasHoy.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.TotalMonedaBase), 2),
                SubtotalUSD = Math.Round(ventasHoy.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.SubtotalMonedaBase), 2),
                IvaUSD = Math.Round(ventasHoy.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.IvaMonedaBase), 2),

                // Totales VES (NC resta)
                TotalVES = Math.Round(ventasHoy.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.TotalMonedaExt), 2),
                SubtotalVES = Math.Round(ventasHoy.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.SubtotalMonedaExt), 2),
                IvaVES = Math.Round(ventasHoy.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.IvaMonedaExt), 2),

                // 1. DESGLOSE POR MÉTODO DE PAGO
                DesglosePagos = ventasHoy
                    .GroupBy(v => v.MetodoPago ?? (v.TipoDocumento == "NC" ? "Nota de Crédito" : "No Especificado"))
                    .Select(g => new {
                        Metodo = g.Key,
                        MontoUSD = Math.Round(g.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.TotalMonedaBase), 2),
                        MontoVES = Math.Round(g.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * v.TotalMonedaExt), 2)
                    }).ToList(),

                // 2. TOP PRODUCTOS MÁS VENDIDOS
                ProductosMasVendidos = ventasHoy
                    .SelectMany(v => v.Detalles.Select(d => new
                    {
                        Signo = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m,
                        EsDescuento = string.Equals(v.TipoAjuste, "DESCUENTO", StringComparison.OrdinalIgnoreCase),
                        Det = d
                    }))
                    .GroupBy(x => x.Det.CodigoProd)
                    .Select(g => new {
                        Producto = g.FirstOrDefault()?.Det.Producto?.Descripcion ?? g.Key,
                        Cantidad = g.Sum(x => x.EsDescuento && x.Signo < 0m ? 0m : x.Signo * x.Det.Cantidad),
                        TotalUSD = Math.Round(g.Sum(x => x.Signo * x.Det.TotalLineaMonedaBase), 2)
                    })
                    .OrderByDescending(x => x.Cantidad)
                    .Take(5)
                    .ToList()
            };

            return Ok(reporte);
        }

        [HttpGet("utilidad-hoy")]
        public async Task<IActionResult> GetUtilidadHoy([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");
            var ahoraVzla = DateHelper.GetVenezuelaTime();
            var hoyInicio = ahoraVzla.Date;
            var hoyFin = hoyInicio.AddDays(1).AddTicks(-1);

            var detallesVentas = await _context.VentasDetalle
                .Include(d => d.Venta)
                .Include(d => d.Producto) 
                .Include(d => d.ProductoUnidad) 
                .Where(d => d.Venta.EmpresaId == empresaId
                    && d.Venta.FechaVenta >= hoyInicio && d.Venta.FechaVenta <= hoyFin && !d.Venta.IsAnulada)
                .ToListAsync();

            if (!detallesVentas.Any())
                return Ok(new { message = "No hay ventas para calcular utilidad hoy." });

            // 1. Calculamos los totales recorriendo la lista una sola vez (NC resta)
            decimal ingresoNetoUSD = detallesVentas.Sum(d =>
                (d.Venta != null && string.Equals(d.Venta.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m)
                * d.SubtotalLineaMonedaBase);
            decimal costoTotalUSD = detallesVentas.Sum(d =>
                (d.Venta != null && string.Equals(d.Venta.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)
                    ? (string.Equals(d.Venta.TipoAjuste, "DESCUENTO", StringComparison.OrdinalIgnoreCase) ? 0m : -1m)
                    : 1m)
                * d.Cantidad * (d.ProductoUnidad?.CostoUnitarioMonedaBase ?? d.Producto?.CostoUnitarioBase ?? 0));

            var utilidadBruta = ingresoNetoUSD - costoTotalUSD;
            var margen = ingresoNetoUSD > 0 ? (utilidadBruta / ingresoNetoUSD) * 100 : 0;

            // 2. Actualizamos el Select de detalle por producto
            var detallePorProducto = detallesVentas
                .GroupBy(d => d.Producto?.Descripcion ?? "Desconocido")
                .Select(g => {
                    var ventaProducto = g.Sum(d =>
                        (d.Venta != null && string.Equals(d.Venta.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m)
                        * d.SubtotalLineaMonedaBase);
                    var costoProducto = g.Sum(d =>
                        (d.Venta != null && string.Equals(d.Venta.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)
                            ? (string.Equals(d.Venta.TipoAjuste, "DESCUENTO", StringComparison.OrdinalIgnoreCase) ? 0m : -1m)
                            : 1m)
                        * d.Cantidad * (d.ProductoUnidad?.CostoUnitarioMonedaBase ?? d.Producto?.CostoUnitarioBase ?? 0));
            
                    return new {
                        Producto = g.Key,
                        VentaUSD = Math.Round(ventaProducto, 2),
                        CostoUSD = Math.Round(costoProducto, 2),
                        GananciaUSD = Math.Round(ventaProducto - costoProducto, 2),
                        MargenPorcentual = ventaProducto > 0 
                            ? Math.Round(((ventaProducto - costoProducto) / ventaProducto) * 100, 2).ToString() + "%" 
                            : "0%"
                    };
                }).ToList();

            return Ok(new
            {
                Fecha = hoyInicio.ToString("dd/MM/yyyy"),
                IngresosNetosUSD = Math.Round(ingresoNetoUSD, 2),
                CostosVentaUSD = Math.Round(costoTotalUSD, 2),
                UtilidadBrutaUSD = Math.Round(utilidadBruta, 2),
                PorcentajeMargen = Math.Round(margen, 2).ToString() + "%",
                DetallePorProducto = detallePorProducto
            });
        }

        [HttpGet("productos-costos-precios")]
        public async Task<IActionResult> GetReporteProductos([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
            // Consulta: Productos por categoría con sus costos y precios de venta
            var productos = await _context.Productos
                .Include(p => p.Categoria)
                .Include(p => p.UnidadesDeVenta)
                .Where(p => p.EmpresaId == empresaId)
                .Select(p => new {
                    Categoria = p.Categoria.Nombre,
                    Codigo = p.CodigoProd,
                    Descripcion = p.Descripcion,
                    CostoBase = p.CostoUnitarioBase,
                    Unidades = p.UnidadesDeVenta.Select(u => new {
                        u.NombreUnidad,
                        u.PrecioMonedaBase,
                        u.PrecioMonedaExt // Precio en Bolívares
                    })
                }).ToListAsync();
        
            return Ok(productos);
        }

        [HttpGet("estadisticas-ventas")]
        public async Task<IActionResult> GetEstadisticasVentas(
            [FromQuery] DateTime inicio,
            [FromQuery] DateTime fin,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");
            // Agrupa ventas por fecha para estadísticas (NC resta)
            var stats = await _context.Ventas
                .Where(v => v.EmpresaId == empresaId && v.FechaVenta >= inicio && v.FechaVenta <= fin && !v.IsAnulada)
                .GroupBy(v => v.FechaVenta.Date)
                .Select(g => new {
                    Fecha = g.Key,
                    TotalUSD = g.Sum(v => v.TipoDocumento == "NC" ? -v.TotalMonedaBase : v.TotalMonedaBase),
                    Cantidad = g.Count(v => v.TipoDocumento != "NC")
                }).ToListAsync();

            return Ok(stats);
        }

        [HttpGet("descargar-margenes-excel")]
        public async Task<IActionResult> DescargarMargenes([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");
            var archivo = await _reportService.GenerarExcelMargenesAsync(empresaId);
            return File(archivo, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "MargenesGanancia.xlsx");
        }
        [HttpGet("descargar-cierre-pdf")]
        public async Task<IActionResult> DescargarCierrePdf(
            [FromQuery] DateTime? fecha,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            // Si no envían fecha, usamos la de hoy
            DateTime fechaReporte = fecha ?? DateHelper.GetVenezuelaTime().Date;
    
            var pdf = await _reportService.GenerarPdfCierreCajaAsync(fechaReporte, empresaId);
    
            string nombreArchivo = $"Cierre_{fechaReporte:yyyyMMdd}.pdf";
            return File(pdf, "application/pdf", nombreArchivo);
        }

        [HttpGet("stock-critico")]
        public async Task<IActionResult> GetStockCritico([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
            // Buscamos productos donde el stock actual sea menor o igual al mínimo
            var productosCriticos = await _context.Productos
                .Include(p => p.Categoria)
                .Where(p => p.EmpresaId == empresaId && p.StockActual <= p.StockMinimo)
                .OrderBy(p => p.StockActual)
                .Select(p => new {
                    Codigo = p.CodigoProd,
                    Descripcion = p.Descripcion,
                    Categoria = p.Categoria != null ? p.Categoria.Nombre : "Sin Categoría",
                    StockActual = p.StockActual,
                    MinimoRequerido = p.StockMinimo,
                    // Diferencia para llegar al mínimo
                    NecesidadReposicion = p.StockMinimo - p.StockActual,
                    Estado = p.StockActual <= 0 ? "AGOTADO" : "CRÍTICO"
                })
                .ToListAsync();

            if (!productosCriticos.Any())
            {
                return Ok(new { message = "Todos los productos tienen stock suficiente." });
            }

            return Ok(new {
                FechaConsulta = DateHelper.GetVenezuelaTime().Date.ToString("dd/MM/yyyy HH:mm"),
                TotalAlertas = productosCriticos.Count,
                Items = productosCriticos
            });
        }

        [HttpGet("descargar-inventario-valorado")]
        public async Task<IActionResult> DescargarInventarioValorado([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
            try
            {
                var archivo = await _reportService.GenerarExcelInventarioValoradoAsync(empresaId);
                string nombreArchivo = $"Inventario_Valorizado_{DateHelper.GetVenezuelaTime():yyyyMMdd}.xlsx";
        
                return File(archivo, 
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", 
                    nombreArchivo);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = "Error al generar el reporte: " + ex.Message });
            }
        }
    }
}