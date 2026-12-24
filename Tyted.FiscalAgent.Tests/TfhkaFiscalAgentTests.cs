using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Tyted.FiscalAgent.Controllers;
using Tyted.FiscalAgent.Models;
using Tyted.FiscalAgent.Services;

namespace Tyted.FiscalAgent.Tests;

public class TfhkaFiscalAgentTests
{
    private static readonly JsonSerializerOptions JsonCamel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed class MockSerialTransport : ITfhkaSerialTransport
    {
        private readonly Queue<byte> _rx = new();
        public List<byte[]> TxFrames { get; } = [];
        public bool IsOpen { get; private set; }

        public void EnqueueBytes(params byte[] bytes)
        {
            foreach (var b in bytes) _rx.Enqueue(b);
        }

        public void Open() => IsOpen = true;
        public void Close() => IsOpen = false;
        public void DiscardInBuffer() { }

        public void Write(byte[] buffer, int offset, int count)
        {
            var copy = new byte[count];
            Buffer.BlockCopy(buffer, offset, copy, 0, count);
            TxFrames.Add(copy);
        }

        public int ReadByte(int timeoutMs)
            => _rx.Count > 0 ? _rx.Dequeue() : throw new TimeoutException("Mock RX vacío.");

        public void Dispose() => IsOpen = false;
    }

    private static byte[] ConstruirRespuestaReal(string payloadAscii)
    {
        var body = Encoding.ASCII.GetBytes(payloadAscii);
        var frame = new byte[body.Length + 3];
        frame[0] = TfhkaProtocol.STX;
        Buffer.BlockCopy(body, 0, frame, 1, body.Length);
        frame[^2] = TfhkaProtocol.ETX;
        frame[^1] = TfhkaProtocol.CalcularLrc(frame.AsSpan(1, body.Length + 1));
        return frame;
    }

    // -------------------------------------------------------------------------
    // 1. CÁLCULO EXACTO DE TRAMA Y LRC (S1 -> 0x61, D -> 0x47, S2 -> 0x5C, S3 -> 0x5C)
    // -------------------------------------------------------------------------
    [Fact]
    public void CalcularTramaYLrc_ComandosYCapturasReales_CoincideByteAByte()
    {
        var tramaS1 = TfhkaProtocol.ConstruirTrama("S1");
        Assert.Equal([0x02, (byte)'S', (byte)'1', 0x03, 0x61], tramaS1);

        var tramaD = TfhkaProtocol.ConstruirTrama("D");
        Assert.Equal([0x02, (byte)'D', 0x03, 0x47], tramaD);

        var tramaS2Real = ConstruirRespuestaReal(
            "S2 0000000010000\n 0000000001600\n 0000000011948\n0\n 0000000011600\n0000\n000001\n");
        Assert.Equal(0x5C, tramaS2Real[^1]);
        Assert.True(TfhkaProtocol.IntentarExtraerPayload(tramaS2Real, out _));

        var tramaS3Real = ConstruirRespuestaReal(
            $"S321600\n20800\n23100\n{new string('0', 128)}\n");
        Assert.Equal(0x5C, tramaS3Real[^1]);
        Assert.True(TfhkaProtocol.IntentarExtraerPayload(tramaS3Real, out _));
    }

