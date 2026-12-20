using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Tyted.API.Models
{
    /// <summary>
    /// Configuración segura 1:1 por empresa para Facturación Digital
    /// (The Factory HKA Venezuela API v2.3, IT-21-01-01, extensible vía IImprentaDigitalProvider).
    /// Las credenciales se cifran en BD mediante IDataProtectionProvider con llaves
    /// persistidas en PostgreSQL (DataProtectionKeys) y nunca se devuelven en texto plano.
    /// </summary>
    public class ConfiguracionImprentaDigital
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(EmpresaId))]
        public Empresa? Empresa { get; set; }

        /// <summary>Proveedor de imprenta digital: "TFHKA" (extensible).</summary>
        [Required, StringLength(30)]
        public string Proveedor { get; set; } = "TFHKA";

        /// <summary>"DEMO" (demoemisionv2) | "PRODUCCION" (emisionv2).</summary>
        [Required, StringLength(20)]
        public string Ambiente { get; set; } = "DEMO";

        [StringLength(150)]
        public string? UsuarioApi { get; set; }

        /// <summary>Clave API cifrada con IDataProtectionProvider.</summary>
        [JsonIgnore]
        public string? ClaveApiEncriptada { get; set; }

        [JsonIgnore]
        public string? TokenJwtCache { get; set; }

        [JsonIgnore]
        public DateTime? TokenExpiraUtc { get; set; }

        /// <summary>Serie fiscal opcional; vacío "" en sistemas centralizados.</summary>
        [StringLength(20)]
        public string? Serie { get; set; }

        /// <summary>Código de sucursal (máx. 6 caracteres en schema TFHKA).</summary>
        [StringLength(6)]
        public string? Sucursal { get; set; }

        [Required, StringLength(30)]
        public string TipoDeVentaDefecto { get; set; } = "Interna";

        /// <summary>"VES" | "VED" | "BsD" configurable según validación en certificación DEMO.</summary>
        [Required, StringLength(10)]
        public string CodigoMonedaFiscal { get; set; } = "VES";

        /// <summary>"CON_GUION_DV" (ej. 26159207-0) | "SIN_GUION".</summary>
        [Required, StringLength(20)]
        public string FormatoIdComprador { get; set; } = "CON_GUION_DV";

        /// <summary>"UNIFICADA_INFO_ADICIONAL" | "SEPARAR_POR_TERCERO".</summary>
        [Required, StringLength(35)]
        public string ModoTercerosDigital { get; set; } = "UNIFICADA_INFO_ADICIONAL";

        public bool NotificarCorreoAuto { get; set; } = true;

        /// <summary>"AUTOMATICA" | "PREASIGNACION".</summary>
        [Required, StringLength(20)]
        public string ModoAsignacionControl { get; set; } = "AUTOMATICA";

        [StringLength(20)]
        public string? RangoPreasignadoDesde { get; set; }

        [StringLength(20)]
        public string? RangoPreasignadoHasta { get; set; }

        public bool Activa { get; set; } = false;

        public DateTime? UltimaPruebaUtc { get; set; }

        [StringLength(30)]
        public string? UltimoEstadoConexion { get; set; }

        [StringLength(500)]
        public string? UltimaRespuestaMensaje { get; set; }
    }
}
