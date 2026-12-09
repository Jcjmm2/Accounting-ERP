using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Models;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Net.Http.Json;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    // Sin AllowAnonymous a nivel de clase: este atributo anularía el [Authorize] de los POST.
    // Los GET de consulta se marcan [AllowAnonymous] de forma explícita.
    public class TasaDeCambioController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly BcvTasaService _bcv;
        private readonly EmpresaAccessService _access;

        public TasaDeCambioController(
            TytedContext context,
            BcvTasaService bcvService,
            EmpresaAccessService access)
        {
            _context = context;
            _bcv = bcvService;
            _access = access;
        }

        private DateTime GetVenezuelaTime()
        {
            TimeZoneInfo tz;
            try { tz = TimeZoneInfo.FindSystemTimeZoneById("Venezuela Standard Time"); }
            catch { tz = TimeZoneInfo.FindSystemTimeZoneById("America/Caracas"); }
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
        }

        [HttpGet]
        [Authorize]
        public async Task<ActionResult<IEnumerable<TasaDeCambio>>> GetHistorial([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
            return await _context.TasaDeCambio
                .Where(t => t.EmpresaId == empresaId || t.EmpresaId == null)
                .OrderByDescending(t => t.FechaVigencia)
                .ToListAsync();
        }

        [HttpPost("registrar-nueva-tasa")]
        [Authorize] // Escritura solo para usuarios autenticados; las lecturas GET siguen públicas
        public async Task<IActionResult> RegistrarTasa([FromBody] TasaRegistroDTO modelo)
        {
            // Validación de entrada para evitar registros en cero
            if (modelo == null || modelo.ValorTasa <= 0)
                return BadRequest("Tasa inválida");
            if (modelo.EmpresaId.HasValue)
            {
                if (modelo.EmpresaId.Value <= 0)
                    return BadRequest("empresaId debe ser mayor que cero.");
                await _access.ValidarAccesoYRolAsync(User, modelo.EmpresaId.Value, "AdminEmpresa");
            }
            else if (!await _access.EsAdminSistemaAsync(User))
            {
                return Forbid();
            }
            if (string.Equals(modelo.NombreTasa, "USDT", StringComparison.OrdinalIgnoreCase)
                && !modelo.EmpresaId.HasValue)
                return BadRequest("Una tasa USDT debe pertenecer a una empresa.");

            var nombreTasa = string.IsNullOrWhiteSpace(modelo.NombreTasa) ? "General" : modelo.NombreTasa.Trim();
            var fechaVig = (modelo.FechaVigencia ?? GetVenezuelaTime()).Date;

            // Inmutabilidad histórica BCV (Fase 4): si ya existe una tasa BCV registrada para
            // esa fecha valor anterior a hoy, se bloquea cualquier sobrescritura histórica.
            if (string.Equals(nombreTasa, "BCV", StringComparison.OrdinalIgnoreCase))
            {
                var hoyVzla = GetVenezuelaTime().Date;
                var existeFecha = await _context.TasaDeCambio
                    .AnyAsync(t => t.NombreTasa == "BCV" && t.FechaVigencia.Date == fechaVig);
                if (existeFecha && fechaVig < hoyVzla)
                {
                    return BadRequest(new
                    {
                        message = $"La tasa histórica BCV del {fechaVig:dd/MM/yyyy} está bloqueada y no puede modificarse ni sobrescribirse."
                    });
                }
            }

            var nuevaTasa = new TasaDeCambio
            {
                Tasa = Math.Round(modelo.ValorTasa, 4),
                // Factor de conversión: valor explícito del frontend nuevo o, en su
                // defecto, la propia tasa (compatibilidad). Ya NO se guarda el factor
                // en MonedaOrigen.
                FactorSugerido = modelo.FactorSugerido ?? modelo.ValorTasa,
                FechaVigencia = modelo.FechaVigencia ?? GetVenezuelaTime(),
                NombreTasa = nombreTasa,
                MonedaOrigen = "USD",
                MonedaDestino = modelo.MonedaDestino ?? "VES",
                UsuarioRegistro = User.Identity?.Name ?? "Usuario",
                FechaRegistro = DateTime.UtcNow,
                EmpresaId = modelo.EmpresaId
            };

            _context.TasaDeCambio.Add(nuevaTasa);
            await _context.SaveChangesAsync();

            // Solo sincronizamos el inventario completo si la tasa es la base USDT
            if (nuevaTasa.NombreTasa.ToUpper() == "USDT")
            {
                await SincronizarPreciosVes(nuevaTasa.Tasa, nuevaTasa.EmpresaId.Value);
            }

            return Ok(new { 
                valor = nuevaTasa.Tasa, 
                nombre = nuevaTasa.NombreTasa,
                origen = nuevaTasa.MonedaOrigen 
            });
        }

        [HttpGet("ultima")]
        [Authorize]
        public async Task<IActionResult> GetUltimaTasa([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoAsync(User, empresaId);
            // Tasa global de arranque: último registro activo de la empresa (o global)
            // entre BCV y USDT, ordenado por FechaVigencia/Id desc. Ya no restringe a
            // USDT, para que la tasa BCV guardada no se pierda al recargar la app.
            var query = _context.TasaDeCambio
                .Where(t => t.Tasa > 0 && (t.NombreTasa == "BCV" || t.NombreTasa == "USDT"));

            query = query.Where(t => t.EmpresaId == empresaId || t.EmpresaId == null);

            var tasaActual = await query
                .OrderByDescending(t => t.FechaVigencia)
                .ThenByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.IdTasa)
                .FirstOrDefaultAsync();

            if (tasaActual == null) return Ok(new { valor = 1.0m });

            return Ok(new { valor = tasaActual.Tasa, fecha = tasaActual.FechaVigencia });
        }

        [HttpGet("bcv-vigente")]
        [AllowAnonymous]
        public async Task<IActionResult> GetBcvVigente()
        {
            string? errorBcvDirecto = null;

            // 1. Consulta directa al portal oficial del BCV (sorteando certificado
            //    SSL incompleto en Linux y enviando un User-Agent estándar)
            try
            {
                using var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
                };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd(
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");

                var html = await http.GetStringAsync("https://www.bcv.org.ve/");
                var matchValor = System.Text.RegularExpressions.Regex.Match(
                    html,
                    @"id=""dolar""[\s\S]*?<strong>\s*([0-9.,]+)\s*</strong>",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                if (matchValor.Success)
                {
                    var raw = matchValor.Groups[1].Value.Trim().Replace(".", "").Replace(",", ".");
                    if (decimal.TryParse(raw, System.Globalization.NumberStyles.Any,
                        System.Globalization.CultureInfo.InvariantCulture, out var valorBcv) && valorBcv > 0)
                    {
                        var matchFecha = System.Text.RegularExpressions.Regex.Match(
                            html,
                            @"class=""date-display-single""[^>]*>([^<]+)<",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        var fechaTexto = matchFecha.Success
                            ? System.Net.WebUtility.HtmlDecode(matchFecha.Groups[1].Value).Trim()
                            : DateTime.UtcNow.AddHours(-4).ToString("dd/MM/yyyy");

                        return Ok(new
                        {
                            fechaValor = fechaTexto,
                            valor = Math.Round(valorBcv, 4),
                            fuente = "BCV Oficial"
                        });
                    }
                }
                errorBcvDirecto = "HTML descargado pero no coincidió el selector id=\"dolar\".";
            }
            catch (Exception ex)
            {
                errorBcvDirecto = ex.InnerException?.Message ?? ex.Message;
            }

            // 2. Respaldo automático si bcv.org.ve no responde o bloquea la IP del VPS
            try
            {
                using var httpBackup = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                var json = await httpBackup.GetFromJsonAsync<System.Text.Json.JsonElement>(
                    "https://ve.dolarapi.com/v1/dolares/oficial");

                if (json.TryGetProperty("promedio", out var promProp))
                {
                    decimal valorBackup = promProp.ValueKind == System.Text.Json.JsonValueKind.Number
                        ? promProp.GetDecimal()
                        : decimal.TryParse(promProp.GetString(), System.Globalization.NumberStyles.Any,
                            System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

                    if (valorBackup > 0)
                    {
                        var fechaAct = json.TryGetProperty("fechaActualizacion", out var fProp) && fProp.GetString()?.Length >= 10
                            ? fProp.GetString()!.Substring(0, 10)
                            : DateTime.UtcNow.AddHours(-4).ToString("yyyy-MM-dd");

                        return Ok(new
                        {
                            fechaValor = fechaAct,
                            valor = Math.Round(valorBackup, 4),
                            fuente = "BCV Respaldo"
                        });
                    }
                }
            }
            catch (Exception exBackup)
            {
                return Ok(new
                {
                    fechaValor = (string?)null,
                    valor = (decimal?)null,
                    fuente = "N/A",
                    detalleError = $"BCV: {errorBcvDirecto} | Respaldo: {exBackup.Message}"
                });
            }

            return Ok(new
            {
                fechaValor = (string?)null,
                valor = (decimal?)null,
                fuente = "N/A",
                detalleError = errorBcvDirecto
            });
        }

        [HttpPost("importar-historico-bcv")]
        [Authorize]
        public async Task<IActionResult> ImportarHistoricoBcv(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromBody] RangoHistoricoDto? body)
        {
            if (!await _access.EsAdminSistemaAsync(User))
                return Forbid();
            var hoyVzla = DateTime.UtcNow.AddHours(-4).Date;
            var mesInicioTrimestre = ((hoyVzla.Month - 1) / 3) * 3 + 1;

            var fechaDesde = (desde ?? body?.Desde ?? new DateTime(hoyVzla.Year, mesInicioTrimestre, 1)).Date;
            var fechaHasta = (hasta ?? body?.Hasta ?? hoyVzla).Date;

            if (fechaHasta < fechaDesde)
                return BadRequest(new { message = "La fecha 'hasta' no puede ser anterior a 'desde'." });

            try
            {
                // Serie histórica oficial desde ve.dolarapi.com (accesible desde el VPS,
                // a diferencia de www.bcv.org.ve que suele estar bloqueado).
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                var serie = await http.GetFromJsonAsync<List<System.Text.Json.JsonElement>>(
                    "https://ve.dolarapi.com/v1/historicos/dolares/oficial");

                if (serie == null || serie.Count == 0)
                    return StatusCode(502, new { message = "La fuente histórica oficial devolvió una lista vacía." });

                // Cargar FECHAS VALOR ya existentes de tasa BCV en el rango para evitar
                // duplicados (el índice único se define sobre FechaVigencia, no sobre
                // FechaRegistro).
                var fechasExistentes = await _context.TasaDeCambio
                    .Where(t => t.NombreTasa == "BCV"
                             && t.FechaVigencia.Date >= fechaDesde
                             && t.FechaVigencia.Date <= fechaHasta)
                    .Select(t => t.FechaVigencia.Date)
                    .ToListAsync();

                var conjuntoExistentes = new HashSet<DateTime>(fechasExistentes);
                int guardadas = 0;
                int omitidas = 0;

                foreach (var item in serie)
                {
                    if (!item.TryGetProperty("fecha", out var fechaProp) ||
                        !DateTime.TryParse(fechaProp.GetString(), out var fechaItem))
                        continue;

                    var dia = fechaItem.Date;
                    if (dia < fechaDesde || dia > fechaHasta)
                        continue;

                    decimal valor = 0m;
                    if (item.TryGetProperty("promedio", out var promProp) && promProp.ValueKind == System.Text.Json.JsonValueKind.Number)
                        valor = promProp.GetDecimal();
                    else if (item.TryGetProperty("venta", out var ventaProp) && ventaProp.ValueKind == System.Text.Json.JsonValueKind.Number)
                        valor = ventaProp.GetDecimal();

                    if (valor <= 0) continue;

                    if (conjuntoExistentes.Contains(dia))
                    {
                        omitidas++;
                        continue;
                    }

                    _context.TasaDeCambio.Add(new TasaDeCambio
                    {
                        Tasa = Math.Round(valor, 4),
                        FechaVigencia = dia,
                        NombreTasa = "BCV",
                        MonedaOrigen = "USD",
                        MonedaDestino = "VES",
                        FactorSugerido = 1m,
                        FechaRegistro = DateTime.UtcNow,
                        UsuarioRegistro = User?.Identity?.Name ?? "Importador_BCV",
                        EmpresaId = null
                    });

                    conjuntoExistentes.Add(dia);
                    guardadas++;
                }

                if (guardadas > 0)
                    await _context.SaveChangesAsync();

                return Ok(new
                {
                    guardadas,
                    omitidas,
                    desde = fechaDesde.ToString("yyyy-MM-dd"),
                    hasta = fechaHasta.ToString("yyyy-MM-dd"),
                    fuente = "BCV Histórico Respaldo"
                });
            }
            catch (Exception ex)
            {
                return StatusCode(502, new
                {
                    message = $"Error al procesar el histórico BCV: {ex.InnerException?.Message ?? ex.Message}"
                });
            }
        }

        [HttpGet("comparativa-compras")]
        [Authorize]
        public async Task<IActionResult> GetComparativa([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");
            try 
            {
                var listaTasas = await _context.TasaDeCambio
                    .Where(t => t.Tasa > 0 && (t.EmpresaId == empresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.FechaVigencia)
                    .Take(15)
                    .ToListAsync();

                if (listaTasas == null || !listaTasas.Any()) return Ok(new List<object>());

                var resultado = listaTasas.Select(t => new {
                    idTasa = t.IdTasa,
                    nombreTasa = string.IsNullOrEmpty(t.NombreTasa) ? "General" : t.NombreTasa,
                    tasa = t.Tasa,
                    fecha = t.FechaVigencia.ToString("dd/MM/yyyy hh:mm tt")
                });

                return Ok(resultado);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error interno: {ex.Message}");
            }
        }

        private async Task SincronizarPreciosVes(decimal tasa, int empresaId)
        {
            var unidades = await _context.ProductosUnidad
                .Where(u => u.Producto.EmpresaId == empresaId)
                .ToListAsync();
            foreach (var u in unidades)
            {
                u.CostoUnitarioMonedaExt = u.CostoUnitarioMonedaBase * tasa;
                u.PrecioMonedaExt = Math.Round((u.PrecioMonedaBase ?? 0) * tasa, 2);
                if (u.Precio2MonedaBase.HasValue)
                    u.Precio2MonedaExt = Math.Round(u.Precio2MonedaBase.Value * tasa, 2);
                if (u.Precio3MonedaBase.HasValue)
                    u.Precio3MonedaExt = Math.Round(u.Precio3MonedaBase.Value * tasa, 2);
            }
            await _context.SaveChangesAsync();
        }
    }

    public class TasaRegistroDTO
    {
        [JsonPropertyName("valorTasa")]
    public decimal ValorTasa { get; set; }

    [JsonPropertyName("nombreTasa")]
    public string? NombreTasa { get; set; }

    [JsonPropertyName("monedaOrigen")] // Campo nuevo para la proporción
    public string? MonedaOrigen { get; set; }

    [JsonPropertyName("monedaDestino")]
    public string? MonedaDestino { get; set; }

    [JsonPropertyName("factorSugerido")]
    public decimal? FactorSugerido { get; set; }

    [JsonPropertyName("usuario")]
    public string? Usuario { get; set; }
    [JsonPropertyName("empresaId")]
    public int? EmpresaId { get; set; }

    [JsonPropertyName("fechaVigencia")]
    public DateTime? FechaVigencia { get; set; }
    }

    /// <summary>Rango de fechas para la importación histórica del BCV.</summary>
    public record RangoHistoricoDto(DateTime? Desde, DateTime? Hasta);
}
