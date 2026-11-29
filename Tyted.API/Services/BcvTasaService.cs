using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>Resultado de una tasa del BCV con su Fecha Valor oficial.</summary>
public record TasaBcvDto(DateOnly FechaValor, decimal Valor, string Fuente);

/// <summary>
/// Captura automática de las tasas oficiales del BCV desde el archivo XLS
/// trimestral (https://www.bcv.org.ve/.../2_1_2d26_smc.xls). Replica en C# la
/// lógica del script de Power Query: descarga el archivo del trimestre actual,
/// recorre las hojas detectando «Fecha Valor:» y la fila «USD». Ejecutado en el
/// backend esquiva CORS, los problemas de certificado SSL del BCV y el peso de
/// decodificar .xls legacy en el navegador.
/// </summary>
public class BcvTasaService
{
    private readonly HttpClient _httpClient;
    private readonly TytedContext _context;

    public BcvTasaService(TytedContext context)
    {
        // Requerido para leer archivos .xls antiguos (codificación CP1252).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        // El servidor del BCV suele presentar certificados intermedios incompletos
        // en Linux/Docker. Se acepta cualquier certificado por ser recurso público.
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
        };
        _httpClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; TytedERP/1.0)");
        _context = context;
    }

    /// <summary>
    /// Construye la URL trimestral del BCV. El segmento central codifica trimestre
    /// (a=Ene-Mar, b=Abr-Jun, c=Jul-Sep, d=Oct-Dic) y año corto (yy).
    /// </summary>
    public static string ConstruirUrlTrimestral(DateTime fecha)
    {
        char letraTrimestre = fecha.Month switch
        {
            <= 3 => 'a',
            <= 6 => 'b',
            <= 9 => 'c',
            _ => 'd'
        };
        string anioCorto = fecha.ToString("yy");
        return $"https://www.bcv.org.ve/sites/default/files/EstadisticasGeneral/2_1_2{letraTrimestre}{anioCorto}_smc.xls";
    }

    /// <summary>
    /// Descarga el XLS del trimestre actual y devuelve las tasas con su Fecha Valor,
    /// de más reciente a más antigua y sin duplicados por fecha.
    /// </summary>
    public async Task<List<TasaBcvDto>> ObtenerTasasTrimestreActualAsync()
    {
        var resultados = new List<TasaBcvDto>();
        // Hora Venezuela (UTC-4) aproximada para resolver el trimestre vigente.
        string url = ConstruirUrlTrimestral(DateTime.UtcNow.AddHours(-4));

        using var stream = await _httpClient.GetStreamAsync(url);
        using var memoryStream = new MemoryStream();
        await stream.CopyToAsync(memoryStream);
        memoryStream.Position = 0;

        using var reader = ExcelReaderFactory.CreateReader(memoryStream);
        var dataSet = reader.AsDataSet();

        foreach (DataTable table in dataSet.Tables)
        {
            DateOnly? fechaValorActual = null;

            foreach (DataRow row in table.Rows)
            {
                if (table.Columns.Count < 6) continue;

                string col1 = row[0]?.ToString()?.Trim() ?? string.Empty; // Código moneda (ej. "USD")
                string col3 = row[2]?.ToString()?.Trim() ?? string.Empty; // "Fecha Valor: dd/mm/yyyy" o el monto
                string col6 = row[5]?.ToString()?.Trim() ?? string.Empty; // Tasa en Bs.

                if (col3.StartsWith("Fecha Valor:", StringComparison.OrdinalIgnoreCase))
                {
                    string fechaTexto = col3.Replace("Fecha Valor:", "", StringComparison.OrdinalIgnoreCase).Trim();
                    if (DateOnly.TryParseExact(fechaTexto, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fechaParsed))
                        fechaValorActual = fechaParsed;
                    continue;
                }

                if (col1.Equals("USD", StringComparison.OrdinalIgnoreCase) && fechaValorActual.HasValue)
                {
                    string valorNormalizado = col6.Replace(".", "").Replace(",", ".");
                    if (decimal.TryParse(valorNormalizado, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal tasa) && tasa > 0)
                    {
                        resultados.Add(new TasaBcvDto(fechaValorActual.Value, Math.Round(tasa, 4), "BCV_XLS"));
                        fechaValorActual = null;
                    }
                }
            }
        }

        return resultados
            .GroupBy(t => t.FechaValor)
            .Select(g => g.First())
            .OrderByDescending(t => t.FechaValor)
            .ToList();
    }

    /// <summary>Respaldo rápido leyendo el HTML principal si el Excel aún no se actualizó.</summary>
    public async Task<TasaBcvDto?> ObtenerTasaHtmlRespaldoAsync()
    {
        try
        {
            string html = await _httpClient.GetStringAsync("https://www.bcv.org.ve/");
            var matchDolar = Regex.Match(html, @"id=""dolar""[\s\S]*?<strong>\s*([\d.,]+)\s*</strong>", RegexOptions.IgnoreCase);
            if (!matchDolar.Success) return null;

            string valorStr = matchDolar.Groups[1].Value.Trim().Replace(".", "").Replace(",", ".");
            if (!decimal.TryParse(valorStr, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal tasa)) return null;

            var matchFecha = Regex.Match(html, @"Fecha Valor:[\s\S]*?content=""([^""]+)""", RegexOptions.IgnoreCase);
            DateOnly fecha = matchFecha.Success && DateTime.TryParse(matchFecha.Groups[1].Value, out var dt)
                ? DateOnly.FromDateTime(dt)
                : DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-4));

            return new TasaBcvDto(fecha, Math.Round(tasa, 4), "BCV_HTML");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Devuelve la tasa vigente: Excel primero, HTML como respaldo.</summary>
    public async Task<TasaBcvDto?> ObtenerTasaVigenteAsync()
    {
        try
        {
            var tasas = await ObtenerTasasTrimestreActualAsync();
            if (tasas.Count > 0) return tasas[0];
            return await ObtenerTasaHtmlRespaldoAsync();
        }
        catch
        {
            return await ObtenerTasaHtmlRespaldoAsync();
        }
    }

    /// <summary>
    /// Persiste en bloque las tasas BCV aplicando UPSERT: actualiza la existente
    /// para la misma Fecha Valor (global, EmpresaId=null) o inserta si es nueva.
    /// El índice único parcial es la red de seguridad; este método es la fuente de verdad.
    /// </summary>
    public async Task<int> GuardarTasasAsync(List<TasaBcvDto> tasas)
    {
        int guardadas = 0;
        foreach (var dto in tasas)
        {
            var fecha = dto.FechaValor.ToDateTime(TimeOnly.MinValue);
            var existente = await _context.TasaDeCambio
                .FirstOrDefaultAsync(t =>
                    t.NombreTasa == "BCV" &&
                    t.FechaVigencia.Date == fecha.Date &&
                    t.EmpresaId == null);

            if (existente != null)
            {
                existente.Tasa = dto.Valor;
                existente.UsuarioRegistro = "BCV_Auto";
                existente.FechaRegistro = DateTime.UtcNow;
            }
            else
            {
                _context.TasaDeCambio.Add(new TasaDeCambio
                {
                    Tasa = dto.Valor,
                    FechaVigencia = fecha,
                    NombreTasa = "BCV",
                    MonedaOrigen = "USD",
                    MonedaDestino = "VES",
                    FactorSugerido = 1m,
                    UsuarioRegistro = "BCV_Auto",
                    FechaRegistro = DateTime.UtcNow,
                    EmpresaId = null
                });
            }
            guardadas++;
        }

        await _context.SaveChangesAsync();
        return guardadas;
    }
}
