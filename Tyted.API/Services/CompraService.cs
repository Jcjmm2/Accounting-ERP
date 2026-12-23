using Tyted.API.Data;
using Tyted.API.Models;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Helpers;

namespace Tyted.API.Services
{
    public class CompraService
    {
        private readonly TytedContext _context;
        private readonly MotorAsientosAutomaticos? _motor;
        private readonly BancosService? _bancos;
        private readonly ValidadorDuplicadoFiscalCompraService _validadorDuplicado;
        private readonly RetencionIvaService? _retencionIva;
        private readonly RetencionIslrService? _retencionIslr;

        public CompraService(
            TytedContext context,
            MotorAsientosAutomaticos? motor = null,
            BancosService? bancos = null,
            ValidadorDuplicadoFiscalCompraService? validadorDuplicado = null,
            RetencionIvaService? retencionIva = null,
            RetencionIslrService? retencionIslr = null)
        {
            _context = context;
            _motor = motor;
            _bancos = bancos;
            _validadorDuplicado = validadorDuplicado ?? new ValidadorDuplicadoFiscalCompraService(context);
            _retencionIva = retencionIva;
            _retencionIslr = retencionIslr;
        }

        public async Task<Compra> RegistrarCompraAsync(Compra compra, int usuarioId = 1, bool contabilizarAutomaticamente = true)
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (compra.Detalles == null || !compra.Detalles.Any())
                    throw new InvalidOperationException("La compra no tiene productos detallados.");

                if (!string.IsNullOrWhiteSpace(compra.NumeroFactura))
                    compra.NumeroFactura = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(compra.NumeroFactura);
                if (!string.IsNullOrWhiteSpace(compra.NumeroControl))
                    compra.NumeroControl = ValidadorDuplicadoFiscalCompraService.NormalizarDocumentoNullable(compra.NumeroControl);
                compra.TipoTransaccion = ValidadorDuplicadoFiscalCompraService.NormalizarTipoTransaccion(compra.TipoTransaccion);

                if (compra.CodigoProv.HasValue && !string.IsNullOrWhiteSpace(compra.NumeroFactura))
                {
                    await _validadorDuplicado.ValidarYArrojarSiDuplicadoAsync(
                        compra.EmpresaId,
                        compra.CodigoProv,
                        compra.NumeroFactura,
                        compra.NumeroControl,
                        compra.TipoTransaccion,
                        compra.ConfirmarDuplicadoMaquinaDistinta);

                    compra.AdvertenciaIslr = await ValidarYAdvertirNotaSobreIslrAsync(
                        _context, compra.EmpresaId, compra.CodigoProv, compra.NumeroFactura, compra.TipoTransaccion);
                }

                // 1. Vincular la compra al contexto
                _context.Compras.Add(compra);

                var tasa = compra.TasaDeCambio > 0 ? compra.TasaDeCambio : 1m;
                var lotesNuevos = new List<(ProductoLote Lote, InventarioMovimiento Mov)>();

