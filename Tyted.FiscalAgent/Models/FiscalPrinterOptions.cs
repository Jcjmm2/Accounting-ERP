namespace Tyted.FiscalAgent.Models;

public class FiscalPrinterOptions
{
    public const string SectionName = "FiscalPrinter";

    public string PuertoCom { get; set; } = "COM3";
    public int BaudRate { get; set; } = 9600;
    public string RifEsperado { get; set; } = "J095186938";
    public string SerialEsperado { get; set; } = "Z7C7016811";
    public string Flag21 { get; set; } = "00";
    public bool PrecioIncluyeIva { get; set; } = false;
    public int AnchoMaximoLinea { get; set; } = 36;
    public bool DryRun { get; set; } = false;
    public string ApiKeyLocal { get; set; } = string.Empty;
    public string[] OrigenesPermitidos { get; set; } = ["https://tyted.net", "http://localhost:5173"];
    public int ComandoTimeoutMs { get; set; } = 4000;
    public int EsperaLargaTimeoutMs { get; set; } = 20000;
    public int EsperaLargaPollMs { get; set; } = 300;
    public Dictionary<string, string> MapaMediosPago { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["EFECTIVO_BS"] = "01",
        ["EFECTIVO_VES"] = "01",
        ["CHEQUE"] = "02",
        ["TARJETA_DEBITO"] = "03",
        ["PUNTO_VENTA"] = "03",
        ["PUNTO_BDV"] = "03",
        ["PUNTO_BANCAMIGA"] = "03",
        ["TARJETA_CREDITO"] = "04",
        ["BIOPAGO"] = "05",
        ["CREDITO"] = "06",
        ["TRANSFERENCIA"] = "09",
        ["TRANSFERENCIA_VES"] = "09",
        ["TRANSFERENCIA_BS"] = "09",
        ["PAGO_MOVIL"] = "09",
        ["PAGO_MOVIL_VES"] = "09",
        ["PAGO_MOVIL_BS"] = "09",
        ["DESCUENTO"] = "10",
        ["CASHEA"] = "11",
        ["EFECTIVO_USD"] = "20",
        ["ZELLE"] = "21",
        ["DIVISA_3"] = "22",
        ["DIVISA_4"] = "23",
        ["DIVISA_5"] = "24"
    };
}
