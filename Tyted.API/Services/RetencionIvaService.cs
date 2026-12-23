using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Servicio de Retenciones de IVA emitidas al proveedor (plan BE-TAX-201):
/// - Cálculo del porcentaje de retención (75% o 100%) sobre el IVA de la factura.
/// - Generación del número de comprobante oficial SENIAT AAAAMM + 8 dígitos
///   correlativos por empresa (contribuyente), con reintento ante condiciones
///   de carrera para evitar duplicidad de números.
/// - Control: una sola retención vigente por factura (compra).
/// </summary>
public class RetencionIvaService
{
    private readonly TytedContext _context;
    private readonly MotorAsientosAutomaticos _motor;

    public RetencionIvaService(TytedContext context, MotorAsientosAutomaticos motor)
    {
        _context = context;
        _motor = motor;
    }

    public static bool EsContribuyenteEspecial(string? tipoContribuyente) =>
        !string.IsNullOrWhiteSpace(tipoContribuyente)
        && tipoContribuyente.Contains("Especial", StringComparison.OrdinalIgnoreCase);

    /// <summary>Retención por Id con seguimiento.</summary>
    public async Task<RetencionIvaEmitida?> GetPorIdAsync(int id)
        => await _context.RetencionesIvaEmitidas
            .Include(r => r.Compra)
            .Include(r => r.Gasto)
            .FirstOrDefaultAsync(r => r.Id == id);

    /// <summary>Listado filtrado por empresa y rango del periodo contable activo.</summary>
    public async Task<List<RetencionIvaEmitida>> GetListAsync(int? empresaId = null, DateTime? fechaInicio = null, DateTime? fechaFin = null, bool incluirAnuladas = false)
    {
        var query = _context.RetencionesIvaEmitidas
            .AsNoTracking()
            .Include(r => r.Compra)
            .Include(r => r.Gasto)
            .AsQueryable();

        if (!incluirAnuladas)
            query = query.Where(r => r.Estado != "Anulada");

        if (empresaId.HasValue)
            query = query.Where(r => r.EmpresaId == empresaId.Value);

        if (fechaInicio.HasValue)
            query = query.Where(r => r.FechaRetencion >= fechaInicio.Value);

        // fechaFin inclusiva por día (mismo criterio que los libros de IVA)
        if (fechaFin.HasValue)
            query = query.Where(r => r.FechaRetencion < fechaFin.Value.Date.AddDays(1));

        return await query
            .OrderByDescending(r => r.FechaRetencion)
            .ThenByDescending(r => r.Id)
            .ToListAsync();
    }

    /// <summary>
    /// Emite el comprobante de retención del IVA de una factura de compra (compatibilidad).
    /// </summary>
    public Task<RetencionIvaEmitida> EmitirAsync(int compraId, int empresaId, int porcentaje)
        => EmitirSobreDocumentoAsync(empresaId, porcentaje, compraId: compraId, gastoId: null,
            contabilizarCausacion: false, actualizarCxpSiPendiente: false);

    /// <summary>
    /// Emite el comprobante de retención del IVA sobre Compra o Gasto fiscal (excluyentes).
    /// Valida Contribuyente Especial, IVA > 0, período abierto y unicidad por documento.
    /// Si contabilizarCausacion = true (p. ej. emisión posterior sobre documento ya contabilizado),
    /// genera el asiento contable y descuenta la CxP pendiente si corresponde.
    /// </summary>
    public async Task<RetencionIvaEmitida> EmitirSobreDocumentoAsync(
        int empresaId,
        int porcentaje,
        int? compraId = null,
        int? gastoId = null,
        bool contabilizarCausacion = false,
        int usuarioId = 1,
        bool actualizarCxpSiPendiente = true)
    {
        if (porcentaje != 75 && porcentaje != 100)
            throw new InvalidOperationException("El porcentaje de retención de IVA debe ser 75 o 100.");
        if (compraId.HasValue && gastoId.HasValue)
            throw new InvalidOperationException("La retención de IVA no puede asociarse simultáneamente a una compra y un gasto.");
        if (!compraId.HasValue && !gastoId.HasValue)
            throw new InvalidOperationException("Indique compraId o gastoId para emitir la retención de IVA.");

        var empresa = await _context.Empresa
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == empresaId);
        if (empresa != null && !EsContribuyenteEspecial(empresa.TipoContribuyente))
            throw new InvalidOperationException(
                "Solo las empresas configuradas como Contribuyente Especial pueden emitir comprobantes de retención de IVA.");

