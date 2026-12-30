using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using Tyted.API.Helpers;

namespace Tyted.API.Models
{
    public class Venta
    {
        [Key]
        [Column("Id")] // <--- Esto resuelve el error "Invalid column name IdVenta"
        public int VentaId { get; set; }

        public DateTime FechaVenta { get; set; } = DateHelper.GetVenezuelaTime();

        [Required]
        public string TipoMoneda { get; set; } = "USD"; // Campo obligatorio en tu SQL

        [Column(TypeName = "decimal(18,4)")]
        public decimal TasaDeCambio { get; set; }

        [Column(TypeName = "decimal(18,4)")]
        public decimal SubtotalMonedaBase { get; set; }

        [Column(TypeName = "decimal(18,4)")]
        public decimal IvaMonedaBase { get; set; }

        [Column(TypeName = "decimal(18,4)")]
        public decimal TotalMonedaBase { get; set; }

        [Column(TypeName = "decimal(18,4)")]
        public decimal SubtotalMonedaExt { get; set; }

        [Column(TypeName = "decimal(18,4)")]
        public decimal IvaMonedaExt { get; set; }

        [Column(TypeName = "decimal(18,4)")]
        public decimal TotalMonedaExt { get; set; }

        public bool IsAnulada { get; set; } = false;

        [StringLength(20)]
        public string NumeroFactura { get; set; } = string.Empty;

        [StringLength(500)]
        public string? ObservacionAnulacion { get; set; }

        public int ClienteId { get; set; }
        // Campos adicionales que agregamos
        [ForeignKey("ClienteId")]
        public Cliente? Cliente { get; set; }
        public string? MetodoPago { get; set; }

        // --- SECTOR SALUD (Fase 2): paciente del POS, independiente del cliente fiscal ---
        [StringLength(200)]
        public string? Paciente { get; set; }
// --- SECTOR SALUD: Facturación por Cuenta de Terceros (Esquema A, Art. 10 LIVA) ---
        /// <summary>Id del paciente (Cliente con EsPaciente=true) del POS clínico.</summary>
        public int? PacienteId { get; set; }

        [StringLength(100)]
        public string? CedulaHistoria { get; set; }

        /// <summary>Id del Médico Tratante Principal (catálogo Medicos).</summary>
        public int? MedicoTratanteId { get; set; }

        [StringLength(50)]
        public string? NumeroCartaAval { get; set; }

        /// <summary>Cuenta contable de caja/banco (1.1.1.*) usada en pagos de contado.</summary>
        public int? CuentaCajaId { get; set; }

        /// <summary>True cuando la factura incluye honorarios por cuenta de terceros.</summary>
        public bool ContieneTerceros { get; set; } = false;

        /// <summary>True cuando se emitió como Factura Resumida por categorías + Anexo No Fiscal (ERP Clínica).</summary>
        public bool EmisionResumidaClinica { get; set; } = false;

        /// <summary>Snapshot JSON inmutable de las líneas fiscales resumidas emitidas.</summary>
        public string? SnapshotFiscalJson { get; set; }

        /// <summary>Formato de emisión: "FORMA_LIBRE" obligatorio cuando ContieneTerceros (prohíbe máquina fiscal).</summary>
        [StringLength(20)]
        public string FormatoEmision { get; set; } = "FORMA_LIBRE";
        
        [StringLength(100)]
        public string? Usuario { get; set; }

        public virtual ICollection<VentaPago> Pagos { get; set; } = new List<VentaPago>();

        // Estos campos existen en SQL pero no los usamos en la lógica del service, 
        // los dejamos por compatibilidad
        public decimal? TasaDia { get; set; }
        public decimal? TotalUSD { get; set; }
        public decimal? TotalVES { get; set; }

        public ICollection<VentaDetalle> Detalles { get; set; } = new List<VentaDetalle>();

        // Dentro de Venta.cs
        public bool EsCredito { get; set; } = false;
        public DateTime? FechaVencimiento { get; set; } // Solo si es crédito
        public int? PedidoId { get; set; } // Para vincular la venta con un pedido previo

