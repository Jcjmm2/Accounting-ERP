using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class Categoria
    {
        [Key]
        public int IdCategoria { get; set; }

        [Required]
        [StringLength(100)]
        public string Nombre { get; set; } = string.Empty;

        // Porcentaje sugerido para esta categoría (ej: 30.00)
        [Column(TypeName = "decimal(5, 2)")]
        public decimal PorcentajeMargen { get; set; }

        // --- MULTIEMPRESA (Fase 2) ---
        [Required]
        public int EmpresaId { get; set; } = 1;

        // --- AGRUPACIÓN FISCAL CLÍNICA (Opción A · SNAT/2011/0071) ---
        /// <summary>Modo de impresión fiscal: DETALLADO | AGRUPADO_CATEGORIA | INTEGRADO_A_SERVICIO.</summary>
        [StringLength(30)]
        public string ModoImpresionFiscal { get; set; } = "AGRUPADO_CATEGORIA";

        [StringLength(250)]
        public string? EtiquetaFiscalResumen { get; set; }

        /// <summary>FK opcional auto-referenciada para que descartables (INTEGRADO_A_SERVICIO) se absorban en otra categoría.</summary>
        public int? CategoriaPadreFiscalId { get; set; }

        [ForeignKey(nameof(CategoriaPadreFiscalId))]
        [System.Text.Json.Serialization.JsonIgnore]
        public virtual Categoria? CategoriaPadreFiscal { get; set; }

        public bool EsInsumoDescartable { get; set; } = false;

        // --- NAVEGACIÓN ---
        // Permite acceder a los productos de esta categoría desde C#
        //public virtual ICollection<Producto>? Productos { get; set; }
    }
}