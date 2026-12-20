#nullable enable
using System;
using System.Globalization;
using System.Text;

namespace Tyted.API.Helpers;

/// <summary>
/// Convierte montos numéricos en Bolívares al formato literal requerido por
/// el nodo montoEnLetras de Facturación Digital (TFHKA v2.3).
/// </summary>
public static class MontoEnLetrasHelper
{
    private static readonly string[] Unidades =
    [
        "", "UN", "DOS", "TRES", "CUATRO", "CINCO", "SEIS", "SIETE", "OCHO", "NUEVE",
        "DIEZ", "ONCE", "DOCE", "TRECE", "CATORCE", "QUINCE", "DIECISEIS", "DIECISIETE", "DIECIOCHO", "DIECINUEVE",
        "VEINTE", "VEINTIUN", "VEINTIDOS", "VEINTITRES", "VEINTICUATRO", "VEINTICINCO", "VEINTISEIS", "VEINTISIETE", "VEINTIOCHO", "VEINTINUEVE"
    ];

    private static readonly string[] Decenas =
    [
        "", "", "", "TREINTA", "CUARENTA", "CINCUENTA", "SESENTA", "SETENTA", "OCHENTA", "NOVENTA"
    ];

    private static readonly string[] Centenas =
    [
        "", "CIENTO", "DOSCIENTOS", "TRESCIENTOS", "CUATROCIENTOS", "QUINIENTOS", "SEISCIENTOS", "SETECIENTOS", "OCHOCIENTOS", "NOVECIENTOS"
    ];

    public static string ConvertirBolivares(decimal monto, string sufijoMoneda = "BOLÍVARES")
    {
        var abs = Math.Abs(Math.Round(monto, 2, MidpointRounding.AwayFromZero));
        var parteEntera = (long)Math.Truncate(abs);
        var centimos = (int)Math.Round((abs - parteEntera) * 100m, 0, MidpointRounding.AwayFromZero);
        if (centimos == 100)
        {
            parteEntera += 1;
            centimos = 0;
        }

        var letras = parteEntera == 0 ? "CERO" : ConvertirEntero(parteEntera).Trim();
        var etiqueta = string.Equals(sufijoMoneda, "BOLÍVARES", StringComparison.OrdinalIgnoreCase) && parteEntera == 1
            ? "BOLÍVAR"
            : sufijoMoneda;

        return $"{letras} {etiqueta} CON {centimos:00}/100";
    }

    private static string ConvertirEntero(long n)
    {
        if (n == 0) return string.Empty;
        if (n < 30) return Unidades[n];
        if (n < 100)
        {
            var d = n / 10;
            var u = n % 10;
            return u == 0 ? Decenas[d] : $"{Decenas[d]} Y {Unidades[u]}";
        }
        if (n == 100) return "CIEN";
        if (n < 1000)
        {
            var c = n / 100;
            var resto = n % 100;
            return resto == 0 ? Centenas[c] : $"{Centenas[c]} {ConvertirEntero(resto)}";
        }
        if (n < 1_000_000)
        {
            var miles = n / 1000;
            var resto = n % 1000;
            var prefijo = miles == 1 ? "MIL" : $"{ConvertirEntero(miles)} MIL";
            return resto == 0 ? prefijo : $"{prefijo} {ConvertirEntero(resto)}";
        }
        if (n < 1_000_000_000)
        {
            var millones = n / 1_000_000;
            var resto = n % 1_000_000;
            var prefijo = millones == 1 ? "UN MILLON" : $"{ConvertirEntero(millones)} MILLONES";
            return resto == 0 ? prefijo : $"{prefijo} {ConvertirEntero(resto)}";
        }

        var milesMillones = n / 1_000_000_000;
        var restoMm = n % 1_000_000_000;
        var prefMm = milesMillones == 1 ? "MIL MILLONES" : $"{ConvertirEntero(milesMillones)} MIL MILLONES";
        return restoMm == 0 ? prefMm : $"{prefMm} {ConvertirEntero(restoMm)}";
    }
}
