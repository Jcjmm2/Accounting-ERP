using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Movimiento operativo de caja (cobros por factura/medio de pago, caja chica,
    /// cobros/pagos en efectivo de CxC/CxP). Sirve como puente trazable hacia Banco:
    /// cada movimiento nace en Caja (PENDIENTE_CIERRE / PENDIENTE_DEPOSITO) y se
    /// agrupa o deposita en CuentaBancaria generando MovimientoBancario y asiento contable.
    /// </summary>
    public class MovimientoCaja
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        public int? CajaSesionId { get; set; }

        [ForeignKey(nameof(CajaSesionId))]
        public virtual CajaSesion? CajaSesion { get; set; }

        /// <summary>INGRESO | EGRESO</summary>
        [Required]
        [StringLength(20)]
        public string Tipo { get; set; } = "EGRESO";

        /// <summary>EFECTIVO_USD | EFECTIVO_VES | PUNTO_VENTA | PAGO_MOVIL | ZELLE | CAJA_CHICA</summary>
        [Required]
        [StringLength(40)]
        public string MetodoPago { get; set; } = "CAJA_CHICA";

        /// <summary>USD | VES</summary>
        [Required]
        [StringLength(5)]
        public string Moneda { get; set; } = "USD";

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoVES { get; set; }

        [StringLength(100)]
        public string? Referencia { get; set; }

        /// <summary>VENTA | CXC | CXP | CAJA_CHICA</summary>
        [StringLength(30)]
        public string? OrigenModulo { get; set; }

        public int? OrigenId { get; set; }

        /// <summary>Cuenta contable de caja puente (1.1.1.1.01 o la seleccionada en sesión).</summary>
        public int? CuentaContableCajaId { get; set; }

        /// <summary>Banco / POS sugerido al momento de facturar (para preagrupación al cierre).</summary>
        public int? CuentaBancariaSugeridaId { get; set; }

        [ForeignKey(nameof(CuentaBancariaSugeridaId))]
        public virtual CuentaBancaria? CuentaBancariaSugerida { get; set; }

        /// <summary>PENDIENTE_CIERRE | PENDIENTE_DEPOSITO | EN_CAJA | LIQUIDADO_BANCO | ANULADO</summary>
        [Required]
        [StringLength(30)]
        public string EstadoLiquidacion { get; set; } = "PENDIENTE_CIERRE";

        /// <summary>MovimientoBancario consolidado al que fue pasado al cerrar/depositar.</summary>
        public int? MovimientoBancarioId { get; set; }

        [ForeignKey(nameof(MovimientoBancarioId))]
        public virtual MovimientoBancario? MovimientoBancario { get; set; }

        public int? AsientoLiquidacionId { get; set; }

        [StringLength(255)]
        public string Concepto { get; set; } = string.Empty;

        public DateTime Fecha { get; set; }

        [StringLength(100)]
        public string? Usuario { get; set; }
    }
}
