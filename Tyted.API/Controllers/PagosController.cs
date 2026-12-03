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

        public PagosController(TytedContext context, MotorAsientosAutomaticos motor, EmpresaAccessService access)
        {
            _context = context;
            _motor = motor;
            _access = access;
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

            // Registro opcional en historial si decides usar la tabla AbonoCXC
            var historial = new AbonoCXC
            {
                CuentaPorCobrarId = cuenta.Id,
                MontoAbonadoMonedaBase = dto.MontoAbonadoMonedaBase,
                MetodoPago = dto.MetodoPago,
                Notas = dto.Notas,
                FechaAbono = DateTime.Now
            };
            _context.AbonosCXC.Add(historial);

            // Asiento financiero (Fase 2): Debe Banco/Caja | Haber CXC_CLIENTES.
            var tasaBcv = await _context.TasaDeCambio
                .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES")
                .OrderByDescending(t => t.FechaVigencia)
                .Select(t => t.Tasa)
                .FirstOrDefaultAsync();
            var montoBs = Math.Round(dto.MontoAbonadoMonedaBase * (tasaBcv > 0 ? tasaBcv : 1m), 2);
            var usuarioId = await ObtenerUsuarioIdAsync();
            await _motor.GenerarAsientoAbonoCxcAsync(cuenta, montoBs, dto.CuentaContableId, DateTime.Now, usuarioId);

            await _context.SaveChangesAsync();

            return Ok(new { 
                message = "Abono procesado con éxito", 
                nuevoSaldoUSD = cuenta.SaldoPendienteUSD,
                estado = cuenta.Estado 
            });
        }

        // ==========================================
        // 2. ABONAR A CUENTA POR PAGAR (Proveedores)
        // ==========================================
        [HttpPost("cxp/abono")]
        public async Task<IActionResult> AbonarCXP([FromBody] RegistrarAbonoDto dto, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "AlmacenCompras");
            var cuenta = await _context.CuentasPorPagar
                .FirstOrDefaultAsync(c => c.Id == dto.IdCuenta && c.EmpresaId == empresaId);

            if (cuenta == null) return NotFound("La cuenta por pagar no existe.");
            if (cuenta.Estado == "Pagada") return BadRequest("Esta deuda ya ha sido liquidada.");
            
            // CORRECCIÓN: Usamos SaldoPendienteUSD
            if (dto.MontoAbonadoMonedaBase > cuenta.SaldoPendienteUSD)
                return BadRequest("El pago no puede exceder la deuda actual.");

            cuenta.SaldoPendienteUSD -= dto.MontoAbonadoMonedaBase;

            if (cuenta.SaldoPendienteUSD <= 0)
            {
                cuenta.SaldoPendienteUSD = 0;
                cuenta.Estado = "Pagada";
            }

            await _context.SaveChangesAsync();

            return Ok(new { 
                message = "Pago a proveedor registrado", 
                saldoDeudaUSD = cuenta.SaldoPendienteUSD,
                estado = cuenta.Estado 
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