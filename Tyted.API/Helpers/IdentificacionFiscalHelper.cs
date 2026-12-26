#nullable enable
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tyted.API.Helpers;

public sealed class ResultadoValidacionDocumentoFiscal
{
    public bool EsValido { get; init; }
    public string Canonico { get; init; } = string.Empty;
    public string Formateado { get; init; } = string.Empty;
    public string TipoIdentificacion { get; init; } = "RIF";
    public int? DvSugerido { get; init; }
    public string? Error { get; init; }
}

/// <summary>
/// Estandarización de identidad fiscal venezolana (SENIAT Módulo 11) y
/// normalización canónica de nombres/direcciones en maestros.
/// </summary>
public static class IdentificacionFiscalHelper
{
    private static readonly int[] PesosMod11 = [4, 3, 2, 7, 6, 5, 4, 3, 2];
    private static readonly Regex EspaciosMultiplesRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex RifConGuionDvRegex = new(@"^([VEJGPC])[\s\.-]*([0-9\.]{1,10})[\s]*-[\s]*([0-9])$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RifCanonicoRegex = new(@"^[VEJGPC][0-9]{9}$", RegexOptions.Compiled);
    private static readonly Regex CiCanonicaRegex = new(@"^[VE][0-9]{6,8}$", RegexOptions.Compiled);

    /// <summary>
    /// Trim, colapsa espacios múltiples internos y convierte a MAYÚSCULAS preservando la Ñ.
    /// </summary>
    public static string NormalizarTextoMaestro(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
        return EspaciosMultiplesRegex.Replace(texto.Trim(), " ").ToUpperInvariant();
    }

    public static string? NormalizarTextoMaestroNullable(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        return NormalizarTextoMaestro(texto);
    }

    /// <summary>
    /// Remueve tildes y caracteres no ASCII exclusivamente para archivos TXT/XML SENIAT.
    /// No altera los datos almacenados en PostgreSQL.
    /// </summary>
    public static string SanitizarParaSeniat(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return string.Empty;

        var pre = texto.Trim().Replace('Ñ', 'N').Replace('ñ', 'n');
        var decomposed = pre.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            if (ch >= 32 && ch <= 126)
                sb.Append(ch);
        }
        return EspaciosMultiplesRegex.Replace(sb.ToString(), " ").Trim();
    }

