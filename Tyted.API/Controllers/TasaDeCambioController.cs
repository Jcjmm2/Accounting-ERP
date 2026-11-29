using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Models;
using System.Text.Json.Serialization;
using System.Globalization;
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

        public TasaDeCambioController(TytedContext context, BcvTasaService bcvService)
        {
            _context = context;
            _bcv = bcvService;
        }

        private DateTime GetVenezuelaTime()
        {
            TimeZoneInfo tz;
            try { tz = TimeZoneInfo.FindSystemTimeZoneById("Venezuela Standard Time"); }
            catch { tz = TimeZoneInfo.FindSystemTimeZoneById("America/Caracas"); }
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<ActionResult<IEnumerable<TasaDeCambio>>> GetHistorial()
        {
            return await _context.TasaDeCambio.OrderByDescending(t => t.FechaVigencia).ToListAsync();
        }

        [HttpPost("registrar-nueva-tasa")]
        [Authorize] // Escritura solo para usuarios autenticados; las lecturas GET siguen públicas
        public async Task<IActionResult> RegistrarTasa([FromBody] TasaRegistroDTO modelo)
        {
            // Validación de entrada para evitar registros en cero
            if (modelo == null || modelo.ValorTasa <= 0) 
                return BadRequest("Tasa inválida");

            var nuevaTasa = new TasaDeCambio
            {
                Tasa = modelo.ValorTasa,
                // Factor de conversión: valor explícito del frontend nuevo o, en su
                // defecto, la propia tasa (compatibilidad). Ya NO se guarda el factor
                // en MonedaOrigen.
                FactorSugerido = modelo.FactorSugerido ?? modelo.ValorTasa,
                FechaVigencia = GetVenezuelaTime(),
                NombreTasa = modelo.NombreTasa ?? "General",
                MonedaOrigen = "USD",
                MonedaDestino = modelo.MonedaDestino ?? "VES",
                UsuarioRegistro = modelo.Usuario ?? "Admin_POS",
                FechaRegistro = DateTime.UtcNow,
                EmpresaId = null
            };

            _context.TasaDeCambio.Add(nuevaTasa);
            await _context.SaveChangesAsync();

            // Solo sincronizamos el inventario completo si la tasa es la base USDT
            if (nuevaTasa.NombreTasa.ToUpper() == "USDT")
            {
                await SincronizarPreciosVes(nuevaTasa.Tasa);
            }

            return Ok(new { 
                valor = nuevaTasa.Tasa, 
                nombre = nuevaTasa.NombreTasa,
                origen = nuevaTasa.MonedaOrigen 
            });
        }

        [HttpGet("ultima")]
        [AllowAnonymous]
        public async Task<IActionResult> GetUltimaTasa()
        {
            var tasaActual = await _context.TasaDeCambio
                .Where(t => t.Tasa > 0 && t.NombreTasa == "USDT") // Priorizamos USDT como base
                .OrderByDescending(t => t.FechaVigencia)
                .FirstOrDefaultAsync();

            if (tasaActual == null) return Ok(new { valor = 1.0m });

            return Ok(new { valor = tasaActual.Tasa, fecha = tasaActual.FechaVigencia });
        }

        [HttpGet("bcv-vigente")]
        [AllowAnonymous]
        public async Task<IActionResult> GetTasaBcvVigente()
        {
            var tasa = await _bcv.ObtenerTasaVigenteAsync();
            if (tasa == null)
                return Ok(new { fechaValor = (string?)null, valor = (decimal?)null, fuente = "N/A" });

            return Ok(new
            {
                fechaValor = tasa.FechaValor.ToString("yyyy-MM-dd"),
                valor = tasa.Valor,
                fuente = tasa.Fuente
            });
        }

        [HttpPost("importar-historico-bcv")]
        [Authorize(Roles = "AdministradorSistema,Administrador,Analista")]
        public async Task<IActionResult> ImportarHistoricoBcv()
        {
            try
            {
                var tasas = await _bcv.ObtenerTasasTrimestreActualAsync();
                if (tasas.Count == 0)
                    return BadRequest("No se pudieron obtener tasas del BCV para el trimestre actual.");

                int guardadas = await _bcv.GuardarTasasAsync(tasas);
                return Ok(new
                {
                    guardadas,
                    desde = tasas.Last().FechaValor.ToString("yyyy-MM-dd"),
                    hasta = tasas.First().FechaValor.ToString("yyyy-MM-dd")
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("comparativa-compras")]
        [AllowAnonymous]
        public async Task<IActionResult> GetComparativa()
        {
            try 
            {
                var listaTasas = await _context.TasaDeCambio
                    .Where(t => t.Tasa > 0)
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

        private async Task SincronizarPreciosVes(decimal tasa)
        {
            var unidades = await _context.ProductosUnidad.ToListAsync();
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
    }
}