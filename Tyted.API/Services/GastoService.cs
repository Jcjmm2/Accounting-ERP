using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;

namespace Tyted.API.Services;

/// <summary>
/// Servicio de GASTOS del módulo fiscal: documentos declarativos con
/// Origen='Fiscal' que NO tocan inventario ni el módulo de compras. Validan
/// empresa, concepto, monto y que la fecha caiga dentro de un periodo
/// contable ABIERTO (integridad contable para su posterior contabilización).
/// </summary>
public class GastoService
{
    private readonly TytedContext _context;
    private readonly ValidadorDuplicadoFiscalCompraService _validadorDuplicado;
    private readonly MotorAsientosAutomaticos? _motor;
    private readonly RetencionIvaService? _retencionIva;
    private readonly RetencionIslrService? _retencionIslr;

    public GastoService(
        TytedContext context,
        ValidadorDuplicadoFiscalCompraService? validadorDuplicado = null,
        MotorAsientosAutomaticos? motor = null,
        RetencionIvaService? retencionIva = null,
        RetencionIslrService? retencionIslr = null)
    {
        _context = context;
        _validadorDuplicado = validadorDuplicado ?? new ValidadorDuplicadoFiscalCompraService(context);
        _motor = motor;
        _retencionIva = retencionIva;
        _retencionIslr = retencionIslr;
    }

    /// <summary>Listado filtrado por empresa y rango del periodo contable activo.</summary>
    public async Task<List<Gasto>> GetListAsync(int? empresaId = null, DateTime? fechaInicio = null, DateTime? fechaFin = null)
    {
        var query = _context.Gastos
            .AsNoTracking()
            .Include(g => g.Proveedor)
            .Include(g => g.Detalles)
            .AsQueryable();

        if (empresaId.HasValue)
            query = query.Where(g => g.EmpresaId == empresaId.Value);

        if (fechaInicio.HasValue)
            query = query.Where(g => (g.FechaRegistroFiscal ?? g.Fecha) >= fechaInicio.Value);

        // fechaFin inclusiva por día (mismo criterio que los libros de IVA; filtra
        // por FechaRegistroFiscal — imputación — con fallback a Fecha legado).
        if (fechaFin.HasValue)
            query = query.Where(g => (g.FechaRegistroFiscal ?? g.Fecha) < fechaFin.Value.Date.AddDays(1));

        return await query.OrderByDescending(g => g.Fecha).ThenByDescending(g => g.Id).ToListAsync();
    }

    public Task<Gasto> CrearGastoAsync(Gasto gasto, string? usuario = null)
    {
        var dto = new CrearGastoFiscalDto
        {
            EmpresaId = gasto.EmpresaId,
            PeriodoFiscalId = gasto.PeriodoFiscalId,
            Fecha = gasto.Fecha,
            Concepto = gasto.Concepto,
            Categoria = gasto.Categoria,
            ConceptoOperacionalId = gasto.ConceptoOperacionalId,
            CodigoProv = gasto.CodigoProv,
            NumeroFactura = gasto.NumeroFactura,
            NumeroControl = gasto.NumeroControl,
            TipoTransaccion = gasto.TipoTransaccion,
            Monto = gasto.Monto,
            MontoMonedaExt = gasto.MontoMonedaExt,
            IvaMonedaExt = gasto.IvaMonedaExt,
            TasaDeCambio = gasto.TasaDeCambio,
            Exento = gasto.Exento,
            Base8 = gasto.Base8,
            Iva8 = gasto.Iva8,
            Base16 = gasto.Base16,
            Iva16 = gasto.Iva16,
            Base31 = gasto.Base31,
            Iva31 = gasto.Iva31,
            CuentaBancariaId = gasto.CuentaBancariaId,
            ReferenciaPago = gasto.ReferenciaPago,
            ConceptoIslrId = gasto.ConceptoIslrId,
            BaseIslrBs = gasto.BaseIslrBs,
            Detalles = gasto.Detalles.Select(d => new CrearGastoFiscalDetalleDto
            {
                ConceptoOperacionalId = d.ConceptoOperacionalId,
                Descripcion = d.Descripcion,
                MontoBase = d.MontoBase,
                TasaIVA = d.TasaIVA,
                MontoIva = d.MontoIva,
                TotalLinea = d.TotalLinea
            }).ToList()
        };
        return CrearGastoAsync(dto, usuario);
    }

