using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Libro auxiliar de movimientos bancarios en la moneda de la cuenta bancaria
    /// (VES o USD/Zelle) y su equivalente contable en Bs.
    /// </summary>
    public class MovimientoBancario
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int CuentaBancariaId { get; set; }

        [ForeignKey(nameof(CuentaBancariaId))]
        public CuentaBancaria? CuentaBancaria { get; set; }

        public int? AsientoContableId { get; set; }

        public DateTime Fecha { get; set; } = DateTime.Now;

        /// <summary>INGRESO | EGRESO</summary>
        [Required, StringLength(15)]
        public string Tipo { get; set; } = "INGRESO";

        /// <summary>COBRO_VENTA | COBRO_CXC | PAGO_PROVEEDOR | PAGO_MEDICO | TRANSFERENCIA | COMISION_BANCARIA | IGTF | NOTA_DEBITO | NOTA_CREDITO | MANUAL</summary>
        [Required, StringLength(30)]
        public string TipoMovimiento { get; set; } = "MANUAL";

        [StringLength(100)]
        public string? Referencia { get; set; }

        [Required, StringLength(300)]
        public string Concepto { get; set; } = string.Empty;

        [StringLength(30)]
        public string? OrigenModulo { get; set; }

        public int? OrigenId { get; set; }

        /// <summary>Monto en la moneda nativa de la cuenta bancaria (VES o USD).</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoMonedaCuenta { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal TasaDeCambio { get; set; } = 1m;

        /// <summary>Equivalente en Bolívares registrado en el libro contable.</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal ComisionBancariaBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal RetencionIslrPosBs { get; set; }

        /// <summary>PENDIENTE | CONCILIADO | ANULADO</summary>
        [Required, StringLength(20)]
        public string EstadoConciliacion { get; set; } = "PENDIENTE";

        public int? ConciliacionDetalleId { get; set; }
    }
}
