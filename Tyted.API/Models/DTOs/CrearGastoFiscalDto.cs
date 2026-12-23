namespace Tyted.API.Models.DTOs;

public class CrearGastoFiscalDto
{
    public int EmpresaId { get; set; }
    public int? PeriodoFiscalId { get; set; }
    public DateTime Fecha { get; set; }
    public string Concepto { get; set; } = string.Empty;
    public string? Categoria { get; set; }
    public int? ConceptoOperacionalId { get; set; }
    public int? CodigoProv { get; set; }
    public string? NumeroFactura { get; set; }
    public string? NumeroControl { get; set; }
    public string? TipoTransaccion { get; set; }
    public decimal Monto { get; set; }
    public decimal MontoMonedaExt { get; set; }
    public decimal IvaMonedaExt { get; set; }
    public decimal TasaDeCambio { get; set; } = 1m;
    public decimal Exento { get; set; }
    public decimal Base8 { get; set; }
    public decimal Iva8 { get; set; }
    public decimal Base16 { get; set; }
    public decimal Iva16 { get; set; }
    public decimal Base31 { get; set; }
    public decimal Iva31 { get; set; }
    public decimal Iva { get; set; }
    public decimal Total { get; set; }
    public decimal Alicuota { get; set; }
    public bool ConfirmarDuplicadoMaquinaDistinta { get; set; }
    public decimal PorcentajeRetencionIva { get; set; }
    public bool EsCredito { get; set; } = false;
    public DateTime? FechaVencimiento { get; set; }
    public int? CuentaCajaBancoId { get; set; }
    public int? CuentaBancariaId { get; set; }
    public string? ReferenciaPago { get; set; }
    public int? ConceptoIslrId { get; set; }
    public decimal? BaseIslrBs { get; set; }
    public List<CrearGastoFiscalDetalleDto>? Detalles { get; set; }
}

public class CrearGastoFiscalDetalleDto
{
    public int? ConceptoOperacionalId { get; set; }
    public string? Descripcion { get; set; }
    public decimal MontoBase { get; set; }
    public decimal TasaIVA { get; set; }
    public decimal MontoIva { get; set; }
    public decimal TotalLinea { get; set; }
}
