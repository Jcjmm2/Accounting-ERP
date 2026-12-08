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
}