    // -------------------------------------------------------------------------
    // 2. PARSERS DE CAPTURAS REALES S1 (133 bytes), S2 Y S3
    // -------------------------------------------------------------------------
    [Fact]
    public void Parsers_CapturasRealesS1S2S3_DecodificanExactamente()
    {
        var s1Trama = ConstruirRespuestaReal(
            "S101\n00000000000125000\n00002760\n00005\n00000003\n00000\n00000014\n00001\n00000042\n00002\n0001\n0709\nJ-095186938\nZ7C7016811\n143025\n241226\n");
        Assert.Equal(133, s1Trama.Length);

        var s1 = TfhkaProtocol.ParsearS1(s1Trama);
        Assert.Equal("01", s1.Cajero);
        Assert.Equal(1250.00m, s1.VentasDiariasTotalesBs);
        Assert.Equal("00002760", s1.UltimaFactura);
        Assert.Equal(5, s1.FacturasHoy);
        Assert.Equal(709, s1.UltimoZ);
        Assert.Equal("J-095186938", s1.Rif);
        Assert.Equal("J095186938", s1.RifNormalizado);
        Assert.Equal("Z7C7016811", s1.Serial);
        Assert.Equal("14:30:25", s1.HoraEquipo);
        Assert.Equal("24/12/2026", s1.FechaEquipo);

        var s2Trama = ConstruirRespuestaReal(
            "S2 0000000010000\n 0000000001600\n 0000000011948\n0\n 0000000011600\n0000\n000001\n");
        var s2 = TfhkaProtocol.ParsearS2(s2Trama);
        Assert.Equal(100.00m, s2.SubtotalBaseBs);
        Assert.Equal(16.00m, s2.IvaBs);
        Assert.Equal(119.48m, s2.TotalConIgtfProyectadoBs);
        Assert.Equal(116.00m, s2.TotalConIvaBs);
        Assert.Equal(0, s2.CantidadPagos);
        Assert.Equal(1, s2.CantidadItems);

        var s3Trama = ConstruirRespuestaReal($"S321600\n20800\n23100\n{new string('0', 128)}\n");
        var s3 = TfhkaProtocol.ParsearS3(s3Trama);
        Assert.Equal(16.00m, s3.Tasa1.Porcentaje);
        Assert.False(s3.Tasa1.PrecioIncluyeIva);
        Assert.Equal(8.00m, s3.Tasa2.Porcentaje);
        Assert.Equal(31.00m, s3.Tasa3.Porcentaje);
        Assert.Equal(128, s3.FlagsRaw.Length);
        Assert.Equal("00", s3.Flag21);
        Assert.Equal("00", s3.Flag50);
    }

    // -------------------------------------------------------------------------
    // 3. FORMATEO DE RENGLÓN FLAG 21 = 00 SIN IVA
    // -------------------------------------------------------------------------
    [Fact]
    public void FormatearComandoRenglon_Flag21Cero_SinIva_FormatoExacto()
    {
        var cmd = TfhkaProtocol.FormatearComandoRenglon(
            "01",
            new RenglonFiscalDto
            {
                Descripcion = "CONSULTA ESPECIALISTA",
                Cantidad = 1.000m,
                PrecioUnitarioBs = 100.00m,
                AlicuotaIva = 16m
            },
            defaultPrecioIncluyeIva: false,
            anchoMaximoLinea: 36);

        Assert.Equal("!000001000000001000CONSULTA ESPECIALISTA", cmd);
    }

    // -------------------------------------------------------------------------
    // 4. SANITIZACIÓN DE TEXTOS (TILDES, Ñ Y LONGITUD MÁXIMA)
    // -------------------------------------------------------------------------
    [Fact]
    public void SanitizarTexto_RemueveTildesNYCaracteresDeControl_YTruncaA36()
    {
        var limpio = TfhkaProtocol.SanitizarTexto(
            "Clínica Quirúrgica Peña & Muñoz C.A.\t\n— Servicio Extra Largo",
            36);

        Assert.True(limpio.Length <= 36);
        Assert.StartsWith("Clinica Quirurgica Pena & Munoz C.A.", limpio);
        Assert.All(limpio, ch => Assert.InRange(ch, (char)32, (char)126));
    }

