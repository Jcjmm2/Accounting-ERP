using System.Globalization;
using System.IO.Ports;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Tyted.FiscalAgent.Models;

namespace Tyted.FiscalAgent.Services;

public sealed class FiscalConflictException(string message) : Exception(message);
public sealed class FiscalValidationException(string message) : Exception(message);

public sealed class FiscalProtocolException : Exception
{
    public EnqEstado? EnqEstado { get; }

    public FiscalProtocolException(string message, EnqEstado? enqEstado = null) : base(message)
    {
        EnqEstado = enqEstado;
    }
}

/// <summary>
/// Cliente serie singleton para FISCAT HKA80 Ve2.05 protegido por SemaphoreSlim(1, 1).
/// Gestiona encapsulado STX/ETX/LRC, ACK/NAK por byte exacto, sondeo ENQ y modo DryRun.
/// </summary>
public sealed class TfhkaSerialClient : IDisposable
{
    private readonly FiscalPrinterOptions _options;
    private readonly Func<FiscalPrinterOptions, ITfhkaSerialTransport> _transportFactory;
    private readonly Func<string[]> _portNamesProvider;
    private readonly string _appSettingsPath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private ITfhkaSerialTransport? _transport;

    // Estado simulado para DryRun: true (permite pruebas completas sin puerto COM físico)
    private int _simUltimaFactura = 2760;
    private int _simFacturasHoy = 5;
    private int _simUltimaNc = 14;
    private int _simNotasCreditoHoy = 1;
    private int _simUltimaNd = 3;
    private int _simNotasDebitoHoy = 0;
    private int _simUltimoNoFiscal = 42;
    private int _simNoFiscalesHoy = 2;
    private int _simUltimoZ = 709;
    private decimal _simVentasDiariasBs = 1520.00m;
    private decimal _simDocSubtotalBaseBs;
    private decimal _simDocIvaBs;
    private int _simDocItems;
    private int _simDocPagos;
    private decimal _simDocPagadoBs;
    private bool _simDocAbierto;
    private bool _simDocNoFiscalAbierto;

    public TfhkaSerialClient(
        IOptions<FiscalPrinterOptions> options,
        Func<FiscalPrinterOptions, ITfhkaSerialTransport>? transportFactory = null,
        Func<string[]>? portNamesProvider = null,
        string? appSettingsPath = null)
    {
        _options = options.Value;
        _transportFactory = transportFactory ?? (opts => new SerialPortTransport(opts));
        _portNamesProvider = portNamesProvider ?? SerialPort.GetPortNames;
        _appSettingsPath = string.IsNullOrWhiteSpace(appSettingsPath)
            ? Path.Combine(AppContext.BaseDirectory, "appsettings.json")
            : appSettingsPath;
    }

