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
}
