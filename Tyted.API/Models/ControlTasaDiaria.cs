#nullable enable
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models;

/// <summary>
/// Caché persistente de las lecturas automáticas al portal oficial del BCV
/// ejecutadas por BcvSyncBackgroundService o consultas bajo demanda.
/// </summary>
public class TasaBcvConsultaCache
{
    [Key]
    public int Id { get; set; }

    public DateTime FechaConsultaUtc { get; set; } = DateTime.UtcNow;

    [Required, StringLength(10)]
    public string FechaTrabajoVen { get; set; } = string.Empty; // YYYY-MM-DD

    [Column(TypeName = "decimal(18, 4)")]
    public decimal ValorBcv { get; set; }

    [StringLength(100)]
    public string? FechaValorBcv { get; set; }

    [Required, StringLength(60)]
    public string Fuente { get; set; } = "N/A";

    public bool Exitosa { get; set; }

    [StringLength(500)]
    public string? DetalleError { get; set; }
}

/// <summary>
/// Registro único diario por empresa ERP_CLINICA que audita quién y cómo confirmó
/// la tasa operativa BCV del día antes de iniciar operaciones.
/// </summary>
public class ConfirmacionTasaDiaria
{
    [Key]
    public int Id { get; set; }

    [Required]
    public int EmpresaId { get; set; }

    [ForeignKey(nameof(EmpresaId))]
    public Empresa? Empresa { get; set; }

    [Required, StringLength(10)]
    public string FechaTrabajo { get; set; } = string.Empty; // YYYY-MM-DD (America/Caracas)

    [Column(TypeName = "decimal(18, 4)")]
    public decimal ValorTasaConfirmada { get; set; }

    [StringLength(100)]
    public string? FechaValorBcv { get; set; }

    /// <summary>BCV_AUTO | MANUAL_4D | CONTINGENCIA_ULTIMA_BD</summary>
    [Required, StringLength(40)]
    public string OrigenConfirmacion { get; set; } = "BCV_AUTO";

    [Required, StringLength(100)]
    public string UsuarioResponsable { get; set; } = string.Empty;

    public DateTime FechaConfirmacionUtc { get; set; } = DateTime.UtcNow;

    public int? TasaDeCambioId { get; set; }

    [StringLength(300)]
    public string? Observacion { get; set; }
}
