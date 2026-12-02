using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Movimiento de caja chica dentro de un turno (ingreso o egreso): compras
    /// menores, retiros de efectivo, ingresos sueltos, etc. Se descuenta del
    /// efectivo declarado para cuadrar el arqueo físico vs. el teórico.
    /// </summary>
    public class MovimientoCaja
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int CajaSesionId { get; set; }

        [ForeignKey(nameof(CajaSesionId))]
        public virtual CajaSesion? CajaSesion { get; set; }

        [Required]
        [StringLength(20)]
        public string Tipo { get; set; } = "EGRESO"; // INGRESO | EGRESO

        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }

        [StringLength(255)]
        public string Concepto { get; set; } = string.Empty;

        public DateTime Fecha { get; set; }

        [StringLength(100)]
        public string? Usuario { get; set; }
    }
}