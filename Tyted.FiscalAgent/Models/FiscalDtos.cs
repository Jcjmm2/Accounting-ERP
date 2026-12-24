namespace Tyted.FiscalAgent.Models;

public class EnqEstado
{
    public bool ModoFiscal { get; set; }
    public bool EnEspera { get; set; }
    public bool DocumentoAbierto { get; set; }
    public bool DocumentoNoFiscalAbierto { get; set; }
    public bool ImpresoraOcupada { get; set; }
    public bool HayError { get; set; }
    public bool SinPapel { get; set; }
    public bool TapaAbierta { get; set; }
    public byte StatusByte { get; set; }
    public byte ErrorByte { get; set; }
    public string StatusHex => $"0x{StatusByte:X2}";
    public string ErrorHex => $"0x{ErrorByte:X2}";
    public string DescripcionEstado { get; set; } = string.Empty;
    public string DescripcionError { get; set; } = string.Empty;
}

public class EstadoS1
{
    public string Cajero { get; set; } = string.Empty;
    public decimal VentasDiariasTotalesBs { get; set; }
    public string UltimaFactura { get; set; } = string.Empty;
    public int FacturasHoy { get; set; }
    public string UltimaND { get; set; } = string.Empty;
    public int NotasDebitoHoy { get; set; }
    public string UltimaNC { get; set; } = string.Empty;
    public int NotasCreditoHoy { get; set; }
    public string UltimoNoFiscal { get; set; } = string.Empty;
    public int NoFiscalesHoy { get; set; }
    public int ContadorReportesAuditoria { get; set; }
    public int UltimoZ { get; set; }
    public string Rif { get; set; } = string.Empty;
    public string RifNormalizado { get; set; } = string.Empty;
    public string Serial { get; set; } = string.Empty;
    public string HoraEquipo { get; set; } = string.Empty;
    public string FechaEquipo { get; set; } = string.Empty;
}

public class EstadoS2
{
    public decimal SubtotalBaseBs { get; set; }
    public decimal IvaBs { get; set; }
    public decimal TotalConIgtfProyectadoBs { get; set; }
    public string EstadoCondicion { get; set; } = string.Empty;
    public decimal TotalConIvaBs { get; set; }
    public int CantidadPagos { get; set; }
    public int CantidadItems { get; set; }
}

public class TasaFiscalInfo
{
    public string Raw { get; set; } = string.Empty;
    public char TipoIva { get; set; }
    public decimal Porcentaje { get; set; }
    public bool PrecioIncluyeIva => TipoIva == '1';
}

public class EstadoS3
{
    public TasaFiscalInfo Tasa1 { get; set; } = new();
    public TasaFiscalInfo Tasa2 { get; set; } = new();
    public TasaFiscalInfo Tasa3 { get; set; } = new();
    public string FlagsRaw { get; set; } = string.Empty;
    public string Flag21 { get; set; } = "00";
    public string Flag50 { get; set; } = "00";
    public IReadOnlyList<TasaFiscalInfo> Tasas => [Tasa1, Tasa2, Tasa3];
}

public class RenglonFiscalDto
{
    public string Descripcion { get; set; } = string.Empty;
    public decimal Cantidad { get; set; } = 1m;
    public decimal PrecioUnitarioBs { get; set; }
    public decimal AlicuotaIva { get; set; } = 16m;
    public bool? PrecioIncluyeIva { get; set; }
}

public class PagoFiscalDto
{
    public string MedioPago { get; set; } = "EFECTIVO_BS";
    public decimal? MontoBs { get; set; }
    public string? Referencia { get; set; }
}

public class FacturaFiscalRequest
{
    public string? RifEmpresaEsperado { get; set; }
    public string ClienteRif { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public List<string>? LineasInformativas { get; set; }
    public List<RenglonFiscalDto> Items { get; set; } = [];
    public List<PagoFiscalDto> Pagos { get; set; } = [];
}

public class NotaAjusteFiscalRequest
{
    public string? RifEmpresaEsperado { get; set; }
    public string FacturaAfectada { get; set; } = string.Empty;
    public string FechaFacturaAfectada { get; set; } = string.Empty; // dd-MM-yy o YYYY-MM-DD
    public string? SerialFacturaAfectada { get; set; }
    public string ClienteRif { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public List<string>? LineasInformativas { get; set; }
    public List<RenglonFiscalDto> Items { get; set; } = [];
    public List<PagoFiscalDto>? Pagos { get; set; }
}

public class ReporteZRequest
{
    public bool ConfirmarCierreZ { get; set; }
}

public class DocumentoNoFiscalRequest
{
    public List<string> Lineas { get; set; } = [];
}

public class AutodetectarComRequest
{
    public bool AplicarSiEncuentra { get; set; } = true;
}

public class ActualizarConfiguracionFiscalRequest
{
    public string? PuertoCom { get; set; }
    public string? RifEsperado { get; set; }
    public string? SerialEsperado { get; set; }
    public bool? DryRun { get; set; }
}