                foreach (var detalle in compra.Detalles)
                {
                    detalle.EmpresaId = compra.EmpresaId;

                    var producto = await _context.Productos
                        .FirstOrDefaultAsync(p => p.CodigoProd == detalle.CodigoProd && p.EmpresaId == compra.EmpresaId);

                    if (producto == null)
                        throw new InvalidOperationException($"Producto con código {detalle.CodigoProd} no existe en esta empresa.");

                    var unidadProducto = await _context.ProductosUnidad
                        .FirstOrDefaultAsync(u => u.IdProductoUnidad == detalle.IdProductoUnidad && u.CodigoProd == producto.CodigoProd);

                    if (unidadProducto == null)
                        throw new InvalidOperationException($"Error de configuración de unidad para {detalle.CodigoProd}.");

                    decimal factor = unidadProducto.CantidadEquivalente;

                    // 2. Normalización dual USD / Bs.
                    if (compra.TipoMoneda == "VES" || compra.TipoMoneda == "BS")
                    {
                        if (detalle.CostoUnitarioMonedaBase == 0 && tasa > 0)
                        {
                            detalle.CostoUnitarioMonedaBase = Math.Round(detalle.CostoUnitarioMonedaExt / tasa, 4);
                        }
                    }
                    else
                    {
                        if (detalle.CostoUnitarioMonedaExt == 0)
                            detalle.CostoUnitarioMonedaExt = Math.Round(detalle.CostoUnitarioMonedaBase * tasa, 4);
                    }

                    // 3. Desglose de Costo Unitario Real en USD
                    decimal costoUnitarioRealUSD = detalle.CostoUnitarioMonedaBase / (factor > 0 ? factor : 1);

                    // Actualizamos maestro de productos y la presentación específica
                    producto.CostoUnitarioBase = costoUnitarioRealUSD;
                    unidadProducto.CostoUnitarioMonedaBase = detalle.CostoUnitarioMonedaBase;

                    if (detalle.FechaVencimiento.HasValue &&
                        (!producto.FechaVencimiento.HasValue || detalle.FechaVencimiento.Value < producto.FechaVencimiento.Value))
                    {
                        producto.FechaVencimiento = detalle.FechaVencimiento.Value;
                    }

                    // SERVICIO/FASE 2: solo los INSUMOS inventariables (ControlaInventario && !EsServicio) mueven stock y kardex.
                    if (producto.ControlaInventario && !producto.EsServicio)
                    {
                        decimal cantidadRealEntrada = detalle.Cantidad * factor;
                        producto.StockActual += cantidadRealEntrada;

                        var loteNumero = !string.IsNullOrWhiteSpace(detalle.NumeroLote)
                            ? detalle.NumeroLote.Trim()
                            : (detalle.FechaVencimiento.HasValue ? $"LOTE-{compra.NumeroFactura ?? DateTime.Now.ToString("yyyyMMdd")}" : null);

                        ProductoLote? lote = null;
                        if (!string.IsNullOrWhiteSpace(loteNumero) || detalle.FechaVencimiento.HasValue)
                        {
                            lote = new ProductoLote
                            {
                                EmpresaId = compra.EmpresaId,
                                CodigoProd = producto.CodigoProd,
                                NumeroLote = loteNumero ?? "GENERAL",
                                FechaVencimiento = detalle.FechaVencimiento,
                                StockInicial = cantidadRealEntrada,
                                StockDisponible = cantidadRealEntrada,
                                CostoUnitarioUSD = costoUnitarioRealUSD,
                                FechaIngreso = DateHelper.GetVenezuelaTime(),
                                Activo = true
                            };
                            _context.ProductoLotes.Add(lote);
                        }

                        var movimiento = new InventarioMovimiento
                        {
                            EmpresaId = compra.EmpresaId,
                            CodigoProd = producto.CodigoProd,
                            Tipo = "ENTRADA",
                            Concepto = $"Compra #{compra.NumeroFactura} - {unidadProducto.NombreUnidad}",
                            Cantidad = cantidadRealEntrada,
                            CostoUnitarioUSD = costoUnitarioRealUSD,
                            Fecha = DateHelper.GetVenezuelaTime(),
                            NumeroLote = lote?.NumeroLote,
                            Compra = compra
                        };
                        _context.InventarioMovimientos.Add(movimiento);
                        if (lote != null)
                            lotesNuevos.Add((lote, movimiento));
                    }
                }

                // 6. Persistencia inicial para obtener compra.Id
                if (compra.IvaMonedaExt <= 0m && compra.IvaMonedaBase <= 0m)
                    compra.PorcentajeRetencionIva = 0m;
                else if (compra.PorcentajeRetencionIva > 0m && compra.PorcentajeRetencionIva is not (75m or 100m))
                    throw new InvalidOperationException("El porcentaje de retención de IVA debe ser 0, 75 o 100.");

                await _context.SaveChangesAsync();

                if (lotesNuevos.Count > 0)
                {
                    foreach (var (lote, mov) in lotesNuevos)
                    {
                        lote.CompraId = compra.Id;
                        mov.ProductoLoteId = lote.Id;
                    }
                    await _context.SaveChangesAsync();
                }

                // 6b. Emisión en causación de Retención de IVA (Contribuyente Especial)
                RetencionIvaEmitida? retIvaEmitida = null;
                if (compra.PorcentajeRetencionIva is 75m or 100m && (compra.IvaMonedaExt > 0m || compra.IvaMonedaBase > 0m))
                {
                    var retService = _retencionIva ?? (_motor != null ? new RetencionIvaService(_context, _motor) : null);
                    if (retService != null)
                    {
                        retIvaEmitida = await retService.EmitirSobreDocumentoAsync(
                            compra.EmpresaId,
                            (int)compra.PorcentajeRetencionIva,
                            compraId: compra.Id,
                            contabilizarCausacion: false,
                            usuarioId: usuarioId,
                            actualizarCxpSiPendiente: false);
                        compra.RetencionIvaId = retIvaEmitida.Id;
                        compra.RetencionIvaNumero = retIvaEmitida.NumeroComprobante;
                    }
                }

