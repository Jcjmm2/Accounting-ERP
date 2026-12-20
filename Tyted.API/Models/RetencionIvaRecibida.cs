using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Tyted.API.Models
{
    /// <summary>
    /// Comprobante de Retención de IVA recibido de un cliente (Agente de Retención,
    /// Libro de Ventas SENIAT - Providencia SNAT/2015/0049). Soporta afectación a
    /// una o varias facturas y opera tanto en perfil CONTABLE como ERP_CLINICA.
    /// </summary>
    public class RetencionIvaRecibida
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int ClienteId { get; set; }

        [ForeignKey(nameof(ClienteId))]
        public Cliente? Cliente { get; set; }

        /// <summary>Número oficial SENIAT de 14 dígitos: AAAAMMSSSSSSSS.</summary>
        [Required, StringLength(20)]
        public string NumeroComprobante { get; set; } = string.Empty;

        /// <summary>Tipo de transacción SENIAT en Libro de Ventas: "01" por defecto.</summary>
        [Required, StringLength(2)]
        public string TipoTransaccion { get; set; } = "01";

        /// <summary>Fecha impresa en el comprobante emitido por el cliente.</summary>
        public DateTime FechaComprobante { get; set; }

        /// <summary>Fecha efectiva de recepción/aplicación que determina el período en el Libro de Ventas.</summary>
        public DateTime FechaRecepcion { get; set; }

        /// <summary>Porcentaje de retención aplicado por el cliente: 75 o 100.</summary>
        public int PorcentajeRetencion { get; set; } = 75;

        /// <summary>Total de IVA retenido en Bolívares (Bs.), suma de Detalles.</summary>
        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoTotalRetenidoBs { get; set; }

        /// <summary>Vigente | Anulada.</summary>
        [Required, StringLength(20)]
        public string Estado { get; set; } = "Vigente";

        /// <summary>Contrapartida contable en modo CONTABLE: CXC_CLIENTES o CAJA_PRINCIPAL.</summary>
        [StringLength(40)]
        public string? CuentaContrapartidaClave { get; set; }

        [StringLength(500)]
        public string? Observacion { get; set; }

        [StringLength(100)]
        public string? Usuario { get; set; }

        public DateTime FechaRegistro { get; set; } = DateTime.Now;

        /// <summary>Vínculo opcional al abono de CxC (perfil ERP_CLINICA).</summary>
        public int? AbonoCxcId { get; set; }

        /// <summary>Asiento contable generado (Debe IVA Retenido por Clientes | Haber CxC/Caja).</summary>
        public int? AsientoContableId { get; set; }

        /// <summary>Asiento de reversión contable si el comprobante se anula.</summary>
        public int? AsientoReversoId { get; set; }

        public DateTime? FechaAnulacion { get; set; }

        [StringLength(500)]
        public string? MotivoAnulacion { get; set; }

        // --- TRAZABILIDAD IMPRENTA DIGITAL (TFHKA /api/AplicarRetencion) ---
        public bool SincronizadoImprentaDigital { get; set; } = false;

        /// <summary>NO_APLICA | SINCRONIZADA | ERROR | ELIMINADA</summary>
        [StringLength(30)]
        public string? EstadoImprentaDigital { get; set; }

        [StringLength(500)]
        public string? MensajeImprentaDigital { get; set; }

        public DateTime? FechaSincronizacionDigitalUtc { get; set; }

        public List<RetencionIvaRecibidaDetalle> Detalles { get; set; } = new();
    }

    /// <summary>
    /// Detalle por cada factura afectada por un comprobante de retención de IVA recibido.
    /// Genera una línea independiente en el Libro de Ventas por cada factura afectada.
    /// </summary>
    public class RetencionIvaRecibidaDetalle
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int RetencionIvaRecibidaId { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(RetencionIvaRecibidaId))]
        public RetencionIvaRecibida? Retencion { get; set; }

        /// <summary>Id de la factura en Ventas (nullable si se carga una referencia histórica).</summary>
        public int? VentaId { get; set; }

        [ForeignKey(nameof(VentaId))]
        public Venta? Venta { get; set; }

        [Required, StringLength(30)]
        public string NumeroFacturaAfectada { get; set; } = string.Empty;

        /// <summary>Fecha de emisión de la factura afectada (determina si pertenece a un período anterior).</summary>
        public DateTime FechaFacturaAfectada { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal BaseImponibleBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal IvaFacturaBs { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal IvaRetenidoBs { get; set; }
    }
}
