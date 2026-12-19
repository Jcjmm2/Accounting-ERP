#nullable enable
using System.Globalization;
using System.Text.RegularExpressions;

namespace Tyted.API.Helpers;

/// <summary>
/// Resuelve fechas operativas en hora oficial de Venezuela (America/Caracas, UTC-4),
/// soportando tanto Linux/Docker como Windows con fallback seguro de desplazamiento.
/// </summary>
public static class FechaVenezuelaHelper
{
    private static readonly Dictionary<string, int> MesesEs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enero"] = 1,
        ["febrero"] = 2,
        ["marzo"] = 3,
        ["abril"] = 4,
        ["mayo"] = 5,
        ["junio"] = 6,
        ["julio"] = 7,
        ["agosto"] = 8,
        ["septiembre"] = 9,
        ["setiembre"] = 9,
        ["octubre"] = 10,
        ["noviembre"] = 11,
        ["diciembre"] = 12
    };

    public static TimeZoneInfo ResolverZonaVenezuela()
    {
        foreach (var id in new[] { "America/Caracas", "Venezuela Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("VET", TimeSpan.FromHours(-4), "Venezuela Standard Time", "VET");
    }

    public static DateTime AhoraVenezuela()
    {
        var tz = ResolverZonaVenezuela();
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
    }

    public static DateOnly HoyVenezuela()
        => DateOnly.FromDateTime(AhoraVenezuela());

    public static string HoyVenezuelaString()
        => HoyVenezuela().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateOnly? IntentarParsearFechaValor(string? fechaValor)
    {
        if (string.IsNullOrWhiteSpace(fechaValor)) return null;
        var raw = fechaValor.Trim();

        // Formatos ISO (yyyy-MM-dd o yyyy-MM-ddTHH:mm:ss)
        if (raw.Length >= 10 && DateOnly.TryParseExact(raw[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
            return iso;

        // Formato dd/MM/yyyy
        var mSlash = Regex.Match(raw, @"\b(\d{1,2})/(\d{1,2})/(\d{4})\b");
        if (mSlash.Success
            && int.TryParse(mSlash.Groups[1].Value, out var d)
            && int.TryParse(mSlash.Groups[2].Value, out var m)
            && int.TryParse(mSlash.Groups[3].Value, out var y)
            && DateOnly.TryParse($"{y:0000}-{m:00}-{d:00}", CultureInfo.InvariantCulture, DateTimeStyles.None, out var slashDate))
        {
            return slashDate;
        }

        // Formato textual del portal BCV: "Viernes, 18 Diciembre 2026"
        var mTexto = Regex.Match(raw, @"\b(\d{1,2})\s+(?:de\s+)?([A-Za-zÁÉÍÓÚáéíóúñÑ]+)\s+(?:de\s+)?(\d{4})\b");
        if (mTexto.Success
            && int.TryParse(mTexto.Groups[1].Value, out var dtDia)
            && MesesEs.TryGetValue(mTexto.Groups[2].Value, out var dtMes)
            && int.TryParse(mTexto.Groups[3].Value, out var dtAnio))
        {
            try { return new DateOnly(dtAnio, dtMes, dtDia); }
            catch (ArgumentOutOfRangeException) { return null; }
        }

        return null;
    }

    public static string? EvaluarAlertaFechaValor(string? fechaValorBcv, DateOnly fechaTrabajo)
    {
        if (string.IsNullOrWhiteSpace(fechaValorBcv)) return null;
        var parsed = IntentarParsearFechaValor(fechaValorBcv);
        if (!parsed.HasValue || parsed.Value == fechaTrabajo)
            return null;

        return $"Nota Fecha Valor BCV: La fecha publicada ({fechaValorBcv.Trim()}) difiere de la fecha operativa de hoy ({fechaTrabajo:dd/MM/yyyy}), habitual en fines de semana, feriados bancarios o publicaciones vespertinas para el próximo día hábil.";
    }
}