        Compra? compra = null;
        Gasto? gasto = null;
        decimal ivaBase = 0m, ivaBs = 0m, montoFacturaBase = 0m, baseImponibleBase = 0m, montoFacturaBs = 0m, baseImponibleBs = 0m, tasaDoc = 1m;
        DateTime fecha;
        string rifProv, nombreProv, numFactura;
        string? numControl;
        bool esCredito = false;
        int? cuentaCajaBancoId = null;
        int? periodoFiscalId = null;
        bool docContabilizado = false;

        if (compraId.HasValue)
        {
            compra = await _context.Compras
                .AsNoTracking()
                .Include(c => c.Proveedor)
                .FirstOrDefaultAsync(c => c.Id == compraId.Value)
                ?? throw new InvalidOperationException("La compra no existe.");
            if (compra.EmpresaId != empresaId)
                throw new InvalidOperationException("La compra no pertenece a la empresa activa.");
            if (compra.IsAnulada)
                throw new InvalidOperationException("No se emiten comprobantes de retención sobre compras anuladas.");

            var yaExiste = await _context.RetencionesIvaEmitidas
                .AnyAsync(r => r.CompraId == compraId.Value && r.Estado == "Emitida");
            if (yaExiste)
                throw new InvalidOperationException("La compra ya tiene un comprobante de retención de IVA emitido (una sola retención vigente por factura).");

            tasaDoc = compra.TasaDeCambio > 0 ? compra.TasaDeCambio : 1m;
            ivaBase = compra.IvaMonedaBase;
            ivaBs = compra.IvaMonedaExt > 0m ? compra.IvaMonedaExt : Math.Round(ivaBase * tasaDoc, 4, MidpointRounding.AwayFromZero);
            montoFacturaBase = compra.TotalMonedaBase;
            baseImponibleBase = compra.SubtotalMonedaBase;
            montoFacturaBs = compra.TotalMonedaExt > 0m ? compra.TotalMonedaExt : Math.Round(compra.TotalMonedaBase * tasaDoc, 4, MidpointRounding.AwayFromZero);
            baseImponibleBs = compra.SubtotalMonedaExt > 0m ? compra.SubtotalMonedaExt : Math.Round(compra.SubtotalMonedaBase * tasaDoc, 4, MidpointRounding.AwayFromZero);
            fecha = compra.FechaCompra == default ? DateTime.Now : compra.FechaCompra;
            rifProv = compra.Proveedor?.RIF ?? string.Empty;
            nombreProv = compra.Proveedor?.Razonsocial ?? string.Empty;
            numFactura = compra.NumeroFactura ?? string.Empty;
            numControl = compra.NumeroControl;
            esCredito = compra.EsCredito;
            cuentaCajaBancoId = compra.CuentaCajaBancoId;
            periodoFiscalId = compra.PeriodoFiscalId;
            docContabilizado = compra.AsientoContableId.HasValue;
        }
        else
        {
            gasto = await _context.Gastos
                .AsNoTracking()
                .Include(g => g.Proveedor)
                .FirstOrDefaultAsync(g => g.Id == gastoId!.Value)
                ?? throw new InvalidOperationException("El gasto no existe.");
            if (gasto.EmpresaId != empresaId)
                throw new InvalidOperationException("El gasto no pertenece a la empresa activa.");
            if (gasto.IsAnulada)
                throw new InvalidOperationException("No se emiten comprobantes de retención sobre gastos anulados.");
            if (string.IsNullOrWhiteSpace(gasto.Proveedor?.RIF))
                throw new InvalidOperationException("El gasto requiere un proveedor con RIF para emitir retención de IVA.");

            var yaExiste = await _context.RetencionesIvaEmitidas
                .AnyAsync(r => r.GastoId == gastoId!.Value && r.Estado == "Emitida");
            if (yaExiste)
                throw new InvalidOperationException("El gasto ya tiene un comprobante de retención de IVA emitido (una sola retención vigente por documento).");

            tasaDoc = gasto.TasaDeCambio > 0 ? gasto.TasaDeCambio : 1m;
            ivaBs = gasto.IvaMonedaExt;
            ivaBase = tasaDoc > 0 ? Math.Round(ivaBs / tasaDoc, 4, MidpointRounding.AwayFromZero) : ivaBs;
            baseImponibleBs = gasto.MontoMonedaExt > 0m ? gasto.MontoMonedaExt : Math.Round(gasto.Monto * tasaDoc, 4, MidpointRounding.AwayFromZero);
            montoFacturaBs = gasto.TotalMonedaExt > 0m ? gasto.TotalMonedaExt : Math.Round(baseImponibleBs + ivaBs, 2, MidpointRounding.AwayFromZero);
            baseImponibleBase = gasto.Monto > 0m ? gasto.Monto : Math.Round(baseImponibleBs / tasaDoc, 2, MidpointRounding.AwayFromZero);
            montoFacturaBase = Math.Round(montoFacturaBs / tasaDoc, 2, MidpointRounding.AwayFromZero);
            fecha = gasto.Fecha == default ? DateTime.Now : gasto.Fecha;
            rifProv = gasto.Proveedor.RIF;
            nombreProv = gasto.Proveedor.Razonsocial;
            numFactura = gasto.NumeroFactura ?? string.Empty;
            numControl = gasto.NumeroControl;
            esCredito = gasto.EsCredito;
            cuentaCajaBancoId = gasto.CuentaCajaBancoId;
            periodoFiscalId = gasto.PeriodoFiscalId;
            docContabilizado = gasto.AsientoContableId.HasValue;
        }

