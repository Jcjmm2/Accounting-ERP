using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Expediente único de Historia Clínica del paciente en empresas con perfil ERP_CLINICA.
    /// El número correlativo (HC-000001) se asigna automáticamente y queda vinculado a la cédula del paciente.
    /// </summary>
    public class HistoriaClinica
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; }

        [Required, StringLength(50)]
        public string NumeroHistoria { get; set; } = string.Empty;

        public int CorrelativoNumerico { get; set; }

        [StringLength(20)]
        public string? CedulaPrincipal { get; set; }

        [Required, StringLength(200)]
        public string NombrePaciente { get; set; } = string.Empty;

        public DateTime? FechaNacimiento { get; set; }

        [StringLength(50)]
        public string? Telefono { get; set; }

        public bool Activa { get; set; } = true;

        public DateTime FechaCreacion { get; set; } = DateTime.UtcNow;

        public DateTime? FechaActualizacion { get; set; }
    }

    /// <summary>
    /// Bitácora inmutable de creación, corrección de cédula y fusión de historias clínicas.
    /// Registra el estado antes y después para auditoría médica/administrativa y la autorización del supervisor.
    /// </summary>
    public class HistoriaClinicaAuditoria
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; }

        public int? HistoriaClinicaId { get; set; }

        [ForeignKey(nameof(HistoriaClinicaId))]
        public HistoriaClinica? HistoriaClinica { get; set; }

        /// <summary>CREACION | CORRECCION_CEDULA | VINCULACION | FUSION_PACIENTE</summary>
        [Required, StringLength(40)]
        public string TipoEvento { get; set; } = string.Empty;

        [StringLength(50)]
        public string? HistoriaAnterior { get; set; }

        [StringLength(50)]
        public string? HistoriaNueva { get; set; }

        [StringLength(20)]
        public string? CedulaAnterior { get; set; }

        [StringLength(20)]
        public string? CedulaNueva { get; set; }

        [StringLength(200)]
        public string? NombreAnterior { get; set; }

        [StringLength(200)]
        public string? NombreNuevo { get; set; }

        public int? ClienteOrigenId { get; set; }
        public int? ClienteDestinoId { get; set; }

        [StringLength(500)]
        public string? RegistrosReasignados { get; set; }

        [StringLength(500)]
        public string? Motivo { get; set; }

        [StringLength(100)]
        public string UsuarioSolicitante { get; set; } = string.Empty;

        [StringLength(100)]
        public string? SupervisorAutorizador { get; set; }

        public DateTime Fecha { get; set; } = DateTime.UtcNow;
    }
}