                // 6c. Emisión en causación (abono en cuenta / contado) de Retención de ISLR
                RetencionIslrEmitida? retIslrEmitida = null;
                if (compra.ConceptoIslrId.HasValue && compra.ConceptoIslrId.Value > 0 && compra.CodigoProv.HasValue)
                {
                    var momentoDefecto = await _context.Empresa
                        .AsNoTracking()
                        .Where(e => e.Id == compra.EmpresaId)
                        .Select(e => e.MomentoRetencionIslrDefecto)
                        .FirstOrDefaultAsync() ?? "ABONO_EN_CUENTA";

                    if (!compra.EsCredito || string.Equals(momentoDefecto, "ABONO_EN_CUENTA", StringComparison.OrdinalIgnoreCase))
                    {
                        var retIslrSvc = _retencionIslr ?? (_motor != null
                            ? new RetencionIslrService(_context, _motor, new ConfigService(_context))
                            : null);
                        if (retIslrSvc != null)
                        {
                            var resIslr = await retIslrSvc.EmitirConResultadoAsync(
                                empresaId: compra.EmpresaId,
                                baseImponible: compra.BaseIslrBs ?? 0m,
                                porcentaje: 0m,
                                tasaDeCambio: tasa,
                                compraId: compra.Id,
                                conceptoOperacionalId: compra.ConceptoIslrId.Value,
                                fechaOperacion: compra.FechaCompra,
                                generarAsientoContable: false,
                                usuarioId: usuarioId);
                            if (resIslr.Emitida && resIslr.Retencion != null)
                            {
                                retIslrEmitida = resIslr.Retencion;
                                compra.RetencionIslrId = retIslrEmitida.Id;
                                compra.RetencionIslrNumero = retIslrEmitida.NumeroComprobante;
                            }
                        }
                    }
                }

                var retIvaBs = retIvaEmitida?.MontoRetenidoBs ?? 0m;
                var retIvaUsd = retIvaEmitida != null
                    ? (tasa > 0m ? Math.Round(retIvaBs / tasa, 2, MidpointRounding.AwayFromZero) : retIvaEmitida.MontoRetenido)
                    : 0m;
                var retIslrBs = retIslrEmitida?.MontoRetenidoBs ?? 0m;
                var retIslrUsd = retIslrEmitida != null
                    ? (tasa > 0m ? Math.Round(retIslrBs / tasa, 2, MidpointRounding.AwayFromZero) : retIslrEmitida.MontoRetenidoUsd)
                    : 0m;
                var totalBsCompra = compra.TotalMonedaExt > 0m
                    ? compra.TotalMonedaExt
                    : Math.Round(compra.TotalMonedaBase * tasa, 2, MidpointRounding.AwayFromZero);
                var netoPagarBs = Math.Max(0m, Math.Round(totalBsCompra - retIvaBs - retIslrBs, 2, MidpointRounding.AwayFromZero));
                var netoPagarUsd = Math.Max(0m, Math.Round(compra.TotalMonedaBase - retIvaUsd - retIslrUsd, 2, MidpointRounding.AwayFromZero));

                // 7. Cuenta por Pagar automática si es compra a crédito (por el NETO REAL)
                if (compra.EsCredito)
                {
                    var cxp = new CuentaPorPagar
                    {
                        CompraId = compra.Id,
                        EmpresaId = compra.EmpresaId,
                        MontoBrutoFacturaUSD = compra.TotalMonedaBase,
                        MontoRetencionIvaUSD = retIvaUsd,
                        MontoRetencionIslrUSD = retIslrUsd,
                        MontoTotalUSD = netoPagarUsd,
                        SaldoPendienteUSD = netoPagarUsd,
                        FechaRegistro = DateHelper.GetVenezuelaTime(),
                        FechaVencimiento = compra.FechaVencimiento ?? compra.FechaCompra.AddDays(15),
                        Estado = netoPagarUsd <= 0.005m ? "Pagada" : "Pendiente"
                    };
                    _context.CuentasPorPagar.Add(cxp);
                    await _context.SaveChangesAsync();
                }

