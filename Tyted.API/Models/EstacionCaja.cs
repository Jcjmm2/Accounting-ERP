#nullable enable
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    [Table("EstacionesCaja")]
    public class EstacionCaja
    {
        [Key]
        public int Id { get; set; }

        public int EmpresaId { get; set; }

        [Required]
        [StringLength(40)]
        public string CodigoEstacion { get; set; } = string.Empty;

        [Required]
        [StringLength(120)]
        public string Nombre { get; set; } = string.Empty;

        /// <summary>CAJA_FISCAL | OFICINA</summary>
        [Required]
        [StringLength(20)]
        public string TipoEstacion { get; set; } = "CAJA_FISCAL";

        [Required]
        [StringLength(200)]
        public string UrlAgenteFiscal { get; set; } = "http://localhost:5180";

        [StringLength(200)]
        public string ApiKeyAgente { get; set; } = string.Empty;

        [StringLength(20)]
        public string? PuertoComDetectado { get; set; }

        [StringLength(30)]
        public string? SerialMaquinaFiscal { get; set; }

        public bool Activa { get; set; } = true;

        public DateTime? UltimaVerificacionUtc { get; set; }
    }
}