        if (ivaBase <= 0m && ivaBs <= 0m)
            throw new InvalidOperationException("La factura no tiene IVA: no hay retención que emitir.");

        var montoRetenidoBs = Math.Round(ivaBs * porcentaje / 100m, 2, MidpointRounding.AwayFromZero);
        var montoRetenidoUsd = (ivaBase > 0m && Math.Abs(tasaDoc - 1m) <= 0.0001m)
            ? Math.Round(ivaBase * porcentaje / 100m, 2, MidpointRounding.AwayFromZero)
            : (tasaDoc > 0m ? Math.Round(montoRetenidoBs / tasaDoc, 2, MidpointRounding.AwayFromZero) : 0m);

        // Integridad contable: la retención sólo puede nacer dentro de un periodo ABIERTO.
        if (periodoFiscalId.HasValue)
            await _context.ResolverPeriodoImputacionAsync(empresaId, periodoFiscalId, fecha, "la retención de IVA");
        else
            await _context.ValidarPeriodoAbiertoParaDocumentoAsync(empresaId, fecha, "la retención de IVA");

        var retencion = new RetencionIvaEmitida
        {
            EmpresaId = empresaId,
            CompraId = compra?.Id,
            GastoId = gasto?.Id,
            FechaRetencion = fecha,
            NumeroComprobante = await GenerarNumeroComprobanteAsync(empresaId, fecha),
            ProveedorRif = rifProv,
            ProveedorNombre = nombreProv,
            NumeroFactura = numFactura,
            NumeroControl = numControl,
            MontoFactura = montoFacturaBase,
            BaseImponible = baseImponibleBase,
            IvaCalculado = ivaBase,
            PorcentajeRetencion = porcentaje,
            MontoRetenido = montoRetenidoUsd,
            MontoFacturaBs = montoFacturaBs,
            BaseImponibleBs = baseImponibleBs,
            IvaCalculadoBs = ivaBs,
            MontoRetenidoBs = montoRetenidoBs,
            Estado = "Emitida"
        };