        // --- VENTAS MIXTAS Y APLICACIÓN DE ANTICIPOS ---
        public bool EsVentaMixta { get; set; } = false;
        [StringLength(40)]
        public string? FinanciadorTipo { get; set; }
        [Column(TypeName = "decimal(18,4)")]
        public decimal MontoInicialPagadoUSD { get; set; }
        [Column(TypeName = "decimal(18,4)")]
        public decimal TotalAplicadoAnticiposUSD { get; set; }
        [Column(TypeName = "decimal(18,4)")]
        public decimal TotalAplicadoAnticiposVES { get; set; }

        [NotMapped]
        public List<AplicacionAnticipoVentaDto>? AplicacionesAnticipo { get; set; }

        [NotMapped]
        public decimal SaldoPendienteCxCUSD { get; set; }

        [NotMapped]
        public string? EstadoCobro { get; set; }

        // --- PAGO MIXTO + CESIÓN CASHEA ---
        public bool EsVentaCashea { get; set; } = false;
        public int? PlanCasheaId { get; set; }
        [StringLength(80)]
        public string? NumeroOrdenCashea { get; set; }
        [Column(TypeName = "decimal(18,4)")]
        public decimal MontoInicialCasheaUSD { get; set; }
        [Column(TypeName = "decimal(18,4)")]
        public decimal MontoFinanciadoCasheaUSD { get; set; }

        // --- MULTIEMPRESA E INTEGRACIÓN FISCAL/CONTABLE (Libro de Ventas SENIAT) ---
        /// <summary>Empresa a la que pertenece la venta (selector global empresaActiva).</summary>
        public int EmpresaId { get; set; } = 1;

        /// <summary>Turno de caja que emitió la venta POS; null para documentos fiscales.</summary>
        public int? CajaSesionId { get; set; }
        public CajaSesion? CajaSesion { get; set; }

        /// <summary>Tipo de transacción SENIAT: 01-Registro, 02-Complemento, 03-Anulación.</summary>
        [StringLength(2)]
        public string TipoTransaccion { get; set; } = "01";

        /// <summary>N° de Control del documento fiscal (factura del emisor). Null en MAQUINA_FISCAL.</summary>
        [StringLength(20)]
        public string? NumeroControl { get; set; }

        // --- TRAZABILIDAD DE MÁQUINA FISCAL (HKA80 / FISCAT) ---
        [StringLength(20)]
        public string? SerialMaquinaFiscal { get; set; }

        [StringLength(10)]
        public string? NumeroReporteZ { get; set; }

        [NotMapped]
        public string? NumeroFacturaFiscal { get; set; }

        /// <summary>Comprobante contable generado por el motor de asientos (integración administrativo-contable).</summary>
        public int? AsientoContableId { get; set; }

        /// <summary>
        /// Origen del documento: "POS" (caja/inventario) o "Fiscal" (alta desde
        /// el módulo fiscal: sin caja, sin stock y sin kardex).
        /// </summary>
        [StringLength(20)]
        public string Origen { get; set; } = "POS";

        // --- NOTAS DE CRÉDITO / DÉBITO Y CONTROL FISCAL (SNAT/2011/0071) ---
        /// <summary>Tipo comercial del documento: FAC | NC | ND.</summary>
        [Required, StringLength(3)]
        public string TipoDocumento { get; set; } = "FAC";

        /// <summary>FK a la factura origen afectada cuando TipoDocumento es NC o ND.</summary>
        public int? FacturaOrigenId { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(FacturaOrigenId))]
        public Venta? FacturaOrigen { get; set; }