    /// <summary>Alta de un gasto fiscal (sin inventario ni POS).</summary>
    public async Task<Gasto> CrearGastoAsync(CrearGastoFiscalDto dto, string? usuario = null)
    {
        if (dto is null)
            throw new InvalidOperationException("El cuerpo de la petición no es un gasto válido.");

        var tasa = dto.TasaDeCambio > 0 ? dto.TasaDeCambio : 1m;
        var gasto = new Gasto
        {
            EmpresaId = dto.EmpresaId,
            PeriodoFiscalId = dto.PeriodoFiscalId,
            Fecha = dto.Fecha,
            Concepto = dto.Concepto?.Trim() ?? string.Empty,
            Categoria = dto.Categoria,
            ConceptoOperacionalId = dto.ConceptoOperacionalId,
            CodigoProv = dto.CodigoProv,
            NumeroFactura = dto.NumeroFactura,
            NumeroControl = dto.NumeroControl,
            TipoTransaccion = dto.TipoTransaccion ?? string.Empty,
            TasaDeCambio = tasa,
            PorcentajeRetencionIva = dto.PorcentajeRetencionIva,
            EsCredito = dto.EsCredito,
            FechaVencimiento = dto.EsCredito ? (dto.FechaVencimiento ?? dto.Fecha.AddDays(15)) : null,
            CuentaCajaBancoId = !dto.EsCredito ? dto.CuentaCajaBancoId : null,
            CuentaBancariaId = !dto.EsCredito ? dto.CuentaBancariaId : null,
            ReferenciaPago = !dto.EsCredito && !string.IsNullOrWhiteSpace(dto.ReferenciaPago) ? dto.ReferenciaPago.Trim() : null
        };

        if (string.IsNullOrWhiteSpace(gasto.Concepto))
            throw new InvalidOperationException("El concepto del gasto es obligatorio.");
        if (gasto.EmpresaId <= 0)
            throw new InvalidOperationException("Indique la empresa a la que pertenece el gasto.");

        // DATOS FISCALES DEL LIBRO DE COMPRAS: el N° de factura/boleta y el
        // N° de control del documento soporte son OBLIGATORIOS. Si el documento
        // no tiene control (p. ej. boleta de pago), el usuario debe indicarlo
        // explícitamente con «S/N» para que la casilla del libro quede completa.
        if (string.IsNullOrWhiteSpace(gasto.NumeroFactura))
            throw new InvalidOperationException(
                "El N° de factura/documento del gasto es obligatorio (dato del Libro de Compras).");
        var control = gasto.NumeroControl?.Trim();
        if (string.IsNullOrWhiteSpace(control))
            throw new InvalidOperationException(
                "El N° de control del gasto es obligatorio (dato del Libro de Compras). Si el documento no tiene control, escriba «S/N».");
        gasto.NumeroFactura = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(gasto.NumeroFactura);
        gasto.NumeroControl = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(control);

        // Tipo de transacción SENIAT (01 Registro / 02 Complemento / 03 Anulación).
        gasto.TipoTransaccion = string.IsNullOrWhiteSpace(gasto.TipoTransaccion)
            ? "01"
            : gasto.TipoTransaccion.Trim().ToUpperInvariant();
        if (gasto.TipoTransaccion is not ("01" or "02" or "03"))
            throw new InvalidOperationException("El tipo de transacción SENIAT del gasto debe ser 01, 02 o 03.");

        await _validadorDuplicado.ValidarYArrojarSiDuplicadoAsync(
            gasto.EmpresaId,
            gasto.CodigoProv,
            gasto.NumeroFactura,
            gasto.NumeroControl,
            gasto.TipoTransaccion,
            dto.ConfirmarDuplicadoMaquinaDistinta);

        gasto.AdvertenciaIslr = await CompraService.ValidarYAdvertirNotaSobreIslrAsync(
            _context, gasto.EmpresaId, gasto.CodigoProv, gasto.NumeroFactura, gasto.TipoTransaccion);

        // Concepto operacional (puente con el plan de cuentas): debe ser de la
        // misma empresa y de tipo GASTO. Su CuentaContable define el Debe al
        // contabilizar (fallback a la cuenta global de gastos si no hay concepto).
        if (gasto.ConceptoOperacionalId.HasValue)
        {
            var concepto = await _context.ConceptosOperacionales.FirstOrDefaultAsync(c =>
                c.Id == gasto.ConceptoOperacionalId.Value
                && c.EmpresaId == gasto.EmpresaId
                && c.TipoOperacion == "GASTO");

            if (concepto is null)
                throw new InvalidOperationException(
                    $"El concepto operacional {gasto.ConceptoOperacionalId} no existe, no es de tipo GASTO o no pertenece a la empresa {gasto.EmpresaId}.");

            // Mantiene la columna histórica Categoria en sincronía con el nombre
            // del concepto seleccionado (la tabla de gastos la sigue mostrando).
            if (string.IsNullOrWhiteSpace(gasto.Categoria))
                gasto.Categoria = concepto.NombreConcepto;
        }

        if (gasto.Fecha == default)
            gasto.Fecha = DateHelper.GetVenezuelaTime();

        var lineas = dto.Detalles ?? new List<CrearGastoFiscalDetalleDto>();
        var hayDetalle = lineas.Count > 0;
        if (hayDetalle)
        {
            foreach (var linea in lineas)
            {
                if (linea.MontoBase < 0)
                    throw new InvalidOperationException("El monto base de cada línea no puede ser negativo.");
                if (linea.TasaIVA is not (0m or 8m or 16m or 31m))
                    throw new InvalidOperationException("La alícuota IVA de cada línea debe ser 0%, 8%, 16% o 31%.");
            }

            var lineasCalculadas = lineas.Select(linea =>
            {
                var baseLinea = Math.Round(linea.MontoBase, 2, MidpointRounding.AwayFromZero);
                var ivaLinea = Math.Round(baseLinea * linea.TasaIVA / 100m, 2, MidpointRounding.AwayFromZero);
                return new GastoDetalle
                {
                    ConceptoOperacionalId = linea.ConceptoOperacionalId ?? dto.ConceptoOperacionalId,
                    Descripcion = (linea.Descripcion ?? string.Empty).Trim(),
                    MontoBase = baseLinea,
                    TasaIVA = linea.TasaIVA,
                    MontoIva = ivaLinea,
                    TotalLinea = baseLinea + ivaLinea
                };
            }).ToList();

            gasto.Detalles = lineasCalculadas;
            gasto.Exento = lineasCalculadas.Where(d => d.TasaIVA == 0).Sum(d => d.MontoBase);
            gasto.Base8 = lineasCalculadas.Where(d => d.TasaIVA == 8).Sum(d => d.MontoBase);
            gasto.Iva8 = lineasCalculadas.Where(d => d.TasaIVA == 8).Sum(d => d.MontoIva);
            gasto.Base16 = lineasCalculadas.Where(d => d.TasaIVA == 16).Sum(d => d.MontoBase);
            gasto.Iva16 = lineasCalculadas.Where(d => d.TasaIVA == 16).Sum(d => d.MontoIva);
            gasto.Base31 = lineasCalculadas.Where(d => d.TasaIVA == 31).Sum(d => d.MontoBase);
            gasto.Iva31 = lineasCalculadas.Where(d => d.TasaIVA == 31).Sum(d => d.MontoIva);
        }
        else
        {
            var baseDeclarada = dto.Exento + dto.Base8 + dto.Base16 + dto.Base31;
            var baseTotal = baseDeclarada > 0
                ? baseDeclarada
                : dto.MontoMonedaExt > 0
                    ? dto.MontoMonedaExt
                    : Math.Round(dto.Monto * tasa, 2, MidpointRounding.AwayFromZero);
            if (baseTotal < 0)
                throw new InvalidOperationException("El monto base del gasto no puede ser negativo.");

            var ivaTotal = dto.Iva > 0 ? dto.Iva : dto.IvaMonedaExt;
            if (ivaTotal < 0)
                throw new InvalidOperationException("El IVA del gasto no puede ser negativo.");

            gasto.Exento = dto.Exento;
            gasto.Base8 = dto.Base8;
            gasto.Iva8 = dto.Iva8;
            gasto.Base16 = dto.Base16;
            gasto.Iva16 = dto.Iva16;
            gasto.Base31 = dto.Base31;
            gasto.Iva31 = dto.Iva31;

            if (baseDeclarada <= 0 && baseTotal > 0)
            {
                var alicuota = dto.Alicuota;
                if (alicuota == 0 && ivaTotal > 0)
                {
                    alicuota = new[] { 8m, 16m, 31m }
                        .FirstOrDefault(t => Math.Abs(ivaTotal - Math.Round(baseTotal * t / 100m, 2, MidpointRounding.AwayFromZero)) <= 0.01m);
                    if (alicuota == 0) alicuota = 16m;
                }

                switch (alicuota)
                {
                    case 8:
                        gasto.Base8 = baseTotal;
                        gasto.Iva8 = ivaTotal;
                        break;
                    case 16:
                        gasto.Base16 = baseTotal;
                        gasto.Iva16 = ivaTotal;
                        break;
                    case 31:
                        gasto.Base31 = baseTotal;
                        gasto.Iva31 = ivaTotal;
                        break;
                    default:
                        gasto.Exento = baseTotal;
                        break;
                }
            }
        }

        var baseBsFinal = Math.Round(gasto.Exento + gasto.Base8 + gasto.Base16 + gasto.Base31, 2, MidpointRounding.AwayFromZero);
        var ivaBsFinal = Math.Round(gasto.Iva8 + gasto.Iva16 + gasto.Iva31, 2, MidpointRounding.AwayFromZero);
        if (baseBsFinal <= 0)
            throw new InvalidOperationException("El monto del gasto debe incluir al menos una línea con base mayor a cero.");

        var tieneBaseGravada = gasto.Base8 > 0 || gasto.Base16 > 0 || gasto.Base31 > 0;
        if (tieneBaseGravada)
        {
            if (!gasto.CodigoProv.HasValue)
                throw new InvalidOperationException("Los gastos gravados con IVA requieren un proveedor con RIF.");

            var proveedor = await _context.Proveedores.FirstOrDefaultAsync(p =>
                p.CodigoProv == gasto.CodigoProv.Value && p.EmpresaId == gasto.EmpresaId);
            if (proveedor is null || string.IsNullOrWhiteSpace(proveedor.RIF))
                throw new InvalidOperationException("Seleccione un proveedor de la empresa con RIF para registrar líneas gravadas.");
        }

        gasto.TasaDeCambio = tasa;
        gasto.MontoMonedaExt = baseBsFinal;
        gasto.IvaMonedaExt = ivaBsFinal;
        gasto.TotalMonedaExt = Math.Round(baseBsFinal + ivaBsFinal, 2, MidpointRounding.AwayFromZero);
        gasto.Monto = Math.Round(baseBsFinal / tasa, 2, MidpointRounding.AwayFromZero);

        // DESACOPLE EMISIÓN / IMPUTACIÓN (Art. 33/35 LIVA, Art. 75 PA 0071): la
        // FECHA DE EMISIÓN (Fecha) puede ser anterior al PERIODO DE IMPUTACIÓN
        // elegido (PeriodoFiscalId). El asiento y el Libro de Compras se anclan
        // al periodo de imputación.
        var periodoImputacion = await _context.ResolverPeriodoImputacionAsync(
            gasto.EmpresaId, gasto.PeriodoFiscalId, gasto.Fecha, "gasto");

        if (gasto.Fecha.Date > periodoImputacion.FechaFin.Date)
            throw new InvalidOperationException(
                $"La fecha de emisión {gasto.Fecha:dd/MM/yyyy} es posterior al cierre del periodo de imputación «{periodoImputacion.Nombre}».");

        gasto.PeriodoFiscalId = periodoImputacion.Id;
        gasto.FechaRegistroFiscal = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(
            DateHelper.GetVenezuelaTime(), periodoImputacion);

        gasto.Origen = "Fiscal";
        gasto.IsAnulada = false;
        gasto.AsientoContableId = null;
        gasto.Usuario = string.IsNullOrWhiteSpace(usuario) ? "FISCAL" : usuario;

        if (gasto.EsCredito && !gasto.CodigoProv.HasValue)
            throw new InvalidOperationException("Los gastos a crédito requieren seleccionar un proveedor.");

        if (ivaBsFinal <= 0m)
            gasto.PorcentajeRetencionIva = 0m;
        else if (gasto.PorcentajeRetencionIva > 0m && gasto.PorcentajeRetencionIva is not (75m or 100m))
            throw new InvalidOperationException("El porcentaje de retención de IVA debe ser 0, 75 o 100.");

        if (!gasto.EsCredito && gasto.CuentaBancariaId.HasValue && !gasto.CuentaCajaBancoId.HasValue)
        {
            gasto.CuentaCajaBancoId = await _context.CuentasBancarias
                .AsNoTracking()
                .Where(b => b.Id == gasto.CuentaBancariaId.Value && b.EmpresaId == gasto.EmpresaId && b.Activa)
                .Select(b => (int?)b.CuentaContableId)
                .FirstOrDefaultAsync();
        }

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            _context.Gastos.Add(gasto);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ValidadorDuplicadoFiscalCompraService.EsViolacionIndiceUnicoPostgres(ex))
            {
                throw new DuplicadoFiscalException(
                    $"⛔ Factura duplicada: Ya existe un gasto activo para este proveedor con la factura N° {gasto.NumeroFactura} (Control: {gasto.NumeroControl}).");
            }