                // 8. Contabilización automática (incluye IVA Retenido en el mismo asiento) y banco por NETO (si contado)
                if (contabilizarAutomaticamente && _motor != null && totalBsCompra > 0m)
                {
                    bool bancoEnUsd = false;
                    // Si viene CuentaBancariaId sin CuentaCajaBancoId, resolver su CuentaContableId
                    if (!compra.EsCredito && compra.CuentaBancariaId.HasValue)
                    {
                        var ctaBancoInfo = await _context.CuentasBancarias
                            .AsNoTracking()
                            .Where(b => b.Id == compra.CuentaBancariaId.Value && b.EmpresaId == compra.EmpresaId)
                            .Select(b => new { b.CuentaContableId, b.Moneda })
                            .FirstOrDefaultAsync();
                        if (ctaBancoInfo != null)
                        {
                            if (!compra.CuentaCajaBancoId.HasValue)
                                compra.CuentaCajaBancoId = ctaBancoInfo.CuentaContableId;
                            bancoEnUsd = string.Equals(ctaBancoInfo.Moneda, "USD", StringComparison.OrdinalIgnoreCase);
                        }
                    }

                    var resAsiento = await _motor.GenerarAsientoCompraAsync(compra, usuarioId);
                    if (!resAsiento.Generada)
                    {
                        throw new InvalidOperationException(
                            $"La compra no se registró porque no se pudo contabilizar: {resAsiento.Advertencia ?? resAsiento.Mensaje}");
                    }

                    if (!compra.EsCredito && _bancos != null && netoPagarBs > 0.005m)
                    {
                        await _bancos.RegistrarMovimientoAutomaticoAsync(
                            compra.EmpresaId,
                            compra.CuentaBancariaId,
                            compra.CuentaCajaBancoId,
                            resAsiento.AsientoId,
                            compra.FechaCompra,
                            "EGRESO",
                            "PAGO_PROVEEDOR",
                            compra.ReferenciaPago ?? compra.NumeroFactura,
                            $"Compra contado #{compra.NumeroFactura}",
                            "COMPRA",
                            compra.Id,
                            netoPagarBs,
                            tasa,
                            bancoEnUsd ? netoPagarUsd : null,
                            saveChanges: true);
                    }
                }

                await transaction.CommitAsync();

