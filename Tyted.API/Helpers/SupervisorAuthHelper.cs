#nullable enable
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Services;

namespace Tyted.API.Helpers;

/// <summary>
/// Validación compartida de clave de supervisor (AdminEmpresa / AdministradorSistema)
/// para operaciones sensibles en caja/clínica (corrección de cédula, fusión de historias
/// y anulación física sin Nota de Crédito).
/// </summary>
public static class SupervisorAuthHelper
{
    public static async Task<string> ValidarAutorizacionSupervisorAsync(
        TytedContext context,
        EmpresaAccessService access,
        int empresaId,
        ClaimsPrincipal? userActual,
        string? claveSupervisor,
        string? usernameSupervisor = null,
        string? mensajeRequerido = null)
    {
        var rolActual = await access.ObtenerRolEfectivoAsync(userActual, empresaId);
        var usuarioActualName = userActual?.FindFirstValue(ClaimTypes.Name)
            ?? userActual?.FindFirstValue("unique_name")
            ?? "Usuario";

        if ((string.Equals(rolActual, "AdministradorSistema", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolActual, "AdminEmpresa", StringComparison.OrdinalIgnoreCase))
            && string.IsNullOrWhiteSpace(claveSupervisor))
        {
            return usuarioActualName;
        }

        if (string.IsNullOrWhiteSpace(claveSupervisor))
            throw new InvalidOperationException(
                mensajeRequerido ?? "Se requiere clave de supervisor (AdminEmpresa o AdministradorSistema) para autorizar esta operación.");

        if (!string.IsNullOrWhiteSpace(usernameSupervisor))
        {
            var usr = await context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username == usernameSupervisor.Trim() && u.Activo);
            if (usr == null || string.IsNullOrEmpty(usr.PasswordHash) || !BCrypt.Net.BCrypt.Verify(claveSupervisor, usr.PasswordHash))
                throw new InvalidOperationException("Credenciales de supervisor inválidas.");

            var esAdminGlobal = string.Equals(usr.Rol, "AdministradorSistema", StringComparison.OrdinalIgnoreCase);
            var esAdminEmpresa = await context.UsuariosEmpresas
                .AsNoTracking()
                .AnyAsync(ue => ue.UsuarioId == usr.Id
                    && ue.EmpresaId == empresaId
                    && ue.Activo
                    && (ue.RolEnEmpresa == "AdminEmpresa" || ue.RolEnEmpresa == "Administrador" || ue.RolEnEmpresa == "AdministradorSistema"));

            if (!esAdminGlobal && !esAdminEmpresa)
                throw new InvalidOperationException($"El usuario '{usr.Username}' no posee rol de supervisor (AdminEmpresa / AdministradorSistema) en esta empresa.");

            return usr.Username;
        }

        var idsSupervisoresEmpresa = await context.UsuariosEmpresas
            .AsNoTracking()
            .Where(ue => ue.EmpresaId == empresaId
                && ue.Activo
                && (ue.RolEnEmpresa == "AdminEmpresa" || ue.RolEnEmpresa == "Administrador" || ue.RolEnEmpresa == "AdministradorSistema"))
            .Select(ue => ue.UsuarioId)
            .ToListAsync();

        var candidatos = await context.Usuarios
            .AsNoTracking()
            .Where(u => u.Activo && (u.Rol == "AdministradorSistema" || idsSupervisoresEmpresa.Contains(u.Id)))
            .ToListAsync();

        var autorizador = candidatos.FirstOrDefault(u =>
            !string.IsNullOrEmpty(u.PasswordHash) && BCrypt.Net.BCrypt.Verify(claveSupervisor, u.PasswordHash));

        if (autorizador == null)
            throw new InvalidOperationException("Clave de supervisor inválida o el usuario no pertenece a AdminEmpresa / AdministradorSistema.");

        return autorizador.Username;
    }
}
