#nullable enable
using Tyted.API.Helpers;

namespace Tyted.API.Services;

/// <summary>
/// Tarea programada que consulta y cachea el tipo de cambio BCV al arrancar la
/// API y en las ventanas horarias 06:00, 07:30, 12:00 y 17:30 hora Venezuela (VET),
/// con hasta 2 reintentos espaciados 30s ante fallos SSL o timeout.
/// </summary>
public class BcvSyncBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BcvSyncBackgroundService> _logger;

    private static readonly TimeSpan[] VentanasVet =
    [
        new TimeSpan(6, 0, 0),
        new TimeSpan(7, 30, 0),
        new TimeSpan(12, 0, 0),
        new TimeSpan(17, 30, 0)
    ];

    public BcvSyncBackgroundService(IServiceScopeFactory scopeFactory, ILogger<BcvSyncBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Lectura inicial al arrancar la aplicación (tolerante a fallos)
        await EjecutarLecturaConReintentosAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var ahoraVet = FechaVenezuelaHelper.AhoraVenezuela();
            var proximo = CalcularProximaEjecucion(ahoraVet);
            var espera = proximo - ahoraVet;

            if (espera > TimeSpan.Zero)
            {
                try { await Task.Delay(espera, stoppingToken); }
                catch (TaskCanceledException) { break; }
            }

            if (stoppingToken.IsCancellationRequested) break;

            await EjecutarLecturaConReintentosAsync(stoppingToken);

            // Margen de 2 minutos para no repetir la misma ventana
            try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); }
            catch (TaskCanceledException) { break; }
        }
    }

    private async Task EjecutarLecturaConReintentosAsync(CancellationToken stoppingToken)
    {
        const int maxIntentos = 3; // 1 intento inicial + 2 reintentos espaciados 30s
        for (int intento = 1; intento <= maxIntentos && !stoppingToken.IsCancellationRequested; intento++)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var liveService = scope.ServiceProvider.GetRequiredService<IBcvVigenteProvider>();
                var cache = await liveService.ConsultarYGuardarCacheAsync(TimeSpan.FromSeconds(12), stoppingToken);
                if (cache.Exitosa)
                {
                    _logger.LogInformation(
                        "[BCV_SYNC] Tasa cacheada: {Valor} ({Fuente}, FechaValor: {FechaValor}) en intento {Intento}.",
                        cache.ValorBcv, cache.Fuente, cache.FechaValorBcv, intento);
                    return;
                }

                _logger.LogWarning(
                    "[BCV_SYNC] Lectura sin resultado en intento {Intento}/{Max}: {Error}",
                    intento, maxIntentos, cache.DetalleError);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "[BCV_SYNC] Fallo en intento {Intento}/{Max}.", intento, maxIntentos);
            }

            if (intento < maxIntentos)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
                catch (TaskCanceledException) { break; }
            }
        }
    }

    internal static DateTime CalcularProximaEjecucion(DateTime ahoraVet)
    {
        var hoy = ahoraVet.Date;
        foreach (var ventana in VentanasVet)
        {
            var candidato = hoy.Add(ventana);
            if (candidato > ahoraVet) return candidato;
        }
        return hoy.AddDays(1).Add(VentanasVet[0]);
    }
}
