#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Tyted.API.Data;
using Tyted.API.Models;

namespace Tyted.API.Services.ImprentaDigital;

/// <summary>
/// Implementación oficial del conector The Factory HKA Venezuela (API v2.3, IT-21-01-01)
/// con cifrado de credenciales en BD (IDataProtectionProvider persistido en PostgreSQL),
/// caché de token JWT (12 horas), renovación automática ante 401 y soporte completo de
/// emisión, estado, descarga PDF oficial y correo.
/// </summary>
public class TfhkaImprentaProvider : IImprentaDigitalProvider
{
    public const string UrlDemo = "https://demoemisionv2.thefactoryhka.com.ve/";
    public const string UrlProduccion = "https://emisionv2.thefactoryhka.com.ve/";
    private const string ProtectorPurpose = "Tyted.ImprentaDigital.ClaveApi.v1";

    private static readonly ConcurrentDictionary<int, SemaphoreSlim> LocksEmpresa = new();
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly TytedContext _context;
    private readonly IHttpClientFactory _httpFactory;
    private readonly IDataProtector _protector;
    private readonly ILogger<TfhkaImprentaProvider> _logger;

    public TfhkaImprentaProvider(
        TytedContext context,
        IHttpClientFactory httpFactory,
        IDataProtectionProvider dataProtectionProvider,
        ILogger<TfhkaImprentaProvider> logger)
    {
        _context = context;
        _httpFactory = httpFactory;
        _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
        _logger = logger;
    }

    public string CodigoProveedor => "TFHKA";

    public string ProtegerClave(string clavePlano) => _protector.Protect(clavePlano);
    public string DesprotegerClave(string claveCifrada) => _protector.Unprotect(claveCifrada);

    public static string ResolverBaseUrl(string? ambiente)
        => string.Equals(ambiente?.Trim(), "PRODUCCION", StringComparison.OrdinalIgnoreCase)
            ? UrlProduccion
            : UrlDemo;

    private HttpClient CrearCliente(string? ambiente)
    {
        var client = _httpFactory.CreateClient("TFHKA");
        if (client.BaseAddress == null)
            client.BaseAddress = new Uri(ResolverBaseUrl(ambiente));
        return client;
    }

