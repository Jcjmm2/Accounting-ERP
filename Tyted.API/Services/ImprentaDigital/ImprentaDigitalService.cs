#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services.ImprentaDigital;

public sealed class ResultadoReintentoDigital
{
    public bool EnDelay30s { get; init; }
    public int SegundosRestantes { get; init; }
    public string EstadoTimbrado { get; init; } = "PENDIENTE";
    public string? NumeroControl { get; init; }
    public string? CodigoRespuestaApi { get; init; }
    public string? Mensaje { get; init; }
}

/// <summary>
/// Orquestación transaccional, bitácora idempotente (DocumentosDigitalesLogs),
/// reconciliación con /api/EstadoDocumento ante 201/timeouts, PDF oficial,
/// envío/rastreo de correo y regla estricta de delay mínimo de 30 segundos.
/// </summary>
public class ImprentaDigitalService
{
    public static readonly TimeSpan DelayMinimoReintento = TimeSpan.FromSeconds(30);
    public const int MaxIntentosAutomaticos = 10;

    private readonly TytedContext _context;
    private readonly IImprentaDigitalProvider _provider;
    private readonly ILogger<ImprentaDigitalService> _logger;

    public ImprentaDigitalService(
        TytedContext context,
        IImprentaDigitalProvider provider,
        ILogger<ImprentaDigitalService> logger)
    {
        _context = context;
        _provider = provider;
        _logger = logger;
    }

