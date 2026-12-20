using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;
using Tyted.API.Services.ImprentaDigital;

namespace Tyted.Tests.Integracion;

public class Fase3FacturacionDigitalTests
{
    private sealed class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, Task<HttpResponseMessage>> _responder;
        public List<(HttpMethod Method, string Path, string? Body, string? Auth)> Calls { get; } = new();

        public MockHttpMessageHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            var path = request.RequestUri?.PathAndQuery ?? string.Empty;
            var auth = request.Headers.Authorization?.Parameter;
            Calls.Add((request.Method, path, body, auth));
            return await _responder(request, Calls.Count);
        }
    }

    private sealed class MockHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;
        public MockHttpClientFactory(HttpMessageHandler handler) => _handler = handler;
        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static (TfhkaImprentaProvider Provider, ImprentaDigitalService DigitalService, ServiceProvider Sp) CrearServiciosDigitales(
        TytedContext context,
        MockHttpMessageHandler handler)
    {
        var services = new ServiceCollection();
        services.AddSingleton(context);
        services.AddDataProtection().PersistKeysToDbContext<TytedContext>();
        var sp = services.BuildServiceProvider();

        var provider = new TfhkaImprentaProvider(
            context,
            new MockHttpClientFactory(handler),
            sp.GetRequiredService<IDataProtectionProvider>(),
            NullLogger<TfhkaImprentaProvider>.Instance);
        var digitalSvc = new ImprentaDigitalService(context, provider, NullLogger<ImprentaDigitalService>.Instance);
        return (provider, digitalSvc, sp);
    }

    private static async Task SembrarEmpresaEspecialAsync(
        TytedContext context,
        TfhkaImprentaProvider provider,
        string tipoContribuyente = "Contribuyente Especial",
        string formatoEmision = "DIGITAL")
    {
        var hoy = DateHelper.GetVenezuelaTime();
        context.Empresa.Add(new Empresa
        {
            Id = 40,
            RazonSocial = "Clínica Especial C.A.",
            RIF = "J400400404",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = tipoContribuyente,
            FormatoEmision = formatoEmision,
            HabilitarCashea = true
        });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", PasswordHash = "x", Activo = true });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 40,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = new DateTime(hoy.Year, hoy.Month, 1),
            FechaFin = new DateTime(hoy.Year, hoy.Month, 1).AddMonths(1).AddTicks(-1),
            Estado = "Abierto",
            Cerrado = false
        });
        context.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 40, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 40, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 40, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 40, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 40, CodigoCuenta = "2.1.5.02", NombreCuenta = "IGTF Percibido por Enterar (3%)", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 6, EmpresaId = 40, CodigoCuenta = "1.1.5.03", NombreCuenta = "IVA Retenido Clientes", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 7, EmpresaId = 40, CodigoCuenta = "1.1.3.02", NombreCuenta = "CxC Cashea", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true }
        );
        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 40, NombreConcepto = "Ventas Exentas", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 40, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 40, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 40, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 },
            new ConceptoOperacional { Id = 5, EmpresaId = 40, NombreConcepto = "IGTF_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.5.02", CuentaContableId = 5 },
            new ConceptoOperacional { Id = 6, EmpresaId = 40, NombreConcepto = "IVA_RETENIDO_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.03", CuentaContableId = 6 }
        );
        context.ConfiguracionesImprentaDigital.Add(new ConfiguracionImprentaDigital
        {
            EmpresaId = 40,
            Proveedor = "TFHKA",
            Ambiente = "DEMO",
            UsuarioApi = "cert@clinica.ve",
            ClaveApiEncriptada = provider.ProtegerClave("Secret123!"),
            Serie = "A",
            Sucursal = "0001",
            CodigoMonedaFiscal = "VES",
            FormatoIdComprador = "CON_GUION_DV",
            NotificarCorreoAuto = true,
            Activa = true
        });
        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 40, Nombre = "SERVICIOS" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "SRV01",
            EmpresaId = 40,
            Descripcion = "CONSULTA MÉDICA EXENTA",
            IdCategoria = 1,
            IdTasaIVA = 1,
            EsServicio = true,
            ControlaInventario = false,
            NaturalezaItem = "SERVICIO",
            ConceptoOperacionalId = 1
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 31,
            IdUnidad = 1,
            CodigoProd = "SRV01",
            NombreUnidad = "UNIDAD",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 100m
        });
        context.Clientes.Add(new Cliente
        {
            Id = 9,
            EmpresaId = 40,
            Nombre = "ASEGURADORA ESPECIAL C.A.",
            Rif = "J400888777",
            TipoIdentificacion = "RIF",
            Direccion = "CARACAS",
            Pais = "VE",
            Telefono = "0212-5550000",
            Email = "pagos@aseguradora.ve"
        });
        context.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 40,
            Usuario = "admin",
            IsAbierta = true,
            CuentaContableId = 1,
            FechaApertura = hoy
        });
        await context.SaveChangesAsync();
    }

    private static MotorAsientosAutomaticos CrearMotor(TytedContext ctx)
    {
        var asientosSvc = new AsientoContableService(ctx);
        return new MotorAsientosAutomaticos(ctx, asientosSvc, new MappingContable());
    }

    private static HttpResponseMessage JsonResp(HttpStatusCode status, object payload)
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    [Fact]
    public void IgtfHelper_OrdinarioVsEspecial_Y_PagosMixtosSinCircularidad()
    {
        // Ordinario / Formal -> siempre 0.00 incluso pagando en EFECTIVO_USD / ZELLE
        var ord = IgtfHelper.Calcular("Ordinario", false, 100m, 5000m, 50m,
            new[] { new VentaPago { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 100m, MontoMonedaExt = 5000m } });
        Assert.False(ord.AplicaIgtf);
        Assert.Equal(0m, ord.MontoIgtfMonedaBase);
        Assert.Equal(100m, ord.TotalAPagarMonedaBase);

        var form = IgtfHelper.Calcular("Formal", false, 100m, 5000m, 50m,
            new[] { new VentaPago { MetodoPago = "ZELLE", MontoMonedaBase = 100m, MontoMonedaExt = 5000m } });
        Assert.False(form.AplicaIgtf);

        // Exonerado explícitamente en Especial -> 0.00
        var exo = IgtfHelper.Calcular("Especial", true, 100m, 5000m, 50m,
            new[] { new VentaPago { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 103m, MontoMonedaExt = 5150m } });
        Assert.False(exo.AplicaIgtf);
        Assert.Equal(0m, exo.MontoIgtfMonedaBase);

        // Pago mixto A: $50 USD + $51.50 Bs -> BaseIgtf = $50.00, IGTF = $1.50, TotalAPagar = $101.50
        var mixA = IgtfHelper.Calcular("Contribuyente Especial", false, 100m, 5000m, 50m,
            new[]
            {
                new VentaPago { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 50m, MontoMonedaExt = 2500m },
                new VentaPago { MetodoPago = "PAGO_MOVIL", MontoMonedaBase = 51.50m, MontoMonedaExt = 2575m }
            });
        Assert.True(mixA.AplicaIgtf);
        Assert.Equal(50.00m, mixA.BaseIgtfMonedaBase);
        Assert.Equal(1.50m, mixA.MontoIgtfMonedaBase);
        Assert.Equal(101.50m, mixA.TotalAPagarMonedaBase);

        // Pago mixto B: $51.50 USD + $50.00 Bs -> BaseIgtf = $50.00, IGTF = $1.50, TotalAPagar = $101.50 (sin impuesto sobre impuesto)
        var mixB = IgtfHelper.Calcular("Especial", false, 100m, 5000m, 50m,
            new[]
            {
                new VentaPago { MetodoPago = "ZELLE", MontoMonedaBase = 51.50m, MontoMonedaExt = 2575m },
                new VentaPago { MetodoPago = "TRANSFERENCIA", MontoMonedaBase = 50.00m, MontoMonedaExt = 2500m }
            });
        Assert.True(mixB.AplicaIgtf);
        Assert.Equal(50.00m, mixB.BaseIgtfMonedaBase);
        Assert.Equal(1.50m, mixB.MontoIgtfMonedaBase);
        Assert.Equal(101.50m, mixB.TotalAPagarMonedaBase);
    }

    [Fact]
    public async Task IgtfEspecial_100PorCientoUsd_ContabilizaConIgtfPorPagar_Y_MapeaJsonTfhka()
    {
        using var ctx = CrearContexto();
        string? jsonEmision = null;
        var handler = new MockHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/Autenticacion"))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { token = "jwt-f3", codigo = "200" }));
            if (path.EndsWith("/api/Emision"))
            {
                jsonEmision = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new
                {
                    codigo = "200",
                    mensaje = "Timbrado",
                    resultado = new { numeroControl = "00-00012345", rangoAsignado = "00-00012000 al 00-00013000" }
                }));
            }
            return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200" }));
        });

        var (provider, digitalSvc, sp) = CrearServiciosDigitales(ctx, handler);
        await using var _ = sp;
        await SembrarEmpresaEspecialAsync(ctx, provider, "Contribuyente Especial", "DIGITAL");

        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), CrearMotor(ctx), null, digitalSvc);
        var venta = new Venta
        {
            EmpresaId = 40,
            ClienteId = 9,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Usuario = "admin",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "SRV01", IdProductoUnidad = 31, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 0m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 103m, MontoMonedaExt = 5150m, TasaDeCambio = 1m }
            }
        };

        var guardada = await ventaSvc.RegistrarVentaAsync(venta, 1);

        Assert.True(guardada.AplicaIgtf);
        Assert.Equal(100m, guardada.BaseIgtfMonedaBase);
        Assert.Equal(3.00m, guardada.MontoIgtfMonedaBase);
        Assert.Equal(5000m, guardada.BaseIgtfMonedaExt);
        Assert.Equal(150.00m, guardada.MontoIgtfMonedaExt);
        Assert.Equal(103.00m, guardada.TotalAPagarMonedaBase);
        Assert.Equal(5150.00m, guardada.TotalAPagarMonedaExt);
        Assert.Equal("TIMBRADO", guardada.EstadoTimbradoDigital);

        // Partida doble contable: Debe Caja 5,150.00 | Haber Ingresos 5,000.00 + IGTF_POR_PAGAR 150.00
        Assert.NotNull(guardada.AsientoContableId);
        var asiento = await ctx.AsientosContables
            .Include(a => a.Detalles)
            .FirstAsync(a => a.Id == guardada.AsientoContableId!.Value);
        Assert.Equal(5150.00m, asiento.TotalDebe);
        Assert.Equal(5150.00m, asiento.TotalHaber);
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == 5 && d.Haber == 150.00m);

        // Libro de Ventas mantiene intacto TotalVentasConIva = 5,000.00 e informa IGTF por separado
        var libroSvc = new LibroVentasService(ctx);
        var libro = await libroSvc.GenerarLibroVentasAsync(40, DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        Assert.Equal(5000.00m, libro.Resumen.TotalVentasConIva);
        Assert.Equal(5000.00m, libro.Resumen.BaseIgtf);
        Assert.Equal(150.00m, libro.Resumen.MontoIgtf);

        // JSON TFHKA v2.3: impuestosSubtotal IGTF 3.00 + totalAPagar = montoTotalConIVA + IGTF + Providencia SNAT/2022/000013
        Assert.NotNull(jsonEmision);
        using var doc = JsonDocument.Parse(jsonEmision!);
        var docEl = doc.RootElement.GetProperty("documentoElectronico");
        var totales = docEl.GetProperty("encabezado").GetProperty("totales");
        Assert.Equal("5000.00", totales.GetProperty("montoTotalConIVA").GetString());
        Assert.Equal("5150.00", totales.GetProperty("totalAPagar").GetString());
        var impIgtf = totales.GetProperty("impuestosSubtotal").EnumerateArray()
            .First(x => x.GetProperty("codigoTotalImp").GetString() == "IGTF");
        Assert.Equal("3.00", impIgtf.GetProperty("alicuotaImp").GetString());
        Assert.Equal("5000.00", impIgtf.GetProperty("baseImponibleImp").GetString());
        Assert.Equal("150.00", impIgtf.GetProperty("valorTotalImp").GetString());

        var infoList = docEl.GetProperty("infoAdicional").EnumerateArray().ToList();
        Assert.Contains(infoList, i => (i.GetProperty("valor").GetString() ?? "").Contains("SNAT/2022/000013"));
    }

    [Fact]
    public async Task IgtfMixtoCashea_NoInflaSaldoEnviadoACxc_Y_NdAjuste98PueblaTotalIgtfEnFormasPago()
    {
        using var ctx = CrearContexto();
        var handler = new MockHttpMessageHandler((_, _) => Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200" })));
        var (provider, _, sp) = CrearServiciosDigitales(ctx, handler);
        await using var _ = sp;
        await SembrarEmpresaEspecialAsync(ctx, provider, "Especial", "FORMA_LIBRE");

        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), CrearMotor(ctx));
        var ventaCashea = new Venta
        {
            EmpresaId = 40,
            ClienteId = 9,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "FORMA_LIBRE",
            NumeroControl = "00-000001",
            MetodoPago = "CASHEA_MIXTO",
            EsVentaMixta = true,
            EsVentaCashea = true,
            FinanciadorTipo = "CASHEA",
            NumeroOrdenCashea = "CSH-7788",
            Usuario = "admin",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "SRV01", IdProductoUnidad = 31, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 0m }
            },
            // Cliente paga $40 inicial en EFECTIVO_USD + $1.20 IGTF en EFECTIVO_VES (total entregado $41.20) y financia $60 en Cashea
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 40m, MontoMonedaExt = 2000m, TasaDeCambio = 1m },
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 1.20m, MontoMonedaExt = 60m, TasaDeCambio = 50m }
            }
        };

        var guardada = await ventaSvc.RegistrarVentaAsync(ventaCashea, 1);

        Assert.True(guardada.AplicaIgtf);
        Assert.Equal(40m, guardada.BaseIgtfMonedaBase);
        Assert.Equal(1.20m, guardada.MontoIgtfMonedaBase);
        Assert.Equal(40m, guardada.MontoInicialCasheaUSD);
        Assert.Equal(60m, guardada.MontoFinanciadoCasheaUSD); // Nunca inflado por IGTF

        var cxc = await ctx.CuentasPorCobrar.FirstAsync(c => c.VentaId == guardada.VentaId);
        Assert.Equal(60m, cxc.SaldoPendienteUSD);

        // ND por ajuste IGTF (TipoTransaccion = "98") puebla TotalIGTF / TotalIGTF_VES en FormasPago
        var cfg = await ctx.ConfiguracionesImprentaDigital.FirstAsync(c => c.EmpresaId == 40);
        guardada.Cliente = await ctx.Clientes.FindAsync(9);
        var ndIgtf = new Venta
        {
            VentaId = 999,
            EmpresaId = 40,
            ClienteId = 9,
            Cliente = guardada.Cliente,
            TipoDocumento = "ND",
            TipoAjuste = "AJUSTE_IGTF",
            MotivoAjuste = "Percepción IGTF posterior",
            NumeroFactura = "000002",
            FacturaOrigen = guardada,
            TasaDeCambio = 50m,
            AplicaIgtf = true,
            BaseIgtfMonedaBase = 40m,
            BaseIgtfMonedaExt = 2000m,
            PorcentajeIgtf = 3m,
            MontoIgtfMonedaBase = 1.20m,
            MontoIgtfMonedaExt = 60m,
            SubtotalMonedaExt = 0m,
            IvaMonedaExt = 0m,
            TotalMonedaExt = 0m,
            TotalAPagarMonedaBase = 1.20m,
            TotalAPagarMonedaExt = 60m,
            Detalles = guardada.Detalles.ToList(),
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 1.20m, MontoMonedaExt = 60m, TasaDeCambio = 50m } }
        };
        var envNd = TfhkaDocumentoMapper.ConstruirEnvelope(ndIgtf, cfg);
        Assert.Equal("98", envNd.DocumentoElectronico.Encabezado.IdentificacionDocumento.TipoTransaccion);
        Assert.Equal("1.20", envNd.DocumentoElectronico.Encabezado.Totales.FormasPago[0].TotalIGTF);
        Assert.Equal("60.00", envNd.DocumentoElectronico.Encabezado.Totales.FormasPago[0].TotalIGTF_VES);
    }

    [Fact]
    public async Task AplicarRetencion_DigitalTimbrado_FormaLibre_Y_Error503PreservaLocal()
    {
        using var ctx = CrearContexto();
        var responderConError503 = false;
        var callsRet = new List<(HttpMethod Method, string Path, string? Body)>();

        var handler = new MockHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/Autenticacion"))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { token = "jwt-ret", codigo = "200" }));
            if (path.EndsWith("/api/AplicarRetencion"))
            {
                var body = req.Content != null ? req.Content.ReadAsStringAsync().GetAwaiter().GetResult() : null;
                callsRet.Add((req.Method, req.RequestUri.PathAndQuery, body));
                if (responderConError503)
                    return Task.FromResult(JsonResp(HttpStatusCode.ServiceUnavailable, new { codigo = "503", mensaje = "Servicio TFHKA temporalmente no disponible" }));
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200", mensaje = "Retención aplicada" }));
            }
            return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200" }));
        });

        var (provider, digitalSvc, sp) = CrearServiciosDigitales(ctx, handler);
        await using var _ = sp;
        await SembrarEmpresaEspecialAsync(ctx, provider, "Especial", "DIGITAL");

        var vDigital = new Venta
        {
            VentaId = 101,
            EmpresaId = 40,
            ClienteId = 9,
            NumeroFactura = "000010",
            NumeroControl = "00-00010010",
            Serie = "A",
            FormatoEmision = "DIGITAL",
            EstadoTimbradoDigital = "TIMBRADO",
            FechaVenta = new DateTime(2026, 12, 10),
            SubtotalMonedaExt = 1000m,
            IvaMonedaExt = 160m,
            TotalMonedaExt = 1160m
        };
        var vFormaLibre = new Venta
        {
            VentaId = 102,
            EmpresaId = 40,
            ClienteId = 9,
            NumeroFactura = "000011",
            NumeroControl = "00-00020011",
            FormatoEmision = "FORMA_LIBRE",
            EstadoTimbradoDigital = "NO_APLICA",
            FechaVenta = new DateTime(2026, 12, 10),
            SubtotalMonedaExt = 1000m,
            IvaMonedaExt = 160m,
            TotalMonedaExt = 1160m
        };
        ctx.Ventas.AddRange(vDigital, vFormaLibre);
        await ctx.SaveChangesAsync();

        var retSvc = new RetencionIvaRecibidaService(ctx, CrearMotor(ctx), digitalSvc);

        // 1) Factura DIGITAL TIMBRADO -> POST /api/AplicarRetencion con dd/MM/yyyy
        var (retDig, asientoDig) = await retSvc.CrearAsync(new CrearRetencionIvaRecibidaDto
        {
            EmpresaId = 40,
            ClienteId = 9,
            NumeroComprobante = "20261200000001",
            FechaComprobante = new DateTime(2026, 12, 15),
            FechaRecepcion = DateHelper.GetVenezuelaTime().Date,
            PorcentajeRetencion = 75,
            ContabilizarAuto = true,
            Detalles = new List<CrearRetencionIvaRecibidaDetalleDto>
            {
                new() { VentaId = 101, NumeroFacturaAfectada = "000010", BaseImponibleBs = 1000m, IvaFacturaBs = 160m, IvaRetenidoBs = 120m }
            }
        }, "admin", 1);

        Assert.NotNull(asientoDig);
        Assert.True(asientoDig!.Generada);
        Assert.True(retDig.SincronizadoImprentaDigital);
        Assert.Equal("SINCRONIZADA", retDig.EstadoImprentaDigital);
        Assert.Single(callsRet);
        Assert.Equal(HttpMethod.Post, callsRet[0].Method);
        using (var j = JsonDocument.Parse(callsRet[0].Body!))
        {
            Assert.Equal("A", j.RootElement.GetProperty("serie").GetString());
            Assert.Equal("000010", j.RootElement.GetProperty("numeroDocumento").GetString());
            Assert.Equal("00-00010010", j.RootElement.GetProperty("numeroControl").GetString());
            var tr = j.RootElement.GetProperty("totalRetencion");
            Assert.Equal("15/12/2026", tr.GetProperty("fechaEmisionCR").GetString());
            Assert.Equal("120.00", tr.GetProperty("totalRetenido").GetString());
        }

        // Anular retención sincronizada -> DELETE /api/AplicarRetencion
        var retAnul = await retSvc.AnularAsync(retDig.Id, "Anulación de prueba", 1);
        Assert.Equal("Anulada", retAnul.Estado);
        Assert.Equal("ELIMINADA", retAnul.EstadoImprentaDigital);
        Assert.False(retAnul.SincronizadoImprentaDigital);
        Assert.Equal(2, callsRet.Count);
        Assert.Equal(HttpMethod.Delete, callsRet[1].Method);

        // 2) Factura FORMA_LIBRE -> omite llamada HTTP sin fallar (NO_APLICA)
        var callsAntesFl = callsRet.Count;
        var (retFl, _) = await retSvc.CrearAsync(new CrearRetencionIvaRecibidaDto
        {
            EmpresaId = 40,
            ClienteId = 9,
            NumeroComprobante = "20261200000002",
            FechaComprobante = new DateTime(2026, 12, 16),
            FechaRecepcion = DateHelper.GetVenezuelaTime().Date,
            PorcentajeRetencion = 75,
            ContabilizarAuto = true,
            Detalles = new List<CrearRetencionIvaRecibidaDetalleDto>
            {
                new() { VentaId = 102, NumeroFacturaAfectada = "000011", BaseImponibleBs = 1000m, IvaFacturaBs = 160m, IvaRetenidoBs = 120m }
            }
        }, "admin", 1);
        Assert.Equal(callsAntesFl, callsRet.Count);
        Assert.False(retFl.SincronizadoImprentaDigital);
        Assert.Equal("NO_APLICA", retFl.EstadoImprentaDigital);

        // 3) Error 503 de TFHKA conserva retención contable local y marca ERROR + reintento manual la corrige
        responderConError503 = true;
        var (retErr, asientoErr) = await retSvc.CrearAsync(new CrearRetencionIvaRecibidaDto
        {
            EmpresaId = 40,
            ClienteId = 9,
            NumeroComprobante = "20261200000003",
            FechaComprobante = new DateTime(2026, 12, 17),
            FechaRecepcion = DateHelper.GetVenezuelaTime().Date,
            PorcentajeRetencion = 75,
            ContabilizarAuto = true,
            Detalles = new List<CrearRetencionIvaRecibidaDetalleDto>
            {
                new() { VentaId = 101, NumeroFacturaAfectada = "000010", BaseImponibleBs = 1000m, IvaFacturaBs = 160m, IvaRetenidoBs = 40m }
            }
        }, "admin", 1);
        Assert.Equal("Vigente", retErr.Estado);
        Assert.True(asientoErr!.Generada);
        Assert.False(retErr.SincronizadoImprentaDigital);
        Assert.Equal("ERROR", retErr.EstadoImprentaDigital);

        // Reintento manual desde ImprentaDigitalController
        responderConError503 = false;
        var ctrl = new ImprentaDigitalController(ctx, new EmpresaAccessService(ctx), provider, digitalSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, "1"),
                        new Claim(ClaimTypes.Name, "admin"),
                        new Claim(ClaimTypes.Role, "AdministradorSistema")
                    }, "Test"))
                }
            }
        };
        var retryRes = await ctrl.AplicarRetencionDigital(retErr.Id, 40, CancellationToken.None);
        Assert.IsType<OkObjectResult>(retryRes);
        var retActualizada = await ctx.RetencionesIvaRecibidas.FindAsync(retErr.Id);
        Assert.True(retActualizada!.SincronizadoImprentaDigital);
        Assert.Equal("SINCRONIZADA", retActualizada.EstadoImprentaDigital);
    }

    [Fact]
    public async Task AnularDigital_200Confirma_Y_203RechazoAbortaExigiendoNc()
    {
        using var ctx = CrearContexto();
        var rechazarAnulacion = false;
        string? jsonAnular = null;

        var handler = new MockHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/Autenticacion"))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { token = "jwt-an", codigo = "200" }));
            if (path.EndsWith("/api/Anular"))
            {
                jsonAnular = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                if (rechazarAnulacion)
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "203", mensaje = "Plazo máximo de anulación vencido" }));
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200", mensaje = "Documento anulado" }));
            }
            return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200" }));
        });

        var (provider, digitalSvc, sp) = CrearServiciosDigitales(ctx, handler);
        await using var _ = sp;
        await SembrarEmpresaEspecialAsync(ctx, provider, "Ordinario", "DIGITAL");

        var motor = CrearMotor(ctx);
        var vOk = new Venta
        {
            VentaId = 201,
            EmpresaId = 40,
            ClienteId = 9,
            NumeroFactura = "000020",
            NumeroControl = "00-00020001",
            Serie = "A",
            FormatoEmision = "DIGITAL",
            EstadoTimbradoDigital = "TIMBRADO",
            FechaVenta = DateHelper.GetVenezuelaTime(),
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 100m,
            TotalMonedaBase = 100m,
            SubtotalMonedaExt = 5000m,
            TotalMonedaExt = 5000m,
            TotalAPagarMonedaBase = 100m,
            TotalAPagarMonedaExt = 5000m,
            Origen = "POS",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "SRV01", IdProductoUnidad = 31, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 100m, PrecioUnitarioMonedaExt = 5000m, SubtotalLineaMonedaExt = 5000m, TotalLineaMonedaExt = 5000m, ConceptoOperacionalId = 1 }
            }
        };
        var vRechazo = new Venta
        {
            VentaId = 202,
            EmpresaId = 40,
            ClienteId = 9,
            NumeroFactura = "000021",
            NumeroControl = "00-00020002",
            Serie = "A",
            FormatoEmision = "DIGITAL",
            EstadoTimbradoDigital = "TIMBRADO",
            FechaVenta = DateHelper.GetVenezuelaTime(),
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 100m,
            TotalMonedaBase = 100m,
            SubtotalMonedaExt = 5000m,
            TotalMonedaExt = 5000m,
            TotalAPagarMonedaBase = 100m,
            TotalAPagarMonedaExt = 5000m,
            Origen = "POS",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "SRV01", IdProductoUnidad = 31, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 100m, PrecioUnitarioMonedaExt = 5000m, SubtotalLineaMonedaExt = 5000m, TotalLineaMonedaExt = 5000m, ConceptoOperacionalId = 1 }
            }
        };
        ctx.Ventas.AddRange(vOk, vRechazo);
        await ctx.SaveChangesAsync();

        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, null, digitalSvc);

        // 1) Anulación 200 -> envía /api/Anular con fechaAnulacion/horaAnulacion (UTC-4) y marca ANULADO_DIGITAL
        var ok = await ventaSvc.AnularVentaAsync(201, 1, confirmacionRetencionFisica: true, usuarioSupervisor: "admin", motivoAnulacion: "Error de cajero");
        Assert.True(ok);
        Assert.True(vOk.IsAnulada);
        Assert.Equal("ANULADA_FISICA", vOk.EstadoFiscal);
        Assert.Equal("ANULADO_DIGITAL", vOk.EstadoTimbradoDigital);
        Assert.NotNull(jsonAnular);
        using (var j = JsonDocument.Parse(jsonAnular!))
        {
            Assert.Equal("01", j.RootElement.GetProperty("tipoDocumento").GetString());
            Assert.Equal("000020", j.RootElement.GetProperty("numeroDocumento").GetString());
            Assert.Matches(@"^\d{2}/\d{2}/\d{4}$", j.RootElement.GetProperty("fechaAnulacion").GetString() ?? "");
            Assert.Matches(@"^\d{2}:\d{2}:\d{2} (am|pm)$", j.RootElement.GetProperty("horaAnulacion").GetString() ?? "");
        }

        // 2) Rechazo 203 -> aborta anulación local y exige Nota de Crédito (02)
        rechazarAnulacion = true;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.AnularVentaAsync(202, 1, confirmacionRetencionFisica: true, usuarioSupervisor: "admin", motivoAnulacion: "Fuera de plazo"));
        Assert.Contains("Nota de Crédito", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(vRechazo.IsAnulada);
        Assert.Equal("TIMBRADO", vRechazo.EstadoTimbradoDigital);
    }
}
