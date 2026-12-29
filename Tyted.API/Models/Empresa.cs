using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class Empresa
    {
        [Key]
        public int Id { get; set; }

        [Required, StringLength(200)]
        public string RazonSocial { get; set; } = string.Empty;

        [Required, StringLength(20)]
        public string RIF { get; set; } = string.Empty;

        [StringLength(500)]
        public string Direccion { get; set; } = string.Empty;

        [StringLength(100)]
        public string Telefono { get; set; } = string.Empty;

        [EmailAddress, StringLength(100)]
        public string Email { get; set; } = string.Empty;

        // Tipo de Contribuyente: "Ordinario", "Especial", "Formal"
        [Required, StringLength(50)]
        public string TipoContribuyente { get; set; } = "Ordinario";

        // --- PERFIL DE ENTORNO (NIVEL 1 DE AISLAMIENTO) ---
        // Define qué módulos se encienden visual y funcionalmente para esta
        // empresa, independientemente del rol del usuario:
        //   "CONTABLE"   -> Sólo CONTABILIDAD + FISCAL (IVA SENIAT) + SISTEMA.
        //                   Es el valor por defecto de las empresas existentes,
        //                   para que un contador externo siga viendo la interfaz
        //                   limpia actual.
        //   "ERP_CLINICA"-> Habilita todos los módulos operativos (VENTAS, ALMACÉN,
        //                   COMPRAS) integrados con contabilidad y fiscal.
        // Se mantiene como string con validación en backend (no enum) para poder
        // incorporar perfiles futuros SIN requerir una migración de BD.
        [Required, StringLength(50)]
        public string TipoPerfil { get; set; } = "CONTABLE";

        /// <summary>
        /// Formato de emisión fiscal de la empresa:
        ///   "FORMA_LIBRE"      -> Facturación en forma libre preimpresa (Art. 33 PA 0071)
        ///   "DIGITAL"          -> Facturación digital / imprenta digital
        ///   "MAQUINA_FISCAL"   -> Máquina fiscal (habilita Corte X / Corte Z en caja)
        ///   "TICKET_NO_FISCAL" -> Ticket no fiscal de control interno (sin Libro de Ventas)
        /// </summary>
        [Required, StringLength(30)]
        public string FormatoEmision { get; set; } = "FORMA_LIBRE";

        /// <summary>
        /// Formato de papel predeterminado para documentos no fiscales (TICKET_NO_FISCAL en ERP_COMERCIAL):
        ///   "80MM"  -> Ticket térmico 80 mm
        ///   "CARTA" -> Nota de Entrega en hoja blanca tamaño Carta
        /// </summary>
        [Required, StringLength(15)]
        public string FormatoPapelNoFiscal { get; set; } = "80MM";

        /// <summary>Habilita el submódulo de cesión de cartera Cashea (true por defecto en ERP_CLINICA; opcional en ERP_COMERCIAL).</summary>
        public bool HabilitarCashea { get; set; } = false;

        /// <summary>Habilita el módulo especializado de Licores / Bodegón (solo válido cuando TipoPerfil == "ERP_COMERCIAL").</summary>
        public bool HabilitarModuloLicores { get; set; } = false;

        [StringLength(50)]
        public string? NumeroLicenciaLicores { get; set; }

        /// <summary>Permite facturar temporalmente sin stock disponible mientras se levanta inventario físico (solo ERP_COMERCIAL).</summary>
        public bool PermitirFacturarSinStock { get; set; } = false;

        // --- CLASIFICACIÓN FISCAL SENIAT ---
        // Porcentaje de retención de IVA que la empresa aplica como Agente de
        // Retención en sus compras. 0 = Contribuyente Ordinario (no retiene);
        // 75 = regla general (Providencia SNAT/2025/000054); 100 = Sujeto
        // Pasivo Especial con omisión de deberes formales del proveedor.
        [Column(TypeName = "decimal(18,4)")]
        public decimal TasaRetencionIvaDefecto { get; set; } = 0m;

        /// <summary>Momento predeterminado para causar la retención ISLR: "ABONO_EN_CUENTA" | "AL_PAGAR".</summary>
        [Required, StringLength(25)]
        public string MomentoRetencionIslrDefecto { get; set; } = "ABONO_EN_CUENTA";

        /// <summary>Si es true, incluye la etiqueta opcional &lt;FechaOperacion&gt; en DetalleRetencion del XML ISLR SENIAT.</summary>
        public bool IncluirFechaOperacionXml { get; set; } = false;

        // --- CONFIGURACIÓN DE MÁQUINA FISCAL LOCAL (Tyted.FiscalAgent / HKA80) ---
        [Required, StringLength(200)]
        public string UrlAgenteFiscal { get; set; } = "http://localhost:5180";

        [StringLength(200)]
        public string? ApiKeyAgenteFiscal { get; set; }

        [StringLength(20)]
        public string? SerialMaquinaFiscal { get; set; }

        [StringLength(20)]
        public string? PuertoComFiscal { get; set; } = "COM3";

        /// <summary>Mapeo JSON de medios Tyted → códigos HKA80 (01..24). Bloqueado '07' para divisas IGTF.</summary>
        public string? MapaMediosPagoFiscalJson { get; set; }

        // --- MÁRGENES SUGERIDOS POR LISTA DE PRECIOS ---
        [Column(TypeName = "decimal(6,2)")]
        public decimal? MargenPrecio1Defecto { get; set; }

        [Column(TypeName = "decimal(6,2)")]
        public decimal? MargenPrecio2Defecto { get; set; }

        [Column(TypeName = "decimal(6,2)")]
        public decimal? MargenPrecio3Defecto { get; set; }

        /// <summary>Método de cálculo de precios sugeridos: "SOBRE_COSTO" | "MARGEN_VENTA".</summary>
        [Required, StringLength(20)]
        public string MetodoCalculoMargen { get; set; } = "SOBRE_COSTO";

        // --- MÉTODOS DE PAGO EN CAJA (POS) ---
        /// <summary>Lista JSON de métodos de pago configurables por empresa.</summary>
        public string? MetodosPagoConfigJson { get; set; }

        /// <summary>Código del método de pago predeterminado para cajeros (ej. EFECTIVO_VES, PUNTO_VENTA).</summary>
        [StringLength(40)]
        public string? MetodoPagoDefecto { get; set; }

        // Opcional: Para el pie de página de facturas
        public string? LeyendaFactura { get; set; }
    }
}