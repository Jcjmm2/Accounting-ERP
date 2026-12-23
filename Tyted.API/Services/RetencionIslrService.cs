#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

public class ResultadoEmisionRetencionIslr
{
    public bool Emitida { get; set; }
    public RetencionIslrEmitida? Retencion { get; set; }
    public CalculoIslrResultado? Calculo { get; set; }
    public string? Motivo { get; set; }
}

/// <summary>
/// Servicio de Retenciones de ISLR emitidas (Decreto N° 1.808 / LISLR):
/// - Delega la simulación y cálculos al motor fiscal único IMotorCalculoIslrService.
/// - Congela en Bs. base, % aplicado, sustraendo y monto retenido al emitir.
/// - No emite fila ni consume correlativo cuando la operación no supera el mínimo o es exenta.
/// - Protege la atomicidad del acumulador anual Tarifa N° 2 (PJND).
/// </summary>
public class RetencionIslrService
{
    private static readonly Regex CodigoSeniatRegex = new("^[0-9]{3}$", RegexOptions.Compiled);

    private readonly TytedContext _context;
    private readonly MotorAsientosAutomaticos _motor;
    private readonly ConfigService _config;
    private readonly IMotorCalculoIslrService _motorIslr;

    public RetencionIslrService(
        TytedContext context,
        MotorAsientosAutomaticos motor,
        ConfigService config,
        IMotorCalculoIslrService? motorIslr = null)
    {
        _context = context;
        _motor = motor;
        _config = config;
        _motorIslr = motorIslr ?? new MotorCalculoIslrService(context, config);
    }

    public async Task<RetencionIslrEmitida?> GetPorIdAsync(int id)
        => await _context.RetencionesIslrEmitidas.FirstOrDefaultAsync(r => r.Id == id);

    public async Task<List<RetencionIslrEmitida>> GetListAsync(int? empresaId = null, DateTime? fechaInicio = null, DateTime? fechaFin = null)
    {
        var query = _context.RetencionesIslrEmitidas.AsNoTracking().AsQueryable();

        if (empresaId.HasValue)
            query = query.Where(r => r.EmpresaId == empresaId.Value);

        if (fechaInicio.HasValue)
            query = query.Where(r => r.FechaRetencion >= fechaInicio.Value);

        if (fechaFin.HasValue)
            query = query.Where(r => r.FechaRetencion < fechaFin.Value.Date.AddDays(1));

        return await query
            .OrderByDescending(r => r.FechaRetencion)
            .ThenByDescending(r => r.Id)
            .ToListAsync();
    }

    public Task<CalculoIslrResultado> SimularAsync(SolicitudCalculoIslr solicitud)
        => _motorIslr.SimularCalculoAsync(solicitud);

    /// <summary>
    /// Wrapper compatible con invocadores existentes que esperan RetencionIslrEmitida?
    /// (devuelve null si la operación no supera el mínimo o el sujeto es exento).
    /// </summary>
    public async Task<RetencionIslrEmitida?> EmitirAsync(
        int empresaId,
        decimal baseImponible,
        decimal porcentaje,
        decimal tasaDeCambio,
        int? compraId = null,
        int? gastoId = null,
        int? conceptoOperacionalId = null,
        string? proveedorRif = null,
        string? proveedorNombre = null,
        string? numeroFactura = null,
        string? numeroControl = null,
        int? liquidacionMedicoId = null,
        DateTime? fechaOperacion = null,
        bool generarAsientoContable = false,
        int usuarioId = 1)
    {
        var res = await EmitirConResultadoAsync(
            empresaId: empresaId,
            baseImponible: baseImponible,
            porcentaje: porcentaje,
            tasaDeCambio: tasaDeCambio,
            compraId: compraId,
            gastoId: gastoId,
            conceptoOperacionalId: conceptoOperacionalId,
            proveedorRif: proveedorRif,
            proveedorNombre: proveedorNombre,
            numeroFactura: numeroFactura,
            numeroControl: numeroControl,
            liquidacionMedicoId: liquidacionMedicoId,
            fechaOperacion: fechaOperacion,
            generarAsientoContable: generarAsientoContable,
            usuarioId: usuarioId);

        return res.Retencion;
    }