    // -------------------------------------------------------------------------
    // 5. GUARDIA RIF BLOQUEA FACTURACIÓN CON 409 CONFLICT
    // -------------------------------------------------------------------------
    [Fact]
    public async Task EmitirFactura_RifNoCoincideConS1_Retorna409ConflictYNoImprime()
    {
        var mockPort = new MockSerialTransport();
        // Respuesta ENQ limpia: [STX, 0x60, 0x40, ETX, LRC]
        byte lrcEnq = TfhkaProtocol.CalcularLrc([0x60, 0x40, 0x03]);
        mockPort.EnqueueBytes(TfhkaProtocol.STX, 0x60, 0x40, TfhkaProtocol.ETX, lrcEnq);

        // Respuesta S1 con RIF distinto al solicitado
        var s1OtraEmpresa = ConstruirRespuestaReal(
            "S101\n00000000000000000\n00000010\n00000\n00000000\n00000\n00000000\n00000\n00000000\n00000\n0000\n0001\nJ-300000001\nZ7C7016811\n100000\n241226\n");
        mockPort.EnqueueBytes(s1OtraEmpresa);

        var opts = Options.Create(new FiscalPrinterOptions
        {
            DryRun = false,
            RifEsperado = "J095186938"
        });
        using var client = new TfhkaSerialClient(opts, _ => mockPort);
        var controller = new FiscalController(client);

        var action = await controller.EmitirFactura(new FacturaFiscalRequest
        {
            RifEmpresaEsperado = "J095186938",
            ClienteRif = "V12345678",
            ClienteNombre = "JUAN PEREZ",
            Items = [new RenglonFiscalDto { Descripcion = "ITEM", Cantidad = 1, PrecioUnitarioBs = 10, AlicuotaIva = 0 }],
            Pagos = [new PagoFiscalDto { MedioPago = "EFECTIVO_BS" }]
        }, CancellationToken.None);

        var conflict = Assert.IsType<ConflictObjectResult>(action);
        Assert.Equal(409, conflict.StatusCode);
        // Solo envió ENQ y S1; jamás envió iR* ni renglones
        Assert.Equal(2, mockPort.TxFrames.Count);
    }

    // -------------------------------------------------------------------------
    // 6. FLUJO DRYRUN: TRUE DE FACTURA Y NOTA DE CRÉDITO
    // -------------------------------------------------------------------------
    [Fact]
    public async Task DryRun_FacturaYNotaCredito_RetornanCorrelativosYMontosCorrectos()
    {
        var opts = Options.Create(new FiscalPrinterOptions
        {
            DryRun = true,
            RifEsperado = "J095186938",
            SerialEsperado = "Z7C7016811",
            PrecioIncluyeIva = false
        });
        using var client = new TfhkaSerialClient(opts);
        var controller = new FiscalController(client);

        // 1) Factura mixta (Bs + Divisa IGTF)
        var resFac = await controller.EmitirFactura(new FacturaFiscalRequest
        {
            ClienteRif = "V-15222333",
            ClienteNombre = "MARÍA RODRÍGUEZ",
            LineasInformativas = ["Tasa BCV: 50.00 Bs/$", "Ref USD: 4.00"],
            Items =
            [
                new RenglonFiscalDto { Descripcion = "CONSULTA MEDICA", Cantidad = 1m, PrecioUnitarioBs = 100.00m, AlicuotaIva = 0m },
                new RenglonFiscalDto { Descripcion = "INSUMOS CLINICOS", Cantidad = 1m, PrecioUnitarioBs = 100.00m, AlicuotaIva = 16m }
            ],
            Pagos =
            [
                new PagoFiscalDto { MedioPago = "TARJETA_DEBITO", MontoBs = 116.00m },
                new PagoFiscalDto { MedioPago = "EFECTIVO_USD", MontoBs = 100.00m }
            ]
        }, CancellationToken.None);

        var okFac = Assert.IsType<OkObjectResult>(resFac);
        var jsonFac = JsonDocument.Parse(JsonSerializer.Serialize(okFac.Value, JsonCamel)).RootElement;
        Assert.True(jsonFac.GetProperty("ok").GetBoolean());
        Assert.True(jsonFac.GetProperty("dryRun").GetBoolean());
        Assert.Equal("00002761", jsonFac.GetProperty("numeroFacturaFiscal").GetString());
        Assert.Equal("Z7C7016811", jsonFac.GetProperty("serialMaquina").GetString());
        Assert.Equal(200.00m, jsonFac.GetProperty("totalBaseBs").GetDecimal());
        Assert.Equal(16.00m, jsonFac.GetProperty("totalIvaBs").GetDecimal());
        Assert.Equal(216.00m, jsonFac.GetProperty("totalConIvaBs").GetDecimal());
        Assert.Equal(3.00m, jsonFac.GetProperty("igtfCobradoBs").GetDecimal());

        // 2) Nota de Crédito vinculada a la factura emitida
        var resNc = await controller.EmitirNotaCredito(new NotaAjusteFiscalRequest
        {
            FacturaAfectada = "00002761",
            FechaFacturaAfectada = "24-12-26",
            SerialFacturaAfectada = "Z7C7016811",
            ClienteRif = "V15222333",
            ClienteNombre = "MARIA RODRIGUEZ",
            Items = [new RenglonFiscalDto { Descripcion = "DEVOLUCION INSUMOS", Cantidad = 1m, PrecioUnitarioBs = 100.00m, AlicuotaIva = 16m }]
        }, CancellationToken.None);

        var okNc = Assert.IsType<OkObjectResult>(resNc);
        var jsonNc = JsonDocument.Parse(JsonSerializer.Serialize(okNc.Value, JsonCamel)).RootElement;
        Assert.True(jsonNc.GetProperty("ok").GetBoolean());
        Assert.Equal("00000015", jsonNc.GetProperty("numeroDocumentoFiscal").GetString());
        Assert.Equal(100.00m, jsonNc.GetProperty("totalBaseBs").GetDecimal());
        Assert.Equal(16.00m, jsonNc.GetProperty("totalIvaBs").GetDecimal());
    }

