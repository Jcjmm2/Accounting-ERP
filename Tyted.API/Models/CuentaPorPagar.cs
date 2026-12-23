using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class CuentaPorPagar
    {
        [Key]
        public int Id { get; set; }
        public int? CompraId { get; set; }
        [ForeignKey("CompraId")]
        public Compra? Compra { get; set; }

        public int? GastoId { get; set; }
        [ForeignKey("GastoId")]
        public Gasto? Gasto { get; set; }

        // Desglose bruto / retenciones / neto pagable en USD:
        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoBrutoFacturaUSD { get; set; }
        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoRetencionIvaUSD { get; set; }
        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoRetencionIslrUSD { get; set; }

        // Neto pagable y saldo restante:
        public decimal MontoTotalUSD { get; set; }
        public decimal SaldoPendienteUSD { get; set; }

        public DateTime FechaRegistro { get; set; } = DateTime.Now;
        public DateTime FechaVencimiento { get; set; }

        // --- MULTIEMPRESA (Fase 2) ---
        [Required]
        public int EmpresaId { get; set; } = 1;
        public string Estado { get; set; } = "Pendiente";
    }
}