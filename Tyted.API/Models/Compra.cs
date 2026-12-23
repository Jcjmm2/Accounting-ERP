// Tyted.API.Models/Compra.cs
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Tyted.API.Models;

namespace Tyted.API.Models
{
    public class Compra
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int? CodigoProv { get; set; } // FK de Proveedor

        [Required]
        public DateTime FechaCompra { get; set; }

        [Required, MaxLength(3)]
        public string? TipoMoneda { get; set; } // Ejemplo: HNL, VES, etc.

        [Column(TypeName = "decimal(18, 4)")]
        public decimal TasaDeCambio { get; set; }

        // -------------------------------------------------------------
        // NUEVOS CAMPOS PARA DESGLOSE DE TOTALES (REQUERIDO)
        // -------------------------------------------------------------
        [Column(TypeName = "decimal(18, 4)")]
        public decimal SubtotalMonedaBase { get; set; } // Valor sin IVA, en Moneda Base

        [Column(TypeName = "decimal(18, 4)")]
        public decimal IvaMonedaBase { get; set; }      // Monto de IVA, en Moneda Base

        [Column(TypeName = "decimal(18, 4)")]
        public decimal SubtotalMonedaExt { get; set; }  // Valor sin IVA, en Moneda Extranjera

        [Column(TypeName = "decimal(18, 4)")]
        public decimal IvaMonedaExt { get; set; }       // Monto de IVA, en Moneda Extranjera
        // -------------------------------------------------------------


        // Totales finales 
        [Column(TypeName = "decimal(18, 4)")]
        public decimal TotalMonedaBase { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal TotalMonedaExt { get; set; }

        
        // =============================================================
        // ✅ CORRECCIÓN 1: PROPIEDAD DE ESTADO DE ANULACIÓN
        // =============================================================
        [Required]
        public bool IsAnulada { get; set; } = false; 


        // --- PROPIEDADES DE NAVEGACIÓN ---

        // ✅ CORRECCIÓN 2: Se añade el atributo ForeignKey para ser explícito.
        [ForeignKey("CodigoProv")]
        public Proveedor? Proveedor { get; set; }

        // Esta es la relación correcta: Una compra tiene muchos detalles
        public virtual ICollection<CompraDetalle> Detalles { get; set; } = new List<CompraDetalle>();

        // --- Datos Fiscales ---
        [StringLength(50)]
        public string? NumeroFactura { get; set; }

        [StringLength(50)]
        public string? NumeroControl { get; set; }

        // --- Opciones de Reporte ---
        public bool AplicaLibroCompras { get; set; } = true;

        // --- RETENCIONES E IMPUESTOS TRANSACCIONALES (Sector salud) ---
        /// <summary>% de retención de IVA aplicada al proveedor (0, 75 o 100). Providencia SNAT/2025/000054.</summary>
        public decimal PorcentajeRetencionIva { get; set; }

        /// <summary>True si el pago en divisas fuera de la banca nacional generó IGTF (3%). No es crédito fiscal de IVA.</summary>
        public bool AplicaIgtf { get; set; }

        /// <summary>Monto de IGTF (3%) pagado, en moneda base (USD). Es mayor costo/gasto, no crédito fiscal.</summary>
        public decimal MontoIgtfPagado { get; set; }

        // --- Gastos por Servicios ---
        public bool EsGastoServicio { get; set; } = false;

        // Dentro de Compra.cs
        public bool EsCredito { get; set; } = false;
        public DateTime? FechaVencimiento { get; set; }
        /// <summary>Cuenta contable 1.1.1.* usada al pagar de contado (null => CAJA_PRINCIPAL).</summary>
        public int? CuentaCajaBancoId { get; set; }
        public int? CuentaBancariaId { get; set; }
        [StringLength(100)]
        public string? ReferenciaPago { get; set; }

        // --- PAGO DE LA FACTURA (retenciones IVA "al momento del pago") ---
        /// <summary>
        /// Comprobante del ASIENTO DE PAGO (Debe Proveedores | Haber Caja +
        /// Haber IVA Retenido por Entregar). Null = factura de crédito aún no
        /// pagada; idempotencia del endpoint «registrar-pago».
        /// </summary>
        public int? AsientoPagoId { get; set; }

        /// <summary>Fecha del pago registrado (rige el periodo contable del asiento de pago).</summary>
        public DateTime? FechaPago { get; set; }

        // --- MULTIEMPRESA E INTEGRACIÓN FISCAL/CONTABLE (Libro de Compras SENIAT) ---
        /// <summary>Empresa a la que pertenece la compra (selector global empresaActiva).</summary>
        public int EmpresaId { get; set; } = 1;

        /// <summary>Tipo de transacción SENIAT: 01-Registro, 02-Complemento, 03-Anulación.</summary>
        [StringLength(2)]
        public string TipoTransaccion { get; set; } = "01";

        /// <summary>Comprobante contable generado por el motor de asientos (integración administrativo-contable).</summary>
        public int? AsientoContableId { get; set; }

        /// <summary>
        /// Origen del documento: "COMPRAS" (módulo de compras con inventario) o
        /// "Fiscal" (alta desde el módulo fiscal: sin stock ni kardex).
        /// </summary>
        [StringLength(20)]
        public string Origen { get; set; } = "COMPRAS";

        // --- DESACOPLE EMISIÓN / IMPUTACIÓN (Art. 33/35 LIVA, Art. 75 PA 0071) ---
        /// <summary>Periodo contable de IMPUTACIÓN fiscal (define el Libro de Compras, la Forma 30 y el asiento contable).</summary>
        public int? PeriodoFiscalId { get; set; }

        /// <summary>Fecha de registro/imputación (dentro del periodo fiscal de imputación); FechaCompra es la de EMISIÓN impresa en el Libro de Compras.</summary>
        public DateTime? FechaRegistroFiscal { get; set; }

        /// <summary>Flag transitorio de confirmación cuando coincide N° Factura con otro serial de máquina fiscal.</summary>
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public bool ConfirmarDuplicadoMaquinaDistinta { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public int? RetencionIvaId { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public string? RetencionIvaNumero { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public int? ConceptoIslrId { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public decimal? BaseIslrBs { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public int? RetencionIslrId { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public string? RetencionIslrNumero { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public string? AdvertenciaIslr { get; set; }
    }

}