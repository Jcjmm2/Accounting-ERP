using System.ComponentModel.DataAnnotations;

namespace Tyted.API.Models
{
    /// <summary>
    /// Tabla intermedia Muchos-a-Muchos (Multi-Tenant): un usuario puede tener
    /// acceso a muchas empresas y una empresa puede tener muchos usuarios.
    /// El AdministradorSistema ve todas las empresas DINÁMICAMENTE por rol (no
    /// depende de estas filas); para el resto de roles, estas filas definen el
    /// aislamiento por empresa.
    /// </summary>
    public class UsuarioEmpresa
    {
        [Key]
        public int UsuarioId { get; set; }
        public Usuario? Usuario { get; set; }

        [Key]
        public int EmpresaId { get; set; }
        public Empresa? Empresa { get; set; }

        // --- RBAC POR EMPRESA (NIVEL 2 DE AISLAMIENTO) ---
        // Rol que el usuario ejerce DENTRO de esta empresa concreta. Permite que
        // un mismo usuario sea "Contador" en una empresa y "Auditor" en otra.
        // Si viene vacío, el frontend cae al rol global (Usuario.Rol).
        [StringLength(50)]
        public string RolEnEmpresa { get; set; } = string.Empty;

        // Acceso activo/revocado a esta empresa sin eliminar la asignación ni al
        // usuario del sistema. Los filtros de acceso deben respetar este flag.
        public bool Activo { get; set; } = true;
    }
}