    // -------------------------------------------------------------------------
    // 7. PRIVATE NETWORK ACCESS (PNA) PREFLIGHT HEADER PARA EDGE / CHROME HTTPS
    // -------------------------------------------------------------------------
    [Fact]
    public void PnaMiddleware_PreflightPrivateNetwork_RespondeAllowPrivateNetworkTrue()
    {
        var ctxConPna = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        ctxConPna.Request.Method = "OPTIONS";
        ctxConPna.Request.Headers["Access-Control-Request-Private-Network"] = "true";

        PnaMiddleware.ApplyPrivateNetworkAccessHeaders(ctxConPna);
        Assert.Equal("true", ctxConPna.Response.Headers["Access-Control-Allow-Private-Network"].FirstOrDefault());

        var ctxSinPna = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        ctxSinPna.Request.Method = "GET";

        PnaMiddleware.ApplyPrivateNetworkAccessHeaders(ctxSinPna);
        Assert.False(ctxSinPna.Response.Headers.ContainsKey("Access-Control-Allow-Private-Network"));
    }

    // -------------------------------------------------------------------------
    // 8. AUTODETECCIÓN COM (DRYRUN + MOCK SERIAL), CONFIG EN VIVO Y /DIAGNOSTICO
    // -------------------------------------------------------------------------
    [Fact]
    public async Task AutodetectarCom_DryRunYMock_DetectaPuertoYActualizaAppSettings()
    {
        var tmpJson = Path.Combine(Path.GetTempPath(), $"tyted_fa_cfg_{Guid.NewGuid():N}.json");
        File.WriteAllText(tmpJson, """{ "Urls": "http://localhost:5180", "FiscalPrinter": { "PuertoCom": "COM1", "DryRun": true } }""");

        try
        {
            var optsDry = Options.Create(new FiscalPrinterOptions
            {
                DryRun = true,
                PuertoCom = "COM3",
                RifEsperado = "J095186938",
                SerialEsperado = "Z7C7016811"
            });
            using var clientDry = new TfhkaSerialClient(optsDry, appSettingsPath: tmpJson);
            var ctrlDry = new FiscalController(clientDry, optsDry);

            var resDry = Assert.IsType<OkObjectResult>(
                await ctrlDry.AutodetectarCom(new AutodetectarComRequest { AplicarSiEncuentra = true }, CancellationToken.None));
            var jsonDry = JsonDocument.Parse(JsonSerializer.Serialize(resDry.Value, JsonCamel)).RootElement;
            Assert.True(jsonDry.GetProperty("encontrado").GetBoolean());
            Assert.Equal("COM3", jsonDry.GetProperty("puertoCom").GetString());
            Assert.Equal("Z7C7016811", jsonDry.GetProperty("serial").GetString());

            // Ahora con transporte mock: COM1 falla, COM5 responde ENQ + S1
            var mockCom5 = new MockSerialTransport();
            mockCom5.EnqueueBytes(0x60, 0x40); // ENQ reposo
            mockCom5.EnqueueBytes(ConstruirRespuestaReal(
                "S101\n00000000000000000\n00002765\n00000\n00000003\n00000\n00000014\n00000\n00000042\n00000\n0001\n0711\nJ-095186938\nZ7C7016811\n101500\n241226\n"));

            var mockFail = new MockSerialTransport(); // Cola vacía -> TimeoutException al leer ENQ

            var optsReal = Options.Create(new FiscalPrinterOptions
            {
                DryRun = false,
                PuertoCom = "COM1",
                RifEsperado = "J095186938",
                SerialEsperado = "Z7C7016811"
            });

            using var clientMock = new TfhkaSerialClient(
                optsReal,
                transportFactory: o => o.PuertoCom == "COM5" ? mockCom5 : mockFail,
                portNamesProvider: () => ["COM1", "COM5"],
                appSettingsPath: tmpJson);
            var ctrlMock = new FiscalController(clientMock, optsReal);

            var puertosRes = Assert.IsType<OkObjectResult>(ctrlMock.GetPuertos());
            var jsonPuertos = JsonDocument.Parse(JsonSerializer.Serialize(puertosRes.Value, JsonCamel)).RootElement;
            Assert.Equal(2, jsonPuertos.GetProperty("puertos").GetArrayLength());

            var detectRes = Assert.IsType<OkObjectResult>(
                await ctrlMock.AutodetectarCom(new AutodetectarComRequest { AplicarSiEncuentra = true }, CancellationToken.None));
            var jsonDetect = JsonDocument.Parse(JsonSerializer.Serialize(detectRes.Value, JsonCamel)).RootElement;
            Assert.True(jsonDetect.GetProperty("encontrado").GetBoolean());
            Assert.Equal("COM5", jsonDetect.GetProperty("puertoCom").GetString());
            Assert.Equal("00002765", jsonDetect.GetProperty("ultimaFactura").GetString());

            var jsonPersistido = JsonDocument.Parse(File.ReadAllText(tmpJson)).RootElement;
            Assert.Equal("COM5", jsonPersistido.GetProperty("FiscalPrinter").GetProperty("PuertoCom").GetString());
            Assert.Equal("http://localhost:5180", jsonPersistido.GetProperty("Urls").GetString());
        }
        finally
        {
            if (File.Exists(tmpJson)) File.Delete(tmpJson);
        }
    }

