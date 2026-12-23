using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Acumulador anual en Unidades Tributarias (UT) por empresa, ejercicio fiscal y RIF
    /// para Personas Jurídicas No Domiciliadas (PJND) sujetas a Tarifa N° 2 (Art. 52 LISLR
    /// y Art. 9 Parágrafo Primero Decreto 1.808):
    ///   Hasta 2.000 UT -> 15% (sustr. 0 UT)
    ///   De 2.000 a 3.000 UT -> 22% (sustr. 140 UT)
    ///   Más de 3.000 UT -> 34% (sustr. 500 UT)
    /// </summary>
    [Table("AcumuladosTarifa2Islr")]
    public class AcumuladoTarifa2Islr
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; }

        [Required]
        public int AnioFiscal { get; set; }

        /// <summary>RIF normalizado sin guiones ni espacios (ej. J300000000).</summary>
        [Required, StringLength(20)]
        public string RifSujeto { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18, 6)")]
        public decimal BaseAcumuladaUt { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 6)")]
        public decimal ImpuestoAcumuladoUt { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal BaseAcumuladaBs { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal RetenidoAcumuladoBs { get; set; } = 0m;

        public DateTime FechaUltimaActualizacion { get; set; } = DateTime.UtcNow;
    }
}
