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

public class Fase2FacturacionDigitalTests
{
    private sealed class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, int, Task<HttpResponseMessage>> _responder;
        public List<(string Path, string? Body, string? Auth)> Calls { get; } = new();

        public MockHttpMessageHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            var path = request.RequestUri?.PathAndQuery ?? string.Empty;
            var auth = request.Headers.Authorization?.Parameter;
            Calls.Add((path, body, auth));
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

    private static async Task SembrarEmpresaDigitalAsync(
        TytedContext context,
        TfhkaImprentaProvider provider,
        string perfil = "ERP_COMERCIAL",
        bool activar = true)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        context.Empresa.Add(new Empresa
        {
            Id = 30,
            RazonSocial = "Comercial Digital C.A.",
            RIF = "J400300303",
            TipoPerfil = perfil,
            FormatoEmision = "DIGITAL"
        });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", PasswordHash = "x", Activo = true });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 30,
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
            new CuentaContable { Id = 1, EmpresaId = 30, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 30, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 30, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 30, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 30, CodigoCuenta = "4.1.9.01", NombreCuenta = "Devoluciones", TipoCuenta = "Ingreso", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 6, EmpresaId = 30, CodigoCuenta = "2.1.4.01", NombreCuenta = "Anticipos", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 7, EmpresaId = 30, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Medicos", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true }
        );
        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 30, NombreConcepto = "Ventas", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 30, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 30, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 30, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 },
            new ConceptoOperacional { Id = 5, EmpresaId = 30, NombreConcepto = "DEVOLUCIONES_DESCUENTOS_VENTAS", TipoOperacion = "SISTEMA", CuentaContable = "4.1.9.01", CuentaContableId = 5 },
            new ConceptoOperacional { Id = 6, EmpresaId = 30, NombreConcepto = "ANTICIPOS_PACIENTES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.01", CuentaContableId = 6 },
            new ConceptoOperacional { Id = 7, EmpresaId = 30, NombreConcepto = "HONORARIOS_MEDICOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.1.08", CuentaContableId = 7 }
        );
        context.ConfiguracionesImprentaDigital.Add(new ConfiguracionImprentaDigital
        {
            EmpresaId = 30,
            Proveedor = "TFHKA",
            Ambiente = "DEMO",
            UsuarioApi = "cert@empresa.ve",
            ClaveApiEncriptada = provider.ProtegerClave("Secret123!"),
            Serie = "A",
            Sucursal = "0001",
            CodigoMonedaFiscal = "VES",
            FormatoIdComprador = "CON_GUION_DV",
            ModoTercerosDigital = "UNIFICADA_INFO_ADICIONAL",
            NotificarCorreoAuto = true,
            Activa = activar
        });
        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 30, Nombre = "GENERAL" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "ART01",
            EmpresaId = 30,
            Descripcion = "PRODUCTO COMERCIAL",
            IdCategoria = 1,
            IdTasaIVA = 2,
            ControlaInventario = false,
            NaturalezaItem = "PRODUCTO",
            ConceptoOperacionalId = 1
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 21,
            IdUnidad = 1,
            CodigoProd = "ART01",
            NombreUnidad = "UNIDAD",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 100m
        });
        context.Clientes.Add(new Cliente
        {
            Id = 5,
            EmpresaId = 30,
            Nombre = "COMPRADOR PRUEBA C.A.",
            Rif = "J400999888",
            TipoIdentificacion = "RIF",
            Direccion = "AV BOLIVAR EDIF 10",
            Pais = "VE",
            Telefono = "04141234567",
            Email = "facturas@comprador.ve"
        });
        await context.SaveChangesAsync();
    }

    private static HttpResponseMessage JsonResp(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    [Fact]
    public void MapperTfhka_SerializaFactura01NotaCredito02NotaDebito03YTercerosCorrectamente()
    {
        var cfg = new ConfiguracionImprentaDigital
        {
            EmpresaId = 30,
            Serie = "A",
            Sucursal = "0001",
            CodigoMonedaFiscal = "VED",
            FormatoIdComprador = "CON_GUION_DV",
            NotificarCorreoAuto = true,
            ModoTercerosDigital = "UNIFICADA_INFO_ADICIONAL"
        };
        var cliente = new Cliente
        {
            Id = 5,
            Rif = "J400999888",
            TipoIdentificacion = "RIF",
            Nombre = "CLIENTE TEST",
            Direccion = "CARACAS",
            Pais = "VE",
            Email = "test@cliente.ve"
        };
        var fac = new Venta
        {
            VentaId = 10,
            EmpresaId = 30,
            TipoDocumento = "FAC",
            NumeroFactura = "000010",
            FechaVenta = new DateTime(2026, 12, 20, 9, 15, 30),
            TasaDeCambio = 50.1234m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 5012.34m,
            IvaMonedaExt = 801.97m,
            TotalMonedaExt = 5814.31m,
            Serie = "A",
            Cliente = cliente,
            Detalles = new List<VentaDetalle>
            {
                new()
                {
                    CodigoProd = "ART01",
                    DescripcionSnapshot = "EQUIPO",
                    Cantidad = 1m,
                    NombreUnidad = "UNIDAD",
                    TasaIVA = 16m,
                    PrecioUnitarioMonedaExt = 5012.34m,
                    SubtotalLineaMonedaExt = 5012.34m,
                    IvaLineaMonedaExt = 801.97m,
                    TotalLineaMonedaExt = 5814.31m,
                    SubtotalLineaMonedaBase = 100m,
                    TotalLineaMonedaBase = 116m,
                    NaturalezaItem = "PRODUCTO"
                }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5814.31m, TasaDeCambio = 1m }
            }
        };

        var envFac = TfhkaDocumentoMapper.ConstruirEnvelope(fac, cfg);
        var idDoc = envFac.DocumentoElectronico.Encabezado.IdentificacionDocumento;
        Assert.Equal("01", idDoc.TipoDocumento);
        Assert.Equal("VED", idDoc.Moneda);
        Assert.Equal("20/12/2026", idDoc.FechaEmision);
        Assert.Equal(11, idDoc.HoraEmision.Length);
        Assert.Equal("09:15:30 am", idDoc.HoraEmision);
        Assert.Equal("5814.31", envFac.DocumentoElectronico.Encabezado.Totales.TotalAPagar);
        Assert.Equal("116.00", envFac.DocumentoElectronico.Encabezado.TotalesOtraMoneda.TotalAPagar);
        Assert.Equal("50.1234", envFac.DocumentoElectronico.Encabezado.TotalesOtraMoneda.TipoCambio);
        Assert.Equal("09", envFac.DocumentoElectronico.Encabezado.Totales.FormasPago.Single().Forma);
        Assert.Equal("50.1234", envFac.DocumentoElectronico.Encabezado.Totales.FormasPago.Single().TipoCambio);

        // Nota de Crédito "02" y Nota de Débito "03" heredan FacturaAfectada positiva
        var nc = new Venta
        {
            VentaId = 11,
            EmpresaId = 30,
            TipoDocumento = "NC",
            MotivoAjuste = "Devolución total",
            NumeroFactura = "000001",
            FechaVenta = new DateTime(2026, 12, 20, 14, 5, 0),
            TasaDeCambio = 50.1234m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 5012.34m,
            IvaMonedaExt = 801.97m,
            TotalMonedaExt = 5814.31m,
            FacturaOrigen = fac,
            Cliente = cliente,
            Detalles = fac.Detalles
        };
        var envNc = TfhkaDocumentoMapper.ConstruirEnvelope(nc, cfg);
        Assert.Equal("02", envNc.DocumentoElectronico.Encabezado.IdentificacionDocumento.TipoDocumento);
        Assert.Equal("02", envNc.DocumentoElectronico.Encabezado.IdentificacionDocumento.TipoTransaccion);
        Assert.Equal("000010", envNc.DocumentoElectronico.Encabezado.IdentificacionDocumento.NumeroFacturaAfectada);
        Assert.Equal("5814.31", envNc.DocumentoElectronico.Encabezado.IdentificacionDocumento.MontoFacturaAfectada);
        Assert.Equal("02:05:00 pm", envNc.DocumentoElectronico.Encabezado.IdentificacionDocumento.HoraEmision);

        nc.TipoDocumento = "ND";
        var envNd = TfhkaDocumentoMapper.ConstruirEnvelope(nc, cfg);
        Assert.Equal("03", envNd.DocumentoElectronico.Encabezado.IdentificacionDocumento.TipoDocumento);

        // 100% 1 médico tercero -> TipoTransaccion = 99 y Encabezado.Tercero
        var honFac = new Venta
        {
            VentaId = 12,
            EmpresaId = 30,
            TipoDocumento = "FAC",
            NumeroFactura = "000012",
            FechaVenta = new DateTime(2026, 12, 20, 10, 0, 0),
            TasaDeCambio = 50m,
            SubtotalMonedaExt = 5000m,
            TotalMonedaExt = 5000m,
            SubtotalMonedaBase = 100m,
            TotalMonedaBase = 100m,
            Cliente = cliente,
            Detalles = new List<VentaDetalle>
            {
                new()
                {
                    CodigoProd = "HON1",
                    DescripcionSnapshot = "CONSULTA CARDIO",
                    Cantidad = 1m,
                    TasaIVA = 0m,
                    PrecioUnitarioMonedaExt = 5000m,
                    SubtotalLineaMonedaExt = 5000m,
                    TotalLineaMonedaExt = 5000m,
                    SubtotalLineaMonedaBase = 100m,
                    TotalLineaMonedaBase = 100m,
                    EsCuentaDeTerceros = true,
                    MedicoId = 70,
                    MedicoNombre = "DR. JUAN PEREZ",
                    MedicoRif = "V123456789",
                    NaturalezaItem = "HONORARIO"
                }
            }
        };
        var envHon = TfhkaDocumentoMapper.ConstruirEnvelope(honFac, cfg);
        Assert.Equal("99", envHon.DocumentoElectronico.Encabezado.IdentificacionDocumento.TipoTransaccion);
        Assert.NotNull(envHon.DocumentoElectronico.Encabezado.Tercero);
        Assert.Equal("DR. JUAN PEREZ", envHon.DocumentoElectronico.Encabezado.Tercero!.RazonSocial);
    }

    [Fact]
    public async Task FlujoFeliz200_YReusoJwtSinReautenticar_YTolerancia401()
    {
        await using var context = CrearContexto();
        int authCount = 0;
        bool forzarUn401 = false;

        var handler = new MockHttpMessageHandler((req, idx) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/Autenticacion", StringComparison.OrdinalIgnoreCase))
            {
                authCount++;
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { token = $"jwt-{authCount}" }));
            }
            if (path.EndsWith("/api/Emision", StringComparison.OrdinalIgnoreCase))
            {
                if (forzarUn401)
                {
                    forzarUn401 = false;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
                }
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new
                {
                    codigo = "200",
                    mensaje = "Documento procesado",
                    resultado = new
                    {
                        numeroControl = $"00-00010{idx}",
                        rangoAsignado = "00-000100 a 00-000999",
                        fechaAsignacion = "20/12/2026",
                        horaAsignacion = "10:10:00 am"
                    }
                }));
            }
            return Task.FromResult(JsonResp(HttpStatusCode.NotFound, new { }));
        });

        var (provider, digitalSvc, sp) = CrearServiciosDigitales(context, handler);
        using var _ = sp;
        await SembrarEmpresaDigitalAsync(context, provider);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var ventaSvc = new VentaService(context, new CorrelativoService(context), motor, new BancosService(context), digitalSvc);

        // 1ra venta: autentica (authCount = 1) y timbra 200
        var v1 = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 30,
            ClienteId = 5,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "ART01", IdProductoUnidad = 21, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5800m, TasaDeCambio = 50m } }
        });

        Assert.Equal("TIMBRADO", v1.EstadoTimbradoDigital);
        Assert.False(string.IsNullOrWhiteSpace(v1.NumeroControl));
        Assert.Equal("20/12/2026", v1.FechaAsignacionControl);
        Assert.Equal(1, authCount);
        Assert.Single(context.DocumentosDigitalesLogs);

        // 2da venta: reutiliza token caché (authCount sigue en 1)
        var v2 = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 30,
            ClienteId = 5,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "ART01", IdProductoUnidad = 21, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5800m, TasaDeCambio = 50m } }
        });
        Assert.Equal("TIMBRADO", v2.EstadoTimbradoDigital);
        Assert.Equal(1, authCount);

        // 3ra venta: primer Emision devuelve 401 -> renueva JWT (authCount = 2) y reintenta de inmediato
        forzarUn401 = true;
        var v3 = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 30,
            ClienteId = 5,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "ART01", IdProductoUnidad = 21, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5800m, TasaDeCambio = 50m } }
        });
        Assert.Equal("TIMBRADO", v3.EstadoTimbradoDigital);
        Assert.Equal(2, authCount);
    }

    [Fact]
    public async Task Recuperacion201YTimeout_ConsultaEstadoDocumento_YRechazo203NoSeReintenta()
    {
        await using var context = CrearContexto();
        string modo = "201";

        var handler = new MockHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/Autenticacion", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { token = "jwt-rec" }));

            if (path.EndsWith("/api/Emision", StringComparison.OrdinalIgnoreCase))
            {
                if (modo == "201")
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "201", mensaje = "Duplicado" }));
                if (modo == "503")
                    return Task.FromResult(JsonResp(HttpStatusCode.ServiceUnavailable, new { mensaje = "Servicio temporalmente caído" }));
                return Task.FromResult(JsonResp(HttpStatusCode.BadRequest, new
                {
                    codigo = "203",
                    mensaje = "Error de esquema",
                    validaciones = new[] { "Campo Comprador.Correo inválido" }
                }));
            }

            if (path.EndsWith("/api/EstadoDocumento", StringComparison.OrdinalIgnoreCase))
            {
                if (modo == "201")
                {
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, new
                    {
                        codigo = "200",
                        resultado = new { numeroControl = "00-009999", fechaAsignacion = "20/12/2026" }
                    }));
                }
                return Task.FromResult(JsonResp(HttpStatusCode.ServiceUnavailable, new { mensaje = "Aún sin respuesta" }));
            }

            return Task.FromResult(JsonResp(HttpStatusCode.NotFound, new { }));
        });

        var (provider, digitalSvc, sp) = CrearServiciosDigitales(context, handler);
        using var _ = sp;
        await SembrarEmpresaDigitalAsync(context, provider);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var ventaSvc = new VentaService(context, new CorrelativoService(context), motor, new BancosService(context), digitalSvc);

        // Caso A: Emision 201 -> EstadoDocumento reconcilia y deja TIMBRADO
        var v201 = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 30,
            ClienteId = 5,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "ART01", IdProductoUnidad = 21, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5800m, TasaDeCambio = 50m } }
        });
        Assert.Equal("TIMBRADO", v201.EstadoTimbradoDigital);
        Assert.Equal("00-009999", v201.NumeroControl);

        // Caso B: 503 persistente -> ERROR_RED + ProximoReintentoUtc +30s + bloqueo 429 antes de 30s
        modo = "503";
        var v503 = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 30,
            ClienteId = 5,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "ART01", IdProductoUnidad = 21, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5800m, TasaDeCambio = 50m } }
        });
        Assert.Equal("ERROR_RED", v503.EstadoTimbradoDigital);

        var ctrlImprenta = new ImprentaDigitalController(context, new EmpresaAccessService(context), provider, digitalSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, "1"),
                        new Claim(ClaimTypes.Role, "AdministradorSistema")
                    }, "TestAuth"))
                }
            }
        };

        var res429 = Assert.IsType<ObjectResult>(await ctrlImprenta.ReintentarTimbrado(v503.VentaId, 30, CancellationToken.None));
        Assert.Equal(429, res429.StatusCode);

        // Caso C: Rechazo 203 -> RECHAZADO con validaciones[] y excluido del worker automático
        modo = "203";
        var v203 = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 30,
            ClienteId = 5,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "ART01", IdProductoUnidad = 21, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5800m, TasaDeCambio = 50m } }
        });
        Assert.Equal("RECHAZADO", v203.EstadoTimbradoDigital);
        Assert.Contains("Comprador.Correo", v203.MensajeTimbradoDigital);

        // Simular que pasaron 35 s para v503 (en ERROR_RED) y v203 (RECHAZADO): el worker solo procesa v503, NUNCA v203
        var log503 = await context.DocumentosDigitalesLogs.SingleAsync(l => l.VentaId == v503.VentaId);
        var log203 = await context.DocumentosDigitalesLogs.SingleAsync(l => l.VentaId == v203.VentaId);
        log503.UltimoIntentoUtc = DateTime.UtcNow.AddSeconds(-35);
        log503.ProximoReintentoUtc = DateTime.UtcNow.AddSeconds(-5);
        log203.UltimoIntentoUtc = DateTime.UtcNow.AddSeconds(-35);
        await context.SaveChangesAsync();

        modo = "201"; // EstadoDocumento devuelve 200 TIMBRADO
        var procesados = await digitalSvc.ProcesarPendientesReintentoAsync();
        Assert.Equal(1, procesados);
        Assert.Equal("TIMBRADO", (await context.Ventas.FindAsync(v503.VentaId))!.EstadoTimbradoDigital);
        Assert.Equal("RECHAZADO", (await context.Ventas.FindAsync(v203.VentaId))!.EstadoTimbradoDigital);
        Assert.Equal(1, log203.Intentos);
    }

    [Fact]
    public async Task DescargaPdfOficial_YCorreoEnviarYRastreo_FuncionanCorrectamente()
    {
        await using var context = CrearContexto();
        var pdfFalso = Encoding.ASCII.GetBytes("%PDF-1.4\n%TFHKA-MOCK\n");

        var handler = new MockHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/Autenticacion", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { token = "jwt-pdf" }));
            if (path.EndsWith("/api/Emision", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200", resultado = new { numeroControl = "00-007777" } }));
            if (path.EndsWith("/api/DescargaArchivo", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200", archivo = Convert.ToBase64String(pdfFalso) }));
            if (path.EndsWith("/api/Correo/Enviar", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200", mensaje = "Correo encolado" }));
            if (path.EndsWith("/api/Correo/Rastreo", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new { codigo = "200", estadoCorreo = "ENTREGADO", mensaje = "Entregado al buzón" }));
            return Task.FromResult(JsonResp(HttpStatusCode.NotFound, new { }));
        });

        var (provider, digitalSvc, sp) = CrearServiciosDigitales(context, handler);
        using var _ = sp;
        await SembrarEmpresaDigitalAsync(context, provider);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var ventaSvc = new VentaService(context, new CorrelativoService(context), motor, new BancosService(context), digitalSvc);
        var venta = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 30,
            ClienteId = 5,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "ART01", IdProductoUnidad = 21, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 116m, MontoMonedaExt = 5800m, TasaDeCambio = 50m } }
        });

        var userClaims = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Role, "AdministradorSistema")
        }, "TestAuth"));

        var ventasCtrl = new VentasController(ventaSvc, context, motor, new EmpresaAccessService(context), new LibroVentasService(context), digitalSvc)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = userClaims } }
        };

        var fileRes = Assert.IsType<FileContentResult>(await ventasCtrl.DescargarPdfDigital(venta.VentaId, 30, CancellationToken.None));
        Assert.Equal("application/pdf", fileRes.ContentType);
        Assert.Equal(pdfFalso, fileRes.FileContents);

        var imprentaCtrl = new ImprentaDigitalController(context, new EmpresaAccessService(context), provider, digitalSvc)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = userClaims } }
        };

        Assert.IsType<OkObjectResult>(await imprentaCtrl.EnviarCorreo(venta.VentaId, 30, new EnviarCorreoDigitalDto { Correos = ["extra@empresa.ve"] }, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await imprentaCtrl.RastrearCorreo(venta.VentaId, 30, CancellationToken.None));

        var log = await context.DocumentosDigitalesLogs.SingleAsync(l => l.VentaId == venta.VentaId);
        Assert.Equal("ENTREGADO", log.EstadoCorreo);
        Assert.NotNull(log.FechaUltimoCorreoUtc);
    }
}