            RetencionIvaEmitida? retIvaGasto = null;
            if (gasto.PorcentajeRetencionIva is 75m or 100m && ivaBsFinal > 0m)
            {
                var retService = _retencionIva ?? (_motor != null ? new RetencionIvaService(_context, _motor) : null);
                if (retService != null)
                {
                    retIvaGasto = await retService.EmitirSobreDocumentoAsync(
                        gasto.EmpresaId,
                        (int)gasto.PorcentajeRetencionIva,
                        gastoId: gasto.Id,
                        contabilizarCausacion: false);
                    gasto.RetencionIvaId = retIvaGasto.Id;
                    gasto.RetencionIvaNumero = retIvaGasto.NumeroComprobante;
                }
            }

            RetencionIslrEmitida? retIslrGasto = null;
            if (dto.ConceptoIslrId.HasValue && dto.ConceptoIslrId.Value > 0 && gasto.CodigoProv.HasValue)
            {
                var momentoDefecto = await _context.Empresa
                    .AsNoTracking()
                    .Where(e => e.Id == gasto.EmpresaId)
                    .Select(e => e.MomentoRetencionIslrDefecto)
                    .FirstOrDefaultAsync() ?? "ABONO_EN_CUENTA";

                if (!gasto.EsCredito || string.Equals(momentoDefecto, "ABONO_EN_CUENTA", StringComparison.OrdinalIgnoreCase))
                {
                    var retIslrSvc = _retencionIslr ?? (_motor != null
                        ? new RetencionIslrService(_context, _motor, new ConfigService(_context))
                        : null);
                    if (retIslrSvc != null)
                    {
                        var baseIslr = dto.BaseIslrBs.HasValue && dto.BaseIslrBs.Value > 0m
                            ? dto.BaseIslrBs.Value
                            : gasto.MontoMonedaExt;
                        var resIslr = await retIslrSvc.EmitirConResultadoAsync(
                            empresaId: gasto.EmpresaId,
                            baseImponible: baseIslr,
                            porcentaje: 0m,
                            tasaDeCambio: tasa,
                            gastoId: gasto.Id,
                            conceptoOperacionalId: dto.ConceptoIslrId.Value,
                            fechaOperacion: gasto.Fecha,
                            generarAsientoContable: false);
                        if (resIslr.Emitida && resIslr.Retencion != null)
                        {
                            retIslrGasto = resIslr.Retencion;
                            gasto.RetencionIslrId = retIslrGasto.Id;
                            gasto.RetencionIslrNumero = retIslrGasto.NumeroComprobante;
                        }
                    }
                }
            }

