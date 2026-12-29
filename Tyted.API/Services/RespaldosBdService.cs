#nullable enable
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Tyted.API.Services;

public sealed class RespaldosBdOpciones
{
    public string BackupsDir { get; set; } = "/backups";
    public string PgDatabase { get; set; } = "Tyted";
    public int RetencionLocalDias { get; set; } = 7;
    public string? S3Endpoint { get; set; }
    public string S3Region { get; set; } = "auto";
    public string? S3Bucket { get; set; }
    public string? S3AccessKeyId { get; set; }
    public string? S3SecretAccessKey { get; set; }
    public int RetencionR2Dias { get; set; } = 30;
}

public sealed class RespaldoArchivoDto
{
    public string Archivo { get; set; } = string.Empty;
    public string Origen { get; set; } = "R2";
    public DateTime FechaUtc { get; set; }
    public long TamanoBytes { get; set; }
}

public sealed class EstadoProcesoRespaldoDto
{
    public string Estado { get; set; } = "IDLE"; // IDLE | SOLICITADO | RUNNING
    public string? Origen { get; set; }
    public string? SolicitadoPor { get; set; }
    public DateTime? IniciadoUtc { get; set; }
    public DateTime? FinalizadoUtc { get; set; }
    public string UltimoResultado { get; set; } = "PENDIENTE";
    public string? UltimoArchivo { get; set; }
    public long UltimoTamanoBytes { get; set; }
    public bool UltimoSubidoR2 { get; set; }
    public string? UltimoMensajeError { get; set; }
    public DateTime? ProximoProgramadoUtc { get; set; }
    public bool R2Configurado { get; set; }
    public bool VolumenLocalDisponible { get; set; }
    public DateTime? UltimoRespaldoUtc { get; set; }
    public double? HorasDesdeUltimoRespaldo { get; set; }
    public bool AlertaDesactualizado { get; set; }
}

public sealed class RespaldosBdResumenDto
{
    public EstadoProcesoRespaldoDto Proceso { get; set; } = new();
    public bool R2Configurado { get; set; }
    public bool VolumenLocalDisponible { get; set; }
    public string? Bucket { get; set; }
    public int RetencionLocalDias { get; set; }
    public int RetencionR2Dias { get; set; }
    public DateTime? UltimoRespaldoUtc { get; set; }
    public double? HorasDesdeUltimoRespaldo { get; set; }
    public bool AlertaDesactualizado { get; set; }
    public int TotalEnR2 { get; set; }
    public long TamanoTotalR2Bytes { get; set; }
    public string? ErrorR2 { get; set; }
    public List<RespaldoArchivoDto> RespaldosR2 { get; set; } = new();
    public List<RespaldoArchivoDto> RespaldosLocales { get; set; } = new();
}

public sealed class DisparoRespaldoResultado
{
    public int StatusCode { get; init; }
    public bool Ok { get; init; }
    public string Estado { get; init; } = "IDLE";
    public string? SolicitadoPor { get; init; }
    public DateTime? FechaUtc { get; init; }
    public string Message { get; init; } = string.Empty;
}

public interface IRespaldosBdService
{
    bool EsNombreArchivoValido(string? archivo);
    Task<EstadoProcesoRespaldoDto> ObtenerEstadoAsync(CancellationToken ct = default);
    Task<RespaldosBdResumenDto> ObtenerResumenYListadoAsync(CancellationToken ct = default);
    Task<DisparoRespaldoResultado> DispararRespaldoManualAsync(string username, CancellationToken ct = default);
    Task<string> GenerarDescargaR2Async(string archivo, CancellationToken ct = default);
    FileStream AbrirStreamLocal(string archivo);
}

internal sealed class StatusIpcJson
{
    public string? Estado { get; set; }
    public string? Origen { get; set; }
    public string? SolicitadoPor { get; set; }
    public DateTime? IniciadoUtc { get; set; }
    public DateTime? FinalizadoUtc { get; set; }
    public string? UltimoResultado { get; set; }
    public string? UltimoArchivo { get; set; }
    public long? UltimoTamanoBytes { get; set; }
    public bool? UltimoSubidoR2 { get; set; }
    public string? UltimoMensajeError { get; set; }
    public DateTime? ProximoProgramadoUtc { get; set; }
}

