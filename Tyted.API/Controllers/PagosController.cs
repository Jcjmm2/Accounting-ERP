using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.DTOs;
using Tyted.API.Services;
using System.Security.Claims;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class PagosController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly MotorAsientosAutomaticos _motor;
        private readonly EmpresaAccessService _access;
        private readonly BancosService? _bancos;

        public PagosController(TytedContext context, MotorAsientosAutomaticos motor, EmpresaAccessService access, BancosService? bancos = null)
        {
            _context = context;
            _motor = motor;
            _access = access;
            _bancos = bancos;
        }

        // ==========================================
        // 1. ABONAR A CUENTA POR COBRAR (Clientes)
        // ==========================================
        [HttpPost("cxc/abono")]
        public async Task<IActionResult> AbonarCXC([FromBody] RegistrarAbonoDto dto, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "FacturacionCaja");
            var cuenta = await _context.CuentasPorCobrar
                .FirstOrDefaultAsync(c => c.Id == dto.IdCuenta && c.EmpresaId == empresaId);
            
            if (cuenta == null) return NotFound("La cuenta por cobrar no existe.");
            if (cuenta.Estado == "Pagada") return BadRequest("Esta cuenta ya está totalmente pagada.");
            
            // CORRECCIÓN: Usamos SaldoPendienteUSD que es lo que pide el Service
            if (dto.MontoAbonadoMonedaBase > cuenta.SaldoPendienteUSD)
                return BadRequest("El monto del abono no puede ser mayor al saldo pendiente.");

            // Actualizamos el saldo en dólares
            cuenta.SaldoPendienteUSD -= dto.MontoAbonadoMonedaBase;
            
            if (cuenta.SaldoPendienteUSD <= 0)
            {
                cuenta.SaldoPendienteUSD = 0;
                cuenta.Estado = "Pagada";
            }

            int? cuentaContableId = dto.CuentaContableId;
            if (!cuentaContableId.HasValue && dto.CuentaBancariaId.HasValue && dto.CuentaBancariaId.Value > 0)
            {
                cuentaContableId = await _context.CuentasBancarias
                    .AsNoTracking()
                    .Where(b => b.Id == dto.CuentaBancariaId.Value && b.EmpresaId == empresaId)
                    .Select(b => (int?)b.CuentaContableId)
                    .FirstOrDefaultAsync();
            }

            var historial = new AbonoCXC
            {
                CuentaPorCobrarId = cuenta.Id,
                MontoAbonadoMonedaBase = dto.MontoAbonadoMonedaBase,
                MetodoPago = dto.MetodoPago ?? "Transferencia",
                Notas = dto.Notas ?? string.Empty,
                CuentaBancariaId = dto.CuentaBancariaId,
                Referencia = dto.Referencia,
                FechaAbono = DateTime.Now
            };
            _context.AbonosCXC.Add(historial);

            // Asiento financiero (Fase 2): Debe Banco/Caja | Haber CXC_CLIENTES.
            var tasaBcv = dto.TasaDeCambio.HasValue && dto.TasaDeCambio.Value > 0m
                ? dto.TasaDeCambio.Value
                : await _context.TasaDeCambio
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == empresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.EmpresaId == empresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();
            var tasaEfectiva = tasaBcv > 0 ? tasaBcv : 1m;
            var montoBs = Math.Round(dto.MontoAbonadoMonedaBase * tasaEfectiva, 2);
            var usuarioId = await ObtenerUsuarioIdAsync();
            var asientoRes = await _motor.GenerarAsientoAbonoCxcAsync(cuenta, montoBs, cuentaContableId, DateTime.Now, usuarioId);
            if (!asientoRes.Generada)
                return BadRequest(new { message = asientoRes.Advertencia ?? asientoRes.Mensaje });

            if (_bancos != null)
            {
                await _bancos.RegistrarMovimientoAutomaticoAsync(
                    empresaId,
                    dto.CuentaBancariaId,
                    cuentaContableId,
                    asientoRes.AsientoId,
                    DateTime.Now,
                    "INGRESO",
                    "COBRO_CXC",
                    dto.Referencia,
                    $"Cobro CxC #{cuenta.Id} ({dto.MetodoPago ?? "Transferencia"})",
                    "CXC",
                    cuenta.Id,
                    montoBs,
                    tasaEfectiva,
                    null,
                    saveChanges: false);
            }

            await _context.SaveChangesAsync();

            return Ok(new { 
                message = "Abono procesado con éxito", 
                nuevoSaldoUSD = cuenta.SaldoPendienteUSD,
                estado = cuenta.Estado,
                asientoId = asientoRes.AsientoId
            });
        }

        // ==========================================
        // 2. ABONAR A CUENTA POR PAGAR (Proveedores)
        // ==========================================
        [HttpGet("cxp/pendientes")]
        public async Task<ActionResult> GetCXPPendientes([FromQuery] int empresaId, [FromQuery] bool incluirPagadas = false)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");

            var query = _context.CuentasPorPagar
                .AsNoTracking()
                .Include(c => c.Compra)
                .ThenInclude(cp => cp!.Proveedor)
                .Where(c => c.EmpresaId == empresaId && c.Estado != "Anulada");

            if (!incluirPagadas)
                query = query.Where(c => c.Estado == "Pendiente" && c.SaldoPendienteUSD > 0);

            var lista = await query
                .OrderBy(c => c.FechaVencimiento)
                .Select(c => new
                {
                    c.Id,
                    c.CompraId,
                    NumeroFactura = c.Compra != null ? c.Compra.NumeroFactura : string.Empty,
                    NumeroControl = c.Compra != null ? c.Compra.NumeroControl : string.Empty,
                    FechaCompra = c.Compra != null ? c.Compra.FechaCompra : c.FechaRegistro,
                    Proveedor = c.Compra != null && c.Compra.Proveedor != null
                        ? new { c.Compra.Proveedor.CodigoProv, c.Compra.Proveedor.Razonsocial, c.Compra.Proveedor.RIF }
                        : null,
                    TotalOriginalUSD = c.MontoTotalUSD,
                    SaldoRestanteUSD = c.SaldoPendienteUSD,
                    c.FechaVencimiento,
                    c.Estado
                })
                .ToListAsync();

            return Ok(lista);
        }

        [HttpGet("cxp/abonos/{cuentaId}")]
        public async Task<ActionResult> GetAbonosCXP(int cuentaId, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");

            var abonos = await _context.AbonosCXP
                .AsNoTracking()
                .Where(a => a.EmpresaId == empresaId && a.CuentaPorPagarId == cuentaId)
                .OrderByDescending(a => a.FechaAbono)
                .ToListAsync();

            return Ok(abonos);
        }

        [HttpPost("cxp/abono")]
        public async Task<IActionResult> AbonarCXP([FromBody] RegistrarAbonoDto dto, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "AlmacenCompras");
            if (dto == null || dto.MontoAbonadoMonedaBase <= 0m)
                return BadRequest("El monto del pago debe ser mayor que cero.");

            var cuenta = await _context.CuentasPorPagar
                .Include(c => c.Compra)
                .ThenInclude(cp => cp!.Proveedor)
                .FirstOrDefaultAsync(c => c.Id == dto.IdCuenta && c.EmpresaId == empresaId);

            if (cuenta == null) return NotFound("La cuenta por pagar no existe.");
            if (cuenta.Estado == "Pagada") return BadRequest("Esta deuda ya ha sido liquidada.");
            if (cuenta.Estado == "Anulada") return BadRequest("Esta cuenta por pagar fue anulada.");

            if (dto.MontoAbonadoMonedaBase > cuenta.SaldoPendienteUSD + 0.01m)
                return BadRequest("El pago no puede exceder la deuda actual.");

            var montoPagoUsd = Math.Min(dto.MontoAbonadoMonedaBase, cuenta.SaldoPendienteUSD);
            cuenta.SaldoPendienteUSD = Math.Round(cuenta.SaldoPendienteUSD - montoPagoUsd, 2);

            if (cuenta.SaldoPendienteUSD <= 0.005m)
            {
                cuenta.SaldoPendienteUSD = 0m;
                cuenta.Estado = "Pagada";
            }

            int? cuentaContableId = dto.CuentaContableId;
            if (!cuentaContableId.HasValue && dto.CuentaBancariaId.HasValue && dto.CuentaBancariaId.Value > 0)
            {
                cuentaContableId = await _context.CuentasBancarias
                    .AsNoTracking()
                    .Where(b => b.Id == dto.CuentaBancariaId.Value && b.EmpresaId == empresaId)
                    .Select(b => (int?)b.CuentaContableId)
                    .FirstOrDefaultAsync();
            }

            var tasaBcv = dto.TasaDeCambio.HasValue && dto.TasaDeCambio.Value > 0m
                ? dto.TasaDeCambio.Value
                : await _context.TasaDeCambio
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == empresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.EmpresaId == empresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();
            var tasaEfectiva = tasaBcv > 0m ? tasaBcv : 1m;
            var montoBs = Math.Round(montoPagoUsd * tasaEfectiva, 2);

            var usuarioId = await ObtenerUsuarioIdAsync();
            var asientoRes = await _motor.GenerarAsientoPagoCxpAsync(
                cuenta, montoBs, cuentaContableId, DateTime.Now, usuarioId, dto.Referencia);
            if (!asientoRes.Generada)
                return BadRequest(new { message = asientoRes.Advertencia ?? asientoRes.Mensaje });

            var abono = new AbonoCXP
            {
                EmpresaId = empresaId,
                CuentaPorPagarId = cuenta.Id,
                FechaAbono = DateTime.Now,
                MontoAbonadoMonedaBase = montoPagoUsd,
                TasaDeCambio = tasaEfectiva,
                MontoAbonadoBs = montoBs,
                MetodoPago = dto.MetodoPago ?? "Transferencia",
                CuentaContableId = cuentaContableId,
                CuentaBancariaId = dto.CuentaBancariaId,
                Referencia = dto.Referencia,
                AsientoContableId = asientoRes.AsientoId,
                Notas = dto.Notas
            };
            _context.AbonosCXP.Add(abono);

            var nombreProv = cuenta.Compra?.Proveedor?.Razonsocial ?? $"CXP #{cuenta.Id}";
            if (_bancos != null)
            {
                await _bancos.RegistrarMovimientoAutomaticoAsync(
                    empresaId,
                    dto.CuentaBancariaId,
                    cuentaContableId,
                    asientoRes.AsientoId,
                    DateTime.Now,
                    "EGRESO",
                    "PAGO_PROVEEDOR",
                    dto.Referencia,
                    $"Pago a proveedor {nombreProv} (Fact. {cuenta.Compra?.NumeroFactura ?? "-"})",
                    "CXP",
                    cuenta.Id,
                    montoBs,
                    tasaEfectiva,
                    null,
                    saveChanges: false);
            }

            await _context.SaveChangesAsync();

            return Ok(new { 
                message = "Pago a proveedor registrado y contabilizado", 
                saldoDeudaUSD = cuenta.SaldoPendienteUSD,
                estado = cuenta.Estado,
                asientoId = asientoRes.AsientoId
            });
        }

        // ==========================================
        // 3. VER TODAS LAS DEUDAS PENDIENTES (CXC)
        // ==========================================
        [HttpGet("cxc/pendientes")]
        public async Task<ActionResult> GetCXCPendientes([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            var pendientes = await _context.CuentasPorCobrar
                .Where(c => c.EmpresaId == empresaId && c.Estado == "Pendiente")
                .Include(c => c.Venta)
                .Select(c => new {
                    c.Id,
                    c.VentaId,
                    Cliente = c.Venta.Cliente,
                    // CORRECCIÓN: Nombres de propiedades USD
                    TotalOriginalUSD = c.MontoTotalUSD,
                    SaldoRestanteUSD = c.SaldoPendienteUSD,
                    FechaVencimiento = c.FechaVencimiento
                })
                .ToListAsync();

            return Ok(pendientes);
        }

        /// <summary>Id real del usuario autenticado (auditoria).</summary>
        private Task<int> ObtenerUsuarioIdAsync()
        {
            var usuarioId = _access.GetUsuarioId(User)
                ?? throw new ForbiddenAccessException("Token sin usuario válido.");
            return Task.FromResult(usuarioId);
        }
    }
}