        /// <summary>FK opcional a la NC errónea revertida cuando TipoDocumento=ND y TipoAjuste=REVERSO_NC.</summary>
        public int? NotaRevertidaId { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(NotaRevertidaId))]
        public Venta? NotaRevertida { get; set; }

        /// <summary>ANULACION_TOTAL | ANULACION_PARCIAL | DESCUENTO | CARGO_ADICIONAL | DIFERENCIAL_CAMBIARIO | REVERSO_NC</summary>
        [StringLength(40)]
        public string? TipoAjuste { get; set; }

        [StringLength(500)]
        public string? MotivoAjuste { get; set; }

        public bool EsDiferencialCambiario { get; set; } = false;

        /// <summary>EMITIDA | ANULADA_FISICA | ANULADA_NC | NO_FISCAL | ANULADA_NO_FISCAL</summary>
        [Required, StringLength(20)]
        public string EstadoFiscal { get; set; } = "EMITIDA";

        /// <summary>False para ventas emitidas en modo TICKET_NO_FISCAL (control interno sin Libro de Ventas SENIAT).</summary>
        public bool EsDocumentoFiscal { get; set; } = true;

        public bool ConfirmacionRetencionFisica { get; set; } = false;

        [StringLength(100)]
        public string? UsuarioAnulacionFisica { get; set; }

        [NotMapped]
        public string? FacturaOrigenNumero { get; set; }

        [NotMapped]
        public string? NotaRevertidaNumero { get; set; }

        // --- FASE 2 NC/ND: TRAZABILIDAD FINANCIERA (CxC / ANTICIPO / REEMBOLSO) ---
        [Column(TypeName = "decimal(18, 4)")]
        public decimal RebajaCxcUSD { get; set; } = 0m;

        public int? AnticipoGeneradoId { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoAnticipoGeneradoUSD { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoReembolsoUSD { get; set; } = 0m;

        /// <summary>ANTICIPO | REEMBOLSO | DEVOLUCION_CAJA_CONTADO (cuando una NC excede la CxC pendiente / factura de contado).</summary>
        [StringLength(40)]
        public string? DestinoExcedenteNC { get; set; }

        // --- TRAZABILIDAD DE FACTURACIÓN DIGITAL (TFHKA v2.3) ---
        [StringLength(20)]
        public string? Serie { get; set; }

        /// <summary>NO_APLICA | PENDIENTE | TIMBRADO | RECHAZADO | ERROR_RED</summary>
        [StringLength(20)]
        public string? EstadoTimbradoDigital { get; set; }

        [StringLength(64)]
        public string? TransaccionIdDigital { get; set; }

        [StringLength(20)]
        public string? FechaAsignacionControl { get; set; }

        [StringLength(20)]
        public string? HoraAsignacionControl { get; set; }

        [NotMapped]
        public string? MensajeTimbradoDigital { get; set; }

        [NotMapped]
        public string? EstadoCorreoDigital { get; set; }

        // --- IGTF 3 % (SUJETOS PASIVOS ESPECIALES — PROVIDENCIA SNAT/2022/000013) ---
        public bool AplicaIgtf { get; set; } = false;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal BaseIgtfMonedaBase { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal BaseIgtfMonedaExt { get; set; } = 0m;

        [Column(TypeName = "decimal(5, 2)")]
        public decimal PorcentajeIgtf { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal MontoIgtfMonedaBase { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal MontoIgtfMonedaExt { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal TotalAPagarMonedaBase { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 2)")]
        public decimal TotalAPagarMonedaExt { get; set; } = 0m;

        [NotMapped]
        public bool ExonerarIgtf { get; set; } = false;

        // --- DEVOLUCIÓN CONTADO A CAJA, RE-FACTURACIÓN Y TASA HISTÓRICA ---
        public int? NotaCreditoReemplazoId { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(NotaCreditoReemplazoId))]
        public Venta? NotaCreditoReemplazo { get; set; }

        public bool UsaTasaHistoricaOrigen { get; set; } = false;

        [StringLength(100)]
        public string? SupervisorAutorizadorTasa { get; set; }

        [NotMapped]
        public bool UsarTasaHistoricaOrigen { get; set; } = false;

        [NotMapped]
        public string? ClaveSupervisor { get; set; }

        [NotMapped]
        public string? UsernameSupervisor { get; set; }

        [NotMapped]
        public string? AutorizacionPrecioToken { get; set; }

        [NotMapped]
        public bool ValidarPreciosPos { get; set; } = false;

        [NotMapped]
        public bool UsuarioEsSupervisorPos { get; set; } = false;

        [NotMapped]
        public decimal DiferencialCambiarioCompensacionBs { get; set; } = 0m;
    }

}