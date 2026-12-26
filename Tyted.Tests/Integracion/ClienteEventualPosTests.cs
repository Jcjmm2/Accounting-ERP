using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class ClienteEventualPosTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int usuarioId = 1, string username = "cajero1", string rol = "FacturacionCaja")
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task SembrarEmpresaComercialAsync(TytedContext context, string formatoEmision = "TICKET_NO_FISCAL")
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);

        context.Empresa.Add(new Empresa
        {
            Id = 80,
            RazonSocial = "Bodegón El Navegante C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Ordinario",
            FormatoEmision = formatoEmision
        });

        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "cajero1", Rol = "FacturacionCaja", PasswordHash = "hash", Activo = true },
            new Usuario { Id = 9, Username = "externo", Rol = "FacturacionCaja", PasswordHash = "hash", Activo = true }
        );
        context.UsuariosEmpresas.Add(new UsuarioEmpresa
        {
            UsuarioId = 1,
            EmpresaId = 80,
            RolEnEmpresa = "FacturacionCaja",
            Activo = true
        });

        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 80,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = inicioMes,
            FechaFin = inicioMes.AddMonths(1).AddTicks(-1),
            Estado = "Abierto",
            Cerrado = false
        });

        context.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 80, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 80, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC Clientes", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 80, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Debito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 80, CodigoCuenta = "4.1.1", NombreCuenta = "Ventas Mercancia", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 80, NombreConcepto = "Ventas Generales", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 80, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 80, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 80, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 }
        );

        context.TasasIVA.Add(new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m });
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 80, Nombre = "VIVERES" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "VIV01",
            EmpresaId = 80,
            Descripcion = "CAFE MOLIDO 500G",
            IdCategoria = 1,
            IdTasaIVA = 1,
            EsServicio = false,
            ControlaInventario = true,
            StockActual = 20m,
            NaturalezaItem = "PRODUCTO",
            ConceptoOperacionalId = 1
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 501,
            IdUnidad = 1,
            CodigoProd = "VIV01",
            NombreUnidad = "UNIDAD",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 5.00m
        });

        context.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 80,
            Usuario = "cajero1",
            IsAbierta = true,
            CuentaContableId = 1,
            FechaApertura = hoy
        });

        await context.SaveChangesAsync();
    }

    private static VentaService CrearVentaService(TytedContext ctx)
    {
        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        return new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
    }

    private static Venta CrearVentaBase(int clienteId, string formatoEmision, bool esCredito = false, bool esMixta = false, bool esCashea = false)
    {
        return new Venta
        {
            EmpresaId = 80,
            ClienteId = clienteId,
            CajaSesionId = 1,
            Usuario = "cajero1",
            TasaDeCambio = 50m,
            FormatoEmision = formatoEmision,
            MetodoPago = esCredito ? "CREDITO" : "EFECTIVO_VES",
            EsCredito = esCredito,
            EsVentaMixta = esMixta,
            EsVentaCashea = esCashea,
            SubtotalMonedaBase = 5m,
            TotalMonedaBase = 5m,
            SubtotalMonedaExt = 250m,
            TotalMonedaExt = 250m,
            Pagos = esCredito
                ? new List<VentaPago>()
                : new List<VentaPago>
                {
                    new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 5m, MontoMonedaExt = 250m }
                },
            Detalles = new List<VentaDetalle>
            {
                new()
                {
                    CodigoProd = "VIV01",
                    IdProductoUnidad = 501,
                    NombreUnidad = "UNIDAD",
                    Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 5m,
                    TasaIVA = 0m
                }
            }
        };
    }

    [Fact]
    public async Task EndpointYHelperEventual_SonIdempotentes_YValidanAcceso()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialAsync(ctx);
        var access = new EmpresaAccessService(ctx);
        var ctrl = new ClientesController(ctx, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "cajero1") } }
        };

        var res1 = Assert.IsType<OkObjectResult>(await ctrl.ObtenerOCrearEventual(80));
        var cli1 = Assert.IsType<Cliente>(res1.Value);
        Assert.Equal("V000000000", cli1.Rif);
        Assert.Equal("RIF", cli1.TipoIdentificacion);
        Assert.Equal("CLIENTE EVENTUAL", cli1.Nombre);

        var res2 = Assert.IsType<OkObjectResult>(await ctrl.ObtenerOCrearEventual(80));
        var cli2 = Assert.IsType<Cliente>(res2.Value);
        Assert.Equal(cli1.Id, cli2.Id);
        Assert.Equal(1, await ctx.Clientes.CountAsync(c => c.EmpresaId == 80));

        // Usuario sin acceso a empresa 80 es rechazado (403)
        var ctrlSinAcceso = new ClientesController(ctx, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(9, "externo") } }
        };
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => ctrlSinAcceso.ObtenerOCrearEventual(80));
    }

    [Fact]
    public async Task HelperEventual_ReutilizaConsumidorFinalConGuiones_SinDuplicar()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialAsync(ctx);
        ctx.Clientes.Add(new Cliente
        {
            EmpresaId = 80,
            Nombre = "CONSUMIDOR FINAL",
            Rif = "V-00000000-0",
            TipoIdentificacion = "RIF",
            Direccion = "MATURIN"
        });
        await ctx.SaveChangesAsync();

        var cli = await ClienteEventualHelper.ObtenerOAsegurarClienteEventualAsync(ctx, 80);
        Assert.Equal("CONSUMIDOR FINAL", cli.Nombre);
        Assert.Equal(1, await ctx.Clientes.CountAsync(c => c.EmpresaId == 80));
    }

    [Fact]
    public async Task VentaTicketNoFiscalContado_ConClienteIdCero_AsignaEventualAutomaticamente()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialAsync(ctx, formatoEmision: "TICKET_NO_FISCAL");
        var ventaSvc = CrearVentaService(ctx);

        var venta = CrearVentaBase(clienteId: 0, formatoEmision: "TICKET_NO_FISCAL");
        var creada = await ventaSvc.RegistrarVentaAsync(venta, usuarioId: 1);

        Assert.True(creada.ClienteId > 0);
        var cli = await ctx.Clientes.AsNoTracking().FirstAsync(c => c.Id == creada.ClienteId);
        Assert.Equal("V000000000", cli.Rif);
        Assert.Equal("RIF", cli.TipoIdentificacion);
        Assert.False(creada.EsDocumentoFiscal);
        Assert.StartsWith("NF-", creada.NumeroFactura);
    }

    [Fact]
    public async Task VentaDigitalCreditoMixtoCashea_ConClienteCeroOEventual_EsRechazada()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialAsync(ctx, formatoEmision: "DIGITAL");
        ctx.ConfiguracionesImprentaDigital.Add(new ConfiguracionImprentaDigital
        {
            EmpresaId = 80,
            Activa = true,
            Serie = "00"
        });
        await ctx.SaveChangesAsync();

        var ventaSvc = CrearVentaService(ctx);
        var eventual = await ClienteEventualHelper.ObtenerOAsegurarClienteEventualAsync(ctx, 80);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(0, "DIGITAL"), 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(eventual.Id, "DIGITAL"), 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(0, "FORMA_LIBRE", esCredito: true), 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(eventual.Id, "FORMA_LIBRE", esCredito: true), 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(0, "FORMA_LIBRE", esMixta: true), 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(eventual.Id, "FORMA_LIBRE", esMixta: true), 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(0, "FORMA_LIBRE", esCashea: true), 1));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ventaSvc.RegistrarVentaAsync(CrearVentaBase(eventual.Id, "FORMA_LIBRE", esCashea: true), 1));
    }
}