    private async Task<Venta?> CargarVentaCompletaParaDigitalAsync(int ventaId, int empresaId, CancellationToken ct)
    {
        return await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.Detalles)
            .Include(v => v.Pagos)
            .Include(v => v.FacturaOrigen)
            .FirstOrDefaultAsync(v => v.VentaId == ventaId && v.EmpresaId == empresaId, ct);
    }

    private async Task<(Dictionary<int, string?> UnidMap, Dictionary<int, Medico> MedMap)> CargarLookupsMapperAsync(
        Venta venta,
        CancellationToken ct)
    {
        var idUnids = venta.Detalles.Where(d => d.IdProductoUnidad.HasValue).Select(d => d.IdProductoUnidad!.Value).Distinct().ToList();
        var unidMap = idUnids.Count > 0
            ? await _context.ProductosUnidad
                .AsNoTracking()
                .Include(pu => pu.UnidadMedida)
                .Where(pu => idUnids.Contains(pu.IdProductoUnidad))
                .ToDictionaryAsync(pu => pu.IdProductoUnidad, pu => pu.UnidadMedida != null ? pu.UnidadMedida.CodigoUnece : null, ct)
            : new Dictionary<int, string?>();

        var medIds = venta.Detalles.Where(d => d.MedicoId.HasValue && d.MedicoId.Value > 0).Select(d => d.MedicoId!.Value).Distinct().ToList();
        var medMap = medIds.Count > 0
            ? await _context.Medicos.AsNoTracking()
                .Where(m => m.EmpresaId == venta.EmpresaId && medIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, ct)
            : new Dictionary<int, Medico>();

        return (unidMap, medMap);
    }

    public async Task<DocumentoDigitalLog> TimbrarVentaRecienCreadaAsync(int ventaId, int empresaId, CancellationToken ct = default)
    {
        var venta = await CargarVentaCompletaParaDigitalAsync(ventaId, empresaId, ct)
            ?? throw new InvalidOperationException($"Venta #{ventaId} no encontrada.");

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Activa, ct)
            ?? throw new InvalidOperationException("No existe una configuración activa de Imprenta Digital para esta empresa.");

        var txId = !string.IsNullOrWhiteSpace(venta.TransaccionIdDigital)
            ? venta.TransaccionIdDigital!
            : $"EMP{empresaId}-VTA{venta.VentaId}";
        venta.TransaccionIdDigital = txId;
        venta.Serie = config.Serie;

        var tipoDocCodigo = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento);
        var log = new DocumentoDigitalLog
        {
            EmpresaId = empresaId,
            VentaId = venta.VentaId,
            TipoDocumento = tipoDocCodigo,
            TransaccionId = txId,
            EstadoTimbrado = "PENDIENTE",
            Intentos = 0,
            FechaCreacionUtc = DateTime.UtcNow
        };
        _context.DocumentosDigitalesLogs.Add(log);
        await _context.SaveChangesAsync(ct);

        await EjecutarCicloTimbradoAsync(venta, config, log, consultarEstadoPrimero: false, ct);
        return log;
    }

    public async Task<ResultadoReintentoDigital> ReintentarTimbradoAsync(
        int ventaId,
        int empresaId,
        bool validarDelay30s = true,
        CancellationToken ct = default)
    {
        var venta = await CargarVentaCompletaParaDigitalAsync(ventaId, empresaId, ct)
            ?? throw new InvalidOperationException("El documento no existe en esta empresa.");

        if (!string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El documento no fue emitido bajo modalidad DIGITAL.");

        if (string.Equals(venta.EstadoTimbradoDigital, "TIMBRADO", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(venta.NumeroControl))
        {
            return new ResultadoReintentoDigital
            {
                EstadoTimbrado = "TIMBRADO",
                NumeroControl = venta.NumeroControl,
                CodigoRespuestaApi = "200",
                Mensaje = "El documento ya se encuentra timbrado."
            };
        }

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Activa, ct)
            ?? throw new InvalidOperationException("No existe una configuración activa de Imprenta Digital para esta empresa.");

        var log = await _context.DocumentosDigitalesLogs
            .Where(l => l.EmpresaId == empresaId && l.VentaId == ventaId)
            .OrderByDescending(l => l.Id)
            .FirstOrDefaultAsync(ct);

        if (log == null)
        {
            log = new DocumentoDigitalLog
            {
                EmpresaId = empresaId,
                VentaId = ventaId,
                TipoDocumento = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento),
                TransaccionId = !string.IsNullOrWhiteSpace(venta.TransaccionIdDigital)
                    ? venta.TransaccionIdDigital!
                    : $"EMP{empresaId}-VTA{venta.VentaId}",
                EstadoTimbrado = venta.EstadoTimbradoDigital ?? "PENDIENTE",
                FechaCreacionUtc = DateTime.UtcNow
            };
            _context.DocumentosDigitalesLogs.Add(log);
            await _context.SaveChangesAsync(ct);
        }

        if (validarDelay30s && log.UltimoIntentoUtc.HasValue)
        {
            var transcurrido = DateTime.UtcNow - log.UltimoIntentoUtc.Value;
            if (transcurrido < DelayMinimoReintento)
            {
                var restantes = (int)Math.Ceiling((DelayMinimoReintento - transcurrido).TotalSeconds);
                return new ResultadoReintentoDigital
                {
                    EnDelay30s = true,
                    SegundosRestantes = Math.Max(1, restantes),
                    EstadoTimbrado = log.EstadoTimbrado,
                    CodigoRespuestaApi = log.CodigoRespuestaApi,
                    Mensaje = $"Debe esperar {Math.Max(1, restantes)} segundo(s) antes de reintentar contra TFHKA (regla de prevención de duplicados)."
                };
            }
        }

        await EjecutarCicloTimbradoAsync(venta, config, log, consultarEstadoPrimero: true, ct);

        return new ResultadoReintentoDigital
        {
            EnDelay30s = false,
            EstadoTimbrado = log.EstadoTimbrado,
            NumeroControl = log.NumeroControlAsignado,
            CodigoRespuestaApi = log.CodigoRespuestaApi,
            Mensaje = log.MensajeRespuesta
        };
    }

    private async Task EjecutarCicloTimbradoAsync(
        Venta venta,
        ConfiguracionImprentaDigital config,
        DocumentoDigitalLog log,
        bool consultarEstadoPrimero,
        CancellationToken ct)
    {
        var tipoDocCodigo = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento);
        var serie = venta.Serie ?? config.Serie ?? string.Empty;
        var txId = !string.IsNullOrWhiteSpace(venta.TransaccionIdDigital)
            ? venta.TransaccionIdDigital!
            : $"EMP{venta.EmpresaId}-VTA{venta.VentaId}";

        ResultadoEmisionDigital? resultado = null;

        if (consultarEstadoPrimero)
        {
            var estRes = await _provider.ConsultarEstadoDocumentoAsync(
                config, tipoDocCodigo, venta.NumeroFactura, serie, txId, ct);
            if (estRes.EstadoTimbrado == "TIMBRADO" && !string.IsNullOrWhiteSpace(estRes.NumeroControl))
            {
                resultado = estRes;
            }
        }

        if (resultado == null)
        {
            TfhkaDocumentoEnvelope envelope;
            try
            {
                var (unidMap, medMap) = await CargarLookupsMapperAsync(venta, ct);
                envelope = TfhkaDocumentoMapper.ConstruirEnvelope(venta, config, unidMap, medMap);
            }
            catch (InvalidOperationException ex)
            {
                // Error de datos locales antes de enviar -> RECHAZADO (sin reintentos automáticos)
                log.Intentos += 1;
                log.UltimoIntentoUtc = DateTime.UtcNow;
                log.ProximoReintentoUtc = null;
                log.EstadoTimbrado = "RECHAZADO";
                log.CodigoRespuestaApi = "400";
                log.MensajeRespuesta = Truncar(ex.Message, 1000);
                venta.EstadoTimbradoDigital = "RECHAZADO";
                await _context.SaveChangesAsync(ct);
                return;
            }

            resultado = await _provider.EmitirDocumentoAsync(config, envelope, ct);

            // Ante 201 (duplicado) o timeout/5xx, consultar /api/EstadoDocumento inmediatamente
            if (resultado.EsDuplicado201 || resultado.EsErrorRedO5xx)
            {
                var est = await _provider.ConsultarEstadoDocumentoAsync(
                    config, tipoDocCodigo, venta.NumeroFactura, serie, txId, ct);
                if (est.EstadoTimbrado == "TIMBRADO" && !string.IsNullOrWhiteSpace(est.NumeroControl))
                {
                    resultado = est;
                }
            }
        }

        log.Intentos += 1;
        log.UltimoIntentoUtc = DateTime.UtcNow;
        log.RequestJson = resultado.RequestJson ?? log.RequestJson;
        log.ResponseJson = resultado.ResponseJson ?? log.ResponseJson;
        log.CodigoRespuestaApi = resultado.CodigoRespuestaApi;
        log.MensajeRespuesta = Truncar(resultado.Mensaje, 1000);
        log.EstadoTimbrado = resultado.EstadoTimbrado;

        if (resultado.EstadoTimbrado == "TIMBRADO" && !string.IsNullOrWhiteSpace(resultado.NumeroControl))
        {
            log.NumeroControlAsignado = resultado.NumeroControl;
            log.RangoAsignado = Truncar(resultado.RangoAsignado, 60);
            log.FechaAsignacionControl = Truncar(resultado.FechaAsignacionControl, 20);
            log.HoraAsignacionControl = Truncar(resultado.HoraAsignacionControl, 20);
            log.UrlPdfOficial = Truncar(resultado.UrlPdfOficial, 500);
            log.ProximoReintentoUtc = null;

            venta.NumeroControl = resultado.NumeroControl;
            venta.FechaAsignacionControl = log.FechaAsignacionControl;
            venta.HoraAsignacionControl = log.HoraAsignacionControl;
            venta.EstadoTimbradoDigital = "TIMBRADO";
        }
        else if (resultado.EstadoTimbrado == "RECHAZADO")
        {
            // Rechazo 203/205/400: NO se encola para reintento automático
            log.ProximoReintentoUtc = null;
            venta.EstadoTimbradoDigital = "RECHAZADO";
        }
        else
        {
            // ERROR_RED / timeout / 5xx: programar reintento cumpliendo delay mínimo de 30 s
            log.EstadoTimbrado = "ERROR_RED";
            log.ProximoReintentoUtc = DateTime.UtcNow.Add(DelayMinimoReintento);
            venta.EstadoTimbradoDigital = "ERROR_RED";
        }

        await _context.SaveChangesAsync(ct);
    }

    public async Task<ResultadoDescargaPdfDigital> DescargarPdfOficialAsync(int ventaId, int empresaId, CancellationToken ct = default)
    {
        var venta = await _context.Ventas.AsNoTracking()
            .FirstOrDefaultAsync(v => v.VentaId == ventaId && v.EmpresaId == empresaId, ct)
            ?? throw new InvalidOperationException("Documento no encontrado.");

        if (!string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Este documento no es de emisión digital.");

        if (!string.Equals(venta.EstadoTimbradoDigital, "TIMBRADO", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El documento aún no ha sido timbrado ante TFHKA.");

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Activa, ct)
            ?? throw new InvalidOperationException("No existe configuración activa de Imprenta Digital.");

        var tipoDoc = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento);
        return await _provider.DescargarPdfAsync(config, tipoDoc, venta.NumeroFactura, venta.Serie ?? config.Serie, ct);
    }

    public async Task<ResultadoCorreoDigital> EnviarCorreoAsync(
        int ventaId,
        int empresaId,
        List<string>? correosManual,
        CancellationToken ct = default)
    {
        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .FirstOrDefaultAsync(v => v.VentaId == ventaId && v.EmpresaId == empresaId, ct)
            ?? throw new InvalidOperationException("Documento no encontrado.");

        if (!string.Equals(venta.EstadoTimbradoDigital, "TIMBRADO", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Solo se puede enviar correo de documentos timbrados.");

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Activa, ct)
            ?? throw new InvalidOperationException("No existe configuración activa de Imprenta Digital.");

        var destinos = (correosManual ?? new List<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (destinos.Count == 0 && !string.IsNullOrWhiteSpace(venta.Cliente?.Email))
            destinos.Add(venta.Cliente.Email.Trim());

        if (destinos.Count == 0)
            throw new InvalidOperationException("El cliente no tiene correo electrónico configurado; indique al menos un destinatario.");

        var tipoDoc = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento);
        var res = await _provider.EnviarCorreoAsync(config, tipoDoc, venta.NumeroFactura, venta.Serie ?? config.Serie, destinos, ct);

        var log = await _context.DocumentosDigitalesLogs
            .Where(l => l.EmpresaId == empresaId && l.VentaId == ventaId)
            .OrderByDescending(l => l.Id)
            .FirstOrDefaultAsync(ct);
        if (log != null)
        {
            log.EstadoCorreo = res.EstadoCorreo;
            log.FechaUltimoCorreoUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
        }

        return res;
    }

    public async Task<ResultadoCorreoDigital> RastrearCorreoAsync(
        int ventaId,
        int empresaId,
        CancellationToken ct = default)
    {
        var venta = await _context.Ventas.AsNoTracking()
            .FirstOrDefaultAsync(v => v.VentaId == ventaId && v.EmpresaId == empresaId, ct)
            ?? throw new InvalidOperationException("Documento no encontrado.");

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Activa, ct)
            ?? throw new InvalidOperationException("No existe configuración activa de Imprenta Digital.");

        var tipoDoc = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento);
        var res = await _provider.RastrearCorreoAsync(config, tipoDoc, venta.NumeroFactura, venta.Serie ?? config.Serie, ct);

        var log = await _context.DocumentosDigitalesLogs
            .Where(l => l.EmpresaId == empresaId && l.VentaId == ventaId)
            .OrderByDescending(l => l.Id)
            .FirstOrDefaultAsync(ct);
        if (log != null)
        {
            log.EstadoCorreo = res.EstadoCorreo;
            log.FechaUltimoCorreoUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
        }

        return res;
    }

    public async Task<int> ProcesarPendientesReintentoAsync(CancellationToken ct = default)
    {
        var ahora = DateTime.UtcNow;
        var limiteUltimoIntento = ahora.Subtract(DelayMinimoReintento);

        var candidatos = await _context.DocumentosDigitalesLogs
            .AsNoTracking()
            .Where(l => (l.EstadoTimbrado == "PENDIENTE" || l.EstadoTimbrado == "ERROR_RED")
                && l.Intentos < MaxIntentosAutomaticos
                && (l.UltimoIntentoUtc == null || l.UltimoIntentoUtc <= limiteUltimoIntento)
                && (l.ProximoReintentoUtc == null || l.ProximoReintentoUtc <= ahora))
            .OrderBy(l => l.UltimoIntentoUtc ?? l.FechaCreacionUtc)
            .Take(20)
            .Select(l => new { l.VentaId, l.EmpresaId })
            .Distinct()
            .ToListAsync(ct);

        int procesados = 0;
        foreach (var item in candidatos)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                await ReintentarTimbradoAsync(item.VentaId, item.EmpresaId, validarDelay30s: true, ct);
                procesados++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Fallo reintentando timbrado automático para Venta {VentaId} (Empresa {EmpresaId}).", item.VentaId, item.EmpresaId);
            }
        }
        return procesados;
    }

    public async Task SincronizarRetencionIvaAsync(int retencionId, int empresaId, CancellationToken ct = default)
    {
        var retencion = await _context.RetencionesIvaRecibidas
            .Include(r => r.Detalles)
            .FirstOrDefaultAsync(r => r.Id == retencionId && r.EmpresaId == empresaId, ct);

        if (retencion == null)
            throw new InvalidOperationException("La retención de IVA recibida no existe en esta empresa.");

        var ventaIds = retencion.Detalles
            .Where(d => d.VentaId.HasValue && d.VentaId.Value > 0)
            .Select(d => d.VentaId!.Value)
            .Distinct()
            .ToList();

        var ventasDigitales = ventaIds.Count > 0
            ? await _context.Ventas.AsNoTracking()
                .Where(v => v.EmpresaId == empresaId
                    && ventaIds.Contains(v.VentaId)
                    && v.FormatoEmision == "DIGITAL"
                    && v.EstadoTimbradoDigital == "TIMBRADO"
                    && v.NumeroControl != null
                    && v.NumeroControl != "")
                .ToDictionaryAsync(v => v.VentaId, ct)
            : new Dictionary<int, Venta>();

        if (ventasDigitales.Count == 0)
        {
            retencion.SincronizadoImprentaDigital = false;
            retencion.EstadoImprentaDigital = "NO_APLICA";
            retencion.MensajeImprentaDigital = null;
            retencion.FechaSincronizacionDigitalUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return;
        }

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Activa, ct);

        if (config == null)
        {
            retencion.SincronizadoImprentaDigital = false;
            retencion.EstadoImprentaDigital = "ERROR";
            retencion.MensajeImprentaDigital = "Configuración de Imprenta Digital inactiva o inexistente para aplicar retención en TFHKA.";
            retencion.FechaSincronizacionDigitalUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return;
        }

        var errores = new List<string>();
        var exitos = 0;

        foreach (var det in retencion.Detalles.Where(d => d.VentaId.HasValue && ventasDigitales.ContainsKey(d.VentaId.Value)))
        {
            var venta = ventasDigitales[det.VentaId!.Value];
            var baseBs = det.BaseImponibleBs > 0m ? det.BaseImponibleBs : venta.SubtotalMonedaExt;
            var ivaBs = det.IvaFacturaBs > 0m ? det.IvaFacturaBs : venta.IvaMonedaExt;
            var req = new TfhkaAplicarRetencionRequest
            {
                Serie = venta.Serie ?? config.Serie ?? string.Empty,
                NumeroDocumento = venta.NumeroFactura,
                NumeroControl = venta.NumeroControl!,
                TotalRetencion = new TfhkaTotalRetencionDto
                {
                    TotalBaseImponible = Fmt2(baseBs),
                    NumeroCompRetencion = retencion.NumeroComprobante,
                    FechaEmisionCR = retencion.FechaComprobante.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    TotalIVA = Fmt2(ivaBs),
                    TotalRetenido = Fmt2(det.IvaRetenidoBs)
                }
            };

            ResultadoRetencionDigital res;
            try
            {
                res = await _provider.AplicarRetencionAsync(config, req, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error inesperado aplicando retención {Comp} sobre Venta {VentaId} en TFHKA.", retencion.NumeroComprobante, venta.VentaId);
                res = new ResultadoRetencionDigital { Exitoso = false, Mensaje = ex.Message, EsErrorRedO5xx = true };
            }

            _context.DocumentosDigitalesLogs.Add(new DocumentoDigitalLog
            {
                EmpresaId = empresaId,
                VentaId = venta.VentaId,
                TipoDocumento = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento),
                TransaccionId = Truncar($"RET-{retencion.NumeroComprobante}-V{venta.VentaId}", 64)!,
                EstadoTimbrado = res.Exitoso ? "TIMBRADO" : (res.EsErrorRedO5xx ? "ERROR_RED" : "RECHAZADO"),
                CodigoRespuestaApi = res.CodigoRespuestaApi,
                MensajeRespuesta = Truncar(res.Mensaje, 1000),
                NumeroControlAsignado = venta.NumeroControl,
                RequestJson = res.RequestJson,
                ResponseJson = res.ResponseJson,
                Intentos = 1,
                UltimoIntentoUtc = DateTime.UtcNow,
                FechaCreacionUtc = DateTime.UtcNow
            });

            if (res.Exitoso) exitos++;
            else errores.Add($"Fact. {venta.NumeroFactura}: {res.Mensaje}");
        }

        retencion.FechaSincronizacionDigitalUtc = DateTime.UtcNow;
        if (errores.Count == 0 && exitos > 0)
        {
            retencion.SincronizadoImprentaDigital = true;
            retencion.EstadoImprentaDigital = "SINCRONIZADA";
            retencion.MensajeImprentaDigital = $"Retención aplicada en TFHKA ({exitos} documento(s)).";
        }
        else
        {
            retencion.SincronizadoImprentaDigital = false;
            retencion.EstadoImprentaDigital = "ERROR";
            retencion.MensajeImprentaDigital = Truncar(string.Join(" | ", errores), 500);
        }

        await _context.SaveChangesAsync(ct);
    }

    public async Task EliminarRetencionImprentaAsync(int retencionId, int empresaId, CancellationToken ct = default)
    {
        var retencion = await _context.RetencionesIvaRecibidas
            .Include(r => r.Detalles)
            .FirstOrDefaultAsync(r => r.Id == retencionId && r.EmpresaId == empresaId, ct);

        if (retencion == null) return;

        var ventaIds = retencion.Detalles
            .Where(d => d.VentaId.HasValue && d.VentaId.Value > 0)
            .Select(d => d.VentaId!.Value)
            .Distinct()
            .ToList();

        var ventasDigitales = ventaIds.Count > 0
            ? await _context.Ventas.AsNoTracking()
                .Where(v => v.EmpresaId == empresaId
                    && ventaIds.Contains(v.VentaId)
                    && v.FormatoEmision == "DIGITAL"
                    && v.EstadoTimbradoDigital == "TIMBRADO"
                    && v.NumeroControl != null
                    && v.NumeroControl != "")
                .ToDictionaryAsync(v => v.VentaId, ct)
            : new Dictionary<int, Venta>();

        if (ventasDigitales.Count == 0)
            return;

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.Activa, ct);
        if (config == null)
        {
            retencion.EstadoImprentaDigital = "ERROR";
            retencion.MensajeImprentaDigital = "Configuración Imprenta Digital inactiva al intentar eliminar retención en TFHKA.";
            retencion.FechaSincronizacionDigitalUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return;
        }

        var errores = new List<string>();
        foreach (var det in retencion.Detalles.Where(d => d.VentaId.HasValue && ventasDigitales.ContainsKey(d.VentaId.Value)))
        {
            var venta = ventasDigitales[det.VentaId!.Value];
            var req = new TfhkaDocumentoRetencionClaveRequest
            {
                Serie = venta.Serie ?? config.Serie ?? string.Empty,
                TipoDocumento = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento),
                NumeroDocumento = venta.NumeroFactura,
                NumeroControl = venta.NumeroControl!
            };

            ResultadoRetencionDigital res;
            try
            {
                res = await _provider.EliminarRetencionAsync(config, req, ct);
            }
            catch (Exception ex)
            {
                res = new ResultadoRetencionDigital { Exitoso = false, Mensaje = ex.Message, EsErrorRedO5xx = true };
            }

            _context.DocumentosDigitalesLogs.Add(new DocumentoDigitalLog
            {
                EmpresaId = empresaId,
                VentaId = venta.VentaId,
                TipoDocumento = req.TipoDocumento,
                TransaccionId = Truncar($"DELRET-{retencion.NumeroComprobante}-V{venta.VentaId}", 64)!,
                EstadoTimbrado = res.Exitoso ? "ANULADO_DIGITAL" : "ERROR_RED",
                CodigoRespuestaApi = res.CodigoRespuestaApi,
                MensajeRespuesta = Truncar(res.Mensaje, 1000),
                NumeroControlAsignado = venta.NumeroControl,
                RequestJson = res.RequestJson,
                ResponseJson = res.ResponseJson,
                Intentos = 1,
                UltimoIntentoUtc = DateTime.UtcNow,
                FechaCreacionUtc = DateTime.UtcNow
            });

            if (!res.Exitoso)
                errores.Add($"Fact. {venta.NumeroFactura}: {res.Mensaje}");
        }

        retencion.FechaSincronizacionDigitalUtc = DateTime.UtcNow;
        if (errores.Count == 0)
        {
            retencion.SincronizadoImprentaDigital = false;
            retencion.EstadoImprentaDigital = "ELIMINADA";
            retencion.MensajeImprentaDigital = "Retención eliminada en TFHKA.";
        }
        else
        {
            retencion.EstadoImprentaDigital = "ERROR";
            retencion.MensajeImprentaDigital = Truncar(string.Join(" | ", errores), 500);
        }

        await _context.SaveChangesAsync(ct);
    }

    public async Task<bool> VerificarEstadoAntesDeAnularAsync(Venta venta, CancellationToken ct = default)
    {
        if (!string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.Equals(venta.EstadoTimbradoDigital, "TIMBRADO", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(venta.NumeroControl))
            return true;

        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == venta.EmpresaId && c.Activa, ct);
        if (config == null)
            return false;

        var tipoDoc = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento);
        var serie = venta.Serie ?? config.Serie ?? string.Empty;
        var txId = !string.IsNullOrWhiteSpace(venta.TransaccionIdDigital)
            ? venta.TransaccionIdDigital!
            : $"EMP{venta.EmpresaId}-VTA{venta.VentaId}";

        var est = await _provider.ConsultarEstadoDocumentoAsync(config, tipoDoc, venta.NumeroFactura, serie, txId, ct);
        if (est.EstadoTimbrado == "TIMBRADO" && !string.IsNullOrWhiteSpace(est.NumeroControl))
        {
            venta.NumeroControl = est.NumeroControl;
            venta.FechaAsignacionControl = est.FechaAsignacionControl;
            venta.HoraAsignacionControl = est.HoraAsignacionControl;
            venta.EstadoTimbradoDigital = "TIMBRADO";
            await _context.SaveChangesAsync(ct);
            return true;
        }

        // Cancelar reintentos pendientes en BD si no fue timbrado
        var logsPend = await _context.DocumentosDigitalesLogs
            .Where(l => l.EmpresaId == venta.EmpresaId && l.VentaId == venta.VentaId
                && (l.EstadoTimbrado == "PENDIENTE" || l.EstadoTimbrado == "ERROR_RED"))
            .ToListAsync(ct);
        foreach (var l in logsPend)
        {
            l.ProximoReintentoUtc = null;
            l.EstadoTimbrado = "RECHAZADO";
            l.MensajeRespuesta = Truncar("Cancelado localmente antes de timbrar.", 1000);
        }
        await _context.SaveChangesAsync(ct);
        return false;
    }

    public async Task<ResultadoAnulacionDigital> AnularDocumentoEnImprentaAsync(
        Venta venta,
        string motivoAnulacion,
        CancellationToken ct = default)
    {
        var config = await _context.ConfiguracionesImprentaDigital
            .FirstOrDefaultAsync(c => c.EmpresaId == venta.EmpresaId && c.Activa, ct);
        if (config == null)
        {
            return new ResultadoAnulacionDigital
            {
                Exitoso = false,
                RechazadoFiscal = true,
                CodigoRespuestaApi = "400",
                Mensaje = "No existe configuración activa de Imprenta Digital para transmitir la anulación."
            };
        }

        var ahoraVen = FechaVenezuelaHelper.AhoraVenezuela();
        var tipoDoc = TfhkaDocumentoMapper.MapearTipoDocumentoCodigo(venta.TipoDocumento);
        var req = new TfhkaAnularDocumentoRequest
        {
            Serie = venta.Serie ?? config.Serie ?? string.Empty,
            TipoDocumento = tipoDoc,
            NumeroDocumento = venta.NumeroFactura,
            MotivoAnulacion = Truncar(motivoAnulacion, 255) ?? "Anulación operativa",
            FechaAnulacion = ahoraVen.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            HoraAnulacion = ahoraVen.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture).ToLowerInvariant()
        };

        var res = await _provider.AnularDocumentoAsync(config, req, ct);

        _context.DocumentosDigitalesLogs.Add(new DocumentoDigitalLog
        {
            EmpresaId = venta.EmpresaId,
            VentaId = venta.VentaId,
            TipoDocumento = tipoDoc,
            TransaccionId = Truncar($"ANUL-VTA{venta.VentaId}-{DateTime.UtcNow:yyyyMMddHHmmss}", 64)!,
            EstadoTimbrado = res.Exitoso ? "ANULADO_DIGITAL" : (res.EsErrorRedO5xx ? "ERROR_RED" : "RECHAZADO"),
            CodigoRespuestaApi = res.CodigoRespuestaApi,
            MensajeRespuesta = Truncar(res.Mensaje, 1000),
            NumeroControlAsignado = venta.NumeroControl,
            RequestJson = res.RequestJson,
            ResponseJson = res.ResponseJson,
            Intentos = 1,
            UltimoIntentoUtc = DateTime.UtcNow,
            FechaCreacionUtc = DateTime.UtcNow
        });
        await _context.SaveChangesAsync(ct);

        return res;
    }

    private static string Fmt2(decimal v)
        => Math.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    private static string? Truncar(string? texto, int max)
    {
        if (string.IsNullOrWhiteSpace(texto)) return texto;
        var t = texto.Trim();
        return t.Length <= max ? t : t[..max];
    }
}