    public async Task<ResultadoEmisionRetencionIslr> EmitirConResultadoAsync(
        int empresaId,
        decimal baseImponible,
        decimal porcentaje,
        decimal tasaDeCambio,
        int? compraId = null,
        int? gastoId = null,
        int? conceptoOperacionalId = null,
        string? proveedorRif = null,
        string? proveedorNombre = null,
        string? numeroFactura = null,
        string? numeroControl = null,
        int? liquidacionMedicoId = null,
        DateTime? fechaOperacion = null,
        bool generarAsientoContable = false,
        int usuarioId = 1)
    {
        var origenesCount = (compraId.HasValue ? 1 : 0) + (gastoId.HasValue ? 1 : 0) + (liquidacionMedicoId.HasValue ? 1 : 0);
        if (origenesCount > 1)
            throw new InvalidOperationException(
                "La retención de ISLR sólo puede asociarse a UN documento de origen (compra, gasto o liquidación médica).");
        if (origenesCount == 0)
            throw new InvalidOperationException(
                "Indique el documento origen de la retención de ISLR (compra, gasto o liquidación médica): no se emiten comprobantes sin documento soporte.");

        ConceptoOperacional? concepto = null;
        if (conceptoOperacionalId.HasValue)
        {
            concepto = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == conceptoOperacionalId.Value && c.EmpresaId == empresaId);
            if (concepto is null)
                throw new InvalidOperationException("El concepto de retención de ISLR no existe o no pertenece a la empresa.");
            if (concepto.TipoOperacion != "ISLR")
                throw new InvalidOperationException(
                    $"El concepto «{concepto.NombreConcepto}» no pertenece al catálogo ISLR (TipoOperacion = {concepto.TipoOperacion}).");

            // Regla obligatoria: bloquear emisión fiscal si falta el Código SENIAT XML de 3 dígitos
            if (string.IsNullOrWhiteSpace(concepto.CodigoSeniat) || !CodigoSeniatRegex.IsMatch(concepto.CodigoSeniat.Trim()))
            {
                var idConcepto = string.IsNullOrWhiteSpace(concepto.CodigoInterno) ? concepto.NombreConcepto : concepto.CodigoInterno;
                throw new InvalidOperationException(
                    $"El concepto {idConcepto} no tiene asignado el Código SENIAT XML de 3 dígitos; configúrelo en Conceptos Operacionales → Retenciones ISLR.");
            }

            if (!concepto.EsTarifa2 && (concepto.PorcentajeRetencion is null or <= 0m))
                throw new InvalidOperationException(
                    $"El concepto «{concepto.NombreConcepto}» no tiene tarifa de retención configurada: edítelo en Conceptos → Retenciones ISLR.");
        }
        else if (porcentaje <= 0m || porcentaje > 100m)
        {
            throw new InvalidOperationException("El porcentaje de retención de ISLR debe estar entre 0 (exclusivo) y 100.");
        }

        var yaEmitida = await _context.RetencionesIslrEmitidas
            .AnyAsync(r => r.Estado == "Emitida"
                && ((compraId.HasValue && r.CompraId == compraId.Value)
                    || (gastoId.HasValue && r.GastoId == gastoId.Value)
                    || (liquidacionMedicoId.HasValue && r.LiquidacionMedicoId == liquidacionMedicoId.Value)));
        if (yaEmitida)
            throw new InvalidOperationException(
                "El documento origen ya tiene un comprobante de retención de ISLR vigente (una sola retención por documento). " +
                "Si la retención anterior fue incorrecta, anúlela primero y luego re-emita.");

        var tasa = tasaDeCambio > 0 ? tasaDeCambio : 1m;
        Compra? compra = null;
        Gasto? gasto = null;
        LiquidacionMedico? liquidacion = null;

        if (compraId.HasValue)
        {
            compra = await _context.Compras
                .AsNoTracking()
                .Include(c => c.Proveedor)
                .FirstOrDefaultAsync(c => c.Id == compraId.Value);

            if (compra is null) throw new InvalidOperationException("La compra origen de la retención de ISLR no existe.");
            if (compra.EmpresaId != empresaId) throw new InvalidOperationException("La compra no pertenece a la empresa activa.");
            if (compra.IsAnulada) throw new InvalidOperationException("No se emiten retenciones de ISLR sobre compras anuladas.");

            var tasaFactura = compra.TasaDeCambio > 0 ? compra.TasaDeCambio : 1m;
            var baseMaxCompra = compra.SubtotalMonedaExt > 0m
                ? compra.SubtotalMonedaExt
                : Math.Round(compra.SubtotalMonedaBase * tasaFactura, 4, MidpointRounding.AwayFromZero);
            // Si la factura fue emitida en divisas (USD) y se retiene al pagar a una tasa BCV posterior mayor,
            // el equivalente en Bs. a la tasa del pago define el tope legal de la base imponible.
            if (string.Equals(compra.TipoMoneda, "USD", StringComparison.OrdinalIgnoreCase)
                && tasa > tasaFactura
                && compra.SubtotalMonedaBase > 0m)
            {
                var baseConTasaPago = Math.Round(compra.SubtotalMonedaBase * tasa, 4, MidpointRounding.AwayFromZero);
                if (baseConTasaPago > baseMaxCompra) baseMaxCompra = baseConTasaPago;
            }
            if (baseImponible > baseMaxCompra + 0.01m)
                throw new InvalidOperationException(
                    $"La base imponible (Bs. {baseImponible:0.00}) excede el subtotal sin IVA de la factura origen (Bs. {baseMaxCompra:0.00}).");
        }