    [Fact]
    public async Task ActualizarConfiguracion_ValidaOrigenPermitidoYPersisteEnArchivo()
    {
        var tmpJson = Path.Combine(Path.GetTempPath(), $"tyted_fa_upd_{Guid.NewGuid():N}.json");
        File.WriteAllText(tmpJson, """{ "Urls": "http://localhost:5180", "FiscalPrinter": { "PuertoCom": "COM3", "DryRun": false } }""");

        try
        {
            var opts = Options.Create(new FiscalPrinterOptions
            {
                DryRun = false,
                PuertoCom = "COM3",
                RifEsperado = "J095186938",
                OrigenesPermitidos = ["https://tyted.net"]
            });
            using var client = new TfhkaSerialClient(opts, appSettingsPath: tmpJson);
            var ctrl = new FiscalController(client, opts);

            // Origen no permitido -> 403
            var ctxMal = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            ctxMal.Request.Headers.Origin = "https://sitio-no-autorizado.example";
            ctrl.ControllerContext = new ControllerContext { HttpContext = ctxMal };

            var resForbidden = await ctrl.ActualizarConfiguracion(
                new ActualizarConfiguracionFiscalRequest { PuertoCom = "COM7" },
                CancellationToken.None);
            var obj403 = Assert.IsType<ObjectResult>(resForbidden);
            Assert.Equal(403, obj403.StatusCode);

            // Origen permitido -> 200 y persiste
            var ctxOk = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            ctxOk.Request.Headers.Origin = "https://tyted.net";
            ctrl.ControllerContext = new ControllerContext { HttpContext = ctxOk };

            var resOk = Assert.IsType<OkObjectResult>(
                await ctrl.ActualizarConfiguracion(new ActualizarConfiguracionFiscalRequest
                {
                    PuertoCom = "COM6",
                    RifEsperado = "J-50193407-0",
                    SerialEsperado = "Z7C7999999",
                    DryRun = true
                }, CancellationToken.None));

            var body = JsonDocument.Parse(JsonSerializer.Serialize(resOk.Value, JsonCamel)).RootElement;
            Assert.Equal("COM6", body.GetProperty("puertoCom").GetString());
            Assert.Equal("J501934070", body.GetProperty("rifEsperado").GetString());
            Assert.True(body.GetProperty("dryRun").GetBoolean());

            var fp = JsonDocument.Parse(File.ReadAllText(tmpJson)).RootElement.GetProperty("FiscalPrinter");
            Assert.Equal("COM6", fp.GetProperty("PuertoCom").GetString());
            Assert.Equal("J501934070", fp.GetProperty("RifEsperado").GetString());
            Assert.Equal("Z7C7999999", fp.GetProperty("SerialEsperado").GetString());
            Assert.True(fp.GetProperty("DryRun").GetBoolean());
        }
        finally
        {
            if (File.Exists(tmpJson)) File.Delete(tmpJson);
        }
    }

