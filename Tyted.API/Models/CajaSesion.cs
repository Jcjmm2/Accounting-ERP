using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    public class CajaSesion
    {
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; }

        public DateTime FechaApertura { get; set; }
        public DateTime? FechaCierre { get; set; }
        public decimal MontoAperturaUSD { get; set; }
        // Fondo de cambio en Bolívares al abrir el turno (caja física en Bs).
        public decimal MontoAperturaVES { get; set; }
        public decimal? MontoCierreEfectivoUSD { get; set; }
        public decimal? MontoCierrePagoMovilUSD { get; set; }
        public string? ObservacionesCierre { get; set; }
        public string Usuario { get; set; }

    // Fase: seleccion de cuenta caja/banco (1.1.1.*) para el cierre POS y
    // comprobante contable del resumen de cierre (idempotencia).
    public int? CuentaContableId { get; set; }
    public int? AsientoCierreId { get; set; }
        public bool IsAbierta { get; set; } // El "candado" del sistema
    }
}