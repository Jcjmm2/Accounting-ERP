using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.DTOs;
using Tyted.API.Services;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Tyted.API.Helpers;
using Tyted.API.Services.ImprentaDigital;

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
        private readonly ImprentaDigitalService? _imprentaService;

        public PagosController(
            TytedContext context,
            MotorAsientosAutomaticos motor,
            EmpresaAccessService access,
            BancosService? bancos = null,
            ImprentaDigitalService? imprentaService = null)
        {
            _context = context;
            _motor = motor;
            _access = access;
            _bancos = bancos;
            _imprentaService = imprentaService;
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
                .Include(c => c.Venta)
                .FirstOrDefaultAsync(c => c.Id == dto.IdCuenta && c.EmpresaId == empresaId);
            
            if (cuenta == null) return NotFound("La cuenta por cobrar no existe.");
            if (cuenta.Estado == "Pagada") return BadRequest("Esta cuenta ya está totalmente pagada.");

            var montoEfectivoBancoUSD = Math.Round(Math.Max(0m, dto.MontoAbonadoMonedaBase), 2, MidpointRounding.AwayFromZero);
            var tieneRetencion = dto.TieneRetencionIva && (dto.MontoRetencionIvaBs ?? 0m) > 0m;
            if (dto.TieneRetencionIva && (dto.MontoRetencionIvaBs ?? 0m) <= 0m)
                return BadRequest(new { message = "El monto de retención de IVA (Bs.) debe ser mayor que cero." });

            if (!tieneRetencion && montoEfectivoBancoUSD <= 0m)
                return BadRequest(new { message = "El monto a abonar debe ser mayor que cero." });

            var tasaBcvPrelim = dto.TasaDeCambio.HasValue && dto.TasaDeCambio.Value > 0m
                ? dto.TasaDeCambio.Value
                : await _context.TasaDeCambio
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == empresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.EmpresaId == empresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();
            var tasaEfectiva = tasaBcvPrelim > 0 ? tasaBcvPrelim : (cuenta.TasaOrigenBCV > 0 ? cuenta.TasaOrigenBCV : 1m);

            var montoRetBs = tieneRetencion
                ? Math.Round(dto.MontoRetencionIvaBs!.Value, 2, MidpointRounding.AwayFromZero)
                : 0m;
            var montoRetUSD = tieneRetencion
                ? Math.Round(
                    dto.MontoRetencionIvaUSD.HasValue && dto.MontoRetencionIvaUSD.Value > 0m
                        ? dto.MontoRetencionIvaUSD.Value
                        : (montoRetBs / tasaEfectiva),
                    2,
                    MidpointRounding.AwayFromZero)
                : 0m;

            var totalAplicadoUSD = Math.Round(montoEfectivoBancoUSD + montoRetUSD, 2, MidpointRounding.AwayFromZero);

            // Tolerancia mínima de 0.02 USD por conversión Bs -> USD al cerrar el saldo completo
            if (totalAplicadoUSD > cuenta.SaldoPendienteUSD + 0.02m)
                return BadRequest("El total aplicado (abono + retención IVA) no puede ser mayor al saldo pendiente.");

            int clienteRetId = cuenta.ClienteDeudorId ?? cuenta.Venta?.ClienteId ?? 0;
            string numCompRet = string.Empty;
            DateTime fechaCompRet = DateTime.Now.Date;
            DateTime fechaRecepRet = DateTime.Now.Date;
            if (tieneRetencion)
            {
                if (clienteRetId <= 0)
                    return BadRequest(new { message = "La cuenta por cobrar no tiene cliente asociado para registrar retención de IVA." });

                numCompRet = (dto.NumeroComprobanteRetencion ?? string.Empty).Trim();
                if (!Regex.IsMatch(numCompRet, @"^\d{14}$"))
                    return BadRequest(new { message = "El N° de comprobante de retención debe tener 14 dígitos (formato AAAAMMSSSSSSSS)." });

                var compDuplicado = await _context.RetencionesIvaRecibidas
                    .AsNoTracking()
                    .AnyAsync(r => r.EmpresaId == empresaId && r.NumeroComprobante == numCompRet && r.Estado == "Vigente");
                if (compDuplicado)
                    return BadRequest(new { message = $"Ya existe una retención de IVA vigente con el comprobante {numCompRet}." });

                if (!dto.FechaComprobanteRetencion.HasValue || dto.FechaComprobanteRetencion.Value == default)
                    return BadRequest(new { message = "La fecha del comprobante de retención es obligatoria." });

                fechaCompRet = dto.FechaComprobanteRetencion.Value.Date;
                fechaRecepRet = (dto.FechaRecepcionRetencion ?? dto.FechaComprobanteRetencion.Value).Date;

                await _context.ValidarPeriodoAbiertoParaDocumentoAsync(empresaId, fechaRecepRet, "la retención de IVA recibida");
            }

            var metodo = dto.MetodoPago ?? (montoEfectivoBancoUSD > 0m ? "Transferencia" : "Retención IVA");
            var esEfectivo = metodo.Contains("Efectivo", StringComparison.OrdinalIgnoreCase);

            int? cuentaContableId = dto.CuentaContableId;
            if (montoEfectivoBancoUSD > 0m && !esEfectivo)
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
                // Actualizamos el saldo en dólares (abono neto + equivalente USD de retención)
                cuenta.SaldoPendienteUSD = Math.Max(0m, Math.Round(cuenta.SaldoPendienteUSD - totalAplicadoUSD, 2, MidpointRounding.AwayFromZero));

                if (cuenta.SaldoPendienteUSD <= 0.005m)
                {
                    cuenta.SaldoPendienteUSD = 0;
                    cuenta.Estado = "Pagada";
                }

                var montoBs = Math.Round(montoEfectivoBancoUSD * tasaEfectiva, 2, MidpointRounding.AwayFromZero);
                var usuarioId = await ObtenerUsuarioIdAsync();
                var usuarioNombre = User.FindFirstValue(ClaimTypes.Name) ?? "SISTEMA";

                CajaSesion? cajaAbierta = null;
                if (montoEfectivoBancoUSD > 0m && esEfectivo)
                {
                    cajaAbierta = await _context.CajaSesiones
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuarioNombre);
                    if (!cuentaContableId.HasValue && cajaAbierta?.CuentaContableId != null)
                        cuentaContableId = cajaAbierta.CuentaContableId;
                }

                var fechaAsiento = tieneRetencion ? fechaRecepRet : DateTime.Now;
                var asientoRes = tieneRetencion
                    ? await _motor.GenerarAsientoAbonoCxcConRetencionAsync(
                        cuenta, montoBs, montoRetBs, cuentaContableId, fechaAsiento, numCompRet, usuarioId)
                    : await _motor.GenerarAsientoAbonoCxcAsync(
                        cuenta, montoBs, cuentaContableId, fechaAsiento, usuarioId);

                if (!asientoRes.Generada)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { message = asientoRes.Advertencia ?? asientoRes.Mensaje });
                }

                var notasAbono = dto.Notas ?? string.Empty;
                if (tieneRetencion)
                {
                    var notaRet = $"Ret. IVA {numCompRet} ({montoRetBs:N2} Bs.)";
                    notasAbono = string.IsNullOrWhiteSpace(notasAbono) ? notaRet : $"{notasAbono} | {notaRet}";
                }

                var historial = new AbonoCXC
                {
                    EmpresaId = empresaId,
                    CuentaPorCobrarId = cuenta.Id,
                    MontoAbonadoMonedaBase = totalAplicadoUSD,
                    TasaDeCambio = tasaEfectiva,
                    MontoAbonadoBs = Math.Round(montoBs + montoRetBs, 2, MidpointRounding.AwayFromZero),
                    MetodoPago = metodo,
                    Notas = notasAbono,
                    CuentaContableId = cuentaContableId,
                    CuentaBancariaId = (montoEfectivoBancoUSD > 0m && !esEfectivo) ? dto.CuentaBancariaId : null,
                    Referencia = dto.Referencia ?? (tieneRetencion ? numCompRet : null),
                    Usuario = usuarioNombre,
                    AsientoContableId = asientoRes.AsientoId,
                    FechaAbono = DateTime.Now
                };
                _context.AbonosCXC.Add(historial);
                await _context.SaveChangesAsync();

                RetencionIvaRecibida? retRecibida = null;
                if (tieneRetencion)
                {
                    retRecibida = new RetencionIvaRecibida
                    {
                        EmpresaId = empresaId,
                        ClienteId = clienteRetId,
                        NumeroComprobante = numCompRet,
                        TipoTransaccion = "01",
                        FechaComprobante = fechaCompRet,
                        FechaRecepcion = fechaRecepRet,
                        PorcentajeRetencion = dto.PorcentajeRetencionIva is > 0 and <= 100
                            ? dto.PorcentajeRetencionIva.Value
                            : 75,
                        MontoTotalRetenidoBs = montoRetBs,
                        Estado = "Vigente",
                        CuentaContrapartidaClave = "CXC_CLIENTES",
                        Observacion = $"Cobro CxC #{cuenta.Id}",
                        Usuario = usuarioNombre,
                        FechaRegistro = DateHelper.GetVenezuelaTime(),
                        AbonoCxcId = historial.Id,
                        AsientoContableId = asientoRes.AsientoId,
                        Detalles = new List<RetencionIvaRecibidaDetalle>
                        {
                            new()
                            {
                                VentaId = cuenta.VentaId,
                                NumeroFacturaAfectada = !string.IsNullOrWhiteSpace(cuenta.Venta?.NumeroFactura)
                                    ? cuenta.Venta.NumeroFactura
                                    : $"CXC-{cuenta.Id}",
                                FechaFacturaAfectada = cuenta.Venta?.FechaVenta ?? cuenta.FechaEmision,
                                BaseImponibleBs = cuenta.Venta?.SubtotalMonedaExt ?? 0m,
                                IvaFacturaBs = cuenta.Venta?.IvaMonedaExt ?? 0m,
                                IvaRetenidoBs = montoRetBs
                            }
                        }
                    };
                    _context.RetencionesIvaRecibidas.Add(retRecibida);
                }

                if (montoEfectivoBancoUSD > 0m && esEfectivo)
                {
                    var esBs = metodo.Contains("Bs", StringComparison.OrdinalIgnoreCase) || metodo.Contains("VES", StringComparison.OrdinalIgnoreCase);
                    _context.MovimientosCaja.Add(new MovimientoCaja
                    {
                        EmpresaId = empresaId,
                        CajaSesionId = cajaAbierta?.Id,
                        Tipo = "INGRESO",
                        MetodoPago = esBs ? "EFECTIVO_VES" : "EFECTIVO_USD",
                        Moneda = esBs ? "VES" : "USD",
                        MontoUSD = montoEfectivoBancoUSD,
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
                else if (montoEfectivoBancoUSD > 0m && _bancos != null)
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

                if (retRecibida != null && _imprentaService != null)
                {
                    await _imprentaService.SincronizarRetencionIvaAsync(retRecibida.Id, empresaId);
                }

                return Ok(new
                {
                    message = "Abono procesado con éxito",
                    nuevoSaldoUSD = cuenta.SaldoPendienteUSD,
                    estado = cuenta.Estado,
                    asientoId = asientoRes.AsientoId,
                    retencionAplicadaUSD = montoRetUSD,
                    retencionAplicadaBs = montoRetBs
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
        public async Task<ActionResult> GetCXPPendientes(
            [FromQuery] int empresaId,
            [FromQuery] bool incluirPagadas = false,
            [FromQuery] string? estadoFiltro = null)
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

            var estNorm = (estadoFiltro ?? (incluirPagadas ? "TODAS" : "PENDIENTES")).Trim().ToUpperInvariant();
            if (estNorm == "PAGADAS")
                query = query.Where(c => c.Estado == "Pagada" || c.SaldoPendienteUSD <= 0.005m);
            else if (estNorm == "PENDIENTES")
                query = query.Where(c => c.Estado == "Pendiente" && c.SaldoPendienteUSD > 0.005m);

            var cxps = await query
                .OrderByDescending(c => estNorm == "PENDIENTES" ? DateTime.MinValue : c.FechaRegistro)
                .ThenBy(c => c.FechaVencimiento)
                .ToListAsync();

            var cxpIds = cxps.Select(c => c.Id).ToList();
            var abonosStats = cxpIds.Count > 0
                ? (await _context.AbonosCXP
                    .AsNoTracking()
                    .Where(a => a.EmpresaId == empresaId && cxpIds.Contains(a.CuentaPorPagarId))
                    .Select(a => new { a.CuentaPorPagarId, a.MontoAbonadoMonedaBase, a.MontoAbonadoBs })
                    .ToListAsync())
                    .GroupBy(a => a.CuentaPorPagarId)
                    .ToDictionary(g => g.Key, g => new
                    {
                        Cantidad = g.Count(),
                        TotalUsd = g.Sum(x => x.MontoAbonadoMonedaBase),
                        TotalBs = g.Sum(x => x.MontoAbonadoBs)
                    })
                : new();

            var lista = cxps.Select(c =>
            {
                abonosStats.TryGetValue(c.Id, out var st);
                return new
                {
                    c.Id,
                    c.CompraId,
                    NumeroFactura = c.Compra != null ? c.Compra.NumeroFactura : string.Empty,
                    NumeroControl = c.Compra != null ? c.Compra.NumeroControl : string.Empty,
                    FechaCompra = c.Compra != null ? c.Compra.FechaCompra : c.FechaRegistro,
                    TipoMoneda = c.Compra?.TipoMoneda ?? "USD",
                    TasaCompra = c.Compra?.TasaDeCambio ?? 0m,
                    TotalOriginalBs = c.Compra?.TotalMonedaExt,
                    Proveedor = c.Compra != null && c.Compra.Proveedor != null
                        ? new { c.Compra.Proveedor.CodigoProv, c.Compra.Proveedor.Razonsocial, c.Compra.Proveedor.RIF }
                        : null,
                    TotalOriginalUSD = c.MontoTotalUSD,
                    SaldoRestanteUSD = c.SaldoPendienteUSD,
                    TotalAbonadoUSD = st?.TotalUsd ?? Math.Max(0m, c.MontoTotalUSD - c.SaldoPendienteUSD),
                    TotalAbonadoBs = st?.TotalBs ?? 0m,
                    CantidadAbonos = st?.Cantidad ?? 0,
                    c.FechaVencimiento,
                    Estado = c.SaldoPendienteUSD <= 0.005m ? "Pagada" : c.Estado
                };
            }).ToList();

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
                .ThenByDescending(a => a.Id)
                .ToListAsync();

            var bancoIds = abonos.Where(a => a.CuentaBancariaId.HasValue).Select(a => a.CuentaBancariaId!.Value).Distinct().ToList();
            var bancosMap = bancoIds.Count > 0
                ? await _context.CuentasBancarias.AsNoTracking()
                    .Where(b => b.EmpresaId == empresaId && bancoIds.Contains(b.Id))
                    .ToDictionaryAsync(b => b.Id, b => $"{b.Banco} · {b.NumeroCuenta}")
                : new Dictionary<int, string>();

            return Ok(abonos.Select(a => new
            {
                a.Id,
                a.EmpresaId,
                a.CuentaPorPagarId,
                a.FechaAbono,
                a.MontoAbonadoMonedaBase,
                a.TasaDeCambio,
                a.MontoAbonadoBs,
                a.MetodoPago,
                a.CuentaContableId,
                a.CuentaBancariaId,
                BancoNombre = a.CuentaBancariaId.HasValue && bancosMap.TryGetValue(a.CuentaBancariaId.Value, out var bn) ? bn : null,
                a.Referencia,
                a.AsientoContableId,
                a.Notas
            }));
        }

        [HttpPost("cxp/abono")]
        public async Task<IActionResult> AbonarCXP([FromBody] RegistrarAbonoDto dto, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "AlmacenCompras");
            var esPagoEnBs = string.Equals(dto?.MonedaPago?.Trim(), "VES", StringComparison.OrdinalIgnoreCase)
                && (dto?.MontoAbonadoBs ?? 0m) > 0m;
            if (dto == null || (!esPagoEnBs && dto.MontoAbonadoMonedaBase <= 0m) || (esPagoEnBs && (dto.MontoAbonadoBs ?? 0m) <= 0m))
                return BadRequest("El monto del pago debe ser mayor que cero.");

            var cuenta = await _context.CuentasPorPagar
                .Include(c => c.Compra)
                .ThenInclude(cp => cp!.Proveedor)
                .FirstOrDefaultAsync(c => c.Id == dto.IdCuenta && c.EmpresaId == empresaId);

            if (cuenta == null) return NotFound("La cuenta por pagar no existe.");
            if (cuenta.Estado == "Pagada") return BadRequest("Esta deuda ya ha sido liquidada.");
            if (cuenta.Estado == "Anulada") return BadRequest("Esta cuenta por pagar fue anulada.");

            var fechaPagoEfectiva = dto.FechaPago.HasValue && dto.FechaPago.Value != default
                ? (dto.FechaPago.Value.TimeOfDay == TimeSpan.Zero ? dto.FechaPago.Value.Date.AddHours(12) : dto.FechaPago.Value)
                : DateTime.Now;

            var tasaBcv = dto.TasaDeCambio.HasValue && dto.TasaDeCambio.Value > 0m
                ? dto.TasaDeCambio.Value
                : await _context.TasaDeCambio
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == empresaId || t.EmpresaId == null)
                        && t.FechaVigencia < fechaPagoEfectiva.Date.AddDays(1))
                    .OrderByDescending(t => t.EmpresaId == empresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();
            var tasaEfectiva = tasaBcv > 0m ? tasaBcv : (cuenta.Compra?.TasaDeCambio > 0m ? cuenta.Compra.TasaDeCambio : 1m);

            decimal montoBs;
            decimal montoPagoUsd;
            if (esPagoEnBs)
            {
                montoBs = Math.Round(dto.MontoAbonadoBs!.Value, 2, MidpointRounding.AwayFromZero);
                var usdCalculado = Math.Round(montoBs / tasaEfectiva, 2, MidpointRounding.AwayFromZero);
                if (usdCalculado > cuenta.SaldoPendienteUSD + 0.02m)
                    return BadRequest("El pago excede la deuda actual.");
                montoPagoUsd = Math.Min(usdCalculado, cuenta.SaldoPendienteUSD);
            }
            else
            {
                var usdSolicitado = Math.Round(dto.MontoAbonadoMonedaBase, 2, MidpointRounding.AwayFromZero);
                if (usdSolicitado > cuenta.SaldoPendienteUSD + 0.02m)
                    return BadRequest("El pago no puede exceder la deuda actual.");
                montoPagoUsd = Math.Min(usdSolicitado, cuenta.SaldoPendienteUSD);
                montoBs = dto.MontoAbonadoBs.HasValue && dto.MontoAbonadoBs.Value > 0m
                    ? Math.Round(dto.MontoAbonadoBs.Value, 2, MidpointRounding.AwayFromZero)
                    : Math.Round(montoPagoUsd * tasaEfectiva, 2, MidpointRounding.AwayFromZero);
            }

            var metodo = dto.MetodoPago ?? "Transferencia";
            var esEfectivo = metodo.Contains("Efectivo", StringComparison.OrdinalIgnoreCase);

            int? cuentaContableId = dto.CuentaContableId;
            bool bancoEnUsd = false;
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
                bancoEnUsd = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase);
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                cuenta.SaldoPendienteUSD = Math.Round(cuenta.SaldoPendienteUSD - montoPagoUsd, 2);

                if (cuenta.SaldoPendienteUSD <= 0.005m)
                {
                    cuenta.SaldoPendienteUSD = 0m;
                    cuenta.Estado = "Pagada";
                }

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
                    cuenta, montoBs, cuentaContableId, fechaPagoEfectiva, usuarioId, dto.Referencia);
                if (!asientoRes.Generada)
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new { message = asientoRes.Advertencia ?? asientoRes.Mensaje });
                }

                var abono = new AbonoCXP
                {
                    EmpresaId = empresaId,
                    CuentaPorPagarId = cuenta.Id,
                    FechaAbono = fechaPagoEfectiva,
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
                        Fecha = fechaPagoEfectiva,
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
                        fechaPagoEfectiva,
                        "EGRESO",
                        "PAGO_PROVEEDOR",
                        dto.Referencia,
                        $"Pago a proveedor {nombreProv} (Fact. {cuenta.Compra?.NumeroFactura ?? "-"})",
                        "CXP",
                        cuenta.Id,
                        montoBs,
                        tasaEfectiva,
                        bancoEnUsd ? montoPagoUsd : null,
                        saveChanges: false);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "Pago a proveedor registrado y contabilizado",
                    saldoDeudaUSD = cuenta.SaldoPendienteUSD,
                    montoPagadoBs = montoBs,
                    montoPagadoUSD = montoPagoUsd,
                    tasaAplicada = tasaEfectiva,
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
        // 3. VER CUENTAS POR COBRAR (PENDIENTES / PAGADAS / TODAS) E HISTORIAL DE ABONOS
        // ==========================================
        [HttpGet("cxc/abonos/{cuentaId}")]
        public async Task<ActionResult> GetAbonosCXC(int cuentaId, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var cuenta = await _context.CuentasPorCobrar
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaId && c.EmpresaId == empresaId);
            if (cuenta == null)
                return NotFound(new { message = "La cuenta por cobrar no existe." });

            var abonos = await _context.AbonosCXC
                .AsNoTracking()
                .Where(a => a.CuentaPorCobrarId == cuentaId)
                .OrderByDescending(a => a.FechaAbono)
                .ThenByDescending(a => a.Id)
                .ToListAsync();

            var bancoIds = abonos.Where(a => a.CuentaBancariaId.HasValue).Select(a => a.CuentaBancariaId!.Value).Distinct().ToList();
            var bancosMap = bancoIds.Count > 0
                ? await _context.CuentasBancarias.AsNoTracking()
                    .Where(b => b.EmpresaId == empresaId && bancoIds.Contains(b.Id))
                    .ToDictionaryAsync(b => b.Id, b => $"{b.Banco} · {b.NumeroCuenta}")
                : new Dictionary<int, string>();

            var abonoIds = abonos.Select(a => a.Id).ToList();
            var retPorAbono = abonoIds.Count > 0
                ? (await _context.RetencionesIvaRecibidas.AsNoTracking()
                    .Where(r => r.EmpresaId == empresaId && r.AbonoCxcId.HasValue && abonoIds.Contains(r.AbonoCxcId.Value) && r.Estado == "Vigente")
                    .ToListAsync())
                    .GroupBy(r => r.AbonoCxcId!.Value)
                    .ToDictionary(g => g.Key, g => g.First())
                : new Dictionary<int, RetencionIvaRecibida>();

            return Ok(abonos.Select(a =>
            {
                retPorAbono.TryGetValue(a.Id, out var ret);
                var tasaRef = a.TasaDeCambio ?? (cuenta.TasaOrigenBCV > 0m ? cuenta.TasaOrigenBCV : 1m);
                var montoBs = a.MontoAbonadoBs ?? Math.Round(a.MontoAbonadoMonedaBase * tasaRef, 2);
                return new
                {
                    a.Id,
                    a.CuentaPorCobrarId,
                    a.FechaAbono,
                    a.MontoAbonadoMonedaBase,
                    TasaDeCambio = a.TasaDeCambio,
                    MontoAbonadoBs = montoBs,
                    a.MetodoPago,
                    a.CuentaBancariaId,
                    BancoNombre = a.CuentaBancariaId.HasValue && bancosMap.TryGetValue(a.CuentaBancariaId.Value, out var bNom) ? bNom : null,
                    a.Referencia,
                    Usuario = a.Usuario ?? ret?.Usuario,
                    AsientoContableId = a.AsientoContableId ?? ret?.AsientoContableId,
                    a.Notas,
                    TieneRetencionIva = ret != null,
                    NumeroComprobanteRetencion = ret?.NumeroComprobante,
                    FechaComprobanteRetencion = ret?.FechaComprobante,
                    MontoRetencionIvaBs = ret?.MontoTotalRetenidoBs
                };
            }));
        }

        [HttpGet("cxc/pendientes")]
        public async Task<ActionResult> GetCXCPendientes(
            [FromQuery] int empresaId,
            [FromQuery] string? tipoCartera = null,
            [FromQuery] string? estadoFiltro = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var query = _context.CuentasPorCobrar
                .AsNoTracking()
                .Include(c => c.Venta)
                .ThenInclude(v => v!.Cliente)
                .Where(c => c.EmpresaId == empresaId);

            var estNorm = (estadoFiltro ?? "PENDIENTES").Trim().ToUpperInvariant();
            if (estNorm == "PAGADAS")
            {
                query = query.Where(c => c.Estado != "Anulada" && (c.Estado == "Pagada" || c.SaldoPendienteUSD <= 0.005m));
            }
            else if (estNorm == "TODAS")
            {
                query = query.Where(c => c.Estado != "Anulada");
            }
            else
            {
                query = query.Where(c => c.Estado != "Pagada"
                    && c.Estado != "Anulada"
                    && (c.Estado == "Pendiente" || c.SaldoPendienteUSD > 0.005m));
            }

            if (!string.IsNullOrWhiteSpace(tipoCartera))
                query = query.Where(c => c.TipoCartera == tipoCartera);

            var lista = await query
                .OrderByDescending(c => estNorm == "PENDIENTES" ? DateTime.MinValue : c.FechaEmision)
                .ThenBy(c => c.FechaVencimiento)
                .ToListAsync();
            var deudorIds = lista.Where(c => c.ClienteDeudorId.HasValue).Select(c => c.ClienteDeudorId!.Value).Distinct().ToList();
            var deudores = deudorIds.Count > 0
                ? await _context.Clientes.AsNoTracking().Where(cl => deudorIds.Contains(cl.Id)).ToDictionaryAsync(cl => cl.Id)
                : new Dictionary<int, Cliente>();

            var pacienteIds = lista.Where(c => c.Venta?.PacienteId != null).Select(c => c.Venta!.PacienteId!.Value).Distinct().ToList();
            var pacientesMap = pacienteIds.Count > 0
                ? await _context.Clientes.AsNoTracking().Where(cl => pacienteIds.Contains(cl.Id)).ToDictionaryAsync(cl => cl.Id)
                : new Dictionary<int, Cliente>();

            var ordenIds = lista.Where(c => c.OrdenCasheaId.HasValue).Select(c => c.OrdenCasheaId!.Value).Distinct().ToList();
            var ordenes = ordenIds.Count > 0
                ? await _context.OrdenesCashea.AsNoTracking().Where(o => ordenIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id)
                : new Dictionary<int, OrdenCashea>();

            var cxcIds = lista.Select(c => c.Id).ToList();
            var conteoAbonosPorCxc = cxcIds.Count > 0
                ? await _context.AbonosCXC.AsNoTracking()
                    .Where(a => cxcIds.Contains(a.CuentaPorCobrarId))
                    .GroupBy(a => a.CuentaPorCobrarId)
                    .Select(g => new { CuentaId = g.Key, Cantidad = g.Count(), TotalAbonado = g.Sum(x => x.MontoAbonadoMonedaBase) })
                    .ToDictionaryAsync(x => x.CuentaId)
                : new();

            var ventaIds = lista.Where(c => c.VentaId.HasValue).Select(c => c.VentaId!.Value).Distinct().ToList();
            var retenidoPorVenta = ventaIds.Count > 0
                ? await _context.RetencionesIvaRecibidasDetalles
                    .AsNoTracking()
                    .Where(d => d.VentaId.HasValue
                        && ventaIds.Contains(d.VentaId.Value)
                        && d.Retencion != null
                        && d.Retencion.EmpresaId == empresaId
                        && d.Retencion.Estado == "Vigente")
                    .GroupBy(d => d.VentaId!.Value)
                    .Select(g => new { VentaId = g.Key, Retenido = g.Sum(x => x.IvaRetenidoBs) })
                    .ToDictionaryAsync(x => x.VentaId, x => x.Retenido)
                : new Dictionary<int, decimal>();

            var pendientes = lista.Select(c =>
            {
                Cliente? deudor = null;
                if (c.ClienteDeudorId.HasValue) deudores.TryGetValue(c.ClienteDeudorId.Value, out deudor);
                Cliente? pacienteCli = null;
                if (c.Venta?.PacienteId != null) pacientesMap.TryGetValue(c.Venta.PacienteId.Value, out pacienteCli);
                OrdenCashea? ord = null;
                if (c.OrdenCasheaId.HasValue) ordenes.TryGetValue(c.OrdenCasheaId.Value, out ord);
                decimal yaRetenido = 0m;
                if (c.VentaId.HasValue) retenidoPorVenta.TryGetValue(c.VentaId.Value, out yaRetenido);
                conteoAbonosPorCxc.TryGetValue(c.Id, out var abInfo);

                return new
                {
                    c.Id,
                    c.VentaId,
                    c.CompraId,
                    c.TipoCartera,
                    Estado = c.SaldoPendienteUSD > 0.005m ? "Pendiente" : "Pagada",
                    EsCredito = c.Venta?.EsCredito ?? false,
                    EsVentaMixta = c.Venta?.EsVentaMixta ?? false,
                    EsVentaCashea = c.Venta?.EsVentaCashea ?? false,
                    ClienteDeudorId = c.ClienteDeudorId ?? c.Venta?.ClienteId,
                    c.OrdenCasheaId,
                    NumeroOrdenCashea = ord?.NumeroOrdenCashea,
                    NumeroFactura = c.Venta?.NumeroFactura ?? ord?.NumeroFactura,
                    NumeroControl = c.Venta?.NumeroControl,
                    FormatoEmision = c.Venta?.FormatoEmision,
                    EstadoTimbradoDigital = c.Venta?.EstadoTimbradoDigital,
                    ClienteEmail = (deudor ?? c.Venta?.Cliente)?.Email,
                    FechaVenta = c.Venta?.FechaVenta,
                    SubtotalMonedaExt = c.Venta?.SubtotalMonedaExt ?? 0m,
                    IvaMonedaExt = c.Venta?.IvaMonedaExt ?? 0m,
                    TotalMonedaExt = c.Venta?.TotalMonedaExt ?? 0m,
                    TasaVenta = c.Venta?.TasaDeCambio ?? 0m,
                    YaRetenidoIvaBs = yaRetenido,
                    PacienteId = c.Venta?.PacienteId,
                    HistoriaClinicaId = pacienteCli?.HistoriaClinicaId ?? c.Venta?.Cliente?.HistoriaClinicaId,
                    NumeroHistoriaClinica = pacienteCli?.NumeroHistoriaClinica ?? c.Venta?.CedulaHistoria,
                    PacienteNombre = pacienteCli?.Nombre ?? c.Venta?.Paciente ?? c.Venta?.Cliente?.Nombre,
                    Cliente = deudor ?? c.Venta?.Cliente,
                    TotalOriginalUSD = c.MontoTotalUSD,
                    SaldoRestanteUSD = c.SaldoPendienteUSD,
                    TotalAbonadoUSD = abInfo?.TotalAbonado ?? Math.Max(0m, c.MontoTotalUSD - c.SaldoPendienteUSD),
                    CantidadAbonos = abInfo?.Cantidad ?? 0,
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