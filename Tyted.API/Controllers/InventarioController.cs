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
            if (ajuste.TipoMovimiento == "Entrada")
            {
                producto.StockActual += cantidadBase;
            }
            else
            {
                producto.StockActual -= cantidadBase;
            }

            // E. Crear el Movimiento (Kardex)
            var movimiento = new InventarioMovimiento
            {
                EmpresaId = empresaId,
                CodigoProd = ajuste.CodigoProd,
                Fecha = DateTime.Now,
                Tipo = ajuste.TipoMovimiento,
                Cantidad = ajuste.Cantidad,     // Cantidad visual (ej: 5 Cajas)
                // Asegúrate que tu modelo InventarioMovimiento tenga el campo Unidad si lo deseas guardar
                // Unidad = unidadInfo.NombreUnidad, 
                Concepto = ajuste.Concepto,
                CostoUnitarioUSD = producto.CostoUnitarioBase
            };

            // Agregamos a la cola de cambios del contexto
            _context.InventarioMovimientos.Add(movimiento);

            return producto.StockActual;
        }

    } // Fin Clase
}