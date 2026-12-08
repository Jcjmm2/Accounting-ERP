using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class ErpClinicaBancosLotesTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuarioAdmin()
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(ClaimTypes.Role, "AdminEmpresa")
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<Dictionary<string, int>> SembrarPlanYEmpresaAsync(TytedContext context)
    {
        context.Empresa.Add(new Empresa
        {
            Id = 1,
            RazonSocial = "Clínica Tyted C.A.",
            RIF = "J-12345678-9",
            TipoPerfil = "ERP_CLINICA"
        });
        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Username = "admin",
            Rol = "AdminEmpresa",
            Activo = true
        });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa
        {
            UsuarioId = 1,
            EmpresaId = 1,
            RolEnEmpresa = "AdminEmpresa",
            Activo = true
        });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 1,
            Anio = 2026,
            Mes = 10,
            TipoPeriodo = "Mensual",
            Nombre = "Octubre 2026",
            FechaInicio = new DateTime(2026, 10, 1),
            FechaFin = new DateTime(2026, 10, 31, 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
        });

        var cuentas = new[]
        {
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja General", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "Banco Banesco Bs", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.2.01", NombreCuenta = "Inventario Medicinas", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.02", NombreCuenta = "IVA Crédito Fiscal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Cuentas por Pagar Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.02", NombreCuenta = "ISLR Retenido por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos por Ventas", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.2.01", NombreCuenta = "Comisiones Médicas Clínica", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.1", NombreCuenta = "Compras / Costo", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Gastos Operativos", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 3, Activa = true }
        };
        context.CuentasContables.AddRange(cuentas);
        await context.SaveChangesAsync();

        return cuentas.ToDictionary(c => c.CodigoCuenta, c => c.Id);
    }

    [Fact]
    public async Task CompraACredito_CreaLote_KardexConEmpresaId_CxpYAsientoContable()
    {
        await using var context = CrearContexto();
        await SembrarPlanYEmpresaAsync(context);

        context.Proveedores.Add(new Proveedor
        {
            CodigoProv = 10,
            EmpresaId = 1,
            RIF = "J-99999999-0",
            Razonsocial = "Droguería Farma"
        });
        context.Productos.Add(new Producto
        {
            CodigoProd = "MED-01",
            EmpresaId = 1,
            IdCategoria = 1,
            IdTasaIVA = 1,
            CodigoProv = 10,
            Descripcion = "Amoxicilina 500mg",
            TipoArt = "Bien",
            ControlaInventario = true,
            StockActual = 0m
        });
        var unidad = new ProductosUnidad
        {
            CodigoProd = "MED-01",
            IdUnidad = 1,
            NombreUnidad = "Caja x10",
            CantidadEquivalente = 10m
        };
        context.ProductosUnidad.Add(unidad);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var service = new CompraService(context, motor, bancos);

        var compra = new Compra
        {
            EmpresaId = 1,
            CodigoProv = 10,
            NumeroFactura = "F-1001",
            NumeroControl = "00-1001",
            TipoMoneda = "USD",
            FechaCompra = new DateTime(2026, 10, 15),
            FechaVencimiento = new DateTime(2026, 11, 15),
            EsCredito = true,
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 100m,
            SubtotalMonedaExt = 5000m,
            IvaMonedaBase = 16m,
            IvaMonedaExt = 800m,
            TotalMonedaBase = 116m,
            TotalMonedaExt = 5800m,
            Detalles = new List<CompraDetalle>
            {
                new CompraDetalle
                {
                    EmpresaId = 1,
                    CodigoProd = "MED-01",
                    UnidadCompra = "Caja x10",
                    IdProductoUnidad = unidad.IdProductoUnidad,
                    Cantidad = 2m,
                    NumeroLote = "LOT-2026A",
                    FechaVencimiento = new DateTime(2027, 6, 30),
                    CostoUnitarioMonedaBase = 50m,
                    CostoUnitarioMonedaExt = 2500m,
                    SubtotalLineaMonedaBase = 100m,
                    SubtotalLineaMonedaExt = 5000m,
                    IvaLineaMonedaExt = 800m,
                    TotalLineaMonedaBase = 116m,
                    TotalLineaMonedaExt = 5800m
                }
            }
        };

        var guardada = await service.RegistrarCompraAsync(compra, usuarioId: 1);

        var prod = await context.Productos.FirstAsync(p => p.CodigoProd == "MED-01" && p.EmpresaId == 1);
        Assert.Equal(20m, prod.StockActual);

        var lote = await context.ProductoLotes.SingleAsync();
        Assert.Equal("LOT-2026A", lote.NumeroLote);
        Assert.Equal(20m, lote.StockDisponible);
        Assert.Equal(1, lote.EmpresaId);

        var kardex = await context.InventarioMovimientos.SingleAsync();
        Assert.Equal(1, kardex.EmpresaId);
        Assert.Equal("ENTRADA", kardex.Tipo);
        Assert.Equal(20m, kardex.Cantidad);
        Assert.Equal(lote.Id, kardex.ProductoLoteId);

        var cxp = await context.CuentasPorPagar.SingleAsync();
        Assert.Equal(guardada.Id, cxp.CompraId);
        Assert.Equal(116m, cxp.SaldoPendienteUSD);
        Assert.Equal("Pendiente", cxp.Estado);

        Assert.NotNull(guardada.AsientoContableId);
        var asiento = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == guardada.AsientoContableId);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
        Assert.Equal(5800m, asiento.Detalles.Sum(d => d.Debe));
    }

    [Fact]
    public async Task Venta_DescuentaLoteFEFO_YAnulacion_GeneraAsientoReversionYRestauraLote()
    {
        await using var context = CrearContexto();
        await SembrarPlanYEmpresaAsync(context);

        context.Clientes.Add(new Cliente { Id = 1, EmpresaId = 1, Nombre = "Paciente Prueba", Rif = "V-12345678-0" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "MED-FEFO",
            EmpresaId = 1,
            IdCategoria = 1,
            IdTasaIVA = 1,
            CodigoProv = 1,
            Descripcion = "Paracetamol 500mg",
            TipoArt = "Bien",
            ControlaInventario = true,
            StockActual = 15m
        });
        var unidad = new ProductosUnidad
        {
            CodigoProd = "MED-FEFO",
            IdUnidad = 1,
            NombreUnidad = "Unidad",
            CantidadEquivalente = 1m
        };
        context.ProductosUnidad.Add(unidad);

        var loteVencePronto = new ProductoLote
        {
            EmpresaId = 1,
            CodigoProd = "MED-FEFO",
            NumeroLote = "LOTE-PRONTO",
            FechaVencimiento = new DateTime(2026, 12, 1),
            StockInicial = 5m,
            StockDisponible = 5m,
            Activo = true
        };
        var loteVenceDespues = new ProductoLote
        {
            EmpresaId = 1,
            CodigoProd = "MED-FEFO",
            NumeroLote = "LOTE-LEJOS",
            FechaVencimiento = new DateTime(2027, 12, 1),
            StockInicial = 10m,
            StockDisponible = 10m,
            Activo = true
        };
        context.ProductoLotes.AddRange(loteVenceDespues, loteVencePronto);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);

        var venta = new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 20),
            TasaDeCambio = 50m,
            EsCredito = false,
            SubtotalMonedaBase = 20m,
            SubtotalMonedaExt = 1000m,
            IvaMonedaBase = 0m,
            IvaMonedaExt = 0m,
            TotalMonedaBase = 20m,
            TotalMonedaExt = 1000m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "MED-FEFO",
                    IdProductoUnidad = unidad.IdProductoUnidad,
                    NombreUnidad = "Unidad",
                    Cantidad = 4m,
                    PrecioUnitarioMonedaBase = 5m,
                    PrecioUnitarioMonedaExt = 250m,
                    SubtotalLineaMonedaBase = 20m,
                    SubtotalLineaMonedaExt = 1000m,
                    TotalLineaMonedaBase = 20m,
                    TotalLineaMonedaExt = 1000m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago { MetodoPago = "EFECTIVO_BS", MontoMonedaBase = 20m, MontoMonedaExt = 1000m, TasaDeCambio = 50m }
            }
        };

        var registrada = await ventaService.RegistrarVentaAsync(venta, usuarioId: 1);

        var loteProntoDb = await context.ProductoLotes.FindAsync(loteVencePronto.Id);
        Assert.NotNull(loteProntoDb);
        Assert.Equal(1m, loteProntoDb!.StockDisponible);
        Assert.Equal(loteVencePronto.Id, registrada.Detalles.Single().ProductoLoteId);
        Assert.NotNull(registrada.AsientoContableId);

        // Anular venta debe restaurar lote y generar asiento de reversión
        await ventaService.AnularVentaAsync(registrada.VentaId, usuarioId: 1);

        Assert.True(registrada.IsAnulada);
        Assert.Equal(5m, (await context.ProductoLotes.FindAsync(loteVencePronto.Id))!.StockDisponible);
        Assert.Equal(15m, (await context.Productos.FirstAsync(p => p.CodigoProd == "MED-FEFO")).StockActual);

        var asientos = await context.AsientosContables.Include(a => a.Detalles).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, asientos.Count);
        var original = asientos[0];
        var reversion = asientos[1];
        Assert.Equal(original.Detalles.Sum(d => d.Debe), reversion.Detalles.Sum(d => d.Haber));
        Assert.Equal(original.Detalles.Sum(d => d.Haber), reversion.Detalles.Sum(d => d.Debe));
    }

    [Fact]
    public async Task LiquidacionMedico_RetieneComisionYPagaConBanco_YBloqueaAnulacionDeVenta()
    {
        await using var context = CrearContexto();
        var idsCuentas = await SembrarPlanYEmpresaAsync(context);

        var cuentaBancaria = new CuentaBancaria
        {
            EmpresaId = 1,
            Banco = "Banesco",
            NumeroCuenta = "0134-0001-00-0000001",
            Moneda = "VES",
            CuentaContableId = idsCuentas["1.1.1.2.01"],
            SaldoInicial = 50000m,
            Activa = true
        };
        context.CuentasBancarias.Add(cuentaBancaria);

        context.Clientes.Add(new Cliente { Id = 1, EmpresaId = 1, Nombre = "Paciente", Rif = "V-11111111-1" });
        context.Medicos.Add(new Medico
        {
            Id = 7,
            EmpresaId = 1,
            NombreCompleto = "Dra. Elena Rojas",
            Rif = "V-22222222-2",
            PorcentajeComisionClinica = 20m,
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        });
        context.Productos.Add(new Producto
        {
            CodigoProd = "CONS-01",
            EmpresaId = 1,
            IdCategoria = 1,
            IdTasaIVA = 1,
            CodigoProv = 1,
            Descripcion = "Consulta Cardiología",
            TipoArt = "Servicio",
            ControlaInventario = false
        });

        var venta = new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            NumeroFactura = "00000001",
            FechaVenta = new DateTime(2026, 10, 21),
            TasaDeCambio = 50m,
            EsCredito = false,
            TotalMonedaBase = 100m,
            TotalMonedaExt = 5000m
        };
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();

        var detalle = new VentaDetalle
        {
            VentaId = venta.VentaId,
            CodigoProd = "CONS-01",
            NombreUnidad = "Servicio",
            Cantidad = 1m,
            EsCuentaDeTerceros = true,
            MedicoId = 7,
            TotalLineaMonedaBase = 100m,
            TotalLineaMonedaExt = 5000m
        };
        context.VentasDetalle.Add(detalle);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var controller = new LiquidacionesMedicosController(context, access, motor, bancos)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() }
            }
        };

        var crearRes = await controller.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 1,
            MedicoId = 7,
            VentaDetalleIds = new List<int> { detalle.IdDetalle },
            PorcentajeIslr = 3m,
            AplicaSustraendo = false,
            TasaDeCambio = 50m,
            FechaLiquidacion = new DateTime(2026, 10, 22),
            PagarInmediatamente = true,
            CuentaBancariaId = cuentaBancaria.Id,
            ReferenciaPago = "TRF-9001"
        });

        var okCrear = Assert.IsType<OkObjectResult>(crearRes);
        Assert.NotNull(okCrear.Value);

        var liq = await context.LiquidacionesMedicos.SingleAsync();
        // Bruto = 100 USD / 5000 Bs; Comisión 20% = 20 USD (1000 Bs); Base = 80 USD (4000 Bs); ISLR 3% sobre 4000 = 120 Bs; Neto = 3880 Bs
        Assert.Equal(5000m, liq.TotalBrutoBs);
        Assert.Equal(1000m, liq.MontoComisionClinicaBs);
        Assert.Equal(120m, liq.MontoIslrRetenidoBs);
        Assert.Equal(3880m, liq.NetoAPagarMedicoBs);
        Assert.Equal("Pagada", liq.Estado);
        Assert.NotNull(liq.AsientoLiquidacionId);
        Assert.NotNull(liq.AsientoPagoId);

        var movBanco = await context.MovimientosBancarios.SingleAsync();
        Assert.Equal("EGRESO", movBanco.Tipo);
        Assert.Equal("PAGO_MEDICO", movBanco.TipoMovimiento);
        Assert.Equal(3880m, movBanco.MontoBs);
        Assert.Equal("TRF-9001", movBanco.Referencia);

        // Anular la venta ahora debe ser bloqueado porque existe una liquidación activa
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ventaService.AnularVentaAsync(venta.VentaId, 1));
    }

    [Fact]
    public async Task Bancos_ImportarExtracto_ConciliarAutoYCerrarConciliacion()
    {
        await using var context = CrearContexto();
        var idsCuentas = await SembrarPlanYEmpresaAsync(context);

        var cuenta = new CuentaBancaria
        {
            EmpresaId = 1,
            Banco = "Mercantil",
            NumeroCuenta = "0105-0001-00-0000002",
            Moneda = "VES",
            CuentaContableId = idsCuentas["1.1.1.2.01"],
            SaldoInicial = 10000m,
            Activa = true
        };
        context.CuentasBancarias.Add(cuenta);
        await context.SaveChangesAsync();

        var bancosService = new BancosService(context);
        await bancosService.RegistrarMovimientoAutomaticoAsync(
            empresaId: 1,
            cuentaBancariaId: cuenta.Id,
            cuentaContableId: idsCuentas["1.1.1.2.01"],
            asientoContableId: null,
            fecha: new DateTime(2026, 10, 10),
            tipo: "INGRESO",
            tipoMovimiento: "COBRO_CXC",
            referencia: "REF-7788",
            concepto: "Abono factura",
            origenModulo: "CXC",
            origenId: 50,
            montoBs: 2500m,
            tasaDeCambio: 50m,
            saveChanges: true);

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var controller = new BancosController(context, access, bancosService, motor)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() }
            }
        };

        await controller.ImportarExtracto(new ImportarExtractoDto
        {
            EmpresaId = 1,
            CuentaBancariaId = cuenta.Id,
            Lineas = new List<LineaExtractoInput>
            {
                new LineaExtractoInput
                {
                    Fecha = new DateTime(2026, 10, 11),
                    Referencia = "REF-7788",
                    Descripcion = "Transferencia recibida REF-7788",
                    Abono = 2500m,
                    Cargo = 0m
                }
            }
        });

        var autoRes = await controller.EjecutarConciliacionAutomatica(new EjecutarConciliacionDto
        {
            EmpresaId = 1,
            CuentaBancariaId = cuenta.Id,
            FechaCorte = new DateTime(2026, 10, 31),
            SaldoExtractoBanco = 12500m
        });

        Assert.IsType<OkObjectResult>(autoRes);
        var conc = await context.ConciliacionesBancarias.SingleAsync();
        Assert.Equal(12500m, conc.SaldoLibros);
        Assert.Equal(0m, conc.Diferencia);

        var mov = await context.MovimientosBancarios.SingleAsync();
        Assert.Equal("CONCILIADO", mov.EstadoConciliacion);

        var cerrarRes = await controller.CerrarConciliacion(conc.Id, new CerrarConciliacionDto { Observaciones = "Cuadre OK" });
        Assert.IsType<OkObjectResult>(cerrarRes);
        Assert.Equal("Cerrada", (await context.ConciliacionesBancarias.FindAsync(conc.Id))!.Estado);
    }
}
