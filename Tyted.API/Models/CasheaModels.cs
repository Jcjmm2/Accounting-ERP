using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Configuración maestra de Grupo Cashea VE, Casa de Bolsa (Factoring) y cuentas
    /// contables VEN-NIF del submódulo de cesión de cartera por empresa.
    /// </summary>
    public class CasheaConfigEmpresa
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        /// <summary>Id de Grupo Cashea VE en Clientes (rol deudor/cesionario del 60%).</summary>
        public int? ClienteCasheaId { get; set; }

        /// <summary>CodigoProv de Grupo Cashea VE en Proveedores (rol emisor de factura tecnológica).</summary>
        public int? ProveedorCasheaId { get; set; }

        [StringLength(150)]
        public string RazonSocialCashea { get; set; } = "Grupo Cashea VE, C.A.";

        [StringLength(20)]
        public string RifCashea { get; set; } = "J-50193407-0";

        [StringLength(150)]
        public string? CasaBolsaNombre { get; set; } = "Casa de Bolsa / Factoring";

        [StringLength(20)]
        public string? CasaBolsaRif { get; set; }

        [StringLength(30)]
        public string CuentaCxcCasheaCodigo { get; set; } = "1.1.3.02";

        [StringLength(30)]
        public string CuentaCxcReintegroCodigo { get; set; } = "1.1.3.03";

        [StringLength(30)]
        public string CuentaGastoComisionCodigo { get; set; } = "5.1.2.05";

        [StringLength(30)]
        public string CuentaGastoFactoringCodigo { get; set; } = "5.1.2.06";

        [StringLength(30)]
        public string CuentaDiferencialIngresoCodigo { get; set; } = "4.2.1.01";

        [StringLength(30)]
        public string CuentaDiferencialGastoCodigo { get; set; } = "5.2.1.01";

        [StringLength(30)]
        public string CuentaAjusteRedondeoCodigo { get; set; } = "5.2.1.02";

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeIslrComision { get; set; } = 2m;

        public bool AplicaRetencionIva { get; set; } = false;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeRetencionIva { get; set; } = 75m;

        public bool Activa { get; set; } = true;
    }

    /// <summary>
    /// Catálogo parametrizable de planes Cashea (niveles 40/60, 50/50, 60/40) con
    /// tasas de comisión tecnológica, descuento factoring y regla de prorrateo clínica/médico.
    /// </summary>
    public class PlanCashea
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required, StringLength(100)]
        public string Nombre { get; set; } = string.Empty;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeInicial { get; set; } = 40m;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeFinanciado { get; set; } = 60m;

        /// <summary>% comisión tecnológica Cashea sobre venta total (ej. 4.0%).</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeComisionTec { get; set; } = 4m;

        public bool AplicaIvaComision { get; set; } = true;

        /// <summary>% descuento factoring sobre saldo financiado (ej. 4.0%).</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeDescuentoFactoring { get; set; } = 4m;

        /// <summary>Porcentaje de los costos financieros asumido por la clínica (default 100% en fase inicial).</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeAsumeClinica { get; set; } = 100m;

        /// <summary>Porcentaje de los costos financieros trasladado al médico (default 0% hasta acuerdo).</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeAsumeMedico { get; set; } = 0m;

        /// <summary>FIJO | PROPORCIONAL</summary>
        [Required, StringLength(20)]
        public string ModoProrrateo { get; set; } = "FIJO";

        public DateTime FechaVigenciaDesde { get; set; } = new DateTime(2026, 1, 1);
        public DateTime? FechaVigenciaHasta { get; set; }

        public bool Activo { get; set; } = true;
    }

    /// <summary>
    /// Subrogación de cartera Tramo B hacia Cashea (USD Indexado) con tasa BCV origen (T0)
    /// y trazabilidad hasta su liquidación en lote semanal.
    /// </summary>
    public class OrdenCashea
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int VentaId { get; set; }

        [ForeignKey(nameof(VentaId))]
        public Venta? Venta { get; set; }

        public int? CuentaPorCobrarId { get; set; }

        [ForeignKey(nameof(CuentaPorCobrarId))]
        public CuentaPorCobrar? CuentaPorCobrar { get; set; }

        public int? PlanCasheaId { get; set; }

        [ForeignKey(nameof(PlanCasheaId))]
        public PlanCashea? PlanCashea { get; set; }

        [Required, StringLength(80)]
        public string NumeroOrdenCashea { get; set; } = string.Empty;

        [StringLength(30)]
        public string? NumeroFactura { get; set; }

        public DateTime FechaEmision { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal TasaEmisionBCV { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoFacturaUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoInicialUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoFinanciadoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoPendienteUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoPropiosUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoTercerosUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeAsumeClinica { get; set; } = 100m;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeAsumeMedico { get; set; } = 0m;

        /// <summary>PENDIENTE_LIQUIDAR | LIQUIDADA | CANCELADA | AJUSTADA</summary>
        [Required, StringLength(25)]
        public string Estado { get; set; } = "PENDIENTE_LIQUIDAR";

        public int? LoteLiquidacionCasheaId { get; set; }

        public DateTime? FechaLiquidacion { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal? TasaLiquidacionBCV { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal? TasaUltimaRevaluacionBCV { get; set; }

        public DateTime? FechaUltimaRevaluacion { get; set; }

        public bool LiberadoParaMedicos { get; set; } = false;

        [StringLength(300)]
        public string? Observaciones { get; set; }
    }

    /// <summary>
    /// Lote semanal de conciliación y compensación Cashea (lunes a domingo) que
    /// integra en una transacción: factura digital Cashea, retenciones ISLR/IVA +
    /// reintegro, descuento factoring, diferencial cambiario e ingreso neto a banco.
    /// </summary>
    public class LoteLiquidacionCashea
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required, StringLength(50)]
        public string NumeroLote { get; set; } = string.Empty;

        public DateTime FechaInicioSemana { get; set; }
        public DateTime FechaFinSemana { get; set; }
        public DateTime FechaLiquidacion { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal TasaLiquidacionBCV { get; set; }

        [StringLength(60)]
        public string? NumeroFacturaCashea { get; set; }

        [StringLength(60)]
        public string? NumeroControlCashea { get; set; }

        [StringLength(120)]
        public string? SoporteCasaBolsa { get; set; }

        public int CuentaBancariaId { get; set; }

        [StringLength(100)]
        public string? ReferenciaBancaria { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoBrutoFinanciadoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoComisionTecUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoIvaComisionUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoDescuentoFactoringUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoNetoBancarioUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoNetoBancarioBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoIslrRetenidoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoIvaRetenidoBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoReintegroRetencionesBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal DiferencialCxcBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal DiferencialComisionesBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal DiferencialTercerosBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal AjusteRedondeoBs { get; set; }

        public int? CompraCasheaId { get; set; }
        public int? AsientoCompuestoId { get; set; }
        public int? MovimientoBancarioId { get; set; }
        public int? CuentaReintegroId { get; set; }

        /// <summary>LIQUIDADO | ANULADO</summary>
        [Required, StringLength(20)]
        public string Estado { get; set; } = "LIQUIDADO";

        public int UsuarioId { get; set; } = 1;

        public ICollection<LoteCasheaDetalle> Detalles { get; set; } = new List<LoteCasheaDetalle>();
    }

    public class LoteCasheaDetalle
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int LoteLiquidacionCasheaId { get; set; }

        [ForeignKey(nameof(LoteLiquidacionCasheaId))]
        public LoteLiquidacionCashea? Lote { get; set; }

        public int? OrdenCasheaId { get; set; }

        [StringLength(80)]
        public string? NumeroOrdenCashea { get; set; }

        /// <summary>ORDEN | CANCELACION | AJUSTE_ANTERIOR | CUPON_INICIAL</summary>
        [Required, StringLength(30)]
        public string TipoLinea { get; set; } = "ORDEN";

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoFinanciadoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoComisionTecUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoIvaComisionUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoDescuentoFactoringUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoNetoUSD { get; set; }

        [Column(TypeName = "decimal(18, 6)")]
        public decimal TasaEmisionBCV { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal DiferencialCxcBs { get; set; }

        [StringLength(250)]
        public string? Notas { get; set; }
    }
}