        _context.RetencionesIvaEmitidas.Add(retencion);
        await _context.SaveChangesAsync();

        if (contabilizarCausacion && docContabilizado)
        {
            var rAsiento = await _motor.GenerarAsientoRetencionIvaCausacionAsync(
                retencion, esCredito, cuentaCajaBancoId, periodoFiscalId, usuarioId);
            if (!rAsiento.Generada)
                throw new InvalidOperationException(rAsiento.Advertencia ?? rAsiento.Mensaje);

            if (esCredito && actualizarCxpSiPendiente)
            {
                var cxp = await _context.CuentasPorPagar
                    .FirstOrDefaultAsync(c => c.EmpresaId == empresaId
                        && c.Estado != "Anulada"
                        && ((compra != null && c.CompraId == compra.Id) || (gasto != null && c.GastoId == gasto.Id)));
                if (cxp != null && cxp.SaldoPendienteUSD > 0.005m)
                {
                    if (cxp.MontoBrutoFacturaUSD <= 0m)
                        cxp.MontoBrutoFacturaUSD = cxp.MontoTotalUSD;
                    cxp.MontoRetencionIvaUSD = Math.Round(cxp.MontoRetencionIvaUSD + montoRetenidoUsd, 4, MidpointRounding.AwayFromZero);
                    cxp.SaldoPendienteUSD = Math.Max(0m, Math.Round(cxp.SaldoPendienteUSD - montoRetenidoUsd, 2, MidpointRounding.AwayFromZero));
                    cxp.MontoTotalUSD = Math.Max(0m, Math.Round(cxp.MontoTotalUSD - montoRetenidoUsd, 2, MidpointRounding.AwayFromZero));
                    if (cxp.SaldoPendienteUSD <= 0.005m)
                    {
                        cxp.SaldoPendienteUSD = 0m;
                        cxp.Estado = "Pagada";
                    }
                    await _context.SaveChangesAsync();
                }
            }
        }

