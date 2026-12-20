#nullable enable
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Ajuste negativo (por NC) o positivo (por ND) sobre honorarios médicos por cuenta de terceros.
    /// Permite netear honorarios pendientes (recalculando ISLR Decreto 1.808) o arrastrar un
    /// débito/saldo a descontar en futuras liquidaciones cuando el honorario ya estaba liquidado.
    /// </summary>
    public class AjusteHonorarioMedico
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int MedicoId { get; set; }

        [ForeignKey(nameof(MedicoId))]
        public Medico? Medico { get; set; }

        [Required]
        public int FacturaOrigenId { get; set; }

        [Required]
        public int NotaAjusteId { get; set; }

        public int? DetalleNotaId { get; set; }

        public int? DetalleFacturaOrigenId { get; set; }

        /// <summary>DEBITO_NC | CREDITO_ND</summary>
        [Required, StringLength(20)]
        public string TipoAjuste { get; set; } = "DEBITO_NC";

        [StringLength(30)]
        public string NumeroNota { get; set; } = string.Empty;

        [StringLength(30)]
        public string NumeroFacturaOrigen { get; set; } = string.Empty;

        [StringLength(300)]
        public string DescripcionServicio { get; set; } = string.Empty;

        public bool YaEstabaLiquidado { get; set; } = false;

        public int? LiquidacionOrigenId { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoBrutoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoBrutoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeComisionClinica { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal NetoMedicoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal NetoMedicoBs { get; set; }

        /// <summary>PENDIENTE | APLICADO_EN_PENDIENTE | COMPENSADO_AUTO | APLICADO | ANULADO</summary>
        [Required, StringLength(30)]
        public string Estado { get; set; } = "PENDIENTE";

        public int? LiquidacionAplicadaId { get; set; }

        [StringLength(100)]
        public string? UsuarioAutorizador { get; set; }

        public DateTime FechaRegistro { get; set; } = DateTime.UtcNow;

        [StringLength(400)]
        public string? Observacion { get; set; }
    }
}
