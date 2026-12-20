#nullable enable
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Tyted.API.Services.ImprentaDigital;

public sealed class TfhkaDocumentoEnvelope
{
    [JsonPropertyName("documentoElectronico")]
    public TfhkaDocumentoElectronico DocumentoElectronico { get; set; } = new();
}

public sealed class TfhkaDocumentoElectronico
{
    [JsonPropertyName("encabezado")]
    public TfhkaEncabezado Encabezado { get; set; } = new();

    [JsonPropertyName("detallesItems")]
    public List<TfhkaDetalleItem> DetallesItems { get; set; } = new();

    [JsonPropertyName("infoAdicional")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<TfhkaCampoAdicional>? InfoAdicional { get; set; }
}

public sealed class TfhkaEncabezado
{
    [JsonPropertyName("identificacionDocumento")]
    public TfhkaIdentificacionDocumento IdentificacionDocumento { get; set; } = new();

    [JsonPropertyName("comprador")]
    public TfhkaComprador Comprador { get; set; } = new();

    [JsonPropertyName("tercero")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TfhkaTercero? Tercero { get; set; }

    [JsonPropertyName("totales")]
    public TfhkaTotales Totales { get; set; } = new();

    [JsonPropertyName("totalesOtraMoneda")]
    public TfhkaTotalesOtraMoneda TotalesOtraMoneda { get; set; } = new();
}

public sealed class TfhkaIdentificacionDocumento
{
    [JsonPropertyName("tipoDocumento")]
    public string TipoDocumento { get; set; } = "01";

    [JsonPropertyName("numeroDocumento")]
    public string NumeroDocumento { get; set; } = string.Empty;

    [JsonPropertyName("tipoTransaccion")]
    public string TipoTransaccion { get; set; } = "01";

    [JsonPropertyName("fechaEmision")]
    public string FechaEmision { get; set; } = string.Empty;

    [JsonPropertyName("horaEmision")]
    public string HoraEmision { get; set; } = string.Empty;