    [Fact]
    public void DiagnosticoController_RetornaHtmlConControlesDeSoporte()
    {
        var ctrl = new DiagnosticoController();
        var content = Assert.IsType<ContentResult>(ctrl.Index());
        Assert.Equal("text/html; charset=utf-8", content.ContentType);
        Assert.Contains("/api/fiscal/estado", content.Content);
        Assert.Contains("/api/fiscal/autodetectar-com", content.Content);
        Assert.Contains("/api/fiscal/anular-abierto", content.Content);
        Assert.Contains("Destrabar Documento Abierto (7)", content.Content);
    }

    // -------------------------------------------------------------------------
    // 9. MEDIOS DE PAGO ERP (_VES/_BS, PUNTO_VENTA) Y PAGO CON VUELTO EN HKA80
    // -------------------------------------------------------------------------
    [Fact]
    public async Task ResolverMediosPago_EfectivoVesYEquivalentes_ResuelvenCorrectamenteYBloquean07()
    {
        var opts = Options.Create(new FiscalPrinterOptions
        {
            DryRun = true,
            RifEsperado = "J095186938",
            SerialEsperado = "Z7C7016811",
            MapaMediosPago = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EFECTIVO_BS"] = "01",
                ["TARJETA_DEBITO"] = "03",
                ["TRANSFERENCIA"] = "09",
                ["EFECTIVO_USD"] = "07" // Simular mala configuración de 07
            }
        });
        using var client = new TfhkaSerialClient(opts);

        Assert.Equal("01", client.ResolverCodigoMedioPago("EFECTIVO_VES"));
        Assert.Equal("01", client.ResolverCodigoMedioPago("efectivo_ves"));
        Assert.Equal("01", client.ResolverCodigoMedioPago("EFECTIVO_BS"));
        Assert.Equal("03", client.ResolverCodigoMedioPago("PUNTO_VENTA"));
        Assert.Equal("09", client.ResolverCodigoMedioPago("TRANSFERENCIA_VES"));
        Assert.Equal("09", client.ResolverCodigoMedioPago("PAGO_MOVIL_VES"));
        Assert.Equal("05", client.ResolverCodigoMedioPago("BIOPAGO"));
        Assert.Equal("11", client.ResolverCodigoMedioPago("CASHEA"));

        Assert.Throws<FiscalValidationException>(() => client.ResolverCodigoMedioPago("EFECTIVO_USD"));
        Assert.Throws<FiscalValidationException>(() => client.ResolverCodigoMedioPago("07"));

