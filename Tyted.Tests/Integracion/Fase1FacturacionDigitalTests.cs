using System.Net;
using System.Security.Claims;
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
using Tyted.API.Services;
using Tyted.API.Services.ImprentaDigital;

namespace Tyted.Tests.Integracion;

public class Fase1FacturacionDigitalTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    [Fact]
    public void MontoEnLetrasHelper_ConvierteBolivaresCorrectamente()
    {
        Assert.Equal("CERO BOLÍVARES CON 00/100", MontoEnLetrasHelper.ConvertirBolivares(0m));
        Assert.Equal("UN BOLÍVAR CON 00/100", MontoEnLetrasHelper.ConvertirBolivares(1m));
        Assert.Equal("MIL DOSCIENTOS TREINTA Y CUATRO BOLÍVARES CON 56/100", MontoEnLetrasHelper.ConvertirBolivares(1234.56m));
        Assert.Equal("UN MILLON BOLÍVARES CON 00/100", MontoEnLetrasHelper.ConvertirBolivares(1_000_000m));
    }

    [Fact]
    public void CatalogoTfhkaHelper_MapeaCatalogo11IvaUneceYIdComprador()
    {
        Assert.Equal("01", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("DEPOSITO"));
        Assert.Equal("02", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("PAGO_MOVIL"));
        Assert.Equal("03", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("TRANSFERENCIA"));
        Assert.Equal("05", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("PUNTO_VENTA"));
        Assert.Equal("08", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("EFECTIVO_VES"));
        Assert.Equal("09", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("EFECTIVO_USD"));
        Assert.Equal("11", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("ZELLE"));
        Assert.Equal("99", CatalogoTfhkaHelper.MapearFormaPagoCatalogo11("CASHEA"));

        Assert.Equal("E", CatalogoTfhkaHelper.MapearCodigoImpuestoIva(0m));
        Assert.Equal("R", CatalogoTfhkaHelper.MapearCodigoImpuestoIva(8m));
        Assert.Equal("G", CatalogoTfhkaHelper.MapearCodigoImpuestoIva(16m));
        Assert.Equal("A", CatalogoTfhkaHelper.MapearCodigoImpuestoIva(31m));

        Assert.Equal("ZZ", CatalogoTfhkaHelper.ResolverCodigoUnece(null, "UNIDAD", esServicio: true));
        Assert.Equal("KGM", CatalogoTfhkaHelper.ResolverCodigoUnece(null, "KILO", esServicio: false));
        Assert.Equal("NIU", CatalogoTfhkaHelper.ResolverCodigoUnece(null, "UNIDAD", esServicio: false));

        var conGuion = CatalogoTfhkaHelper.FormatearIdCompradorTfhka("V261592070", "RIF", "CON_GUION_DV");
        Assert.Equal(("V", "26159207-0"), conGuion);
        var sinGuion = CatalogoTfhkaHelper.FormatearIdCompradorTfhka("V261592070", "RIF", "SIN_GUION");
        Assert.Equal(("V", "261592070"), sinGuion);
    }

    [Fact]
    public async Task ImprentaDigitalController_CifraClaveYNoLaExponeEnGetConfig()
    {
        await using var context = CrearContexto();
        context.Empresa.Add(new Empresa
        {
            Id = 10,
            RazonSocial = "Comercializadora Andina C.A.",
            RIF = "J400100101",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "DIGITAL"
        });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", PasswordHash = "x", Activo = true });
        await context.SaveChangesAsync();

        var services = new ServiceCollection();
        services.AddSingleton(context);
        services.AddDataProtection().PersistKeysToDbContext<TytedContext>();
        using var sp = services.BuildServiceProvider();
        var provider = new TfhkaImprentaProvider(
            context,
            new StubHttpClientFactory(),
            sp.GetRequiredService<IDataProtectionProvider>(),
            NullLogger<TfhkaImprentaProvider>.Instance);

        var ctrl = new ImprentaDigitalController(context, new EmpresaAccessService(context), provider);
        ctrl.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, "1"),
                    new Claim(ClaimTypes.Name, "admin"),
                    new Claim(ClaimTypes.Role, "AdministradorSistema")
                }, "TestAuth"))
            }
        };

        var putRes = await ctrl.GuardarConfig(new GuardarConfigImprentaDigitalDto
        {
            EmpresaId = 10,
            Proveedor = "TFHKA",
            Ambiente = "DEMO",
            UsuarioApi = "demo@comercial.com",
            ClaveApi = "MiClaveSecreta123!",
            CodigoMonedaFiscal = "VED",
            FormatoIdComprador = "CON_GUION_DV",
            NotificarCorreoAuto = true,
            Activa = true
        });
        Assert.IsType<OkObjectResult>(putRes);

        var cfgBd = await context.ConfiguracionesImprentaDigital.SingleAsync(c => c.EmpresaId == 10);
        Assert.NotEqual("MiClaveSecreta123!", cfgBd.ClaveApiEncriptada);
        Assert.Equal("MiClaveSecreta123!", provider.DesprotegerClave(cfgBd.ClaveApiEncriptada!));
        Assert.NotEmpty(context.DataProtectionKeys);

        var getRes = Assert.IsType<OkObjectResult>(await ctrl.GetConfig(10));
        var json = JsonSerializer.Serialize(getRes.Value);
        Assert.DoesNotContain("MiClaveSecreta123!", json);
        Assert.DoesNotContain("claveApiEncriptada", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"tieneClaveConfigurada\":true", json);
    }

    [Fact]
    public async Task VentaService_MultiAlicuotaReal_YValidacionesDigitales()
    {
        await using var context = CrearContexto();
        var hoy = DateHelper.GetVenezuelaTime();
        context.Empresa.Add(new Empresa
        {
            Id = 20,
            RazonSocial = "Tienda Express C.A.",
            RIF = "J400200202",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "DIGITAL",
            HabilitarCashea = false
        });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 20,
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
            new CuentaContable { Id = 1, EmpresaId = 20, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 20, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 20, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 20, CodigoCuenta = "4.1.1", NombreCuenta = "Ventas", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true }
        );
        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 20, NombreConcepto = "Ventas Mercancía", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 20, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 20, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 20, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 }
        );
        context.ConfiguracionesImprentaDigital.Add(new ConfiguracionImprentaDigital
        {
            EmpresaId = 20,
            Proveedor = "TFHKA",
            Ambiente = "DEMO",
            Serie = "A",
            NotificarCorreoAuto = true,
            Activa = true
        });
        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m },
            new TasaIVA { IdTasaIVA = 3, Nombre = "Reducida 8%", Porcentaje = 8m }
        );
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 20, Nombre = "GENERAL" });
        context.Productos.AddRange(
            new Producto { CodigoProd = "P8", EmpresaId = 20, Descripcion = "ALIMENTO GRAVADO 8%", IdCategoria = 1, IdTasaIVA = 3, ControlaInventario = false, NaturalezaItem = "PRODUCTO", ConceptoOperacionalId = 1 },
            new Producto { CodigoProd = "P16", EmpresaId = 20, Descripcion = "ARTICULO 16%", IdCategoria = 1, IdTasaIVA = 2, ControlaInventario = false, NaturalezaItem = "PRODUCTO", ConceptoOperacionalId = 1 }
        );
        context.ProductosUnidad.AddRange(
            new ProductosUnidad { IdProductoUnidad = 11, CodigoProd = "P8", NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, PrecioMonedaBase = 100m },
            new ProductosUnidad { IdProductoUnidad = 12, CodigoProd = "P16", NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, PrecioMonedaBase = 100m }
        );
        context.Clientes.AddRange(
            new Cliente { Id = 1, EmpresaId = 20, Nombre = "CLIENTE EVENTUAL", Rif = "V000000000", TipoIdentificacion = "RIF", Direccion = "N/A" },
            new Cliente { Id = 2, EmpresaId = 20, Nombre = "INVERSIONES SUR C.A.", Rif = "J400555666", TipoIdentificacion = "RIF", Direccion = "AV PRINCIPAL", Email = "compras@sur.com", Telefono = "04140001122" }
        );
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var svc = new VentaService(context, new CorrelativoService(context), motor, new BancosService(context));

        // 1. Bloquea Cliente Eventual cuando FormatoEmision = DIGITAL
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 20,
            ClienteId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle> { new() { CodigoProd = "P8", IdProductoUnidad = 11, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 8m } },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 108m, MontoMonedaExt = 5400m, TasaDeCambio = 50m } }
        }));

        // 2. Cliente real con Email/Dirección: calcula IVA real 8% + 16% (24% total = 1200 Bs) y marca PENDIENTE + Serie A
        var vOk = await svc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 20,
            ClienteId = 2,
            TasaDeCambio = 50m,
            FormatoEmision = "DIGITAL",
            MetodoPago = "EFECTIVO_USD",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "P8", IdProductoUnidad = 11, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 8m },
                new() { CodigoProd = "P16", IdProductoUnidad = 12, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 224m, MontoMonedaExt = 11200m, TasaDeCambio = 50m } }
        });

        Assert.Equal(200m, vOk.SubtotalMonedaBase);
        Assert.Equal(24m, vOk.IvaMonedaBase);
        Assert.Equal(224m, vOk.TotalMonedaBase);
        Assert.Equal(10000m, vOk.SubtotalMonedaExt);
        Assert.Equal(1200m, vOk.IvaMonedaExt); // 8% de 5000 (400) + 16% de 5000 (800) = 1200 Bs
        Assert.Equal(11200m, vOk.TotalMonedaExt);
        Assert.Equal("DIGITAL", vOk.FormatoEmision);
        Assert.Equal("PENDIENTE", vOk.EstadoTimbradoDigital);
        Assert.Equal("A", vOk.Serie);
    }
}
