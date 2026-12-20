#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Tyted.API.Models;

namespace Tyted.API.Helpers;

public readonly record struct ResultadoCalculoIgtf(
    bool AplicaIgtf,
    decimal BaseIgtfMonedaBase,
    decimal BaseIgtfMonedaExt,
    decimal PorcentajeIgtf,
    decimal MontoIgtfMonedaBase,
    decimal MontoIgtfMonedaExt,
    decimal TotalAPagarMonedaBase,
    decimal TotalAPagarMonedaExt);

/// <summary>
/// Motor determinista de cálculo de IGTF (3 % Sujetos Pasivos Especiales,
/// Providencia SNAT/2022/000013, G.O.N 42.339) para cobros en divisas
/// fuera del sistema bancario nacional (EFECTIVO_USD y ZELLE).
/// </summary>
public static class IgtfHelper
{
    public const decimal AlicuotaIgtf = 3.00m;
    public const string LeyendaLegalIgtf = "Pago sujeto al IGTF (3%) según Providencia SNAT/2022/000013, G.O.N 42.339.";

    public static bool EsContribuyenteEspecial(string? tipoContribuyente)
        => !string.IsNullOrWhiteSpace(tipoContribuyente)
           && tipoContribuyente.Contains("especial", StringComparison.OrdinalIgnoreCase);

    public static bool EsMetodoGravadoIgtf(string? metodoPago)
    {
        var m = (metodoPago ?? string.Empty).Trim().ToUpperInvariant();
        return m == "EFECTIVO_USD" || m == "ZELLE";
    }

    private static decimal Round2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static ResultadoCalculoIgtf Calcular(
        string? tipoContribuyente,
        bool exonerarIgtf,
        decimal totalConIvaUSD,
        decimal totalConIvaBs,
        decimal tasaDeCambio,
        IEnumerable<VentaPago>? pagos,
        decimal anticiposUSD = 0m)
    {
        var totUsd = Round2(Math.Max(0m, totalConIvaUSD));
        var totBs = Round2(Math.Max(0m, totalConIvaBs));
        var tasa = tasaDeCambio > 0m ? tasaDeCambio : 1m;

        if (!EsContribuyenteEspecial(tipoContribuyente) || exonerarIgtf || totUsd <= 0m)
        {
            return new ResultadoCalculoIgtf(false, 0m, 0m, 0m, 0m, 0m, totUsd, totBs);
        }

        decimal pagosDivisasUSD = 0m;
        decimal pagosBsUSD = 0m;
        foreach (var p in pagos ?? Array.Empty<VentaPago>())
        {
            var usdEquiv = p.MontoMonedaBase > 0m
                ? Round2(p.MontoMonedaBase)
                : (p.MontoMonedaExt > 0m ? Round2(p.MontoMonedaExt / tasa) : 0m);
            if (usdEquiv <= 0m) continue;

            if (EsMetodoGravadoIgtf(p.MetodoPago))
                pagosDivisasUSD = Round2(pagosDivisasUSD + usdEquiv);
            else
                pagosBsUSD = Round2(pagosBsUSD + usdEquiv);
        }

        if (pagosDivisasUSD <= 0m)
        {
            return new ResultadoCalculoIgtf(false, 0m, 0m, 0m, 0m, 0m, totUsd, totBs);
        }

        var antUsd = Round2(Math.Max(0m, anticiposUSD));
        var totalRecibidoUSD = Round2(pagosDivisasUSD + pagosBsUSD + antUsd);

        var baseDirecta = Math.Min(pagosDivisasUSD, totUsd);
        decimal baseIgtfUSD;
        if (Math.Abs(totalRecibidoUSD - (totUsd + Round2(baseDirecta * 0.03m))) <= 0.01m)
        {
            baseIgtfUSD = baseDirecta;
        }
        else
        {
            var remanente = Math.Max(0m, totUsd - pagosBsUSD - antUsd);
            if (remanente > 0m
                && pagosDivisasUSD > remanente
                && Math.Abs(totalRecibidoUSD - (totUsd + Round2(remanente * 0.03m))) <= 0.01m)
            {
                baseIgtfUSD = remanente;
            }
            else
            {
                baseIgtfUSD = baseDirecta;
            }
        }

        baseIgtfUSD = Round2(baseIgtfUSD);
        if (baseIgtfUSD <= 0m)
        {
            return new ResultadoCalculoIgtf(false, 0m, 0m, 0m, 0m, 0m, totUsd, totBs);
        }

        var montoIgtfUSD = Round2(baseIgtfUSD * 0.03m);
        var baseIgtfBs = Round2(baseIgtfUSD * tasa);
        var montoIgtfBs = Round2(baseIgtfBs * 0.03m);
        var totalAPagarUSD = Round2(totUsd + montoIgtfUSD);
        var totalAPagarBs = Round2(totBs + montoIgtfBs);

        return new ResultadoCalculoIgtf(
            AplicaIgtf: montoIgtfUSD > 0m || montoIgtfBs > 0m,
            BaseIgtfMonedaBase: baseIgtfUSD,
            BaseIgtfMonedaExt: baseIgtfBs,
            PorcentajeIgtf: AlicuotaIgtf,
            MontoIgtfMonedaBase: montoIgtfUSD,
            MontoIgtfMonedaExt: montoIgtfBs,
            TotalAPagarMonedaBase: totalAPagarUSD,
            TotalAPagarMonedaExt: totalAPagarBs);
    }
}
