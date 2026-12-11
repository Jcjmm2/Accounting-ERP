namespace Tyted.API.DTOs
{
    public class RegistrarAbonoDto
    {
        public int IdCuenta { get; set; } // El ID de la deuda (CXC o CXP)
        public decimal MontoAbonadoMonedaBase { get; set; } // El monto en $
        public string MetodoPago { get; set; } // Efectivo, Transferencia, etc.
        public string Notas { get; set; }
        // Cuenta de Caja/Banco (1.1.1.*) que recibe el abono; null => CAJA_PRINCIPAL.
        public int? CuentaContableId { get; set; }
        public int? CuentaBancariaId { get; set; }
        public string? Referencia { get; set; }
        public decimal? TasaDeCambio { get; set; }

        // --- Retención de IVA recibida del cliente/aseguradora (ERP_CLINICA) ---
        public bool TieneRetencionIva { get; set; } = false;
        public string? NumeroComprobanteRetencion { get; set; }
        public DateTime? FechaComprobanteRetencion { get; set; }
        public DateTime? FechaRecepcionRetencion { get; set; }
        public int? PorcentajeRetencionIva { get; set; }
        public decimal? MontoRetencionIvaBs { get; set; }
        public decimal? MontoRetencionIvaUSD { get; set; }
    }
}