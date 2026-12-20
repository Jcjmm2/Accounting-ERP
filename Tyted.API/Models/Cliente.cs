using System.ComponentModel.DataAnnotations;

namespace Tyted.API.Models
{
    public class Cliente
    {
        [Key]
        public int Id { get; set; }
        
        [StringLength(20)]
        public string? Rif { get; set; } // Formato canónico: V057002669 (RIF) o V16222200 (CI)

        [StringLength(10)]
        public string TipoIdentificacion { get; set; } = "RIF"; // "RIF" | "CI"
        
        [Required, StringLength(200)]
        public string Nombre { get; set; } = string.Empty;
        
        [StringLength(255)]
        public string? Direccion { get; set; }
        [StringLength(2)]
        public string Pais { get; set; } = "VE";
        public string? Telefono { get; set; }
        public string? Email { get; set; }

        // --- SECTOR SALUD: paciente unificado (Facturación Clínica) ---
        // Un mismo registro de Cliente puede ser además Paciente; así se evita
        // duplicar cuando el paciente es el mismo pagador fiscal (persona natural).
        public bool EsPaciente { get; set; } = false;

        [StringLength(50)]
        public string? NumeroHistoriaClinica { get; set; }

        public int? HistoriaClinicaId { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.ForeignKey(nameof(HistoriaClinicaId))]
        public HistoriaClinica? HistoriaClinica { get; set; }

        public DateTime? FechaNacimiento { get; set; }

        // Configuración para el POS
        public bool PermitirCredito { get; set; } = false;
        public decimal LimiteCreditoUSD { get; set; } = 0;

        // --- MULTIEMPRESA (Fase 2) ---
        [Required]
        public int EmpresaId { get; set; } = 1;
    }
}