public class RespaldosBdService : IRespaldosBdService
{
    private static readonly Regex RegexNombreArchivo = new(@"^[A-Za-z0-9._-]+\.sql\.gz$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> LocksPorDirectorio = new(StringComparer.OrdinalIgnoreCase);

    private readonly RespaldosBdOpciones _opciones;
    private readonly ILogger<RespaldosBdService> _logger;
    private readonly Func<IAmazonS3>? _s3Factory;

    public RespaldosBdService(IConfiguration config, ILogger<RespaldosBdService> logger)
        : this(LeerOpciones(config), logger, null)
    {
    }

    public RespaldosBdService(
        RespaldosBdOpciones opciones,
        ILogger<RespaldosBdService> logger,
        Func<IAmazonS3>? s3Factory = null)
    {
        _opciones = opciones;
        _logger = logger;
        _s3Factory = s3Factory;
    }

    private static RespaldosBdOpciones LeerOpciones(IConfiguration config)
    {
        static int ParseInt(string? raw, int def) => int.TryParse(raw, out var n) && n >= 0 ? n : def;

        return new RespaldosBdOpciones
        {
            BackupsDir = string.IsNullOrWhiteSpace(config["BACKUPS_DIR"]) ? "/backups" : config["BACKUPS_DIR"]!.Trim(),
            PgDatabase = string.IsNullOrWhiteSpace(config["PGDATABASE"]) ? "Tyted" : config["PGDATABASE"]!.Trim(),
            RetencionLocalDias = ParseInt(config["BACKUP_KEEP_DAYS"], 7),
            S3Endpoint = config["S3_ENDPOINT"]?.Trim(),
            S3Region = string.IsNullOrWhiteSpace(config["S3_REGION"]) ? "auto" : config["S3_REGION"]!.Trim(),
            S3Bucket = config["S3_BUCKET"]?.Trim(),
            S3AccessKeyId = config["S3_ACCESS_KEY_ID"]?.Trim(),
            S3SecretAccessKey = config["S3_SECRET_ACCESS_KEY"]?.Trim(),
            RetencionR2Dias = ParseInt(config["S3_KEEP_DAYS"], 30)
        };
    }

    public bool R2EstaConfigurado =>
        !string.IsNullOrWhiteSpace(_opciones.S3Endpoint)
        && !string.IsNullOrWhiteSpace(_opciones.S3Bucket)
        && !string.IsNullOrWhiteSpace(_opciones.S3AccessKeyId)
        && !string.IsNullOrWhiteSpace(_opciones.S3SecretAccessKey);

    public bool EsNombreArchivoValido(string? archivo)
    {
        if (string.IsNullOrWhiteSpace(archivo)) return false;
        var limpio = archivo.Trim();
        if (limpio.Contains("..", StringComparison.Ordinal)
            || limpio.Contains('/')
            || limpio.Contains('\\'))
            return false;
        if (!string.Equals(limpio, Path.GetFileName(limpio), StringComparison.Ordinal))
            return false;
        return RegexNombreArchivo.IsMatch(limpio);
    }

    private IAmazonS3 CrearClienteS3()
    {
        if (_s3Factory != null) return _s3Factory();

        var s3Cfg = new AmazonS3Config
        {
            ServiceURL = _opciones.S3Endpoint,
            ForcePathStyle = true,
            AuthenticationRegion = string.IsNullOrWhiteSpace(_opciones.S3Region) ? "auto" : _opciones.S3Region
        };
        var creds = new BasicAWSCredentials(_opciones.S3AccessKeyId, _opciones.S3SecretAccessKey);
        return new AmazonS3Client(creds, s3Cfg);
    }

    public async Task<EstadoProcesoRespaldoDto> ObtenerEstadoAsync(CancellationToken ct = default)
    {
        var locales = ListarArchivosLocales();
        var estado = LeerEstadoIpc(locales);
        await Task.CompletedTask;
        return estado;
    }

    public async Task<RespaldosBdResumenDto> ObtenerResumenYListadoAsync(CancellationToken ct = default)
    {
        var locales = ListarArchivosLocales();
        var proceso = LeerEstadoIpc(locales);
        var r2On = R2EstaConfigurado;
        var localesDisponibles = Directory.Exists(_opciones.BackupsDir);

        var r2Lista = new List<RespaldoArchivoDto>();
        string? errorR2 = null;

        if (r2On)
        {
            try
            {
                using var s3 = CrearClienteS3();
                string? tokenCont = null;
                var todos = new List<RespaldoArchivoDto>();

                do
                {
                    var req = new ListObjectsV2Request
                    {
                        BucketName = _opciones.S3Bucket,
                        Prefix = "postgres/",
                        ContinuationToken = tokenCont
                    };
                    var resp = await s3.ListObjectsV2Async(req, ct);
                    if (resp.S3Objects != null)
                    {
                        foreach (var obj in resp.S3Objects)
                        {
                            if (string.IsNullOrWhiteSpace(obj.Key) || !obj.Key.EndsWith(".sql.gz", StringComparison.OrdinalIgnoreCase))
                                continue;
                            var nombre = Path.GetFileName(obj.Key);
                            if (!EsNombreArchivoValido(nombre)) continue;

                            var fechaUtc = obj.LastModified.HasValue
                                ? DateTime.SpecifyKind(obj.LastModified.Value.ToUniversalTime(), DateTimeKind.Utc)
                                : DateTime.UtcNow;

                            todos.Add(new RespaldoArchivoDto
                            {
                                Archivo = nombre,
                                Origen = "R2",
                                FechaUtc = fechaUtc,
                                TamanoBytes = obj.Size ?? 0L
                            });
                        }
                    }

                    tokenCont = (resp.IsTruncated ?? false) ? resp.NextContinuationToken : null;
                }
                while (!string.IsNullOrEmpty(tokenCont));

                r2Lista = todos
                    .OrderByDescending(x => x.FechaUtc)
                    .Take(50)
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error listando respaldos en Cloudflare R2 (bucket {Bucket}).", _opciones.S3Bucket);
                errorR2 = $"No se pudo consultar Cloudflare R2: {ex.Message}";
            }
        }

        DateTime? ultimoUtc = null;
        if (r2Lista.Count > 0)
            ultimoUtc = r2Lista[0].FechaUtc;
        if (locales.Count > 0 && (!ultimoUtc.HasValue || locales[0].FechaUtc > ultimoUtc.Value))
            ultimoUtc = locales[0].FechaUtc;
        if (string.Equals(proceso.UltimoResultado, "OK", StringComparison.OrdinalIgnoreCase)
            && proceso.FinalizadoUtc.HasValue
            && (!ultimoUtc.HasValue || proceso.FinalizadoUtc.Value > ultimoUtc.Value))
        {
            ultimoUtc = proceso.FinalizadoUtc.Value;
        }

        var (horas, alerta) = CalcularSalud(ultimoUtc);
        proceso.UltimoRespaldoUtc = ultimoUtc;
        proceso.HorasDesdeUltimoRespaldo = horas;
        proceso.AlertaDesactualizado = alerta;

        return new RespaldosBdResumenDto
        {
            Proceso = proceso,
            R2Configurado = r2On,
            VolumenLocalDisponible = localesDisponibles,
            Bucket = r2On ? _opciones.S3Bucket : null,
            RetencionLocalDias = _opciones.RetencionLocalDias,
            RetencionR2Dias = _opciones.RetencionR2Dias,
            UltimoRespaldoUtc = ultimoUtc,
            HorasDesdeUltimoRespaldo = horas,
            AlertaDesactualizado = alerta,
            TotalEnR2 = r2Lista.Count,
            TamanoTotalR2Bytes = r2Lista.Sum(x => x.TamanoBytes),
            ErrorR2 = errorR2,
            RespaldosR2 = r2Lista,
            RespaldosLocales = locales
        };
    }

    public async Task<DisparoRespaldoResultado> DispararRespaldoManualAsync(string username, CancellationToken ct = default)
    {
        var dir = _opciones.BackupsDir;
        if (!Directory.Exists(dir))
        {
            return new DisparoRespaldoResultado
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable,
                Ok = false,
                Estado = "NO_DISPONIBLE",
                Message = "El volumen compartido /backups no está disponible en este entorno."
            };
        }

        var ipcDir = Path.Combine(dir, "ipc");
        var dirFull = Path.GetFullPath(dir);
        var sem = LocksPorDirectorio.GetOrAdd(dirFull, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct);
        try
        {
            if (!Directory.Exists(ipcDir))
            {
                try
                {
                    Directory.CreateDirectory(ipcDir);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "No se pudo crear {IpcDir}", ipcDir);
                    return new DisparoRespaldoResultado
                    {
                        StatusCode = StatusCodes.Status503ServiceUnavailable,
                        Ok = false,
                        Estado = "NO_DISPONIBLE",
                        Message = "El canal de coordinación /backups/ipc no está disponible o no tiene permisos de escritura."
                    };
                }
            }

            var lockPath = Path.Combine(ipcDir, "running.lock");
            var triggerPath = Path.Combine(ipcDir, "trigger_manual");

            if (File.Exists(lockPath))
            {
                return new DisparoRespaldoResultado
                {
                    StatusCode = StatusCodes.Status409Conflict,
                    Ok = false,
                    Estado = "RUNNING",
                    Message = "Ya hay un respaldo en ejecución en este momento."
                };
            }

            if (File.Exists(triggerPath))
            {
                return new DisparoRespaldoResultado
                {
                    StatusCode = StatusCodes.Status409Conflict,
                    Ok = false,
                    Estado = "SOLICITADO",
                    Message = "Ya existe una solicitud manual en cola esperando al contenedor backup."
                };
            }

            var userLimpio = string.IsNullOrWhiteSpace(username) ? "AdministradorSistema" : username.Trim();
            var ahoraUtc = DateTime.UtcNow;
            var tmpPath = Path.Combine(ipcDir, $".trigger_manual.{Guid.NewGuid():N}");

            try
            {
                await File.WriteAllTextAsync(tmpPath, $"{userLimpio}\n{ahoraUtc:O}\n", ct);
                File.Move(tmpPath, triggerPath, overwrite: false);
            }
            catch (IOException ex) when (File.Exists(triggerPath))
            {
                _logger.LogWarning(ex, "Condición de carrera creando trigger_manual en {IpcDir}", ipcDir);
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                return new DisparoRespaldoResultado
                {
                    StatusCode = StatusCodes.Status409Conflict,
                    Ok = false,
                    Estado = "SOLICITADO",
                    Message = "Ya existe una solicitud manual en curso."
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error escribiendo señal manual en {IpcDir}", ipcDir);
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                return new DisparoRespaldoResultado
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable,
                    Ok = false,
                    Estado = "NO_DISPONIBLE",
                    Message = "No se pudo escribir la señal de respaldo en /backups/ipc (verifique permisos del contenedor backup)."
                };
            }

            return new DisparoRespaldoResultado
            {
                StatusCode = StatusCodes.Status202Accepted,
                Ok = true,
                Estado = "SOLICITADO",
                SolicitadoPor = userLimpio,
                FechaUtc = ahoraUtc,
                Message = "Solicitud de respaldo manual enviada al contenedor backup. En unos segundos iniciará la ejecución."
            };
        }
        finally
        {
            sem.Release();
        }
    }

    public async Task<string> GenerarDescargaR2Async(string archivo, CancellationToken ct = default)
    {
        if (!EsNombreArchivoValido(archivo))
            throw new ArgumentException("Nombre de archivo de respaldo inválido.", nameof(archivo));
        if (!R2EstaConfigurado)
            throw new InvalidOperationException("Cloudflare R2 no está configurado en el servicio API.");

        var limpio = archivo.Trim();
        using var s3 = CrearClienteS3();
        var req = new GetPreSignedUrlRequest
        {
            BucketName = _opciones.S3Bucket,
            Key = $"postgres/{limpio}",
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.AddMinutes(3),
            Protocol = (_opciones.S3Endpoint ?? string.Empty).StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                ? Protocol.HTTP
                : Protocol.HTTPS,
            ResponseHeaderOverrides = new ResponseHeaderOverrides
            {
                ContentDisposition = $"attachment; filename=\"{limpio}\""
            }
        };

        var url = await s3.GetPreSignedURLAsync(req);
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("No se pudo generar la URL prefirmada en R2.");
        return url;
    }

    public FileStream AbrirStreamLocal(string archivo)
    {
        if (!EsNombreArchivoValido(archivo))
            throw new ArgumentException("Nombre de archivo de respaldo inválido.", nameof(archivo));

        var limpio = archivo.Trim();
        var baseFull = Path.GetFullPath(_opciones.BackupsDir);
        if (!baseFull.EndsWith(Path.DirectorySeparatorChar))
            baseFull += Path.DirectorySeparatorChar;

        var ruta = Path.GetFullPath(Path.Combine(baseFull, limpio));
        if (!ruta.StartsWith(baseFull, StringComparison.Ordinal))
            throw new ArgumentException("Ruta fuera del directorio de respaldos.", nameof(archivo));
        if (!File.Exists(ruta))
            throw new FileNotFoundException($"No existe el respaldo local '{limpio}'.", ruta);

        return new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);
    }

    private List<RespaldoArchivoDto> ListarArchivosLocales()
    {
        if (!Directory.Exists(_opciones.BackupsDir))
            return new List<RespaldoArchivoDto>();

        try
        {
            var dirInfo = new DirectoryInfo(_opciones.BackupsDir);
            return dirInfo.EnumerateFiles("*.sql.gz", SearchOption.TopDirectoryOnly)
                .Where(f => EsNombreArchivoValido(f.Name))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(50)
                .Select(f => new RespaldoArchivoDto
                {
                    Archivo = f.Name,
                    Origen = "LOCAL",
                    FechaUtc = DateTime.SpecifyKind(f.LastWriteTimeUtc, DateTimeKind.Utc),
                    TamanoBytes = f.Length
                })
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error listando archivos locales en {BackupsDir}", _opciones.BackupsDir);
            return new List<RespaldoArchivoDto>();
        }
    }

    private EstadoProcesoRespaldoDto LeerEstadoIpc(List<RespaldoArchivoDto> locales)
    {
        var ipcDir = Path.Combine(_opciones.BackupsDir, "ipc");
        var statusPath = Path.Combine(ipcDir, "status.json");
        var lockExists = File.Exists(Path.Combine(ipcDir, "running.lock"));
        var triggerExists = File.Exists(Path.Combine(ipcDir, "trigger_manual"));

        StatusIpcJson? ipc = null;
        if (File.Exists(statusPath))
        {
            try
            {
                var json = File.ReadAllText(statusPath);
                ipc = JsonSerializer.Deserialize<StatusIpcJson>(json, JsonOpts);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudo parsear {StatusPath}", statusPath);
            }
        }

        var estadoStr = (ipc?.Estado ?? "IDLE").Trim().ToUpperInvariant();
        if (lockExists) estadoStr = "RUNNING";
        else if (triggerExists && estadoStr != "RUNNING") estadoStr = "SOLICITADO";
        else if (estadoStr is not ("RUNNING" or "SOLICITADO" or "IDLE")) estadoStr = "IDLE";

        DateTime? ultimoUtc = null;
        if (string.Equals(ipc?.UltimoResultado, "OK", StringComparison.OrdinalIgnoreCase) && ipc?.FinalizadoUtc != null)
            ultimoUtc = DateTime.SpecifyKind(ipc.FinalizadoUtc.Value.ToUniversalTime(), DateTimeKind.Utc);
        if (locales.Count > 0 && (!ultimoUtc.HasValue || locales[0].FechaUtc > ultimoUtc.Value))
            ultimoUtc = locales[0].FechaUtc;

        var (horas, alerta) = CalcularSalud(ultimoUtc);

        return new EstadoProcesoRespaldoDto
        {
            Estado = estadoStr,
            Origen = ipc?.Origen,
            SolicitadoPor = ipc?.SolicitadoPor,
            IniciadoUtc = ipc?.IniciadoUtc.HasValue == true
                ? DateTime.SpecifyKind(ipc.IniciadoUtc.Value.ToUniversalTime(), DateTimeKind.Utc)
                : null,
            FinalizadoUtc = ipc?.FinalizadoUtc.HasValue == true
                ? DateTime.SpecifyKind(ipc.FinalizadoUtc.Value.ToUniversalTime(), DateTimeKind.Utc)
                : null,
            UltimoResultado = string.IsNullOrWhiteSpace(ipc?.UltimoResultado) ? "PENDIENTE" : ipc!.UltimoResultado!.Trim().ToUpperInvariant(),
            UltimoArchivo = ipc?.UltimoArchivo,
            UltimoTamanoBytes = ipc?.UltimoTamanoBytes ?? 0L,
            UltimoSubidoR2 = ipc?.UltimoSubidoR2 ?? false,
            UltimoMensajeError = ipc?.UltimoMensajeError,
            ProximoProgramadoUtc = ipc?.ProximoProgramadoUtc.HasValue == true
                ? DateTime.SpecifyKind(ipc.ProximoProgramadoUtc.Value.ToUniversalTime(), DateTimeKind.Utc)
                : null,
            R2Configurado = R2EstaConfigurado,
            VolumenLocalDisponible = Directory.Exists(_opciones.BackupsDir),
            UltimoRespaldoUtc = ultimoUtc,
            HorasDesdeUltimoRespaldo = horas,
            AlertaDesactualizado = alerta
        };
    }

    private static (double? Horas, bool Alerta) CalcularSalud(DateTime? ultimoUtc)
    {
        if (!ultimoUtc.HasValue) return (null, true);
        var horas = Math.Round(Math.Max(0d, (DateTime.UtcNow - ultimoUtc.Value).TotalHours), 1);
        return (horas, horas > 36d);
    }
}
