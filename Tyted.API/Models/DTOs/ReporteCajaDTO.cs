namespace Tyted.API.Models
{
    public class ReporteCajaDTO
    {
        public DateTime Fecha { get; set; }
        public decimal TotalVendidoUSD { get; set; }
        public decimal TotalVendidoVES { get; set; }
        public decimal TotalIVAUSD { get; set; }
        public int CantidadVentas { get; set; }
        
        // --- AGREGAR ESTO PARA EL ARQUEO ---
        public decimal MontoEfectivoUSD { get; set; }
        public decimal MontoEfectivoVES { get; set; }
        public decimal MontoPagoMovil { get; set; }
        public decimal MontoBDV { get; set; }
        public decimal MontoBancamiga { get; set; }
        public decimal MontoMetal { get; set; }
        // Métodos de pago de Facturación Clínica (PUNTO_VENTA / ZELLE). El POS usa
        // PUNTO_BDV / PUNTO_BANCAMIGA, por lo que se exponen por separado para no
        // perder la trazabilidad del origen en el arqueo.
        public decimal MontoPuntoVenta { get; set; }
        public decimal MontoZelle { get; set; }
        public decimal MontoZelleVES { get; set; }
        public decimal TotalCreditoUSD { get; set; }
        public decimal TotalCreditoVES { get; set; }
        public int CantidadCredito { get; set; }
        // -----------------------------------

        // Separación Art. 10 LIVA: ingresos propios de la clínica vs. honorarios
        // médicos cobrados por cuenta de terceros (no son ingreso de la clínica).
        public decimal IngresosPropiosUSD { get; set; }
        public decimal HonorariosTercerosUSD { get; set; }
        public decimal IngresosPropiosVES { get; set; }
        public decimal HonorariosTercerosVES { get; set; }

        public List<VentasPorMetodoPago> DesgloseMetodos { get; set; } = new();
        public List<TopProductoDTO> TopProductos { get; set; } = new();
    }

    public class VentasPorMetodoPago
    {
        public string Metodo { get; set; } = "";
        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }
    }

    public class TopProductoDTO
    {
        public string Descripcion { get; set; } = "";
        public decimal CantidadVendida { get; set; }
        public decimal TotalRecaudadoUSD { get; set; }
    }
}       