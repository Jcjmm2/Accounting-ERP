using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class AbonoCXC
    {
        [Key]
        public int Id { get; set; }

        public int? EmpresaId { get; set; }

        public int CuentaPorCobrarId { get; set; }

        public DateTime FechaAbono { get; set; } = DateTime.Now;

        // Cuánto entregó el cliente en esta transacción ($)
        public decimal MontoAbonadoMonedaBase { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal? TasaDeCambio { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal? MontoAbonadoBs { get; set; }

        public string MetodoPago { get; set; } = string.Empty; // Efectivo, Zelle, Transferencia
        public string Notas { get; set; } = string.Empty;
        public int? CuentaContableId { get; set; }
        public int? CuentaBancariaId { get; set; }
        [StringLength(100)]
        public string? Referencia { get; set; }

        [StringLength(100)]
        public string? Usuario { get; set; }

        public int? AsientoContableId { get; set; }
    }
}