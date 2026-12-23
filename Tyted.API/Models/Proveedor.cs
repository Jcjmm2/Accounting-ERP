using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class Proveedor
    {
        [Key]
        public int CodigoProv { get; set; }

        [Required(ErrorMessage = "La razón social es obligatoria")]
        public string? Razonsocial { get; set; }

        public string? Contacto { get; set; }

        [Required]
        public string? RIF { get; set; }

        /// <summary>PNR | PNNR | PJD | PJND (Decreto 1.808 ISLR).</summary>
        [StringLength(10)]
        public string? PersonaISLR { get; set; }

        /// <summary>Fundaciones sin fines de lucro calificadas, entes públicos o bancos locales exentos de retención ISLR.</summary>
        public bool EsExentoIslr { get; set; } = false;

        /// <summary>Empresa emisora de radio (alícuota especial reducida del 3% en publicidad — PUB-04).</summary>
        public bool EsRadioemisora { get; set; } = false;

        /// <summary>Ordinario | Especial | Formal | EntePublico (IVA Providencia SNAT/2025/000054).</summary>
        [StringLength(20)]
        public string CondicionIva { get; set; } = "Ordinario";

        /// <summary>null = regla empresa (75%) | 0 = Excluido Art. 3 | 75 = General | 100 = Sanción/Omisión.</summary>
        public int? PorcentajeRetencionIvaHabitual { get; set; }

        public int? ConceptoIslrSugeridoId { get; set; }

        [ForeignKey(nameof(ConceptoIslrSugeridoId))]
        public ConceptoOperacional? ConceptoIslrSugerido { get; set; }

        public int? CuentaContableCxpId { get; set; }

        public int DiasCredito { get; set; } = 15;

        public bool Activo { get; set; } = true;

        public string? Telefono { get; set; }

        public string? Direccion { get; set; }

        [EmailAddress(ErrorMessage = "Formato de email inválido")]
        [StringLength(120)]
        public string? Email { get; set; }

        public string? Cuentaasociadaconta { get; set; }

        [NotMapped]
        public bool ConfirmarCambioRifConHistorial { get; set; } = false;

        // --- NAVEGACIÓN ---
        // Relación con compras y productos para facilitar consultas
        public virtual ICollection<Compra>? Compras { get; set; }

        // --- MULTIEMPRESA (Fase 2) ---
        [Required]
        public int EmpresaId { get; set; } = 1;
    }
}