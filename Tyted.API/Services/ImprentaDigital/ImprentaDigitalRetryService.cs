#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tyted.API.Services.ImprentaDigital;

/// <summary>
/// Worker en segundo plano que reintenta documentos en estado PENDIENTE o ERROR_RED
/// cumpliendo estrictamente el delay mínimo de 30 segundos entre intentos.
/// </summary>
public class ImprentaDigitalRetryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ImprentaDigitalRetryService> _logger;

    public ImprentaDigitalRetryService(
        IServiceScopeFactory scopeFactory,
        ILogger<ImprentaDigitalRetryService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
                using var scope = _scopeFactory.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<ImprentaDigitalService>();
                await svc.ProcesarPendientesReintentoAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error en ciclo de ImprentaDigitalRetryService.");
            }
        }
    }
}