            if (gasto.EsCredito)
            {
                var totalUsd = tasa > 0m
                    ? Math.Round(gasto.TotalMonedaExt / tasa, 2, MidpointRounding.AwayFromZero)
                    : gasto.Monto;
                var retIvaBs = retIvaGasto?.MontoRetenidoBs ?? 0m;
                var retIvaUsd = tasa > 0m ? Math.Round(retIvaBs / tasa, 2, MidpointRounding.AwayFromZero) : 0m;
                var retIslrBs = retIslrGasto?.MontoRetenidoBs ?? 0m;
                var retIslrUsd = tasa > 0m ? Math.Round(retIslrBs / tasa, 2, MidpointRounding.AwayFromZero) : 0m;
                var netoUsd = Math.Max(0m, Math.Round(totalUsd - retIvaUsd - retIslrUsd, 2, MidpointRounding.AwayFromZero));

                _context.CuentasPorPagar.Add(new CuentaPorPagar
                {
                    GastoId = gasto.Id,
                    EmpresaId = gasto.EmpresaId,
                    MontoBrutoFacturaUSD = totalUsd,
                    MontoRetencionIvaUSD = retIvaUsd,
                    MontoRetencionIslrUSD = retIslrUsd,
                    MontoTotalUSD = netoUsd,
                    SaldoPendienteUSD = netoUsd,
                    FechaRegistro = DateHelper.GetVenezuelaTime(),
                    FechaVencimiento = gasto.FechaVencimiento ?? gasto.Fecha.AddDays(15),
                    Estado = netoUsd <= 0.005m ? "Pagada" : "Pendiente"
                });
                await _context.SaveChangesAsync();
            }