        // Emisión completa en DryRun usando EFECTIVO_VES
        var controller = new FiscalController(client, opts);
        var resFac = await controller.EmitirFactura(new FacturaFiscalRequest
        {
            ClienteRif = "V-15222333",
            ClienteNombre = "MARIA RODRIGUEZ",
            Items = [new RenglonFiscalDto { Descripcion = "PRODUCTO", Cantidad = 1m, PrecioUnitarioBs = 949.00m, AlicuotaIva = 16m }],
            Pagos = [new PagoFiscalDto { MedioPago = "EFECTIVO_VES", MontoBs = 1100.84m }]
        }, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(resFac);
        var doc = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value, JsonCamel)).RootElement;
        Assert.True(doc.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task PagoUnicoEfectivoConVuelto_Envia201YManejaFallbackSiNak()
    {
        // Caso 1: HKA80 acepta comando 201000000120000 (vuelto sobre 1.100,81 Bs.)
        var mockOk = new MockSerialTransport();
        var s1Trama = ConstruirRespuestaReal(
            "S101\n00000000000110081\n00002760\n00005\n00000003\n00000\n00000014\n00001\n00000042\n00002\n0001\n0709\nJ-095186938\nZ7C7016811\n143025\n241226\n");
        var s2ConTotal = ConstruirRespuestaReal(
            "S2 0000000094897\n 0000000015184\n 0000000110081\n1\n 0000000110081\n0000\n000001\n");

        // Secuencia: ENQ reposo, S1 antes, iR, iS, renglón, S2 antes de pago, 201000000120000 -> ACK, ENQ cerrado, EsperarReposo ENQ, S1 despues
        mockOk.EnqueueBytes(0x60, 0x40);
        mockOk.EnqueueBytes(s1Trama);
        mockOk.EnqueueBytes(TfhkaProtocol.ACK, TfhkaProtocol.ACK, TfhkaProtocol.ACK);
        mockOk.EnqueueBytes(s2ConTotal);
        mockOk.EnqueueBytes(TfhkaProtocol.ACK); // acepta 201000000120000
        mockOk.EnqueueBytes(0x60, 0x40); // ya cerró (DocumentoAbierto = false)
        mockOk.EnqueueBytes(0x60, 0x40); // EsperarReposo
        mockOk.EnqueueBytes(s1Trama);

        var opts = Options.Create(new FiscalPrinterOptions { DryRun = false, RifEsperado = "J095186938", SerialEsperado = "Z7C7016811" });
        using var clientOk = new TfhkaSerialClient(opts, _ => mockOk);
        var ctrlOk = new FiscalController(clientOk, opts);

        var resOk = await ctrlOk.EmitirFactura(new FacturaFiscalRequest
        {
            ClienteRif = "V15222333",
            ClienteNombre = "MARIA RODRIGUEZ",
            Items = [new RenglonFiscalDto { Descripcion = "ITEM", Cantidad = 1m, PrecioUnitarioBs = 948.97m, AlicuotaIva = 16m }],
            Pagos = [new PagoFiscalDto { MedioPago = "EFECTIVO_VES", MontoBs = 1200.00m }]
        }, CancellationToken.None);
        Assert.IsType<OkObjectResult>(resOk);
        Assert.Contains(mockOk.TxFrames, f => System.Text.Encoding.ASCII.GetString(f).Contains("201000000120000"));

        // Caso 2: Si impresora responde NAK a 201..., hace fallback transparente a 101 (FormatearPagoTotal)
        var mockNak = new MockSerialTransport();
        mockNak.EnqueueBytes(0x60, 0x40);
        mockNak.EnqueueBytes(s1Trama);
        mockNak.EnqueueBytes(TfhkaProtocol.ACK, TfhkaProtocol.ACK, TfhkaProtocol.ACK);
        mockNak.EnqueueBytes(s2ConTotal);
        mockNak.EnqueueBytes(TfhkaProtocol.NAK, 0x61, 0x40); // NAK a 201 + ENQ interno
        mockNak.EnqueueBytes(TfhkaProtocol.ACK); // acepta fallback 101
        mockNak.EnqueueBytes(0x60, 0x40);
        mockNak.EnqueueBytes(s1Trama);

        using var clientNak = new TfhkaSerialClient(opts, _ => mockNak);
        var ctrlNak = new FiscalController(clientNak, opts);
        var resNak = await ctrlNak.EmitirFactura(new FacturaFiscalRequest
        {
            ClienteRif = "V15222333",
            ClienteNombre = "MARIA RODRIGUEZ",
            Items = [new RenglonFiscalDto { Descripcion = "ITEM", Cantidad = 1m, PrecioUnitarioBs = 948.97m, AlicuotaIva = 16m }],
            Pagos = [new PagoFiscalDto { MedioPago = "EFECTIVO_VES", MontoBs = 1200.00m }]
        }, CancellationToken.None);
        Assert.IsType<OkObjectResult>(resNak);
        Assert.Contains(mockNak.TxFrames, f => System.Text.Encoding.ASCII.GetString(f).Contains("101"));
    }
}
