using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Maestro de Cuentas Bancarias de la empresa, enlazado 1:1 con una cuenta
    /// contable de movimiento (1.1.1.*).
    /// </summary>
    public class CuentaBancaria
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int CuentaContableId { get; set; }

        [ForeignKey(nameof(CuentaContableId))]
        public CuentaContable? CuentaContable { get; set; }

        [Required, StringLength(120)]
        public string Banco { get; set; } = string.Empty;

        [Required, StringLength(60)]
        public string NumeroCuenta { get; set; } = string.Empty;

        /// <summary>CORRIENTE | AHORRO | DIVISAS_CUSTODIA | ZELLE | CAJA</summary>
        [Required, StringLength(30)]
        public string TipoCuenta { get; set; } = "CORRIENTE";

        /// <summary>VES | USD</summary>
        [Required, StringLength(5)]
        public string Moneda { get; set; } = "VES";

        [Column(TypeName = "decimal(18, 4)")]
        public decimal SaldoInicial { get; set; }

        public DateTime FechaSaldoInicial { get; set; } = DateTime.Today;

        [StringLength(120)]
        public string? Titular { get; set; }

        public bool Activa { get; set; } = true;
    }
}
