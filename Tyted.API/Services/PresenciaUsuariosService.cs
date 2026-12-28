#nullable enable
using System.Collections.Concurrent;

namespace Tyted.API.Services;

public sealed class SesionActivaDto
{
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public int? EmpresaId { get; set; }
    public string? EmpresaNombre { get; set; }
    public string? ModuloActual { get; set; }
    public string? UltimaRutaApi { get; set; }
    public string Ip { get; set; } = "desconocida";
    public DateTime UltimaActividadUtc { get; set; }
}

public sealed class EstadoMantenimientoDto
{
    public bool Activo { get; set; }
    public string? Mensaje { get; set; }
    public string? ActivadoPor { get; set; }
    public DateTime? ActivadoUtc { get; set; }
}

/// <summary>
/// Rastrea sesiones activas en memoria (sin tablas ni migraciones) y el aviso
/// de mantenimiento previo a un deploy en entorno de réplica única.
/// </summary>
public class PresenciaUsuariosService
{
    private static readonly TimeSpan ExpiracionInactividad = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, SesionActivaDto> _sesiones = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _timeProvider;
    private readonly object _mantenimientoLock = new();

    private bool _avisoMantenimientoActivo;
    private string? _mensajeMantenimiento;
    private string? _activadoPor;
    private DateTime? _activadoUtc;

    public PresenciaUsuariosService() : this(TimeProvider.System) { }

