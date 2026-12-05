using System.ComponentModel.DataAnnotations;
using Tyted.API.Models;

namespace Tyted.API.Models.DTOs
{
    public class CrearVentaFiscalDto
    {
        public int EmpresaId { get; set; }
        public int ClienteId { get; set; }
        public DateTime FechaVenta { get; set; }
        public string TipoMoneda { get; set; } = "USD";
        public decimal TasaDeCambio { get; set; }
        [StringLength(20)]
        public string? NumeroFactura { get; set; }

        [StringLength(20)]
        public string? NumeroControl { get; set; }
        public string TipoTransaccion { get; set; } = "01";
        public bool EsCredito { get; set; }
        public DateTime? FechaVencimiento { get; set; }
        public int? PedidoId { get; set; }
        public string? MetodoPago { get; set; }
        public string? Paciente { get; set; }
        public int? PacienteId { get; set; }
        public string? CedulaHistoria { get; set; }
        public int? MedicoTratanteId { get; set; }
        public string? NumeroCartaAval { get; set; }
        public int? CuentaCajaId { get; set; }
        public bool ContieneTerceros { get; set; }
        public string FormatoEmision { get; set; } = "FORMA_LIBRE";
        public ICollection<VentaDetalle> Detalles { get; set; } = new List<VentaDetalle>();
        public string? Usuario { get; set; }

        public bool EsFormaLibreAnulada { get; set; }

        [StringLength(500)]
        public string? ObservacionAnulacion { get; set; }
    }
}
