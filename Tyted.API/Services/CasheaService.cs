using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Servicio de Cesión de Cartera / Factoring Indexado (Cashea):
/// administra maestros (Grupo Cashea VE como deudor/proveedor y Casa de Bolsa),
/// planes parametrizables, importación de lotes semanales, liquidación compuesta
/// atómica con retenciones/reintegro y diferencial cambiario BCV VEN-NIF.
/// </summary>
public class CasheaService
{
    private readonly TytedContext _context;
    private readonly MotorAsientosAutomaticos _motor;
    private readonly BancosService _bancos;

    public CasheaService(
        TytedContext context,
        MotorAsientosAutomaticos motor,
        BancosService bancos)
    {
        _context = context;
        _motor = motor;
        _bancos = bancos;
    }

    /// <summary>
    /// Asegura la configuración base de Cashea (Grupo Cashea VE, C.A. J-50193407-0
    /// con doble rol Cliente + Proveedor) y al menos un plan inicial 40/60.
    /// </summary>
    public async Task<CasheaConfigEmpresa> EnsureConfigAsync(int empresaId)
    {
        var cfg = await _context.CasheaConfigsEmpresa
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId);
        if (cfg == null)
        {
            var cliente = await _context.Clientes
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Rif == "J-50193407-0");
            if (cliente == null)
            {
                cliente = new Cliente
                {
                    EmpresaId = empresaId,
                    Nombre = "Grupo Cashea VE, C.A.",
                    Rif = "J-50193407-0",
                    Direccion = "Caracas, Venezuela",
                    EsPaciente = false
                };
                _context.Clientes.Add(cliente);
                await _context.SaveChangesAsync();
            }

            var prov = await _context.Proveedores
                .FirstOrDefaultAsync(p => p.EmpresaId == empresaId && p.RIF == "J-50193407-0");
            if (prov == null)
            {
                prov = new Proveedor
                {
                    EmpresaId = empresaId,
                    Razonsocial = "Grupo Cashea VE, C.A.",
                    RIF = "J-50193407-0",
                    PersonaISLR = "PJ Domiciliada",
                    Direccion = "Caracas, Venezuela"
                };
                _context.Proveedores.Add(prov);
                await _context.SaveChangesAsync();
            }