        return retencion;
    }

    /// <summary>
    /// Contabiliza la retención de IVA emitida sobre un documento de CONTADO.
    /// </summary>
    public async Task<MotorAsientosResponse> ContabilizarAsync(int retencionId, int usuarioId = 1)
    {
        var retencion = await _context.RetencionesIvaEmitidas
            .FirstOrDefaultAsync(r => r.Id == retencionId)
            ?? throw new InvalidOperationException("La retención de IVA no existe.");

        if (retencion.Estado == "Anulada")
            throw new InvalidOperationException("La retención de IVA está anulada: no se contabiliza.");

        if (retencion.CompraId.HasValue)
        {
            var compra = await _context.Compras
                .FirstOrDefaultAsync(c => c.Id == retencion.CompraId.Value)
                ?? throw new InvalidOperationException("La factura de compra origen de la retención no existe.");

            if (compra.EsCredito)
                throw new InvalidOperationException(
                    "La factura es a CRÉDITO: el asiento de la retención de IVA se genera al registrar el PAGO (💵 Registrar pago en el Libro de Compras).");

            return await _motor.GenerarAsientoRetencionIvaContadoAsync(compra, retencion, usuarioId);
        }

        if (retencion.GastoId.HasValue)
        {
            var gasto = await _context.Gastos
                .FirstOrDefaultAsync(g => g.Id == retencion.GastoId.Value)
                ?? throw new InvalidOperationException("El gasto origen de la retención no existe.");

            if (gasto.EsCredito)
                throw new InvalidOperationException("El gasto es a CRÉDITO: contabilice la retención como causación o al registrar el pago en CxP.");
            if (!gasto.AsientoContableId.HasValue)
                throw new InvalidOperationException("El gasto aún no tiene comprobante contable.");

            return await _motor.GenerarAsientoRetencionIvaCausacionAsync(
                retencion, esCredito: false, gasto.CuentaCajaBancoId, gasto.PeriodoFiscalId, usuarioId);
        }

        throw new InvalidOperationException("La retención de IVA no tiene factura de compra ni gasto origen.");
    }

    /// <summary>
    /// Anula de forma coordinada la retención de IVA vigente (bloquea si el período contable está cerrado)
    /// y genera su asiento de reverso si ya estaba contabilizada de manera independiente.
    /// </summary>
    public async Task<RetencionIvaEmitida?> AnularPorDocumentoAsync(
        int empresaId,
        int? compraId,
        int? gastoId,
        string? motivo,
        int usuarioId = 1,
        bool generarReversoSiContabilizada = true)
    {
        var retencion = await _context.RetencionesIvaEmitidas
            .FirstOrDefaultAsync(r => r.EmpresaId == empresaId
                && r.Estado == "Emitida"
                && ((compraId.HasValue && r.CompraId == compraId.Value)
                    || (gastoId.HasValue && r.GastoId == gastoId.Value)));

        if (retencion == null) return null;

        await _context.ValidarPeriodoAbiertoParaDocumentoAsync(empresaId, retencion.FechaRetencion, "anular la retención de IVA");

        if (generarReversoSiContabilizada && retencion.AsientoContableId.HasValue && !retencion.AsientoReversoId.HasValue)
        {
            var rRev = await _motor.GenerarAsientoReversoEstrictoAsync(
                empresaId,
                retencion.AsientoContableId.Value,
                retencion.FechaRetencion,
                $"REVERSO RETENCIÓN IVA {retencion.NumeroComprobante} doc {retencion.NumeroFactura}",
                usuarioId);
            if (!rRev.Generada)
                throw new InvalidOperationException($"No se pudo reversar la retención de IVA: {rRev.Advertencia ?? rRev.Mensaje}");
            retencion.AsientoReversoId = rRev.AsientoId;
        }

        retencion.Estado = "Anulada";
        retencion.FechaAnulacion = DateTime.Now;
        retencion.MotivoAnulacion = string.IsNullOrWhiteSpace(motivo)
            ? "Anulación coordinada del documento origen."
            : (motivo.Trim().Length > 300 ? motivo.Trim()[..300] : motivo.Trim());

        await _context.SaveChangesAsync();
        return retencion;
    }

    /// <summary>
    /// Número de comprobante oficial SENIAT: AAAAMM + 8 dígitos correlativos
    /// (ej: 20261000000804), con secuencia por empresa. Reintenta ante la
    /// condición de carrera de dos emisiones concurrentes en el mismo mes.
    /// </summary>
    private async Task<string> GenerarNumeroComprobanteAsync(int empresaId, DateTime fecha)
    {
        var prefijo = fecha.ToString("yyyyMM");

        var existentes = await _context.RetencionesIvaEmitidas
            .AsNoTracking()
            .Where(r => r.EmpresaId == empresaId && r.NumeroComprobante.StartsWith(prefijo))
            .Select(r => r.NumeroComprobante)
            .ToListAsync();

        var siguiente = 1;
        foreach (var numero in existentes)
        {
            if (numero.Length <= prefijo.Length) continue;
            if (int.TryParse(numero.AsSpan(prefijo.Length), out var secuencia) && secuencia >= siguiente)
                siguiente = secuencia + 1;
        }

        for (var intento = 0; intento < 50; intento++)
        {
            var candidato = string.Format("{0}{1:D8}", prefijo, siguiente++);
            var ocupado = await _context.RetencionesIvaEmitidas
                .AnyAsync(r => r.NumeroComprobante == candidato);
            if (!ocupado) return candidato;
        }

        return string.Format("{0}{1:D8}", prefijo, siguiente);
    }
}
