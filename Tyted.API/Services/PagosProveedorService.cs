using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.DTOs;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Motor transaccional unificado de pagos a proveedores (Compras e Inventario,
/// Compras Fiscales y Gastos a Crédito). Garantiza la misma lógica contable,
/// de retenciones IVA/ISLR, de saldos CxP y de auxiliares Bancos/Caja tanto
/// desde CuentasPorPagar.jsx como desde RegistrarPago en Libro de Compras.
/// </summary>
public class PagosProveedorService
{
    private readonly TytedContext _context;
    private readonly MotorAsientosAutomaticos _motor;
    private readonly RetencionIvaService _retencionIva;
    private readonly RetencionIslrService _retencionIslr;
    private readonly BancosService? _bancos;

    public PagosProveedorService(
        TytedContext context,
        MotorAsientosAutomaticos motor,
        RetencionIvaService retencionIva,
        RetencionIslrService retencionIslr,
        BancosService? bancos = null)
    {
        _context = context;
        _motor = motor;
        _retencionIva = retencionIva;
        _retencionIslr = retencionIslr;
        _bancos = bancos;
    }

    public async Task<ResultadoPagoProveedor> AbonarCxpAsync(
        RegistrarAbonoDto dto,
        int empresaId,
        int usuarioId,
        string usuarioNombre)
    {
        if (dto == null)
            throw new InvalidOperationException("El cuerpo del pago es obligatorio.");

        var cuenta = await _context.CuentasPorPagar
            .Include(c => c.Compra).ThenInclude(cp => cp!.Proveedor)
            .Include(c => c.Gasto).ThenInclude(g => g!.Proveedor)
            .FirstOrDefaultAsync(c => c.Id == dto.IdCuenta && c.EmpresaId == empresaId);

        if (cuenta == null)
            throw new KeyNotFoundException("La cuenta por pagar no existe.");
        if (cuenta.Estado == "Pagada")
            throw new InvalidOperationException("Esta deuda ya ha sido liquidada.");
        if (cuenta.Estado == "Anulada")
            throw new InvalidOperationException("Esta cuenta por pagar fue anulada.");

        var fechaPagoEfectiva = dto.FechaPago.HasValue && dto.FechaPago.Value != default
            ? (dto.FechaPago.Value.TimeOfDay == TimeSpan.Zero ? dto.FechaPago.Value.Date.AddHours(12) : dto.FechaPago.Value)
            : DateTime.Now;

        var tasaDoc = cuenta.Compra?.TasaDeCambio > 0m
            ? cuenta.Compra.TasaDeCambio
            : (cuenta.Gasto?.TasaDeCambio > 0m ? cuenta.Gasto.TasaDeCambio : 1m);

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
        var tasaEfectiva = tasaBcv > 0m ? tasaBcv : tasaDoc;

        // Retenciones vigentes actuales del documento origen
        var retIva = await _context.RetencionesIvaEmitidas
            .FirstOrDefaultAsync(r => r.EmpresaId == empresaId && r.Estado == "Emitida"
                && ((cuenta.CompraId.HasValue && r.CompraId == cuenta.CompraId.Value)
                    || (cuenta.GastoId.HasValue && r.GastoId == cuenta.GastoId.Value)));

        var retIslr = await _context.RetencionesIslrEmitidas
            .FirstOrDefaultAsync(r => r.EmpresaId == empresaId && r.Estado == "Emitida"
                && ((cuenta.CompraId.HasValue && r.CompraId == cuenta.CompraId.Value)
                    || (cuenta.GastoId.HasValue && r.GastoId == cuenta.GastoId.Value)));

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            // 1. Emisión tardía de Retención de IVA (solo si se registró con 0% y el SPE la solicita ahora)
            if (dto.EmitirRetencionIvaPorcentaje.HasValue && dto.EmitirRetencionIvaPorcentaje.Value > 0)
            {
                if (retIva != null)
                    throw new InvalidOperationException(
                        $"Este documento ya tiene un comprobante de retención de IVA vigente ({retIva.NumeroComprobante}); no se permite volver a retener IVA.");

                retIva = await _retencionIva.EmitirSobreDocumentoAsync(
                    empresaId,
                    dto.EmitirRetencionIvaPorcentaje.Value,
                    compraId: cuenta.CompraId,
                    gastoId: cuenta.GastoId,
                    contabilizarCausacion: false,
                    usuarioId: usuarioId,
                    actualizarCxpSiPendiente: false);
            }

            // 2. Emisión de Retención ISLR en el acto de pago (hecho generador = pago: usa fecha y tasa BCV del pago)
            if (dto.EmitirRetencionIslrConceptoId.HasValue && dto.EmitirRetencionIslrConceptoId.Value > 0)
            {
                if (retIslr != null)
                    throw new InvalidOperationException(
                        $"Este documento ya posee un comprobante de retención ISLR vigente ({retIslr.NumeroComprobante}); no se permite duplicar.");

                decimal baseDocBs;
                if (cuenta.Compra != null)
                {
                    var esUsd = !string.Equals(cuenta.Compra.TipoMoneda, "VES", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(cuenta.Compra.TipoMoneda, "BS", StringComparison.OrdinalIgnoreCase);
                    baseDocBs = esUsd && cuenta.Compra.SubtotalMonedaBase > 0m
                        ? Math.Round(cuenta.Compra.SubtotalMonedaBase * tasaEfectiva, 2, MidpointRounding.AwayFromZero)
                        : (cuenta.Compra.SubtotalMonedaExt > 0m
                            ? cuenta.Compra.SubtotalMonedaExt
                            : Math.Round(cuenta.Compra.SubtotalMonedaBase * tasaEfectiva, 2, MidpointRounding.AwayFromZero));
                }
                else if (cuenta.Gasto != null)
                {
                    baseDocBs = cuenta.Gasto.MontoMonedaExt > 0m
                        ? cuenta.Gasto.MontoMonedaExt
                        : Math.Round(cuenta.Gasto.Monto * tasaEfectiva, 2, MidpointRounding.AwayFromZero);
                }
                else
                {
                    baseDocBs = 0m;
                }

                var baseIslr = dto.EmitirRetencionIslrBaseBs.HasValue && dto.EmitirRetencionIslrBaseBs.Value > 0m
                    ? dto.EmitirRetencionIslrBaseBs.Value
                    : baseDocBs;

                var conceptoIslr = await _context.ConceptosOperacionales
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == dto.EmitirRetencionIslrConceptoId.Value && c.EmpresaId == empresaId);
                var pctIslr = dto.EmitirRetencionIslrPorcentaje ?? conceptoIslr?.PorcentajeRetencion ?? 0m;

                retIslr = await _retencionIslr.EmitirAsync(
                    empresaId: empresaId,
                    baseImponible: baseIslr,
                    porcentaje: pctIslr,
                    tasaDeCambio: tasaEfectiva,
                    compraId: cuenta.CompraId,
                    gastoId: cuenta.GastoId,
                    conceptoOperacionalId: dto.EmitirRetencionIslrConceptoId.Value,
                    fechaOperacion: fechaPagoEfectiva,
                    generarAsientoContable: false,
                    usuarioId: usuarioId);
            }

            // 3. Si hay retención ISLR sin asiento aún, contabilizarla primero (idempotente)
            //    y ajustar el saldo pendiente CxP solo si no se había rebajado aún.
            if (retIslr != null && !retIslr.AsientoContableId.HasValue)
            {
                var rIslr = await _retencionIslr.ContabilizarAsync(retIslr, usuarioId);
                if (!rIslr.Generada)
                    throw new InvalidOperationException(rIslr.Advertencia ?? rIslr.Mensaje);
            }
            if (retIslr != null && cuenta.MontoRetencionIslrUSD <= 0.005m)
            {
                var tasaUsdIslr = retIslr.TasaDeCambio > 0m ? retIslr.TasaDeCambio : tasaEfectiva;
                var islrUsd = tasaUsdIslr > 0m
                    ? Math.Round(retIslr.MontoRetenidoBs / tasaUsdIslr, 2, MidpointRounding.AwayFromZero)
                    : retIslr.MontoRetenidoUsd;
                if (cuenta.MontoBrutoFacturaUSD <= 0m)
                    cuenta.MontoBrutoFacturaUSD = cuenta.MontoTotalUSD;
                cuenta.MontoRetencionIslrUSD = islrUsd;
                cuenta.SaldoPendienteUSD = Math.Max(0m, Math.Round(cuenta.SaldoPendienteUSD - islrUsd, 2, MidpointRounding.AwayFromZero));
            }

            // 4. Retención de IVA aún sin asiento (caso legado o emisión tardía en CxP):
            //    si ya tiene AsientoContableId (causación), NO se descuenta ni contabiliza de nuevo.
            var ivaNoContabBs = (retIva != null && !retIva.AsientoContableId.HasValue)
                ? Math.Round(retIva.MontoRetenidoBs, 2, MidpointRounding.AwayFromZero)
                : 0m;
            var ivaNoContabUsd = ivaNoContabBs > 0.005m
                ? (tasaDoc > 0m
                    ? Math.Round(ivaNoContabBs / tasaDoc, 2, MidpointRounding.AwayFromZero)
                    : retIva!.MontoRetenido)
                : 0m;
            var maxEfectivoUsd = Math.Max(0m, Math.Round(cuenta.SaldoPendienteUSD - ivaNoContabUsd, 2, MidpointRounding.AwayFromZero));

            var esPagoEnBs = string.Equals(dto.MonedaPago?.Trim(), "VES", StringComparison.OrdinalIgnoreCase)
                && (dto.MontoAbonadoBs ?? 0m) > 0m;

            decimal montoBs = 0m;
            decimal montoPagoUsd = 0m;
            if (esPagoEnBs && (dto.MontoAbonadoBs ?? 0m) > 0m)
            {
                montoBs = Math.Round(dto.MontoAbonadoBs!.Value, 2, MidpointRounding.AwayFromZero);
                var usdCalculado = Math.Round(montoBs / tasaEfectiva, 2, MidpointRounding.AwayFromZero);
                if (usdCalculado > maxEfectivoUsd + 0.02m)
                    throw new InvalidOperationException("El pago excede la deuda neta actual.");
                montoPagoUsd = Math.Min(usdCalculado, maxEfectivoUsd);
            }
            else if (dto.MontoAbonadoMonedaBase > 0m)
            {
                var usdSolicitado = Math.Round(dto.MontoAbonadoMonedaBase, 2, MidpointRounding.AwayFromZero);
                if (usdSolicitado > maxEfectivoUsd + 0.02m)
                    throw new InvalidOperationException("El pago no puede exceder la deuda neta actual.");
                montoPagoUsd = Math.Min(usdSolicitado, maxEfectivoUsd);
                montoBs = dto.MontoAbonadoBs.HasValue && dto.MontoAbonadoBs.Value > 0m
                    ? Math.Round(dto.MontoAbonadoBs.Value, 2, MidpointRounding.AwayFromZero)
                    : Math.Round(montoPagoUsd * tasaEfectiva, 2, MidpointRounding.AwayFromZero);
            }
            else if (ivaNoContabBs <= 0.005m)
            {
                throw new InvalidOperationException("El monto del pago debe ser mayor que cero.");
            }

            var metodo = dto.MetodoPago ?? (montoPagoUsd > 0m ? "Transferencia" : "Retención Fiscal");
            var esEfectivo = metodo.Contains("Efectivo", StringComparison.OrdinalIgnoreCase);

            int? cuentaContableId = dto.CuentaContableId;
            bool bancoEnUsd = false;
            if (montoPagoUsd > 0.005m && !esEfectivo)
            {
                if (!dto.CuentaBancariaId.HasValue || dto.CuentaBancariaId.Value <= 0)
                    throw new InvalidOperationException("Debe seleccionar la cuenta bancaria emisora para métodos electrónicos/transferencia.");
                if (string.IsNullOrWhiteSpace(dto.Referencia))
                    throw new InvalidOperationException("El N° de referencia bancaria es obligatorio para conciliación.");

                var banco = await _context.CuentasBancarias
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId.Value && b.EmpresaId == empresaId && b.Activa);
                if (banco == null)
                    throw new InvalidOperationException("La cuenta bancaria seleccionada no existe o está inactiva.");

                cuentaContableId = banco.CuentaContableId;
                bancoEnUsd = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase);
            }

            CajaSesion? cajaAbierta = null;
            if (montoPagoUsd > 0.005m && esEfectivo)
            {
                cajaAbierta = await _context.CajaSesiones
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuarioNombre);
                if (!cuentaContableId.HasValue && cajaAbierta?.CuentaContableId != null)
                    cuentaContableId = cajaAbierta.CuentaContableId;
            }

            // 5. Asiento compuesto unificado: Debe Proveedores (efectivo + retIVA pendiente) |
            //    Haber Banco/Caja (neto efectivo) + Haber IVA_RETENCION (retIVA pendiente)
            var asientoRes = await _motor.GenerarAsientoPagoCxpConRetencionIvaAsync(
                cuenta, montoBs, ivaNoContabBs, cuentaContableId, fechaPagoEfectiva, usuarioId, dto.Referencia);
            if (!asientoRes.Generada)
                throw new InvalidOperationException(asientoRes.Advertencia ?? asientoRes.Mensaje);

            if (retIva != null && ivaNoContabBs > 0.005m)
            {
                retIva.AsientoContableId = asientoRes.AsientoId;
                if (cuenta.MontoBrutoFacturaUSD <= 0m)
                    cuenta.MontoBrutoFacturaUSD = cuenta.MontoTotalUSD;
                cuenta.MontoRetencionIvaUSD = Math.Round(cuenta.MontoRetencionIvaUSD + ivaNoContabUsd, 4, MidpointRounding.AwayFromZero);
            }

            cuenta.SaldoPendienteUSD = Math.Max(0m, Math.Round(cuenta.SaldoPendienteUSD - montoPagoUsd - ivaNoContabUsd, 2, MidpointRounding.AwayFromZero));
            if (cuenta.SaldoPendienteUSD <= 0.005m)
            {
                cuenta.SaldoPendienteUSD = 0m;
                cuenta.Estado = "Pagada";
                if (cuenta.Compra != null && !cuenta.Compra.AsientoPagoId.HasValue)
                {
                    cuenta.Compra.AsientoPagoId = asientoRes.AsientoId;
                    cuenta.Compra.FechaPago = fechaPagoEfectiva;
                }
                if (cuenta.Gasto != null && !cuenta.Gasto.AsientoPagoId.HasValue)
                {
                    cuenta.Gasto.AsientoPagoId = asientoRes.AsientoId;
                    cuenta.Gasto.FechaPago = fechaPagoEfectiva;
                }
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
                CuentaBancariaId = (montoPagoUsd > 0.005m && !esEfectivo) ? dto.CuentaBancariaId : null,
                Referencia = dto.Referencia,
                AsientoContableId = asientoRes.AsientoId,
                Notas = dto.Notas
            };
            _context.AbonosCXP.Add(abono);

            var numDoc = cuenta.Compra?.NumeroFactura ?? cuenta.Gasto?.NumeroFactura ?? "-";
            var nombreProv = cuenta.Compra?.Proveedor?.Razonsocial
                ?? cuenta.Gasto?.Proveedor?.Razonsocial
                ?? $"CXP #{cuenta.Id}";

            if (montoPagoUsd > 0.005m && esEfectivo)
            {
                var esBs = metodo.Contains("Bs", StringComparison.OrdinalIgnoreCase)
                    || metodo.Contains("VES", StringComparison.OrdinalIgnoreCase);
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
                    Concepto = $"Pago a proveedor {nombreProv} en efectivo (Fact. {numDoc})",
                    Fecha = fechaPagoEfectiva,
                    Usuario = usuarioNombre
                });
            }
            else if (montoPagoUsd > 0.005m && _bancos != null)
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
                    $"Pago a proveedor {nombreProv} (Fact. {numDoc})",
                    "CXP",
                    cuenta.Id,
                    montoBs,
                    tasaEfectiva,
                    bancoEnUsd ? montoPagoUsd : null,
                    saveChanges: false);
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return new ResultadoPagoProveedor
            {
                SaldoDeudaUSD = cuenta.SaldoPendienteUSD,
                MontoPagadoBs = montoBs,
                MontoPagadoUSD = montoPagoUsd,
                TasaAplicada = tasaEfectiva,
                Estado = cuenta.Estado,
                AsientoId = asientoRes.AsientoId,
                NumeroComprobante = asientoRes.NumeroComprobante,
                RetencionIvaEmitidaId = retIva?.Id,
                RetencionIvaNumero = retIva?.NumeroComprobante,
                RetencionIslrEmitidaId = retIslr?.Id,
                RetencionIslrNumero = retIslr?.NumeroComprobante
            };
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }
}

public class ResultadoPagoProveedor
{
    public decimal SaldoDeudaUSD { get; set; }
    public decimal MontoPagadoBs { get; set; }
    public decimal MontoPagadoUSD { get; set; }
    public decimal TasaAplicada { get; set; }
    public string Estado { get; set; } = "Pendiente";
    public int AsientoId { get; set; }
    public string NumeroComprobante { get; set; } = string.Empty;
    public int? RetencionIvaEmitidaId { get; set; }
    public string? RetencionIvaNumero { get; set; }
    public int? RetencionIslrEmitidaId { get; set; }
    public string? RetencionIslrNumero { get; set; }
}
