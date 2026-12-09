using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Tyted.API.Data;

#nullable enable

namespace Tyted.API.Services;

/// <summary>
/// Servicio CENTRAL de autorización por empresa (Multi-Tenant). Único punto de
/// verdad para responder: ¿puede este usuario acceder a esta empresa?
///
/// REGLA DE NEGOCIO:
///  - "AdministradorSistema" ve TODAS las empresas (dinámicamente por rol, no
///    depende de la tabla intermedia; por eso las empresas creadas después
///    también le aparecen).
///  - Cualquier otro rol (Administrador, Cajero, etc.) ve SÓLO las empresas
///    asignadas en la tabla UsuarioEmpresa.
///
/// Uso en controladores: inyectar y llamar ValidarAccesoAsync(User, empresaId)
/// al inicio de cada endpoint que reciba un empresaId.
/// </summary>
public class EmpresaAccessService
{
    private readonly TytedContext _context;

    // Alias de roles legacy (históricos) → rol canónico. Coincide con el frontend
    // (App.jsx) para que la comparación por RolEnEmpresa sea equivalente a la del menú.
    private static readonly IReadOnlyDictionary<string, string> AliasRoles =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Administrador"] = "AdminEmpresa",
            ["Cajero"] = "FacturacionCaja",
            ["Analista"] = "Auditor",
            ["Comprador"] = "AlmacenCompras",
            ["Almacen"] = "AlmacenCompras"
        };

    public EmpresaAccessService(TytedContext context)
    {
        _context = context;
    }

    /// <summary>Lee el Id del usuario desde los claims del JWT (NameIdentifier).</summary>
    public int? GetUsuarioId(ClaimsPrincipal user)
    {
        var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier)
                  ?? user?.FindFirstValue("nameid")
                  ?? user?.FindFirstValue("sub");
        return int.TryParse(raw, out var id) && id > 0 ? id : null;
    }

    /// <summary>True si el usuario autenticado tiene el rolAdministradorSistema.</summary>
    public async Task<bool> EsAdminSistemaAsync(ClaimsPrincipal? user)
    {
        var usuarioId = GetUsuarioId(user ?? new ClaimsPrincipal());
        if (!usuarioId.HasValue)
            return false;

        return await _context.Usuarios
            .AsNoTracking()
            .AnyAsync(u => u.Id == usuarioId.Value && u.Activo && u.Rol == "AdministradorSistema");
    }

    /// <summary>
    /// IDs de empresas permitidas para el usuario. Devuelve null cuando es
    /// AdministradorSistema (significa "TODAS las empresas"). Para el resto de
    /// roles, devuelve SÓLO las asignaciones ACTIVAS (Activo=true) de la tabla
    /// UsuarioEmpresa, de modo que revocar el accesso a una empresa (Activo=false)
    /// la oculta inmediatamente tanto en el selector como en la autorización.
    /// </summary>
    public async Task<List<int>?> EmpresasPermitidasAsync(int usuarioId)
    {
        var usuario = await _context.Usuarios
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == usuarioId);

        if (usuario == null || !usuario.Activo)
            return new List<int>();

        // AdministradorSistema: acceso total, sin depender de la tabla intermedia.
        if (usuario.Rol == "AdministradorSistema")
            return null;

        return await _context.UsuariosEmpresas
            .AsNoTracking()
            .Where(ue => ue.UsuarioId == usuarioId && ue.Activo)
            .Select(ue => ue.EmpresaId)
            .ToListAsync();
    }

    /// <summary>True si el usuario puede acceder a la empresa indicada.</summary>
    public async Task<bool> TieneAccesoAsync(int usuarioId, int empresaId)
    {
        var permitidas = await EmpresasPermitidasAsync(usuarioId);
        if (permitidas == null) return true; // AdministradorSistema
        return permitidas.Contains(empresaId);
    }

    /// <summary>
    /// Valida el acceso y lanza Forbidden (403) si no puede operar esa empresa.
    /// Para llamar al inicio de cada endpoint que reciba empresaId. Se usa 403
    /// (y no 401) porque el usuario SÍ está autenticado; el 401 lo reserva el
    /// middleware para sesión inválida (evita que el frontend cierre sesión).
    /// </summary>
    public async Task ValidarAccesoAsync(ClaimsPrincipal? user, int empresaId)
    {
        if (user == null)
            throw new ForbiddenAccessException("No hay sesión activa.");

        var usuarioId = GetUsuarioId(user)
            ?? throw new ForbiddenAccessException("Token sin usuario válido.");

        if (!await TieneAccesoAsync(usuarioId, empresaId))
            throw new ForbiddenAccessException(
                $"El usuario no tiene acceso a la empresa {empresaId}.");
    }

        /// <summary>
        /// Resuelve el rol efectivo canónico del usuario para la empresa indicada
        /// ("AdministradorSistema" devuelve "AdministradorSistema" directamente).
        /// </summary>
        public async Task<string> ObtenerRolEfectivoAsync(ClaimsPrincipal? user, int empresaId)
        {
            if (await EsAdminSistemaAsync(user))
                return "AdministradorSistema";

            var usuarioId = GetUsuarioId(user!)
                ?? throw new ForbiddenAccessException("Token sin usuario válido.");

            var rolEnEmpresa = await _context.UsuariosEmpresas
                .AsNoTracking()
                .Where(ue => ue.UsuarioId == usuarioId && ue.EmpresaId == empresaId && ue.Activo)
                .Select(ue => ue.RolEnEmpresa)
                .FirstOrDefaultAsync();

            var rolEfectivo = string.IsNullOrWhiteSpace(rolEnEmpresa)
                ? (user!.FindFirstValue(ClaimTypes.Role) ?? string.Empty)
                : rolEnEmpresa;

            return AliasRoles.TryGetValue(rolEfectivo, out var canonico)
                ? canonico
                : rolEfectivo;
        }

        /// <summary>
        /// Valida acceso ACTIVO a la empresa Y que el rol efectivo del usuario en esa
        /// empresa esté dentro de los permitidos. AdministradorSistema salta el chequeo
        /// de rol (superusuario). El rol efectivo se resuelve en UNA sola consulta a
        /// UsuariosEmpresas; si RolEnEmpresa está vacío se usa el rol global del JWT
        /// (ClaimTypes.Role). Los roles se comparan tras normalizar los alias legacy
        /// con StringComparer.OrdinalIgnoreCase.
        /// </summary>
        public async Task ValidarAccesoYRolAsync(ClaimsPrincipal? user, int empresaId, params string[] rolesPermitidos)
        {
            await ValidarAccesoAsync(user, empresaId);

            // Superusuario: AdministradorSistema pasa sin chequear rol.
            var rolEfectivo = await ObtenerRolEfectivoAsync(user, empresaId);
            if (string.Equals(rolEfectivo, "AdministradorSistema", StringComparison.OrdinalIgnoreCase))
                return;

            if (rolesPermitidos.Any(r => string.Equals(r, rolEfectivo, StringComparison.OrdinalIgnoreCase)))
                return;

            throw new ForbiddenAccessException(
                $"El usuario no tiene un rol autorizado para esta operación en la empresa {empresaId}.");
        }

        /// <summary>
        /// Bloquea el movimiento SOLO si existe un PeriodoContable (mensual) para el
        /// par (EmpresaId, Año, Mes) de la fecha y está marcado CERRADO. Si el periodo
        /// aún no existe, se permite el movimiento (regla de arranque sin periodos).
        /// </summary>
        public async Task ValidarPeriodoAbiertoAsync(int empresaId, DateTime fecha)
        {
            var anio = fecha.Year;
            var mes = fecha.Month;

            var periodo = await _context.PeriodosContables
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.EmpresaId == empresaId && p.Anio == anio && p.Mes == mes);

            if (periodo != null && (periodo.Cerrado || string.Equals(periodo.Estado, "Cerrado", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"El periodo contable {mes:D2}/{anio} está cerrado: no se permiten nuevos movimientos.");
            }
        }
    }

/// <summary>Excepción de autorización: el usuario no tiene acceso al recurso.</summary>
public class ForbiddenAccessException : Exception
{
    public ForbiddenAccessException(string message) : base(message) { }
}