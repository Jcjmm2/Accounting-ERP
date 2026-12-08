using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Control farmacéutico de lotes y fechas de vencimiento para medicinas e insumos (FEFO).
    /// </summary>
    public class ProductoLote
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required, StringLength(100)]
        public string CodigoProd { get; set; } = string.Empty;

        [ForeignKey(nameof(CodigoProd))]
        public Producto? Producto { get; set; }

        [Required, StringLength(60)]
        public string NumeroLote { get; set; } = string.Empty;

        public DateTime? FechaVencimiento { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal StockInicial { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal StockDisponible { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal CostoUnitarioUSD { get; set; }

        public int? CompraId { get; set; }

        public DateTime FechaIngreso { get; set; } = DateTime.Now;

        public bool Activo { get; set; } = true;
    }
}