        if (gastoId.HasValue)
        {
            gasto = await _context.Gastos
                .AsNoTracking()
                .Include(g => g.Proveedor)
                .FirstOrDefaultAsync(g => g.Id == gastoId.Value);

            if (gasto is null) throw new InvalidOperationException("El gasto origen de la retención de ISLR no existe.");
            if (gasto.EmpresaId != empresaId) throw new InvalidOperationException("El gasto no pertenece a la empresa activa.");
            if (gasto.IsAnulada) throw new InvalidOperationException("No se emiten retenciones de ISLR sobre gastos anulados.");
            if (string.IsNullOrWhiteSpace(gasto.NumeroFactura))
                throw new InvalidOperationException("El gasto origen no tiene N° de factura/documento: dato obligatorio del comprobante de retención de ISLR.");
            if (string.IsNullOrWhiteSpace(gasto.Proveedor?.RIF))
                throw new InvalidOperationException("El gasto origen no tiene proveedor con RIF; el comprobante de retención de ISLR requiere el RIF del sujeto retenido.");

            var tasaGasto = gasto.TasaDeCambio > 0 ? gasto.TasaDeCambio : 1m;
            var baseMaxGasto = gasto.MontoMonedaExt > 0m
                ? gasto.MontoMonedaExt
                : Math.Round(gasto.Monto * tasaGasto, 4, MidpointRounding.AwayFromZero);
            if (baseImponible > baseMaxGasto + 0.01m)
                throw new InvalidOperationException(
                    $"La base imponible (Bs. {baseImponible:0.00}) excede la base sin IVA del gasto origen (Bs. {baseMaxGasto:0.00}).");
        }

        if (liquidacionMedicoId.HasValue)
        {
            liquidacion = await _context.LiquidacionesMedicos
                .AsNoTracking()
                .Include(l => l.Medico)
                .FirstOrDefaultAsync(l => l.Id == liquidacionMedicoId.Value);

            if (liquidacion is null) throw new InvalidOperationException("La liquidación médica origen no existe.");
            if (liquidacion.EmpresaId != empresaId) throw new InvalidOperationException("La liquidación médica no pertenece a la empresa activa.");
            if (liquidacion.Estado == "Anulada") throw new InvalidOperationException("No se emiten retenciones sobre liquidaciones médicas anuladas.");
        }

        var fechaOrigen = fechaOperacion.HasValue && fechaOperacion.Value != default
            ? fechaOperacion.Value
            : (gasto != null ? gasto.Fecha : (compra != null ? compra.FechaCompra : liquidacion!.FechaLiquidacion));
        if (fechaOrigen == default) fechaOrigen = DateTime.Now;

        // Validar período abierto ANTES del cálculo o al emitir
        await _context.ValidarPeriodoAbiertoParaDocumentoAsync(empresaId, fechaOrigen, "la retención de ISLR");

        var calc = await _motorIslr.SimularCalculoAsync(new SolicitudCalculoIslr
        {
            EmpresaId = empresaId,
            FechaOperacion = fechaOrigen,
            CompraId = compraId,
            GastoId = gastoId,
            LiquidacionMedicoId = liquidacionMedicoId,
            ConceptoOperacionalId = conceptoOperacionalId,
            MontoOperacionBs = baseImponible > 0m ? baseImponible : null,
            TasaBcvOperacion = tasa > 0m ? tasa : null,
            PorcentajeRetencionManual = concepto == null ? porcentaje : null
        });

        if (!calc.DebeEmitirComprobante || calc.MontoRetenidoBs <= 0m)
        {
            // No inserta fila, no consume correlativo y no contabiliza
            return new ResultadoEmisionRetencionIslr
            {
                Emitida = false,
                Retencion = null,
                Calculo = calc,
                Motivo = calc.Motivo ?? "El monto retenido resultó en 0,00 Bs. y no genera comprobante."
            };
        }

