#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Tyted.API.Models;

namespace Tyted.API.Services.ImprentaDigital;

public sealed class ResultadoPruebaConexionImprenta
{
    public bool Exitosa { get; init; }
    public string Proveedor { get; init; } = "TFHKA";
    public string Ambiente { get; init; } = "DEMO";
    public string? Mensaje { get; init; }
    public DateTime? TokenExpiraUtc { get; init; }
    public string? CodigoHttp { get; init; }
}

public sealed class ResultadoEmisionDigital
{
    public string EstadoTimbrado { get; init; } = "ERROR_RED"; // TIMBRADO | RECHAZADO | ERROR_RED
    public string? CodigoRespuestaApi { get; init; }
    public string? Mensaje { get; init; }
    public List<string> Validaciones { get; init; } = new();
    public string? NumeroControl { get; init; }
    public string? RangoAsignado { get; init; }
    public string? FechaAsignacionControl { get; init; }
    public string? HoraAsignacionControl { get; init; }
    public string? UrlPdfOficial { get; init; }
    public string? RequestJson { get; init; }
    public string? ResponseJson { get; init; }
    public bool EsDuplicado201 { get; init; }
    public bool EsErrorRedO5xx { get; init; }
}

public sealed class ResultadoDescargaPdfDigital
{
    public bool Exitoso { get; init; }
    public byte[]? PdfBytes { get; init; }
    public string? FileName { get; init; }
    public string? CodigoRespuestaApi { get; init; }
    public string? Mensaje { get; init; }
}

public sealed class ResultadoCorreoDigital
{
    public bool Exitoso { get; init; }
    public string? EstadoCorreo { get; init; }
    public string? CodigoRespuestaApi { get; init; }
    public string? Mensaje { get; init; }
    public string? ResponseJson { get; init; }
}

public sealed class ResultadoRetencionDigital
{
    public bool Exitoso { get; init; }
    public bool TieneRetencion { get; init; }
    public string? CodigoRespuestaApi { get; init; }
    public string? Mensaje { get; init; }
    public string? RequestJson { get; init; }
    public string? ResponseJson { get; init; }
    public bool EsErrorRedO5xx { get; init; }
}

public sealed class ResultadoAnulacionDigital
{
    public bool Exitoso { get; init; }
    public bool RechazadoFiscal { get; init; }
    public string? CodigoRespuestaApi { get; init; }
    public string? Mensaje { get; init; }
    public string? RequestJson { get; init; }
    public string? ResponseJson { get; init; }
    public bool EsErrorRedO5xx { get; init; }
}

/// <summary>
/// Abstracción desacoplada para proveedores de Imprenta Digital (SENIAT).
/// </summary>
public interface IImprentaDigitalProvider
{
    string CodigoProveedor { get; }

    Task<ResultadoPruebaConexionImprenta> ProbarConexionAsync(
        ConfiguracionImprentaDigital config,
        CancellationToken cancellationToken = default);

    Task<ResultadoEmisionDigital> EmitirDocumentoAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoEnvelope envelope,
        CancellationToken cancellationToken = default);

    Task<ResultadoEmisionDigital> ConsultarEstadoDocumentoAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        string? transaccionId,
        CancellationToken cancellationToken = default);

    Task<ResultadoDescargaPdfDigital> DescargarPdfAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        CancellationToken cancellationToken = default);

    Task<ResultadoCorreoDigital> EnviarCorreoAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        IReadOnlyCollection<string> correos,
        CancellationToken cancellationToken = default);

    Task<ResultadoCorreoDigital> RastrearCorreoAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        CancellationToken cancellationToken = default);

    Task<ResultadoRetencionDigital> AplicarRetencionAsync(
        ConfiguracionImprentaDigital config,
        TfhkaAplicarRetencionRequest request,
        CancellationToken cancellationToken = default);

    Task<ResultadoRetencionDigital> ConsultarRetencionAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoRetencionClaveRequest request,
        CancellationToken cancellationToken = default);

    Task<ResultadoRetencionDigital> EliminarRetencionAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoRetencionClaveRequest request,
        CancellationToken cancellationToken = default);

    Task<ResultadoAnulacionDigital> AnularDocumentoAsync(
        ConfiguracionImprentaDigital config,
        TfhkaAnularDocumentoRequest request,
        CancellationToken cancellationToken = default);

    // Base extensible para tipos de documento 04 (Guía/NE) y 05..07 (Retenciones IVA/ISLR/ARCV)
    Task<ResultadoEmisionDigital> EmitirGuiaDespachoAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoGuiaDespachoDto documento,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new ResultadoEmisionDigital
        {
            EstadoTimbrado = "RECHAZADO",
            CodigoRespuestaApi = "501",
            Mensaje = $"Emisión digital de documento tipo {TfhkaTiposDocumento.NotaEntregaGuia} aún no habilitada para {CodigoProveedor}."
        });

    Task<ResultadoEmisionDigital> EmitirComprobanteRetencionAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoRetencionEmitidaDto documento,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new ResultadoEmisionDigital
        {
            EstadoTimbrado = "RECHAZADO",
            CodigoRespuestaApi = "501",
            Mensaje = $"Emisión digital de documento tipo {documento.TipoDocumento} aún no habilitada para {CodigoProveedor}."
        });
}