                return compra;
            }
            catch (InvalidOperationException)
            {
                await transaction.RollbackAsync();
                throw;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                var inner = ex.InnerException != null ? $" -> {ex.InnerException.Message}" : "";
                throw new Exception($"Error al registrar compra: {ex.Message}{inner}");
            }
        }

        public async Task AnularCompraAsync(int id, int usuarioId = 1, string? motivo = null)
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var compra = await _context.Compras
                    .Include(c => c.Detalles)
                    .FirstOrDefaultAsync(c => c.Id == id);

                if (compra == null) throw new Exception("La compra no existe.");
                if (compra.IsAnulada) throw new Exception("Esta compra ya fue anulada.");

                await _context.ValidarPeriodoAbiertoParaDocumentoAsync(compra.EmpresaId, compra.FechaCompra, "anular la compra");

                var cxp = await _context.CuentasPorPagar
                    .FirstOrDefaultAsync(c => c.CompraId == id && c.EmpresaId == compra.EmpresaId);
                if (cxp != null && await _context.AbonosCXP.AnyAsync(a => a.CuentaPorPagarId == cxp.Id && a.EmpresaId == compra.EmpresaId))
                {
                    throw new InvalidOperationException("No se puede anular esta compra porque ya posee abonos/pagos aplicados en Cuentas por Pagar.");
                }

                var movBancos = await _context.MovimientosBancarios
                    .Where(m => m.EmpresaId == compra.EmpresaId
                        && m.EstadoConciliacion != "ANULADO"
                        && ((m.OrigenModulo == "COMPRA" && m.OrigenId == id)
                            || (cxp != null && m.OrigenModulo == "CXP" && m.OrigenId == cxp.Id)))
                    .ToListAsync();
                if (movBancos.Any(m => m.EstadoConciliacion == "CONCILIADO"))
                    throw new InvalidOperationException("No se puede anular esta compra porque tiene movimientos bancarios ya conciliados.");
                foreach (var mov in movBancos)
                    mov.EstadoConciliacion = "ANULADO";

                // Las compras de origen FISCAL nunca tocaron stock ni kardex:
                // su anulación tampoco revierte inventario (sólo cambia estado).
                if (compra.Origen != "Fiscal")
                {
                foreach (var detalle in compra.Detalles)
                {
                    var producto = await _context.Productos
                        .FirstOrDefaultAsync(p => p.CodigoProd == detalle.CodigoProd && p.EmpresaId == compra.EmpresaId);

                    if (producto != null && producto.ControlaInventario && !producto.EsServicio)
                    {
                        var unidadProducto = await _context.ProductosUnidad
                            .FirstOrDefaultAsync(u => u.IdProductoUnidad == detalle.IdProductoUnidad && u.CodigoProd == producto.CodigoProd);

                        decimal factor = unidadProducto?.CantidadEquivalente ?? 1;
                        decimal cantidadRealARestar = detalle.Cantidad * factor;

                        if (producto.StockActual < cantidadRealARestar)
                        {
                            throw new Exception($"Imposible anular: El producto {producto.Descripcion} " +
                                $"tiene stock insuficiente ({producto.StockActual}) para revertir la entrada de {cantidadRealARestar} unidades.");
                        }

                        // 1. DESCUENTO DE INVENTARIO
                        producto.StockActual -= cantidadRealARestar;

                        // 2. KARDEX (SALIDA POR ANULACIÓN)
                        var movimiento = new InventarioMovimiento
                        {
                            EmpresaId = compra.EmpresaId,
                            CodigoProd = detalle.CodigoProd ?? "0",
                            Tipo = "SALIDA",
                            Concepto = $"Anulación Compra #{compra.Id} - Fact {compra.NumeroFactura}",
                            Cantidad = cantidadRealARestar,
                            CostoUnitarioUSD = producto.CostoUnitarioBase,
                            Fecha = DateHelper.GetVenezuelaTime()
                        };
                        _context.InventarioMovimientos.Add(movimiento);
                    }
                }
                } // fin Origen != "Fiscal" (sin reversión de inventario)

                // Desactivar lotes creados por esta compra
                var lotesCompra = await _context.ProductoLotes
                    .Where(l => l.CompraId == id && l.EmpresaId == compra.EmpresaId)
                    .ToListAsync();
                foreach (var lote in lotesCompra)
                {
                    lote.StockDisponible = 0m;
                    lote.Activo = false;
                }

                // 3. ANULAR CUENTA POR PAGAR + RETENCIONES COORDINADAS + REVERSO ASIENTO
                if (cxp != null)
                {
                    cxp.Estado = "Anulada";
                    cxp.SaldoPendienteUSD = 0;
                }

                var retIvaActiva = await _context.RetencionesIvaEmitidas
                    .FirstOrDefaultAsync(r => r.CompraId == compra.Id && r.EmpresaId == compra.EmpresaId && r.Estado == "Emitida");
                if (retIvaActiva != null && _motor != null)
                {
                    var retIvaSvc = _retencionIva ?? new RetencionIvaService(_context, _motor);
                    bool asientoIndependiente = retIvaActiva.AsientoContableId.HasValue
                        && retIvaActiva.AsientoContableId != compra.AsientoContableId;
                    await retIvaSvc.AnularPorDocumentoAsync(
                        compra.EmpresaId,
                        compraId: compra.Id,
                        gastoId: null,
                        motivo: motivo ?? $"Anulación compra #{compra.NumeroFactura}",
                        usuarioId: usuarioId,
                        generarReversoSiContabilizada: asientoIndependiente);
                }

                var retIslrActiva = await _context.RetencionesIslrEmitidas
                    .FirstOrDefaultAsync(r => r.CompraId == compra.Id && r.EmpresaId == compra.EmpresaId && r.Estado == "Emitida");
                if (retIslrActiva != null)
                {
                    if (string.Equals(retIslrActiva.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(
                            $"El período {retIslrActiva.PeriodoEnterado} ya fue declarado y enterado al SENIAT; no se permiten anulaciones ni ajustes retroactivos de ISLR sin reabrir para Declaración Sustitutiva.");

                    if (_motor != null)
                    {
                        var retIslrSvc = _retencionIslr ?? new RetencionIslrService(_context, _motor, new ConfigService(_context));
                        await retIslrSvc.AnularAsync(retIslrActiva, motivo ?? $"Anulación compra #{compra.NumeroFactura}", usuarioId);
                    }
                    else
                    {
                        retIslrActiva.Estado = "Anulada";
                        retIslrActiva.FechaAnulacion = DateTime.Now;
                        retIslrActiva.MotivoAnulacion = motivo ?? $"Anulación compra #{compra.NumeroFactura}";
                    }
                }

                if (compra.AsientoContableId.HasValue && _motor != null)
                {
                    await _motor.GenerarAsientoReversoEstrictoAsync(
                        compra.EmpresaId,
                        compra.AsientoContableId.Value,
                        compra.FechaCompra,
                        $"ANULACIÓN COMPRA #{compra.NumeroFactura ?? compra.Id.ToString()}",
                        usuarioId);
                }

                compra.IsAnulada = true;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (InvalidOperationException)
            {
                await transaction.RollbackAsync();
                throw;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                throw new Exception(ex.Message);
            }
        }

        /// <summary>
        /// Alta de compra desde el módulo FISCAL: documento declarativo con
        /// Origen='Fiscal' SIN aumento de stock, SIN actualización de costos y
        /// SIN kardex (no afecta el módulo de compras ni la gestión de
        /// inventario). Totales recalculados en servidor desde las líneas.
        /// </summary>
        public async Task<Compra> CrearCompraFiscalAsync(Compra compra)
        {
            if (compra.Detalles == null || !compra.Detalles.Any())
                throw new Exception("La compra fiscal no tiene líneas detalladas.");
            if (compra.CodigoProv == null)
                throw new Exception("Indique el proveedor de la compra fiscal.");

            // DATOS FISCALES DEL LIBRO DE COMPRAS (SENIAT): N° de factura
            // obligatorio siempre; N° de control obligatorio para el tipo 01
            // (Registro) — los complementos (02) y anulaciones (03) pueden
            // prescindir de él porque refieren a un documento afectado.
            if (string.IsNullOrWhiteSpace(compra.NumeroFactura))
                throw new Exception("El N° de factura de la compra fiscal es obligatorio (dato del Libro de Compras).");
            compra.NumeroFactura = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(compra.NumeroFactura);

            compra.TipoTransaccion = string.IsNullOrWhiteSpace(compra.TipoTransaccion)
                ? "01"
                : compra.TipoTransaccion.Trim();
            if (compra.TipoTransaccion is not ("01" or "02" or "03"))
                throw new Exception("El tipo de transacción SENIAT de la compra fiscal debe ser 01, 02 o 03.");

            if (compra.TipoTransaccion == "01" && string.IsNullOrWhiteSpace(compra.NumeroControl))
                throw new Exception(
                    "El N° de control de la factura es obligatorio (tipo 01 Registro; dato del Libro de Compras). " +
                    "Si el documento no tiene control, escriba «S/N».");
            compra.NumeroControl = ValidadorDuplicadoFiscalCompraService.NormalizarDocumentoNullable(compra.NumeroControl);

            await _validadorDuplicado.ValidarYArrojarSiDuplicadoAsync(
                compra.EmpresaId,
                compra.CodigoProv,
                compra.NumeroFactura,
                compra.NumeroControl,
                compra.TipoTransaccion,
                compra.ConfirmarDuplicadoMaquinaDistinta);

            compra.AdvertenciaIslr = await ValidarYAdvertirNotaSobreIslrAsync(
                _context, compra.EmpresaId, compra.CodigoProv, compra.NumeroFactura, compra.TipoTransaccion);

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                compra.Origen = "Fiscal";
                if (compra.FechaCompra == default) compra.FechaCompra = DateHelper.GetVenezuelaTime();
                compra.IsAnulada = false;

                // DESACOPLE EMISIÓN / IMPUTACIÓN (Art. 33/35 LIVA, Art. 75 PA 0071):
                // la FECHA DE EMISIÓN (FechaCompra) puede ser de un periodo anterior al
                // PERIODO DE IMPUTACIÓN elegido (PeriodoFiscalId ← formCompra.periodoId).
                // El asiento y el Libro de Compras se anclan al periodo de imputación.
                var periodoImputacion = await _context.ResolverPeriodoImputacionAsync(
                    compra.EmpresaId, compra.PeriodoFiscalId, compra.FechaCompra, "la compra fiscal");

                // La emisión no puede ser posterior al cierre del periodo de imputación.
                if (compra.FechaCompra.Date > periodoImputacion.FechaFin.Date)
                    throw new InvalidOperationException(
                        $"La fecha de emisión {compra.FechaCompra:dd/MM/yyyy} es posterior al cierre del periodo de imputación «{periodoImputacion.Nombre}». " +
                        "La fecha de emisión debe ser menor o igual al cierre del periodo de imputación.");

                compra.PeriodoFiscalId = periodoImputacion.Id;
                compra.FechaRegistroFiscal = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(
                    DateHelper.GetVenezuelaTime(), periodoImputacion);

                if (string.IsNullOrWhiteSpace(compra.TipoMoneda)) compra.TipoMoneda = "USD";
                var tasa = compra.TasaDeCambio > 0 ? compra.TasaDeCambio : 1m;

                // ENTRADA EN BOLÍVARES (fiscal en Bs.): el formulario fiscal
                // captura los costos en Bs. y los envía en CostoUnitarioMonedaExt
                // con TipoMoneda VES. Los Bs. son la VERDAD FISCAL exacta (se
                // congelan tal cual en los campos *MonedaExt); los campos
                // *MonedaBase (USD) se derivan con la tasa para el asiento
                // contable, que sigue la convención de moneda base del libro.
                var enBolivares = compra.TipoMoneda == "VES" || compra.TipoMoneda == "BS";
                if (enBolivares && tasa <= 1m)
                    throw new Exception("La compra fiscal en Bolívares requiere una tasa de cambio Bs./USD válida (mayor que 1).");

                decimal subtotal = 0m, ivaTotal = 0m;          // moneda base (USD)
                decimal subtotalBs = 0m, ivaTotalBs = 0m;      // Bolívares (Bs.)
                foreach (var detalle in compra.Detalles)
                {
                    var producto = await _context.Productos
                        .FirstOrDefaultAsync(p => p.CodigoProd == detalle.CodigoProd)
                        ?? throw new Exception($"Producto {detalle.CodigoProd} no existe.");
                    var unidad = await _context.ProductosUnidad
                        .FirstOrDefaultAsync(u => u.IdProductoUnidad == detalle.IdProductoUnidad)
                        ?? throw new Exception($"Unidad no encontrada para {detalle.CodigoProd}.");
                    if (detalle.Cantidad <= 0)
                        throw new Exception("Cantidad inválida en las líneas de la compra fiscal.");

                    if (string.IsNullOrWhiteSpace(detalle.UnidadCompra))
                        detalle.UnidadCompra = unidad.NombreUnidad;

                    if (enBolivares)
                    {
                        var costoBs = detalle.CostoUnitarioMonedaExt;
                        if (costoBs <= 0)
                            throw new Exception("Costo unitario (Bs.) inválido en las líneas de la compra fiscal.");

                        var lineaBs = Math.Round(costoBs * detalle.Cantidad, 2);
                        var ivaLineaBs = Math.Round(lineaBs * (detalle.TasaIVA / 100m), 2);

                        detalle.CostoUnitarioMonedaExt = costoBs;
                        detalle.SubtotalLineaMonedaExt = lineaBs;
                        detalle.IvaLineaMonedaExt = ivaLineaBs;
                        detalle.TotalLineaMonedaExt = lineaBs + ivaLineaBs;

                        // Derivación USD (libro contable) con redondeo a centavos.
                        var linea = Math.Round(lineaBs / tasa, 2);
                        var ivaLinea = Math.Round(ivaLineaBs / tasa, 2);
                        detalle.CostoUnitarioMonedaBase = Math.Round(costoBs / tasa, 4);
                        detalle.SubtotalLineaMonedaBase = linea;
                        detalle.TotalLineaMonedaBase = linea + ivaLinea;

                        subtotalBs += lineaBs;
                        ivaTotalBs += ivaLineaBs;
                        subtotal += linea;
                        ivaTotal += ivaLinea;
                    }
                    else
                    {
                        var linea = Math.Round(detalle.CostoUnitarioMonedaBase * detalle.Cantidad, 2);
                        var ivaLinea = Math.Round(linea * (detalle.TasaIVA / 100m), 2);
                        detalle.SubtotalLineaMonedaBase = linea;
                        detalle.TotalLineaMonedaBase = linea + ivaLinea;
                        detalle.CostoUnitarioMonedaExt = detalle.CostoUnitarioMonedaBase * tasa;
                        detalle.SubtotalLineaMonedaExt = linea * tasa;
                        detalle.IvaLineaMonedaExt = ivaLinea * tasa;
                        detalle.TotalLineaMonedaExt = (linea + ivaLinea) * tasa;

                        subtotal += linea;
                        ivaTotal += ivaLinea;
                    }
                }

                compra.SubtotalMonedaBase = subtotal;
                compra.IvaMonedaBase = ivaTotal;
                compra.TotalMonedaBase = subtotal + ivaTotal;
                if (enBolivares)
                {
                    // Verdad fiscal: Bs. exactos los que digitó el usuario.
                    compra.SubtotalMonedaExt = subtotalBs;
                    compra.IvaMonedaExt = ivaTotalBs;
                    compra.TotalMonedaExt = subtotalBs + ivaTotalBs;
                }
                else
                {
                    compra.SubtotalMonedaExt = subtotal * tasa;
                    compra.IvaMonedaExt = ivaTotal * tasa;
                    compra.TotalMonedaExt = (subtotal + ivaTotal) * tasa;
                }
                compra.TasaDeCambio = tasa;

                if (compra.IvaMonedaExt <= 0m && compra.IvaMonedaBase <= 0m)
                    compra.PorcentajeRetencionIva = 0m;
                else if (compra.PorcentajeRetencionIva > 0m && compra.PorcentajeRetencionIva is not (75m or 100m))
                    throw new InvalidOperationException("El porcentaje de retención de IVA debe ser 0, 75 o 100.");

                _context.Compras.Add(compra);
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException ex) when (ValidadorDuplicadoFiscalCompraService.EsViolacionIndiceUnicoPostgres(ex))
                {
                    throw new DuplicadoFiscalException(
                        $"⛔ Factura duplicada: Ya existe una compra activa para este proveedor con la factura N° {compra.NumeroFactura} (Control: {compra.NumeroControl ?? "S/N"}).");
                }

                RetencionIvaEmitida? retIvaFiscal = null;
                if (compra.PorcentajeRetencionIva is 75m or 100m && (compra.IvaMonedaExt > 0m || compra.IvaMonedaBase > 0m))
                {
                    var retService = _retencionIva ?? (_motor != null ? new RetencionIvaService(_context, _motor) : null);
                    if (retService != null)
                    {
                        retIvaFiscal = await retService.EmitirSobreDocumentoAsync(
                            compra.EmpresaId,
                            (int)compra.PorcentajeRetencionIva,
                            compraId: compra.Id,
                            contabilizarCausacion: false);
                        compra.RetencionIvaId = retIvaFiscal.Id;
                        compra.RetencionIvaNumero = retIvaFiscal.NumeroComprobante;
                    }
                }

                if (compra.EsCredito)
                {
                    var retIvaBsFiscal = retIvaFiscal?.MontoRetenidoBs ?? 0m;
                    var retIvaUsdFiscal = retIvaFiscal != null
                        ? (tasa > 0m ? Math.Round(retIvaBsFiscal / tasa, 2, MidpointRounding.AwayFromZero) : retIvaFiscal.MontoRetenido)
                        : 0m;
                    var netoUsdFiscal = Math.Max(0m, Math.Round(compra.TotalMonedaBase - retIvaUsdFiscal, 2, MidpointRounding.AwayFromZero));
                    _context.CuentasPorPagar.Add(new CuentaPorPagar
                    {
                        CompraId = compra.Id,
                        EmpresaId = compra.EmpresaId,
                        MontoBrutoFacturaUSD = compra.TotalMonedaBase,
                        MontoRetencionIvaUSD = retIvaUsdFiscal,
                        MontoRetencionIslrUSD = 0m,
                        MontoTotalUSD = netoUsdFiscal,
                        SaldoPendienteUSD = netoUsdFiscal,
                        FechaRegistro = DateHelper.GetVenezuelaTime(),
                        FechaVencimiento = compra.FechaVencimiento ?? compra.FechaCompra.AddDays(15),
                        Estado = netoUsdFiscal <= 0.005m ? "Pagada" : "Pendiente"
                    });
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();
                return compra;
            }
            catch (InvalidOperationException)
            {
                // Reglas de negocio tipadas (p. ej. «fecha ∈ periodo ABIERTO»):
                // se propagan sin envolver para que el controller responda 400
                // con el mensaje claro.
                await transaction.RollbackAsync();
                throw;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                throw new Exception($"Error al registrar la compra fiscal: {ex.Message}", ex);
            }
        }

        public static async Task<string?> ValidarYAdvertirNotaSobreIslrAsync(
            TytedContext context,
            int empresaId,
            int? codigoProv,
            string? numeroFactura,
            string? tipoTransaccion)
        {
            if (tipoTransaccion is not ("02" or "03") || !codigoProv.HasValue || string.IsNullOrWhiteSpace(numeroFactura))
                return null;

            var numFac = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(numeroFactura);
            var retActiva = await context.RetencionesIslrEmitidas
                .AsNoTracking()
                .Include(r => r.Compra)
                .Include(r => r.Gasto)
                .Where(r => r.EmpresaId == empresaId
                    && r.Estado == "Emitida"
                    && ((r.Compra != null && !r.Compra.IsAnulada && r.Compra.CodigoProv == codigoProv.Value && r.Compra.NumeroFactura == numFac)
                        || (r.Gasto != null && !r.Gasto.IsAnulada && r.Gasto.CodigoProv == codigoProv.Value && r.Gasto.NumeroFactura == numFac)))
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync();

            if (retActiva == null) return null;

            if (string.Equals(retActiva.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"El período {retActiva.PeriodoEnterado} ya fue declarado y enterado al SENIAT; no se permiten anulaciones ni ajustes retroactivos de ISLR sin reabrir para Declaración Sustitutiva.");
            }

            return $"⚠️ Atención ISLR: el documento #{numFac} posee la retención ISLR pendiente #{retActiva.NumeroComprobante} (Bs. {retActiva.MontoRetenidoBs:0.00}). Si corresponde ajustar la retención, anúlela y re-emítala sobre la nueva base neta antes del cierre del mes.";
        }
    }
}