    public PresenciaUsuariosService(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool AvisoMantenimientoActivo
    {
        get { lock (_mantenimientoLock) return _avisoMantenimientoActivo; }
    }

    public string? MensajeMantenimiento
    {
        get { lock (_mantenimientoLock) return _mensajeMantenimiento; }
    }

    public string? ActivadoPor
    {
        get { lock (_mantenimientoLock) return _activadoPor; }
    }

    public DateTime? ActivadoUtc
    {
        get { lock (_mantenimientoLock) return _activadoUtc; }
    }

    public static string ResolverClave(string? userId, string? username)
    {
        if (!string.IsNullOrWhiteSpace(userId))
            return userId.Trim();
        if (!string.IsNullOrWhiteSpace(username))
            return username.Trim().ToLowerInvariant();
        return string.Empty;
    }

    public void RegistrarActividadDesdeMiddleware(
        string? userId,
        string? username,
        string? rol,
        string? rutaApi,
        string? ip)
    {
        var clave = ResolverClave(userId, username);
        if (string.IsNullOrEmpty(clave)) return;

        var ahora = _timeProvider.GetUtcNow().UtcDateTime;
        var userClean = username?.Trim() ?? string.Empty;
        var rolClean = rol?.Trim() ?? string.Empty;
        var rutaClean = string.IsNullOrWhiteSpace(rutaApi) ? null : rutaApi.Trim();
        var ipClean = string.IsNullOrWhiteSpace(ip) ? "desconocida" : ip.Trim();

        _sesiones.AddOrUpdate(
            clave,
            _ => new SesionActivaDto
            {
                UserId = userId?.Trim() ?? clave,
                Username = userClean,
                Rol = rolClean,
                EmpresaId = null,
                EmpresaNombre = null,
                ModuloActual = null,
                UltimaRutaApi = rutaClean,
                Ip = ipClean,
                UltimaActividadUtc = ahora
            },
            (_, existente) => new SesionActivaDto
            {
                UserId = !string.IsNullOrWhiteSpace(userId) ? userId.Trim() : existente.UserId,
                Username = !string.IsNullOrWhiteSpace(userClean) ? userClean : existente.Username,
                Rol = !string.IsNullOrWhiteSpace(rolClean) ? rolClean : existente.Rol,
                // Conserva contexto de empresa/pantalla establecido por el heartbeat
                EmpresaId = existente.EmpresaId,
                EmpresaNombre = existente.EmpresaNombre,
                ModuloActual = existente.ModuloActual,
                UltimaRutaApi = rutaClean ?? existente.UltimaRutaApi,
                Ip = ipClean,
                UltimaActividadUtc = ahora
            });

        PurgarExpiradas(ahora);
    }

    public void RegistrarHeartbeat(
        string? userId,
        string? username,
        string? rol,
        int? empresaId,
        string? empresaNombre,
        string? moduloActual,
        string? ip)
    {
        var clave = ResolverClave(userId, username);
        if (string.IsNullOrEmpty(clave)) return;

        var ahora = _timeProvider.GetUtcNow().UtcDateTime;
        var userClean = username?.Trim() ?? string.Empty;
        var rolClean = rol?.Trim() ?? string.Empty;
        var empIdNorm = empresaId.HasValue && empresaId.Value > 0 ? empresaId : null;
        var empNombreNorm = string.IsNullOrWhiteSpace(empresaNombre) ? null : empresaNombre.Trim();
        var moduloNorm = string.IsNullOrWhiteSpace(moduloActual) ? null : moduloActual.Trim();
        var ipClean = string.IsNullOrWhiteSpace(ip) ? "desconocida" : ip.Trim();

        _sesiones.AddOrUpdate(
            clave,
            _ => new SesionActivaDto
            {
                UserId = userId?.Trim() ?? clave,
                Username = userClean,
                Rol = rolClean,
                EmpresaId = empIdNorm,
                EmpresaNombre = empNombreNorm,
                ModuloActual = moduloNorm,
                UltimaRutaApi = "/api/Sistema/heartbeat",
                Ip = ipClean,
                UltimaActividadUtc = ahora
            },
            (_, existente) => new SesionActivaDto
            {
                UserId = !string.IsNullOrWhiteSpace(userId) ? userId.Trim() : existente.UserId,
                Username = !string.IsNullOrWhiteSpace(userClean) ? userClean : existente.Username,
                Rol = !string.IsNullOrWhiteSpace(rolClean) ? rolClean : existente.Rol,
                EmpresaId = empIdNorm ?? existente.EmpresaId,
                EmpresaNombre = empNombreNorm ?? existente.EmpresaNombre,
                ModuloActual = moduloNorm ?? existente.ModuloActual,
                UltimaRutaApi = existente.UltimaRutaApi ?? "/api/Sistema/heartbeat",
                Ip = ipClean,
                UltimaActividadUtc = ahora
            });

        PurgarExpiradas(ahora);
    }

    public List<SesionActivaDto> ObtenerActivos(
        int ventanaMinutos = 5,
        string? excluirUsername = null,
        string? excluirUserId = null)
    {
        var ventana = Math.Clamp(ventanaMinutos, 1, 60);
        var ahora = _timeProvider.GetUtcNow().UtcDateTime;
        PurgarExpiradas(ahora);

        var limite = ahora.Subtract(TimeSpan.FromMinutes(ventana));
        var userExcl = excluirUsername?.Trim();
        var idExcl = excluirUserId?.Trim();

        return _sesiones.Values
            .Where(s => s.UltimaActividadUtc >= limite)
            .Where(s => string.IsNullOrWhiteSpace(idExcl) || !string.Equals(s.UserId, idExcl, StringComparison.OrdinalIgnoreCase))
            .Where(s => string.IsNullOrWhiteSpace(userExcl) || !string.Equals(s.Username, userExcl, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.UltimaActividadUtc)
            .ToList();
    }

    public EstadoMantenimientoDto ConfigurarAvisoMantenimiento(bool activo, string? mensaje, string? usuario)
    {
        var ahora = _timeProvider.GetUtcNow().UtcDateTime;
        lock (_mantenimientoLock)
        {
            _avisoMantenimientoActivo = activo;
            if (activo)
            {
                _mensajeMantenimiento = string.IsNullOrWhiteSpace(mensaje)
                    ? "El sistema se actualizará en 5 minutos. Por favor finalice su venta actual."
                    : mensaje.Trim();
                _activadoPor = string.IsNullOrWhiteSpace(usuario) ? "AdministradorSistema" : usuario.Trim();
                _activadoUtc = ahora;
            }
            else
            {
                _mensajeMantenimiento = null;
                _activadoPor = null;
                _activadoUtc = null;
            }

            return new EstadoMantenimientoDto
            {
                Activo = _avisoMantenimientoActivo,
                Mensaje = _mensajeMantenimiento,
                ActivadoPor = _activadoPor,
                ActivadoUtc = _activadoUtc
            };
        }
    }

    public EstadoMantenimientoDto ObtenerAvisoMantenimiento()
    {
        lock (_mantenimientoLock)
        {
            return new EstadoMantenimientoDto
            {
                Activo = _avisoMantenimientoActivo,
                Mensaje = _mensajeMantenimiento,
                ActivadoPor = _activadoPor,
                ActivadoUtc = _activadoUtc
            };
        }
    }

    public DateTime AhoraUtc() => _timeProvider.GetUtcNow().UtcDateTime;

    private void PurgarExpiradas(DateTime ahoraUtc)
    {
        var corte = ahoraUtc.Subtract(ExpiracionInactividad);
        foreach (var kv in _sesiones)
        {
            if (kv.Value.UltimaActividadUtc < corte)
            {
                _sesiones.TryRemove(kv.Key, out _);
            }
        }
    }
}
