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
    }
}