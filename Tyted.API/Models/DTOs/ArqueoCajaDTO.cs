namespace Tyted.API.Models
{
    public class ArqueoCajaDTO
    {
        public int EmpresaId { get; set; }
        public string Usuario { get; set; } = string.Empty;
        
        // Lo que el cajero cuenta físicamente
        public decimal EfectivoUSDDeclarado { get; set; }
        public decimal EfectivoVESDeclarado { get; set; }
        public decimal PagoMovilDeclarado { get; set; }
        public decimal BDVDeclarado { get; set; }
        public decimal BancamigaDeclarado { get; set; }
        public decimal MetalDeclarado { get; set; }
        public decimal PuntoVentaDeclarado { get; set; }
        public decimal ZelleDeclarado { get; set; }
        public decimal TransferenciaDeclarado { get; set; }

        // Cuenta de caja/banco (1.1.1.*) seleccionada para el cierre (opcional).
        public int? CuentaContableId { get; set; }
        
        // Observaciones (por si hay algún billete roto, etc.)
        public string? Observaciones { get; set; }
        
    }
    public class ResultadoArqueoDTO
    {
        public decimal DiferenciaUSD { get; set; }
        public decimal DiferenciaVES { get; set; }
        public decimal DiferenciaPagoMovil { get; set; }
        public decimal DiferenciaBDV { get; set; }
        public decimal DiferenciaBancamiga { get; set; }
        public decimal DiferenciaMetal { get; set; }
        public decimal DiferenciaPuntoVenta { get; set; }
        public decimal DiferenciaZelle { get; set; }
        public decimal DiferenciaTransferencia { get; set; }
        public string Estado { get; set; } = string.Empty; // "Cuadrado", "Faltante", "Sobrante"
        public string Mensaje { get; set; } = string.Empty;
        public decimal EsperadoUSD { get; set; } // Lo que el sistema dice que hay en Efectivo
        public decimal EsperadoVES { get; set; } // Lo que el sistema dice que hay en Pago Móvil
    }

}