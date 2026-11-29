using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class TasaDeCambio
    {
        [Key]
        public int IdTasa { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 6)")]
        public decimal Tasa { get; set; }

        [Required]
        public DateTime FechaVigencia { get; set; } // Corresponde a la "Fecha Valor" del BCV (00:00:00)

        [Required]
        [MaxLength(50)]
        public string NombreTasa { get; set; } = "BCV"; // "BCV", "USDT", "Efectivo USD", "Euro"

        [MaxLength(10)]
        public string MonedaOrigen { get; set; } = "USD";

        [MaxLength(10)]
        public string MonedaDestino { get; set; } = "VES";

        [Column(TypeName = "decimal(18, 6)")]
        public decimal? FactorSugerido { get; set; }

        [MaxLength(100)]
        public string? UsuarioRegistro { get; set; } // Ej. "BCV_Auto" o el username

        // Auditoría de cuándo se capturó el registro (distinta de la FechaVigencia,
        // que puede ser una fecha futura: la del día hábil siguiente).
        public DateTime FechaRegistro { get; set; } = DateTime.UtcNow;

        // null = tasa global (ej. BCV, única nacional); con valor = tasa operativa
        // exclusiva de una empresa (ej. USDT/Efectivo USD de la clínica).
        public int? EmpresaId { get; set; }
    }
}