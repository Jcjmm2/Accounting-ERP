using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Liquidación y pago de honorarios médicos por cuenta de terceros (Art. 10 LIVA / Decreto 1.808).
    /// La comisión de la clínica se retiene al liquidar/pagar al médico, junto con el ISLR aplicable.
    /// </summary>
    public class LiquidacionMedico
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required, StringLength(30)]
        public string NumeroLiquidacion { get; set; } = string.Empty;

        [Required]
        public int MedicoId { get; set; }

        [ForeignKey(nameof(MedicoId))]
        public Medico? Medico { get; set; }

        public DateTime FechaLiquidacion { get; set; } = DateTime.Now;

        /// <summary>Liquidada | Pagada | Anulada</summary>
        [Required, StringLength(20)]
        public string Estado { get; set; } = "Liquidada";

        [Column(TypeName = "decimal(18, 4)")]
        public decimal TotalBrutoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeComisionClinica { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoComisionClinicaUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal NetoMedicoUSD { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal TasaDeCambio { get; set; } = 1m;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal TotalBrutoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoComisionClinicaBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeIslr { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoSustraendoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoIslrRetenidoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal NetoAPagarMedicoBs { get; set; }

        public int? CuentaBancariaId { get; set; }

        public int? CuentaContableBancoId { get; set; }

        [StringLength(100)]
        public string? ReferenciaPago { get; set; }

        /// <summary>N° de factura emitida por el médico (opcional; fallback a NumeroLiquidacion para XML SENIAT).</summary>
        [StringLength(50)]
        public string? NumeroFacturaMedico { get; set; }

        /// <summary>N° de control de la factura del médico (opcional; fallback a "NA" para XML SENIAT).</summary>
        [StringLength(50)]
        public string? NumeroControlMedico { get; set; }

        public DateTime? FechaPago { get; set; }

        public int? AsientoLiquidacionId { get; set; }

        public int? AsientoPagoId { get; set; }

        [StringLength(400)]
        public string? Observaciones { get; set; }

        public int UsuarioId { get; set; } = 1;

        public ICollection<LiquidacionMedicoDetalle> Detalles { get; set; } = new List<LiquidacionMedicoDetalle>();
    }

    public class LiquidacionMedicoDetalle
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int LiquidacionMedicoId { get; set; }

        [ForeignKey(nameof(LiquidacionMedicoId))]
        public LiquidacionMedico? LiquidacionMedico { get; set; }

        [Required]
        public int VentaDetalleId { get; set; }

        [ForeignKey(nameof(VentaDetalleId))]
        public VentaDetalle? VentaDetalle { get; set; }

        public int VentaId { get; set; }

        [StringLength(30)]
        public string NumeroFactura { get; set; } = string.Empty;

        public DateTime FechaVenta { get; set; }

        [StringLength(300)]
        public string DescripcionServicio { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoBrutoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoBrutoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeComisionClinica { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoComisionUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoComisionBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal NetoMedicoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal NetoMedicoBs { get; set; }
    }
}