        if (concepto != null && (string.IsNullOrWhiteSpace(calc.CodigoSeniat) || !CodigoSeniatRegex.IsMatch(calc.CodigoSeniat.Trim())))
        {
            var idConcepto = string.IsNullOrWhiteSpace(calc.CodigoInternoAplicado) ? concepto.NombreConcepto : calc.CodigoInternoAplicado;
            throw new InvalidOperationException(
                $"El concepto {idConcepto} no tiene asignado el Código SENIAT XML de 3 dígitos; configúrelo en Conceptos Operacionales → Retenciones ISLR.");
        }

        var rifEfectivo = proveedorRif
            ?? compra?.Proveedor?.RIF
            ?? gasto?.Proveedor?.RIF
            ?? liquidacion?.Medico?.Rif
            ?? string.Empty;
        var nombreEfectivo = proveedorNombre
            ?? compra?.Proveedor?.Razonsocial
            ?? gasto?.Proveedor?.Razonsocial
            ?? liquidacion?.Medico?.NombreCompleto
            ?? string.Empty;
        var facturaEfectiva = numeroFactura
            ?? compra?.NumeroFactura
            ?? gasto?.NumeroFactura
            ?? (!string.IsNullOrWhiteSpace(liquidacion?.NumeroFacturaMedico) ? liquidacion!.NumeroFacturaMedico : liquidacion?.NumeroLiquidacion)
            ?? string.Empty;
        var controlEfectivo = numeroControl
            ?? compra?.NumeroControl
            ?? gasto?.NumeroControl
            ?? (!string.IsNullOrWhiteSpace(liquidacion?.NumeroControlMedico) ? liquidacion!.NumeroControlMedico : "NA");

        var retencion = new RetencionIslrEmitida
        {
            EmpresaId = empresaId,
            CompraId = compraId,
            GastoId = gastoId,
            LiquidacionMedicoId = liquidacionMedicoId,
            ConceptoOperacionalId = calc.ConceptoAplicadoId ?? conceptoOperacionalId,
            CodigoConcepto = calc.CodigoSeniat ?? concepto?.CodigoSeniat,
            PorcentajeBaseImponible = calc.PorcentajeBaseImponible,
            EsTarifa2 = calc.EsTarifa2,
            UtAplicada = calc.UtAplicada,
            SustraendoBs = calc.SustraendoBs,
            FechaRetencion = fechaOrigen,
            NumeroComprobante = await GenerarNumeroComprobanteAsync(empresaId, fechaOrigen),
            ProveedorRif = rifEfectivo,
            ProveedorNombre = nombreEfectivo,
            NumeroFactura = facturaEfectiva,
            NumeroControl = controlEfectivo,
            BaseImponibleBs = calc.BaseRetenibleNetaBs,
            PorcentajeRetencion = calc.PorcentajeAplicado,
            MontoRetenidoBs = calc.MontoRetenidoBs,
            MontoRetenidoUsd = calc.MontoRetenidoUsd,
            TasaDeCambio = calc.TasaBcvAplicada,
            Estado = "Emitida",
            EstadoDeclaracion = "PENDIENTE"
        };

        _context.RetencionesIslrEmitidas.Add(retencion);
        await _context.SaveChangesAsync();

        if (calc.EsTarifa2 && !string.IsNullOrWhiteSpace(rifEfectivo))
        {
            await _motorIslr.ActualizarAcumuladoTarifa2Async(
                empresaId,
                fechaOrigen.Year,
                rifEfectivo,
                calc.BaseOpUt,
                calc.ImpuestoOpUt,
                calc.BaseGravableBs,
                calc.MontoRetenidoBs);
        }

        if (generarAsientoContable)
        {
            await ContabilizarAsync(retencion, usuarioId);
        }

