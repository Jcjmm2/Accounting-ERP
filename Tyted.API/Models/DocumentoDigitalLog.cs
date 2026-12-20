using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Tyted.API.Models
{
    /// <summary>
    /// Bitácora técnica e idempotencia por intento/documento emitido ante Imprenta Digital (TFHKA v2.3).
    /// </summary>
    public class DocumentoDigitalLog
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; }

        [Required]
        public int VentaId { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(VentaId))]
        public Venta? Venta { get; set; }

        /// <summary>Código TFHKA: 01 Factura | 02 NC | 03 ND | 04 Guía/NE | 05/06/07 Retención.</summary>
        [Required, StringLength(5)]
        public string TipoDocumento { get; set; } = "01";

        /// <summary>Identificador idempotente por transacción enviada al proveedor.</summary>
        [Required, StringLength(64)]
        public string TransaccionId { get; set; } = string.Empty;

        /// <summary>NO_APLICA | PENDIENTE | TIMBRADO | RECHAZADO | ERROR_RED</summary>
        [Required, StringLength(20)]
        public string EstadoTimbrado { get; set; } = "PENDIENTE";

        [StringLength(20)]
        public string? CodigoRespuestaApi { get; set; }

        [StringLength(1000)]
        public string? MensajeRespuesta { get; set; }

        [StringLength(30)]
        public string? NumeroControlAsignado { get; set; }

        [StringLength(60)]
        public string? RangoAsignado { get; set; }

        [StringLength(20)]
        public string? FechaAsignacionControl { get; set; }

        [StringLength(20)]
        public string? HoraAsignacionControl { get; set; }

        public string? RequestJson { get; set; }

        public string? ResponseJson { get; set; }

        public int Intentos { get; set; } = 0;

        public DateTime? UltimoIntentoUtc { get; set; }

        public DateTime? ProximoReintentoUtc { get; set; }

        [StringLength(500)]
        public string? UrlPdfOficial { get; set; }

        [StringLength(40)]
        public string? EstadoCorreo { get; set; }

        public DateTime? FechaUltimoCorreoUtc { get; set; }

        public DateTime FechaCreacionUtc { get; set; } = DateTime.UtcNow;
    }
}
