using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class CuentaPorCobrar
    {
        [Key]
        public int Id { get; set; }
        public int? VentaId { get; set; }
        [ForeignKey("VentaId")]
        public Venta? Venta { get; set; }
        public int? CompraId { get; set; }

        // Cambiamos a los nombres que buscan tus servicios:
        public decimal MontoTotalUSD { get; set; } 
        public decimal SaldoPendienteUSD { get; set; }

        public DateTime FechaEmision { get; set; } = DateTime.Now;
        public DateTime FechaVencimiento { get; set; }

        // --- MULTIEMPRESA (Fase 2) ---
        [Required]
        public int EmpresaId { get; set; } = 1;
        public string Estado { get; set; } = "Pendiente";

        // --- CESIÓN DE CARTERA / CASHEA ---
        /// <summary>PACIENTE | CASHEA | REINTEGRO_RETENCION</summary>
        [StringLength(30)]
        public string TipoCartera { get; set; } = "PACIENTE";

        /// <summary>Deudor subrogado si difiere del cliente de la venta (ej. Grupo Cashea VE).</summary>
        public int? ClienteDeudorId { get; set; }

        public int? OrdenCasheaId { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal TasaOrigenBCV { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal? TasaUltimaRevaluacionBCV { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal? SaldoRevaluadoBs { get; set; }
    }
}