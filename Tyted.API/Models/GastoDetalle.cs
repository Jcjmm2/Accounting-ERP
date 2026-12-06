using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models;

public class GastoDetalle
{
    [Key]
    public int Id { get; set; }

    public int GastoId { get; set; }

    [ForeignKey(nameof(GastoId))]
    public Gasto? Gasto { get; set; }

    public int? ConceptoOperacionalId { get; set; }

    [StringLength(300)]
    public string Descripcion { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,4)")]
    public decimal MontoBase { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal TasaIVA { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal MontoIva { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal TotalLinea { get; set; }
}