    public string[] ObtenerPuertosDisponibles()
    {
        var raw = _portNamesProvider() ?? [];
        return raw
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string PuertoComActual => _options.PuertoCom;

    public async Task<object> AutodetectarComAsync(bool aplicarSiEncuentra = true, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_options.DryRun)
            {
                var s1Sim = await ConsultarS1InternoAsync(ct);
                if (aplicarSiEncuentra)
                    PersistirConfiguracionEnArchivo();
                return new
                {
                    encontrado = true,
                    dryRun = true,
                    aplicado = aplicarSiEncuentra,
                    puertoCom = _options.PuertoCom,
                    rif = s1Sim.Rif,
                    rifNormalizado = s1Sim.RifNormalizado,
                    serial = s1Sim.Serial,
                    ultimaFactura = s1Sim.UltimaFactura,
                    ultimoZ = s1Sim.UltimoZ,
                    puertosProbados = new[] { _options.PuertoCom }
                };
            }

            var puertos = ObtenerPuertosDisponibles().ToList();
            if (!string.IsNullOrWhiteSpace(_options.PuertoCom))
            {
                var idxActual = puertos.FindIndex(p => string.Equals(p, _options.PuertoCom, StringComparison.OrdinalIgnoreCase));
                if (idxActual > 0)
                {
                    var actual = puertos[idxActual];
                    puertos.RemoveAt(idxActual);
                    puertos.Insert(0, actual);
                }
                else if (idxActual < 0)
                {
                    puertos.Insert(0, _options.PuertoCom.Trim().ToUpperInvariant());
                }
            }

            // Cerrar cualquier conexión abierta antes de sondear puertos serie secuencialmente
            CerrarTransporteActual();
            var probados = new List<string>(puertos.Count);

            foreach (var puerto in puertos)
            {
                ct.ThrowIfCancellationRequested();
                probados.Add(puerto);

                var probeOpts = new FiscalPrinterOptions
                {
                    PuertoCom = puerto,
                    BaudRate = _options.BaudRate,
                    ComandoTimeoutMs = 1200,
                    EsperaLargaTimeoutMs = 2000,
                    RifEsperado = _options.RifEsperado,
                    SerialEsperado = _options.SerialEsperado
                };

                try
                {
                    var (enq, s1) = await Task.Run(() =>
                    {
                        using var probePort = _transportFactory(probeOpts);
                        probePort.Open();
                        var enqResp = ConsultarEnqSincrono(probePort, 1200);
                        var rawS1 = ConsultarTramaSincrona(probePort, "S1", 1200);
                        var s1Resp = TfhkaProtocol.ParsearS1(rawS1);
                        return (enqResp, s1Resp);
                    }, ct);

                    if (!string.IsNullOrWhiteSpace(s1.Serial))
                    {
                        if (aplicarSiEncuentra)
                        {
                            _options.PuertoCom = puerto;
                            PersistirConfiguracionEnArchivo();
                            CerrarTransporteActual();
                        }

                        return new
                        {
                            encontrado = true,
                            dryRun = false,
                            aplicado = aplicarSiEncuentra,
                            puertoCom = puerto,
                            rif = s1.Rif,
                            rifNormalizado = s1.RifNormalizado,
                            serial = s1.Serial,
                            ultimaFactura = s1.UltimaFactura,
                            ultimoZ = s1.UltimoZ,
                            enq,
                            puertosProbados = probados
                        };
                    }
                }
                catch
                {
                    // Puerto inactivo, ocupado o no corresponde a una impresora TFHKA; continuar
                }
            }

            return new
            {
                encontrado = false,
                dryRun = false,
                aplicado = false,
                puertoCom = _options.PuertoCom,
                puertosProbados = probados,
                message = "No se detectó una impresora fiscal HKA80 respondiendo en los puertos COM disponibles."
            };
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<object> ActualizarConfiguracionAsync(ActualizarConfiguracionFiscalRequest req, CancellationToken ct = default)
    {
        if (req == null)
            throw new FiscalValidationException("Debe enviar los parámetros de configuración.");

        if (req.PuertoCom == null && req.RifEsperado == null && req.SerialEsperado == null && !req.DryRun.HasValue)
            throw new FiscalValidationException("Debe indicar al menos un parámetro a actualizar (PuertoCom, RifEsperado, SerialEsperado o DryRun).");

        if (req.PuertoCom != null)
        {
            var comNorm = req.PuertoCom.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(comNorm) || comNorm.Length > 20 || !comNorm.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
                throw new FiscalValidationException($"Puerto COM inválido: '{req.PuertoCom}'.");
        }

        await _lock.WaitAsync(ct);
        try
        {
            bool reiniciarPuerto = false;

            if (req.PuertoCom != null)
            {
                var nuevoCom = req.PuertoCom.Trim().ToUpperInvariant();
                if (!string.Equals(_options.PuertoCom, nuevoCom, StringComparison.OrdinalIgnoreCase))
                    reiniciarPuerto = true;
                _options.PuertoCom = nuevoCom;
            }

            if (req.RifEsperado != null)
                _options.RifEsperado = TfhkaProtocol.NormalizarRif(req.RifEsperado);

            if (req.SerialEsperado != null)
                _options.SerialEsperado = req.SerialEsperado.Trim().ToUpperInvariant();

            if (req.DryRun.HasValue)
            {
                if (_options.DryRun != req.DryRun.Value)
                    reiniciarPuerto = true;
                _options.DryRun = req.DryRun.Value;
            }

            if (reiniciarPuerto)
                CerrarTransporteActual();

            PersistirConfiguracionEnArchivo();

            return new
            {
                ok = true,
                puertoCom = _options.PuertoCom,
                rifEsperado = _options.RifEsperado,
                serialEsperado = _options.SerialEsperado,
                dryRun = _options.DryRun,
                archivoConfigurado = File.Exists(_appSettingsPath)
            };
        }
        finally
        {
            _lock.Release();
        }
    }

    private void CerrarTransporteActual()
    {
        if (_transport != null)
        {
            try { _transport.Close(); } catch { /* ignore */ }
            try { _transport.Dispose(); } catch { /* ignore */ }
            _transport = null;
        }
    }

    private void PersistirConfiguracionEnArchivo()
    {
        if (string.IsNullOrWhiteSpace(_appSettingsPath))
            return;

        var dir = Path.GetDirectoryName(_appSettingsPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        JsonObject root;
        if (File.Exists(_appSettingsPath))
        {
            var raw = File.ReadAllText(_appSettingsPath);
            root = JsonNode.Parse(raw) as JsonObject ?? new JsonObject();
        }
        else
        {
            root = new JsonObject();
        }

        if (root[FiscalPrinterOptions.SectionName] is not JsonObject sec)
        {
            sec = new JsonObject();
            root[FiscalPrinterOptions.SectionName] = sec;
        }

        sec["PuertoCom"] = _options.PuertoCom;
        sec["RifEsperado"] = _options.RifEsperado;
        sec["SerialEsperado"] = _options.SerialEsperado;
        sec["DryRun"] = _options.DryRun;

        var jsonOut = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var tmpPath = $"{_appSettingsPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmpPath, jsonOut);
        File.Move(tmpPath, _appSettingsPath, overwrite: true);
    }

    public async Task<object> GetEstadoAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var enq = await ConsultarEnqInternoAsync(ct);
            var s1 = await ConsultarS1InternoAsync(ct);
            var s3 = await ConsultarS3InternoAsync(ct);

            return new
            {
                dryRun = _options.DryRun,
                puertoCom = _options.PuertoCom,
                enq,
                s1,
                s3 = new
                {
                    tasas = s3.Tasas,
                    flag21 = s3.Flag21,
                    flag50 = s3.Flag50
                }
            };
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<EstadoS2> GetSubtotalAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            return await ConsultarS2InternoAsync(ct);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<object> EmitirFacturaAsync(FacturaFiscalRequest req, CancellationToken ct = default)
    {
        if (req.Items == null || req.Items.Count == 0)
            throw new FiscalValidationException("La factura fiscal debe incluir al menos un ítem.");
        if (req.Pagos == null || req.Pagos.Count == 0)
            throw new FiscalValidationException("La factura fiscal debe incluir al menos un medio de pago.");

        await _lock.WaitAsync(ct);
        try
        {
            var s1Antes = await ValidarGuardiaRifYEstadoAsync(req.RifEmpresaEsperado, ct);

            try
            {
                await EnviarCabeceraClienteAsync(req.ClienteRif, req.ClienteNombre, req.LineasInformativas, ct);

                foreach (var item in req.Items)
                {
                    var cmdItem = TfhkaProtocol.FormatearComandoRenglon("01", item, _options.PrecioIncluyeIva, _options.AnchoMaximoLinea);
                    await EnviarComandoInternoAsync(cmdItem, ct);
                }

                var (s2AntesCierre, igtfCobradoBs) = await EnviarPagosYCerrarAsync(req.Pagos, ct);

                await EsperarReposoAsync(ct);
                var s1Despues = await ConsultarS1InternoAsync(ct);

                return new
                {
                    ok = true,
                    dryRun = _options.DryRun,
                    numeroFacturaFiscal = s1Despues.UltimaFactura,
                    serialMaquina = s1Despues.Serial,
                    numeroReporteZ = s1Despues.UltimoZ,
                    fechaEquipo = s1Despues.FechaEquipo,
                    horaEquipo = s1Despues.HoraEquipo,
                    totalBaseBs = s2AntesCierre.SubtotalBaseBs,
                    totalIvaBs = s2AntesCierre.IvaBs,
                    totalConIvaBs = s2AntesCierre.TotalConIvaBs,
                    igtfCobradoBs,
                    facturaAnterior = s1Antes.UltimaFactura
                };
            }
            catch
            {
                await IntentarAnularSiDocumentoAbiertoAsync(ct);
                throw;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task<object> EmitirNotaCreditoAsync(NotaAjusteFiscalRequest req, CancellationToken ct = default)
        => EmitirNotaAjusteInternoAsync("03", req, ct);

    public Task<object> EmitirNotaDebitoAsync(NotaAjusteFiscalRequest req, CancellationToken ct = default)
        => EmitirNotaAjusteInternoAsync("02", req, ct);

    private async Task<object> EmitirNotaAjusteInternoAsync(string tipoDoc, NotaAjusteFiscalRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.FacturaAfectada))
            throw new FiscalValidationException("Debe indicar el N° de factura afectada.");
        if (string.IsNullOrWhiteSpace(req.FechaFacturaAfectada))
            throw new FiscalValidationException("Debe indicar la fecha de la factura afectada.");
        if (req.Items == null || req.Items.Count == 0)
            throw new FiscalValidationException("La nota fiscal debe incluir al menos un ítem.");

        await _lock.WaitAsync(ct);
        try
        {
            await ValidarGuardiaRifYEstadoAsync(req.RifEmpresaEsperado, ct);

            try
            {
                var fac8 = TfhkaProtocol.FormatearNumeroFactura8Digitos(req.FacturaAfectada);
                var fechaDdMmYy = TfhkaProtocol.FormatearFechaDdMmYy(req.FechaFacturaAfectada);
                var serial = TfhkaProtocol.SanitizarTexto(
                    string.IsNullOrWhiteSpace(req.SerialFacturaAfectada) ? _options.SerialEsperado : req.SerialFacturaAfectada,
                    20).ToUpperInvariant();

                // 3 comandos obligatorios del documento afectado
                await EnviarComandoInternoAsync($"iF*{fac8}", ct);
                await EnviarComandoInternoAsync($"iD*{fechaDdMmYy}", ct);
                await EnviarComandoInternoAsync($"iI*{serial}", ct);

                await EnviarCabeceraClienteAsync(req.ClienteRif, req.ClienteNombre, req.LineasInformativas, ct);

                foreach (var item in req.Items)
                {
                    var cmdItem = TfhkaProtocol.FormatearComandoRenglon(tipoDoc, item, _options.PrecioIncluyeIva, _options.AnchoMaximoLinea);
                    await EnviarComandoInternoAsync(cmdItem, ct);
                }

                var pagos = req.Pagos is { Count: > 0 }
                    ? req.Pagos
                    : [new PagoFiscalDto { MedioPago = "EFECTIVO_BS" }];
                var (s2AntesCierre, igtfCobradoBs) = await EnviarPagosYCerrarAsync(pagos, ct);

                await EsperarReposoAsync(ct);
                var s1Despues = await ConsultarS1InternoAsync(ct);

                return new
                {
                    ok = true,
                    dryRun = _options.DryRun,
                    tipoDocumento = tipoDoc,
                    numeroDocumentoFiscal = tipoDoc == "03" ? s1Despues.UltimaNC : s1Despues.UltimaND,
                    serialMaquina = s1Despues.Serial,
                    numeroReporteZ = s1Despues.UltimoZ,
                    fechaEquipo = s1Despues.FechaEquipo,
                    horaEquipo = s1Despues.HoraEquipo,
                    totalBaseBs = s2AntesCierre.SubtotalBaseBs,
                    totalIvaBs = s2AntesCierre.IvaBs,
                    totalConIvaBs = s2AntesCierre.TotalConIvaBs,
                    igtfCobradoBs
                };
            }
            catch
            {
                await IntentarAnularSiDocumentoAbiertoAsync(ct);
                throw;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<object> EmitirReporteXAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var enq = await ConsultarEnqInternoAsync(ct);
            if (enq.HayError)
                throw new FiscalConflictException($"Error de impresora fiscal ({enq.ErrorHex}): {enq.DescripcionError}.");
            if (enq.DocumentoAbierto || enq.DocumentoNoFiscalAbierto)
                throw new FiscalConflictException("Existe un documento abierto en la impresora. Anúlelo o ciérrelo antes de emitir el Reporte X.");

            await EnviarComandoInternoAsync("I0X", ct);
            await EsperarReposoAsync(ct);
            var s1 = await ConsultarS1InternoAsync(ct);

            return new
            {
                ok = true,
                dryRun = _options.DryRun,
                tipo = "X",
                serialMaquina = s1.Serial,
                ultimoZ = s1.UltimoZ,
                facturasHoy = s1.FacturasHoy,
                totalDiarioBs = s1.VentasDiariasTotalesBs,
                fechaEquipo = s1.FechaEquipo,
                horaEquipo = s1.HoraEquipo
            };
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<object> EmitirReporteZAsync(ReporteZRequest? req, CancellationToken ct = default)
    {
        if (req == null || !req.ConfirmarCierreZ)
            throw new FiscalValidationException("Debe enviar confirmarCierreZ: true para ejecutar el Reporte Z (I0Z).");

        await _lock.WaitAsync(ct);
        try
        {
            var enq = await ConsultarEnqInternoAsync(ct);
            if (enq.HayError)
                throw new FiscalConflictException($"Error de impresora fiscal ({enq.ErrorHex}): {enq.DescripcionError}.");
            if (enq.DocumentoAbierto || enq.DocumentoNoFiscalAbierto)
                throw new FiscalConflictException("Existe un documento abierto en la impresora. Anúlelo antes de ejecutar el cierre Z.");

            var s1Antes = await ConsultarS1InternoAsync(ct);
            await EnviarComandoInternoAsync("I0Z", ct);
            await EsperarReposoAsync(ct);
            var s1Despues = await ConsultarS1InternoAsync(ct);

            return new
            {
                ok = true,
                dryRun = _options.DryRun,
                tipo = "Z",
                numeroZ = s1Despues.UltimoZ,
                facturasDelDia = s1Antes.FacturasHoy,
                totalDiarioBs = s1Antes.VentasDiariasTotalesBs,
                serialMaquina = s1Despues.Serial,
                fechaEquipo = s1Despues.FechaEquipo,
                horaEquipo = s1Despues.HoraEquipo
            };
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<object> EmitirDocumentoNoFiscalAsync(DocumentoNoFiscalRequest req, CancellationToken ct = default)
    {
        if (req.Lineas == null || req.Lineas.Count == 0)
            throw new FiscalValidationException("El documento no fiscal debe incluir al menos una línea.");

        await _lock.WaitAsync(ct);
        try
        {
            var enq = await ConsultarEnqInternoAsync(ct);
            if (enq.HayError)
                throw new FiscalConflictException($"Error de impresora fiscal ({enq.ErrorHex}): {enq.DescripcionError}.");
            if (enq.DocumentoAbierto)
                throw new FiscalConflictException("Existe un documento fiscal abierto en la impresora.");

            var lineasLimpias = req.Lineas
                .Select(l => TfhkaProtocol.SanitizarTexto(l, _options.AnchoMaximoLinea))
                .ToList();

            for (int i = 0; i < lineasLimpias.Count - 1; i++)
                await EnviarComandoInternoAsync($"800{lineasLimpias[i]}", ct);

            await EnviarComandoInternoAsync($"810{lineasLimpias[^1]}", ct);
            await EsperarReposoAsync(ct);
            var s1 = await ConsultarS1InternoAsync(ct);

            return new
            {
                ok = true,
                dryRun = _options.DryRun,
                ultimoNoFiscal = s1.UltimoNoFiscal,
                lineasImpresas = lineasLimpias.Count,
                serialMaquina = s1.Serial
            };
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<object> AnularDocumentoAbiertoAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await EnviarComandoInternoAsync("7", ct);
            await EsperarReposoAsync(ct);
            var enq = await ConsultarEnqInternoAsync(ct);
            return new { ok = true, dryRun = _options.DryRun, enq };
        }
        finally
        {
            _lock.Release();
        }
    }

    // -------------------------------------------------------------------------
    // GUARDIAS Y FLUJO DE COMANDOS INTERNOS
    // -------------------------------------------------------------------------
    private async Task<EstadoS1> ValidarGuardiaRifYEstadoAsync(string? rifEmpresaEsperado, CancellationToken ct)
    {
        var enq = await ConsultarEnqInternoAsync(ct);
        if (enq.HayError)
            throw new FiscalConflictException($"La impresora fiscal reporta error ({enq.ErrorHex}): {enq.DescripcionError}.");
        if (enq.DocumentoAbierto || enq.DocumentoNoFiscalAbierto)
            throw new FiscalConflictException($"Existe un documento abierto en la impresora ({enq.StatusHex}). Ejecute /anular-abierto antes de emitir.");

        var s1 = await ConsultarS1InternoAsync(ct);
        var esperadoNorm = TfhkaProtocol.NormalizarRif(
            string.IsNullOrWhiteSpace(rifEmpresaEsperado) ? _options.RifEsperado : rifEmpresaEsperado);

        if (!string.IsNullOrEmpty(esperadoNorm) && !string.Equals(s1.RifNormalizado, esperadoNorm, StringComparison.OrdinalIgnoreCase))
        {
            throw new FiscalConflictException(
                $"El RIF de la máquina fiscal ({s1.RifNormalizado}) no coincide con el RIF esperado ({esperadoNorm}).");
        }

        return s1;
    }

    private async Task EnviarCabeceraClienteAsync(string? rifCliente, string? nombreCliente, List<string>? lineasInfo, CancellationToken ct)
    {
        var rifLimpio = TfhkaProtocol.NormalizarRif(rifCliente);
        if (string.IsNullOrWhiteSpace(rifLimpio))
            throw new FiscalValidationException("El RIF/Cédula del cliente es obligatorio.");

        var nombreLimpio = TfhkaProtocol.SanitizarTexto(nombreCliente, _options.AnchoMaximoLinea);
        if (string.IsNullOrWhiteSpace(nombreLimpio))
            throw new FiscalValidationException("La razón social/nombre del cliente es obligatorio.");

        await EnviarComandoInternoAsync($"iR*{rifLimpio}", ct);
        await EnviarComandoInternoAsync($"iS*{nombreLimpio}", ct);

        if (lineasInfo != null)
        {
            int max = Math.Min(10, lineasInfo.Count);
            for (int i = 0; i < max; i++)
            {
                var txt = TfhkaProtocol.SanitizarTexto(lineasInfo[i], _options.AnchoMaximoLinea);
                if (!string.IsNullOrEmpty(txt))
                    await EnviarComandoInternoAsync($"i{i:00}{txt}", ct);
            }
        }
    }

    private async Task<(EstadoS2 S2, decimal IgtfCobradoBs)> EnviarPagosYCerrarAsync(List<PagoFiscalDto> pagosSolicitados, CancellationToken ct)
    {
        var pagosNorm = pagosSolicitados.Select(p =>
        {
            var codigo = ResolverCodigoMedioPago(p.MedioPago);
            return new { p.MedioPago, Codigo = codigo, p.MontoBs, EsDivisaIgtf = EsMedioDivisaIgtf(codigo) };
        }).ToList();

        var s2Inicial = await ConsultarS2InternoAsync(ct);

        if (pagosNorm.Count == 1 && (!pagosNorm[0].MontoBs.HasValue || pagosNorm[0].MontoBs.GetValueOrDefault() >= s2Inicial.TotalConIvaBs - 0.01m))
        {
            var unico = pagosNorm[0];
            await EnviarPagoCierreOConVueltoAsync(unico.Codigo, unico.MontoBs, s2Inicial.TotalConIvaBs, ct);
            var igtf = unico.EsDivisaIgtf
                ? Math.Round(s2Inicial.TotalConIvaBs * 0.03m, 2, MidpointRounding.AwayFromZero)
                : 0m;
            return (s2Inicial, igtf);
        }

        // Pagos mixtos/parciales: Bs primero (< 20), divisas IGTF (20..24) después
        var ordenados = pagosNorm
            .OrderBy(p => p.EsDivisaIgtf ? 1 : 0)
            .ToList();

        decimal totalDivisaBs = 0m;
        decimal abonadoBs = 0m;

        for (int i = 0; i < ordenados.Count; i++)
        {
            var pago = ordenados[i];
            bool esUltimo = i == ordenados.Count - 1;

            if (!esUltimo)
            {
                if (!pago.MontoBs.HasValue || pago.MontoBs.Value <= 0m)
                    throw new FiscalValidationException($"El pago parcial '{pago.MedioPago}' requiere un MontoBs mayor a cero.");

                var monto = Math.Round(pago.MontoBs.Value, 2, MidpointRounding.AwayFromZero);
                await EnviarComandoInternoAsync(TfhkaProtocol.FormatearPagoParcial(pago.Codigo, monto), ct);
                abonadoBs += monto;
                if (pago.EsDivisaIgtf) totalDivisaBs += monto;
            }
            else
            {
                // Verifica saldo remanente e IGTF vía S2 antes del último pago para evitar descuadres por redondeo
                var s2Remanente = await ConsultarS2InternoAsync(ct);
                var saldoPendiente = Math.Max(0m, s2Remanente.TotalConIvaBs - abonadoBs);

                if (pago.EsDivisaIgtf)
                {
                    var baseDivisa = pago.MontoBs.HasValue && pago.MontoBs.Value > 0m
                        ? Math.Min(Math.Round(pago.MontoBs.Value, 2, MidpointRounding.AwayFromZero), saldoPendiente > 0m ? saldoPendiente + 0.05m : pago.MontoBs.Value)
                        : saldoPendiente;
                    totalDivisaBs += Math.Min(baseDivisa, saldoPendiente);
                    await EnviarComandoInternoAsync(TfhkaProtocol.FormatearPagoTotal(pago.Codigo), ct);
                }
                else
                {
                    await EnviarPagoCierreOConVueltoAsync(pago.Codigo, pago.MontoBs, saldoPendiente, ct);
                }
            }
        }

        var igtfTotal = Math.Round(totalDivisaBs * 0.03m, 2, MidpointRounding.AwayFromZero);
        return (s2Inicial, igtfTotal);
    }

    private async Task EnviarPagoCierreOConVueltoAsync(string codigo, decimal? montoEntregadoBs, decimal saldoPendienteBs, CancellationToken ct)
    {
        // En efectivo Bs (01), si el monto recibido supera al total (> +0.02 Bs de tolerancia),
        // enviamos comando parcial con monto (201 + 12 dígitos) para reflejar recibido y vuelto en el ticket.
        // Si el equipo HKA80 rechaza 201 (NAK) o deja el documento abierto, caemos automáticamente a pago total (101).
        if (codigo == "01"
            && montoEntregadoBs.HasValue
            && saldoPendienteBs > 0m
            && montoEntregadoBs.Value > saldoPendienteBs + 0.02m)
        {
            var montoRedondeado = Math.Round(montoEntregadoBs.Value, 2, MidpointRounding.AwayFromZero);
            try
            {
                await EnviarComandoInternoAsync(TfhkaProtocol.FormatearPagoParcial(codigo, montoRedondeado), ct);
                if (!_options.DryRun)
                {
                    var enq = await ConsultarEnqInternoAsync(ct);
                    if (enq.DocumentoAbierto)
                        await EnviarComandoInternoAsync(TfhkaProtocol.FormatearPagoTotal(codigo), ct);
                }
                return;
            }
            catch (FiscalProtocolException)
            {
                await EnviarComandoInternoAsync(TfhkaProtocol.FormatearPagoTotal(codigo), ct);
                return;
            }
        }

        await EnviarComandoInternoAsync(TfhkaProtocol.FormatearPagoTotal(codigo), ct);
    }

    public string ResolverCodigoMedioPago(string? medioPago)
    {
        if (string.IsNullOrWhiteSpace(medioPago))
            throw new FiscalValidationException("Debe indicar el medio de pago.");

        var clave = medioPago.Trim().ToUpperInvariant();

        // Construir candidatos tolerantes (_VES <-> _BS y sin sufijo de moneda)
        var candidatos = new List<string>(5) { clave };
        if (clave.EndsWith("_VES", StringComparison.Ordinal))
        {
            var raiz = clave[..^4];
            candidatos.Add($"{raiz}_BS");
            candidatos.Add(raiz);
        }
        else if (clave.EndsWith("_BS", StringComparison.Ordinal))
        {
            var raiz = clave[..^3];
            candidatos.Add($"{raiz}_VES");
            candidatos.Add(raiz);
        }
        else
        {
            candidatos.Add($"{clave}_VES");
            candidatos.Add($"{clave}_BS");
        }

        if (clave is "PUNTO_VENTA" or "PUNTO_BDV" or "PUNTO_BANCAMIGA")
            candidatos.Add("TARJETA_DEBITO");
        else if (clave == "TARJETA_DEBITO")
            candidatos.Add("PUNTO_VENTA");

        foreach (var cand in candidatos)
        {
            if (TryLookupMapaMedioPago(cand, out var mapped) && !string.IsNullOrWhiteSpace(mapped))
            {
                var codeNorm = mapped.Trim().PadLeft(2, '0');
                if (codeNorm == "07")
                    throw new FiscalValidationException("El medio fiscal '07' (Divisas sin (*)) no está permitido para IGTF 3 %; use códigos '20'–'24'.");
                return codeNorm;
            }
        }

        // Permitir código numérico directo si es válido (01..24), bloqueando 07 explícitamente
        if (clave.Length <= 2 && clave.All(char.IsDigit))
        {
            var code = clave.PadLeft(2, '0');
            if (code == "07")
                throw new FiscalValidationException("El medio fiscal '07' (Divisas sin (*)) no está permitido; use '20'–'24' (*).");
            return code;
        }

        // Respaldo canónico para claves estándar del ERP si appsettings.json tiene mapa parcial
        var fallbackCanonico = clave switch
        {
            "EFECTIVO_BS" or "EFECTIVO_VES" => "01",
            "CHEQUE" => "02",
            "TARJETA_DEBITO" or "PUNTO_VENTA" or "PUNTO_BDV" or "PUNTO_BANCAMIGA" => "03",
            "TARJETA_CREDITO" => "04",
            "BIOPAGO" => "05",
            "CREDITO" => "06",
            "TRANSFERENCIA" or "TRANSFERENCIA_VES" or "TRANSFERENCIA_BS" or "PAGO_MOVIL" or "PAGO_MOVIL_VES" or "PAGO_MOVIL_BS" => "09",
            "DESCUENTO" => "10",
            "CASHEA" => "11",
            "EFECTIVO_USD" => "20",
            "ZELLE" => "21",
            "DIVISA_3" => "22",
            "DIVISA_4" => "23",
            "DIVISA_5" => "24",
            _ => null
        };
        if (fallbackCanonico != null)
            return fallbackCanonico;

        throw new FiscalValidationException($"Medio de pago '{medioPago}' no configurado en MapaMediosPago.");
    }

    private bool TryLookupMapaMedioPago(string clave, out string? codigo)
    {
        if (_options.MapaMediosPago.TryGetValue(clave, out codigo))
            return true;

        foreach (var kv in _options.MapaMediosPago)
        {
            if (string.Equals(kv.Key?.Trim(), clave, StringComparison.OrdinalIgnoreCase))
            {
                codigo = kv.Value;
                return true;
            }
        }
        codigo = null;
        return false;
    }

    private static bool EsMedioDivisaIgtf(string codigo2Dig)
        => codigo2Dig is "20" or "21" or "22" or "23" or "24";

    // -------------------------------------------------------------------------
    // TRANSPORTE SERIE BAJO NIVEL (ACK/NAK + ENQ + DRY-RUN)
    // -------------------------------------------------------------------------
    private ITfhkaSerialTransport AsegurarPuertoAbierto()
    {
        if (_transport == null)
            _transport = _transportFactory(_options);
        if (!_transport.IsOpen)
            _transport.Open();
        return _transport;
    }

    private async Task<EnqEstado> ConsultarEnqInternoAsync(CancellationToken ct)
    {
        if (_options.DryRun)
        {
            byte st = _simDocAbierto ? (byte)0x61 : (_simDocNoFiscalAbierto ? (byte)0x62 : (byte)0x60);
            return TfhkaProtocol.ParsearEnq(st, 0x40);
        }

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var port = AsegurarPuertoAbierto();
            return ConsultarEnqSincrono(port, _options.ComandoTimeoutMs);
        }, ct);
    }

    private async Task<EstadoS1> ConsultarS1InternoAsync(CancellationToken ct)
    {
        if (_options.DryRun)
        {
            var ahora = DateTime.Now;
            var rifNorm = TfhkaProtocol.NormalizarRif(_options.RifEsperado);
            var rifConGuion = rifNorm.Length == 10 ? $"{rifNorm[0]}-{rifNorm[1..]}" : _options.RifEsperado;
            return new EstadoS1
            {
                Cajero = "01",
                VentasDiariasTotalesBs = _simVentasDiariasBs,
                UltimaFactura = _simUltimaFactura.ToString("00000000", CultureInfo.InvariantCulture),
                FacturasHoy = _simFacturasHoy,
                UltimaND = _simUltimaNd.ToString("00000000", CultureInfo.InvariantCulture),
                NotasDebitoHoy = _simNotasDebitoHoy,
                UltimaNC = _simUltimaNc.ToString("00000000", CultureInfo.InvariantCulture),
                NotasCreditoHoy = _simNotasCreditoHoy,
                UltimoNoFiscal = _simUltimoNoFiscal.ToString("00000000", CultureInfo.InvariantCulture),
                NoFiscalesHoy = _simNoFiscalesHoy,
                ContadorReportesAuditoria = 1,
                UltimoZ = _simUltimoZ,
                Rif = rifConGuion,
                RifNormalizado = rifNorm,
                Serial = _options.SerialEsperado,
                HoraEquipo = ahora.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                FechaEquipo = ahora.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            };
        }

        var raw = await ConsultarTramaInternoAsync("S1", ct);
        return TfhkaProtocol.ParsearS1(raw);
    }

    private async Task<EstadoS2> ConsultarS2InternoAsync(CancellationToken ct)
    {
        if (_options.DryRun)
        {
            var totalConIva = Math.Round(_simDocSubtotalBaseBs + _simDocIvaBs, 2, MidpointRounding.AwayFromZero);
            var totalIgtf = Math.Round(totalConIva * 1.03m, 2, MidpointRounding.AwayFromZero);
            return new EstadoS2
            {
                SubtotalBaseBs = _simDocSubtotalBaseBs,
                IvaBs = _simDocIvaBs,
                TotalConIvaBs = totalConIva,
                TotalConIgtfProyectadoBs = totalIgtf,
                EstadoCondicion = _simDocAbierto ? "1" : "0",
                CantidadItems = _simDocItems,
                CantidadPagos = _simDocPagos
            };
        }

        var raw = await ConsultarTramaInternoAsync("S2", ct);
        return TfhkaProtocol.ParsearS2(raw);
    }

    private async Task<EstadoS3> ConsultarS3InternoAsync(CancellationToken ct)
    {
        if (_options.DryRun)
        {
            string flags = new('0', 128);
            return TfhkaProtocol.ParsearS3(
                System.Text.Encoding.ASCII.GetBytes($"S321600\n20800\n23100\n{flags}\n"));
        }

        var raw = await ConsultarTramaInternoAsync("S3", ct);
        return TfhkaProtocol.ParsearS3(raw);
    }

    private async Task EnviarComandoInternoAsync(string comando, CancellationToken ct)
    {
        if (_options.DryRun)
        {
            SimularComandoDryRun(comando);
            return;
        }

        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var port = AsegurarPuertoAbierto();
            var trama = TfhkaProtocol.ConstruirTrama(comando);
            port.DiscardInBuffer();
            port.Write(trama, 0, trama.Length);

            int resp;
            try
            {
                resp = port.ReadByte(_options.ComandoTimeoutMs);
            }
            catch (TimeoutException)
            {
                EnqEstado? enqTimeout = null;
                try { enqTimeout = ConsultarEnqSincrono(port); } catch { /* best-effort */ }
                throw new FiscalProtocolException(
                    $"Timeout esperando ACK/NAK para comando '{comando}'. Estado impresora: {enqTimeout?.DescripcionEstado ?? "desconocido"} ({enqTimeout?.ErrorHex ?? "N/A"}).",
                    enqTimeout);
            }

            if (resp == TfhkaProtocol.ACK)
                return;

            if (resp == TfhkaProtocol.NAK)
            {
                EnqEstado? enqNak = null;
                try { enqNak = ConsultarEnqSincrono(port); } catch { /* best-effort */ }
                throw new FiscalProtocolException(
                    $"Impresora rechazó (NAK 0x15) el comando '{comando}'. Estado: {enqNak?.StatusHex ?? "N/A"} ({enqNak?.DescripcionEstado}), Error: {enqNak?.ErrorHex ?? "N/A"} ({enqNak?.DescripcionError}).",
                    enqNak);
            }

            throw new FiscalProtocolException($"Respuesta inesperada (0x{resp:X2}) tras comando '{comando}'.");
        }, ct);
    }

    private async Task<byte[]> ConsultarTramaInternoAsync(string comando, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var port = AsegurarPuertoAbierto();
            return ConsultarTramaSincrona(port, comando, _options.ComandoTimeoutMs);
        }, ct);
    }

    private byte[] ConsultarTramaSincrona(ITfhkaSerialTransport port, string comando, int timeoutMs)
    {
        var trama = TfhkaProtocol.ConstruirTrama(comando);
        port.DiscardInBuffer();
        port.Write(trama, 0, trama.Length);

        int first = port.ReadByte(timeoutMs);
        if (first == TfhkaProtocol.ACK)
            first = port.ReadByte(timeoutMs);

        if (first == TfhkaProtocol.NAK)
        {
            EnqEstado? enqNak = null;
            try { enqNak = ConsultarEnqSincrono(port, timeoutMs); } catch { /* best-effort */ }
            throw new FiscalProtocolException(
                $"Impresora rechazó consulta '{comando}' (NAK). Error: {enqNak?.ErrorHex} ({enqNak?.DescripcionError}).",
                enqNak);
        }

        if (first != TfhkaProtocol.STX)
            throw new FiscalProtocolException($"Se esperaba STX (0x02) en respuesta a '{comando}', se recibió 0x{first:X2}.");

        var buf = new List<byte>(256) { (byte)first };
        while (true)
        {
            int b = port.ReadByte(timeoutMs);
            if (b < 0) throw new FiscalProtocolException($"Stream cerrado leyendo respuesta a '{comando}'.");
            buf.Add((byte)b);
            if (b == TfhkaProtocol.ETX)
            {
                int lrc = port.ReadByte(timeoutMs);
                if (lrc < 0) throw new FiscalProtocolException($"Faltó LRC al final de '{comando}'.");
                buf.Add((byte)lrc);
                break;
            }
            if (buf.Count > 2048)
                throw new FiscalProtocolException($"Respuesta a '{comando}' excedió el tamaño máximo.");
        }

        var bytes = buf.ToArray();
        if (!TfhkaProtocol.IntentarExtraerPayload(bytes, out _))
            throw new FiscalProtocolException($"LRC inválido en respuesta de '{comando}'.");

        return bytes;
    }

    private EnqEstado ConsultarEnqSincrono(ITfhkaSerialTransport port, int? timeoutMs = null)
    {
        int to = timeoutMs ?? _options.ComandoTimeoutMs;
        port.DiscardInBuffer();
        port.Write([TfhkaProtocol.ENQ], 0, 1);
        int first = port.ReadByte(to);
        if (first < 0)
            throw new FiscalProtocolException("Timeout esperando respuesta a ENQ (0x05).");

        if (first == TfhkaProtocol.STX)
        {
            var buf = new List<byte>(5) { (byte)first };
            while (true)
            {
                int b = port.ReadByte(to);
                if (b < 0) throw new FiscalProtocolException("Timeout leyendo trama ENQ.");
                buf.Add((byte)b);
                if (b == TfhkaProtocol.ETX)
                {
                    int lrc = port.ReadByte(to);
                    if (lrc < 0) throw new FiscalProtocolException("Timeout leyendo LRC de ENQ.");
                    buf.Add((byte)lrc);
                    break;
                }
                if (buf.Count > 16)
                    throw new FiscalProtocolException("Trama ENQ excedió longitud máxima esperada.");
            }
            if (!TfhkaProtocol.IntentarExtraerPayload(buf.ToArray(), out var p) || p.Length < 2)
                throw new FiscalProtocolException("Error de LRC o formato en respuesta ENQ.");
            return TfhkaProtocol.ParsearEnq(p[0], p[1]);
        }
        int second = port.ReadByte(to);
        if (second < 0)
            throw new FiscalProtocolException("Respuesta ENQ incompleta.");
        return TfhkaProtocol.ParsearEnq((byte)first, (byte)second);
    }

    private async Task EsperarReposoAsync(CancellationToken ct)
    {
        if (_options.DryRun) return;

        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(1000, _options.EsperaLargaTimeoutMs));
        while (DateTime.UtcNow < deadline)
        {
            var enq = await ConsultarEnqInternoAsync(ct);
            if (enq.HayError)
                throw new FiscalProtocolException($"Error durante operación fiscal ({enq.ErrorHex}): {enq.DescripcionError}.", enq);

            if (!enq.ImpresoraOcupada && enq.EnEspera)
                return;

            await Task.Delay(Math.Clamp(_options.EsperaLargaPollMs, 250, 400), ct);
        }

        throw new FiscalProtocolException("Timeout esperando que la impresora fiscal regrese a modo reposo (ENQ).");
    }

    private async Task IntentarAnularSiDocumentoAbiertoAsync(CancellationToken ct)
    {
        try
        {
            var enq = await ConsultarEnqInternoAsync(ct);
            if (enq.DocumentoAbierto)
            {
                await EnviarComandoInternoAsync("7", ct);
                await EsperarReposoAsync(ct);
            }
        }
        catch
        {
            // Recuperación best-effort: no ocultar excepción original
        }
    }

    private void SimularComandoDryRun(string comando)
    {
        if (comando == "7")
        {
            _simDocAbierto = false;
            _simDocSubtotalBaseBs = 0m;
            _simDocIvaBs = 0m;
            _simDocItems = 0;
            _simDocPagos = 0;
            _simDocPagadoBs = 0m;
            return;
        }
        if (comando.StartsWith("iF*", StringComparison.Ordinal))
        {
            _simDocAbierto = true;
            _simDocSubtotalBaseBs = 0m;
            _simDocIvaBs = 0m;
            _simDocItems = 0;
            _simDocPagos = 0;
            _simDocPagadoBs = 0m;
            return;
        }
        if (comando.StartsWith("iR*", StringComparison.Ordinal))
        {
            _simDocAbierto = true;
            return;
        }
        if (comando.Length >= 19 && comando[0] is ' ' or '!' or '"' or '#')
        {
            AcumularItemSimulado(comando[1..], comando[0] switch { '!' => 0.16m, '"' => 0.08m, '#' => 0.31m, _ => 0m });
            return;
        }
        if (comando.Length >= 20 && (comando.StartsWith("d") || comando.StartsWith("`")) && comando[1] is '0' or '1' or '2' or '3')
        {
            decimal tasa = comando[1] switch { '1' => 0.16m, '2' => 0.08m, '3' => 0.31m, _ => 0m };
            AcumularItemSimulado(comando[2..], tasa, esNc: comando[0] == 'd', esNd: comando[0] == '`');
            return;
        }
        if (comando.StartsWith("1") && comando.Length == 3)
        {
            _simDocPagos++;
            CerrarDocSimulado();
            return;
        }
        if (comando.StartsWith("2") && comando.Length == 15)
        {
            _simDocPagos++;
            if (long.TryParse(comando[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var cent))
                _simDocPagadoBs += cent / 100m;
            var total = _simDocSubtotalBaseBs + _simDocIvaBs;
            if (_simDocPagadoBs >= total - 0.01m)
                CerrarDocSimulado();
            return;
        }
        if (comando == "I0Z")
        {
            _simUltimoZ++;
            _simFacturasHoy = 0;
            _simNotasCreditoHoy = 0;
            _simNotasDebitoHoy = 0;
            _simNoFiscalesHoy = 0;
            _simVentasDiariasBs = 0m;
            return;
        }
        if (comando.StartsWith("800", StringComparison.Ordinal))
        {
            _simDocNoFiscalAbierto = true;
            return;
        }
        if (comando.StartsWith("810", StringComparison.Ordinal))
        {
            _simDocNoFiscalAbierto = false;
            _simUltimoNoFiscal++;
            _simNoFiscalesHoy++;
        }
    }

    private string _simTipoDocActual = "01";

    private void AcumularItemSimulado(string resto, decimal tasa, bool esNc = false, bool esNd = false)
    {
        _simDocAbierto = true;
        _simTipoDocActual = esNc ? "03" : (esNd ? "02" : "01");
        if (resto.Length < 18) return;
        decimal precio = long.Parse(resto[..10], CultureInfo.InvariantCulture) / 100m;
        decimal cant = long.Parse(resto[10..18], CultureInfo.InvariantCulture) / 1000m;
        decimal baseLinea = Math.Round(precio * cant, 2, MidpointRounding.AwayFromZero);
        decimal ivaLinea = Math.Round(baseLinea * tasa, 2, MidpointRounding.AwayFromZero);
        _simDocSubtotalBaseBs += baseLinea;
        _simDocIvaBs += ivaLinea;
        _simDocItems++;
    }

    private void CerrarDocSimulado()
    {
        decimal total = _simDocSubtotalBaseBs + _simDocIvaBs;
        if (_simTipoDocActual == "03")
        {
            _simUltimaNc++;
            _simNotasCreditoHoy++;
            _simVentasDiariasBs = Math.Max(0m, _simVentasDiariasBs - total);
        }
        else if (_simTipoDocActual == "02")
        {
            _simUltimaNd++;
            _simNotasDebitoHoy++;
            _simVentasDiariasBs += total;
        }
        else
        {
            _simUltimaFactura++;
            _simFacturasHoy++;
            _simVentasDiariasBs += total;
        }

        _simDocAbierto = false;
        _simDocSubtotalBaseBs = 0m;
        _simDocIvaBs = 0m;
        _simDocItems = 0;
        _simDocPagos = 0;
        _simDocPagadoBs = 0m;
        _simTipoDocActual = "01";
    }

    public void Dispose()
    {
        _transport?.Dispose();
        _lock.Dispose();
    }
}
