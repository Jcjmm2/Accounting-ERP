using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class ExtractoBancarioLinea
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int CuentaBancariaId { get; set; }

        [ForeignKey(nameof(CuentaBancariaId))]
        public CuentaBancaria? CuentaBancaria { get; set; }

        public int? ConciliacionBancariaId { get; set; }

        public DateTime Fecha { get; set; }

        [StringLength(100)]
        public string? Referencia { get; set; }

        [StringLength(300)]
        public string Descripcion { get; set; } = string.Empty;

        /// <summary>Débito / salida en el estado de cuenta del banco.</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal Cargo { get; set; }

        /// <summary>Crédito / depósito en el estado de cuenta del banco.</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal Abono { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal? SaldoBanco { get; set; }

        /// <summary>PENDIENTE | CONCILIADO</summary>
        [Required, StringLength(20)]
        public string Estado { get; set; } = "PENDIENTE";
    }

    public class ConciliacionBancaria
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int CuentaBancariaId { get; set; }

        [ForeignKey(nameof(CuentaBancariaId))]
        public CuentaBancaria? CuentaBancaria { get; set; }

        public int? PeriodoContableId { get; set; }

        public DateTime FechaCorte { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal SaldoExtractoBanco { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal SaldoLibros { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PartidasTransitoIngresos { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PartidasTransitoEgresos { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal Diferencia { get; set; }

        /// <summary>Borrador | Cerrada</summary>
        [Required, StringLength(20)]
        public string Estado { get; set; } = "Borrador";

        public int UsuarioId { get; set; } = 1;

        public DateTime FechaCreacion { get; set; } = DateTime.Now;

        public DateTime? FechaCierre { get; set; }

        [StringLength(400)]
        public string? Observaciones { get; set; }

        public ICollection<ConciliacionDetalle> Detalles { get; set; } = new List<ConciliacionDetalle>();
    }

    public class ConciliacionDetalle
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int ConciliacionBancariaId { get; set; }

        [ForeignKey(nameof(ConciliacionBancariaId))]
        public ConciliacionBancaria? ConciliacionBancaria { get; set; }

        public int? MovimientoBancarioId { get; set; }

        [ForeignKey(nameof(MovimientoBancarioId))]
        public MovimientoBancario? MovimientoBancario { get; set; }

        public int? ExtractoBancarioLineaId { get; set; }

        [ForeignKey(nameof(ExtractoBancarioLineaId))]
        public ExtractoBancarioLinea? ExtractoBancarioLinea { get; set; }

        /// <summary>AUTOMATICO | MANUAL | AJUSTE</summary>
        [Required, StringLength(20)]
        public string TipoCruce { get; set; } = "MANUAL";

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoConciliado { get; set; }

        public DateTime FechaCruce { get; set; } = DateTime.Now;
    }
}
