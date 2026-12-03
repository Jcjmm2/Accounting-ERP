namespace Tyted.API.Models
{
    /// <summary>
    /// Cuerpo de apertura de turno: fondo inicial en USD, fondo en Bolívares y
    /// cuenta contable de caja/banco (1.1.1.*) opcional para el arqueo/cierre.
    /// </summary>
    public class AbrirCajaDto
    {
        public int EmpresaId { get; set; }
        public decimal MontoInicialUSD { get; set; }
        public decimal MontoInicialVES { get; set; }
        public int? CuentaContableId { get; set; }
    }
}