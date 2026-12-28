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

public class DashboardComercialTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int id, string username, string rol)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static DashboardController CrearDashboardController(TytedContext ctx, ClaimsPrincipal user)
    {
        var estSvc = new EstadisticasService(ctx);
        var access = new EmpresaAccessService(ctx);
        return new DashboardController(estSvc, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
    }

    private static async Task SembrarEscenarioComercialAsync(TytedContext ctx)
    {
        var hoy = FechaVenezuelaHelper.AhoraVenezuela();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);

        ctx.Empresa.Add(new Empresa
        {
            Id = 17,
            RazonSocial = "BODEGON EL NAVEGANTE C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Ordinario",
            FormatoEmision = "TICKET_NO_FISCAL"
        });

        ctx.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "admin_sys", Rol = "AdministradorSistema", PasswordHash = "h", Activo = true },
            new Usuario { Id = 2, Username = "maria_sup", Rol = "AdminEmpresa", PasswordHash = "h", Activo = true },
            new Usuario { Id = 3, Username = "cajero1", Rol = "FacturacionCaja", PasswordHash = "h", Activo = true },
            new Usuario { Id = 9, Username = "ajeno", Rol = "AdminEmpresa", PasswordHash = "h", Activo = true }
        );
        ctx.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 17, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 3, EmpresaId = 17, RolEnEmpresa = "FacturacionCaja", Activo = true }
        );

        ctx.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 17,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = inicioMes,
            FechaFin = inicioMes.AddMonths(1).AddTicks(-1),
            Estado = "Abierto",
            Cerrado = false
        });

        ctx.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 17, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 17, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC Clientes", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 17, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Debito", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 17, CodigoCuenta = "4.1.1", NombreCuenta = "Ventas Mercancia", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true }
        );

        ctx.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 17, NombreConcepto = "Ventas Generales", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 17, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 17, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 17, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 }
        );

        ctx.TasasIVA.Add(new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m });
        ctx.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        ctx.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 17, Nombre = "LICORES" });

        ctx.Productos.Add(new Producto
        {
            CodigoProd = "RON01",
            EmpresaId = 17,
            Descripcion = "RON ANEJO RESERVA",
            IdCategoria = 1,
            IdTasaIVA = 1,
            EsServicio = false,
            ControlaInventario = true,
            StockActual = 50m,
            CostoUnitarioBase = 8m,
            NaturalezaItem = "PRODUCTO",
            ConceptoOperacionalId = 1
        });
        ctx.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 501,
            IdUnidad = 1,
            CodigoProd = "RON01",
            NombreUnidad = "BOTELLA",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 20.00m,
            Precio2MonedaBase = 17.50m,
            Precio3MonedaBase = 15.00m
        });

        ctx.Clientes.AddRange(
            new Cliente { Id = 10, EmpresaId = 17, Nombre = "CARLOS MENDOZA", Rif = "V123456780", TipoIdentificacion = "V" },
            new Cliente { Id = 11, EmpresaId = 17, Nombre = "DISTRIBUIDORA NORTE C.A.", Rif = "J301112223", TipoIdentificacion = "J" }
        );

        ctx.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 17,
            Usuario = "cajero1",
            IsAbierta = true,
            CuentaContableId = 1,
            FechaApertura = hoy.AddHours(-3)
        });

        await ctx.SaveChangesAsync();
    }

    [Fact]
    public void ResolverNivelPrecio_UsaNivelExplicito_YInfereHistoricoDesdeUnidad()
    {
        var unidad = new ProductosUnidad
        {
            PrecioMonedaBase = 20.00m,
            Precio2MonedaBase = 17.50m,
            Precio3MonedaBase = 15.00m
        };

        Assert.Equal("P1", EstadisticasService.ResolverNivelPrecio("p1", 12m, unidad));
        Assert.Equal("P2", EstadisticasService.ResolverNivelPrecio("2", 99m, unidad));
        Assert.Equal("P3", EstadisticasService.ResolverNivelPrecio("P3", 99m, unidad));
        Assert.Equal("MANUAL", EstadisticasService.ResolverNivelPrecio("manual", 20m, unidad));

        // Inferencia histórica (NivelPrecio == null)
        Assert.Equal("P1", EstadisticasService.ResolverNivelPrecio(null, 20.01m, unidad));
        Assert.Equal("P2", EstadisticasService.ResolverNivelPrecio(null, 17.50m, unidad));
        Assert.Equal("P3", EstadisticasService.ResolverNivelPrecio(null, 15.00m, unidad));
        Assert.Equal("MANUAL", EstadisticasService.ResolverNivelPrecio(null, 13.25m, unidad));
        Assert.Equal("P1", EstadisticasService.ResolverNivelPrecio(null, 13.25m, null));
    }

    [Fact]
    public async Task RegistrarVentaAsync_PersisteNivelPrecioYAutorizadorEnDetalle()
    {
        using var ctx = CrearContexto();
        await SembrarEscenarioComercialAsync(ctx);

        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));

        var venta = new Venta
        {
            EmpresaId = 17,
            ClienteId = 11,
            CajaSesionId = 1,
            Usuario = "cajero1",
            TasaDeCambio = 50m,
            FormatoEmision = "TICKET_NO_FISCAL",
            MetodoPago = "EFECTIVO_VES",
            SubtotalMonedaBase = 31.00m,
            TotalMonedaBase = 31.00m,
            TotalAPagarMonedaBase = 31.00m,
            SubtotalMonedaExt = 1550m,
            TotalMonedaExt = 1550m,
            TotalAPagarMonedaExt = 1550m,
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = "EFECTIVO_VES",
                    TasaDeCambio = 50m,
                    MontoMonedaBase = 31.00m,
                    MontoMonedaExt = 1550m
                }
            },
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "RON01",
                    IdProductoUnidad = 501,
                    Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 17.50m,
                    SubtotalLineaMonedaBase = 17.50m,
                    TotalLineaMonedaBase = 17.50m,
                    PrecioUnitarioMonedaExt = 875m,
                    SubtotalLineaMonedaExt = 875m,
                    TotalLineaMonedaExt = 875m,
                    NivelPrecio = null // Debe inferir P2 desde ProductosUnidad
                },
                new VentaDetalle
                {
                    CodigoProd = "RON01",
                    IdProductoUnidad = 501,
                    Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 13.50m,
                    SubtotalLineaMonedaBase = 13.50m,
                    TotalLineaMonedaBase = 13.50m,
                    PrecioUnitarioMonedaExt = 675m,
                    SubtotalLineaMonedaExt = 675m,
                    TotalLineaMonedaExt = 675m,
                    NivelPrecio = "manual",
                    AutorizadoPorPrecio = "  maria_sup  "
                }
            }
        };

        var guardada = await ventaSvc.RegistrarVentaAsync(venta, usuarioId: 3);

        var detalles = await ctx.VentasDetalle
            .AsNoTracking()
            .Where(d => d.VentaId == guardada.VentaId)
            .OrderBy(d => d.IdDetalle)
            .ToListAsync();

        Assert.Equal(2, detalles.Count);
        Assert.Equal("P2", detalles[0].NivelPrecio);
        Assert.Null(detalles[0].AutorizadoPorPrecio);
        Assert.Equal("MANUAL", detalles[1].NivelPrecio);
        Assert.Equal("maria_sup", detalles[1].AutorizadoPorPrecio);
    }

    [Fact]
    public async Task DashboardController_GetResumenYDetalle_ExcluyeFiscalesYAnuladas_YAgrupaClientesYNiveles()
    {
        using var ctx = CrearContexto();
        await SembrarEscenarioComercialAsync(ctx);
        var hoy = FechaVenezuelaHelper.AhoraVenezuela();

        // Venta válida 1: Cliente 10 - P1 ($20 / Bs 1000) + P2 histórico inferido ($17.50 / Bs 875) => $37.50 / Bs 1875
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2001,
            EmpresaId = 17,
            ClienteId = 10,
            CajaSesionId = 1,
            Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-40),
            NumeroFactura = "NF-00000001",
            FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false,
            EstadoFiscal = "NO_FISCAL",
            Origen = "POS",
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 37.50m,
            TotalMonedaBase = 37.50m,
            TotalAPagarMonedaBase = 37.50m,
            SubtotalMonedaExt = 1875m,
            TotalMonedaExt = 1875m,
            TotalAPagarMonedaExt = 1875m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "RON01", IdProductoUnidad = 501, Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 20m, SubtotalLineaMonedaBase = 20m, TotalLineaMonedaBase = 20m,
                    PrecioUnitarioMonedaExt = 1000m, SubtotalLineaMonedaExt = 1000m, TotalLineaMonedaExt = 1000m,
                    NivelPrecio = "P1"
                },
                new VentaDetalle
                {
                    CodigoProd = "RON01", IdProductoUnidad = 501, Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 17.50m, SubtotalLineaMonedaBase = 17.50m, TotalLineaMonedaBase = 17.50m,
                    PrecioUnitarioMonedaExt = 875m, SubtotalLineaMonedaExt = 875m, TotalLineaMonedaExt = 875m,
                    NivelPrecio = null // Inferencia histórica a P2
                }
            }
        });

        // Venta válida 2: Cliente 11 - P3 ($15 / Bs 780) + MANUAL ($12.50 / Bs 650) => $27.50 / Bs 1430 (tasa 52)
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2002,
            EmpresaId = 17,
            ClienteId = 11,
            CajaSesionId = 1,
            Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-20),
            NumeroFactura = "NF-00000002",
            FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false,
            EstadoFiscal = "NO_FISCAL",
            Origen = "POS",
            TasaDeCambio = 52m,
            SubtotalMonedaBase = 27.50m,
            TotalMonedaBase = 27.50m,
            TotalAPagarMonedaBase = 27.50m,
            SubtotalMonedaExt = 1430m,
            TotalMonedaExt = 1430m,
            TotalAPagarMonedaExt = 1430m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "RON01", IdProductoUnidad = 501, Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 15m, SubtotalLineaMonedaBase = 15m, TotalLineaMonedaBase = 15m,
                    PrecioUnitarioMonedaExt = 780m, SubtotalLineaMonedaExt = 780m, TotalLineaMonedaExt = 780m,
                    NivelPrecio = "P3",
                    AutorizadoPorPrecio = "maria_sup"
                },
                new VentaDetalle
                {
                    CodigoProd = "RON01", IdProductoUnidad = 501, Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 12.50m, SubtotalLineaMonedaBase = 12.50m, TotalLineaMonedaBase = 12.50m,
                    PrecioUnitarioMonedaExt = 650m, SubtotalLineaMonedaExt = 650m, TotalLineaMonedaExt = 650m,
                    NivelPrecio = "MANUAL",
                    AutorizadoPorPrecio = "admin_sys"
                }
            }
        });

        // Venta 3: Origen Fiscal (debe excluirse)
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2003,
            EmpresaId = 17,
            ClienteId = 10,
            Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-15),
            NumeroFactura = "F-9999",
            Origen = "Fiscal",
            TotalMonedaBase = 100m,
            TotalAPagarMonedaBase = 100m,
            TotalMonedaExt = 5000m,
            TotalAPagarMonedaExt = 5000m
        });

        // Venta 4: Anulada no fiscal (debe excluirse)
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2004,
            EmpresaId = 17,
            ClienteId = 11,
            Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-10),
            NumeroFactura = "NF-00000003",
            EstadoFiscal = "ANULADA_NO_FISCAL",
            IsAnulada = true,
            Origen = "POS",
            TotalMonedaBase = 80m,
            TotalAPagarMonedaBase = 80m,
            TotalMonedaExt = 4000m,
            TotalAPagarMonedaExt = 4000m
        });

        await ctx.SaveChangesAsync();

        var ctrl = CrearDashboardController(ctx, CrearUsuario(2, "maria_sup", "AdminEmpresa"));
        var fechaHoy = hoy.Date;

        // 1. Resumen gerencial
        var resResumen = await ctrl.GetResumen(17, fechaHoy);
        var okResumen = Assert.IsType<OkObjectResult>(resResumen);
        var dtoResumen = Assert.IsType<Tyted.API.Services.DashboardGerencialDTO>(okResumen.Value);

        Assert.Equal("ERP_COMERCIAL", dtoResumen.TipoPerfil);
        Assert.Equal(2, dtoResumen.CantidadFacturasHoy);
        Assert.Equal(65.00m, dtoResumen.TotalVentasHoyUSD);
        Assert.Equal(3305.00m, dtoResumen.TotalVentasHoyBs); // 1875 + 1430 reales, no USD*tasa
        Assert.Equal(4, dtoResumen.VentasPorNivelPrecio.Count);
        Assert.Equal(20.00m, dtoResumen.VentasPorNivelPrecio.First(x => x.Nivel == "P1").TotalUSD);
        Assert.Equal(17.50m, dtoResumen.VentasPorNivelPrecio.First(x => x.Nivel == "P2").TotalUSD);
        Assert.Equal(15.00m, dtoResumen.VentasPorNivelPrecio.First(x => x.Nivel == "P3").TotalUSD);
        Assert.Equal(12.50m, dtoResumen.VentasPorNivelPrecio.First(x => x.Nivel == "MANUAL").TotalUSD);

        // 2. Detalle completo del día
        var resDetalle = await ctrl.GetVentasDiaDetalle(17, fechaHoy, null);
        var okDetalle = Assert.IsType<OkObjectResult>(resDetalle);
        var dtoDetalle = Assert.IsType<VentasDiaDetalleDto>(okDetalle.Value);

        Assert.Equal(2, dtoDetalle.CantidadFacturas);
        Assert.Equal(2, dtoDetalle.CantidadClientes);
        Assert.Equal(2, dtoDetalle.ResumenPorCliente.Count);
        Assert.Equal(2, dtoDetalle.Facturas.Count);

        var cli10 = dtoDetalle.ResumenPorCliente.First(c => c.ClienteId == 10);
        Assert.Equal(37.50m, cli10.TotalUSD);
        Assert.Contains("P1", cli10.NivelesUsados);
        Assert.Contains("P2", cli10.NivelesUsados);

        var p3Detalle = dtoDetalle.PorNivelPrecio.First(n => n.Nivel == "P3");
        var cliP3 = Assert.Single(p3Detalle.Clientes);
        Assert.Equal("DISTRIBUIDORA NORTE C.A.", cliP3.ClienteNombre);
        Assert.Contains("maria_sup", cliP3.Autorizadores);

        // 3. Filtro específico por nivel P3
        var resFiltroP3 = await ctrl.GetVentasDiaDetalle(17, fechaHoy, "P3");
        var okFiltroP3 = Assert.IsType<OkObjectResult>(resFiltroP3);
        var dtoP3 = Assert.IsType<VentasDiaDetalleDto>(okFiltroP3.Value);

        Assert.Equal("P3", dtoP3.NivelFiltro);
        var facturaP3 = Assert.Single(dtoP3.Facturas);
        Assert.Equal(2002, facturaP3.VentaId);
        var itemP3 = Assert.Single(facturaP3.Detalles);
        Assert.Equal("P3", itemP3.NivelPrecio);
        Assert.Equal(15.00m, dtoP3.TotalUSD);
    }

    [Fact]
    public async Task DashboardController_UsuarioSinAccesoEmpresa_LanzaForbiddenAccessException()
    {
        using var ctx = CrearContexto();
        await SembrarEscenarioComercialAsync(ctx);

        var ctrl = CrearDashboardController(ctx, CrearUsuario(9, "ajeno", "AdminEmpresa"));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => ctrl.GetVentasDiaDetalle(17, null, null));
    }
}