    private async Task<(bool Ok, string? Token, DateTime? ExpiraUtc, string? CodigoHttp, string? Error)> ObtenerTokenAsync(
        ConfiguracionImprentaDigital config,
        bool forzarRenovacion,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.UsuarioApi) || string.IsNullOrWhiteSpace(config.ClaveApiEncriptada))
            return (false, null, null, null, "Debe configurar UsuarioApi y ClaveApi antes de autenticar contra TFHKA.");

        var sem = LocksEmpresa.GetOrAdd(config.EmpresaId, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct);
        try
        {
            if (!forzarRenovacion
                && !string.IsNullOrWhiteSpace(config.TokenJwtCache)
                && config.TokenExpiraUtc.HasValue
                && config.TokenExpiraUtc.Value > DateTime.UtcNow.AddMinutes(1))
            {
                try
                {
                    var cached = _protector.Unprotect(config.TokenJwtCache);
                    if (!string.IsNullOrWhiteSpace(cached))
                        return (true, cached, config.TokenExpiraUtc, "200", null);
                }
                catch { /* si falló descifrado, reautentica */ }
            }

            string clavePlano;
            try
            {
                clavePlano = DesprotegerClave(config.ClaveApiEncriptada);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudo descifrar ClaveApiEncriptada para empresa {EmpresaId}.", config.EmpresaId);
                return (false, null, null, null, "No se pudo descifrar la clave almacenada. Vuelva a ingresarla y guarde la configuración.");
            }

            var client = CrearCliente(config.Ambiente);
            using var resp = await client.PostAsJsonAsync(
                "api/Autenticacion",
                new { usuario = config.UsuarioApi.Trim(), clave = clavePlano },
                ct);

            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return (false, null, null, ((int)resp.StatusCode).ToString(),
                    ExtraerMensajeRespuesta(raw, $"Error HTTP {(int)resp.StatusCode} al autenticar contra TFHKA ({config.Ambiente})."));
            }

            var token = ExtraerTokenJwt(raw);
            if (string.IsNullOrWhiteSpace(token))
            {
                return (false, null, null, ((int)resp.StatusCode).ToString(),
                    ExtraerMensajeRespuesta(raw, "TFHKA respondió 200 pero no devolvió un token JWT reconocible."));
            }

            var expiraUtc = DateTime.UtcNow.AddHours(12).AddMinutes(-5);
            config.TokenJwtCache = _protector.Protect(token);
            config.TokenExpiraUtc = expiraUtc;
            await _context.SaveChangesAsync(ct);

            return (true, token, expiraUtc, ((int)resp.StatusCode).ToString(), null);
        }
        finally
        {
            sem.Release();
        }
    }

    private Task<(HttpResponseMessage? Resp, byte[] BodyBytes, string? ErrorAuth)> EnviarPostAutenticadoAsync(
        ConfiguracionImprentaDigital config,
        string rutaRelativa,
        string jsonBody,
        CancellationToken ct)
        => EnviarAutenticadoAsync(HttpMethod.Post, config, rutaRelativa, jsonBody, ct);

    private async Task<(HttpResponseMessage? Resp, byte[] BodyBytes, string? ErrorAuth)> EnviarAutenticadoAsync(
        HttpMethod metodo,
        ConfiguracionImprentaDigital config,
        string rutaRelativa,
        string? jsonBody,
        CancellationToken ct)
    {
        var tok = await ObtenerTokenAsync(config, forzarRenovacion: false, ct);
        if (!tok.Ok || string.IsNullOrWhiteSpace(tok.Token))
            return (null, Array.Empty<byte>(), tok.Error ?? "Error de autenticación TFHKA.");

        for (int intento = 0; intento < 2; intento++)
        {
            var tokenUsar = intento == 0
                ? tok.Token
                : (await ObtenerTokenAsync(config, forzarRenovacion: true, ct)).Token;

            if (string.IsNullOrWhiteSpace(tokenUsar))
                return (null, Array.Empty<byte>(), "No se pudo renovar el token JWT ante TFHKA.");

            var client = CrearCliente(config.Ambiente);
            using var req = new HttpRequestMessage(metodo, rutaRelativa);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenUsar);
            if (jsonBody != null)
                req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

            var resp = await client.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.Unauthorized && intento == 0)
            {
                resp.Dispose();
                continue;
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            return (resp, bytes, null);
        }

        return (null, Array.Empty<byte>(), "Token rechazado por TFHKA tras reintento 401.");
    }

    public async Task<ResultadoPruebaConexionImprenta> ProbarConexionAsync(
        ConfiguracionImprentaDigital config,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var tok = await ObtenerTokenAsync(config, forzarRenovacion: true, cancellationToken);
            if (!tok.Ok)
            {
                return new ResultadoPruebaConexionImprenta
                {
                    Exitosa = false,
                    Proveedor = CodigoProveedor,
                    Ambiente = config.Ambiente,
                    CodigoHttp = tok.CodigoHttp,
                    Mensaje = tok.Error
                };
            }

            config.UltimaPruebaUtc = DateTime.UtcNow;
            config.UltimoEstadoConexion = "CONECTADO";
            config.UltimaRespuestaMensaje = $"Autenticación exitosa ({config.Ambiente}).";
            await _context.SaveChangesAsync(cancellationToken);

            return new ResultadoPruebaConexionImprenta
            {
                Exitosa = true,
                Proveedor = CodigoProveedor,
                Ambiente = config.Ambiente,
                CodigoHttp = tok.CodigoHttp ?? "200",
                TokenExpiraUtc = tok.ExpiraUtc,
                Mensaje = $"Autenticación exitosa contra TFHKA ({config.Ambiente}). Token JWT vigente 12 h."
            };
        }
        catch (TaskCanceledException)
        {
            return new ResultadoPruebaConexionImprenta
            {
                Exitosa = false,
                Proveedor = CodigoProveedor,
                Ambiente = config.Ambiente,
                Mensaje = "Tiempo de espera agotado al conectar con The Factory HKA."
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error de red autenticando contra TFHKA empresa {EmpresaId}.", config.EmpresaId);
            return new ResultadoPruebaConexionImprenta
            {
                Exitosa = false,
                Proveedor = CodigoProveedor,
                Ambiente = config.Ambiente,
                Mensaje = $"Error de conexión hacia TFHKA: {ex.Message}"
            };
        }
    }

    public async Task<ResultadoEmisionDigital> EmitirDocumentoAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        var reqJson = JsonSerializer.Serialize(envelope, JsonOpts);
        try
        {
            var (resp, bytes, errAuth) = await EnviarPostAutenticadoAsync(config, "api/Emision", reqJson, cancellationToken);
            if (resp == null)
            {
                return new ResultadoEmisionDigital
                {
                    EstadoTimbrado = "ERROR_RED",
                    Mensaje = errAuth ?? "No se pudo establecer comunicación con TFHKA.",
                    RequestJson = reqJson,
                    EsErrorRedO5xx = true
                };
            }

            using (resp)
            {
                var raw = Encoding.UTF8.GetString(bytes);
                return ParsearRespuestaEmisionOEstado(resp.StatusCode, raw, reqJson);
            }
        }
        catch (TaskCanceledException)
        {
            return new ResultadoEmisionDigital
            {
                EstadoTimbrado = "ERROR_RED",
                Mensaje = "Timeout de comunicación con TFHKA durante /api/Emision.",
                RequestJson = reqJson,
                EsErrorRedO5xx = true
            };
        }
        catch (HttpRequestException ex)
        {
            return new ResultadoEmisionDigital
            {
                EstadoTimbrado = "ERROR_RED",
                Mensaje = $"Error de red HTTP durante /api/Emision: {ex.Message}",
                RequestJson = reqJson,
                EsErrorRedO5xx = true
            };
        }
    }

    public async Task<ResultadoEmisionDigital> ConsultarEstadoDocumentoAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        string? transaccionId,
        CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            serie = serie ?? string.Empty,
            tipoDocumento = tipoDocumentoCodigo,
            numeroDocumento,
            transaccionId
        };
        var reqJson = JsonSerializer.Serialize(payload, JsonOpts);
        try
        {
            var (resp, bytes, errAuth) = await EnviarPostAutenticadoAsync(config, "api/EstadoDocumento", reqJson, cancellationToken);
            if (resp == null)
            {
                return new ResultadoEmisionDigital
                {
                    EstadoTimbrado = "ERROR_RED",
                    Mensaje = errAuth ?? "Sin respuesta al consultar /api/EstadoDocumento.",
                    RequestJson = reqJson,
                    EsErrorRedO5xx = true
                };
            }

            using (resp)
            {
                var raw = Encoding.UTF8.GetString(bytes);
                return ParsearRespuestaEmisionOEstado(resp.StatusCode, raw, reqJson);
            }
        }
        catch (Exception ex) when (ex is TaskCanceledException || ex is HttpRequestException)
        {
            return new ResultadoEmisionDigital
            {
                EstadoTimbrado = "ERROR_RED",
                Mensaje = $"Error de red al consultar /api/EstadoDocumento: {ex.Message}",
                RequestJson = reqJson,
                EsErrorRedO5xx = true
            };
        }
    }

    public async Task<ResultadoDescargaPdfDigital> DescargarPdfAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        CancellationToken cancellationToken = default)
    {
        var reqJson = JsonSerializer.Serialize(new
        {
            serie = serie ?? string.Empty,
            tipoDocumento = tipoDocumentoCodigo,
            numeroDocumento,
            tipoArchivo = "pdf"
        }, JsonOpts);

        try
        {
            var (resp, bytes, errAuth) = await EnviarPostAutenticadoAsync(config, "api/DescargaArchivo", reqJson, cancellationToken);
            if (resp == null)
                return new ResultadoDescargaPdfDigital { Exitoso = false, Mensaje = errAuth ?? "Error de conexión al descargar PDF." };

            using (resp)
            {
                var contentType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                if (resp.IsSuccessStatusCode && bytes.Length > 4 &&
                    (contentType.Contains("pdf", StringComparison.OrdinalIgnoreCase)
                     || (bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46))) // %PDF
                {
                    return new ResultadoDescargaPdfDigital
                    {
                        Exitoso = true,
                        PdfBytes = bytes,
                        FileName = $"Doc_{tipoDocumentoCodigo}_{numeroDocumento}.pdf",
                        CodigoRespuestaApi = "200"
                    };
                }

                var raw = Encoding.UTF8.GetString(bytes);
                var cod = ExtraerPropiedadTexto(raw, "codigo", "Codigo") ?? ((int)resp.StatusCode).ToString();
                var base64 = ExtraerPropiedadTexto(raw, "archivo", "Archivo", "pdf", "Pdf", "contenido", "Contenido");
                if (resp.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(base64))
                {
                    try
                    {
                        var pdfBytes = Convert.FromBase64String(base64);
                        return new ResultadoDescargaPdfDigital
                        {
                            Exitoso = true,
                            PdfBytes = pdfBytes,
                            FileName = $"Doc_{tipoDocumentoCodigo}_{numeroDocumento}.pdf",
                            CodigoRespuestaApi = cod
                        };
                    }
                    catch { /* base64 inválido */ }
                }

                return new ResultadoDescargaPdfDigital
                {
                    Exitoso = false,
                    CodigoRespuestaApi = cod,
                    Mensaje = ExtraerMensajeRespuesta(raw, $"No se pudo descargar el PDF oficial desde TFHKA (HTTP {(int)resp.StatusCode}).")
                };
            }
        }
        catch (Exception ex)
        {
            return new ResultadoDescargaPdfDigital
            {
                Exitoso = false,
                Mensaje = $"Error al descargar PDF desde TFHKA: {ex.Message}"
            };
        }
    }

    public async Task<ResultadoCorreoDigital> EnviarCorreoAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        IReadOnlyCollection<string> correos,
        CancellationToken cancellationToken = default)
    {
        var reqJson = JsonSerializer.Serialize(new
        {
            serie = serie ?? string.Empty,
            tipoDocumento = tipoDocumentoCodigo,
            numeroDocumento,
            correos = correos.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct().ToArray()
        }, JsonOpts);

        try
        {
            var (resp, bytes, errAuth) = await EnviarPostAutenticadoAsync(config, "api/Correo/Enviar", reqJson, cancellationToken);
            if (resp == null)
                return new ResultadoCorreoDigital { Exitoso = false, EstadoCorreo = "ERROR", Mensaje = errAuth };

            using (resp)
            {
                var raw = Encoding.UTF8.GetString(bytes);
                var cod = ExtraerPropiedadTexto(raw, "codigo", "Codigo") ?? ((int)resp.StatusCode).ToString();
                var ok = resp.IsSuccessStatusCode && cod is "200" or "202" or "OK";
                return new ResultadoCorreoDigital
                {
                    Exitoso = ok,
                    EstadoCorreo = ok ? "ENVIADO" : "ERROR",
                    CodigoRespuestaApi = cod,
                    Mensaje = ExtraerMensajeRespuesta(raw, ok ? "Correo enviado correctamente." : "Error enviando correo en TFHKA."),
                    ResponseJson = raw
                };
            }
        }
        catch (Exception ex)
        {
            return new ResultadoCorreoDigital { Exitoso = false, EstadoCorreo = "ERROR", Mensaje = ex.Message };
        }
    }

    public async Task<ResultadoCorreoDigital> RastrearCorreoAsync(
        ConfiguracionImprentaDigital config,
        string tipoDocumentoCodigo,
        string numeroDocumento,
        string? serie,
        CancellationToken cancellationToken = default)
    {
        var reqJson = JsonSerializer.Serialize(new
        {
            serie = serie ?? string.Empty,
            tipoDocumento = tipoDocumentoCodigo,
            numeroDocumento
        }, JsonOpts);

        try
        {
            var (resp, bytes, errAuth) = await EnviarPostAutenticadoAsync(config, "api/Correo/Rastreo", reqJson, cancellationToken);
            if (resp == null)
                return new ResultadoCorreoDigital { Exitoso = false, EstadoCorreo = "DESCONOCIDO", Mensaje = errAuth };

            using (resp)
            {
                var raw = Encoding.UTF8.GetString(bytes);
                var cod = ExtraerPropiedadTexto(raw, "codigo", "Codigo") ?? ((int)resp.StatusCode).ToString();
                var estado = ExtraerPropiedadTexto(raw, "estadoCorreo", "EstadoCorreo", "estado", "Estado", "estatus")
                    ?? (resp.IsSuccessStatusCode ? "CONSULTADO" : "ERROR");
                return new ResultadoCorreoDigital
                {
                    Exitoso = resp.IsSuccessStatusCode,
                    EstadoCorreo = estado.Trim().ToUpperInvariant(),
                    CodigoRespuestaApi = cod,
                    Mensaje = ExtraerMensajeRespuesta(raw, $"Estado correo: {estado}"),
                    ResponseJson = raw
                };
            }
        }
        catch (Exception ex)
        {
            return new ResultadoCorreoDigital { Exitoso = false, EstadoCorreo = "ERROR", Mensaje = ex.Message };
        }
    }

    public async Task<ResultadoRetencionDigital> AplicarRetencionAsync(
        ConfiguracionImprentaDigital config,
        TfhkaAplicarRetencionRequest request,
        CancellationToken cancellationToken = default)
    {
        var reqJson = JsonSerializer.Serialize(request, JsonOpts);
        return await EjecutarRetencionAsync(HttpMethod.Post, "api/AplicarRetencion", config, reqJson, cancellationToken);
    }

    public async Task<ResultadoRetencionDigital> ConsultarRetencionAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoRetencionClaveRequest request,
        CancellationToken cancellationToken = default)
    {
        var qs = $"api/AplicarRetencion?serie={Uri.EscapeDataString(request.Serie ?? string.Empty)}" +
                 $"&tipoDocumento={Uri.EscapeDataString(request.TipoDocumento)}" +
                 $"&numeroDocumento={Uri.EscapeDataString(request.NumeroDocumento)}" +
                 $"&numeroControl={Uri.EscapeDataString(request.NumeroControl)}";
        return await EjecutarRetencionAsync(HttpMethod.Get, qs, config, null, cancellationToken);
    }

    public async Task<ResultadoRetencionDigital> EliminarRetencionAsync(
        ConfiguracionImprentaDigital config,
        TfhkaDocumentoRetencionClaveRequest request,
        CancellationToken cancellationToken = default)
    {
        var reqJson = JsonSerializer.Serialize(request, JsonOpts);
        return await EjecutarRetencionAsync(HttpMethod.Delete, "api/AplicarRetencion", config, reqJson, cancellationToken);
    }

    private async Task<ResultadoRetencionDigital> EjecutarRetencionAsync(
        HttpMethod metodo,
        string rutaRelativa,
        ConfiguracionImprentaDigital config,
        string? reqJson,
        CancellationToken ct)
    {
        try
        {
            var (resp, bytes, errAuth) = await EnviarAutenticadoAsync(metodo, config, rutaRelativa, reqJson, ct);
            if (resp == null)
            {
                return new ResultadoRetencionDigital
                {
                    Exitoso = false,
                    Mensaje = errAuth ?? "No se pudo establecer comunicación con TFHKA en /api/AplicarRetencion.",
                    RequestJson = reqJson,
                    EsErrorRedO5xx = true
                };
            }

            using (resp)
            {
                var httpInt = (int)resp.StatusCode;
                var raw = Encoding.UTF8.GetString(bytes);
                var cod = ExtraerPropiedadTexto(raw, "codigo", "Codigo") ?? httpInt.ToString();
                if (httpInt >= 500)
                {
                    return new ResultadoRetencionDigital
                    {
                        Exitoso = false,
                        CodigoRespuestaApi = cod,
                        Mensaje = ExtraerMensajeRespuesta(raw, $"Error remoto HTTP {httpInt} en /api/AplicarRetencion."),
                        RequestJson = reqJson,
                        ResponseJson = raw,
                        EsErrorRedO5xx = true
                    };
                }

                var ok = resp.IsSuccessStatusCode && (cod == "200" || cod == httpInt.ToString() || cod == "OK");
                return new ResultadoRetencionDigital
                {
                    Exitoso = ok,
                    TieneRetencion = ok,
                    CodigoRespuestaApi = cod,
                    Mensaje = ExtraerMensajeRespuesta(raw, ok ? "Operación de retención TFHKA exitosa." : $"TFHKA rechazó /api/AplicarRetencion (código {cod})."),
                    RequestJson = reqJson,
                    ResponseJson = raw
                };
            }
        }
        catch (Exception ex) when (ex is TaskCanceledException || ex is HttpRequestException)
        {
            return new ResultadoRetencionDigital
            {
                Exitoso = false,
                Mensaje = $"Error de red en /api/AplicarRetencion: {ex.Message}",
                RequestJson = reqJson,
                EsErrorRedO5xx = true
            };
        }
    }

    public async Task<ResultadoAnulacionDigital> AnularDocumentoAsync(
        ConfiguracionImprentaDigital config,
        TfhkaAnularDocumentoRequest request,
        CancellationToken cancellationToken = default)
    {
        var reqJson = JsonSerializer.Serialize(request, JsonOpts);
        try
        {
            var (resp, bytes, errAuth) = await EnviarPostAutenticadoAsync(config, "api/Anular", reqJson, cancellationToken);
            if (resp == null)
            {
                return new ResultadoAnulacionDigital
                {
                    Exitoso = false,
                    Mensaje = errAuth ?? "No se pudo conectar con TFHKA durante /api/Anular.",
                    RequestJson = reqJson,
                    EsErrorRedO5xx = true
                };
            }

            using (resp)
            {
                var httpInt = (int)resp.StatusCode;
                var raw = Encoding.UTF8.GetString(bytes);
                var cod = ExtraerPropiedadTexto(raw, "codigo", "Codigo") ?? httpInt.ToString();
                if (httpInt >= 500)
                {
                    return new ResultadoAnulacionDigital
                    {
                        Exitoso = false,
                        CodigoRespuestaApi = cod,
                        Mensaje = ExtraerMensajeRespuesta(raw, $"Error remoto HTTP {httpInt} al anular documento en TFHKA."),
                        RequestJson = reqJson,
                        ResponseJson = raw,
                        EsErrorRedO5xx = true
                    };
                }

                if (resp.IsSuccessStatusCode && (cod == "200" || cod == httpInt.ToString() || cod == "OK"))
                {
                    return new ResultadoAnulacionDigital
                    {
                        Exitoso = true,
                        CodigoRespuestaApi = cod,
                        Mensaje = ExtraerMensajeRespuesta(raw, "Documento anulado en Imprenta Digital TFHKA."),
                        RequestJson = reqJson,
                        ResponseJson = raw
                    };
                }

                return new ResultadoAnulacionDigital
                {
                    Exitoso = false,
                    RechazadoFiscal = true,
                    CodigoRespuestaApi = cod,
                    Mensaje = ExtraerMensajeRespuesta(raw, $"TFHKA rechazó la anulación directa (código {cod})."),
                    RequestJson = reqJson,
                    ResponseJson = raw
                };
            }
        }
        catch (Exception ex) when (ex is TaskCanceledException || ex is HttpRequestException)
        {
            return new ResultadoAnulacionDigital
            {
                Exitoso = false,
                Mensaje = $"Error de red en /api/Anular: {ex.Message}",
                RequestJson = reqJson,
                EsErrorRedO5xx = true
            };
        }
    }

    private static ResultadoEmisionDigital ParsearRespuestaEmisionOEstado(HttpStatusCode httpStatus, string raw, string reqJson)
    {
        var httpInt = (int)httpStatus;
        string? codApi = null;
        string? msg = null;
        string? numCtrl = null;
        string? rango = null;
        string? fechaAsig = null;
        string? horaAsig = null;
        string? urlPdf = null;
        var validaciones = new List<string>();

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            codApi = ExtraerJsonStr(root, "codigo", "Codigo");
            msg = ExtraerJsonStr(root, "mensaje", "Mensaje", "message", "Message");

            if (root.TryGetProperty("validaciones", out var valEl) || root.TryGetProperty("Validaciones", out valEl))
            {
                if (valEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in valEl.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            var s = item.GetString();
                            if (!string.IsNullOrWhiteSpace(s)) validaciones.Add(s.Trim());
                        }
                        else if (item.ValueKind == JsonValueKind.Object)
                        {
                            var s = item.ToString();
                            if (!string.IsNullOrWhiteSpace(s)) validaciones.Add(s);
                        }
                    }
                }
            }

            JsonElement resNode = root;
            if (root.TryGetProperty("resultado", out var r1) && r1.ValueKind == JsonValueKind.Object) resNode = r1;
            else if (root.TryGetProperty("Resultado", out var r2) && r2.ValueKind == JsonValueKind.Object) resNode = r2;

            numCtrl = ExtraerJsonStr(resNode, "numeroControl", "NumeroControl") ?? ExtraerJsonStr(root, "numeroControl", "NumeroControl");
            rango = ExtraerJsonStr(resNode, "rangoAsignado", "RangoAsignado", "rango") ?? ExtraerJsonStr(root, "rangoAsignado", "RangoAsignado");
            fechaAsig = ExtraerJsonStr(resNode, "fechaAsignacion", "FechaAsignacion", "fechaAsignacionControl") ?? ExtraerJsonStr(root, "fechaAsignacion", "FechaAsignacion");
            horaAsig = ExtraerJsonStr(resNode, "horaAsignacion", "HoraAsignacion", "horaAsignacionControl") ?? ExtraerJsonStr(root, "horaAsignacion", "HoraAsignacion");
            urlPdf = ExtraerJsonStr(resNode, "urlPdf", "UrlPdf", "url") ?? ExtraerJsonStr(root, "urlPdf", "UrlPdf");
        }
        catch { /* no JSON */ }

        codApi ??= httpInt.ToString();

        // 5xx -> error de red/servidor remoto (reintentable con EstadoDocumento + Emision)
        if (httpInt >= 500)
        {
            return new ResultadoEmisionDigital
            {
                EstadoTimbrado = "ERROR_RED",
                CodigoRespuestaApi = codApi,
                Mensaje = msg ?? $"Error remoto HTTP {httpInt} de TFHKA.",
                RequestJson = reqJson,
                ResponseJson = raw,
                EsErrorRedO5xx = true
            };
        }

        // 201: Documento / TransaccionId ya procesado previamente -> debe consultarse EstadoDocumento
        if (codApi == "201" || httpInt == 201)
        {
            return new ResultadoEmisionDigital
            {
                EstadoTimbrado = !string.IsNullOrWhiteSpace(numCtrl) ? "TIMBRADO" : "ERROR_RED",
                CodigoRespuestaApi = "201",
                Mensaje = msg ?? "Documento duplicado reportado por TFHKA (código 201).",
                NumeroControl = numCtrl,
                RangoAsignado = rango,
                FechaAsignacionControl = fechaAsig,
                HoraAsignacionControl = horaAsig,
                UrlPdfOficial = urlPdf,
                RequestJson = reqJson,
                ResponseJson = raw,
                EsDuplicado201 = true
            };
        }

        // 200: Timbrado exitoso
        if ((httpInt is >= 200 and < 300) && codApi == "200" && !string.IsNullOrWhiteSpace(numCtrl))
        {
            return new ResultadoEmisionDigital
            {
                EstadoTimbrado = "TIMBRADO",
                CodigoRespuestaApi = codApi,
                Mensaje = msg ?? "Documento timbrado correctamente.",
                NumeroControl = numCtrl,
                RangoAsignado = rango,
                FechaAsignacionControl = fechaAsig,
                HoraAsignacionControl = horaAsig,
                UrlPdfOficial = urlPdf,
                RequestJson = reqJson,
                ResponseJson = raw
            };
        }

        // 203 / 205 / 400 -> rechazo de validación fiscal/schema (NO auto-reintentar)
        if (codApi is "203" or "205" || httpInt == 400 || validaciones.Count > 0)
        {
            var detalleValid = validaciones.Count > 0 ? $" [{string.Join("; ", validaciones)}]" : string.Empty;
            return new ResultadoEmisionDigital
            {
                EstadoTimbrado = "RECHAZADO",
                CodigoRespuestaApi = codApi,
                Mensaje = (msg ?? $"Documento rechazado por TFHKA (código {codApi}).") + detalleValid,
                Validaciones = validaciones,
                RequestJson = reqJson,
                ResponseJson = raw
            };
        }

        return new ResultadoEmisionDigital
        {
            EstadoTimbrado = "ERROR_RED",
            CodigoRespuestaApi = codApi,
            Mensaje = msg ?? $"Respuesta inesperada TFHKA (HTTP {httpInt}, código {codApi}).",
            RequestJson = reqJson,
            ResponseJson = raw,
            EsErrorRedO5xx = true
        };
    }

    private static string? ExtraerTokenJwt(string jsonRaw)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonRaw);
            return ExtraerJsonStr(doc.RootElement, "token", "Token", "jwt", "access_token", "accessToken");
        }
        catch { return null; }
    }

    private static string? ExtraerPropiedadTexto(string jsonRaw, params string[] names)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonRaw);
            return ExtraerJsonStr(doc.RootElement, names);
        }
        catch { return null; }
    }

    private static string? ExtraerJsonStr(JsonElement root, params string[] names)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var n in names)
        {
            if (root.TryGetProperty(n, out var el) && el.ValueKind == JsonValueKind.String)
                return el.GetString();
        }
        return null;
    }

    private static string ExtraerMensajeRespuesta(string raw, string fallback)
    {
        var txt = ExtraerPropiedadTexto(raw, "mensaje", "Mensaje", "message", "Message", "error", "detalle");
        if (!string.IsNullOrWhiteSpace(txt)) return txt.Trim();
        return string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim()[..Math.Min(raw.Trim().Length, 400)];
    }
}
