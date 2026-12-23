#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Motor fiscal único para retenciones de ISLR (Decreto N° 1.808 / Art. 52 LISLR).
/// Separa estrictamente la simulación pura (SimularCalculoAsync) de las actualizaciones
/// transaccionales al acumulador anual en UT para Tarifa N° 2 (PJND).
/// </summary>
public class MotorCalculoIslrService : IMotorCalculoIslrService
{
    private static readonly Regex CodigoSeniatRegex = new("^[0-9]{3}$", RegexOptions.Compiled);

    private readonly TytedContext _context;
    private readonly ConfigService _config;

    public MotorCalculoIslrService(TytedContext context, ConfigService config)
    {
        _context = context;
        _config = config;
    }

    public async Task<CalculoIslrResultado> SimularCalculoAsync(SolicitudCalculoIslr solicitud)
    {
        if (solicitud == null) throw new ArgumentNullException(nameof(solicitud));
        if (solicitud.EmpresaId <= 0)
            throw new InvalidOperationException("EmpresaId es obligatorio para calcular la retención de ISLR.");

        var hoyVen = FechaVenezuelaHelper.HoyVenezuela().ToDateTime(TimeOnly.MinValue);

        // 1. Cargar documentos origen si existen (solo lectura)
        Compra? compra = null;
        if (solicitud.CompraId.HasValue)
        {
            compra = await _context.Compras
                .AsNoTracking()
                .Include(c => c.Proveedor)
                .Include(c => c.Detalles!)
                    .ThenInclude(d => d.Producto)
                .FirstOrDefaultAsync(c => c.Id == solicitud.CompraId.Value && c.EmpresaId == solicitud.EmpresaId);
        }

        Gasto? gasto = null;
        if (solicitud.GastoId.HasValue)
        {
            gasto = await _context.Gastos
                .AsNoTracking()
                .Include(g => g.Proveedor)
                .FirstOrDefaultAsync(g => g.Id == solicitud.GastoId.Value && g.EmpresaId == solicitud.EmpresaId);
        }

        LiquidacionMedico? liquidacion = null;
        if (solicitud.LiquidacionMedicoId.HasValue)
        {
            liquidacion = await _context.LiquidacionesMedicos
                .AsNoTracking()
                .Include(l => l.Medico)
                .FirstOrDefaultAsync(l => l.Id == solicitud.LiquidacionMedicoId.Value && l.EmpresaId == solicitud.EmpresaId);
        }

        Proveedor? proveedor = compra?.Proveedor ?? gasto?.Proveedor;
        if (proveedor == null && solicitud.CodigoProv.HasValue && solicitud.CodigoProv.Value > 0)
        {
            proveedor = await _context.Proveedores
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.EmpresaId == solicitud.EmpresaId && p.CodigoProv == solicitud.CodigoProv.Value);
        }

