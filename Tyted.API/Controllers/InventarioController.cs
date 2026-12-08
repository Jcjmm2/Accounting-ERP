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
    public class InventarioController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public InventarioController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        [HttpGet("movimientos/{codigoProd}")]
        public async Task<IActionResult> GetMovimientos(string codigoProd, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
            var movimientos = await _context.InventarioMovimientos
                .Where(m => m.CodigoProd == codigoProd && m.EmpresaId == empresaId)
                .OrderByDescending(m => m.Fecha)
                .ToListAsync();

            return Ok(movimientos);
        }

        [HttpGet("lotes")]
        public async Task<IActionResult> GetLotes(
            [FromQuery] int empresaId,
            [FromQuery] string? codigoProd,
            [FromQuery] int? porVencerDias)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");

            var query = _context.ProductoLotes
                .AsNoTracking()
                .Include(l => l.Producto)
                .Where(l => l.EmpresaId == empresaId && l.Activo && l.StockDisponible > 0);

            if (!string.IsNullOrWhiteSpace(codigoProd))
                query = query.Where(l => l.CodigoProd == codigoProd);

            if (porVencerDias.HasValue && porVencerDias.Value > 0)
            {
                var limite = DateTime.Today.AddDays(porVencerDias.Value);
                query = query.Where(l => l.FechaVencimiento.HasValue && l.FechaVencimiento.Value <= limite);
            }

            var lotes = await query
                .OrderBy(l => l.FechaVencimiento ?? DateTime.MaxValue)
                .ThenBy(l => l.FechaIngreso)
                .Select(l => new
                {
                    l.Id,
                    l.CodigoProd,
                    Descripcion = l.Producto != null ? l.Producto.Descripcion : l.CodigoProd,
                    l.NumeroLote,
                    l.FechaVencimiento,
                    l.StockInicial,
                    l.StockDisponible,
                    l.CostoUnitarioUSD,
                    l.FechaIngreso
                })
                .ToListAsync();

            return Ok(lotes);
        }

        // 1. AJUSTE INDIVIDUAL (Refactorizado para usar la lógica compartida)
        [HttpPost("ajuste")]
        public async Task<IActionResult> RegistrarAjuste([FromBody] AjusteInventarioDto ajuste, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "AlmacenCompras");
            await _access.ValidarPeriodoAbiertoAsync(empresaId, DateTime.Now);
            using var transaction = _context.Database.BeginTransaction();
            try
            {
                // Llamamos a la lógica interna
                var resultado = await ProcesarAjusteInterno(ajuste, empresaId);
                
                // Guardamos cambios y confirmamos transacción
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new { mensaje = "Ajuste realizado con éxito", nuevoStock = resultado });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        // 2. AJUSTE MASIVO (Nuevo Método)
        [HttpPost("ajuste-masivo")]
        public async Task<IActionResult> AjusteMasivo([FromBody] List<AjusteInventarioDto> listaAjustes, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            if (listaAjustes == null)
                return BadRequest(new { message = "Debe enviar al menos un ajuste." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "AlmacenCompras");
            await _access.ValidarPeriodoAbiertoAsync(empresaId, DateTime.Now);
            // Usamos una sola transacción para TODO el lote. 
            // Si falla un producto, se cancela todo para evitar descuadres.
            using var transaction = _context.Database.BeginTransaction();
            try
            {
                int procesados = 0;

                foreach (var ajuste in listaAjustes)
                {
                    // Solo procesamos si la cantidad es diferente de 0
                    if (ajuste.Cantidad != 0)
                    {
                        await ProcesarAjusteInterno(ajuste, empresaId);
                        procesados++;
                    }
                }

                // Guardamos todo de golpe al final
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new { mensaje = $"Se procesaron {procesados} ajustes correctamente." });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        // --- MÉTODO PRIVADO (La lógica compartida) ---
        // Este método NO guarda cambios (SaveChangesAsync), solo prepara los datos.
        // Quien lo llame es responsable de guardar y manejar la transacción.
        private async Task<decimal> ProcesarAjusteInterno(AjusteInventarioDto ajuste, int empresaId)
        {
            // A. Buscar Producto
            var producto = await _context.Productos
                .FirstOrDefaultAsync(p => p.CodigoProd == ajuste.CodigoProd && p.EmpresaId == empresaId);

            if (producto == null) throw new Exception($"Producto {ajuste.CodigoProd} no encontrado");

            // B. Buscar Unidad
            var unidadInfo = await _context.ProductosUnidad
                .FirstOrDefaultAsync(u => u.IdProductoUnidad == ajuste.IdUnidadMedida
                    && u.CodigoProd == producto.CodigoProd);

            if (unidadInfo == null) throw new Exception($"Unidad ID {ajuste.IdUnidadMedida} no válida para {ajuste.CodigoProd}");

            // C. Calcular Equivalencia
            decimal cantidadBase = ajuste.Cantidad * unidadInfo.CantidadEquivalente;

            // D. Actualizar Stock en Memoria
            bool esEntrada = string.Equals(ajuste.TipoMovimiento, "Entrada", StringComparison.OrdinalIgnoreCase);
            if (esEntrada)
            {
                producto.StockActual += cantidadBase;
            }
            else
            {
                producto.StockActual -= cantidadBase;
            }

            // E. Crear el Movimiento (Kardex) en unidades base y tipo normalizado
            var movimiento = new InventarioMovimiento
            {
                EmpresaId = empresaId,
                CodigoProd = ajuste.CodigoProd,
                Fecha = DateTime.Now,
                Tipo = esEntrada ? "ENTRADA" : "SALIDA",
                Cantidad = cantidadBase,
                Concepto = ajuste.Concepto,
                CostoUnitarioUSD = producto.CostoUnitarioBase
            };

            // Agregamos a la cola de cambios del contexto
            _context.InventarioMovimientos.Add(movimiento);

            return producto.StockActual;
        }

    } // Fin Clase
}