// Tyted.API.Models/ConceptoOperacional.cs
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Concepto de operación: puente entre la UI (selector del formulario fiscal)
    /// y el plan de cuentas de la empresa. Cuando el operador registra un gasto
    /// o una venta fiscal selecciona un concepto; el motor de asientos usa su
    /// CuentaContable para generar la partida doble sin que el usuario deba
    /// memorizar códigos contables. Catálogo POR EMPRESA (cada empresa tiene su
    /// propio plan de cuentas).
    /// </summary>
    public class ConceptoOperacional
    {
        [Key]
        public int Id { get; set; }

        /// <summary>Empresa a la que pertenece el concepto (aislamiento multiempresa).</summary>
        public int EmpresaId { get; set; } = 1;

        public Empresa? Empresa { get; set; }

        [Required, StringLength(150)]
        public string NombreConcepto { get; set; } = string.Empty; // Ej: "Uniformes"

        /// <summary>OPERACIÓN a la que aplica: COMPRA | VENTA | GASTO | ISLR | SISTEMA.</summary>
        [Required, StringLength(10)]
        public string TipoOperacion { get; set; } = "GASTO";

        /// <summary>Código de la cuenta del plan (ej. "5.1.1.1.14"); se valida contra el plan al contabilizar.</summary>
        [Required, StringLength(30)]
        public string CuentaContable { get; set; } = string.Empty;

        /// <summary>FK opcional hacia la cuenta contable oficial en CuentasContables.</summary>
        public int? CuentaContableId { get; set; }

        [ForeignKey(nameof(CuentaContableId))]
        [System.Text.Json.Serialization.JsonIgnore]
        public CuentaContable? CuentaContableNav { get; set; }

        /// <summary>Si es true, hereda y sincroniza el NombreCuenta oficial del Plan de Cuentas; si es false, usa el alias personalizado.</summary>
        public bool UsarNombreCuentaContable { get; set; } = true;

        // ------------------------------------------------------------------
        // ATRIBUTOS FISCALES (ISLR — Decreto 1.808). Sólo se usan cuando
        // TipoOperacion == "ISLR"; en los demás tipos permanecen en NULL/false.
        // La CuentaContable del concepto ISLR es el PASIVO "ISLR retenido por
        // pagar" que el motor de asientos usa en el Haber.
        // ------------------------------------------------------------------

        /// <summary>Código interno normalizado de la matriz Decreto 1.808 (ej. "HON-01", "CON-03", "TEC-02").</summary>
        [StringLength(20)]
        public string? CodigoInterno { get; set; }

        /// <summary>Código de operación SENIAT de 3 dígitos (ej. "002", "055").</summary>
        [StringLength(3)]
        public string? CodigoSeniat { get; set; }

        /// <summary>Tipo de entidad del proveedor/médico: PNR | PNNR | PJD | PJND.</summary>
        [StringLength(4)]
        public string? TipoPersona { get; set; }

        /// <summary>Porcentaje de la operación que integra la base imponible (ej. 100, 90, 50, 30, 25).</summary>
        [Column(TypeName = "decimal(6,2)")]
        public decimal PorcentajeBaseImponible { get; set; } = 100m;

        /// <summary>Tarifa de retención del Decreto 1.808 en porcentaje (ej. 3 = 3%; 0 cuando EsTarifa2 = true).</summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal? PorcentajeRetencion { get; set; }

        /// <summary>True para conceptos PJND que aplican escala progresiva acumulativa anual Tarifa N° 2 (15% / 22% / 34%).</summary>
        public bool EsTarifa2 { get; set; } = false;

        /// <summary>True si el concepto permite descontar el sustraendo (sólo PNR al 1% o 3%).</summary>
        public bool AplicaSustraendo { get; set; }

        /// <summary>Factor directo en UT del sustraendo (ej. 0.833334 para 1% y 2.500002 para 3%).</summary>
        [Column(TypeName = "decimal(10,6)")]
        public decimal FactorSustraendoUt { get; set; } = 0m;

        /// <summary>True si admite N° Control "NA" en el XML SENIAT (ej. nómina o documentos sin control).</summary>
        public bool PermiteControlNA { get; set; } = false;

        public bool Activo { get; set; } = true;

        /// <summary>
        /// Sustraendo en Bolívares (Bs.) precalculado con la Unidad Tributaria
        /// vigente. Se almacena congelado (auditable) y sólo se resta al IMPRIMIR
        /// el comprobante; el archivo XML de declaración lleva la base imponible
        /// entera y el portal aplica el sustraendo.
        /// </summary>
        [Column(TypeName = "decimal(18,4)")]
        public decimal? MontoSustraendoBs { get; set; }

        // ------------------------------------------------------------------
        // SUJECIÓN A ISLR EN GASTOS (modo híbrido). Sólo aplican cuando
        // TipoOperacion == "GASTO"; en los demás tipos se limpian. Marcan que
        // los gastos de este concepto suelen estar sujetos a retención de ISLR
        // y apuntan al concepto del catálogo ISLR que se SUGIERE preseleccionar
        // al emitir. La emisión SIEMPRE es explícita por documento (nunca
        // automática): la tarifa depende del tipo de persona del proveedor.
        // ------------------------------------------------------------------

        /// <summary>True si los gastos de este concepto suelen estar sujetos a retención de ISLR.</summary>
        public bool AplicaRetencionIslr { get; set; }

        /// <summary>Concepto ISLR del catálogo Decreto 1.808 sugerido (preselección al emitir).</summary>
        public int? ConceptoIslrSugeridoId { get; set; }

        [ForeignKey(nameof(ConceptoIslrSugeridoId))]
        public ConceptoOperacional? ConceptoSugeridoIslr { get; set; }
    }
}
