#nullable enable
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

public record ResultadoConsultaBcv(
    bool Disponible,
    decimal? Valor,
    string? FechaValor,
    string Fuente,
    string? DetalleError);

public interface IBcvVigenteProvider
{
    Task<ResultadoConsultaBcv> ConsultarVigenteAsync(TimeSpan? timeoutTotal = null, CancellationToken ct = default);
    Task<TasaBcvConsultaCache> ConsultarYGuardarCacheAsync(TimeSpan? timeoutTotal = null, CancellationToken ct = default);
}

/// <summary>
/// Servicio reutilizable de lectura en vivo del tipo de cambio oficial USD/VES
/// (bcv.org.ve + respaldo ve.dolarapi.com) y persistencia en TasaBcvConsultaCache.
/// </summary>
public class BcvVigenteLiveService : IBcvVigenteProvider
{
    private readonly TytedContext _context;

    public BcvVigenteLiveService(TytedContext context)
    {
        _context = context;
    }

    public async Task<ResultadoConsultaBcv> ConsultarVigenteAsync(TimeSpan? timeoutTotal = null, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeoutTotal.HasValue && timeoutTotal.Value > TimeSpan.Zero)
            cts.CancelAfter(timeoutTotal.Value);

        string? errorBcvDirecto = null;

        // 1. Consulta directa al portal oficial del BCV
        try
        {
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            };
            var timeoutDirecto = timeoutTotal.HasValue && timeoutTotal.Value < TimeSpan.FromSeconds(10)
                ? TimeSpan.FromMilliseconds(Math.Max(2000, timeoutTotal.Value.TotalMilliseconds * 0.65))
                : TimeSpan.FromSeconds(10);

            using var http = new HttpClient(handler) { Timeout = timeoutDirecto };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");

            var html = await http.GetStringAsync("https://www.bcv.org.ve/", cts.Token);
            var matchValor = Regex.Match(
                html,
                @"id=""dolar""[\s\S]*?<strong>\s*([0-9.,]+)\s*</strong>",
                RegexOptions.IgnoreCase);

            if (matchValor.Success)
            {
                var raw = matchValor.Groups[1].Value.Trim().Replace(".", "").Replace(",", ".");
                if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var valorBcv) && valorBcv > 0)
                {
                    var matchFecha = Regex.Match(
                        html,
                        @"class=""date-display-single""[^>]*>([^<]+)<",
                        RegexOptions.IgnoreCase);
                    var fechaTexto = matchFecha.Success
                        ? WebUtility.HtmlDecode(matchFecha.Groups[1].Value).Trim()
                        : FechaVenezuelaHelper.AhoraVenezuela().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

                    return new ResultadoConsultaBcv(
                        true,
                        Math.Round(valorBcv, 4),
                        fechaTexto,
                        "BCV Oficial",
                        null);
                }
            }
            errorBcvDirecto = "HTML descargado pero no coincidió el selector id=\"dolar\".";
        }
        catch (Exception ex)
        {
            errorBcvDirecto = ex.InnerException?.Message ?? ex.Message;
        }

        if (cts.IsCancellationRequested)
        {
            return new ResultadoConsultaBcv(false, null, null, "N/A", $"BCV: {errorBcvDirecto}");
        }

        // 2. Respaldo automático si bcv.org.ve no responde o bloquea la IP del VPS
        try
        {
            var timeoutBackup = timeoutTotal.HasValue && timeoutTotal.Value < TimeSpan.FromSeconds(8)
                ? TimeSpan.FromMilliseconds(Math.Max(1500, timeoutTotal.Value.TotalMilliseconds * 0.45))
                : TimeSpan.FromSeconds(8);
            using var httpBackup = new HttpClient { Timeout = timeoutBackup };
            var json = await httpBackup.GetFromJsonAsync<JsonElement>(
                "https://ve.dolarapi.com/v1/dolares/oficial", cts.Token);

            if (json.TryGetProperty("promedio", out var promProp))
            {
                decimal valorBackup = promProp.ValueKind == JsonValueKind.Number
                    ? promProp.GetDecimal()
                    : decimal.TryParse(promProp.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

                if (valorBackup > 0)
                {
                    var fechaAct = json.TryGetProperty("fechaActualizacion", out var fProp) && fProp.GetString()?.Length >= 10
                        ? fProp.GetString()![..10]
                        : FechaVenezuelaHelper.HoyVenezuelaString();

                    return new ResultadoConsultaBcv(
                        true,
                        Math.Round(valorBackup, 4),
                        fechaAct,
                        "BCV Respaldo",
                        null);
                }
            }
        }
        catch (Exception exBackup)
        {
            return new ResultadoConsultaBcv(
                false,
                null,
                null,
                "N/A",
                $"BCV: {errorBcvDirecto} | Respaldo: {exBackup.InnerException?.Message ?? exBackup.Message}");
        }

        return new ResultadoConsultaBcv(false, null, null, "N/A", errorBcvDirecto);
    }

    public async Task<TasaBcvConsultaCache> ConsultarYGuardarCacheAsync(TimeSpan? timeoutTotal = null, CancellationToken ct = default)
    {
        var resultado = await ConsultarVigenteAsync(timeoutTotal, ct);
        var entrada = new TasaBcvConsultaCache
        {
            FechaConsultaUtc = DateTime.UtcNow,
            FechaTrabajoVen = FechaVenezuelaHelper.HoyVenezuelaString(),
            ValorBcv = resultado.Disponible && resultado.Valor.HasValue ? Math.Round(resultado.Valor.Value, 4) : 0m,
            FechaValorBcv = resultado.FechaValor,
            Fuente = resultado.Fuente,
            Exitosa = resultado.Disponible && resultado.Valor > 0m,
            DetalleError = string.IsNullOrWhiteSpace(resultado.DetalleError)
                ? null
                : (resultado.DetalleError.Length > 500 ? resultado.DetalleError[..500] : resultado.DetalleError)
        };

        _context.TasasBcvConsultasCache.Add(entrada);
        await _context.SaveChangesAsync(ct);
        return entrada;
    }
}
