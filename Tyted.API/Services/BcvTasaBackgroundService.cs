namespace Tyted.API.Services;

/// <summary>
/// Servicio en segundo plano que captura automáticamente las tasas oficiales del
/// BCV a las 13:30 y 17:30 (hora de Venezuela) de lunes a viernes, de modo que
/// los contadores siempre tengan la tasa cargada sin intervención manual.
/// </summary>
public class BcvTasaBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BcvTasaBackgroundService> _logger;

    public BcvTasaBackgroundService(IServiceScopeFactory scopeFactory, ILogger<BcvTasaBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var ahoraVet = ObtenerHoraVenezuela();
            var proximo = CalcularProximaEjecucion(ahoraVet);
            var espera = proximo - ahoraVet;

            if (espera > TimeSpan.Zero)
            {
                try { await Task.Delay(espera, stoppingToken); }
                catch (TaskCanceledException) { break; }
            }

            if (stoppingToken.IsCancellationRequested) break;

            try
            {
                // BcvTasaService está registrado como Scoped: se crea un scope por
                // ejecución para no alargar la vida del DbContext más de lo debido.
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<BcvTasaService>();
                var tasas = await service.ObtenerTasasTrimestreActualAsync();
                if (tasas.Count > 0)
                {
                    var guardadas = await service.GuardarTasasAsync(tasas);
                    _logger.LogInformation("[BCV_JOB] {guardadas} tasa(s) BCV actualizada(s).", guardadas);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[BCV_JOB] Error capturando tasas BCV.");
            }

            // Evita re-ejecutar repetidamente dentro de la misma ventana.
            try { await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken); }
            catch (TaskCanceledException) { break; }
        }
    }

    private static DateTime ObtenerHoraVenezuela()
    {
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById("Venezuela Standard Time"); }
        catch { tz = TimeZoneInfo.FindSystemTimeZoneById("America/Caracas"); }
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
    }

    /// <summary>
    /// Próxima ventana de ejecución (13:30 o 17:30 VET) en día hábil (lunes a
    /// viernes). Si hoy ya pasaron ambas, se programa la primera del día hábil siguiente.
    /// </summary>
    private static DateTime CalcularProximaEjecucion(DateTime ahora)
    {
        var hoy = ahora.Date;
        var candidatos = new[]
        {
            hoy.AddHours(13).AddMinutes(30),
            hoy.AddHours(17).AddMinutes(30)
        }.Where(h => h > ahora).ToList();

        if (candidatos.Count > 0) return candidatos.Min();

        var dia = hoy.AddDays(1);
        while (dia.DayOfWeek == DayOfWeek.Saturday || dia.DayOfWeek == DayOfWeek.Sunday)
            dia = dia.AddDays(1);
        return dia.AddHours(13).AddMinutes(30);
    }
}