    [JsonPropertyName("fechaVencimiento")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FechaVencimiento { get; set; }

    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("sucursal")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sucursal { get; set; }

    [JsonPropertyName("moneda")]
    public string Moneda { get; set; } = "VES";

    [JsonPropertyName("tipoDeVenta")]
    public string TipoDeVenta { get; set; } = "Interna";

    [JsonPropertyName("transaccionId")]
    public string TransaccionId { get; set; } = string.Empty;

    [JsonPropertyName("serieFacturaAfectada")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SerieFacturaAfectada { get; set; }

    [JsonPropertyName("numeroFacturaAfectada")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NumeroFacturaAfectada { get; set; }

    [JsonPropertyName("fechaFacturaAfectada")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FechaFacturaAfectada { get; set; }

    [JsonPropertyName("montoFacturaAfectada")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MontoFacturaAfectada { get; set; }

    [JsonPropertyName("comentarioFacturaAfectada")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ComentarioFacturaAfectada { get; set; }
}

public sealed class TfhkaComprador
{
    [JsonPropertyName("tipoIdentificacion")]
    public string TipoIdentificacion { get; set; } = "V";

    [JsonPropertyName("numeroIdentificacion")]
    public string NumeroIdentificacion { get; set; } = string.Empty;

    [JsonPropertyName("razonSocial")]
    public string RazonSocial { get; set; } = string.Empty;

    [JsonPropertyName("direccion")]
    public string Direccion { get; set; } = string.Empty;

    [JsonPropertyName("pais")]
    public string Pais { get; set; } = "VE";

    [JsonPropertyName("telefono")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Telefono { get; set; }

    [JsonPropertyName("correo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Correo { get; set; }

    [JsonPropertyName("notificar")]
    public string Notificar { get; set; } = "No";
}

public sealed class TfhkaTercero
{
    [JsonPropertyName("tipoIdentificacion")]
    public string TipoIdentificacion { get; set; } = "V";

    [JsonPropertyName("numeroIdentificacion")]
    public string NumeroIdentificacion { get; set; } = string.Empty;

    [JsonPropertyName("razonSocial")]
    public string RazonSocial { get; set; } = string.Empty;

    [JsonPropertyName("direccion")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Direccion { get; set; }

    [JsonPropertyName("pais")]
    public string Pais { get; set; } = "VE";

    [JsonPropertyName("correo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Correo { get; set; }

    [JsonPropertyName("telefono")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Telefono { get; set; }
}

public sealed class TfhkaTotales
{
    [JsonPropertyName("nroItems")]
    public string NroItems { get; set; } = "0";

    [JsonPropertyName("montoGravadoTotal")]
    public string MontoGravadoTotal { get; set; } = "0.00";

    [JsonPropertyName("montoExentoTotal")]
    public string MontoExentoTotal { get; set; } = "0.00";

    [JsonPropertyName("subtotal")]
    public string Subtotal { get; set; } = "0.00";

    [JsonPropertyName("totalIVA")]
    public string TotalIVA { get; set; } = "0.00";

    [JsonPropertyName("montoTotalConIVA")]
    public string MontoTotalConIVA { get; set; } = "0.00";

    [JsonPropertyName("totalAPagar")]
    public string TotalAPagar { get; set; } = "0.00";

    [JsonPropertyName("montoEnLetras")]
    public string MontoEnLetras { get; set; } = string.Empty;

    [JsonPropertyName("impuestosSubtotal")]
    public List<TfhkaImpuestoSubtotal> ImpuestosSubtotal { get; set; } = new();

    [JsonPropertyName("formasPago")]
    public List<TfhkaFormaPago> FormasPago { get; set; } = new();
}

public sealed class TfhkaTotalesOtraMoneda
{
    [JsonPropertyName("moneda")]
    public string Moneda { get; set; } = "USD";

    [JsonPropertyName("tipoCambio")]
    public string TipoCambio { get; set; } = "0.0000";

    [JsonPropertyName("montoGravadoTotal")]
    public string MontoGravadoTotal { get; set; } = "0.00";

    [JsonPropertyName("montoExentoTotal")]
    public string MontoExentoTotal { get; set; } = "0.00";

    [JsonPropertyName("subtotal")]
    public string Subtotal { get; set; } = "0.00";

    [JsonPropertyName("totalIVA")]
    public string TotalIVA { get; set; } = "0.00";

    [JsonPropertyName("montoTotalConIVA")]
    public string MontoTotalConIVA { get; set; } = "0.00";

    [JsonPropertyName("totalAPagar")]
    public string TotalAPagar { get; set; } = "0.00";

    [JsonPropertyName("impuestosSubtotal")]
    public List<TfhkaImpuestoSubtotal> ImpuestosSubtotal { get; set; } = new();
}

public sealed class TfhkaImpuestoSubtotal
{
    [JsonPropertyName("codigoTotalImp")]
    public string CodigoTotalImp { get; set; } = "E";

    [JsonPropertyName("alicuotaImp")]
    public string AlicuotaImp { get; set; } = "0.00";

    [JsonPropertyName("baseImponibleImp")]
    public string BaseImponibleImp { get; set; } = "0.00";

    [JsonPropertyName("valorTotalImp")]
    public string ValorTotalImp { get; set; } = "0.00";
}

public sealed class TfhkaFormaPago
{
    [JsonPropertyName("forma")]
    public string Forma { get; set; } = "99";

    [JsonPropertyName("fecha")]
    public string Fecha { get; set; } = string.Empty;

    [JsonPropertyName("moneda")]
    public string Moneda { get; set; } = "VES";

    [JsonPropertyName("tipoCambio")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TipoCambio { get; set; }

    [JsonPropertyName("monto")]
    public string Monto { get; set; } = "0.00";

    [JsonPropertyName("totalIGTF")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TotalIGTF { get; set; }

    [JsonPropertyName("totalIGTF_VES")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TotalIGTF_VES { get; set; }
}

public sealed class TfhkaDetalleItem
{
    [JsonPropertyName("numeroLinea")]
    public string NumeroLinea { get; set; } = "1";

    [JsonPropertyName("codigoPLU")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CodigoPLU { get; set; }

    [JsonPropertyName("indicadorBienoServicio")]
    public string IndicadorBienoServicio { get; set; } = "1";

    [JsonPropertyName("descripcion")]
    public string Descripcion { get; set; } = string.Empty;

    [JsonPropertyName("cantidad")]
    public string Cantidad { get; set; } = "1.00";

    [JsonPropertyName("unidadMedida")]
    public string UnidadMedida { get; set; } = "NIU";

    [JsonPropertyName("precioUnitario")]
    public string PrecioUnitario { get; set; } = "0.00";

    [JsonPropertyName("precioItem")]
    public string PrecioItem { get; set; } = "0.00";

    [JsonPropertyName("codigoImpuesto")]
    public string CodigoImpuesto { get; set; } = "E";

    [JsonPropertyName("tasaIVA")]
    public string TasaIVA { get; set; } = "0.00";

    [JsonPropertyName("valorIVA")]
    public string ValorIVA { get; set; } = "0.00";

    [JsonPropertyName("valorTotalItem")]
    public string ValorTotalItem { get; set; } = "0.00";

    [JsonPropertyName("infoAdicionalItem")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? InfoAdicionalItem { get; set; }
}

public sealed class TfhkaCampoAdicional
{
    [JsonPropertyName("campo")]
    public string Campo { get; set; } = string.Empty;

    [JsonPropertyName("valor")]
    public string Valor { get; set; } = string.Empty;
}

/// <summary>
/// Constantes de tipos de documento TFHKA v2.3 (IT-21-01-01), incluyendo
/// la base extensible para 04 (Guía / Nota de Entrega) y 05..07 (Retenciones / ARCV).
/// </summary>
public static class TfhkaTiposDocumento
{
    public const string Factura = "01";
    public const string NotaCredito = "02";
    public const string NotaDebito = "03";
    public const string NotaEntregaGuia = "04";
    public const string ComprobanteRetencionIva = "05";
    public const string ComprobanteRetencionIslr = "06";
    public const string ComprobanteArcv = "07";
}

// --- Contratos TFHKA /api/AplicarRetencion (v2.3 págs. 12-13) ---
public sealed class TfhkaAplicarRetencionRequest
{
    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("numeroDocumento")]
    public string NumeroDocumento { get; set; } = string.Empty;

    [JsonPropertyName("numeroControl")]
    public string NumeroControl { get; set; } = string.Empty;

    [JsonPropertyName("totalRetencion")]
    public TfhkaTotalRetencionDto TotalRetencion { get; set; } = new();
}

public sealed class TfhkaTotalRetencionDto
{
    [JsonPropertyName("totalBaseImponible")]
    public string TotalBaseImponible { get; set; } = "0.00";

    [JsonPropertyName("numeroCompRetencion")]
    public string NumeroCompRetencion { get; set; } = string.Empty;

    [JsonPropertyName("fechaEmisionCR")]
    public string FechaEmisionCR { get; set; } = string.Empty;

    [JsonPropertyName("totalIVA")]
    public string TotalIVA { get; set; } = "0.00";

    [JsonPropertyName("totalRetenido")]
    public string TotalRetenido { get; set; } = "0.00";
}

public sealed class TfhkaDocumentoRetencionClaveRequest
{
    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("tipoDocumento")]
    public string TipoDocumento { get; set; } = TfhkaTiposDocumento.Factura;

    [JsonPropertyName("numeroDocumento")]
    public string NumeroDocumento { get; set; } = string.Empty;

    [JsonPropertyName("numeroControl")]
    public string NumeroControl { get; set; } = string.Empty;
}

// --- Contrato TFHKA /api/Anular (v2.3 págs. 11-12) ---
public sealed class TfhkaAnularDocumentoRequest
{
    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("tipoDocumento")]
    public string TipoDocumento { get; set; } = TfhkaTiposDocumento.Factura;

    [JsonPropertyName("numeroDocumento")]
    public string NumeroDocumento { get; set; } = string.Empty;

    [JsonPropertyName("motivoAnulacion")]
    public string MotivoAnulacion { get; set; } = string.Empty;

    [JsonPropertyName("fechaAnulacion")]
    public string FechaAnulacion { get; set; } = string.Empty;

    [JsonPropertyName("horaAnulacion")]
    public string HoraAnulacion { get; set; } = string.Empty;
}

// --- Base extensible para documentos futuros 04 (Guía) y 05/06/07 (Retenciones / ARCV) ---
public sealed class TfhkaDocumentoGuiaDespachoDto
{
    [JsonPropertyName("tipoDocumento")]
    public string TipoDocumento { get; set; } = TfhkaTiposDocumento.NotaEntregaGuia;

    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("numeroDocumento")]
    public string NumeroDocumento { get; set; } = string.Empty;

    [JsonPropertyName("fechaEmision")]
    public string FechaEmision { get; set; } = string.Empty;

    [JsonPropertyName("comprador")]
    public TfhkaComprador Comprador { get; set; } = new();

    [JsonPropertyName("detallesItems")]
    public List<TfhkaDetalleItem> DetallesItems { get; set; } = new();
}

public sealed class TfhkaDocumentoRetencionEmitidaDto
{
    [JsonPropertyName("tipoDocumento")]
    public string TipoDocumento { get; set; } = TfhkaTiposDocumento.ComprobanteRetencionIva;

    [JsonPropertyName("serie")]
    public string Serie { get; set; } = string.Empty;

    [JsonPropertyName("numeroDocumento")]
    public string NumeroDocumento { get; set; } = string.Empty;

    [JsonPropertyName("fechaEmision")]
    public string FechaEmision { get; set; } = string.Empty;

    [JsonPropertyName("sujetoRetenido")]
    public TfhkaTercero SujetoRetenido { get; set; } = new();

    [JsonPropertyName("baseImponible")]
    public string BaseImponible { get; set; } = "0.00";

    [JsonPropertyName("impuestoRetenido")]
    public string ImpuestoRetenido { get; set; } = "0.00";

    [JsonPropertyName("porcentajeRetencion")]
    public string PorcentajeRetencion { get; set; } = "0.00";

    [JsonPropertyName("documentosAfectados")]
    public List<string> DocumentosAfectados { get; set; } = new();
}