        return new ResultadoEmisionRetencionIslr
        {
            Emitida = true,
            Retencion = retencion,
            Calculo = calc,
            Motivo = calc.Motivo
        };
    }

    public async Task<RetencionIslrEmitida> AnularAsync(RetencionIslrEmitida retencion, string? motivo, int usuarioId = 1)
    {
        if (retencion.Estado == "Anulada")
            throw new InvalidOperationException("La retención de ISLR ya está anulada.");

        if (string.Equals(retencion.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"El período {retencion.PeriodoEnterado} ya fue declarado y enterado al SENIAT; no se permiten anulaciones ni ajustes retroactivos de ISLR sin reabrir para Declaración Sustitutiva.");

        if (retencion.AsientoContableId.HasValue && !retencion.AsientoReversoId.HasValue)
        {
            var reverso = await _motor.GenerarAsientoReversoRetencionIslrAsync(retencion, usuarioId);
            if (!reverso.Generada)
                throw new InvalidOperationException(
                    "No se pudo anular: falló el comprobante de reverso contable de la retención. " +
                    (reverso.Advertencia ?? reverso.Mensaje));

            if (retencion.CompraId.HasValue || retencion.GastoId.HasValue)
            {
                var cxp = await _context.CuentasPorPagar.FirstOrDefaultAsync(c =>
                    c.EmpresaId == retencion.EmpresaId
                    && c.Estado != "Anulada"
                    && ((retencion.CompraId.HasValue && c.CompraId == retencion.CompraId.Value)
                        || (retencion.GastoId.HasValue && c.GastoId == retencion.GastoId.Value)));
                if (cxp != null && cxp.MontoRetencionIslrUSD > 0m)
                {
                    var resta = Math.Min(cxp.MontoRetencionIslrUSD, retencion.MontoRetenidoUsd);
                    cxp.MontoRetencionIslrUSD = Math.Max(0m, cxp.MontoRetencionIslrUSD - resta);
                    cxp.SaldoPendienteUSD = Math.Round(cxp.SaldoPendienteUSD + resta, 2, MidpointRounding.AwayFromZero);
                    if (cxp.SaldoPendienteUSD > 0.005m && cxp.Estado == "Pagada")
                        cxp.Estado = "Pendiente";
                }
            }
        }

        retencion.Estado = "Anulada";
        retencion.FechaAnulacion = DateTime.Now;
        retencion.MotivoAnulacion = string.IsNullOrWhiteSpace(motivo)
            ? "Anulada sin motivo registrado."
            : motivo.Trim().Length > 300 ? motivo.Trim()[..300] : motivo.Trim();
        await _context.SaveChangesAsync();

        if (retencion.EsTarifa2 && !string.IsNullOrWhiteSpace(retencion.ProveedorRif))
        {
            await _motorIslr.RevertirAcumuladoTarifa2Async(
                retencion.EmpresaId,
                retencion.FechaRetencion.Year,
                retencion.ProveedorRif);
        }

        return retencion;
    }

    public async Task<MotorAsientosResponse> ContabilizarAsync(RetencionIslrEmitida retencion, int usuarioId = 1)
    {
        var resp = await _motor.GenerarAsientoRetencionIslrAsync(retencion, usuarioId);
        if (resp.Generada && (retencion.CompraId.HasValue || retencion.GastoId.HasValue))
        {
            var cxp = await _context.CuentasPorPagar.FirstOrDefaultAsync(c =>
                c.EmpresaId == retencion.EmpresaId
                && c.Estado != "Anulada"
                && c.SaldoPendienteUSD > 0.005m
                && ((retencion.CompraId.HasValue && c.CompraId == retencion.CompraId.Value)
                    || (retencion.GastoId.HasValue && c.GastoId == retencion.GastoId.Value)));
            if (cxp != null && cxp.MontoRetencionIslrUSD <= 0.005m)
            {
                if (cxp.MontoBrutoFacturaUSD <= 0m)
                    cxp.MontoBrutoFacturaUSD = cxp.MontoTotalUSD;
                var retUsd = Math.Round(retencion.MontoRetenidoUsd, 2, MidpointRounding.AwayFromZero);
                if (retUsd > 0m)
                {
                    cxp.MontoRetencionIslrUSD = retUsd;
                    cxp.SaldoPendienteUSD = Math.Max(0m, Math.Round(cxp.SaldoPendienteUSD - retUsd, 2, MidpointRounding.AwayFromZero));
                    if (cxp.SaldoPendienteUSD <= 0.005m)
                    {
                        cxp.SaldoPendienteUSD = 0m;
                        cxp.Estado = "Pagada";
                    }
                    await _context.SaveChangesAsync();
                }
            }
        }
        return resp;
    }

    private async Task<string> GenerarNumeroComprobanteAsync(int empresaId, DateTime fecha)
    {
        var prefijo = fecha.ToString("yyyyMM");

        var existentes = await _context.RetencionesIslrEmitidas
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
            var ocupado = await _context.RetencionesIslrEmitidas
                .AnyAsync(r => r.NumeroComprobante == candidato);
            if (!ocupado) return candidato;
        }

        return string.Format("{0}{1:D8}", prefijo, siguiente);
    }
}