        Medico? medico = liquidacion?.Medico;
        if (medico == null && solicitud.MedicoId.HasValue && solicitud.MedicoId.Value > 0)
        {
            medico = await _context.Medicos
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.EmpresaId == solicitud.EmpresaId && m.Id == solicitud.MedicoId.Value);
        }

        // Fecha del hecho generador
        var fechaOp = solicitud.FechaOperacion.HasValue && solicitud.FechaOperacion.Value != default
            ? solicitud.FechaOperacion.Value
            : (gasto?.Fecha ?? compra?.FechaCompra ?? liquidacion?.FechaLiquidacion ?? hoyVen);
        if (fechaOp == default) fechaOp = hoyVen;

        // Tasa BCV oficial de la fecha de operación (o override explícito)
        decimal tasaBcv = solicitud.TasaBcvOperacion.HasValue && solicitud.TasaBcvOperacion.Value > 0m
            ? solicitud.TasaBcvOperacion.Value
            : await ResolverTasaBcvPorFechaAsync(solicitud.EmpresaId, fechaOp,
                compra?.TasaDeCambio ?? gasto?.TasaDeCambio ?? liquidacion?.TasaDeCambio ?? 1m);
        if (tasaBcv <= 0m) tasaBcv = 1m;

        // UT vigente en la fecha de operación
        var (utAplicada, _, _) = await _config.GetUnidadTributariaPorFechaAsync(fechaOp);
        if (utAplicada <= 0m) utAplicada = CatalogoIslr.UnidadTributariaDefault;

        // Concepto ISLR seleccionado
        ConceptoOperacional? concepto = null;
        if (solicitud.ConceptoOperacionalId.HasValue && solicitud.ConceptoOperacionalId.Value > 0)
        {
            concepto = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == solicitud.ConceptoOperacionalId.Value && c.EmpresaId == solicitud.EmpresaId);
            if (concepto == null)
                throw new InvalidOperationException("El concepto de retención de ISLR no existe o no pertenece a la empresa.");
            if (concepto.TipoOperacion != "ISLR")
                throw new InvalidOperationException($"El concepto «{concepto.NombreConcepto}» no pertenece al catálogo ISLR (TipoOperacion = {concepto.TipoOperacion}).");
        }

        var rifRaw = solicitud.RifSujeto ?? proveedor?.RIF ?? medico?.Rif ?? string.Empty;
        var rifNorm = IdentificacionFiscalHelper.LimpiarParaComparacion(rifRaw);
        var tipoPersona = CatalogoIslr.NormalizarTipoSujeto(
            concepto?.TipoPersona
            ?? solicitud.TipoPersonaManual
            ?? proveedor?.PersonaISLR
            ?? medico?.TipoPersonaISLR
            ?? "PNR");

        // 2. Validación de exención ISLR (fundaciones sin fines de lucro, entes públicos, bancos locales)
        if (proveedor?.EsExentoIslr == true || medico?.EsExentoIslr == true)
        {
            return new CalculoIslrResultado
            {
                AplicaRetencion = false,
                SuperaMinimo = false,
                DebeEmitirComprobante = false,
                ConceptoAplicadoId = concepto?.Id,
                CodigoInternoAplicado = concepto?.CodigoInterno,
                CodigoSeniat = concepto?.CodigoSeniat,
                CodigoSeniatValido = concepto != null && CodigoSeniatRegex.IsMatch((concepto.CodigoSeniat ?? "").Trim()),
                TipoPersona = tipoPersona,
                FechaOperacion = fechaOp,
                TasaBcvAplicada = tasaBcv,
                UtAplicada = utAplicada,
                MontoRetenidoBs = 0m,
                MontoRetenidoUsd = 0m,
                Motivo = "Sujeto marcado como exento de ISLR"
            };
        }

        // 3. Regla Radioemisoras (PUB-03 / PUB-01 / PJD publicidad → PUB-04 3%)
        bool ajustadoRadio = false;
        if (proveedor?.EsRadioemisora == true && concepto != null && EsConceptoPublicidadGeneral(concepto))
        {
            var pub04 = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == solicitud.EmpresaId
                    && c.TipoOperacion == "ISLR"
                    && c.Activo
                    && c.CodigoInterno == "PUB-04");
            if (pub04 != null)
            {
                concepto = pub04;
                tipoPersona = CatalogoIslr.NormalizarTipoSujeto(pub04.TipoPersona);
            }
            ajustadoRadio = true;
        }

        // 4. Determinar BaseRetenibleNetaBs (discriminación Bienes vs Servicios en facturas mixtas)
        var (montoTotalSinIvaBs, baseServiciosBs, montoExcluidoBienesBs, esFacturaMixta) =
            CalcularBaseDocumentoBs(compra, gasto, liquidacion, tasaBcv);

        decimal baseRetenibleNetaBs;
        if (solicitud.MontoOperacionBs.HasValue && solicitud.MontoOperacionBs.Value > 0m)
        {
            baseRetenibleNetaBs = Round2(solicitud.MontoOperacionBs.Value);
        }
        else if (solicitud.MontoOperacionUsd.HasValue && solicitud.MontoOperacionUsd.Value > 0m)
        {
            baseRetenibleNetaBs = Round2(solicitud.MontoOperacionUsd.Value * tasaBcv);
        }
        else if (compra != null)
        {
            baseRetenibleNetaBs = solicitud.UsarBaseServiciosAutomatica ? baseServiciosBs : montoTotalSinIvaBs;
        }
        else
        {
            baseRetenibleNetaBs = baseServiciosBs;
        }

        baseRetenibleNetaBs = Math.Max(0m, baseRetenibleNetaBs);

        if (baseRetenibleNetaBs <= 0m)
        {
            var msgSinBase = esFacturaMixta && montoExcluidoBienesBs > 0m
                ? "La factura contiene únicamente bienes muebles no sujetos a retención de ISLR"
                : "La base imponible retenible es cero";
            return new CalculoIslrResultado
            {
                AplicaRetencion = false,
                SuperaMinimo = false,
                DebeEmitirComprobante = false,
                AjustadoPorRadioemisora = ajustadoRadio,
                EsFacturaMixta = esFacturaMixta,
                ConceptoAplicadoId = concepto?.Id,
                CodigoInternoAplicado = concepto?.CodigoInterno,
                CodigoSeniat = concepto?.CodigoSeniat,
                CodigoSeniatValido = concepto != null && CodigoSeniatRegex.IsMatch((concepto.CodigoSeniat ?? "").Trim()),
                TipoPersona = tipoPersona,
                FechaOperacion = fechaOp,
                TasaBcvAplicada = tasaBcv,
                UtAplicada = utAplicada,
                MontoTotalSinIvaBs = montoTotalSinIvaBs,
                MontoExcluidoBienesBs = montoExcluidoBienesBs,
                BaseRetenibleNetaBs = 0m,
                Motivo = msgSinBase
            };
        }

        // 5. Cálculo de porcentajes y régimen (Tarifa fija vs. Tarifa 2 PJND)
        decimal pctBase = concepto != null
            ? (concepto.PorcentajeBaseImponible > 0m ? concepto.PorcentajeBaseImponible : 100m)
            : (solicitud.PorcentajeBaseManual is > 0m ? solicitud.PorcentajeBaseManual.Value : 100m);

        decimal baseGravableBs = Round2(baseRetenibleNetaBs * (pctBase / 100m));
        bool esTarifa2 = concepto?.EsTarifa2 == true;
        bool codigoSeniatValido = concepto == null || CodigoSeniatRegex.IsMatch((concepto.CodigoSeniat ?? "").Trim());

        if (!esTarifa2)
        {
            decimal pctRet = ajustadoRadio
                ? 3.00m
                : (concepto?.PorcentajeRetencion ?? solicitud.PorcentajeRetencionManual ?? 0m);
            decimal impBrutoBs = Round2(baseGravableBs * (pctRet / 100m));

            bool aplicaSustraendo = !ajustadoRadio && (concepto != null
                ? (concepto.AplicaSustraendo && tipoPersona == "PNR" && pctRet > 0m)
                : (solicitud.AplicarSustraendoManual && tipoPersona == "PNR" && pctRet > 0m));

            decimal sustraendoBs = 0m;
            if (aplicaSustraendo)
            {
                var factorUt = concepto?.FactorSustraendoUt > 0m
                    ? concepto.FactorSustraendoUt
                    : CatalogoIslr.ObtenerFactorSustraendoUt(pctRet, true, tipoPersona);
                sustraendoBs = Round2(utAplicada * factorUt);
            }

            decimal montoRetBs = Round2(impBrutoBs - sustraendoBs);
            if (montoRetBs <= 0m)
            {
                return new CalculoIslrResultado
                {
                    AplicaRetencion = true,
                    SuperaMinimo = false,
                    DebeEmitirComprobante = false,
                    AjustadoPorRadioemisora = ajustadoRadio,
                    EsFacturaMixta = esFacturaMixta,
                    CodigoSeniatValido = codigoSeniatValido,
                    ConceptoAplicadoId = concepto?.Id,
                    CodigoInternoAplicado = ajustadoRadio ? "PUB-04" : concepto?.CodigoInterno,
                    CodigoSeniat = concepto?.CodigoSeniat,
                    TipoPersona = tipoPersona,
                    FechaOperacion = fechaOp,
                    TasaBcvAplicada = tasaBcv,
                    UtAplicada = utAplicada,
                    MontoTotalSinIvaBs = montoTotalSinIvaBs,
                    MontoExcluidoBienesBs = montoExcluidoBienesBs,
                    BaseRetenibleNetaBs = baseRetenibleNetaBs,
                    PorcentajeBaseImponible = pctBase,
                    BaseGravableBs = baseGravableBs,
                    SustraendoBs = sustraendoBs,
                    PorcentajeAplicado = pctRet,
                    EsTarifa2 = false,
                    MontoRetenidoBs = 0m,
                    MontoRetenidoUsd = 0m,
                    Motivo = "No supera el mínimo exento (UT × 83,3334)"
                };
            }

            return new CalculoIslrResultado
            {
                AplicaRetencion = true,
                SuperaMinimo = true,
                DebeEmitirComprobante = true,
                AjustadoPorRadioemisora = ajustadoRadio,
                EsFacturaMixta = esFacturaMixta,
                CodigoSeniatValido = codigoSeniatValido,
                ConceptoAplicadoId = concepto?.Id,
                CodigoInternoAplicado = ajustadoRadio ? "PUB-04" : concepto?.CodigoInterno,
                CodigoSeniat = concepto?.CodigoSeniat,
                TipoPersona = tipoPersona,
                FechaOperacion = fechaOp,
                TasaBcvAplicada = tasaBcv,
                UtAplicada = utAplicada,
                MontoTotalSinIvaBs = montoTotalSinIvaBs,
                MontoExcluidoBienesBs = montoExcluidoBienesBs,
                BaseRetenibleNetaBs = baseRetenibleNetaBs,
                PorcentajeBaseImponible = pctBase,
                BaseGravableBs = baseGravableBs,
                SustraendoBs = sustraendoBs,
                PorcentajeAplicado = pctRet,
                EsTarifa2 = false,
                MontoRetenidoBs = montoRetBs,
                MontoRetenidoUsd = tasaBcv > 0m ? Math.Round(montoRetBs / tasaBcv, 4, MidpointRounding.AwayFromZero) : montoRetBs,
                Motivo = ajustadoRadio ? "Alícuota reducida del 3% aplicada por proveedor radioemisora (PUB-04)" : null
            };
        }

        // Caso B: Tarifa N° 2 Acumulativa Anual (PJND — Art. 52 LISLR)
        var acumPrev = !string.IsNullOrWhiteSpace(rifNorm)
            ? await _context.AcumuladosTarifa2Islr
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.EmpresaId == solicitud.EmpresaId
                    && a.AnioFiscal == fechaOp.Year
                    && a.RifSujeto == rifNorm)
            : null;

        decimal basePrevUt = acumPrev?.BaseAcumuladaUt ?? 0m;
        decimal impPrevUt = acumPrev?.ImpuestoAcumuladoUt ?? 0m;
        decimal baseOpUt = Round6(baseGravableBs / utAplicada);
        decimal nuevaBaseAcumUt = Round6(basePrevUt + baseOpUt);

        var (tramoPct, nuevoImpAcumUt, tramoNombre) = EvaluarTramoTarifa2(nuevaBaseAcumUt);
        decimal impOpUt = Round6(Math.Max(0m, nuevoImpAcumUt - impPrevUt));
        decimal retenidoTarifa2Bs = Round2(impOpUt * utAplicada);

        return new CalculoIslrResultado
        {
            AplicaRetencion = true,
            SuperaMinimo = retenidoTarifa2Bs > 0m,
            DebeEmitirComprobante = retenidoTarifa2Bs > 0m,
            AjustadoPorRadioemisora = false,
            EsFacturaMixta = esFacturaMixta,
            CodigoSeniatValido = codigoSeniatValido,
            ConceptoAplicadoId = concepto?.Id,
            CodigoInternoAplicado = concepto?.CodigoInterno,
            CodigoSeniat = concepto?.CodigoSeniat,
            TipoPersona = "PJND",
            FechaOperacion = fechaOp,
            TasaBcvAplicada = tasaBcv,
            UtAplicada = utAplicada,
            MontoTotalSinIvaBs = montoTotalSinIvaBs,
            MontoExcluidoBienesBs = montoExcluidoBienesBs,
            BaseRetenibleNetaBs = baseRetenibleNetaBs,
            PorcentajeBaseImponible = pctBase,
            BaseGravableBs = baseGravableBs,
            SustraendoBs = 0m,
            PorcentajeAplicado = tramoPct,
            EsTarifa2 = true,
            TramoTarifa2 = tramoNombre,
            BaseOpUt = baseOpUt,
            BaseAcumuladaUtPrevia = basePrevUt,
            BaseAcumuladaUtResultante = nuevaBaseAcumUt,
            ImpuestoAcumuladoUtPrevio = impPrevUt,
            ImpuestoAcumuladoUtResultante = nuevoImpAcumUt,
            ImpuestoOpUt = impOpUt,
            MontoRetenidoBs = retenidoTarifa2Bs,
            MontoRetenidoUsd = tasaBcv > 0m ? Math.Round(retenidoTarifa2Bs / tasaBcv, 4, MidpointRounding.AwayFromZero) : retenidoTarifa2Bs,
            Motivo = retenidoTarifa2Bs > 0m
                ? $"Tarifa N° 2 PJND ({tramoNombre}: {tramoPct:0}%)"
                : "Tarifa N° 2 calculada en 0,00 Bs."
        };
    }

    public async Task<AcumuladoTarifa2Islr> ActualizarAcumuladoTarifa2Async(
        int empresaId,
        int anioFiscal,
        string rifSujeto,
        decimal baseOpUt,
        decimal impOpUt,
        decimal baseGravableBs,
        decimal retenidoBs)
    {
        var rifNorm = IdentificacionFiscalHelper.LimpiarParaComparacion(rifSujeto);
        if (string.IsNullOrWhiteSpace(rifNorm))
            throw new InvalidOperationException("El RIF del sujeto es obligatorio para actualizar el acumulado Tarifa N° 2.");

        var acum = await _context.AcumuladosTarifa2Islr
            .FirstOrDefaultAsync(a => a.EmpresaId == empresaId && a.AnioFiscal == anioFiscal && a.RifSujeto == rifNorm);

        if (acum == null)
        {
            acum = new AcumuladoTarifa2Islr
            {
                EmpresaId = empresaId,
                AnioFiscal = anioFiscal,
                RifSujeto = rifNorm
            };
            _context.AcumuladosTarifa2Islr.Add(acum);
        }

        acum.BaseAcumuladaUt = Round6(acum.BaseAcumuladaUt + baseOpUt);
        var (_, impRecalcUt, _) = EvaluarTramoTarifa2(acum.BaseAcumuladaUt);
        acum.ImpuestoAcumuladoUt = Round6(Math.Max(acum.ImpuestoAcumuladoUt + impOpUt, impRecalcUt));
        acum.BaseAcumuladaBs = Round2(acum.BaseAcumuladaBs + baseGravableBs);
        acum.RetenidoAcumuladoBs = Round2(acum.RetenidoAcumuladoBs + retenidoBs);
        acum.FechaUltimaActualizacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return acum;
    }

    /// <summary>
    /// Recalcula desde cero el acumulado anual de Tarifa 2 para un sujeto a partir de sus
    /// retenciones Tarifa 2 vigentes restantes del año (garantiza precisión exacta al anular).
    /// </summary>
    public async Task<AcumuladoTarifa2Islr?> RevertirAcumuladoTarifa2Async(
        int empresaId,
        int anioFiscal,
        string rifSujeto)
    {
        var rifNorm = IdentificacionFiscalHelper.LimpiarParaComparacion(rifSujeto);
        if (string.IsNullOrWhiteSpace(rifNorm)) return null;

        var inicioAnio = new DateTime(anioFiscal, 1, 1);
        var finAnio = new DateTime(anioFiscal, 12, 31, 23, 59, 59);

        var vigentes = await _context.RetencionesIslrEmitidas
            .AsNoTracking()
            .Where(r => r.EmpresaId == empresaId
                && r.Estado == "Emitida"
                && r.EsTarifa2
                && r.FechaRetencion >= inicioAnio
                && r.FechaRetencion <= finAnio)
            .OrderBy(r => r.FechaRetencion)
            .ThenBy(r => r.Id)
            .ToListAsync();

        var delSujeto = vigentes
            .Where(r => IdentificacionFiscalHelper.LimpiarParaComparacion(r.ProveedorRif) == rifNorm)
            .ToList();

        var acum = await _context.AcumuladosTarifa2Islr
            .FirstOrDefaultAsync(a => a.EmpresaId == empresaId && a.AnioFiscal == anioFiscal && a.RifSujeto == rifNorm);

        if (delSujeto.Count == 0)
        {
            if (acum != null)
            {
                acum.BaseAcumuladaUt = 0m;
                acum.ImpuestoAcumuladoUt = 0m;
                acum.BaseAcumuladaBs = 0m;
                acum.RetenidoAcumuladoBs = 0m;
                acum.FechaUltimaActualizacion = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }
            return acum;
        }

        if (acum == null)
        {
            acum = new AcumuladoTarifa2Islr
            {
                EmpresaId = empresaId,
                AnioFiscal = anioFiscal,
                RifSujeto = rifNorm
            };
            _context.AcumuladosTarifa2Islr.Add(acum);
        }

        decimal totalBaseUt = 0m;
        decimal totalBaseBs = 0m;
        decimal totalRetBs = 0m;

        foreach (var r in delSujeto)
        {
            var pctBase = r.PorcentajeBaseImponible > 0m ? r.PorcentajeBaseImponible : 100m;
            var baseGravBs = Round2(r.BaseImponibleBs * (pctBase / 100m));
            var utReg = r.UtAplicada > 0m ? r.UtAplicada : CatalogoIslr.UnidadTributariaDefault;
            totalBaseUt = Round6(totalBaseUt + Round6(baseGravBs / utReg));
            totalBaseBs = Round2(totalBaseBs + baseGravBs);
            totalRetBs = Round2(totalRetBs + r.MontoRetenidoBs);
        }

        var (_, impAcumUt, _) = EvaluarTramoTarifa2(totalBaseUt);
        acum.BaseAcumuladaUt = totalBaseUt;
        acum.ImpuestoAcumuladoUt = impAcumUt;
        acum.BaseAcumuladaBs = totalBaseBs;
        acum.RetenidoAcumuladoBs = totalRetBs;
        acum.FechaUltimaActualizacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return acum;
    }

    private async Task<decimal> ResolverTasaBcvPorFechaAsync(int empresaId, DateTime fechaOperacion, decimal fallbackDoc)
    {
        var corte = fechaOperacion.Date.AddDays(1);
        var tasaDb = await _context.TasaDeCambio
            .AsNoTracking()
            .Where(t => t.MonedaOrigen == "USD"
                && t.MonedaDestino == "VES"
                && (t.EmpresaId == empresaId || t.EmpresaId == null)
                && t.FechaVigencia < corte)
            .OrderByDescending(t => t.EmpresaId == empresaId)
            .ThenByDescending(t => t.FechaVigencia)
            .Select(t => t.Tasa)
            .FirstOrDefaultAsync();

        return tasaDb > 0m ? tasaDb : (fallbackDoc > 0m ? fallbackDoc : 1m);
    }

    private static (decimal TotalSinIvaBs, decimal BaseServiciosBs, decimal ExcluidoBienesBs, bool EsMixta)
        CalcularBaseDocumentoBs(Compra? compra, Gasto? gasto, LiquidacionMedico? liq, decimal tasaFallback)
    {
        if (compra != null)
        {
            var tasaDoc = compra.TasaDeCambio > 0m ? compra.TasaDeCambio : tasaFallback;
            var totalSubBs = compra.SubtotalMonedaExt > 0m
                ? Round2(compra.SubtotalMonedaExt)
                : Round2(compra.SubtotalMonedaBase * tasaDoc);

            var detalles = compra.Detalles?.ToList();
            if (detalles != null && detalles.Count > 0)
            {
                decimal serviciosBs = 0m;
                decimal bienesBs = 0m;
                foreach (var d in detalles)
                {
                    var lineaBs = d.SubtotalLineaMonedaExt > 0m
                        ? Round2(d.SubtotalLineaMonedaExt)
                        : Round2(d.SubtotalLineaMonedaBase * tasaDoc);
                    var esServicioRetenible = d.Producto != null &&
                        ((d.Producto.SujetoRetencionIslr == true) ||
                         (d.Producto.SujetoRetencionIslr == null && d.Producto.EsServicio));
                    if (esServicioRetenible)
                        serviciosBs += lineaBs;
                    else
                        bienesBs += lineaBs;
                }

                var subDetalles = Round2(serviciosBs + bienesBs);
                if (subDetalles > 0m)
                {
                    return (subDetalles, Round2(serviciosBs), Round2(bienesBs), bienesBs > 0m && serviciosBs > 0m);
                }
            }

            return (totalSubBs, totalSubBs, 0m, false);
        }

        if (gasto != null)
        {
            var tasaGasto = gasto.TasaDeCambio > 0m ? gasto.TasaDeCambio : tasaFallback;
            var baseGastoBs = gasto.MontoMonedaExt > 0m
                ? Round2(gasto.MontoMonedaExt)
                : Round2(gasto.Monto * tasaGasto);
            return (baseGastoBs, baseGastoBs, 0m, false);
        }

        if (liq != null)
        {
            var netoAntesIslrBs = Math.Max(0m, Round2(liq.TotalBrutoBs - liq.MontoComisionClinicaBs));
            return (netoAntesIslrBs, netoAntesIslrBs, 0m, false);
        }

        return (0m, 0m, 0m, false);
    }

    private static bool EsConceptoPublicidadGeneral(ConceptoOperacional c)
    {
        if (c.CodigoInterno is "PUB-01" or "PUB-02" or "PUB-03") return true;
        if (c.CodigoSeniat is "083" or "084") return true;
        return !string.IsNullOrWhiteSpace(c.NombreConcepto)
            && c.NombreConcepto.Contains("Publicidad", StringComparison.OrdinalIgnoreCase)
            && c.CodigoInterno != "PUB-04";
    }

    private static (decimal TramoPct, decimal ImpuestoAcumUt, string NombreTramo) EvaluarTramoTarifa2(decimal baseAcumUt)
    {
        if (baseAcumUt <= 2000m)
            return (15m, Round6(baseAcumUt * 0.15m), "Hasta 2.000 UT");
        if (baseAcumUt <= 3000m)
            return (22m, Round6((baseAcumUt * 0.22m) - 140m), "De 2.000 a 3.000 UT");
        return (34m, Round6((baseAcumUt * 0.34m) - 500m), "Más de 3.000 UT");
    }

    private static decimal Round2(decimal val) => Math.Round(val, 2, MidpointRounding.AwayFromZero);
    private static decimal Round6(decimal val) => Math.Round(val, 6, MidpointRounding.AwayFromZero);
}
