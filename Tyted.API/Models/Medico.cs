// Tyted.API.Models/Medico.cs
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Maestro de Médicos por empresa (Facturación Clínica — Esquema A:
    /// Facturación por Cuenta de Terceros, Art. 10 Ley del IVA y Art. 4 de su
    /// Reglamento). Cada médico tiene su porcentaje de comisión clínica y la
    /// cuenta de PASIVO (2.1.x.xx) contra la que se contabilizan sus honorarios
    /// por cuenta de terceros (no se llevan a ingresos 4.1.* de la clínica).
    /// </summary>
    [Table("Medicos")]
    public class Medico
    {
        [Key]
        public int Id { get; set; }

        /// <summary>Empresa a la que pertenece el médico (selector global empresaActiva).</summary>
        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required, StringLength(200)]
        public string NombreCompleto { get; set; } = string.Empty;

        /// <summary>RIF del médico: V-12345678-9 (natural) o J-… (jurídico).</summary>
        [Required, StringLength(20)]
        public string Rif { get; set; } = string.Empty;

        /// <summary>Clasificación fiscal ISLR (Decreto 1.808): PNR | PNNR | PJD | PJND.</summary>
        [Required, StringLength(10)]
        public string TipoPersonaISLR { get; set; } = "PNR";

        /// <summary>Si es true, el beneficiario está exento de retención ISLR.</summary>
        public bool EsExentoIslr { get; set; } = false;

        /// <summary>Concepto de retención ISLR sugerido del catálogo Decreto 1.808.</summary>
        public int? ConceptoIslrSugeridoId { get; set; }

        [ForeignKey(nameof(ConceptoIslrSugeridoId))]
        public ConceptoOperacional? ConceptoIslrSugerido { get; set; }

        [StringLength(150)]
        public string Especialidad { get; set; } = string.Empty;

        /// <summary>N° de registro del Ministerio del Poder Popular para la Salud (MPPS).</summary>
        [StringLength(50)]
        public string? RegistroMpps { get; set; }

        /// <summary>Porcentaje de comisión clínica que corresponde al médico (ej. 30 = 30%).</summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal PorcentajeComisionClinica { get; set; } = 0m;

        /// <summary>Porcentaje de comisiones Cashea/Factoring asumido por este médico (null = usa configuración del plan Cashea; 0% inicial).</summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal? PorcentajeAsumeComisionCashea { get; set; }

        /// <summary>Cuenta contable de PASIVO (2.1.x.xx — Honorarios Médicos por Pagar) contra la que se contabilizan los honorarios por cuenta de terceros.</summary>
        [StringLength(30)]
        public string? CuentaContablePasivo { get; set; }

        public bool Activo { get; set; } = true;
    }
}