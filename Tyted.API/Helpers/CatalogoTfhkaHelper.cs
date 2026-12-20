#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Tyted.API.Helpers;

/// <summary>
/// Catálogos oficiales TFHKA Venezuela API v2.3 (IT-21-01-01):
/// - Catálogo 11 (FormasPago): códigos exactos 01..99
/// - Catálogo 10 (Alícuotas IVA): E, R, G, A
/// - Catálogo 12 (Unidades UNECE Rec 20)
/// - Formateo de identificación del comprador (CON_GUION_DV vs SIN_GUION)
/// </summary>
public static class CatalogoTfhkaHelper
{
    public static string MapearFormaPagoCatalogo11(string? metodoPago)
    {
        var m = (metodoPago ?? string.Empty).Trim().ToUpperInvariant();
        return m switch
        {
            "DEPOSITO" or "DEPOSITO_CUENTA" => "01",
            "PAGO_MOVIL" or "PAGOMOVIL" => "02",
            "TRANSFERENCIA" or "TRANSFERENCIA_BS" => "03",
            "ORDEN_PAGO" => "04",
            "PUNTO_VENTA" or "PUNTO_BDV" or "PUNTO_BANCAMIGA" or "TARJETA_DEBITO" or "DEBITO" => "05",
            "TARJETA_CREDITO" or "TDC" => "06",
            "CHEQUE" => "07",
            "EFECTIVO_VES" or "EFECTIVO_BS" => "08",
            "EFECTIVO_USD" or "METAL" or "DIVISAS" => "09",
            "ZELLE" or "TRANSFERENCIA_EXTERIOR" => "11",
            _ => "99" // Otros medios de pago: Crédito, Anticipo, Cashea, Nota de Crédito
        };
    }

    public static string MapearCodigoImpuestoIva(decimal porcentajeIva)
    {
        if (porcentajeIva <= 0m) return "E";
        if (Math.Abs(porcentajeIva - 8m) <= 0.01m) return "R";
        if (Math.Abs(porcentajeIva - 31m) <= 0.01m) return "A";
        return "G"; // 16% General
    }

    public static string ResolverCodigoUnece(string? codigoUneceExplicito, string? nombreUnidad, bool esServicio = false)
    {
        if (!string.IsNullOrWhiteSpace(codigoUneceExplicito))
            return codigoUneceExplicito.Trim().ToUpperInvariant();

        if (esServicio) return "ZZ";

        var n = (nombreUnidad ?? string.Empty).Trim().ToUpperInvariant();
        if (n.Contains("KILO") || n == "KG" || n == "KGM") return "KGM";
        if (n.Contains("GRAMO") || n == "GR" || n == "GRM") return "GRM";
        if (n.Contains("LITRO") || n == "LT" || n == "LTR") return "LTR";
        if (n.Contains("MILILITRO") || n == "ML" || n == "MLT") return "MLT";
        if (n.Contains("CAJA") || n == "BX") return "BX";
        if (n.Contains("PAQUETE") || n == "PK") return "PK";
        if (n.Contains("METRO") || n == "MT" || n == "MTR") return "MTR";
        if (n.Contains("SERV") || n.Contains("CONSULT") || n.Contains("ESTUD") || n.Contains("HONOR")) return "ZZ";
        return "NIU";
    }

    /// <summary>
    /// Separa tipoIdentificacion (V, E, J, G, P, C) y numeroIdentificacion según
    /// el parámetro configurable FormatoIdComprador ("CON_GUION_DV" vs "SIN_GUION").
    /// Ej. "V261592070" con CON_GUION_DV => ("V", "26159207-0").
    /// </summary>
    public static (string TipoIdentificacion, string NumeroIdentificacion) FormatearIdCompradorTfhka(
        string? rifCanonico,
        string? tipoIdentificacionBd,
        string? formatoIdComprador = "CON_GUION_DV")
    {
        var limpio = IdentificacionFiscalHelper.LimpiarParaComparacion(rifCanonico);
        if (string.IsNullOrEmpty(limpio))
            return ("V", string.Empty);

        var prefijo = limpio[0] is 'V' or 'E' or 'J' or 'G' or 'P' or 'C'
            ? limpio[0].ToString()
            : "V";
        var resto = limpio.Length > 1 ? limpio[1..] : string.Empty;

        var formato = string.IsNullOrWhiteSpace(formatoIdComprador)
            ? "CON_GUION_DV"
            : formatoIdComprador.Trim().ToUpperInvariant();

        // RIF de 9 dígitos (8 cuerpo + 1 DV): aplica guion antes del DV si CON_GUION_DV
        var esRif9 = resto.Length == 9 && resto.All(char.IsAsciiDigit);
        if (esRif9 && formato == "CON_GUION_DV")
            return (prefijo, $"{resto[..8]}-{resto[8]}");

        // Cédula (CI sin DV) o modo SIN_GUION
        return (prefijo, resto);
    }
}
