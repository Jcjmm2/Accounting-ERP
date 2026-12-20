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

public class NotasCreditoDebitoFase2Tests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static VentasController CrearVentasController(
        TytedContext context,
        int usuarioId = 1,
        string username = "supervisor",
        string rol = "AdminEmpresa")
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        var access = new EmpresaAccessService(context);
        var controller = new VentasController(ventaService, context, motor, access, new LibroVentasService(context));

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        return controller;
    }

    private static LiquidacionesMedicosController CrearLiquidacionesController(
        TytedContext context,
        int usuarioId = 1,
        string username = "supervisor",
        string rol = "AdminEmpresa")
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var controller = new LiquidacionesMedicosController(
            context,
            new EmpresaAccessService(context),
            motor,
            new BancosService(context));

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        return controller;
    }

    private static async Task SembrarBaseAsync(TytedContext context)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);
        var finMes = inicioMes.AddMonths(1).AddTicks(-1);

        context.Empresa.Add(new Empresa
        {
            Id = 6,
            RazonSocial = "Clínica Salud Integral C.A.",
            RIF = "J400000061",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = "Ordinario",
            FormatoEmision = "FORMA_LIBRE"
        });
        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "supervisor", Rol = "AdminEmpresa", PasswordHash = BCrypt.Net.BCrypt.HashPassword("ClaveSup123!"), Activo = true },
            new Usuario { Id = 2, Username = "cajero", Rol = "FacturacionCaja", PasswordHash = BCrypt.Net.BCrypt.HashPassword("Cajero123!"), Activo = true }
        );
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 6, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 6, RolEnEmpresa = "FacturacionCaja", Activo = true }
        );
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 6,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = inicioMes,
            FechaFin = finMes,
            Estado = "Abierto",
            Cerrado = false
        });

        context.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 6, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 6, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 6, CodigoCuenta = "1.1.3.02", NombreCuenta = "CxC Cashea", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 6, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 6, CodigoCuenta = "2.1.1.02", NombreCuenta = "ISLR Retenido por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 6, EmpresaId = 6, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 7, EmpresaId = 6, CodigoCuenta = "2.1.4.01", NombreCuenta = "Anticipos de Pacientes", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 8, EmpresaId = 6, CodigoCuenta = "2.1.4.02", NombreCuenta = "Reembolsos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 9, EmpresaId = 6, CodigoCuenta = "4.1.1", NombreCuenta = "Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 10, EmpresaId = 6, CodigoCuenta = "4.1.9.01", NombreCuenta = "Devoluciones y Descuentos en Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 10, EmpresaId = 6, NombreConcepto = "Servicios Médicos", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 9 },
            new ConceptoOperacional { Id = 11, EmpresaId = 6, NombreConcepto = "HONORARIOS_MEDICOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.1.08", CuentaContableId = 6 },
            new ConceptoOperacional { Id = 12, EmpresaId = 6, NombreConcepto = "DEVOLUCIONES_DESCUENTOS_VENTAS", TipoOperacion = "SISTEMA", CuentaContable = "4.1.9.01", CuentaContableId = 10 },
            new ConceptoOperacional { Id = 13, EmpresaId = 6, NombreConcepto = "ANTICIPOS_PACIENTES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.01", CuentaContableId = 7 },
            new ConceptoOperacional { Id = 14, EmpresaId = 6, NombreConcepto = "REEMBOLSOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.02", CuentaContableId = 8 },
            new ConceptoOperacional { Id = 15, EmpresaId = 6, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 16, EmpresaId = 6, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 17, EmpresaId = 6, NombreConcepto = "ISLR_RETENIDO", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.02", CuentaContableId = 5 }
        );

        context.EmpresaConfigs.Add(new EmpresaConfig { EmpresaId = 6, Clave = "UnidadTributariaVigente", Valor = "9" });

        context.Clientes.Add(new Cliente
        {
            Id = 50,
            EmpresaId = 6,
            Nombre = "MARIA RODRIGUEZ",
            Rif = "V15222333",
            TipoIdentificacion = "CI",
            Direccion = "CARACAS",
            EsPaciente = true
        });
        context.Medicos.Add(new Medico
        {
            Id = 70,
            EmpresaId = 6,
            NombreCompleto = "DR. JUAN PEREZ",
            Rif = "V123456789",
            Especialidad = "CARDIOLOGIA",
            PorcentajeComisionClinica = 20m,
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        });
        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );
        context.Categorias.Add(new Categoria { IdCategoria = 20, EmpresaId = 6, Nombre = "SERVICIOS CLINICOS" });
        context.Productos.AddRange(
            new Producto { CodigoProd = "SERV01", EmpresaId = 6, Descripcion = "CONSULTA", IdCategoria = 20, IdTasaIVA = 1, EsServicio = true, ControlaInventario = false, NaturalezaItem = "SERVICIO", CategoriaFiscalClinica = "ATENCION_CLINICA", ConceptoOperacionalId = 10 },
            new Producto { CodigoProd = "INS01", EmpresaId = 6, Descripcion = "KIT QUIRURGICO", IdCategoria = 20, IdTasaIVA = 2, EsServicio = false, ControlaInventario = true, StockActual = 50m, CostoUnitarioBase = 10m, NaturalezaItem = "PRODUCTO", CategoriaFiscalClinica = "GRAVADOS_OTROS", ConceptoOperacionalId = 10 },
            new Producto { CodigoProd = "HON01", EmpresaId = 6, Descripcion = "HONORARIO", IdCategoria = 20, IdTasaIVA = 1, EsServicio = true, ControlaInventario = false, NaturalezaItem = "HONORARIO", CategoriaFiscalClinica = "HONORARIOS_TERCEROS", ConceptoOperacionalId = 11 }
        );
        context.ProductosUnidad.AddRange(
            new ProductosUnidad { IdProductoUnidad = 101, CodigoProd = "SERV01", NombreUnidad = "SERVICIO", CantidadEquivalente = 1m, PrecioMonedaBase = 50m },
            new ProductosUnidad { IdProductoUnidad = 102, CodigoProd = "INS01", NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, PrecioMonedaBase = 20m },
            new ProductosUnidad { IdProductoUnidad = 103, CodigoProd = "HON01", NombreUnidad = "SERVICIO", CantidadEquivalente = 1m, PrecioMonedaBase = 100m }
        );
        context.ProductoLotes.Add(new ProductoLote
        {
            Id = 301,
            EmpresaId = 6,
            CodigoProd = "INS01",
            NumeroLote = "LOTE-01",
            StockInicial = 15m,
            StockDisponible = 10m,
            CostoUnitarioUSD = 10m,
            Activo = true
        });

        context.Ventas.Add(new Venta
        {
            VentaId = 100,
            EmpresaId = 6,
            FechaVenta = hoy,
            TipoDocumento = "FAC",
            EstadoFiscal = "EMITIDA",
            TipoTransaccion = "01",
            NumeroFactura = "000001",
            NumeroControl = "00-000100",
            Origen = "POS",
            FormatoEmision = "FORMA_LIBRE",
            ContieneTerceros = true,
            TasaDeCambio = 50m,
            ClienteId = 50,
            PacienteId = 50,
            Paciente = "MARIA RODRIGUEZ",
            SubtotalMonedaBase = 250m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 266m,
            SubtotalMonedaExt = 12500m,
            IvaMonedaExt = 800m,
            TotalMonedaExt = 13300m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle { IdDetalle = 1001, VentaId = 100, CodigoProd = "SERV01", IdProductoUnidad = 101, NombreUnidad = "SERVICIO", ConceptoOperacionalId = 10, DescripcionSnapshot = "CONSULTA", Cantidad = 1m, TasaIVA = 0m, PrecioUnitarioMonedaBase = 50m, SubtotalLineaMonedaBase = 50m, TotalLineaMonedaBase = 50m, PrecioUnitarioMonedaExt = 2500m, SubtotalLineaMonedaExt = 2500m, TotalLineaMonedaExt = 2500m, NaturalezaItem = "SERVICIO" },
                new VentaDetalle { IdDetalle = 1002, VentaId = 100, CodigoProd = "INS01", IdProductoUnidad = 102, NombreUnidad = "UNIDAD", ConceptoOperacionalId = 10, DescripcionSnapshot = "KIT QUIRURGICO", Cantidad = 5m, TasaIVA = 16m, PrecioUnitarioMonedaBase = 20m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 116m, PrecioUnitarioMonedaExt = 1000m, SubtotalLineaMonedaExt = 5000m, IvaLineaMonedaExt = 800m, TotalLineaMonedaExt = 5800m, NaturalezaItem = "PRODUCTO", ProductoLoteId = 301, NumeroLote = "LOTE-01", CostoUnitarioMonedaBase = 10m },
                new VentaDetalle { IdDetalle = 1003, VentaId = 100, CodigoProd = "HON01", IdProductoUnidad = 103, NombreUnidad = "SERVICIO", ConceptoOperacionalId = 11, DescripcionSnapshot = "HONORARIO", Cantidad = 1m, TasaIVA = 0m, PrecioUnitarioMonedaBase = 100m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 100m, PrecioUnitarioMonedaExt = 5000m, SubtotalLineaMonedaExt = 5000m, TotalLineaMonedaExt = 5000m, EsCuentaDeTerceros = true, MedicoId = 70, MedicoNombre = "DR. JUAN PEREZ", MedicoRif = "V123456789", PorcentajeComisionClinica = 20m, NaturalezaItem = "HONORARIO" }
            }
        });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task NotaCreditoContado_GeneraAnticipo_ReingresaStock_YContabilizaPropioVsTercero()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);
        var ctrl = CrearVentasController(context);

        var res = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Anulación total factura de contado",
            NumeroControl = "00-000101",
            DestinoExcedenteNC = "ANTICIPO"
        });

        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(res).Value);
        Assert.True(nc.AnticipoGeneradoId.HasValue);
        Assert.Equal(266m, nc.MontoAnticipoGeneradoUSD);
        Assert.True(nc.AsientoContableId.HasValue);

        // Anticipo disponible generado para el paciente (sin tocar caja/banco)
        var ant = await context.AnticiposPacientes.FindAsync(nc.AnticipoGeneradoId!.Value);
        Assert.NotNull(ant);
        Assert.Equal("DISPONIBLE", ant!.Estado);
        Assert.Equal(266m, ant.SaldoDisponibleUSD);
        Assert.Equal("NOTA_CREDITO", ant.MetodoPago);
        Assert.Empty(context.MovimientosCaja);

        // Inventario y lote devueltos (+5)
        var prod = await context.Productos.FirstAsync(p => p.CodigoProd == "INS01" && p.EmpresaId == 6);
        var lote = await context.ProductoLotes.FindAsync(301);
        Assert.Equal(55m, prod.StockActual);
        Assert.Equal(15m, lote!.StockDisponible);

        // Asiento separa 4.1.9.01 (7500 Bs), 2.1.1.1.08 (5000 Bs), IVA (800 Bs) contra 2.1.4.01 (13300 Bs)
        var asiento = await context.AsientosContables.Include(a => a.Detalles).FirstAsync(a => a.Id == nc.AsientoContableId!.Value);
        Assert.Equal(13300m, asiento.TotalDebe);
        Assert.Equal(13300m, asiento.TotalHaber);
        Assert.Equal(7500m, asiento.Detalles.Single(d => d.CuentaContableId == 10).Debe); // 4.1.9.01
        Assert.Equal(5000m, asiento.Detalles.Single(d => d.CuentaContableId == 6).Debe);  // 2.1.1.1.08
        Assert.Equal(800m, asiento.Detalles.Single(d => d.CuentaContableId == 4).Debe);   // IVA
        Assert.Equal(13300m, asiento.Detalles.Single(d => d.CuentaContableId == 7).Haber); // Anticipos
    }

    [Fact]
    public async Task NotaCreditoMixta_RebajaCxcPrimero_YExcedenteAReembolso()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);
        context.CuentasPorCobrar.Add(new CuentaPorCobrar
        {
            EmpresaId = 6,
            VentaId = 100,
            TipoCartera = "PACIENTE",
            ClienteDeudorId = 50,
            MontoTotalUSD = 150m,
            SaldoPendienteUSD = 150m,
            TasaOrigenBCV = 50m,
            Estado = "Pendiente"
        });
        await context.SaveChangesAsync();

        var ctrl = CrearVentasController(context);
        var res = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Devolución con reembolso parcial",
            NumeroControl = "00-000101",
            DestinoExcedenteNC = "REEMBOLSO"
        });

        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(res).Value);
        Assert.Equal(150m, nc.RebajaCxcUSD);
        Assert.Equal(116m, nc.MontoReembolsoUSD);
        Assert.Null(nc.AnticipoGeneradoId);

        var cxc = await context.CuentasPorCobrar.FirstAsync(c => c.VentaId == 100);
        Assert.Equal(0m, cxc.SaldoPendienteUSD);
        Assert.Equal("Anulada", cxc.Estado);

        var asiento = await context.AsientosContables.Include(a => a.Detalles).FirstAsync(a => a.Id == nc.AsientoContableId!.Value);
        Assert.Equal(7500m, asiento.Detalles.Single(d => d.CuentaContableId == 2).Haber); // CxC 150 * 50
        Assert.Equal(5800m, asiento.Detalles.Single(d => d.CuentaContableId == 8).Haber); // Reembolso 116 * 50
    }

    [Fact]
    public async Task NotaCreditoParcialYReversoNd_MueveStockLotesYCxc()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);
        context.CuentasPorCobrar.Add(new CuentaPorCobrar
        {
            EmpresaId = 6,
            VentaId = 100,
            TipoCartera = "PACIENTE",
            ClienteDeudorId = 50,
            MontoTotalUSD = 266m,
            SaldoPendienteUSD = 266m,
            TasaOrigenBCV = 50m,
            Estado = "Pendiente"
        });
        await context.SaveChangesAsync();

        var ctrl = CrearVentasController(context);

        // 1. NC parcial devolviendo 2 unidades del kit ($46.40) -> LOTE-01 pasa 10 -> 12; CxC 266 -> 219.60
        var resNc = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_PARCIAL",
            MotivoAjuste = "Devolución 2 kits",
            NumeroControl = "00-000101",
            Lineas = new() { new CrearNotaAjusteLineaDto { DetalleOrigenId = 1002, Cantidad = 2m, ReingresaInventario = true } }
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resNc).Value);

        Assert.Equal(52m, (await context.Productos.FirstAsync(p => p.CodigoProd == "INS01")).StockActual);
        Assert.Equal(12m, (await context.ProductoLotes.FindAsync(301))!.StockDisponible);
        Assert.Equal(219.60m, (await context.CuentasPorCobrar.FirstAsync(c => c.VentaId == 100)).SaldoPendienteUSD);

        // 2. ND reverso de esa NC -> vuelve a descargar 2 unidades y restaura CxC a 266
        var resNd = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            NotaRevertidaId = nc.VentaId,
            TipoDocumento = "ND",
            TipoAjuste = "REVERSO_NC",
            MotivoAjuste = "Reverso NC errónea",
            NumeroControl = "00-000102"
        });
        var nd = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resNd).Value);
        Assert.True(nd.AsientoContableId.HasValue);

        Assert.Equal(50m, (await context.Productos.FirstAsync(p => p.CodigoProd == "INS01")).StockActual);
        Assert.Equal(10m, (await context.ProductoLotes.FindAsync(301))!.StockDisponible);
        Assert.Equal(266m, (await context.CuentasPorCobrar.FirstAsync(c => c.VentaId == 100)).SaldoPendienteUSD);
    }

    [Fact]
    public async Task NotaCreditoHonorarioPendiente_NeteaBaseYRecalculaIslr()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);
        var ctrlVentas = CrearVentasController(context);
        var ctrlLiq = CrearLiquidacionesController(context);

        // NC por descuento del 40% sobre honorario de $100 (sin liquidar) -> neto bruto $60 (3000 Bs)
        await ctrlVentas.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "DESCUENTO",
            MotivoAjuste = "Rebaja honorarios médicos 40%",
            NumeroControl = "00-000101",
            Lineas = new() { new CrearNotaAjusteLineaDto { DetalleOrigenId = 1003, PorcentajeDescuento = 40m } }
        });

        var resLiq = await ctrlLiq.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 6,
            MedicoId = 70,
            VentaDetalleIds = new() { 1003 },
            PorcentajeComisionClinica = 20m,
            PorcentajeIslr = 3m,
            AplicaSustraendo = false,
            TasaDeCambio = 50m,
            PagarInmediatamente = false
        });

        var liq = Assert.IsType<LiquidacionMedico>(Assert.IsType<OkObjectResult>(resLiq).Value);
        Assert.Equal(60m, liq.TotalBrutoUSD);       // 100 - 40
        Assert.Equal(3000m, liq.TotalBrutoBs);      // 5000 - 2000
        Assert.Equal(600m, liq.MontoComisionClinicaBs); // 20% de 3000
        // Neto antes de ISLR = 2400 Bs; 3% ISLR = 72 Bs; Neto a pagar = 2328 Bs
        Assert.Equal(72m, liq.MontoIslrRetenidoBs);
        Assert.Equal(2328m, liq.NetoAPagarMedicoBs);
    }

    [Fact]
    public async Task NotaCreditoHonorarioYaLiquidado_ExigeSupervisor_YGeneraDebitoSinAlterarCierre()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);
        var ctrlLiq = CrearLiquidacionesController(context);

        // Liquidar honorario #1003 ($100) primero
        var liqInicial = Assert.IsType<LiquidacionMedico>(Assert.IsType<OkObjectResult>(
            await ctrlLiq.CrearLiquidacion(new CrearLiquidacionMedicoDto
            {
                EmpresaId = 6,
                MedicoId = 70,
                VentaDetalleIds = new() { 1003 },
                PorcentajeComisionClinica = 20m,
                PorcentajeIslr = 3m,
                AplicaSustraendo = false,
                TasaDeCambio = 50m
            })).Value);
        var netoOriginalLiq = liqInicial.NetoAPagarMedicoBs;

        var ctrlCajero = CrearVentasController(context, usuarioId: 2, username: "cajero", rol: "FacturacionCaja");

        // Sin clave de supervisor -> BadRequest
        var resSinClave = await ctrlCajero.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Anulación posterior",
            NumeroControl = "00-000101"
        });
        Assert.IsType<BadRequestObjectResult>(resSinClave);

        // Con clave válida de supervisor -> crea AjusteHonorarioMedico PENDIENTE sin alterar liqInicial
        var resConClave = await ctrlCajero.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Anulación posterior autorizada",
            NumeroControl = "00-000101",
            ClaveSupervisor = "ClaveSup123!"
        });
        Assert.IsType<OkObjectResult>(resConClave);

        var liqRecargada = await context.LiquidacionesMedicos.FindAsync(liqInicial.Id);
        Assert.Equal(netoOriginalLiq, liqRecargada!.NetoAPagarMedicoBs); // Intacta

        var ajuste = await context.AjustesHonorariosMedicos.SingleAsync(a => a.MedicoId == 70);
        Assert.True(ajuste.YaEstabaLiquidado);
        Assert.Equal(liqInicial.Id, ajuste.LiquidacionOrigenId);
        Assert.Equal("DEBITO_NC", ajuste.TipoAjuste);
        Assert.Equal("PENDIENTE", ajuste.Estado);
        Assert.Equal("supervisor", ajuste.UsuarioAutorizador);
    }

    [Fact]
    public async Task NotaCreditoCasheaLoteCerrado_BloqueaRebajaCashea_YCanalizaAPaciente()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);

        context.LotesLiquidacionCashea.Add(new LoteLiquidacionCashea
        {
            Id = 900,
            EmpresaId = 6,
            NumeroLote = "LOTE-CSH-01",
            Estado = "LIQUIDADO"
        });
        var cxcCashea = new CuentaPorCobrar
        {
            EmpresaId = 6,
            VentaId = 100,
            TipoCartera = "CASHEA",
            ClienteDeudorId = 50,
            MontoTotalUSD = 160m,
            SaldoPendienteUSD = 160m,
            TasaOrigenBCV = 50m,
            Estado = "Pendiente"
        };
        context.CuentasPorCobrar.Add(cxcCashea);
        await context.SaveChangesAsync();

        context.OrdenesCashea.Add(new OrdenCashea
        {
            EmpresaId = 6,
            VentaId = 100,
            CuentaPorCobrarId = cxcCashea.Id,
            NumeroOrdenCashea = "CSH-001",
            LoteLiquidacionCasheaId = 900,
            MontoFacturaUSD = 266m,
            MontoFinanciadoUSD = 160m,
            MontoPendienteUSD = 0m,
            Estado = "LIQUIDADA"
        });
        await context.SaveChangesAsync();

        var ctrlCajero = CrearVentasController(context, usuarioId: 2, username: "cajero", rol: "FacturacionCaja");

        // Bloquea si no tiene supervisor
        var resSinSup = await ctrlCajero.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Devolución Cashea",
            NumeroControl = "00-000101"
        });
        Assert.IsType<BadRequestObjectResult>(resSinSup);

        // Con supervisor: no rebaja CxC Cashea; genera AnticipoPaciente por 266 USD
        var resOk = await ctrlCajero.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Devolución Cashea lote cerrado",
            NumeroControl = "00-000101",
            DestinoExcedenteNC = "ANTICIPO",
            ClaveSupervisor = "ClaveSup123!"
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resOk).Value);

        Assert.Equal(0m, nc.RebajaCxcUSD);
        Assert.Equal(266m, nc.MontoAnticipoGeneradoUSD);
        Assert.Equal(160m, (await context.CuentasPorCobrar.FindAsync(cxcCashea.Id))!.SaldoPendienteUSD); // CxC Cashea intacta
    }

    [Fact]
    public async Task SaldosAjuste_ReflejaCambioDinamicoDeConceptoSistema_YContabilizaEnNuevaCuenta()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);

        var cuentaCustom = new CuentaContable
        {
            Id = 99,
            EmpresaId = 6,
            CodigoCuenta = "2.1.4.99",
            NombreCuenta = "ANTICIPOS ESPECIALES CLINICA",
            TipoCuenta = "Pasivo",
            Naturaleza = "C",
            EsMovimiento = true,
            Nivel = 5,
            Activa = true
        };
        context.CuentasContables.Add(cuentaCustom);

        var conceptoAnt = await context.ConceptosOperacionales.FirstAsync(c => c.EmpresaId == 6 && c.NombreConcepto == "ANTICIPOS_PACIENTES");
        conceptoAnt.CuentaContable = "2.1.4.99";
        conceptoAnt.CuentaContableId = 99;
        await context.SaveChangesAsync();

        var ctrl = CrearVentasController(context);
        var resSaldos = await ctrl.GetSaldosAjusteFactura(100, empresaId: 6);
        var saldos = Assert.IsType<SaldoAjusteFacturaDto>(Assert.IsType<OkObjectResult>(resSaldos.Result).Value);

        var ctaAnt = saldos.CuentasSistemaExcedente.Single(c => c.ClaveSistema == "ANTICIPOS_PACIENTES");
        Assert.True(ctaAnt.Valida);
        Assert.Equal(99, ctaAnt.CuentaContableId);
        Assert.Equal("2.1.4.99", ctaAnt.CodigoCuenta);
        Assert.Equal("ANTICIPOS ESPECIALES CLINICA", ctaAnt.NombreCuenta);

        var resNc = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Prueba cuenta dinámica Conceptos SISTEMA",
            NumeroControl = "00-000105",
            DestinoExcedenteNC = "ANTICIPO"
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resNc).Value);
        var asiento = await context.AsientosContables.Include(a => a.Detalles).FirstAsync(a => a.Id == nc.AsientoContableId!.Value);
        Assert.Equal(13300m, asiento.Detalles.Single(d => d.CuentaContableId == 99).Haber);
    }

    [Fact]
    public async Task NotaCreditoExcedente_RechazaSiSistemaInvalido_YAceptaCuentaManualPlan()
    {
        // 1. Sin cuenta manual y con clave SISTEMA inválida -> BadRequest 400 claro
        await using (var ctxErr = CrearContexto())
        {
            await SembrarBaseAsync(ctxErr);
            var conceptoReem = await ctxErr.ConceptosOperacionales.FirstAsync(c => c.EmpresaId == 6 && c.NombreConcepto == "REEMBOLSOS_POR_PAGAR");
            conceptoReem.CuentaContable = "2.1.9.99"; // No existe en el Plan de Cuentas
            conceptoReem.CuentaContableId = null;
            await ctxErr.SaveChangesAsync();

            var ctrlErr = CrearVentasController(ctxErr);
            var resErr = await ctrlErr.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
            {
                EmpresaId = 6,
                FacturaOrigenId = 100,
                TipoDocumento = "NC",
                TipoAjuste = "ANULACION_TOTAL",
                MotivoAjuste = "Intento sin cuenta válida",
                NumeroControl = "00-000106",
                DestinoExcedenteNC = "REEMBOLSO"
            });
            var bad = Assert.IsType<BadRequestObjectResult>(resErr);
            Assert.Contains("REEMBOLSOS_POR_PAGAR", bad.Value!.ToString()!);
        }

        // 2. Con selección manual de cuenta válida desde Plan de Cuentas -> Éxito
        await using (var ctxOk = CrearContexto())
        {
            await SembrarBaseAsync(ctxOk);
            var conceptoReem = await ctxOk.ConceptosOperacionales.FirstAsync(c => c.EmpresaId == 6 && c.NombreConcepto == "REEMBOLSOS_POR_PAGAR");
            conceptoReem.CuentaContable = "2.1.9.99";
            conceptoReem.CuentaContableId = null;

            ctxOk.CuentasContables.Add(new CuentaContable
            {
                Id = 98,
                EmpresaId = 6,
                CodigoCuenta = "2.1.4.55",
                NombreCuenta = "REEMBOLSOS ESPECIALES GERENCIA",
                TipoCuenta = "Pasivo",
                Naturaleza = "C",
                EsMovimiento = true,
                Nivel = 5,
                Activa = true
            });
            await ctxOk.SaveChangesAsync();

            var ctrlOk = CrearVentasController(ctxOk);
            var resOk = await ctrlOk.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
            {
                EmpresaId = 6,
                FacturaOrigenId = 100,
                TipoDocumento = "NC",
                TipoAjuste = "ANULACION_TOTAL",
                MotivoAjuste = "Reembolso con cuenta manual del Plan",
                NumeroControl = "00-000106",
                DestinoExcedenteNC = "REEMBOLSO",
                CuentaContableExcedenteId = 98
            });
            var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resOk).Value);
            var asiento = await ctxOk.AsientosContables.Include(a => a.Detalles).FirstAsync(a => a.Id == nc.AsientoContableId!.Value);
            Assert.Equal(13300m, asiento.Detalles.Single(d => d.CuentaContableId == 98).Haber);
        }
    }

    [Fact]
    public async Task NotaDebitoDiferencialCambiario_ProrrateaIvaMixto_NoInflaCxcUsd_YAjustaHonorariosBs()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);

        context.CuentasContables.Add(new CuentaContable
        {
            Id = 95,
            EmpresaId = 6,
            CodigoCuenta = "4.2.1.01",
            NombreCuenta = "DIFERENCIAL CAMBIARIO GANANCIA",
            TipoCuenta = "Ingreso",
            Naturaleza = "C",
            EsMovimiento = true,
            Nivel = 4,
            Activa = true
        });
        context.ConceptosOperacionales.Add(new ConceptoOperacional
        {
            Id = 95,
            EmpresaId = 6,
            NombreConcepto = "DIFERENCIAL_CAMBIARIO_GANANCIA",
            TipoOperacion = "SISTEMA",
            CuentaContable = "4.2.1.01",
            CuentaContableId = 95
        });

        var cxc = new CuentaPorCobrar
        {
            EmpresaId = 6,
            VentaId = 100,
            TipoCartera = "PACIENTE",
            ClienteDeudorId = 50,
            MontoTotalUSD = 266m,
            SaldoPendienteUSD = 266m,
            TasaOrigenBCV = 50m,
            TasaUltimaRevaluacionBCV = 50m,
            SaldoRevaluadoBs = 13300m,
            Estado = "Pendiente"
        };
        context.CuentasPorCobrar.Add(cxc);
        await context.SaveChangesAsync();

        var ctrl = CrearVentasController(context);
        var res = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "ND",
            TipoAjuste = "DIFERENCIAL_CAMBIARIO",
            MotivoAjuste = "Diferencial cambiario al cobro tasa BCV 60 vs 50",
            NumeroControl = "00-000110",
            EsDiferencialCambiario = true,
            UsdBaseDiferencial = 266m,
            TasaPagoDiferencial = 60m
        });

        var nd = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(res).Value);
        Assert.True(nd.EsDiferencialCambiario);
        Assert.Equal("ND", nd.TipoDocumento);
        Assert.Equal("02", nd.TipoTransaccion);
        Assert.Equal(0m, nd.TotalMonedaBase);
        Assert.Equal(0m, nd.TotalUSD);
        Assert.Equal(2500m, nd.SubtotalMonedaExt);
        Assert.Equal(160m, nd.IvaMonedaExt);
        Assert.Equal(2660m, nd.TotalMonedaExt);

        // CxC USD no se infla; SaldoRevaluadoBs y TasaUltimaRevaluacionBCV se actualizan
        var cxcAct = await context.CuentasPorCobrar.FindAsync(cxc.Id);
        Assert.Equal(266m, cxcAct!.SaldoPendienteUSD);
        Assert.Equal(15960m, cxcAct.SaldoRevaluadoBs);
        Assert.Equal(60m, cxcAct.TasaUltimaRevaluacionBCV);

        // Stock de INS01 no debe verse alterado por diferencial cambiario puro
        var prod = await context.Productos.FirstAsync(p => p.CodigoProd == "INS01" && p.EmpresaId == 6);
        Assert.Equal(50m, prod.StockActual);

        // Ajuste honorarios medicos en Bs (USD 0)
        var ajusteHon = await context.AjustesHonorariosMedicos.SingleAsync(a => a.NotaAjusteId == nd.VentaId);
        Assert.Equal("CREDITO_ND", ajusteHon.TipoAjuste);
        Assert.Equal(0m, ajusteHon.MontoBrutoUSD);
        Assert.Equal(1000m, ajusteHon.MontoBrutoBs);
        Assert.Equal(800m, ajusteHon.NetoMedicoBs);

        // Asiento balanceado: Debe CxC 2660 | Haber 4.2.1.01 1500 + IVA 160 + Honorarios Terceros 1000
        var asiento = await context.AsientosContables.Include(a => a.Detalles).FirstAsync(a => a.Id == nd.AsientoContableId!.Value);
        Assert.Equal(2660m, asiento.Detalles.Sum(d => d.Debe));
        Assert.Equal(2660m, asiento.Detalles.Sum(d => d.Haber));
        Assert.Equal(1500m, asiento.Detalles.Single(d => d.CuentaContableId == 95).Haber);
        Assert.Equal(160m, asiento.Detalles.Single(d => d.CuentaContableId == 4).Haber);
        Assert.Equal(1000m, asiento.Detalles.Single(d => d.CuentaContableId == 6).Haber);
    }
}
