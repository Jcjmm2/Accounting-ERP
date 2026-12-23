using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Histórico de valores de la Unidad Tributaria (UT) decretados en Gaceta Oficial.
    /// Permite calcular retroactivamente el sustraendo y los tramos de Tarifa 2
    /// usando exactamente el valor vigente a la fecha de cada operación.
    /// </summary>
    [Table("ValoresUnidadTributaria")]
    public class ValorUnidadTributaria
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 4)")]
        public decimal Valor { get; set; }

        [Required]
        public DateTime FechaVigenciaDesde { get; set; }

        [StringLength(255)]
        public string? GacetaOficial { get; set; }

        public bool Activo { get; set; } = true;

        public DateTime FechaRegistro { get; set; } = DateTime.UtcNow;
    }
}
