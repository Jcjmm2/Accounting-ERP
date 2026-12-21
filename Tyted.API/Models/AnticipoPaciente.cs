using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Tyted.API.Models
{
    /// <summary>
    /// Depósito previo o abono recibido de un paciente antes de facturar (ej. depósito
    /// quirúrgico, reserva de habitación o abono parcial). Congela su equivalente en Bs.
    /// a la tasa BCV del día del cobro para aplicarlo luego a una o más facturas.
    /// </summary>
    public class AnticipoPaciente
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        public DateTime Fecha { get; set; } = DateTime.Now;

        [Required]
        public int PacienteId { get; set; }

        [ForeignKey(nameof(PacienteId))]
        public Cliente? Paciente { get; set; }

        public int? CajaSesionId { get; set; }

        [ForeignKey(nameof(CajaSesionId))]
        public CajaSesion? CajaSesion { get; set; }

        [StringLength(100)]
        public string? Usuario { get; set; }

        /// <summary>Ej: ADMISION, QUIROFANO, EMERGENCIA, CONSULTA</summary>
        [StringLength(60)]
        public string? Departamento { get; set; }

        /// <summary>EFECTIVO_USD | EFECTIVO_VES | TRANSFERENCIA | PAGO_MOVIL | ZELLE | PUNTO_VENTA</summary>
        [Required, StringLength(40)]
        public string MetodoPago { get; set; } = "EFECTIVO_USD";

        public int? CuentaBancariaId { get; set; }

        [ForeignKey(nameof(CuentaBancariaId))]
        public CuentaBancaria? CuentaBancaria { get; set; }

        [StringLength(100)]
        public string? Referencia { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoVES { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal TasaDeCambio { get; set; } = 1m;

        [Column(TypeName = "decimal(18, 4)")]
        public decimal SaldoDisponibleUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal SaldoDisponibleVES { get; set; }

        /// <summary>DISPONIBLE | APLICADO_PARCIAL | APLICADO_TOTAL | DEVUELTO | ANULADO</summary>
        [Required, StringLength(30)]
        public string Estado { get; set; } = "DISPONIBLE";

        [StringLength(300)]
        public string? Observacion { get; set; }

        public int? AsientoContableId { get; set; }

        public int? LoteCasheaOrigenId { get; set; }

        [ForeignKey(nameof(LoteCasheaOrigenId))]
        public LoteLiquidacionCashea? LoteCasheaOrigen { get; set; }
    }

    /// <summary>
    /// Tabla puente de auditoría que registra qué anticipos previos liquidaron cada factura
    /// sin generar una nueva entrada de dinero en caja ni banco.
    /// </summary>
    public class VentaAnticipoAplicado
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int EmpresaId { get; set; } = 1;

        [Required]
        public int VentaId { get; set; }

        [ForeignKey(nameof(VentaId))]
        public Venta? Venta { get; set; }

        [Required]
        public int AnticipoPacienteId { get; set; }

        [ForeignKey(nameof(AnticipoPacienteId))]
        public AnticipoPaciente? AnticipoPaciente { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoAplicadoUSD { get; set; }

        [Column(TypeName = "decimal(18, 4)")]
        public decimal MontoAplicadoVES { get; set; }

        public DateTime FechaAplicacion { get; set; } = DateTime.Now;
    }

    public class AplicacionAnticipoVentaDto
    {
        public int AnticipoPacienteId { get; set; }
        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }
    }
}
