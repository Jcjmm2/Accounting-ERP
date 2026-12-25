using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class TicketNoFiscalYStockNegativoTests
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

    private static async Task SembrarBodegonAsync(
        TytedContext context,
        bool permitirFacturarSinStock,
        string formatoEmision = "TICKET_NO_FISCAL",
        decimal stockInicial = 0m,
        decimal costoUnitario = 3.25m)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);

        context.Empresa.Add(new Empresa
        {
            Id = 90,
            RazonSocial = "Bodegón El Navegante C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Contribuyente Especial",
            FormatoEmision = formatoEmision,
            PermitirFacturarSinStock = permitirFacturarSinStock,
            UrlAgenteFiscal = "http://localhost:5180",
            SerialMaquinaFiscal = "Z7C7016811",
            PuertoComFiscal = "COM3",
            MapaMediosPagoFiscalJson = "{\"EFECTIVO_VES\":\"01\",\"EFECTIVO_USD\":\"20\"}"
        });

        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "cajero1", Rol = "FacturacionCaja", PasswordHash = "hash", Activo = true },
            new Usuario { Id = 2, Username = "admin1", Rol = "AdminEmpresa", PasswordHash = "hash", Activo = true }
        );
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 90, RolEnEmpresa = "FacturacionCaja", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 90, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );

        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 90,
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
            new CuentaContable { Id = 1, EmpresaId = 90, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 90, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC Clientes", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 90, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Debito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 90, CodigoCuenta = "4.1.1", NombreCuenta = "Ventas Mercancia", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 90, CodigoCuenta = "2.1.5.02", NombreCuenta = "IGTF Percibido por Enterar (3%)", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 90, NombreConcepto = "Ventas Generales", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 90, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 90, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 90, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 },
            new ConceptoOperacional { Id = 5, EmpresaId = 90, NombreConcepto = "IGTF_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.5.02", CuentaContableId = 5 }
        );

        context.TasasIVA.Add(new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m });
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 90, Nombre = "LICORES" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "LIC02",
            EmpresaId = 90,
            Descripcion = "WHISKY ESCOCES 0.75L",
            DescripcionCorta = "WHISKY ESCOCES 0.75L",
            IdCategoria = 1,
            IdTasaIVA = 2,
            EsServicio = false,
            ControlaInventario = true,
            StockActual = stockInicial,
            CostoUnitarioBase = costoUnitario,
            NaturalezaItem = "PRODUCTO",
            ConceptoOperacionalId = 1
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 601,
            IdUnidad = 1,
            CodigoProd = "LIC02",
            NombreUnidad = "UNIDAD",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 10.00m
        });

        context.Clientes.Add(new Cliente
        {
            Id = 210,
            EmpresaId = 90,
            Nombre = "CARLOS MENDOZA",
            Rif = "V16333444",
            TipoIdentificacion = "CI",
            Direccion = "MATURIN",
            Pais = "VE"
        });

        context.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 90,
            Usuario = "cajero1",
            IsAbierta = true,
            CuentaContableId = 1,
            FechaApertura = hoy
        });

        await context.SaveChangesAsync();
    }

    private static (VentaService ventaSvc, MotorAsientosAutomaticos motor, LibroVentasService libroSvc) CrearServicios(TytedContext ctx)
    {
        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
        var libroSvc = new LibroVentasService(ctx);
        return (ventaSvc, motor, libroSvc);
    }

    [Fact]
    public async Task SinStock_ConInterruptorApagado_EsRechazadoCon400()
    {
        using var ctx = CrearContexto();
        await SembrarBodegonAsync(ctx, permitirFacturarSinStock: false, formatoEmision: "TICKET_NO_FISCAL", stockInicial: 0m);
        var (ventaSvc, motor, libroSvc) = CrearServicios(ctx);

        var controller = new VentasController(ventaSvc, ctx, motor, new EmpresaAccessService(ctx), libroSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario() }
            }
        };

        var venta = new Venta
        {
            EmpresaId = 90,
            ClienteId = 210,
            TasaDeCambio = 50m,
            FormatoEmision = "TICKET_NO_FISCAL",
            MetodoPago = "EFECTIVO_VES",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "LIC02", IdProductoUnidad = 601, Cantidad = 2m, PrecioUnitarioMonedaBase = 10.00m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 23.20m, MontoMonedaExt = 1160.00m, TasaDeCambio = 50m }
            }
        };

        var res = await controller.RegistrarVenta(venta);
        var bad = Assert.IsType<BadRequestObjectResult>(res);
        Assert.Contains("Stock insuficiente", bad.Value?.ToString(), StringComparison.OrdinalIgnoreCase);

        var preRes = await controller.PrevalidarVentaFiscal(venta);
        Assert.IsType<BadRequestObjectResult>(preRes);
    }

    [Fact]
    public async Task SinStockPermitido_EnTicketNoFiscal_GeneraNf_StockNegativo_KardexAlCosto_YExcluyeLibroEIva()
    {
        using var ctx = CrearContexto();
        await SembrarBodegonAsync(ctx, permitirFacturarSinStock: true, formatoEmision: "TICKET_NO_FISCAL", stockInicial: 0m, costoUnitario: 3.25m);
        var (ventaSvc, motor, libroSvc) = CrearServicios(ctx);
        var hoy = DateHelper.GetVenezuelaTime();

        var controller = new VentasController(ventaSvc, ctx, motor, new EmpresaAccessService(ctx), libroSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario() }
            }
        };

        var res = await controller.RegistrarVenta(new Venta
        {
            EmpresaId = 90,
            ClienteId = 210,
            TasaDeCambio = 50m,
            FormatoEmision = "TICKET_NO_FISCAL",
            MetodoPago = "EFECTIVO_VES",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "LIC02", IdProductoUnidad = 601, Cantidad = 2m, PrecioUnitarioMonedaBase = 10.00m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 23.20m, MontoMonedaExt = 1160.00m, TasaDeCambio = 50m }
            }
        });

        var ok = Assert.IsType<OkObjectResult>(res);
        var guardada = Assert.IsType<Venta>(ok.Value);

        Assert.False(guardada.EsDocumentoFiscal);
        Assert.Equal("NF-00000001", guardada.NumeroFactura);
        Assert.Equal("NO_FISCAL", guardada.EstadoFiscal);

        var prod = await ctx.Productos.SingleAsync(p => p.CodigoProd == "LIC02");
        Assert.Equal(-2m, prod.StockActual);

        var kardex = await ctx.InventarioMovimientos.SingleAsync(k => k.EmpresaId == 90 && k.CodigoProd == "LIC02");
        Assert.Equal("SALIDA", kardex.Tipo);
        Assert.Equal(2m, kardex.Cantidad);
        Assert.Equal(3.25m, kardex.CostoUnitarioUSD);

        var movCaja = await ctx.MovimientosCaja.SingleAsync(m => m.OrigenModulo == "VENTA" && m.OrigenId == guardada.VentaId);
        Assert.Equal("INGRESO", movCaja.Tipo);
        Assert.Equal(1160.00m, movCaja.MontoVES);

        var asiento = await ctx.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == guardada.AsientoContableId);
        Assert.Equal(asiento.TotalDebe, asiento.TotalHaber);
        Assert.DoesNotContain(asiento.Detalles, d => d.CuentaContableId == 3); // Cero IVA Débito Fiscal

        var libro = await libroSvc.GenerarLibroVentasAsync(90, hoy.AddDays(-1), hoy.AddDays(1));
        Assert.Empty(libro.Filas);
    }

    [Fact]
    public async Task AnularTicketNoFiscalConStockNegativo_RevierteStockAMenos2ACero_YRevierteCajaSinNc()
    {
        using var ctx = CrearContexto();
        await SembrarBodegonAsync(ctx, permitirFacturarSinStock: true, formatoEmision: "TICKET_NO_FISCAL", stockInicial: 0m);
        var (ventaSvc, motor, libroSvc) = CrearServicios(ctx);

        var controller = new VentasController(ventaSvc, ctx, motor, new EmpresaAccessService(ctx), libroSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario() }
            }
        };

        var resCrear = await controller.RegistrarVenta(new Venta
        {
            EmpresaId = 90,
            ClienteId = 210,
            TasaDeCambio = 50m,
            FormatoEmision = "TICKET_NO_FISCAL",
            MetodoPago = "EFECTIVO_VES",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "LIC02", IdProductoUnidad = 601, Cantidad = 2m, PrecioUnitarioMonedaBase = 10.00m, TasaIVA = 0m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 20.00m, MontoMonedaExt = 1000.00m, TasaDeCambio = 50m }
            }
        });
        var okCrear = Assert.IsType<OkObjectResult>(resCrear);
        var guardada = Assert.IsType<Venta>(okCrear.Value);
        Assert.Equal(-2m, (await ctx.Productos.SingleAsync(p => p.CodigoProd == "LIC02")).StockActual);

        var resAnular = await controller.AnularVenta(guardada.VentaId, new AnularVentaFisicaDto { Motivo = "Reversión operativa" });
        Assert.IsType<OkObjectResult>(resAnular);

        var prodTrasAnular = await ctx.Productos.SingleAsync(p => p.CodigoProd == "LIC02");
        Assert.Equal(0m, prodTrasAnular.StockActual);

        var movCaja = await ctx.MovimientosCaja.SingleAsync(m => m.OrigenModulo == "VENTA" && m.OrigenId == guardada.VentaId);
        Assert.Equal("ANULADO", movCaja.EstadoLiquidacion);

        var ventaTrasAnular = await ctx.Ventas.SingleAsync(v => v.VentaId == guardada.VentaId);
        Assert.True(ventaTrasAnular.IsAnulada);
        Assert.Equal("ANULADA_NO_FISCAL", ventaTrasAnular.EstadoFiscal);
        Assert.False(await ctx.Ventas.AnyAsync(v => v.EmpresaId == 90 && v.TipoDocumento == "NC"));
    }

    [Fact]
    public async Task CambiarEntreTicketNoFiscalYMaquinaFiscal_ConservaParametrosHka80_YRestringeSinStockAComercial()
    {
        using var ctx = CrearContexto();
        await SembrarBodegonAsync(ctx, permitirFacturarSinStock: true, formatoEmision: "TICKET_NO_FISCAL");

        var empCtrl = new EmpresaController(ctx, new EmpresaAccessService(ctx))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario(2, "admin1", "AdminEmpresa") }
            }
        };

        var r1 = await empCtrl.UpdateEmpresa(new Empresa
        {
            Id = 90,
            RazonSocial = "Bodegón El Navegante C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Contribuyente Especial",
            FormatoEmision = "MAQUINA_FISCAL",
            PermitirFacturarSinStock = true,
            UrlAgenteFiscal = "http://localhost:5180",
            SerialMaquinaFiscal = "Z7C7016811",
            PuertoComFiscal = "COM3",
            MapaMediosPagoFiscalJson = "{\"EFECTIVO_VES\":\"01\",\"EFECTIVO_USD\":\"20\"}"
        });
        Assert.IsType<OkObjectResult>(r1);

        var empMaq = await ctx.Empresa.AsNoTracking().SingleAsync(e => e.Id == 90);
        Assert.Equal("MAQUINA_FISCAL", empMaq.FormatoEmision);
        Assert.Equal("Z7C7016811", empMaq.SerialMaquinaFiscal);
        Assert.Equal("http://localhost:5180", empMaq.UrlAgenteFiscal);
        Assert.True(empMaq.PermitirFacturarSinStock);

        // Cambiar a CONTABLE debe apagar PermitirFacturarSinStock automáticamente
        var r2 = await empCtrl.UpdateEmpresa(new Empresa
        {
            Id = 90,
            RazonSocial = "Bodegón El Navegante C.A.",
            RIF = "J095186938",
            TipoPerfil = "CONTABLE",
            TipoContribuyente = "Contribuyente Especial",
            FormatoEmision = "FORMA_LIBRE",
            PermitirFacturarSinStock = true,
            UrlAgenteFiscal = "http://localhost:5180",
            SerialMaquinaFiscal = "Z7C7016811",
            PuertoComFiscal = "COM3"
        });
        Assert.IsType<OkObjectResult>(r2);

        var empContable = await ctx.Empresa.AsNoTracking().SingleAsync(e => e.Id == 90);
        Assert.False(empContable.PermitirFacturarSinStock);
    }
}
