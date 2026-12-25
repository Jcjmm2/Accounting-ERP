using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace Tyted.API.Models
{
    public class Producto
    {
        [Key]
        [StringLength(100)] // Coincide con nvarchar(100)
        public string CodigoProd { get; set; } = string.Empty;

        [Required]
        public int IdCategoria { get; set; }

        [ForeignKey("IdCategoria")]
        [ValidateNever]
        public virtual Categoria? Categoria { get; set; }

        [Required]
        public int IdTasaIVA { get; set; }

        [ForeignKey("IdTasaIVA")]
        [ValidateNever]
        public virtual TasaIVA? TasaIVA { get; set; }

        [Required]
        public int CodigoProv { get; set; } // <--- CAMBIADO A INT (Era el error de Cast)

        [ForeignKey("CodigoProv")]
        [ValidateNever]
        public virtual Proveedor? Proveedor { get; set; }
        
        [Required]
        [StringLength(510)] // Coincide con nvarchar(510)
        public string Descripcion { get; set; } = string.Empty;

        [Required]
        [StringLength(100)] // Coincide con nvarchar(100)
        public string TipoArt { get; set; } = "Bien";
        
        [Required]
        [Column(TypeName = "decimal(18, 4)")]
        public decimal CostoUnitarioBase { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 4)")]
        public decimal StockActual { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 4)")]
        public decimal StockMinimo { get; set; }

        [StringLength(100)]
        public string? CodigoBarras { get; set; } 

        public DateTime? FechaVencimiento { get; set; } 

        [Required]
        public DateTime FechaAdquisicion { get; set; } = DateTime.Now;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal? ImpuestoLicorPorcentaje { get; set; }

        public bool? ManejaImpuestoLicor { get; set; }

        [Required]
        public bool PermiteDesglose { get; set; }

        // --- MULTIEMPRESA (Fase 2) ---
        [Required]
        public int EmpresaId { get; set; } = 1;

        // --- SECTOR SALUD (Fase 2): servicio medico no descuenta stock ni kardex ---
        public bool EsServicio { get; set; } = false;

        // Concepto operacional (tipo VENTA) que genera el Haber del asiento.
        public int? ConceptoOperacionalId { get; set; }

        [ForeignKey(nameof(ConceptoOperacionalId))]
        public ConceptoOperacional? ConceptoOperacional { get; set; }

        // Relación con las unidades de venta
        public virtual ICollection<ProductosUnidad> UnidadesDeVenta { get; set; } = new List<ProductosUnidad>();

        // --- SECTOR SALUD / CLÍNICA ---
        [StringLength(30)]
        public string NaturalezaItem { get; set; } = "PRODUCTO";

        public bool ControlaInventario { get; set; } = true;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal CostoServicioBase { get; set; } = 0m;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal PorcentajeMargenDefecto { get; set; } = 0m;

        [StringLength(40)]
        public string? CategoriaFiscalClinica { get; set; }

        public bool EsInsumoDescartable { get; set; } = false;

        /// <summary>
        /// Regla ISLR por ítem para facturas mixtas: null = automático según EsServicio / NaturalezaItem
        /// (bienes muebles no retienen; servicios/honorarios sí), true/false = override explícito.
        /// </summary>
        public bool? SujetoRetencionIslr { get; set; }

        // --- COMERCIAL / LICORES Y TICKET TÉRMICO ---
        [StringLength(36)]
        public string? DescripcionCorta { get; set; }

        [Column(TypeName = "decimal(10, 4)")]
        public decimal? CapacidadLitros { get; set; }

        [StringLength(10)]
        public string? UnidadCapacidad { get; set; }

        [Column(TypeName = "decimal(5, 2)")]
        public decimal? GradosAlcohol { get; set; }

        [StringLength(15)]
        public string? OrigenEspecie { get; set; }

        // Alias técnico existente conservado por compatibilidad con POS antiguo.
    }
}