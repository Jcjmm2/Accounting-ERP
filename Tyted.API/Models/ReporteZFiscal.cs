using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class ReporteZFiscal
    {
        [Key]
        public int Id { get; set; }

        public int EmpresaId { get; set; }

        [Required, StringLength(20)]
        public string SerialMaquinaFiscal { get; set; } = string.Empty;

        [Required, StringLength(10)]
        public string NumeroZ { get; set; } = string.Empty;

        public DateTime FechaReporte { get; set; }

        [StringLength(20)]
        public string? FacturaDesde { get; set; }

        [StringLength(20)]
        public string? FacturaHasta { get; set; }

        public int CantidadFacturas { get; set; }

        [StringLength(20)]
        public string? NotaCreditoDesde { get; set; }

        [StringLength(20)]
        public string? NotaCreditoHasta { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalExentoBs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Base16Bs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Iva16Bs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Base8Bs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Iva8Bs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Base31Bs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Iva31Bs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalIgtfBs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalVentasDiariasBs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalErpBs { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal DiferenciaBs { get; set; }

        public int UsuarioId { get; set; }

        public DateTime FechaRegistroUtc { get; set; } = DateTime.UtcNow;
    }
}
