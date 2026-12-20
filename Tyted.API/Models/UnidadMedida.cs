using System.ComponentModel.DataAnnotations;

namespace Tyted.API.Models
{
    public class UnidadMedida
    {
        [Key]
        public int IdUnidad { get; set; }

        [Required]
        [MaxLength(50)]
        public string NombreUnidad { get; set; } = string.Empty; // Ej: Unidad, Caja, Paquete, Kg, Litro

        /// <summary>Código UNECE Rec 20 (Catálogo 12 TFHKA, 3 chars): NIU, KGM, LTR, ZZ, etc.</summary>
        [MaxLength(5)]
        public string? CodigoUnece { get; set; }
    }
}