    public static string LimpiarParaComparacion(string? documento)
    {
        if (string.IsNullOrWhiteSpace(documento)) return string.Empty;
        return new string(documento.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    public static bool EsClienteEventual(string? rif, string? nombre)
    {
        var r = LimpiarParaComparacion(rif);
        var n = NormalizarTextoMaestro(nombre);
        return r == "V000000000"
            || n.Contains("EVENTUAL", StringComparison.Ordinal)
            || n.Contains("CONSUMIDOR FINAL", StringComparison.Ordinal);
    }

    public static int ObtenerValorPrefijo(char prefijo) => char.ToUpperInvariant(prefijo) switch
    {
        'V' => 1,
        'E' => 2,
        'J' => 3,
        'P' => 4,
        'G' => 5,
        'C' => 3,
        _ => throw new ArgumentException($"Prefijo de RIF inválido: '{prefijo}'. Use V, E, J, G, P o C.")
    };

    /// <summary>
    /// Algoritmo Módulo 11 oficial SENIAT:
    /// pesos [4,3,2,7,6,5,4,3,2] sobre [prefijoVal] + 8 dígitos del cuerpo.
    /// </summary>
    public static int CalcularDigitoVerificadorMod11(char prefijo, string cuerpo8Digitos)
    {
        if (string.IsNullOrEmpty(cuerpo8Digitos) || cuerpo8Digitos.Length != 8 || !cuerpo8Digitos.All(char.IsAsciiDigit))
            throw new ArgumentException("El cuerpo del RIF debe tener exactamente 8 dígitos numéricos.");

        var prefVal = ObtenerValorPrefijo(prefijo);
        int suma = prefVal * PesosMod11[0];
        for (int i = 0; i < 8; i++)
        {
            suma += (cuerpo8Digitos[i] - '0') * PesosMod11[i + 1];
        }

        int resto = suma % 11;
        int dv = 11 - resto;
        return dv >= 10 ? 0 : dv;
    }

    public static string FormatearDocumentoVisual(string? canonico, string? tipoIdentificacion = null)
    {
        var limpio = LimpiarParaComparacion(canonico);
        if (string.IsNullOrEmpty(limpio)) return string.Empty;

        var tipo = string.IsNullOrWhiteSpace(tipoIdentificacion) ? null : tipoIdentificacion.Trim().ToUpperInvariant();
        if (tipo != "CI" && RifCanonicoRegex.IsMatch(limpio))
            return $"{limpio[0]}-{limpio.Substring(1, 8)}-{limpio[9]}";

        if (CiCanonicaRegex.IsMatch(limpio))
        {
            var numStr = limpio[1..];
            if (long.TryParse(numStr, NumberStyles.None, CultureInfo.InvariantCulture, out var numero))
                return $"{limpio[0]}-{numero.ToString("#,0", CultureInfo.GetCultureInfo("es-VE"))}";
            return $"{limpio[0]}-{numStr}";
        }

        return limpio;
    }

    public static ResultadoValidacionDocumentoFiscal ValidarYNormalizarDocumento(
        string? rawDocumento,
        string? tipoIdentificacion = "RIF",
        bool exigirRif = false,
        bool permitirClienteEventual = false)
    {
        if (string.IsNullOrWhiteSpace(rawDocumento))
        {
            return new ResultadoValidacionDocumentoFiscal
            {
                EsValido = false,
                Error = "El número de identificación fiscal (RIF / Cédula) es obligatorio."
            };
        }

        var raw = rawDocumento.Trim();
        var limpio = LimpiarParaComparacion(raw);
        if (limpio.Length == 0 || limpio[0] is not ('V' or 'E' or 'J' or 'G' or 'P' or 'C'))
        {
            return new ResultadoValidacionDocumentoFiscal
            {
                EsValido = false,
                Error = "El documento debe iniciar con un prefijo válido: V, E, J, G, P o C."
            };
        }

        char prefijo = limpio[0];
        var tipo = string.IsNullOrWhiteSpace(tipoIdentificacion) ? "RIF" : tipoIdentificacion.Trim().ToUpperInvariant();
        if (tipo is not ("RIF" or "CI"))
        {
            return new ResultadoValidacionDocumentoFiscal
            {
                EsValido = false,
                Error = "TipoIdentificacion inválido. Use 'RIF' o 'CI'."
            };
        }

        // Excepción controlada únicamente para el Cliente Eventual genérico.
        if (permitirClienteEventual && limpio == "V000000000")
        {
            return new ResultadoValidacionDocumentoFiscal
            {
                EsValido = true,
                Canonico = "V000000000",
                Formateado = "V-00000000-0",
                TipoIdentificacion = "RIF",
                DvSugerido = 0
            };
        }

        if (tipo == "CI")
        {
            if (exigirRif)
            {
                return new ResultadoValidacionDocumentoFiscal
                {
                    EsValido = false,
                    TipoIdentificacion = "CI",
                    Error = "Este maestro exige RIF válido con dígito verificador Módulo 11 (no se admite solo Cédula)."
                };
            }

            if (prefijo is not ('V' or 'E'))
            {
                return new ResultadoValidacionDocumentoFiscal
                {
                    EsValido = false,
                    TipoIdentificacion = "CI",
                    Error = $"Los contribuyentes con prefijo {prefijo} exigen RIF completo con dígito verificador; Solo Cédula (CI) aplica únicamente a personas naturales (V o E)."
                };
            }

            if (!CiCanonicaRegex.IsMatch(limpio))
            {
                return new ResultadoValidacionDocumentoFiscal
                {
                    EsValido = false,
                    TipoIdentificacion = "CI",
                    Error = "La cédula de identidad debe tener prefijo V o E seguido de 6 a 8 dígitos numéricos (ej. V-16.222.200)."
                };
            }

            return new ResultadoValidacionDocumentoFiscal
            {
                EsValido = true,
                Canonico = limpio,
                Formateado = FormatearDocumentoVisual(limpio, "CI"),
                TipoIdentificacion = "CI"
            };
        }

        // Modo RIF obligatorio: 10 caracteres canónicos [VEJGPC] + 8 dígitos + 1 DV Módulo 11.
        string cuerpo8;
        char dvChar;

        var mGuion = RifConGuionDvRegex.Match(raw);
        if (mGuion.Success)
        {
            var bodyDigits = new string(mGuion.Groups[2].Value.Where(char.IsAsciiDigit).ToArray());
            if (bodyDigits.Length < 1 || bodyDigits.Length > 8)
            {
                return new ResultadoValidacionDocumentoFiscal
                {
                    EsValido = false,
                    TipoIdentificacion = "RIF",
                    Error = "El cuerpo numérico del RIF debe contener entre 1 y 8 dígitos."
                };
            }
            cuerpo8 = bodyDigits.PadLeft(8, '0');
            dvChar = mGuion.Groups[3].Value[0];
        }
        else
        {
            if (!RifCanonicoRegex.IsMatch(limpio))
            {
                return new ResultadoValidacionDocumentoFiscal
                {
                    EsValido = false,
                    TipoIdentificacion = "RIF",
                    Error = "El RIF debe tener prefijo (V, E, J, G, P o C), 8 dígitos y su dígito verificador Módulo 11 (ej. V-05700266-9)."
                };
            }
            cuerpo8 = limpio.Substring(1, 8);
            dvChar = limpio[9];
        }

        int dvIngresado = dvChar - '0';
        int dvEsperado = CalcularDigitoVerificadorMod11(prefijo, cuerpo8);
        if (dvIngresado != dvEsperado)
        {
            return new ResultadoValidacionDocumentoFiscal
            {
                EsValido = false,
                TipoIdentificacion = "RIF",
                DvSugerido = dvEsperado,
                Error = $"Dígito verificador inválido para {prefijo}-{cuerpo8}-{dvIngresado}. Según el algoritmo Módulo 11 del SENIAT corresponde: {dvEsperado} ({prefijo}-{cuerpo8}-{dvEsperado})."
            };
        }

        var canonico = $"{prefijo}{cuerpo8}{dvIngresado}";
        return new ResultadoValidacionDocumentoFiscal
        {
            EsValido = true,
            Canonico = canonico,
            Formateado = $"{prefijo}-{cuerpo8}-{dvIngresado}",
            TipoIdentificacion = "RIF",
            DvSugerido = dvEsperado
        };
    }
}
