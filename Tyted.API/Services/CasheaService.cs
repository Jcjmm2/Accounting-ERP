using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;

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
    private readonly EmpresaAccessService? _access;

    public CasheaService(
        TytedContext context,
        MotorAsientosAutomaticos motor,
        BancosService bancos,
        EmpresaAccessService? access = null)
    {
        _context = context;
        _motor = motor;
        _bancos = bancos;
        _access = access;
    }

    /// <summary>
    /// Resuelve en vivo las cuentas SISTEMA de excedente a favor del cliente/paciente
    /// (ANTICIPOS_PACIENTES y REEMBOLSOS_POR_PAGAR) desde ConceptosOperacionales + CuentasContables.
    /// </summary>
    public async Task<List<CuentaSistemaExcedenteDto>> GetCuentasExcedenteClienteAsync(int empresaId)
    {
        var clavesSistema = new[] { "ANTICIPOS_PACIENTES", "REEMBOLSOS_POR_PAGAR" };
        var conceptosSis = await _context.ConceptosOperacionales
            .AsNoTracking()
            .Where(c => c.EmpresaId == empresaId
                && c.TipoOperacion == "SISTEMA"
                && clavesSistema.Contains(c.NombreConcepto))
            .ToListAsync();

        var cuentasEmpresa = await _context.CuentasContables
            .AsNoTracking()
            .Where(c => c.EmpresaId == empresaId)
            .ToListAsync();
        var cuentasPorId = cuentasEmpresa.ToDictionary(c => c.Id);
        var cuentasPorCod = cuentasEmpresa
            .GroupBy(c => (c.CodigoCuenta ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        return clavesSistema.Select(clave =>
        {
            var con = conceptosSis.FirstOrDefault(x =>
                string.Equals(x.NombreConcepto, clave, StringComparison.OrdinalIgnoreCase));
            CuentaContable? cta = null;
            if (con != null)
            {
                if (con.CuentaContableId.HasValue)
                    cuentasPorId.TryGetValue(con.CuentaContableId.Value, out cta);
                if (cta == null && !string.IsNullOrWhiteSpace(con.CuentaContable))
                    cuentasPorCod.TryGetValue(con.CuentaContable.Trim(), out cta);
            }
            return new CuentaSistemaExcedenteDto
            {
                ClaveSistema = clave,
                CuentaContableId = cta?.Id ?? con?.CuentaContableId,
                CodigoCuenta = cta?.CodigoCuenta ?? con?.CuentaContable,
                NombreCuenta = cta?.NombreCuenta,
                Valida = cta != null && cta.Activa && cta.EsMovimiento
            };
        }).ToList();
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
                ComisionSobreVentaTotal = true,
                AplicaIvaComision = true,
                PorcentajeDescuentoFactoring = 4m,
                PorcentajeAsumeClinica = 100m,
                PorcentajeAsumeMedico = 0m,
                ModoProrrateo = "FIJO",
                FechaVigenciaDesde = new DateTime(2026, 1, 1),
                Activo = true
            });
            await _context.SaveChangesAsync();

            _context.PlanesCashea.Add(new PlanCashea
            {
                EmpresaId = empresaId,
                Nombre = "Plan Estándar Cashea (5% Venta Total / 4% Factoring)",
                PorcentajeInicial = 40m,
                PorcentajeFinanciado = 60m,
                PorcentajeComisionTec = 5m,
                ComisionSobreVentaTotal = true,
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
                ? Math.Round((plan.ComisionSobreVentaTotal ? match.MontoFacturaUSD : brutoUsd) * (plan.PorcentajeComisionTec / 100m), 2)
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

    public async Task<LoteLiquidacionCashea> GuardarBorradorAsync(
        int empresaId,
        GuardarBorradorLoteCasheaDto dto,
        int usuarioId)
    {
        var cfg = await EnsureConfigAsync(empresaId);
        var estado = string.Equals(dto.Estado, "CONCILIADO_USUARIO", StringComparison.OrdinalIgnoreCase)
            ? "CONCILIADO_USUARIO"
            : "BORRADOR_EXCEL";

        LoteLiquidacionCashea? lote = null;
        if (dto.LoteId.HasValue && dto.LoteId.Value > 0)
        {
            lote = await _context.LotesLiquidacionCashea
                .Include(l => l.Detalles)
                .FirstOrDefaultAsync(l => l.Id == dto.LoteId.Value && l.EmpresaId == empresaId);
            if (lote != null && lote.Estado != "BORRADOR_EXCEL" && lote.Estado != "CONCILIADO_USUARIO")
                throw new InvalidOperationException("Solo los lotes en estado BORRADOR_EXCEL o CONCILIADO_USUARIO pueden modificarse como borrador.");
        }

        if (lote == null)
        {
            var numLote = string.IsNullOrWhiteSpace(dto.NumeroLote)
                ? $"CASHEA-BORR-{DateTime.Now:yyyyMMddHHmmss}"
                : dto.NumeroLote.Trim();
            lote = new LoteLiquidacionCashea
            {
                EmpresaId = empresaId,
                NumeroLote = numLote,
                FechaLiquidacion = dto.FechaFinPeriodo ?? DateHelper.GetVenezuelaTime(),
                UsuarioId = usuarioId
            };
            _context.LotesLiquidacionCashea.Add(lote);
        }

        lote.FechaInicioPeriodo = dto.FechaInicioPeriodo?.Date;
        lote.FechaFinPeriodo = dto.FechaFinPeriodo?.Date;
        if (dto.FechaInicioPeriodo.HasValue) lote.FechaInicioSemana = dto.FechaInicioPeriodo.Value.Date;
        if (dto.FechaFinPeriodo.HasValue) lote.FechaFinSemana = dto.FechaFinPeriodo.Value.Date;
        lote.Estado = estado;
        lote.PoliticaMomento1Aplicada = cfg.PoliticaMomento1;
        lote.MontoBrutoFinanciadoUSD = Math.Round(dto.MontoBrutoFinanciadoUSD, 2);
        lote.MontoComisionTecUSD = Math.Round(dto.MontoComisionTecUSD, 2);
        lote.MontoIvaComisionUSD = Math.Round(dto.MontoIvaComisionUSD, 2);
        lote.MontoDescuentoFactoringUSD = Math.Round(dto.MontoDescuentoFactoringUSD, 2);
        lote.MontoNetoBancarioUSD = Math.Round(dto.MontoNetoBancarioUSD, 2);
        lote.MontoAjustesCancelacionesUSD = Math.Round(dto.MontoAjustesCancelacionesUSD, 2);
        lote.MontoCuponesUSD = Math.Round(dto.MontoCuponesUSD, 2);
        lote.MontoErroresBancariosUSD = Math.Round(dto.MontoErroresBancariosUSD, 2);

        if (dto.VentasVinculadas != null)
        {
            lote.Detalles.Clear();
            foreach (var v in dto.VentasVinculadas)
            {
                lote.Detalles.Add(new LoteCasheaDetalle
                {
                    OrdenCasheaId = v.OrdenCasheaId,
                    NumeroOrdenCashea = v.NumeroOrdenCashea,
                    TipoLinea = "ORDEN"
                });
            }
        }

        await _context.SaveChangesAsync();
        return lote;
    }

    public async Task<LoteLiquidacionCashea> LiquidarLoteSemanalAsync(
        int empresaId,
        LiquidarLoteCasheaDto dto,
        int usuarioId,
        ClaimsPrincipal? userActual = null)
    {
        if ((dto.OrdenIds == null || dto.OrdenIds.Count == 0)
            && (dto.VentasVinculadas == null || dto.VentasVinculadas.Count == 0))
            throw new InvalidOperationException("Seleccione al menos una orden o venta Cashea para liquidar.");
        if (dto.CuentaBancariaId <= 0)
            throw new InvalidOperationException("Seleccione la cuenta bancaria donde ingresó el depósito neto de Cashea.");
        if (dto.TasaLiquidacionBCV <= 0m)
            throw new InvalidOperationException("La tasa BCV de liquidación (T1) debe ser mayor que cero.");

        var cfg = await EnsureConfigAsync(empresaId);
        bool registrarDiferencialTerceros = dto.RegistrarDiferencialTerceros ?? cfg.RegistrarDiferencialTerceros;
        var t1 = dto.TasaLiquidacionBCV;
        var fechaLiq = dto.FechaLiquidacion == default ? DateHelper.GetVenezuelaTime() : dto.FechaLiquidacion;

        var banco = await _context.CuentasBancarias
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId && b.EmpresaId == empresaId && b.Activa)
            ?? throw new InvalidOperationException("La cuenta bancaria seleccionada no existe o está inactiva.");

        var numeroLote = string.IsNullOrWhiteSpace(dto.NumeroLote)
            ? $"CASHEA-{fechaLiq:yyyyMMdd}-{DateTime.Now:HHmmss}"
            : dto.NumeroLote.Trim();

        if (!dto.LoteBorradorId.HasValue
            && await _context.LotesLiquidacionCashea.AnyAsync(l => l.EmpresaId == empresaId && l.NumeroLote == numeroLote))
            throw new InvalidOperationException($"Ya existe el lote de liquidación Cashea '{numeroLote}'.");

        bool tieneFacturaFiscal = dto.TieneFacturaFiscal ?? !string.IsNullOrWhiteSpace(dto.NumeroFacturaCashea);
        bool tieneCertificadoBursatil = dto.TieneCertificadoBursatil ?? !string.IsNullOrWhiteSpace(dto.SoporteCasaBolsa);

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            // Vincular manualmente ventas que no tenían NumeroOrdenCashea / OrdenCashea en BD
            var idsAcumulados = new List<int>(dto.OrdenIds ?? new List<int>());
            if (dto.VentasVinculadas != null && dto.VentasVinculadas.Count > 0)
            {
                var planDef = await _context.PlanesCashea
                    .AsNoTracking()
                    .Where(p => p.EmpresaId == empresaId && p.Activo)
                    .OrderBy(p => p.Id)
                    .FirstOrDefaultAsync();

                foreach (var link in dto.VentasVinculadas)
                {
                    if (link.OrdenCasheaId.HasValue && link.OrdenCasheaId.Value > 0)
                    {
                        var ordExist = await _context.OrdenesCashea
                            .FirstOrDefaultAsync(o => o.Id == link.OrdenCasheaId.Value && o.EmpresaId == empresaId);
                        if (ordExist != null && !string.IsNullOrWhiteSpace(link.NumeroOrdenCashea)
                            && string.IsNullOrWhiteSpace(ordExist.NumeroOrdenCashea))
                        {
                            ordExist.NumeroOrdenCashea = link.NumeroOrdenCashea.Trim();
                        }
                        if (ordExist != null) idsAcumulados.Add(ordExist.Id);
                    }
                    else if (link.VentaId > 0)
                    {
                        var venta = await _context.Ventas
                            .Include(v => v.Detalles)
                            .FirstOrDefaultAsync(v => v.VentaId == link.VentaId && v.EmpresaId == empresaId && !v.IsAnulada)
                            ?? throw new InvalidOperationException($"La venta #{link.VentaId} no existe o está anulada.");

                        if (!string.IsNullOrWhiteSpace(link.NumeroOrdenCashea))
                            venta.NumeroOrdenCashea = link.NumeroOrdenCashea.Trim();

                        var ordExist = await _context.OrdenesCashea
                            .FirstOrDefaultAsync(o => o.EmpresaId == empresaId && o.VentaId == venta.VentaId);
                        if (ordExist == null)
                        {
                            var inicial = venta.MontoInicialPagadoUSD > 0m ? venta.MontoInicialPagadoUSD : venta.MontoInicialCasheaUSD;
                            var financiado = Math.Max(0m, Math.Round(venta.TotalMonedaBase - inicial, 2));
                            var propios = venta.Detalles.Where(d => !d.EsCuentaDeTerceros).Sum(d => d.TotalLineaMonedaBase);
                            var terceros = venta.Detalles.Where(d => d.EsCuentaDeTerceros).Sum(d => d.TotalLineaMonedaBase);
                            ordExist = new OrdenCashea
                            {
                                EmpresaId = empresaId,
                                VentaId = venta.VentaId,
                                PlanCasheaId = planDef?.Id,
                                NumeroOrdenCashea = string.IsNullOrWhiteSpace(link.NumeroOrdenCashea)
                                    ? $"CSH-{venta.NumeroFactura}"
                                    : link.NumeroOrdenCashea.Trim(),
                                NumeroFactura = venta.NumeroFactura,
                                FechaEmision = venta.FechaVenta,
                                TasaEmisionBCV = venta.TasaDeCambio > 0m ? venta.TasaDeCambio : t1,
                                MontoFacturaUSD = venta.TotalMonedaBase,
                                MontoInicialUSD = inicial,
                                MontoFinanciadoUSD = financiado,
                                MontoPendienteUSD = financiado,
                                MontoPropiosUSD = propios,
                                MontoTercerosUSD = terceros,
                                PorcentajeAsumeClinica = planDef?.PorcentajeAsumeClinica ?? 100m,
                                PorcentajeAsumeMedico = planDef?.PorcentajeAsumeMedico ?? 0m,
                                Estado = "PENDIENTE_LIQUIDAR"
                            };
                            _context.OrdenesCashea.Add(ordExist);
                            await _context.SaveChangesAsync();
                        }
                        idsAcumulados.Add(ordExist.Id);
                    }
                }
            }

            var ids = idsAcumulados.Distinct().ToList();
            var ordenes = await _context.OrdenesCashea
                .Where(o => o.EmpresaId == empresaId && ids.Contains(o.Id))
                .OrderBy(o => o.Id)
                .ToListAsync();

            if (ordenes.Count != ids.Count)
                throw new InvalidOperationException("Una o más órdenes Cashea no pertenecen a esta empresa.");
            if (ordenes.Any(o => o.Estado != "PENDIENTE_LIQUIDAR" && o.Estado != "LIQUIDADA_PARCIAL" && o.Estado != "AJUSTADA"))
                throw new InvalidOperationException("Todas las órdenes del lote deben estar pendientes, liquidadas parcialmente o ajustadas.");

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

            var totalPendienteOrdenesUsd = Math.Round(ordenes.Sum(o => o.MontoPendienteUSD), 2);
            var capitalADesembolsarObjetivoUsd = dto.MontoFinanciadoADesembolsarExcelUSD.HasValue && dto.MontoFinanciadoADesembolsarExcelUSD.Value > 0m
                ? Math.Round(dto.MontoFinanciadoADesembolsarExcelUSD.Value, 2)
                : (dto.MontoBrutoFinanciadoExcelUSD.HasValue && dto.MontoBrutoFinanciadoExcelUSD.Value > 0m
                    ? Math.Round(dto.MontoBrutoFinanciadoExcelUSD.Value, 2)
                    : totalPendienteOrdenesUsd);

            var overrideLineasDict = (dto.Lineas ?? new List<OverrideLineaLoteCasheaDto>())
                .GroupBy(l => l.OrdenCasheaId)
                .ToDictionary(g => g.Key, g => g.First());

            var ordenesOrdenadasParaAsignacion = ordenes
                .OrderBy(o => (overrideLineasDict.TryGetValue(o.Id, out var ov) && (ov.CantidadCuotas ?? 3) > 3) ? 1 : 0)
                .ThenBy(o => o.MontoPendienteUSD)
                .ThenBy(o => o.Id)
                .ToList();

            var capitalPorOrden = new Dictionary<int, decimal>();
            var desembolsoParcialActivo = capitalADesembolsarObjetivoUsd < totalPendienteOrdenesUsd - 0.01m;
            if (!desembolsoParcialActivo)
            {
                foreach (var o in ordenes)
                {
                    overrideLineasDict.TryGetValue(o.Id, out var ov);
                    capitalPorOrden[o.Id] = Math.Round(ov?.MontoFinanciadoUSD ?? o.MontoPendienteUSD, 2);
                }
            }
            else
            {
                decimal restanteDesembolsar = capitalADesembolsarObjetivoUsd;
                foreach (var o in ordenesOrdenadasParaAsignacion)
                {
                    overrideLineasDict.TryGetValue(o.Id, out var ov);
                    var topeLinea = ov?.MontoFinanciadoUSD.HasValue == true && ov.MontoFinanciadoUSD.Value > 0m
                        ? Math.Min(o.MontoPendienteUSD, ov.MontoFinanciadoUSD.Value)
                        : o.MontoPendienteUSD;
                    var asignar = Math.Max(0m, Math.Min(restanteDesembolsar, Math.Round(topeLinea, 2)));
                    capitalPorOrden[o.Id] = asignar;
                    restanteDesembolsar = Math.Round(restanteDesembolsar - asignar, 2);
                }
            }

            decimal sumBrutoUsd = 0m, sumComUsd = 0m, sumIvaUsd = 0m, sumFactoringUsd = 0m, sumNetoUsd = 0m;
            decimal cxcHistT0Bs = 0m, cxcValorT1Bs = 0m, difComBs = 0m, difTercerosBs = 0m, asumeMedicoBs = 0m;
            var detallesLote = new List<LoteCasheaDetalle>();

            foreach (var o in ordenes)
            {
                overrideLineasDict.TryGetValue(o.Id, out var overrideLinea);
                PlanCashea? plan = o.PlanCasheaId.HasValue && planes.TryGetValue(o.PlanCasheaId.Value, out var pFound)
                    ? pFound : null;

                var brutoUsd = capitalPorOrden.TryGetValue(o.Id, out var capAsig) ? capAsig : Math.Round(o.MontoPendienteUSD, 2);
                var baseComOrden = plan != null && !plan.ComisionSobreVentaTotal ? brutoUsd : o.MontoFacturaUSD;
                var comUsd = Math.Round(overrideLinea?.MontoComisionTecUSD
                    ?? (plan != null ? baseComOrden * (plan.PorcentajeComisionTec / 100m) : 0m), 2);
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
                var propOrden = o.MontoFinanciadoUSD > 0m ? Math.Min(1m, brutoUsd / o.MontoFinanciadoUSD) : 1m;
                difTercerosBs += Math.Round(o.MontoTercerosUSD * propOrden * (t1 - o.TasaEmisionBCV), 2, MidpointRounding.AwayFromZero);

                if (o.PorcentajeAsumeMedico > 0m)
                {
                    var gastoOrdenBs = Math.Round((comUsd + factUsd) * t1, 2, MidpointRounding.AwayFromZero);
                    asumeMedicoBs += Math.Round(gastoOrdenBs * (o.PorcentajeAsumeMedico / 100m), 2, MidpointRounding.AwayFromZero);
                }

                var notaBase = brutoUsd < o.MontoPendienteUSD - 0.005m
                    ? $"Desembolso parcial (${brutoUsd:0.00} de ${o.MontoPendienteUSD:0.00} USD)"
                    : null;
                var notaVinculo = !string.IsNullOrWhiteSpace(overrideLinea?.NumeroOrdenExcelVinculada)
                    && !string.Equals(overrideLinea.NumeroOrdenExcelVinculada.Trim(), o.NumeroOrdenCashea, StringComparison.OrdinalIgnoreCase)
                    ? $"Orden Excel: {overrideLinea.NumeroOrdenExcelVinculada.Trim()}"
                    : null;
                var notaFinal = string.Join(" · ", new[] { notaBase, notaVinculo }.Where(s => !string.IsNullOrWhiteSpace(s)));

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
                    DiferencialCxcBs = difOrdenCxc,
                    Notas = string.IsNullOrWhiteSpace(notaFinal) ? null : (notaFinal.Length > 250 ? notaFinal[..250] : notaFinal)
                });
            }

            // Si el frontend envía totales exactos validados del Excel (flujo 3 momentos), prevalecen para el asiento
            // sin contaminar con ceros si algún campo no vino presente en un reporte antiguo.
            if (dto.MontoFinanciadoADesembolsarExcelUSD.HasValue && dto.MontoFinanciadoADesembolsarExcelUSD.Value > 0m)
                sumBrutoUsd = Math.Round(dto.MontoFinanciadoADesembolsarExcelUSD.Value, 2);
            else if (dto.MontoBrutoFinanciadoExcelUSD.HasValue && dto.MontoBrutoFinanciadoExcelUSD.Value > 0m && !desembolsoParcialActivo)
                sumBrutoUsd = Math.Round(dto.MontoBrutoFinanciadoExcelUSD.Value, 2);

            if (dto.MontoComisionTecExcelUSD.HasValue && dto.MontoComisionTecExcelUSD.Value > 0m)
                sumComUsd = Math.Round(dto.MontoComisionTecExcelUSD.Value, 2);
            if (dto.MontoIvaExcelUSD.HasValue && (dto.MontoIvaExcelUSD.Value > 0m || (dto.MontoComisionTecExcelUSD ?? 0m) > 0m))
                sumIvaUsd = Math.Round(dto.MontoIvaExcelUSD.Value, 2);
            if (dto.MontoFactoringExcelUSD.HasValue && dto.MontoFactoringExcelUSD.Value > 0m)
                sumFactoringUsd = Math.Round(dto.MontoFactoringExcelUSD.Value, 2);

            var provRetIvaUsd = 0m;
            var provRetIslrUsd = 0m;
            if (dto.CompensacionDescontoRetenciones)
            {
                provRetIvaUsd = dto.MontoRetIvaExcelUSD.HasValue && dto.MontoRetIvaExcelUSD.Value > 0m
                    ? Math.Round(dto.MontoRetIvaExcelUSD.Value, 2)
                    : (cfg.AplicaRetencionIva ? Math.Round(sumIvaUsd * (cfg.PorcentajeRetencionIva / 100m), 2) : 0m);
                provRetIslrUsd = dto.MontoRetIslrExcelUSD.HasValue && dto.MontoRetIslrExcelUSD.Value > 0m
                    ? Math.Round(dto.MontoRetIslrExcelUSD.Value, 2)
                    : Math.Round(sumComUsd * (cfg.PorcentajeIslrComision / 100m), 2);
            }

            if (dto.MontoNetoBancarioExcelUSD.HasValue && dto.MontoNetoBancarioExcelUSD.Value > 0m)
            {
                sumNetoUsd = Math.Round(dto.MontoNetoBancarioExcelUSD.Value, 2);
                if ((!dto.MontoFactoringExcelUSD.HasValue || dto.MontoFactoringExcelUSD.Value <= 0m) && sumFactoringUsd <= 0m)
                {
                    var factoringImplicitoUsd = Math.Round(
                        sumBrutoUsd + provRetIvaUsd + provRetIslrUsd - sumNetoUsd - sumComUsd - sumIvaUsd, 2);
                    if (factoringImplicitoUsd > 0.005m)
                        sumFactoringUsd = factoringImplicitoUsd;
                }
            }
            else
            {
                sumNetoUsd = Math.Round(
                    sumBrutoUsd - sumComUsd - sumIvaUsd - sumFactoringUsd + provRetIvaUsd + provRetIslrUsd, 2);
            }

            var comBaseBs = Math.Round(sumComUsd * t1, 2, MidpointRounding.AwayFromZero);
            var ivaComBs = Math.Round(sumIvaUsd * t1, 2, MidpointRounding.AwayFromZero);
            var factoringBs = Math.Round(sumFactoringUsd * t1, 2, MidpointRounding.AwayFromZero);
            var esperadoBancoBs = Math.Round(sumNetoUsd * t1, 2, MidpointRounding.AwayFromZero);
            if (dto.MontoNetoBancarioBs.HasValue && dto.MontoNetoBancarioBs.Value > 0m)
            {
                var reportadoBs = Math.Round(dto.MontoNetoBancarioBs.Value, 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(reportadoBs - esperadoBancoBs) > 0.05m)
                    throw new InvalidOperationException($"El abono bancario reportado ({reportadoBs:N2} Bs.) no coincide con Neto USD × T1 ({esperadoBancoBs:N2} Bs.).");
            }
            var netoBancoBs = dto.MontoNetoBancarioBs.HasValue && dto.MontoNetoBancarioBs.Value > 0m
                ? Math.Round(dto.MontoNetoBancarioBs.Value, 2, MidpointRounding.AwayFromZero)
                : esperadoBancoBs;
            var diferencialCxcBs = Math.Round(cxcValorT1Bs - cxcHistT0Bs, 2, MidpointRounding.AwayFromZero);

            // Candado contra falsos anticipos: no permitir excedente si aún faltan órdenes del Excel por conciliar
            int totalOrdenesSeleccionadas = ids.Count;
            bool faltanOrdenesExcel = dto.CantidadOrdenesExcel.HasValue
                && dto.CantidadOrdenesExcel.Value > 0
                && totalOrdenesSeleccionadas < dto.CantidadOrdenesExcel.Value;

            if (faltanOrdenesExcel && dto.ExcedenteCliente != null)
            {
                throw new InvalidOperationException(
                    $"No puede registrar un Saldo a Favor / Anticipo mientras falten órdenes del Excel por conciliar (seleccionó {totalOrdenesSeleccionadas} de {dto.CantidadOrdenesExcel!.Value} órdenes). Vincule todas las órdenes correspondientes primero.");
            }

            // Detección y validación estricta de cobro en exceso / saldo a favor del cliente
            bool hayExcedenteCliente = capitalADesembolsarObjetivoUsd > totalPendienteOrdenesUsd + 0.05m;
            decimal excedenteUsd = 0m;
            decimal excedenteBs = 0m;
            string? destinoExcedente = null;
            string? motivoExcedente = null;
            string? supervisorExcedente = null;
            CuentaContable? ctaExcedente = null;
            string? referenciaExcedente = null;

            if (hayExcedenteCliente)
            {
                excedenteUsd = Math.Round(capitalADesembolsarObjetivoUsd - totalPendienteOrdenesUsd, 2, MidpointRounding.AwayFromZero);
                excedenteBs = Math.Round(excedenteUsd * t1, 2, MidpointRounding.AwayFromZero);

                if (dto.ExcedenteCliente == null)
                {
                    if (faltanOrdenesExcel)
                    {
                        int faltantes = dto.CantidadOrdenesExcel!.Value - totalOrdenesSeleccionadas;
                        throw new InvalidOperationException(string.Create(
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"Faltan {faltantes} de {dto.CantidadOrdenesExcel.Value} orden(es) del Excel por vincular (${totalPendienteOrdenesUsd:0.00} USD seleccionados en ERP vs ${capitalADesembolsarObjetivoUsd:0.00} USD en Excel). Seleccione todas las órdenes del Excel primero."));
                    }

                    throw new InvalidOperationException(string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"Cobro en exceso detectado: Cashea desembolsa ${capitalADesembolsarObjetivoUsd:0.00} USD sobre ${totalPendienteOrdenesUsd:0.00} USD seleccionados en ERP (excedente ${excedenteUsd:0.00} USD). Como ya vinculó todas las órdenes del Excel, puede activar la opción excepcional de Saldo a Favor / Anticipo del cliente."));
                }

                if (string.IsNullOrWhiteSpace(dto.ExcedenteCliente.Motivo)
                    || dto.ExcedenteCliente.Distribucion == null
                    || dto.ExcedenteCliente.Distribucion.Count == 0)
                {
                    throw new InvalidOperationException(string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"Cobro en exceso detectado: Cashea desembolsa ${capitalADesembolsarObjetivoUsd:0.00} USD sobre ${totalPendienteOrdenesUsd:0.00} USD seleccionados en ERP (excedente ${excedenteUsd:0.00} USD). Defina beneficiario, motivo y destino del saldo a favor."));
                }

                var sumaDist = Math.Round(dto.ExcedenteCliente.Distribucion.Sum(d => Math.Round(d.MontoUSD, 2)), 2);
                if (dto.ExcedenteCliente.Distribucion.Any(d => d.MontoUSD <= 0m)
                    || Math.Abs(sumaDist - excedenteUsd) > 0.01m)
                {
                    throw new InvalidOperationException(string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"La distribución del excedente (${sumaDist:0.00} USD) debe ser positiva por línea y sumar exactamente ${excedenteUsd:0.00} USD."));
                }

                var ventaIdsLote = ordenes.Select(o => o.VentaId).ToHashSet();
                var ordenIdsLote = ordenes.Select(o => o.Id).ToHashSet();
                foreach (var dist in dto.ExcedenteCliente.Distribucion)
                {
                    var pertenece = (dist.VentaId > 0 && ventaIdsLote.Contains(dist.VentaId))
                        || (dist.OrdenCasheaId.HasValue && ordenIdsLote.Contains(dist.OrdenCasheaId.Value));
                    if (!pertenece)
                        throw new InvalidOperationException($"La factura/orden de distribución (VentaId={dist.VentaId}) no pertenece a las órdenes seleccionadas en el lote.");
                }

                destinoExcedente = string.IsNullOrWhiteSpace(dto.ExcedenteCliente.DestinoExcedente)
                    ? "ANTICIPO_PACIENTE"
                    : dto.ExcedenteCliente.DestinoExcedente.Trim().ToUpperInvariant();
                if (destinoExcedente != "ANTICIPO_PACIENTE" && destinoExcedente != "REEMBOLSO_POR_PAGAR")
                    throw new InvalidOperationException("DestinoExcedente inválido. Use ANTICIPOS_PACIENTES (ANTICIPO_PACIENTE) o REEMBOLSO_POR_PAGAR.");

                motivoExcedente = dto.ExcedenteCliente.Motivo.Trim();
                if (motivoExcedente.Length > 500) motivoExcedente = motivoExcedente[..500];

                var accessSvc = _access ?? new EmpresaAccessService(_context);
                var principalEval = userActual;
                if (principalEval == null)
                {
                    var usrDb = await _context.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == usuarioId);
                    var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, usuarioId.ToString()) };
                    if (usrDb != null)
                    {
                        claims.Add(new Claim(ClaimTypes.Name, usrDb.Username));
                        if (!string.IsNullOrWhiteSpace(usrDb.Rol))
                            claims.Add(new Claim(ClaimTypes.Role, usrDb.Rol));
                    }
                    principalEval = new ClaimsPrincipal(new ClaimsIdentity(claims, "Internal"));
                }

                supervisorExcedente = await SupervisorAuthHelper.ValidarAutorizacionSupervisorAsync(
                    _context,
                    accessSvc,
                    empresaId,
                    principalEval,
                    dto.ExcedenteCliente.ClaveSupervisor,
                    dto.ExcedenteCliente.UsernameSupervisor,
                    "Se requiere autorización de supervisor (AdminEmpresa o AdministradorSistema) para registrar un cobro en exceso en la liquidación Cashea.");

                if (dto.ExcedenteCliente.CuentaContableExcedenteId.HasValue && dto.ExcedenteCliente.CuentaContableExcedenteId.Value > 0)
                {
                    ctaExcedente = await _context.CuentasContables
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.Id == dto.ExcedenteCliente.CuentaContableExcedenteId.Value && c.EmpresaId == empresaId);
                    if (ctaExcedente == null || !ctaExcedente.Activa || !ctaExcedente.EsMovimiento)
                        throw new InvalidOperationException("La cuenta contable seleccionada para el excedente no existe en esta empresa, está inactiva o no es de movimiento.");
                }
                else
                {
                    var claveRequerida = destinoExcedente == "REEMBOLSO_POR_PAGAR"
                        ? "REEMBOLSOS_POR_PAGAR"
                        : "ANTICIPOS_PACIENTES";
                    var conSis = await _context.ConceptosOperacionales
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.EmpresaId == empresaId
                            && c.TipoOperacion == "SISTEMA"
                            && c.NombreConcepto == claveRequerida);
                    if (conSis != null)
                    {
                        if (conSis.CuentaContableId.HasValue)
                            ctaExcedente = await _context.CuentasContables.AsNoTracking()
                                .FirstOrDefaultAsync(c => c.Id == conSis.CuentaContableId.Value && c.EmpresaId == empresaId);
                        if (ctaExcedente == null && !string.IsNullOrWhiteSpace(conSis.CuentaContable))
                            ctaExcedente = await _context.CuentasContables.AsNoTracking()
                                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.CodigoCuenta == conSis.CuentaContable.Trim());
                    }
                    if (ctaExcedente == null || !ctaExcedente.Activa || !ctaExcedente.EsMovimiento)
                        throw new InvalidOperationException($"Configure una cuenta contable válida (activa y de movimiento) para '{claveRequerida}' en Conceptos → ⚙️ SISTEMA, o seleccione una cuenta desde el Plan de Cuentas.");
                }

                var primerDist = dto.ExcedenteCliente.Distribucion[0];
                var ordRef = ordenes.FirstOrDefault(o => o.VentaId == primerDist.VentaId || (primerDist.OrdenCasheaId.HasValue && o.Id == primerDist.OrdenCasheaId.Value));
                var benId = primerDist.PacienteId ?? primerDist.ClienteId;
                referenciaExcedente = $"EXCEDENTE Lote {numeroLote} · Fact. {ordRef?.NumeroFactura ?? $"#{primerDist.VentaId}"} · Cli #{benId?.ToString() ?? "-"}";
            }

            // =========================================================================
            // RUTA A: FLUJO DESACOPLADO (Momento 1 pendiente de Factura Fiscal / Cert.)
            // =========================================================================
            if (!tieneFacturaFiscal || !tieneCertificadoBursatil)
            {
                decimal provRetIvaBs = dto.CompensacionDescontoRetenciones
                    ? (dto.MontoRetIvaExcelUSD.HasValue && dto.MontoRetIvaExcelUSD.Value > 0m
                        ? Math.Round(dto.MontoRetIvaExcelUSD.Value * t1, 2, MidpointRounding.AwayFromZero)
                        : (cfg.AplicaRetencionIva ? Math.Round(ivaComBs * (cfg.PorcentajeRetencionIva / 100m), 2, MidpointRounding.AwayFromZero) : 0m))
                    : 0m;
                decimal provRetIslrBs = dto.CompensacionDescontoRetenciones
                    ? (dto.MontoRetIslrExcelUSD.HasValue && dto.MontoRetIslrExcelUSD.Value > 0m
                        ? Math.Round(dto.MontoRetIslrExcelUSD.Value * t1, 2, MidpointRounding.AwayFromZero)
                        : Math.Round(comBaseBs * (cfg.PorcentajeIslrComision / 100m), 2, MidpointRounding.AwayFromZero))
                    : 0m;

                // Garantizar Base + IVA = Total Anticipado
                var anticipoComisionTotalBs = Math.Round((sumComUsd + sumIvaUsd) * t1, 2, MidpointRounding.AwayFromZero);
                var ivaAnticipoAjustadoBs = Math.Round(anticipoComisionTotalBs - comBaseBs, 2, MidpointRounding.AwayFromZero);

                Compra? compraMomento1 = null;
                RetencionIslrEmitida? retIslrM1 = null;
                RetencionIvaEmitida? retIvaM1 = null;
                if (tieneFacturaFiscal && sumComUsd > 0m && cfg.ProveedorCasheaId.HasValue)
                {
                    var retIvaCompraBs = dto.MontoRetIvaExcelUSD.HasValue && dto.MontoRetIvaExcelUSD.Value > 0m
                        ? Math.Round(dto.MontoRetIvaExcelUSD.Value * t1, 2, MidpointRounding.AwayFromZero)
                        : (cfg.AplicaRetencionIva ? Math.Round(ivaAnticipoAjustadoBs * (cfg.PorcentajeRetencionIva / 100m), 2, MidpointRounding.AwayFromZero) : 0m);
                    var retIslrCompraBs = dto.MontoRetIslrExcelUSD.HasValue && dto.MontoRetIslrExcelUSD.Value > 0m
                        ? Math.Round(dto.MontoRetIslrExcelUSD.Value * t1, 2, MidpointRounding.AwayFromZero)
                        : Math.Round(comBaseBs * (cfg.PorcentajeIslrComision / 100m), 2, MidpointRounding.AwayFromZero);

                    (compraMomento1, retIslrM1, retIvaM1) = await RegistrarFacturaCompraYRetencionesAsync(
                        empresaId, cfg, fechaLiq, t1,
                        string.IsNullOrWhiteSpace(dto.NumeroFacturaCashea) ? $"FAC-{numeroLote}" : dto.NumeroFacturaCashea.Trim(),
                        string.IsNullOrWhiteSpace(dto.NumeroControlCashea) ? "SNAT/2024/000102" : dto.NumeroControlCashea.Trim(),
                        comBaseBs, ivaAnticipoAjustadoBs, retIvaCompraBs, retIslrCompraBs);
                }

                var conceptoM1 = $"MOMENTO 1 CASHEA {numeroLote} ({ordenes.Count} órdenes, T1={t1:0.0000})";
                var asientoM1 = await _motor.GenerarAsientoMomento1CasheaAsync(
                    empresaId, cfg, banco.CuentaContableId,
                    netoBancoBs, comBaseBs, ivaAnticipoAjustadoBs, factoringBs,
                    tieneFacturaFiscal ? 0m : provRetIvaBs,
                    tieneFacturaFiscal ? 0m : provRetIslrBs,
                    cxcHistT0Bs, diferencialCxcBs, difTercerosBs,
                    registrarDiferencialTerceros,
                    tieneFacturaFiscal, tieneCertificadoBursatil,
                    fechaLiq, dto.ReferenciaBancaria ?? numeroLote, conceptoM1, usuarioId,
                    ctaExcedente?.Id, excedenteBs, referenciaExcedente);

                if (!asientoM1.Generada)
                    throw new InvalidOperationException(asientoM1.Advertencia ?? asientoM1.Mensaje);

                if (compraMomento1 != null) compraMomento1.AsientoContableId = asientoM1.AsientoId;
                if (retIslrM1 != null) retIslrM1.AsientoContableId = asientoM1.AsientoId;
                if (retIvaM1 != null) retIvaM1.AsientoContableId = asientoM1.AsientoId;

                var montoCuentaBancoM1 = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                    ? sumNetoUsd : netoBancoBs;
                var movBancoM1 = await _bancos.RegistrarMovimientoAutomaticoAsync(
                    empresaId, banco.Id, banco.CuentaContableId, asientoM1.AsientoId,
                    fechaLiq, "INGRESO", "LIQUIDACION_CASHEA",
                    dto.ReferenciaBancaria ?? numeroLote, conceptoM1,
                    "CASHEA", compraMomento1?.Id, netoBancoBs, t1, montoCuentaBancoM1, saveChanges: true);

                var loteM1 = await PersistirOActualizarLoteAsync(
                    empresaId, dto, numeroLote, fechaLiq, t1, banco.Id,
                    ordenes, detallesLote,
                    sumBrutoUsd, sumComUsd, sumIvaUsd, sumFactoringUsd, sumNetoUsd, netoBancoBs,
                    diferencialCxcBs, difComBs, difTercerosBs,
                    tieneFacturaFiscal, tieneCertificadoBursatil, cfg.PoliticaMomento1,
                    tieneFacturaFiscal ? 0m : anticipoComisionTotalBs,
                    tieneCertificadoBursatil ? 0m : factoringBs,
                    tieneFacturaFiscal ? 0m : provRetIvaBs,
                    tieneFacturaFiscal ? 0m : provRetIslrBs,
                    compraMomento1, retIslrM1, retIvaM1,
                    asientoM1.AsientoId, movBancoM1?.Id, null,
                    estado: (tieneFacturaFiscal && tieneCertificadoBursatil) ? "CERRADO_FISCAL" : "LIQUIDADO_PENDIENTE_FISCAL",
                    usuarioId: usuarioId);

                await RegistrarExcedenteYAnticiposAsync(
                    empresaId, loteM1, ordenes, banco.Id, fechaLiq, t1, asientoM1.AsientoId,
                    hayExcedenteCliente, excedenteUsd, excedenteBs, destinoExcedente,
                    motivoExcedente, supervisorExcedente, dto.ExcedenteCliente);

                await CerrarOrdenesYCxCAsync(ordenes, capitalPorOrden, loteM1.Id, fechaLiq, t1);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return loteM1;
            }

            // =========================================================================
            // RUTA B: DEFINITIVA (TieneFacturaFiscal == true && TieneCertificadoBursatil == true)
            // =========================================================================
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

            var conceptoAsiento = $"LIQUIDACIÓN LOTE CASHEA {numeroLote} · Fact. {compraCashea?.NumeroFactura ?? "-"} ({ordenes.Count} órdenes, T1={t1:0.0000})";
            var asientoRes = await _motor.GenerarAsientoLiquidacionCasheaAsync(
                empresaId, cfg, banco.CuentaContableId,
                netoBancoBs, comBaseBs, ivaComBs, factoringBs, asumeMedicoBs,
                islrBs, ivaRetBs, reintegroBs, cxcHistT0Bs, diferencialCxcBs, difTercerosBs,
                registrarDiferencialTerceros, fechaLiq, dto.ReferenciaBancaria ?? numeroLote,
                conceptoAsiento, usuarioId,
                ctaExcedente?.Id, excedenteBs, referenciaExcedente);

            if (!asientoRes.Generada)
                throw new InvalidOperationException(asientoRes.Advertencia ?? asientoRes.Mensaje);

            if (compraCashea != null) compraCashea.AsientoContableId = asientoRes.AsientoId;
            if (retIslr != null) retIslr.AsientoContableId = asientoRes.AsientoId;
            if (retIva != null) retIva.AsientoContableId = asientoRes.AsientoId;

            var montoCuentaBanco = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                ? sumNetoUsd : netoBancoBs;
            var movBanco = await _bancos.RegistrarMovimientoAutomaticoAsync(
                empresaId, banco.Id, banco.CuentaContableId, asientoRes.AsientoId,
                fechaLiq, "INGRESO", "LIQUIDACION_CASHEA",
                dto.ReferenciaBancaria ?? numeroLote, conceptoAsiento,
                "CASHEA", compraCashea?.Id, netoBancoBs, t1, montoCuentaBanco, saveChanges: true);

            var lote = await PersistirOActualizarLoteAsync(
                empresaId, dto, numeroLote, fechaLiq, t1, banco.Id,
                ordenes, detallesLote,
                sumBrutoUsd, sumComUsd, sumIvaUsd, sumFactoringUsd, sumNetoUsd, netoBancoBs,
                diferencialCxcBs, difComBs, difTercerosBs,
                tieneFacturaFiscal: true, tieneCertificadoBursatil: true, politicaM1: cfg.PoliticaMomento1,
                anticipoComBs: 0m, anticipoFactBs: 0m, provRetIvaBs: 0m, provRetIslrBs: 0m,
                compraCashea, retIslr, retIva,
                asientoRes.AsientoId, movBanco?.Id, cxcReintegro?.Id,
                estado: "CERRADO_FISCAL", usuarioId: usuarioId);
            lote.AjusteRedondeoBs = Math.Round(asientoRes.TotalDebe - (netoBancoBs + comBaseBs + ivaComBs + factoringBs + reintegroBs + (registrarDiferencialTerceros && difTercerosBs > 0 ? difTercerosBs : 0m)), 2);
            lote.MontoIslrRetenidoBs = islrBs;
            lote.MontoIvaRetenidoBs = ivaRetBs;
            lote.MontoReintegroRetencionesBs = reintegroBs;
            lote.FechaFacturaCashea = fechaLiq;
            lote.TasaFacturaCasheaBCV = t1;
            lote.BaseImponibleFacturaBs = comBaseBs;
            lote.IvaFacturaBs = ivaComBs;
            lote.RetencionIvaSeniatBs = ivaRetBs;
            lote.RetencionIslrSeniatBs = islrBs;
            lote.AsientoCierreFiscalId = asientoRes.AsientoId;
            lote.FechaCertificadoBursatil = fechaLiq;
            lote.AsientoFactoringId = asientoRes.AsientoId;

            await RegistrarExcedenteYAnticiposAsync(
                empresaId, lote, ordenes, banco.Id, fechaLiq, t1, asientoRes.AsientoId,
                hayExcedenteCliente, excedenteUsd, excedenteBs, destinoExcedente,
                motivoExcedente, supervisorExcedente, dto.ExcedenteCliente);

            await CerrarOrdenesYCxCAsync(ordenes, capitalPorOrden, lote.Id, fechaLiq, t1);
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

    private async Task<(Compra Compra, RetencionIslrEmitida? RetIslr, RetencionIvaEmitida? RetIva)> RegistrarFacturaCompraYRetencionesAsync(
        int empresaId,
        CasheaConfigEmpresa cfg,
        DateTime fechaFactura,
        decimal tasa,
        string numeroFactura,
        string numeroControl,
        decimal baseBs,
        decimal ivaBs,
        decimal retIvaBs,
        decimal retIslrBs)
    {
        var periodo = await _context.ResolverPeriodoImputacionAsync(empresaId, null, fechaFactura, "factura Cashea");
        var baseUsd = tasa > 0m ? Math.Round(baseBs / tasa, 2) : 0m;
        var ivaUsd = tasa > 0m ? Math.Round(ivaBs / tasa, 2) : 0m;
        var compra = new Compra
        {
            EmpresaId = empresaId,
            CodigoProv = cfg.ProveedorCasheaId!.Value,
            FechaCompra = fechaFactura.Date,
            FechaRegistroFiscal = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(fechaFactura, periodo),
            PeriodoFiscalId = periodo.Id,
            TipoMoneda = "USD",
            TasaDeCambio = tasa,
            NumeroFactura = numeroFactura,
            NumeroControl = numeroControl,
            TipoTransaccion = "01",
            Origen = "Fiscal",
            EsGastoServicio = true,
            EsCredito = false,
            SubtotalMonedaBase = baseUsd,
            IvaMonedaBase = ivaUsd,
            TotalMonedaBase = Math.Round(baseUsd + ivaUsd, 2),
            SubtotalMonedaExt = Math.Round(baseBs, 2),
            IvaMonedaExt = Math.Round(ivaBs, 2),
            TotalMonedaExt = Math.Round(baseBs + ivaBs, 2)
        };
        _context.Compras.Add(compra);
        await _context.SaveChangesAsync();

        RetencionIslrEmitida? retIslr = null;
        if (retIslrBs > 0.005m)
        {
            var countIslr = await _context.RetencionesIslrEmitidas.CountAsync(r => r.EmpresaId == empresaId);
            retIslr = new RetencionIslrEmitida
            {
                EmpresaId = empresaId,
                CompraId = compra.Id,
                FechaRetencion = fechaFactura.Date,
                NumeroComprobante = $"{fechaFactura:yyyyMM}{(countIslr + 1):D8}",
                ProveedorRif = cfg.RifCashea,
                ProveedorNombre = cfg.RazonSocialCashea,
                NumeroFactura = compra.NumeroFactura ?? string.Empty,
                NumeroControl = compra.NumeroControl,
                BaseImponibleBs = Math.Round(baseBs, 2),
                CodigoConcepto = "002",
                PorcentajeRetencion = cfg.PorcentajeIslrComision,
                MontoRetenidoBs = Math.Round(retIslrBs, 2),
                MontoRetenidoUsd = tasa > 0m ? Math.Round(retIslrBs / tasa, 2) : 0m,
                TasaDeCambio = tasa,
                Estado = "Emitida"
            };
            _context.RetencionesIslrEmitidas.Add(retIslr);
        }

        RetencionIvaEmitida? retIva = null;
        if (retIvaBs > 0.005m)
        {
            var countIva = await _context.RetencionesIvaEmitidas.CountAsync(r => r.EmpresaId == empresaId);
            retIva = new RetencionIvaEmitida
            {
                EmpresaId = empresaId,
                CompraId = compra.Id,
                FechaRetencion = fechaFactura.Date,
                NumeroComprobante = $"{fechaFactura:yyyyMM}{(countIva + 1):D8}",
                ProveedorRif = cfg.RifCashea,
                ProveedorNombre = cfg.RazonSocialCashea,
                NumeroFactura = compra.NumeroFactura ?? string.Empty,
                NumeroControl = compra.NumeroControl,
                MontoFactura = compra.TotalMonedaBase,
                BaseImponible = compra.SubtotalMonedaBase,
                IvaCalculado = compra.IvaMonedaBase,
                PorcentajeRetencion = (int)(cfg.PorcentajeRetencionIva > 0 ? cfg.PorcentajeRetencionIva : 75m),
                MontoRetenido = tasa > 0m ? Math.Round(retIvaBs / tasa, 2) : 0m,
                MontoFacturaBs = compra.TotalMonedaExt,
                BaseImponibleBs = Math.Round(baseBs, 2),
                IvaCalculadoBs = Math.Round(ivaBs, 2),
                MontoRetenidoBs = Math.Round(retIvaBs, 2),
                Estado = "Emitida"
            };
            _context.RetencionesIvaEmitidas.Add(retIva);
        }

        await _context.SaveChangesAsync();
        return (compra, retIslr, retIva);
    }

    private async Task<LoteLiquidacionCashea> PersistirOActualizarLoteAsync(
        int empresaId,
        LiquidarLoteCasheaDto dto,
        string numeroLote,
        DateTime fechaLiq,
        decimal t1,
        int bancoId,
        List<OrdenCashea> ordenes,
        List<LoteCasheaDetalle> detallesLote,
        decimal sumBrutoUsd,
        decimal sumComUsd,
        decimal sumIvaUsd,
        decimal sumFactoringUsd,
        decimal sumNetoUsd,
        decimal netoBancoBs,
        decimal diferencialCxcBs,
        decimal difComBs,
        decimal difTercerosBs,
        bool tieneFacturaFiscal,
        bool tieneCertificadoBursatil,
        string politicaM1,
        decimal anticipoComBs,
        decimal anticipoFactBs,
        decimal provRetIvaBs,
        decimal provRetIslrBs,
        Compra? compra,
        RetencionIslrEmitida? retIslr,
        RetencionIvaEmitida? retIva,
        int asientoId,
        int? movBancoId,
        int? cxcReintegroId,
        string estado,
        int usuarioId)
    {
        LoteLiquidacionCashea? lote = null;
        if (dto.LoteBorradorId.HasValue && dto.LoteBorradorId.Value > 0)
        {
            lote = await _context.LotesLiquidacionCashea
                .Include(l => l.Detalles)
                .FirstOrDefaultAsync(l => l.Id == dto.LoteBorradorId.Value && l.EmpresaId == empresaId);
        }

        if (lote == null)
        {
            lote = new LoteLiquidacionCashea { EmpresaId = empresaId, NumeroLote = numeroLote };
            _context.LotesLiquidacionCashea.Add(lote);
        }
        else
        {
            lote.NumeroLote = numeroLote;
            lote.Detalles.Clear();
        }

        var ini = dto.FechaInicioPeriodo ?? (dto.FechaInicioSemana != default ? dto.FechaInicioSemana : ordenes.Min(o => o.FechaEmision).Date);
        var fin = dto.FechaFinPeriodo ?? (dto.FechaFinSemana != default ? dto.FechaFinSemana : fechaLiq.Date);

        lote.FechaInicioSemana = ini.Date;
        lote.FechaFinSemana = fin.Date;
        lote.FechaInicioPeriodo = ini.Date;
        lote.FechaFinPeriodo = fin.Date;
        lote.FechaLiquidacion = fechaLiq;
        lote.TasaLiquidacionBCV = t1;
        lote.NumeroFacturaCashea = compra?.NumeroFactura ?? dto.NumeroFacturaCashea;
        lote.NumeroControlCashea = compra?.NumeroControl ?? dto.NumeroControlCashea;
        lote.SoporteCasaBolsa = dto.SoporteCasaBolsa;
        lote.CuentaBancariaId = bancoId;
        lote.ReferenciaBancaria = dto.ReferenciaBancaria ?? numeroLote;
        lote.MontoBrutoFinanciadoUSD = Math.Round(sumBrutoUsd, 2);
        lote.MontoFinanciadoADesembolsarUSD = dto.MontoFinanciadoADesembolsarExcelUSD.HasValue && dto.MontoFinanciadoADesembolsarExcelUSD.Value > 0m
            ? Math.Round(dto.MontoFinanciadoADesembolsarExcelUSD.Value, 2)
            : Math.Round(sumBrutoUsd, 2);
        lote.MontoComisionTecUSD = Math.Round(sumComUsd, 2);
        lote.MontoIvaComisionUSD = Math.Round(sumIvaUsd, 2);
        lote.MontoDescuentoFactoringUSD = Math.Round(sumFactoringUsd, 2);
        lote.MontoNetoBancarioUSD = Math.Round(sumNetoUsd, 2);
        lote.MontoNetoBancarioBs = netoBancoBs;
        lote.DiferencialCxcBs = diferencialCxcBs;
        lote.DiferencialComisionesBs = Math.Round(difComBs, 2);
        lote.DiferencialTercerosBs = Math.Round(difTercerosBs, 2);
        lote.CompraCasheaId = compra?.Id;
        lote.AsientoCompuestoId = asientoId;
        lote.MovimientoBancarioId = movBancoId;
        lote.CuentaReintegroId = cxcReintegroId;
        lote.TieneFacturaFiscal = tieneFacturaFiscal;
        lote.TieneCertificadoBursatil = tieneCertificadoBursatil;
        lote.PoliticaMomento1Aplicada = politicaM1;
        lote.MontoAnticipoComisionBs = Math.Round(anticipoComBs, 2);
        lote.MontoAnticipoFactoringBs = Math.Round(anticipoFactBs, 2);
        lote.MontoPasivoProvRetIvaBs = Math.Round(provRetIvaBs, 2);
        lote.MontoPasivoProvRetIslrBs = Math.Round(provRetIslrBs, 2);
        lote.MontoIslrRetenidoBs = retIslr?.MontoRetenidoBs ?? 0m;
        lote.MontoIvaRetenidoBs = retIva?.MontoRetenidoBs ?? 0m;
        lote.MontoAjustesCancelacionesUSD = dto.MontoAjustesCancelacionesUSD ?? 0m;
        lote.MontoCuponesUSD = dto.MontoCuponesUSD ?? 0m;
        lote.MontoErroresBancariosUSD = dto.MontoErroresBancariosUSD ?? 0m;
        lote.Estado = estado;
        lote.UsuarioId = usuarioId;
        foreach (var d in detallesLote) lote.Detalles.Add(d);

        await _context.SaveChangesAsync();
        return lote;
    }

    private async Task RegistrarExcedenteYAnticiposAsync(
        int empresaId,
        LoteLiquidacionCashea lote,
        List<OrdenCashea> ordenes,
        int bancoId,
        DateTime fechaLiq,
        decimal t1,
        int asientoId,
        bool hayExcedenteCliente,
        decimal excedenteUsd,
        decimal excedenteBs,
        string? destinoExcedente,
        string? motivoExcedente,
        string? supervisorExcedente,
        ExcedenteClienteCasheaDto? excedenteDto)
    {
        if (!hayExcedenteCliente || excedenteDto == null)
        {
            lote.TieneIncidenciaExcedente = false;
            lote.MontoExcedenteClienteUSD = 0m;
            lote.MontoExcedenteClienteBs = 0m;
            lote.DestinoExcedenteCliente = null;
            lote.MotivoExcedenteCliente = null;
            lote.SupervisorAutorizadorExcedente = null;
            lote.AnticipoPacienteGeneradoId = null;
            return;
        }

        lote.TieneIncidenciaExcedente = true;
        lote.MontoExcedenteClienteUSD = excedenteUsd;
        lote.MontoExcedenteClienteBs = excedenteBs;
        lote.DestinoExcedenteCliente = destinoExcedente;
        lote.MotivoExcedenteCliente = motivoExcedente;
        lote.SupervisorAutorizadorExcedente = supervisorExcedente;

        if (!string.Equals(destinoExcedente, "ANTICIPO_PACIENTE", StringComparison.OrdinalIgnoreCase))
            return;

        var ventaIds = ordenes.Select(o => o.VentaId).Distinct().ToList();
        var ventasDict = await _context.Ventas
            .AsNoTracking()
            .Where(v => v.EmpresaId == empresaId && ventaIds.Contains(v.VentaId))
            .ToDictionaryAsync(v => v.VentaId);

        var creados = new List<AnticipoPaciente>();
        decimal acumuladoBs = 0m;
        var items = excedenteDto.Distribucion;
        for (int i = 0; i < items.Count; i++)
        {
            var dist = items[i];
            var ord = ordenes.FirstOrDefault(o =>
                (dist.OrdenCasheaId.HasValue && o.Id == dist.OrdenCasheaId.Value)
                || o.VentaId == dist.VentaId);
            Venta? venta = null;
            if (ord != null) ventasDict.TryGetValue(ord.VentaId, out venta);
            else if (dist.VentaId > 0) ventasDict.TryGetValue(dist.VentaId, out venta);

            var beneficiarioId = dist.PacienteId ?? dist.ClienteId ?? venta?.PacienteId ?? venta?.ClienteId ?? 0;
            var existeBeneficiario = beneficiarioId > 0 && await _context.Clientes
                .AsNoTracking()
                .AnyAsync(c => c.Id == beneficiarioId && c.EmpresaId == empresaId);
            if (!existeBeneficiario)
                throw new InvalidOperationException($"El cliente/paciente beneficiario #{beneficiarioId} no pertenece a esta empresa.");

            var dUsd = Math.Round(dist.MontoUSD, 2, MidpointRounding.AwayFromZero);
            var dBs = (i == items.Count - 1)
                ? Math.Round(excedenteBs - acumuladoBs, 2, MidpointRounding.AwayFromZero)
                : Math.Round(dUsd * t1, 2, MidpointRounding.AwayFromZero);
            acumuladoBs += dBs;

            var numFactTxt = venta?.NumeroFactura ?? ord?.NumeroFactura ?? $"#{dist.VentaId}";
            var refTxt = $"EXCEDENTE CASHEA Lote {lote.NumeroLote} / Fact. {numFactTxt}";
            var ordenTxt = !string.IsNullOrWhiteSpace(ord?.NumeroOrdenCashea)
                ? $" [Orden ERP: {ord.NumeroOrdenCashea}]"
                : string.Empty;
            var obsTxt = $"{motivoExcedente}{ordenTxt}";

            var anticipo = new AnticipoPaciente
            {
                EmpresaId = empresaId,
                Fecha = fechaLiq,
                PacienteId = beneficiarioId,
                Usuario = supervisorExcedente,
                Departamento = "CASHEA",
                MetodoPago = "EXCEDENTE_CASHEA",
                CuentaBancariaId = bancoId,
                Referencia = refTxt.Length > 100 ? refTxt[..100] : refTxt,
                MontoUSD = dUsd,
                MontoVES = dBs,
                TasaDeCambio = t1,
                SaldoDisponibleUSD = dUsd,
                SaldoDisponibleVES = dBs,
                Estado = "DISPONIBLE",
                Observacion = obsTxt.Length > 300 ? obsTxt[..300] : obsTxt,
                AsientoContableId = asientoId,
                LoteCasheaOrigenId = lote.Id
            };
            _context.AnticiposPacientes.Add(anticipo);
            creados.Add(anticipo);
        }

        await _context.SaveChangesAsync();
        if (creados.Count == 1)
        {
            lote.AnticipoPacienteGeneradoId = creados[0].Id;
            await _context.SaveChangesAsync();
        }
    }

    private async Task CerrarOrdenesYCxCAsync(
        List<OrdenCashea> ordenes, Dictionary<int, decimal> capitalPorOrden, int loteId, DateTime fechaLiq, decimal t1)
    {
        var cxcIds = ordenes.Where(o => o.CuentaPorCobrarId.HasValue).Select(o => o.CuentaPorCobrarId!.Value).ToList();
        var cxcs = await _context.CuentasPorCobrar.Where(c => cxcIds.Contains(c.Id)).ToListAsync();
        var cxcByOrden = cxcs.ToDictionary(c => c.Id);

        foreach (var o in ordenes)
        {
            var aplicado = capitalPorOrden.TryGetValue(o.Id, out var ap) ? ap : o.MontoPendienteUSD;
            o.MontoPendienteUSD = Math.Max(0m, Math.Round(o.MontoPendienteUSD - aplicado, 2));
            o.LoteLiquidacionCasheaId = loteId;
            o.TasaUltimaRevaluacionBCV = t1;

            if (o.MontoPendienteUSD <= 0.005m)
            {
                o.MontoPendienteUSD = 0m;
                o.Estado = "LIQUIDADA";
                o.FechaLiquidacion = fechaLiq;
                o.TasaLiquidacionBCV = t1;
                o.LiberadoParaMedicos = true;
            }
            else
            {
                o.Estado = "PENDIENTE_LIQUIDAR";
                o.Observaciones = $"Liquidación parcial ${aplicado:0.00} USD en lote #{loteId} (saldo diferido ${o.MontoPendienteUSD:0.00} USD)";
            }

            if (o.CuentaPorCobrarId.HasValue && cxcByOrden.TryGetValue(o.CuentaPorCobrarId.Value, out var c))
            {
                if (o.MontoPendienteUSD <= 0.005m)
                {
                    c.SaldoPendienteUSD = 0m;
                    c.Estado = "Pagada";
                    c.TasaUltimaRevaluacionBCV = t1;
                    c.SaldoRevaluadoBs = 0m;
                }
                else
                {
                    c.SaldoPendienteUSD = o.MontoPendienteUSD;
                    c.Estado = "Parcial";
                    c.TasaUltimaRevaluacionBCV = t1;
                    c.SaldoRevaluadoBs = Math.Round(c.SaldoPendienteUSD * t1, 2);
                }
            }
        }
    }

    /// <summary>
    /// Momento 2 Cashea: Cierre Fiscal de la Factura de Servicios Tecnológicos.
    /// Evalúa la regla estricta AND del umbral (% AND USD); si supera el umbral y
    /// no viene confirmado por el contador, retorna conflicto estructurado (HTTP 409).
    /// </summary>
    public async Task<(LoteLiquidacionCashea? Lote, CerrarFacturaFiscalConflictDto? Conflict)> CerrarFacturaFiscalAsync(
        int empresaId,
        int loteId,
        CerrarFacturaFiscalCasheaDto dto,
        int usuarioId)
    {
        var lote = await _context.LotesLiquidacionCashea
            .Include(l => l.Detalles)
            .Include(l => l.Diferencias)
            .FirstOrDefaultAsync(l => l.Id == loteId && l.EmpresaId == empresaId)
            ?? throw new InvalidOperationException("El lote Cashea no existe en esta empresa.");

        if (lote.Estado != "LIQUIDADO_PENDIENTE_FISCAL")
            throw new InvalidOperationException($"El lote '{lote.NumeroLote}' no está en estado LIQUIDADO_PENDIENTE_FISCAL (estado actual: {lote.Estado}).");
        if (lote.TieneFacturaFiscal)
            throw new InvalidOperationException("Este lote ya posee Factura Fiscal registrada.");
        if (dto.TasaFacturaCasheaBCV <= 0m)
            throw new InvalidOperationException("La tasa BCV de la factura fiscal (T2) debe ser mayor que cero.");
        if (string.IsNullOrWhiteSpace(dto.NumeroFacturaCashea))
            throw new InvalidOperationException("El N° de factura fiscal de Cashea es obligatorio.");

        var cfg = await EnsureConfigAsync(empresaId);

        var baseFactBs = Math.Round(dto.BaseImponibleFacturaBs, 2, MidpointRounding.AwayFromZero);
        var ivaFactBs = Math.Round(dto.IvaFacturaBs, 2, MidpointRounding.AwayFromZero);
        var retIvaSeniatBs = Math.Round(dto.RetencionIvaSeniatBs, 2, MidpointRounding.AwayFromZero);
        var retIslrSeniatBs = Math.Round(dto.RetencionIslrSeniatBs, 2, MidpointRounding.AwayFromZero);
        var totalFactBs = Math.Round(baseFactBs + ivaFactBs, 2, MidpointRounding.AwayFromZero);

        var baseAnticipadaBs = Math.Round(lote.MontoComisionTecUSD * lote.TasaLiquidacionBCV, 2, MidpointRounding.AwayFromZero);
        var ivaAnticipadoBs = Math.Round(lote.MontoAnticipoComisionBs - baseAnticipadaBs, 2, MidpointRounding.AwayFromZero);
        var provRetIvaBs = Math.Round(lote.MontoPasivoProvRetIvaBs, 2);
        var provRetIslrBs = Math.Round(lote.MontoPasivoProvRetIslrBs, 2);

        // Diferencias operacionales (signo > 0 implica crédito HABER; signo < 0 implica cargo DEBE)
        var difBase = Math.Round(baseFactBs - baseAnticipadaBs, 2);
        var difIva = Math.Round(ivaFactBs - ivaAnticipadoBs, 2);
        var difRetIva = Math.Round(provRetIvaBs - retIvaSeniatBs, 2);
        var difRetIslr = Math.Round(provRetIslrBs - retIslrSeniatBs, 2);

        var itemsDif = new List<(string Concepto, decimal SignedBs)>
        {
            ("CASHEA_DIF_CAMBIO_FACTURA", difBase),
            ("CASHEA_DIF_REDONDEO_IVA", difIva),
            ("CASHEA_DIF_RET_IVA", difRetIva),
            ("CASHEA_DIF_RET_ISLR", difRetIslr)
        };

        var desglose = itemsDif
            .Where(x => Math.Abs(x.SignedBs) >= 0.01m)
            .Select(x => new DiferenciaOperacionalEvaluadaDto
            {
                ConceptoCodigo = x.Concepto,
                Naturaleza = x.SignedBs > 0m ? "HABER" : "DEBE",
                MontoBs = Math.Abs(x.SignedBs),
                EquivalenteUSD = Math.Round(Math.Abs(x.SignedBs) / dto.TasaFacturaCasheaBCV, 2)
            })
            .ToList();

        var diferenciaNetaBs = Math.Round(difBase + difIva + difRetIva + difRetIslr, 2);
        var absDifNetaBs = Math.Abs(diferenciaNetaBs);
        var topePorcentajeBs = Math.Round(totalFactBs * (cfg.UmbralDifPorcentaje / 100m), 2, MidpointRounding.AwayFromZero);
        var diferenciaUSD = Math.Round(absDifNetaBs / dto.TasaFacturaCasheaBCV, 2, MidpointRounding.AwayFromZero);
        var difPorcentaje = totalFactBs > 0m ? Math.Round((absDifNetaBs / totalFactBs) * 100m, 2) : 0m;

        var excedePorcentaje = absDifNetaBs > topePorcentajeBs;
        var excedeUsd = diferenciaUSD > cfg.UmbralDifMontoUSD;
        var pasaAutomatico = !excedePorcentaje && !excedeUsd;

        if (!pasaAutomatico && !dto.ConfirmarDiferenciaSuperiorUmbral)
        {
            return (null, new CerrarFacturaFiscalConflictDto
            {
                RequiereConfirmacionContador = true,
                Mensaje = $"La diferencia operacional ({absDifNetaBs:N2} Bs. / ${diferenciaUSD:N2} USD · {difPorcentaje:N2}%) supera el umbral permitido (≤ {cfg.UmbralDifPorcentaje:0.##}% [{topePorcentajeBs:N2} Bs.] Y ≤ ${cfg.UmbralDifMontoUSD:N2} USD). Confirme para contabilizar.",
                TotalFacturaBs = totalFactBs,
                DiferenciaNetaBs = diferenciaNetaBs,
                DiferenciaPorcentaje = difPorcentaje,
                DiferenciaUSD = diferenciaUSD,
                TopePorcentajeCfg = cfg.UmbralDifPorcentaje,
                TopePorcentajeBs = topePorcentajeBs,
                TopeMontoUsdCfg = cfg.UmbralDifMontoUSD,
                ExcedePorcentaje = excedePorcentaje,
                ExcedeMontoUSD = excedeUsd,
                Desglose = desglose
            });
        }

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            Compra? compra = null;
            RetencionIslrEmitida? retIslr = null;
            RetencionIvaEmitida? retIva = null;
            if (cfg.ProveedorCasheaId.HasValue)
            {
                (compra, retIslr, retIva) = await RegistrarFacturaCompraYRetencionesAsync(
                    empresaId, cfg, dto.FechaFacturaCashea, dto.TasaFacturaCasheaBCV,
                    dto.NumeroFacturaCashea.Trim(),
                    string.IsNullOrWhiteSpace(dto.NumeroControlCashea) ? "SNAT/2024/000102" : dto.NumeroControlCashea.Trim(),
                    baseFactBs, ivaFactBs, retIvaSeniatBs, retIslrSeniatBs);
            }

            var lineasAsiento = desglose
                .Select(d => (d.ConceptoCodigo, d.Naturaleza, d.MontoBs))
                .ToList();

            var asientoM2 = await _motor.GenerarAsientoMomento2CasheaAsync(
                empresaId, cfg, lote.PoliticaMomento1Aplicada,
                baseFactBs, ivaFactBs,
                lote.MontoAnticipoComisionBs, baseAnticipadaBs, ivaAnticipadoBs,
                provRetIvaBs, provRetIslrBs,
                retIvaSeniatBs, retIslrSeniatBs,
                lineasAsiento,
                dto.FechaFacturaCashea,
                dto.NumeroFacturaCashea.Trim(),
                $"CIERRE FISCAL CASHEA {lote.NumeroLote} · Fact. {dto.NumeroFacturaCashea.Trim()} (T2={dto.TasaFacturaCasheaBCV:0.0000})",
                usuarioId);

            if (!asientoM2.Generada)
                throw new InvalidOperationException(asientoM2.Advertencia ?? asientoM2.Mensaje);

            if (compra != null) compra.AsientoContableId = asientoM2.AsientoId;
            if (retIslr != null) retIslr.AsientoContableId = asientoM2.AsientoId;
            if (retIva != null) retIva.AsientoContableId = asientoM2.AsientoId;

            lote.TieneFacturaFiscal = true;
            lote.NumeroFacturaCashea = dto.NumeroFacturaCashea.Trim();
            lote.NumeroControlCashea = string.IsNullOrWhiteSpace(dto.NumeroControlCashea) ? "SNAT/2024/000102" : dto.NumeroControlCashea.Trim();
            lote.FechaFacturaCashea = dto.FechaFacturaCashea.Date;
            lote.TasaFacturaCasheaBCV = dto.TasaFacturaCasheaBCV;
            lote.BaseImponibleFacturaBs = baseFactBs;
            lote.IvaFacturaBs = ivaFactBs;
            lote.RetencionIvaSeniatBs = retIvaSeniatBs;
            lote.RetencionIslrSeniatBs = retIslrSeniatBs;
            lote.MontoIvaRetenidoBs = retIvaSeniatBs;
            lote.MontoIslrRetenidoBs = retIslrSeniatBs;
            lote.CompraCasheaId = compra?.Id;
            lote.AsientoCierreFiscalId = asientoM2.AsientoId;
            if (lote.TieneCertificadoBursatil)
                lote.Estado = "CERRADO_FISCAL";

            foreach (var d in desglose)
            {
                lote.Diferencias.Add(new CasheaLoteDiferencia
                {
                    CasheaLoteId = lote.Id,
                    ConceptoCodigo = d.ConceptoCodigo,
                    Naturaleza = d.Naturaleza,
                    MontoBs = d.MontoBs,
                    EquivalenteUSD = d.EquivalenteUSD,
                    SuperoUmbral = !pasaAutomatico,
                    ConfirmadoPorUsuarioId = !pasaAutomatico ? usuarioId : null,
                    FechaRegistro = DateHelper.GetVenezuelaTime()
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return (lote, null);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// Momento 2B Cashea: Cierre del Certificado Bursátil emitido por la Casa de Bolsa.
    /// </summary>
    public async Task<LoteLiquidacionCashea> CerrarFactoringAsync(
        int empresaId,
        int loteId,
        CerrarFactoringCasheaDto dto,
        int usuarioId)
    {
        var lote = await _context.LotesLiquidacionCashea
            .FirstOrDefaultAsync(l => l.Id == loteId && l.EmpresaId == empresaId)
            ?? throw new InvalidOperationException("El lote Cashea no existe en esta empresa.");

        if (lote.TieneCertificadoBursatil)
            throw new InvalidOperationException("Este lote ya posee Certificado Bursátil registrado.");
        if (string.IsNullOrWhiteSpace(dto.SoporteCasaBolsa))
            throw new InvalidOperationException("Indique el N° o referencia del Certificado Bursátil.");

        var cfg = await EnsureConfigAsync(empresaId);
        var fechaCert = dto.FechaCertificadoBursatil == default ? DateHelper.GetVenezuelaTime() : dto.FechaCertificadoBursatil;

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            int? asientoFactoringId = null;
            if (lote.MontoAnticipoFactoringBs > 0.005m)
            {
                var asientoF = await _motor.GenerarAsientoMomento2BCertificadoAsync(
                    empresaId, cfg, lote.MontoAnticipoFactoringBs,
                    fechaCert, dto.SoporteCasaBolsa.Trim(),
                    $"CERTIFICADO BURSÁTIL CASHEA {lote.NumeroLote} · {dto.SoporteCasaBolsa.Trim()}",
                    usuarioId);
                if (!asientoF.Generada)
                    throw new InvalidOperationException(asientoF.Advertencia ?? asientoF.Mensaje);
                asientoFactoringId = asientoF.AsientoId;
            }

            lote.TieneCertificadoBursatil = true;
            lote.SoporteCasaBolsa = dto.SoporteCasaBolsa.Trim();
            lote.FechaCertificadoBursatil = fechaCert.Date;
            lote.AsientoFactoringId = asientoFactoringId;
            if (lote.TieneFacturaFiscal)
                lote.Estado = "CERRADO_FISCAL";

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
        var lotesQ = _context.LotesLiquidacionCashea.AsNoTracking().Where(l => l.EmpresaId == empresaId
            && (l.Estado == "LIQUIDADO" || l.Estado == "LIQUIDADO_PENDIENTE_FISCAL" || l.Estado == "CERRADO_FISCAL"));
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
    public int? LoteBorradorId { get; set; }
    public string? NumeroLote { get; set; }
    public DateTime FechaInicioSemana { get; set; }
    public DateTime FechaFinSemana { get; set; }
    public DateTime? FechaInicioPeriodo { get; set; }
    public DateTime? FechaFinPeriodo { get; set; }
    public DateTime FechaLiquidacion { get; set; }
    public decimal TasaLiquidacionBCV { get; set; }
    public int CuentaBancariaId { get; set; }
    public string? ReferenciaBancaria { get; set; }
    public bool? TieneFacturaFiscal { get; set; }
    public bool? TieneCertificadoBursatil { get; set; }
    public string? NumeroFacturaCashea { get; set; }
    public string? NumeroControlCashea { get; set; }
    public string? SoporteCasaBolsa { get; set; }
    public decimal? MontoNetoBancarioBs { get; set; }
    public decimal? MontoBrutoFinanciadoExcelUSD { get; set; }
    public decimal? MontoFinanciadoADesembolsarExcelUSD { get; set; }
    public decimal? MontoComisionTecExcelUSD { get; set; }
    public decimal? MontoIvaExcelUSD { get; set; }
    public decimal? MontoRetIvaExcelUSD { get; set; }
    public decimal? MontoRetIslrExcelUSD { get; set; }
    public decimal? MontoFactoringExcelUSD { get; set; }
    public decimal? MontoNetoBancarioExcelUSD { get; set; }
    public decimal? MontoAjustesCancelacionesUSD { get; set; }
    public decimal? MontoCuponesUSD { get; set; }
    public decimal? MontoErroresBancariosUSD { get; set; }
    public bool CompensacionDescontoRetenciones { get; set; } = false;
    public bool? RegistrarDiferencialTerceros { get; set; }
    public int? CantidadOrdenesExcel { get; set; }
    public ExcedenteClienteCasheaDto? ExcedenteCliente { get; set; }
    public List<int> OrdenIds { get; set; } = new();
    public List<VinculoVentaManualCasheaDto>? VentasVinculadas { get; set; }
    public List<OverrideLineaLoteCasheaDto>? Lineas { get; set; }
    public List<LineaReporteCasheaInput>? Ajustes { get; set; }
}

public class OverrideLineaLoteCasheaDto
{
    public int OrdenCasheaId { get; set; }
    public string? NumeroOrdenExcelVinculada { get; set; }
    public int? CantidadCuotas { get; set; }
    public decimal? MontoFinanciadoUSD { get; set; }
    public decimal? MontoComisionTecUSD { get; set; }
    public decimal? MontoIvaComisionUSD { get; set; }
    public decimal? MontoDescuentoFactoringUSD { get; set; }
    public decimal? MontoNetoUSD { get; set; }
}
