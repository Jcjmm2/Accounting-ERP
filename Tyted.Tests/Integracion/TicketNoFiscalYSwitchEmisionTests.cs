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

public class TicketNoFiscalYSwitchEmisionTests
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

    private static async Task SembrarEmpresaComercialAsync(
        TytedContext context,
        string formatoEmision = "TICKET_NO_FISCAL",
        string tipoContribuyente = "Contribuyente Especial",
        decimal stockInicial = 10m)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);

        context.Empresa.Add(new Empresa
        {
            Id = 80,
            RazonSocial = "Bodegón El Navegante C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = tipoContribuyente,
            FormatoEmision = formatoEmision,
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
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 80, RolEnEmpresa = "FacturacionCaja", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 80, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );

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
            new CuentaContable { Id = 4, EmpresaId = 80, CodigoCuenta = "4.1.1", NombreCuenta = "Ventas Mercancia", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 80, CodigoCuenta = "2.1.5.02", NombreCuenta = "IGTF Percibido por Enterar (3%)", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 80, NombreConcepto = "Ventas Generales", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 80, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 80, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 80, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 },
            new ConceptoOperacional { Id = 5, EmpresaId = 80, NombreConcepto = "IGTF_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.5.02", CuentaContableId = 5 }
        );

        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 80, Nombre = "LICORES" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "LIC01",
            EmpresaId = 80,
            Descripcion = "RON ANEJO RESERVA 0.70L",
            DescripcionCorta = "RON RESERVA 0.70L",
            IdCategoria = 1,
            IdTasaIVA = 2,
            EsServicio = false,
            ControlaInventario = true,
            StockActual = stockInicial,
            NaturalezaItem = "PRODUCTO",
            ConceptoOperacionalId = 1
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 501,
            IdUnidad = 1,
            CodigoProd = "LIC01",
            NombreUnidad = "UNIDAD",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 5.00m
        });

        context.Clientes.Add(new Cliente
        {
            Id = 200,
            EmpresaId = 80,
            Nombre = "MARIA RODRIGUEZ",
            Rif = "V15222333",
            TipoIdentificacion = "CI",
            Direccion = "MATURIN",
            Pais = "VE"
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

    private static (VentaService ventaSvc, MotorAsientosAutomaticos motor, LibroVentasService libroSvc) CrearServicios(TytedContext ctx)
    {
        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
        var libroSvc = new LibroVentasService(ctx);
        return (ventaSvc, motor, libroSvc);
    }

    [Fact]
    public async Task EmitirTicketNoFiscal_AsignaCorrelativoNf_DescuentaStock_SinIvaNiIgtf_YExcluyeLibroVentas()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialAsync(ctx, formatoEmision: "TICKET_NO_FISCAL", tipoContribuyente: "Contribuyente Especial", stockInicial: 10m);
        var (ventaSvc, _, libroSvc) = CrearServicios(ctx);
        var hoy = DateHelper.GetVenezuelaTime();

        var venta = new Venta
        {
            EmpresaId = 80,
            ClienteId = 200,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "TICKET_NO_FISCAL",
            MetodoPago = "EFECTIVO_USD",
            Usuario = "cajero1",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "LIC01", IdProductoUnidad = 501, Cantidad = 2m, PrecioUnitarioMonedaBase = 5.00m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 11.60m, MontoMonedaExt = 580.00m, TasaDeCambio = 50m }
            }
        };

        var guardada = await ventaSvc.RegistrarVentaAsync(venta, usuarioId: 1);

        Assert.False(guardada.EsDocumentoFiscal);
        Assert.Equal("TICKET_NO_FISCAL", guardada.FormatoEmision);
        Assert.Equal("NO_FISCAL", guardada.EstadoFiscal);
        Assert.Equal("NF-00000001", guardada.NumeroFactura);
        Assert.Null(guardada.NumeroControl);
        Assert.Null(guardada.SerialMaquinaFiscal);
        Assert.Null(guardada.NumeroReporteZ);
        Assert.False(guardada.AplicaIgtf);
        Assert.Equal(0m, guardada.MontoIgtfMonedaBase);
        Assert.Equal(0m, guardada.MontoIgtfMonedaExt);

        // Descontó inventario (10 -> 8) y registró Kardex + Caja
        var producto = await ctx.Productos.SingleAsync(p => p.CodigoProd == "LIC01");
        Assert.Equal(8m, producto.StockActual);
        Assert.NotEmpty(await ctx.MovimientosCaja.Where(m => m.OrigenModulo == "VENTA" && m.OrigenId == guardada.VentaId).ToListAsync());

        // Asiento contable cuadrado y CERO débito fiscal IVA (cuenta 3 = 1.1.5.01)
        var asiento = await ctx.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == guardada.AsientoContableId);
        Assert.Equal(asiento.TotalDebe, asiento.TotalHaber);
        Assert.True(asiento.TotalDebe > 0m);
        Assert.DoesNotContain(asiento.Detalles, d => d.CuentaContableId == 3);
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == 4 && d.Haber == asiento.TotalHaber);

        // Excluido totalmente del Libro de Ventas SENIAT
        var libro = await libroSvc.GenerarLibroVentasAsync(80, hoy.AddDays(-1), hoy.AddDays(1));
        Assert.Empty(libro.Filas);
    }

    [Fact]
    public async Task AnularTicketNoFiscal_SinNcNiSupervisor_RevierteStockCajaYAsiento()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialAsync(ctx, formatoEmision: "TICKET_NO_FISCAL", stockInicial: 10m);
        var (ventaSvc, motor, libroSvc) = CrearServicios(ctx);

        var guardada = await ventaSvc.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 80,
            ClienteId = 200,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "TICKET_NO_FISCAL",
            MetodoPago = "EFECTIVO_VES",
            Usuario = "cajero1",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "LIC01", IdProductoUnidad = 501, Cantidad = 2m, PrecioUnitarioMonedaBase = 5.00m, TasaIVA = 0m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 10.00m, MontoMonedaExt = 500.00m, TasaDeCambio = 50m }
            }
        }, usuarioId: 1);

        // Bloquea emisión de Nota de Crédito fiscal SENIAT sobre ticket no fiscal
        await Assert.ThrowsAsync<InvalidOperationException>(() => ventaSvc.EmitirNotaAjusteAsync(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 80,
            FacturaOrigenId = guardada.VentaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Intento inválido"
        }, 1, "cajero1"));

        var controller = new VentasController(ventaSvc, ctx, motor, new EmpresaAccessService(ctx), libroSvc)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "cajero1", "FacturacionCaja") }
            }
        };

        // Anulación directa como cajero sin ConfirmacionDocumentoNoEntregado ni clave de supervisor
        var res = await controller.AnularVenta(guardada.VentaId, new AnularVentaFisicaDto { Motivo = "Cliente desistió en caja" });
        Assert.IsType<OkObjectResult>(res);

        var anulada = await ctx.Ventas.SingleAsync(v => v.VentaId == guardada.VentaId);
        Assert.True(anulada.IsAnulada);
        Assert.Equal("ANULADA_NO_FISCAL", anulada.EstadoFiscal);

        var producto = await ctx.Productos.SingleAsync(p => p.CodigoProd == "LIC01");
        Assert.Equal(10m, producto.StockActual);

        var movCaja = await ctx.MovimientosCaja.SingleAsync(m => m.OrigenModulo == "VENTA" && m.OrigenId == guardada.VentaId);
        Assert.Equal("ANULADO", movCaja.EstadoLiquidacion);

        var asientos = await ctx.AsientosContables.ToListAsync();
        Assert.Equal(2, asientos.Count);
        Assert.All(asientos, a => Assert.Equal(a.TotalDebe, a.TotalHaber));
    }

    [Fact]
    public async Task UpdateEmpresa_AlternarEntreMaquinaFiscalYTicketNoFiscal_ConservaParametrosHka80()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialAsync(ctx, formatoEmision: "MAQUINA_FISCAL");

        var empCtrl = new EmpresaController(ctx, new EmpresaAccessService(ctx))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario(2, "admin1", "AdminEmpresa") }
            }
        };

        var act1 = await empCtrl.UpdateEmpresa(new Empresa
        {
            Id = 80,
            RazonSocial = "Bodegón El Navegante C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Contribuyente Especial",
            FormatoEmision = "TICKET_NO_FISCAL",
            UrlAgenteFiscal = "http://localhost:5180",
            SerialMaquinaFiscal = "Z7C7016811",
            PuertoComFiscal = "COM3",
            MapaMediosPagoFiscalJson = "{\"EFECTIVO_VES\":\"01\",\"EFECTIVO_USD\":\"20\"}"
        });
        Assert.IsType<OkObjectResult>(act1);

        var enNoFiscal = await ctx.Empresa.AsNoTracking().SingleAsync(e => e.Id == 80);
        Assert.Equal("TICKET_NO_FISCAL", enNoFiscal.FormatoEmision);
        Assert.Equal("Z7C7016811", enNoFiscal.SerialMaquinaFiscal);
        Assert.Equal("http://localhost:5180", enNoFiscal.UrlAgenteFiscal);
        Assert.Equal("COM3", enNoFiscal.PuertoComFiscal);
        Assert.Contains("EFECTIVO_VES", enNoFiscal.MapaMediosPagoFiscalJson);

        var act2 = await empCtrl.UpdateEmpresa(new Empresa
        {
            Id = 80,
            RazonSocial = "Bodegón El Navegante C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Contribuyente Especial",
            FormatoEmision = "MAQUINA_FISCAL",
            UrlAgenteFiscal = "http://localhost:5180",
            SerialMaquinaFiscal = "Z7C7016811",
            PuertoComFiscal = "COM3",
            MapaMediosPagoFiscalJson = "{\"EFECTIVO_VES\":\"01\",\"EFECTIVO_USD\":\"20\"}"
        });
        Assert.IsType<OkObjectResult>(act2);

        var deVueltaFiscal = await ctx.Empresa.AsNoTracking().SingleAsync(e => e.Id == 80);
        Assert.Equal("MAQUINA_FISCAL", deVueltaFiscal.FormatoEmision);
        Assert.Equal("Z7C7016811", deVueltaFiscal.SerialMaquinaFiscal);
        Assert.Equal("http://localhost:5180", deVueltaFiscal.UrlAgenteFiscal);
    }
}
