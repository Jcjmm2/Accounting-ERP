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

            var metodo = dto.MetodoPago ?? "Transferencia";
            var esEfectivo = metodo.Contains("Efectivo", StringComparison.OrdinalIgnoreCase);

            int? cuentaContableId = dto.CuentaContableId;
            if (!esEfectivo)
            {
                if (!dto.CuentaBancariaId.HasValue || dto.CuentaBancariaId.Value <= 0)
                    return BadRequest(new { message = "Debe seleccionar una cuenta bancaria receptora para métodos electrónicos/transferencia." });
                if (string.IsNullOrWhiteSpace(dto.Referencia))
                    return BadRequest(new { message = "El N° de referencia bancaria es obligatorio para conciliación." });

                var banco = await _context.CuentasBancarias
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId.Value && b.EmpresaId == empresaId && b.Activa);
                if (banco == null)
                    return BadRequest(new { message = "La cuenta bancaria seleccionada no existe o está inactiva." });

                cuentaContableId = banco.CuentaContableId;
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                // Actualizamos el saldo en dólares
                cuenta.SaldoPendienteUSD -= dto.MontoAbonadoMonedaBase;

                if (cuenta.SaldoPendienteUSD <= 0)
                {
                    cuenta.SaldoPendienteUSD = 0;
                    cuenta.Estado = "Pagada";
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
                var tasaEfectiva = tasaBcv > 0 ? tasaBcv : 1m;
                var montoBs = Math.Round(dto.MontoAbonadoMonedaBase * tasaEfectiva, 2);
                var usuarioId = await ObtenerUsuarioIdAsync();
                var usuarioNombre = User.FindFirstValue(ClaimTypes.Name) ?? "SISTEMA";

                CajaSesion? cajaAbierta = null;
                if (esEfectivo)
                {
                    cajaAbierta = await _context.CajaSesiones
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuarioNombre);
                    if (!cuentaContableId.HasValue && cajaAbierta?.CuentaContableId != null)
                        cuentaContableId = cajaAbierta.CuentaContableId;
                }

                var asientoRes = await _motor.GenerarAsientoAbonoCxcAsync(cuenta, montoBs, cuentaContableId, DateTime.Now, usuarioId);
                if (!asientoRes.Generada)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { message = asientoRes.Advertencia ?? asientoRes.Mensaje });
                }

                var historial = new AbonoCXC
                {
                    CuentaPorCobrarId = cuenta.Id,
                    MontoAbonadoMonedaBase = dto.MontoAbonadoMonedaBase,
                    MetodoPago = metodo,
                    Notas = dto.Notas ?? string.Empty,
                    CuentaBancariaId = esEfectivo ? null : dto.CuentaBancariaId,
                    Referencia = dto.Referencia,
                    FechaAbono = DateTime.Now
                };
                _context.AbonosCXC.Add(historial);

                if (esEfectivo)
                {
                    var esBs = metodo.Contains("Bs", StringComparison.OrdinalIgnoreCase) || metodo.Contains("VES", StringComparison.OrdinalIgnoreCase);
                    _context.MovimientosCaja.Add(new MovimientoCaja
                    {
                        EmpresaId = empresaId,
                        CajaSesionId = cajaAbierta?.Id,
                        Tipo = "INGRESO",
                        MetodoPago = esBs ? "EFECTIVO_VES" : "EFECTIVO_USD",
                        Moneda = esBs ? "VES" : "USD",
                        MontoUSD = Math.Round(dto.MontoAbonadoMonedaBase, 2),
                        MontoVES = montoBs,
                        Referencia = dto.Referencia,
                        OrigenModulo = "CXC",
                        OrigenId = cuenta.Id,
                        CuentaContableCajaId = cuentaContableId,
                        EstadoLiquidacion = "PENDIENTE_DEPOSITO",
                        AsientoLiquidacionId = asientoRes.AsientoId,
                        Concepto = $"Cobro CxC #{cuenta.Id} en efectivo",
                        Fecha = DateTime.Now,
                        Usuario = usuarioNombre
                    });
                }
                else if (_bancos != null)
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
                        $"Cobro CxC #{cuenta.Id} ({metodo})",
                        "CXC",
                        cuenta.Id,
                        montoBs,
                        tasaEfectiva,
                        null,
                        saveChanges: false);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "Abono procesado con éxito",
                    nuevoSaldoUSD = cuenta.SaldoPendienteUSD,
                    estado = cuenta.Estado,
                    asientoId = asientoRes.AsientoId
                });
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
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

            var metodo = dto.MetodoPago ?? "Transferencia";
            var esEfectivo = metodo.Contains("Efectivo", StringComparison.OrdinalIgnoreCase);

            int? cuentaContableId = dto.CuentaContableId;
            if (!esEfectivo)
            {
                if (!dto.CuentaBancariaId.HasValue || dto.CuentaBancariaId.Value <= 0)
                    return BadRequest(new { message = "Debe seleccionar la cuenta bancaria emisora para métodos electrónicos/transferencia." });
                if (string.IsNullOrWhiteSpace(dto.Referencia))
                    return BadRequest(new { message = "El N° de referencia bancaria es obligatorio para conciliación." });

                var banco = await _context.CuentasBancarias
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId.Value && b.EmpresaId == empresaId && b.Activa);
                if (banco == null)
                    return BadRequest(new { message = "La cuenta bancaria seleccionada no existe o está inactiva." });

                cuentaContableId = banco.CuentaContableId;
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var montoPagoUsd = Math.Min(dto.MontoAbonadoMonedaBase, cuenta.SaldoPendienteUSD);
                cuenta.SaldoPendienteUSD = Math.Round(cuenta.SaldoPendienteUSD - montoPagoUsd, 2);

                if (cuenta.SaldoPendienteUSD <= 0.005m)
                {
                    cuenta.SaldoPendienteUSD = 0m;
                    cuenta.Estado = "Pagada";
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
                var usuarioNombre = User.FindFirstValue(ClaimTypes.Name) ?? "SISTEMA";
                CajaSesion? cajaAbierta = null;
                if (esEfectivo)
                {
                    cajaAbierta = await _context.CajaSesiones
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuarioNombre);
                    if (!cuentaContableId.HasValue && cajaAbierta?.CuentaContableId != null)
                        cuentaContableId = cajaAbierta.CuentaContableId;
                }

                var asientoRes = await _motor.GenerarAsientoPagoCxpAsync(
                    cuenta, montoBs, cuentaContableId, DateTime.Now, usuarioId, dto.Referencia);
                if (!asientoRes.Generada)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { message = asientoRes.Advertencia ?? asientoRes.Mensaje });
                }

                var abono = new AbonoCXP
                {
                    EmpresaId = empresaId,
                    CuentaPorPagarId = cuenta.Id,
                    FechaAbono = DateTime.Now,
                    MontoAbonadoMonedaBase = montoPagoUsd,
                    TasaDeCambio = tasaEfectiva,
                    MontoAbonadoBs = montoBs,
                    MetodoPago = metodo,
                    CuentaContableId = cuentaContableId,
                    CuentaBancariaId = esEfectivo ? null : dto.CuentaBancariaId,
                    Referencia = dto.Referencia,
                    AsientoContableId = asientoRes.AsientoId,
                    Notas = dto.Notas
                };
                _context.AbonosCXP.Add(abono);

                var nombreProv = cuenta.Compra?.Proveedor?.Razonsocial ?? $"CXP #{cuenta.Id}";
                if (esEfectivo)
                {
                    var esBs = metodo.Contains("Bs", StringComparison.OrdinalIgnoreCase) || metodo.Contains("VES", StringComparison.OrdinalIgnoreCase);
                    _context.MovimientosCaja.Add(new MovimientoCaja
                    {
                        EmpresaId = empresaId,
                        CajaSesionId = cajaAbierta?.Id,
                        Tipo = "EGRESO",
                        MetodoPago = esBs ? "EFECTIVO_VES" : "EFECTIVO_USD",
                        Moneda = esBs ? "VES" : "USD",
                        MontoUSD = Math.Round(montoPagoUsd, 2),
                        MontoVES = montoBs,
                        Referencia = dto.Referencia,
                        OrigenModulo = "CXP",
                        OrigenId = cuenta.Id,
                        CuentaContableCajaId = cuentaContableId,
                        EstadoLiquidacion = "EN_CAJA",
                        AsientoLiquidacionId = asientoRes.AsientoId,
                        Concepto = $"Pago a proveedor {nombreProv} en efectivo (Fact. {cuenta.Compra?.NumeroFactura ?? "-"})",
                        Fecha = DateTime.Now,
                        Usuario = usuarioNombre
                    });
                }
                else if (_bancos != null)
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
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "Pago a proveedor registrado y contabilizado",
                    saldoDeudaUSD = cuenta.SaldoPendienteUSD,
                    estado = cuenta.Estado,
                    asientoId = asientoRes.AsientoId
                });
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        // ==========================================
        // 3. VER TODAS LAS DEUDAS PENDIENTES (CXC)
        // ==========================================
        [HttpGet("cxc/pendientes")]
        public async Task<ActionResult> GetCXCPendientes([FromQuery] int empresaId, [FromQuery] string? tipoCartera = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var query = _context.CuentasPorCobrar
                .AsNoTracking()
                .Include(c => c.Venta)
                .ThenInclude(v => v!.Cliente)
                .Where(c => c.EmpresaId == empresaId
                    && c.Estado != "Pagada"
                    && c.Estado != "Anulada"
                    && (c.Estado == "Pendiente" || c.SaldoPendienteUSD > 0.005m));

            if (!string.IsNullOrWhiteSpace(tipoCartera))
                query = query.Where(c => c.TipoCartera == tipoCartera);

            var lista = await query.OrderBy(c => c.FechaVencimiento).ToListAsync();
            var deudorIds = lista.Where(c => c.ClienteDeudorId.HasValue).Select(c => c.ClienteDeudorId!.Value).Distinct().ToList();
            var deudores = deudorIds.Count > 0
                ? await _context.Clientes.AsNoTracking().Where(cl => deudorIds.Contains(cl.Id)).ToDictionaryAsync(cl => cl.Id)
                : new Dictionary<int, Cliente>();

            var ordenIds = lista.Where(c => c.OrdenCasheaId.HasValue).Select(c => c.OrdenCasheaId!.Value).Distinct().ToList();
            var ordenes = ordenIds.Count > 0
                ? await _context.OrdenesCashea.AsNoTracking().Where(o => ordenIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id)
                : new Dictionary<int, OrdenCashea>();

            var pendientes = lista.Select(c =>
            {
                Cliente? deudor = null;
                if (c.ClienteDeudorId.HasValue) deudores.TryGetValue(c.ClienteDeudorId.Value, out deudor);
                OrdenCashea? ord = null;
                if (c.OrdenCasheaId.HasValue) ordenes.TryGetValue(c.OrdenCasheaId.Value, out ord);

                return new
                {
                    c.Id,
                    c.VentaId,
                    c.CompraId,
                    c.TipoCartera,
                    Estado = c.SaldoPendienteUSD > 0.005m ? "Pendiente" : c.Estado,
                    EsCredito = c.Venta?.EsCredito ?? false,
                    EsVentaMixta = c.Venta?.EsVentaMixta ?? false,
                    EsVentaCashea = c.Venta?.EsVentaCashea ?? false,
                    ClienteDeudorId = c.ClienteDeudorId ?? c.Venta?.ClienteId,
                    c.OrdenCasheaId,
                    NumeroOrdenCashea = ord?.NumeroOrdenCashea,
                    NumeroFactura = c.Venta?.NumeroFactura ?? ord?.NumeroFactura,
                    PacienteNombre = c.Venta?.Paciente ?? c.Venta?.Cliente?.Nombre,
                    Cliente = deudor ?? c.Venta?.Cliente,
                    TotalOriginalUSD = c.MontoTotalUSD,
                    SaldoRestanteUSD = c.SaldoPendienteUSD,
                    c.TasaOrigenBCV,
                    c.TasaUltimaRevaluacionBCV,
                    c.SaldoRevaluadoBs,
                    c.FechaEmision,
                    c.FechaVencimiento
                };
            }).ToList();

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