            await transaction.CommitAsync();
            return gasto;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task AnularGastoAsync(int id, int usuarioId = 1, string? motivo = null)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var gasto = await _context.Gastos.FirstOrDefaultAsync(g => g.Id == id)
                ?? throw new InvalidOperationException("El gasto no existe.");
            if (gasto.IsAnulada)
                throw new InvalidOperationException("Este gasto ya fue anulado.");

            await _context.ValidarPeriodoAbiertoParaDocumentoAsync(gasto.EmpresaId, gasto.Fecha, "anular el gasto");

            var cxp = await _context.CuentasPorPagar
                .FirstOrDefaultAsync(c => c.GastoId == id && c.EmpresaId == gasto.EmpresaId);
            if (cxp != null && await _context.AbonosCXP.AnyAsync(a => a.CuentaPorPagarId == cxp.Id && a.EmpresaId == gasto.EmpresaId))
                throw new InvalidOperationException("No se puede anular este gasto porque ya posee pagos aplicados en Cuentas por Pagar.");

            var movBancos = await _context.MovimientosBancarios
                .Where(m => m.EmpresaId == gasto.EmpresaId
                    && m.EstadoConciliacion != "ANULADO"
                    && ((m.OrigenModulo == "GASTO" && m.OrigenId == id)
                        || (cxp != null && m.OrigenModulo == "CXP" && m.OrigenId == cxp.Id)))
                .ToListAsync();
            if (movBancos.Any(m => m.EstadoConciliacion == "CONCILIADO"))
                throw new InvalidOperationException("No se puede anular este gasto porque tiene movimientos bancarios ya conciliados.");
            foreach (var mov in movBancos)
                mov.EstadoConciliacion = "ANULADO";