            var empresa = await _context.Empresa
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == empresaId);
            var esEspecial = empresa != null &&
                string.Equals(empresa.TipoContribuyente, "Especial", StringComparison.OrdinalIgnoreCase);

            cfg = new CasheaConfigEmpresa
            {
                EmpresaId = empresaId,
                ClienteCasheaId = cliente.Id,
                ProveedorCasheaId = prov.CodigoProv,
                RazonSocialCashea = "Grupo Cashea VE, C.A.",
                RifCashea = "J-50193407-0",
                CasaBolsaNombre = "Casa de Bolsa / Factoring",
                PorcentajeIslrComision = 2m,
                AplicaRetencionIva = esEspecial,
                PorcentajeRetencionIva = 75m,
                Activa = true
            };
            _context.CasheaConfigsEmpresa.Add(cfg);
            await _context.SaveChangesAsync();
        }

        var tienePlan = await _context.PlanesCashea.AnyAsync(p => p.EmpresaId == empresaId);
        if (!tienePlan)
        {
            _context.PlanesCashea.Add(new PlanCashea
            {
                EmpresaId = empresaId,
                Nombre = "Plan Base 40/60 (Clínica asume 100%)",
                PorcentajeInicial = 40m,
                PorcentajeFinanciado = 60m,
                PorcentajeComisionTec = 4m,
                AplicaIvaComision = true,
                PorcentajeDescuentoFactoring = 4m,
                PorcentajeAsumeClinica = 100m,
                PorcentajeAsumeMedico = 0m,
                ModoProrrateo = "FIJO",
                FechaVigenciaDesde = new DateTime(2026, 1, 1),
                Activo = true
            });
            await _context.SaveChangesAsync();
        }

        return cfg;
    }

    public async Task<object> PrevisualizarLoteAsync(int empresaId, ImportarLoteCasheaDto dto)
    {
        var cfg = await EnsureConfigAsync(empresaId);
        var t1 = dto.TasaLiquidacionBCV > 0m ? dto.TasaLiquidacionBCV : 1m;

        var abiertas = await _context.OrdenesCashea
            .AsNoTracking()
            .Where(o => o.EmpresaId == empresaId && o.Estado == "PENDIENTE_LIQUIDAR")
            .ToListAsync();

        var porOrden = abiertas
            .GroupBy(o => o.NumeroOrdenCashea.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var porFactura = abiertas
            .Where(o => !string.IsNullOrWhiteSpace(o.NumeroFactura))
            .GroupBy(o => o.NumeroFactura!.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var planes = await _context.PlanesCashea
            .AsNoTracking()
            .Where(p => p.EmpresaId == empresaId)
            .ToDictionaryAsync(p => p.Id);

        var filas = new List<object>();
        decimal sumBrutoUSD = 0m, sumComUSD = 0m, sumIvaUSD = 0m, sumFactUSD = 0m, sumNetoUSD = 0m;
        decimal sumDifCxcBs = 0m, sumDifComBs = 0m, sumDifTercerosBs = 0m;

        foreach (var row in dto.Lineas)
        {
            OrdenCashea? match = null;
            if (!string.IsNullOrWhiteSpace(row.NumeroOrdenCashea))
                porOrden.TryGetValue(row.NumeroOrdenCashea.Trim(), out match);
            if (match == null && !string.IsNullOrWhiteSpace(row.NumeroFactura))
                porFactura.TryGetValue(row.NumeroFactura.Trim(), out match);

            var tipoLinea = string.IsNullOrWhiteSpace(row.TipoLinea) ? "ORDEN" : row.TipoLinea.Trim().ToUpperInvariant();
            var t0 = match?.TasaEmisionBCV ?? t1;

            decimal brutoUsd = row.MontoFinanciadoUSD ?? match?.MontoPendienteUSD ?? 0m;
            PlanCashea? plan = match?.PlanCasheaId.HasValue == true && planes.TryGetValue(match.PlanCasheaId.Value, out var pFound)
                ? pFound : null;

            decimal comUsd = row.MontoComisionTecUSD ?? (match != null && plan != null
                ? Math.Round(match.MontoFacturaUSD * (plan.PorcentajeComisionTec / 100m), 2)
                : 0m);
            decimal ivaUsd = row.MontoIvaComisionUSD ?? (plan?.AplicaIvaComision == false ? 0m : Math.Round(comUsd * 0.16m, 2));
            decimal factUsd = row.MontoDescuentoFactoringUSD ?? (plan != null
                ? Math.Round(brutoUsd * (plan.PorcentajeDescuentoFactoring / 100m), 2)
                : 0m);
            decimal netoUsd = row.MontoNetoUSD ?? Math.Round(brutoUsd - comUsd - ivaUsd - factUsd, 2);

            decimal difCxcBs = 0m, difComBs = 0m, difTercerosBs = 0m;
            if (match != null && tipoLinea == "ORDEN")
            {
                difCxcBs = Math.Round((brutoUsd * t1) - (brutoUsd * t0), 2);
                var costoTotalUsd = comUsd + ivaUsd + factUsd;
                difComBs = Math.Round((costoTotalUsd * t0) - (costoTotalUsd * t1), 2);
                difTercerosBs = Math.Round(match.MontoTercerosUSD * (t1 - t0), 2);

                sumBrutoUSD += brutoUsd;
                sumComUSD += comUsd;
                sumIvaUSD += ivaUsd;
                sumFactUSD += factUsd;
                sumNetoUSD += netoUsd;
                sumDifCxcBs += difCxcBs;
                sumDifComBs += difComBs;
                sumDifTercerosBs += difTercerosBs;
            }

            filas.Add(new
            {
                encontrada = match != null,
                ordenCasheaId = match?.Id,
                numeroOrdenCashea = row.NumeroOrdenCashea ?? match?.NumeroOrdenCashea,
                numeroFactura = row.NumeroFactura ?? match?.NumeroFactura,
                tipoLinea,
                tasaEmisionBCV = t0,
                tasaLiquidacionBCV = t1,
                montoFacturaUSD = match?.MontoFacturaUSD ?? 0m,
                montoFinanciadoUSD = brutoUsd,
                montoComisionTecUSD = comUsd,
                montoIvaComisionUSD = ivaUsd,
                montoDescuentoFactoringUSD = factUsd,
                montoNetoUSD = netoUsd,
                diferencialCxcBs = difCxcBs,
                diferencialComisionesBs = difComBs,
                diferencialTercerosBs = difTercerosBs
            });
        }

        var comBaseBs = Math.Round(sumComUSD * t1, 2);
        var islrEstimadoBs = Math.Round(comBaseBs * (cfg.PorcentajeIslrComision / 100m), 2);
        var ivaRetEstimadoBs = cfg.AplicaRetencionIva
            ? Math.Round(Math.Round(sumIvaUSD * t1, 2) * (cfg.PorcentajeRetencionIva / 100m), 2)
            : 0m;

        return new
        {
            filas,
            resumen = new
            {
                brutoFinanciadoUSD = Math.Round(sumBrutoUSD, 2),
                comisionTecUSD = Math.Round(sumComUSD, 2),
                ivaComisionUSD = Math.Round(sumIvaUSD, 2),
                descuentoFactoringUSD = Math.Round(sumFactUSD, 2),
                netoBancarioUSD = Math.Round(sumNetoUSD, 2),
                netoBancarioBs = Math.Round(sumNetoUSD * t1, 2),
                islrRetenidoBs = islrEstimadoBs,
                ivaRetenidoBs = ivaRetEstimadoBs,
                reintegroRetencionesBs = islrEstimadoBs + ivaRetEstimadoBs,
                diferencialCxcBs = Math.Round(sumDifCxcBs, 2),
                diferencialComisionesBs = Math.Round(sumDifComBs, 2),
                diferencialTercerosBs = Math.Round(sumDifTercerosBs, 2)
            }
        };
    }

    public async Task<LoteLiquidacionCashea> LiquidarLoteSemanalAsync(
        int empresaId,
        LiquidarLoteCasheaDto dto,
        int usuarioId)
    {
        if (dto.OrdenIds == null || dto.OrdenIds.Count == 0)
            throw new InvalidOperationException("Seleccione al menos una orden Cashea para liquidar.");
        if (dto.CuentaBancariaId <= 0)
            throw new InvalidOperationException("Seleccione la cuenta bancaria donde ingresó el depósito neto de Cashea.");
        if (dto.TasaLiquidacionBCV <= 0m)
            throw new InvalidOperationException("La tasa BCV de liquidación (T1) debe ser mayor que cero.");

        var cfg = await EnsureConfigAsync(empresaId);
        var t1 = dto.TasaLiquidacionBCV;
        var fechaLiq = dto.FechaLiquidacion == default ? DateHelper.GetVenezuelaTime() : dto.FechaLiquidacion;

        var banco = await _context.CuentasBancarias
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId && b.EmpresaId == empresaId && b.Activa)
            ?? throw new InvalidOperationException("La cuenta bancaria seleccionada no existe o está inactiva.");

        var numeroLote = string.IsNullOrWhiteSpace(dto.NumeroLote)
            ? $"CASHEA-{fechaLiq:yyyyMMdd}-{DateTime.Now:HHmmss}"
            : dto.NumeroLote.Trim();

        if (await _context.LotesLiquidacionCashea.AnyAsync(l => l.EmpresaId == empresaId && l.NumeroLote == numeroLote))
            throw new InvalidOperationException($"Ya existe el lote de liquidación Cashea '{numeroLote}'.");

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var ids = dto.OrdenIds.Distinct().ToList();
            var ordenes = await _context.OrdenesCashea
                .Where(o => o.EmpresaId == empresaId && ids.Contains(o.Id))
                .OrderBy(o => o.Id)
                .ToListAsync();

            if (ordenes.Count != ids.Count)
                throw new InvalidOperationException("Una o más órdenes Cashea no pertenecen a esta empresa.");
            if (ordenes.Any(o => o.Estado != "PENDIENTE_LIQUIDAR" && o.Estado != "AJUSTADA"))
                throw new InvalidOperationException("Todas las órdenes del lote deben estar pendientes o ajustadas.");

            var planes = await _context.PlanesCashea
                .AsNoTracking()
                .Where(p => p.EmpresaId == empresaId)
                .ToDictionaryAsync(p => p.Id);

            // Cancelaciones o ajustes declarados dentro del mismo reporte semanal
            if (dto.Ajustes != null)
            {
                foreach (var aj in dto.Ajustes)
                {
                    var ordAj = await _context.OrdenesCashea
                        .FirstOrDefaultAsync(o => o.EmpresaId == empresaId && o.NumeroOrdenCashea == aj.NumeroOrdenCashea);
                    if (ordAj != null && string.Equals(aj.TipoLinea, "CANCELACION", StringComparison.OrdinalIgnoreCase))
                    {
                        ordAj.Estado = "CANCELADA";
                        ordAj.MontoPendienteUSD = 0m;
                        ordAj.Observaciones = aj.Notas ?? "Cancelada en reporte semanal Cashea";
                        if (ordAj.CuentaPorCobrarId.HasValue)
                        {
                            var cxcAj = await _context.CuentasPorCobrar.FindAsync(ordAj.CuentaPorCobrarId.Value);
                            if (cxcAj != null) { cxcAj.Estado = "Anulada"; cxcAj.SaldoPendienteUSD = 0m; }
                        }
                    }
                }
            }

            decimal sumBrutoUsd = 0m, sumComUsd = 0m, sumIvaUsd = 0m, sumFactoringUsd = 0m, sumNetoUsd = 0m;
            decimal cxcHistT0Bs = 0m, cxcValorT1Bs = 0m, difComBs = 0m, difTercerosBs = 0m, asumeMedicoBs = 0m;
            var detallesLote = new List<LoteCasheaDetalle>();

            foreach (var o in ordenes)
            {
                var overrideLinea = dto.Lineas?.FirstOrDefault(l => l.OrdenCasheaId == o.Id);
                PlanCashea? plan = o.PlanCasheaId.HasValue && planes.TryGetValue(o.PlanCasheaId.Value, out var pFound)
                    ? pFound : null;

                var brutoUsd = Math.Round(overrideLinea?.MontoFinanciadoUSD ?? o.MontoPendienteUSD, 2);
                var comUsd = Math.Round(overrideLinea?.MontoComisionTecUSD
                    ?? (plan != null ? o.MontoFacturaUSD * (plan.PorcentajeComisionTec / 100m) : 0m), 2);
                var ivaUsd = Math.Round(overrideLinea?.MontoIvaComisionUSD
                    ?? (plan?.AplicaIvaComision == false ? 0m : comUsd * 0.16m), 2);
                var factUsd = Math.Round(overrideLinea?.MontoDescuentoFactoringUSD
                    ?? (plan != null ? brutoUsd * (plan.PorcentajeDescuentoFactoring / 100m) : 0m), 2);
                var netoUsd = Math.Round(overrideLinea?.MontoNetoUSD ?? (brutoUsd - comUsd - ivaUsd - factUsd), 2);

                var histBs = Math.Round(brutoUsd * o.TasaEmisionBCV, 2, MidpointRounding.AwayFromZero);
                var valT1Bs = Math.Round(brutoUsd * t1, 2, MidpointRounding.AwayFromZero);
                var difOrdenCxc = Math.Round(valT1Bs - histBs, 2, MidpointRounding.AwayFromZero);

                var costosUsd = comUsd + ivaUsd + factUsd;
                var costosT0Bs = Math.Round(costosUsd * o.TasaEmisionBCV, 2, MidpointRounding.AwayFromZero);
                var costosT1Bs = Math.Round(costosUsd * t1, 2, MidpointRounding.AwayFromZero);

                sumBrutoUsd += brutoUsd;
                sumComUsd += comUsd;
                sumIvaUsd += ivaUsd;
                sumFactoringUsd += factUsd;
                sumNetoUsd += netoUsd;

                cxcHistT0Bs += histBs;
                cxcValorT1Bs += valT1Bs;
                difComBs += Math.Round(costosT0Bs - costosT1Bs, 2, MidpointRounding.AwayFromZero);
                difTercerosBs += Math.Round(o.MontoTercerosUSD * (t1 - o.TasaEmisionBCV), 2, MidpointRounding.AwayFromZero);

                if (o.PorcentajeAsumeMedico > 0m)
                {
                    var gastoOrdenBs = Math.Round((comUsd + factUsd) * t1, 2, MidpointRounding.AwayFromZero);
                    asumeMedicoBs += Math.Round(gastoOrdenBs * (o.PorcentajeAsumeMedico / 100m), 2, MidpointRounding.AwayFromZero);
                }

                detallesLote.Add(new LoteCasheaDetalle
                {
                    OrdenCasheaId = o.Id,
                    NumeroOrdenCashea = o.NumeroOrdenCashea,
                    TipoLinea = "ORDEN",
                    MontoFinanciadoUSD = brutoUsd,
                    MontoComisionTecUSD = comUsd,
                    MontoIvaComisionUSD = ivaUsd,
                    MontoDescuentoFactoringUSD = factUsd,
                    MontoNetoUSD = netoUsd,
                    TasaEmisionBCV = o.TasaEmisionBCV,
                    DiferencialCxcBs = difOrdenCxc
                });
            }

            var comBaseBs = Math.Round(sumComUsd * t1, 2, MidpointRounding.AwayFromZero);
            var ivaComBs = Math.Round(sumIvaUsd * t1, 2, MidpointRounding.AwayFromZero);
            var factoringBs = Math.Round(sumFactoringUsd * t1, 2, MidpointRounding.AwayFromZero);
            var netoBancoBs = dto.MontoNetoBancarioBs.HasValue && dto.MontoNetoBancarioBs.Value > 0m
                ? Math.Round(dto.MontoNetoBancarioBs.Value, 2, MidpointRounding.AwayFromZero)
                : Math.Round(sumNetoUsd * t1, 2, MidpointRounding.AwayFromZero);
            var diferencialCxcBs = Math.Round(cxcValorT1Bs - cxcHistT0Bs, 2, MidpointRounding.AwayFromZero);

            // 1. Factura digital de Grupo Cashea VE, C.A. (Servicios Tecnológicos)
            Compra? compraCashea = null;
            RetencionIslrEmitida? retIslr = null;
            RetencionIvaEmitida? retIva = null;
            decimal islrBs = 0m, ivaRetBs = 0m, reintegroBs = 0m;
            CuentaPorCobrar? cxcReintegro = null;

            if (sumComUsd > 0m && cfg.ProveedorCasheaId.HasValue)
            {
                var periodo = await _context.ResolverPeriodoImputacionAsync(empresaId, null, fechaLiq, "factura Cashea");
                compraCashea = new Compra
                {
                    EmpresaId = empresaId,
                    CodigoProv = cfg.ProveedorCasheaId.Value,
                    FechaCompra = fechaLiq,
                    FechaRegistroFiscal = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(fechaLiq, periodo),
                    PeriodoFiscalId = periodo.Id,
                    TipoMoneda = "USD",
                    TasaDeCambio = t1,
                    NumeroFactura = string.IsNullOrWhiteSpace(dto.NumeroFacturaCashea) ? $"FAC-{numeroLote}" : dto.NumeroFacturaCashea.Trim(),
                    NumeroControl = string.IsNullOrWhiteSpace(dto.NumeroControlCashea) ? "SNAT/2024/000102" : dto.NumeroControlCashea.Trim(),
                    TipoTransaccion = "01",
                    Origen = "Fiscal",
                    EsGastoServicio = true,
                    EsCredito = false,
                    SubtotalMonedaBase = sumComUsd,
                    IvaMonedaBase = sumIvaUsd,
                    TotalMonedaBase = Math.Round(sumComUsd + sumIvaUsd, 2),
                    SubtotalMonedaExt = comBaseBs,
                    IvaMonedaExt = ivaComBs,
                    TotalMonedaExt = Math.Round(comBaseBs + ivaComBs, 2)
                };
                _context.Compras.Add(compraCashea);
                await _context.SaveChangesAsync();

                // 2. Retención ISLR (2%) e IVA (75% si es Contribuyente Especial)
                if (cfg.PorcentajeIslrComision > 0m && comBaseBs > 0m)
                {
                    islrBs = Math.Round(comBaseBs * (cfg.PorcentajeIslrComision / 100m), 2, MidpointRounding.AwayFromZero);
                    var countIslr = await _context.RetencionesIslrEmitidas.CountAsync(r => r.EmpresaId == empresaId);
                    retIslr = new RetencionIslrEmitida
                    {
                        EmpresaId = empresaId,
                        CompraId = compraCashea.Id,
                        FechaRetencion = fechaLiq,
                        NumeroComprobante = $"{fechaLiq:yyyyMM}{(countIslr + 1):D8}",
                        ProveedorRif = cfg.RifCashea,
                        ProveedorNombre = cfg.RazonSocialCashea,
                        NumeroFactura = compraCashea.NumeroFactura ?? string.Empty,
                        NumeroControl = compraCashea.NumeroControl,
                        BaseImponibleBs = comBaseBs,
                        CodigoConcepto = "002",
                        PorcentajeRetencion = cfg.PorcentajeIslrComision,
                        MontoRetenidoBs = islrBs,
                        MontoRetenidoUsd = Math.Round(islrBs / t1, 2),
                        TasaDeCambio = t1,
                        Estado = "Emitida"
                    };
                    _context.RetencionesIslrEmitidas.Add(retIslr);
                }

                if (cfg.AplicaRetencionIva && ivaComBs > 0m)
                {
                    ivaRetBs = Math.Round(ivaComBs * (cfg.PorcentajeRetencionIva / 100m), 2, MidpointRounding.AwayFromZero);
                    var countIva = await _context.RetencionesIvaEmitidas.CountAsync(r => r.EmpresaId == empresaId);
                    retIva = new RetencionIvaEmitida
                    {
                        EmpresaId = empresaId,
                        CompraId = compraCashea.Id,
                        FechaRetencion = fechaLiq,
                        NumeroComprobante = $"{fechaLiq:yyyyMM}{(countIva + 1):D8}",
                        ProveedorRif = cfg.RifCashea,
                        ProveedorNombre = cfg.RazonSocialCashea,
                        NumeroFactura = compraCashea.NumeroFactura ?? string.Empty,
                        NumeroControl = compraCashea.NumeroControl,
                        MontoFactura = compraCashea.TotalMonedaBase,
                        BaseImponible = compraCashea.SubtotalMonedaBase,
                        IvaCalculado = compraCashea.IvaMonedaBase,
                        PorcentajeRetencion = (int)cfg.PorcentajeRetencionIva,
                        MontoRetenido = Math.Round(ivaRetBs / t1, 2),
                        MontoFacturaBs = compraCashea.TotalMonedaExt,
                        BaseImponibleBs = comBaseBs,
                        IvaCalculadoBs = ivaComBs,
                        MontoRetenidoBs = ivaRetBs,
                        Estado = "Emitida"
                    };
                    _context.RetencionesIvaEmitidas.Add(retIva);
                }

                // Si Cashea compensó 100% bruto sin rebajar las retenciones, nace CxC Reintegro
                if (!dto.CompensacionDescontoRetenciones && (islrBs + ivaRetBs) > 0m)
                {
                    reintegroBs = Math.Round(islrBs + ivaRetBs, 2);
                    var reintegroUsd = Math.Round(reintegroBs / t1, 2);
                    cxcReintegro = new CuentaPorCobrar
                    {
                        EmpresaId = empresaId,
                        CompraId = compraCashea.Id,
                        TipoCartera = "REINTEGRO_RETENCION",
                        ClienteDeudorId = cfg.ClienteCasheaId,
                        MontoTotalUSD = reintegroUsd,
                        SaldoPendienteUSD = reintegroUsd,
                        TasaOrigenBCV = t1,
                        TasaUltimaRevaluacionBCV = t1,
                        SaldoRevaluadoBs = reintegroBs,
                        FechaEmision = fechaLiq,
                        FechaVencimiento = fechaLiq.AddDays(15),
                        Estado = "Pendiente"
                    };
                    _context.CuentasPorCobrar.Add(cxcReintegro);
                }
                await _context.SaveChangesAsync();
            }

            // 3. Asiento compuesto atómico (VEN-NIF + ajuste redondeo 0,01 Bs)
            var conceptoAsiento = $"LIQUIDACIÓN LOTE CASHEA {numeroLote} · Fact. {compraCashea?.NumeroFactura ?? "-"} ({ordenes.Count} órdenes, T1={t1:0.0000})";
            var asientoRes = await _motor.GenerarAsientoLiquidacionCasheaAsync(
                empresaId,
                cfg,
                banco.CuentaContableId,
                netoBancoBs,
                comBaseBs,
                ivaComBs,
                factoringBs,
                asumeMedicoBs,
                islrBs,
                ivaRetBs,
                reintegroBs,
                cxcHistT0Bs,
                diferencialCxcBs,
                difTercerosBs,
                dto.RegistrarDiferencialTerceros,
                fechaLiq,
                dto.ReferenciaBancaria ?? numeroLote,
                conceptoAsiento,
                usuarioId);

            if (!asientoRes.Generada)
                throw new InvalidOperationException(asientoRes.Advertencia ?? asientoRes.Mensaje);

            if (compraCashea != null) compraCashea.AsientoContableId = asientoRes.AsientoId;
            if (retIslr != null) retIslr.AsientoContableId = asientoRes.AsientoId;
            if (retIva != null) retIva.AsientoContableId = asientoRes.AsientoId;

            // 4. Movimiento Bancario neto
            var montoCuentaBanco = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                ? sumNetoUsd
                : netoBancoBs;
            var movBanco = await _bancos.RegistrarMovimientoAutomaticoAsync(
                empresaId,
                banco.Id,
                banco.CuentaContableId,
                asientoRes.AsientoId,
                fechaLiq,
                "INGRESO",
                "LIQUIDACION_CASHEA",
                dto.ReferenciaBancaria ?? numeroLote,
                conceptoAsiento,
                "CASHEA",
                compraCashea?.Id,
                netoBancoBs,
                t1,
                montoCuentaBanco,
                saveChanges: true);

            // 5. Guardar Lote y cerrar Órdenes / CxC Cashea
            var lote = new LoteLiquidacionCashea
            {
                EmpresaId = empresaId,
                NumeroLote = numeroLote,
                FechaInicioSemana = dto.FechaInicioSemana == default ? ordenes.Min(o => o.FechaEmision).Date : dto.FechaInicioSemana.Date,
                FechaFinSemana = dto.FechaFinSemana == default ? fechaLiq.Date : dto.FechaFinSemana.Date,
                FechaLiquidacion = fechaLiq,
                TasaLiquidacionBCV = t1,
                NumeroFacturaCashea = compraCashea?.NumeroFactura,
                NumeroControlCashea = compraCashea?.NumeroControl,
                SoporteCasaBolsa = dto.SoporteCasaBolsa,
                CuentaBancariaId = banco.Id,
                ReferenciaBancaria = dto.ReferenciaBancaria ?? numeroLote,
                MontoBrutoFinanciadoUSD = Math.Round(sumBrutoUsd, 2),
                MontoComisionTecUSD = Math.Round(sumComUsd, 2),
                MontoIvaComisionUSD = Math.Round(sumIvaUsd, 2),
                MontoDescuentoFactoringUSD = Math.Round(sumFactoringUsd, 2),
                MontoNetoBancarioUSD = Math.Round(sumNetoUsd, 2),
                MontoNetoBancarioBs = netoBancoBs,
                MontoIslrRetenidoBs = islrBs,
                MontoIvaRetenidoBs = ivaRetBs,
                MontoReintegroRetencionesBs = reintegroBs,
                DiferencialCxcBs = diferencialCxcBs,
                DiferencialComisionesBs = Math.Round(difComBs, 2),
                DiferencialTercerosBs = Math.Round(difTercerosBs, 2),
                AjusteRedondeoBs = Math.Round(asientoRes.TotalDebe - (netoBancoBs + comBaseBs + ivaComBs + factoringBs + reintegroBs + (dto.RegistrarDiferencialTerceros && difTercerosBs > 0 ? difTercerosBs : 0m)), 2),
                CompraCasheaId = compraCashea?.Id,
                AsientoCompuestoId = asientoRes.AsientoId,
                MovimientoBancarioId = movBanco?.Id,
                CuentaReintegroId = cxcReintegro?.Id,
                Estado = "LIQUIDADO",
                UsuarioId = usuarioId,
                Detalles = detallesLote
            };
            _context.LotesLiquidacionCashea.Add(lote);
            await _context.SaveChangesAsync();

            var cxcIds = ordenes.Where(o => o.CuentaPorCobrarId.HasValue).Select(o => o.CuentaPorCobrarId!.Value).ToList();
            var cxcs = await _context.CuentasPorCobrar.Where(c => cxcIds.Contains(c.Id)).ToListAsync();

            foreach (var o in ordenes)
            {
                o.Estado = "LIQUIDADA";
                o.MontoPendienteUSD = 0m;
                o.LoteLiquidacionCasheaId = lote.Id;
                o.FechaLiquidacion = fechaLiq;
                o.TasaLiquidacionBCV = t1;
                o.LiberadoParaMedicos = true;
            }
            foreach (var c in cxcs)
            {
                c.SaldoPendienteUSD = 0m;
                c.Estado = "Pagada";
                c.TasaUltimaRevaluacionBCV = t1;
                c.SaldoRevaluadoBs = 0m;
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return lote;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// Revaluación mensual VEN-NIF de todas las órdenes Cashea abiertas a la tasa BCV de cierre.
    /// </summary>
    public async Task<object> RevaluarCierreMesAsync(
        int empresaId,
        DateTime fechaCierre,
        decimal tasaCierreBCV,
        int usuarioId)
    {
        if (tasaCierreBCV <= 0m)
            throw new InvalidOperationException("La tasa BCV de cierre de mes debe ser mayor que cero.");

        var cfg = await EnsureConfigAsync(empresaId);
        var finDia = fechaCierre.Date.AddDays(1);
        var abiertas = await _context.OrdenesCashea
            .Where(o => o.EmpresaId == empresaId
                && o.Estado == "PENDIENTE_LIQUIDAR"
                && o.FechaEmision < finDia)
            .ToListAsync();

        if (abiertas.Count == 0)
            return new { revaluadas = 0, diferencialNetoBs = 0m, mensaje = "No hay órdenes Cashea en tránsito al cierre." };

        decimal diferencialNetoBs = 0m;
        foreach (var o in abiertas)
        {
            var tasaPrevia = o.TasaUltimaRevaluacionBCV ?? o.TasaEmisionBCV;
            var difOrden = Math.Round((o.MontoPendienteUSD * tasaCierreBCV) - (o.MontoPendienteUSD * tasaPrevia), 2, MidpointRounding.AwayFromZero);
            diferencialNetoBs += difOrden;
            o.TasaUltimaRevaluacionBCV = tasaCierreBCV;
            o.FechaUltimaRevaluacion = fechaCierre.Date;
        }

        var cxcIds = abiertas.Where(o => o.CuentaPorCobrarId.HasValue).Select(o => o.CuentaPorCobrarId!.Value).ToList();
        var cxcs = await _context.CuentasPorCobrar.Where(c => cxcIds.Contains(c.Id)).ToListAsync();
        foreach (var c in cxcs)
        {
            c.TasaUltimaRevaluacionBCV = tasaCierreBCV;
            c.SaldoRevaluadoBs = Math.Round(c.SaldoPendienteUSD * tasaCierreBCV, 2, MidpointRounding.AwayFromZero);
        }

        MotorAsientosResponse? asientoRes = null;
        if (Math.Abs(diferencialNetoBs) > 0.005m)
        {
            asientoRes = await _motor.GenerarAsientoRevaluacionCasheaAsync(
                empresaId,
                cfg,
                diferencialNetoBs,
                fechaCierre.Date,
                $"REVALUACIÓN CIERRE MES CASHEA ({abiertas.Count} órdenes a Tasa BCV {tasaCierreBCV:0.0000})",
                usuarioId);
            if (!asientoRes.Generada)
                throw new InvalidOperationException(asientoRes.Advertencia ?? asientoRes.Mensaje);
        }

        await _context.SaveChangesAsync();
        return new
        {
            revaluadas = abiertas.Count,
            tasaCierreBCV,
            diferencialNetoBs = Math.Round(diferencialNetoBs, 2),
            asientoId = asientoRes?.AsientoId,
            numeroComprobante = asientoRes?.NumeroComprobante
        };
    }

    public async Task<object> GetReporteRentabilidadAsync(int empresaId, DateTime? desde, DateTime? hasta)
    {
        var ordenesQ = _context.OrdenesCashea.AsNoTracking().Where(o => o.EmpresaId == empresaId && o.Estado != "CANCELADA");
        var lotesQ = _context.LotesLiquidacionCashea.AsNoTracking().Where(l => l.EmpresaId == empresaId && l.Estado == "LIQUIDADO");
        if (desde.HasValue)
        {
            ordenesQ = ordenesQ.Where(o => o.FechaEmision >= desde.Value.Date);
            lotesQ = lotesQ.Where(l => l.FechaLiquidacion >= desde.Value.Date);
        }
        if (hasta.HasValue)
        {
            var fin = hasta.Value.Date.AddDays(1);
            ordenesQ = ordenesQ.Where(o => o.FechaEmision < fin);
            lotesQ = lotesQ.Where(l => l.FechaLiquidacion < fin);
        }

        var ordenes = await ordenesQ.ToListAsync();
        var lotes = await lotesQ.ToListAsync();
        var reintegrosPendientes = await _context.CuentasPorCobrar
            .AsNoTracking()
            .Where(c => c.EmpresaId == empresaId && c.TipoCartera == "REINTEGRO_RETENCION" && c.Estado == "Pendiente")
            .ToListAsync();

        var totalVentasUSD = ordenes.Sum(o => o.MontoFacturaUSD);
        var totalPropiosUSD = ordenes.Sum(o => o.MontoPropiosUSD);
        var totalComisionesFactoringUSD = lotes.Sum(l => l.MontoComisionTecUSD + l.MontoIvaComisionUSD + l.MontoDescuentoFactoringUSD);
        var liquidadas = ordenes.Where(o => o.Estado == "LIQUIDADA" && o.FechaLiquidacion.HasValue).ToList();
        var diasPromedio = liquidadas.Count > 0
            ? Math.Round(liquidadas.Average(o => (o.FechaLiquidacion!.Value.Date - o.FechaEmision.Date).TotalDays), 1)
            : 0d;

        return new
        {
            cantidadOrdenes = ordenes.Count,
            pendientesLiquidar = ordenes.Count(o => o.Estado == "PENDIENTE_LIQUIDAR"),
            saldoPendienteUSD = Math.Round(ordenes.Where(o => o.Estado == "PENDIENTE_LIQUIDAR").Sum(o => o.MontoPendienteUSD), 2),
            totalVentasCasheaUSD = Math.Round(totalVentasUSD, 2),
            totalInicialUSD = Math.Round(ordenes.Sum(o => o.MontoInicialUSD), 2),
            totalFinanciadoUSD = Math.Round(ordenes.Sum(o => o.MontoFinanciadoUSD), 2),
            totalCostoFinancieroUSD = Math.Round(totalComisionesFactoringUSD, 2),
            costoEfectivoSobreVentaPct = totalVentasUSD > 0m ? Math.Round((totalComisionesFactoringUSD / totalVentasUSD) * 100m, 2) : 0m,
            costoEfectivoSobreMargenPropioPct = totalPropiosUSD > 0m ? Math.Round((totalComisionesFactoringUSD / totalPropiosUSD) * 100m, 2) : 0m,
            diasPromedioLiquidacion = diasPromedio,
            reintegrosPendientesBs = Math.Round(reintegrosPendientes.Sum(r => r.SaldoRevaluadoBs ?? (r.SaldoPendienteUSD * r.TasaOrigenBCV)), 2),
            diferencialCxcAcumuladoBs = Math.Round(lotes.Sum(l => l.DiferencialCxcBs), 2)
        };
    }
}

public class ImportarLoteCasheaDto
{
    public int EmpresaId { get; set; }
    public decimal TasaLiquidacionBCV { get; set; }
    public List<LineaReporteCasheaInput> Lineas { get; set; } = new();
}

public class LineaReporteCasheaInput
{
    public string? NumeroOrdenCashea { get; set; }
    public string? NumeroFactura { get; set; }
    public string? TipoLinea { get; set; }
    public decimal? MontoFinanciadoUSD { get; set; }
    public decimal? MontoComisionTecUSD { get; set; }
    public decimal? MontoIvaComisionUSD { get; set; }
    public decimal? MontoDescuentoFactoringUSD { get; set; }
    public decimal? MontoNetoUSD { get; set; }
    public string? Notas { get; set; }
}

public class LiquidarLoteCasheaDto
{
    public int EmpresaId { get; set; }
    public string? NumeroLote { get; set; }
    public DateTime FechaInicioSemana { get; set; }
    public DateTime FechaFinSemana { get; set; }
    public DateTime FechaLiquidacion { get; set; }
    public decimal TasaLiquidacionBCV { get; set; }
    public int CuentaBancariaId { get; set; }
    public string? ReferenciaBancaria { get; set; }
    public string? NumeroFacturaCashea { get; set; }
    public string? NumeroControlCashea { get; set; }
    public string? SoporteCasaBolsa { get; set; }
    public decimal? MontoNetoBancarioBs { get; set; }
    public bool CompensacionDescontoRetenciones { get; set; } = false;
    public bool RegistrarDiferencialTerceros { get; set; } = false;
    public List<int> OrdenIds { get; set; } = new();
    public List<OverrideLineaLoteCasheaDto>? Lineas { get; set; }
    public List<LineaReporteCasheaInput>? Ajustes { get; set; }
}

public class OverrideLineaLoteCasheaDto
{
    public int OrdenCasheaId { get; set; }
    public decimal? MontoFinanciadoUSD { get; set; }
    public decimal? MontoComisionTecUSD { get; set; }
    public decimal? MontoIvaComisionUSD { get; set; }
    public decimal? MontoDescuentoFactoringUSD { get; set; }
    public decimal? MontoNetoUSD { get; set; }
}
