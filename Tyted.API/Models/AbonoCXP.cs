using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Historial de abonos/pagos a Cuentas por Pagar de proveedores.
    /// </summary>
    public class AbonoCXP
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int CuentaPorPagarId { get; set; }

        [ForeignKey(nameof(CuentaPorPagarId))]
        public CuentaPorPagar? CuentaPorPagar { get; set; }

        public DateTime FechaAbono { get; set; } = DateTime.Now;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoAbonadoMonedaBase { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal TasaDeCambio { get; set; } = 1m;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoAbonadoBs { get; set; }

        [StringLength(50)]
        public string? MetodoPago { get; set; }

        public int? CuentaContableId { get; set; }

        public int? CuentaBancariaId { get; set; }

        [StringLength(100)]
        public string? Referencia { get; set; }

        public int? AsientoContableId { get; set; }

        [StringLength(300)]
        public string? Notas { get; set; }
    }
}