            if (cxp != null)
            {
                cxp.Estado = "Anulada";
                cxp.SaldoPendienteUSD = 0m;
            }

            var retIvaActiva = await _context.RetencionesIvaEmitidas
                .FirstOrDefaultAsync(r => r.GastoId == gasto.Id && r.EmpresaId == gasto.EmpresaId && r.Estado == "Emitida");
            if (retIvaActiva != null && _motor != null)
            {
                var retIvaSvc = _retencionIva ?? new RetencionIvaService(_context, _motor);
                bool asientoIndependiente = retIvaActiva.AsientoContableId.HasValue
                    && retIvaActiva.AsientoContableId != gasto.AsientoContableId;
                await retIvaSvc.AnularPorDocumentoAsync(
                    gasto.EmpresaId,
                    compraId: null,
                    gastoId: gasto.Id,
                    motivo: motivo ?? $"Anulación gasto #{gasto.NumeroFactura}",
                    usuarioId: usuarioId,
                    generarReversoSiContabilizada: asientoIndependiente);
            }

            var retIslrActiva = await _context.RetencionesIslrEmitidas
                .FirstOrDefaultAsync(r => r.GastoId == gasto.Id && r.EmpresaId == gasto.EmpresaId && r.Estado == "Emitida");
            if (retIslrActiva != null)
            {
                if (string.Equals(retIslrActiva.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"El período {retIslrActiva.PeriodoEnterado} ya fue declarado y enterado al SENIAT; no se permiten anulaciones ni ajustes retroactivos de ISLR sin reabrir para Declaración Sustitutiva.");

                if (_motor != null)
                {
                    var retIslrSvc = _retencionIslr ?? new RetencionIslrService(_context, _motor, new ConfigService(_context));
                    await retIslrSvc.AnularAsync(retIslrActiva, motivo ?? $"Anulación gasto #{gasto.NumeroFactura}", usuarioId);
                }
                else
                {
                    retIslrActiva.Estado = "Anulada";
                    retIslrActiva.FechaAnulacion = DateTime.Now;
                    retIslrActiva.MotivoAnulacion = motivo ?? $"Anulación gasto #{gasto.NumeroFactura}";
                }
            }

            if (gasto.AsientoContableId.HasValue && _motor != null)
            {
                await _motor.GenerarAsientoReversoEstrictoAsync(
                    gasto.EmpresaId,
                    gasto.AsientoContableId.Value,
                    gasto.Fecha,
                    $"ANULACIÓN GASTO #{gasto.NumeroFactura ?? gasto.Id.ToString()}",
                    usuarioId);
            }

            gasto.IsAnulada = true;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }
}