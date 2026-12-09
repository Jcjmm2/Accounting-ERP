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

public class EdicionFechaFiscalAsientosTests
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

    private static async Task<(PeriodoContable Sept, PeriodoContable Oct, PeriodoContable NovCerrado)> SembrarBaseAsync(TytedContext context)
    {
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Empresa Fiscal", RIF = "J-11111111-1" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });

        var sept = new PeriodoContable
        {
            EmpresaId = 1, Anio = 2026, Mes = 9, TipoPeriodo = "Mensual", Nombre = "Septiembre 2026",
            FechaInicio = new DateTime(2026, 9, 1), FechaFin = new DateTime(2026, 9, 30, 23, 59, 59),
            Estado = "Abierto", Cerrado = false
        };
        var oct = new PeriodoContable
        {
            EmpresaId = 1, Anio = 2026, Mes = 10, TipoPeriodo = "Mensual", Nombre = "Octubre 2026",
            FechaInicio = new DateTime(2026, 10, 1), FechaFin = new DateTime(2026, 10, 31, 23, 59, 59),
            Estado = "Abierto", Cerrado = false
        };
        var novCerrado = new PeriodoContable
        {
            EmpresaId = 1, Anio = 2026, Mes = 11, TipoPeriodo = "Mensual", Nombre = "Noviembre 2026",
            FechaInicio = new DateTime(2026, 11, 1), FechaFin = new DateTime(2026, 11, 30, 23, 59, 59),
            Estado = "Cerrado", Cerrado = true
        };
        context.PeriodosContables.AddRange(sept, oct, novCerrado);

        context.CuentasContables.AddRange(
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.2.01", NombreCuenta = "Inventario", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.02", NombreCuenta = "IVA Crédito", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Gastos", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 3, Activa = true }
        );
        await context.SaveChangesAsync();
        return (sept, oct, novCerrado);
    }

    [Fact]
    public async Task CompraContabilizada_EditarFechaMismoMesYCambioDeMes_SincronizaAsientoAutomatico()
    {
        await using var context = CrearContexto();
        var (sept, oct, novCerrado) = await SembrarBaseAsync(context);

        var compra = new Compra
        {
            EmpresaId = 1,
            CodigoProv = 1,
            FechaCompra = new DateTime(2026, 10, 5),
            PeriodoFiscalId = oct.Id,
            FechaRegistroFiscal = new DateTime(2026, 10, 5),
            NumeroFactura = "FAC-001",
            NumeroControl = "00-001",
            TipoMoneda = "VES",
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 100m,
            SubtotalMonedaExt = 5000m,
            IvaMonedaBase = 16m,
            IvaMonedaExt = 800m,
            TotalMonedaBase = 116m,
            TotalMonedaExt = 5800m,
            Origen = "Fiscal",
            EsCredito = true
        };
        context.Compras.Add(compra);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var resAsiento = await motor.GenerarAsientoCompraAsync(compra, usuarioId: 1);
        Assert.True(resAsiento.Generada);
        Assert.NotNull(compra.AsientoContableId);

        var controller = new ComprasController(context, new CompraService(context, motor), motor, new EmpresaAccessService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // 1. Corrección dentro del mismo mes (Octubre 5 -> Octubre 22)
        var resMismoMes = await controller.ActualizarFiscalCompra(compra.Id, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            NumeroControl = "00-001",
            NumeroFactura = "FAC-001",
            Fecha = new DateTime(2026, 10, 22),
            PeriodoFiscalId = oct.Id
        });
        Assert.IsType<OkObjectResult>(resMismoMes.Result);

        var asientoDb = await context.AsientosContables.FindAsync(compra.AsientoContableId);
        Assert.NotNull(asientoDb);
        Assert.Equal(new DateTime(2026, 10, 22), asientoDb!.FechaComprobante.Date);
        Assert.StartsWith("2610", asientoDb.NumeroComprobante);
        Assert.False(asientoDb.FueModificadoManualmente);
        Assert.Contains("(Emisión: 22/10/2026)", asientoDb.Concepto);

        // 2. Corrección cambiando de mes abierto (Octubre -> Septiembre)
        var resCambioMes = await controller.ActualizarFiscalCompra(compra.Id, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            NumeroControl = "00-001",
            NumeroFactura = "FAC-001",
            Fecha = new DateTime(2026, 9, 18),
            PeriodoFiscalId = sept.Id
        });
        Assert.IsType<OkObjectResult>(resCambioMes.Result);

        asientoDb = await context.AsientosContables.FindAsync(compra.AsientoContableId);
        Assert.Equal(sept.Id, asientoDb!.PeriodoContableId);
        Assert.Equal(new DateTime(2026, 9, 18), asientoDb.FechaComprobante.Date);
        Assert.StartsWith("2609", asientoDb.NumeroComprobante);
        Assert.Contains("(Emisión: 18/09/2026)", asientoDb.Concepto);

        // 3. Intentar mover a periodo cerrado (Noviembre) debe rechazarse con BadRequest
        var resCerrado = await controller.ActualizarFiscalCompra(compra.Id, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            NumeroControl = "00-001",
            Fecha = new DateTime(2026, 11, 10),
            PeriodoFiscalId = novCerrado.Id
        });
        Assert.IsType<BadRequestObjectResult>(resCerrado.Result);
    }

    [Fact]
    public async Task GastoContabilizado_EditarFecha_SincronizaAsientoSinAnularYRespetaRetencion()
    {
        await using var context = CrearContexto();
        var (sept, oct, _) = await SembrarBaseAsync(context);

        var gasto = new Gasto
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 10, 8),
            PeriodoFiscalId = oct.Id,
            FechaRegistroFiscal = new DateTime(2026, 10, 8),
            Concepto = "Servicio eléctrico",
            NumeroFactura = "G-100",
            NumeroControl = "00-100",
            TipoTransaccion = "01",
            TasaDeCambio = 50m,
            Monto = 40m,
            MontoMonedaExt = 2000m,
            TotalMonedaExt = 2000m,
            Exento = 2000m
        };
        context.Gastos.Add(gasto);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var resAsiento = await motor.GenerarAsientoGastoAsync(gasto, usuarioId: 1);
        Assert.True(resAsiento.Generada);
        Assert.NotNull(gasto.AsientoContableId);

        var controller = new GastosFiscalesController(context, new EmpresaAccessService(context), motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // Corrección de fecha en el mismo mes (Octubre 8 -> Octubre 25)
        var resOk = await controller.Actualizar(gasto.Id, new ActualizarGastoFiscalDto
        {
            Fecha = new DateTime(2026, 10, 25),
            PeriodoFiscalId = oct.Id,
            NumeroFactura = "G-100",
            NumeroControl = "00-100",
            TipoTransaccion = "01",
            Concepto = "Servicio eléctrico corregido"
        });
        Assert.IsType<OkObjectResult>(resOk);

        var asiento = await context.AsientosContables.FindAsync(gasto.AsientoContableId);
        Assert.NotNull(asiento);
        Assert.Equal(new DateTime(2026, 10, 25), asiento!.FechaComprobante.Date);
        Assert.False(asiento.FueModificadoManualmente);
        Assert.True(await context.AuditoriasContables.AnyAsync(a => a.AsientoContableId == asiento.Id && a.Accion == "Sincronización de fecha"));

        // Con retención ISLR vigente, permite corregir día dentro del mismo periodo pero bloquea cambio a otro periodo
        context.RetencionesIslrEmitidas.Add(new RetencionIslrEmitida
        {
            EmpresaId = 1,
            GastoId = gasto.Id,
            NumeroComprobante = "20261000000001",
            Estado = "Emitida",
            FechaRetencion = new DateTime(2026, 10, 25)
        });
        await context.SaveChangesAsync();

        var resBloqueoPeriodo = await controller.Actualizar(gasto.Id, new ActualizarGastoFiscalDto
        {
            Fecha = new DateTime(2026, 9, 15),
            PeriodoFiscalId = sept.Id,
            NumeroFactura = "G-100",
            NumeroControl = "00-100",
            TipoTransaccion = "01"
        });
        Assert.IsType<BadRequestObjectResult>(resBloqueoPeriodo);
    }

    [Fact]
    public async Task VentaFiscalContabilizada_EditarFechaMismoMesYCambioDeMes_SincronizaAsiento_YPosSeRechaza()
    {
        await using var context = CrearContexto();
        var (sept, oct, novCerrado) = await SembrarBaseAsync(context);
        context.CuentasContables.AddRange(
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true });
        context.Clientes.Add(new Cliente { Id = 1, EmpresaId = 1, Rif = "J-30000001-1", Nombre = "Cliente Fiscal" });
        var conceptoVenta = new ConceptoOperacional
        {
            EmpresaId = 1,
            TipoOperacion = "VENTA",
            NombreConcepto = "Servicios Profesionales",
            CuentaContable = "4.1.1"
        };
        context.ConceptosOperacionales.Add(conceptoVenta);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var ventaService = new VentaService(context, new CorrelativoService(context), motor);

        var ventaFiscal = await ventaService.CrearVentaFiscalAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            NumeroFactura = "FL-100",
            TipoMoneda = "USD",
            TasaDeCambio = 10m,
            Detalles = new List<VentaDetalle>
            {
                new() { ConceptoOperacionalId = conceptoVenta.Id, DescripcionFiscal = "Servicio", Cantidad = 1, PrecioUnitarioMonedaBase = 10m, TasaIVA = 0m }
            }
        });
        Assert.NotNull(ventaFiscal.AsientoContableId);

        var ventaPos = new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            NumeroFactura = "POS-001",
            Origen = "POS",
            TotalMonedaBase = 10m
        };
        context.Ventas.Add(ventaPos);
        await context.SaveChangesAsync();

        var controller = new VentasController(ventaService, context, motor, new EmpresaAccessService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // 1) Cambio de mes Octubre -> Septiembre sincroniza fecha y renumera comprobante (2610... -> 2609...)
        var resCambioMes = await controller.ActualizarFiscalVenta(ventaFiscal.VentaId, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            NumeroFactura = "FL-100",
            Fecha = new DateTime(2026, 9, 18)
        });
        Assert.IsType<OkObjectResult>(resCambioMes.Result);

        var asiento = await context.AsientosContables.FindAsync(ventaFiscal.AsientoContableId);
        Assert.NotNull(asiento);
        Assert.Equal(new DateTime(2026, 9, 18), asiento!.FechaComprobante.Date);
        Assert.StartsWith("2609", asiento.NumeroComprobante);
        Assert.True(await context.AuditoriasContables.AnyAsync(a => a.AsientoContableId == asiento.Id && a.Accion == "Sincronización de fecha"));

        // 2) Mover al periodo cerrado (Noviembre) se rechaza
        var resCerrado = await controller.ActualizarFiscalVenta(ventaFiscal.VentaId, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            NumeroFactura = "FL-100",
            Fecha = novCerrado.FechaInicio.AddDays(3)
        });
        Assert.IsType<BadRequestObjectResult>(resCerrado.Result);

        // 3) Venta POS no permite edición de fecha
        var resPos = await controller.ActualizarFiscalVenta(ventaPos.VentaId, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            Fecha = new DateTime(2026, 10, 12)
        });
        Assert.IsType<BadRequestObjectResult>(resPos.Result);
    }

    [Fact]
    public async Task ResumenVentaFiscal_EditarFechaYCamposFiscales_SincronizaAsientoAutomatico_YRechazaPeriodoCerrado()
    {
        await using var context = CrearContexto();
        var (_, oct, novCerrado) = await SembrarBaseAsync(context);
        context.CuentasContables.AddRange(
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true });
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var access = new EmpresaAccessService(context);
        var controller = new ResumenesVentasFiscalController(context, motor, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        var resumen = new ResumenVentaFiscal
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 10, 10),
            NumeroControlMaquina = "Z1F0001",
            NumeroZ = "0010",
            FacturaDesde = "00000100",
            FacturaHasta = "00000105",
            BaseGravada = 1000m,
            Iva = 160m,
            Total = 1160m
        };
        var resCrear = await controller.PostResumen(resumen);
        Assert.IsType<OkObjectResult>(resCrear.Result);

        var resContab = await controller.Contabilizar(resumen.Id);
        Assert.IsType<OkObjectResult>(resContab);
        Assert.NotNull(resumen.AsientoContableId);

        var resEditMes = await controller.ActualizarFiscal(resumen.Id, new ActualizarResumenVentaFiscalDto
        {
            Fecha = new DateTime(2026, 9, 22),
            TipoTransaccion = "02",
            NumeroZ = "0010",
            FacturaDesde = "00000100",
            FacturaHasta = "00000106"
        });
        Assert.IsType<OkObjectResult>(resEditMes.Result);
        Assert.Equal("02", resumen.TipoTransaccion);
        Assert.Equal("00000106", resumen.FacturaHasta);

        var asiento = await context.AsientosContables.FindAsync(resumen.AsientoContableId);
        Assert.NotNull(asiento);
        Assert.Equal(new DateTime(2026, 9, 22), asiento!.FechaComprobante.Date);
        Assert.StartsWith("2609", asiento.NumeroComprobante);

        var resCerrado = await controller.ActualizarFiscal(resumen.Id, new ActualizarResumenVentaFiscalDto
        {
            Fecha = novCerrado.FechaInicio.AddDays(1),
            TipoTransaccion = "01"
        });
        Assert.IsType<BadRequestObjectResult>(resCerrado.Result);
    }

    [Fact]
    public async Task ResumenZEnCero_DesdeIgualHasta_SeRegistraEnCero_YNoSaltaCorrelativoMaquinaFiscal()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var access = new EmpresaAccessService(context);
        var resController = new ResumenesVentasFiscalController(context, motor, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };
        var maqController = new MaquinasFiscalesController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // Día 1: Z 0162 con ventas (00000930 - 00000939)
        var zConVentas = new ResumenVentaFiscal
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 10, 10),
            NumeroControlMaquina = "Z1F0006326",
            NumeroZ = "0162",
            FacturaDesde = "00000930",
            FacturaHasta = "00000939",
            BaseGravada = 500m,
            Iva = 80m,
            Total = 580m
        };
        Assert.IsType<OkObjectResult>((await resController.PostResumen(zConVentas)).Result);

        // Día 2: Z en cero con rango desigual (00000940 - 00000941) debe rechazarse
        var zCeroInvalido = new ResumenVentaFiscal
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 10, 11),
            NumeroControlMaquina = "Z1F0006326",
            NumeroZ = "0163",
            FacturaDesde = "00000940",
            FacturaHasta = "00000941",
            Total = 0m
        };
        Assert.IsType<BadRequestObjectResult>((await resController.PostResumen(zCeroInvalido)).Result);

        // Día 2: Z en cero válido (Desde == Hasta == 00000939 o 00000940, montos 0)
        var zCeroValido = new ResumenVentaFiscal
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 10, 11),
            NumeroControlMaquina = "Z1F0006326",
            NumeroZ = "0163",
            FacturaDesde = "00000939",
            FacturaHasta = "00000939",
            Total = 0m
        };
        Assert.IsType<OkObjectResult>((await resController.PostResumen(zCeroValido)).Result);

        // Contabilizar Z en cero no crea asiento
        var resContabCero = await resController.Contabilizar(zCeroValido.Id);
        var okContab = Assert.IsType<OkObjectResult>(resContabCero);
        var motorResp = Assert.IsType<MotorAsientosResponse>(okContab.Value);
        Assert.False(motorResp.Generada);

        // Maestro de máquinas: el N° Z avanza a 0164, pero SiguienteFacturaDesde sigue en 00000940
        var maqRes = await maqController.GetPorEmpresa(empresaId: 1);
        var okMaq = Assert.IsType<OkObjectResult>(maqRes);
        var lista = Assert.IsAssignableFrom<IEnumerable<object>>(okMaq.Value).ToList();
        var info = Assert.Single(lista);
        var tipo = info.GetType();
        Assert.Equal("0163", tipo.GetProperty("UltimoNumeroZ")!.GetValue(info));
        Assert.Equal("0164", tipo.GetProperty("SiguienteNumeroZ")!.GetValue(info));
        Assert.Equal("00000939", tipo.GetProperty("UltimaFacturaHasta")!.GetValue(info));
        Assert.Equal("00000940", tipo.GetProperty("SiguienteFacturaDesde")!.GetValue(info));
    }
}
