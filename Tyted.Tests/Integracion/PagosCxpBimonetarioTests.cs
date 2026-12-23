using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.DTOs;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class PagosCxpBimonetarioTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearClaims(int userId, string username, string role)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, role)
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public async Task AbonarCXP_EnBolivaresExactos_ConservaMontoBsSinDescuadreYUsaFechaPago()
    {
        await using var context = CrearContexto();
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Prueba", RIF = "J-11111111-1", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin_test", NombreCompleto = "Admin", Rol = "AdminEmpresa", PasswordHash = "x", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });

        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 1,
            Anio = 2026,
            Mes = 12,
            TipoPeriodo = "Mensual",
            Nombre = "Diciembre 2026",
            FechaInicio = new DateTime(2026, 12, 1),
            FechaFin = new DateTime(2026, 12, 31, 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
        });

        var ctaBancoVes = new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.2.1.05", NombreCuenta = "Banesco VES", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true };
        var ctaProv = new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true };
        context.CuentasContables.AddRange(ctaBancoVes, ctaProv);
        await context.SaveChangesAsync();

        var bancoVes = new CuentaBancaria
        {
            EmpresaId = 1,
            Banco = "BANESCO",
            NumeroCuenta = "01340396103963053317",
            Moneda = "VES",
            TipoCuenta = "Corriente",
            Titular = "Clínica Prueba",
            CuentaContableId = ctaBancoVes.Id,
            Activa = true
        };
        context.CuentasBancarias.Add(bancoVes);

        var prov = new Proveedor { EmpresaId = 1, CodigoProv = 10, Razonsocial = "FARMACIA PRUEBA, CA.", RIF = "J095180476" };
        context.Proveedores.Add(prov);

        var compra = new Compra
        {
            EmpresaId = 1,
            CodigoProv = 10,
            Proveedor = prov,
            NumeroFactura = "002136",
            NumeroControl = "00-002136",
            FechaCompra = new DateTime(2026, 12, 18),
            TipoMoneda = "BS",
            TasaDeCambio = 940.0000m,
            TotalMonedaBase = 5.59m,
            TotalMonedaExt = 5254.60m
        };
        context.Compras.Add(compra);
        await context.SaveChangesAsync();

        var cxp = new CuentaPorPagar
        {
            EmpresaId = 1,
            CompraId = compra.Id,
            Compra = compra,
            MontoTotalUSD = 5.59m,
            SaldoPendienteUSD = 5.59m,
            FechaRegistro = new DateTime(2026, 12, 18),
            FechaVencimiento = new DateTime(2026, 12, 30),
            Estado = "Pendiente"
        };
        context.CuentasPorPagar.Add(cxp);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var bancos = new BancosService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var ctrl = new PagosController(context, motor, access, bancos)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(1, "admin_test", "AdminEmpresa") } }
        };

        var fechaPago = new DateTime(2026, 12, 20, 12, 0, 0);
        var res = Assert.IsType<OkObjectResult>(await ctrl.AbonarCXP(new RegistrarAbonoDto
        {
            IdCuenta = cxp.Id,
            MonedaPago = "VES",
            MontoAbonadoBs = 2500.00m,
            MontoAbonadoMonedaBase = 2.63m,
            FechaPago = fechaPago,
            TasaDeCambio = 948.9664m,
            MetodoPago = "Transferencia",
            CuentaBancariaId = bancoVes.Id,
            Referencia = "5263",
            Notas = "Abono parcial en Bs."
        }, empresaId: 1));
        Assert.NotNull(res.Value);

        var abono = await context.AbonosCXP.SingleAsync(a => a.CuentaPorPagarId == cxp.Id);
        Assert.Equal(2500.00m, abono.MontoAbonadoBs);
        Assert.Equal(2.63m, abono.MontoAbonadoMonedaBase);
        Assert.Equal(948.9664m, abono.TasaDeCambio);
        Assert.Equal(fechaPago, abono.FechaAbono);

        var movBanco = await context.MovimientosBancarios.SingleAsync(m => m.OrigenModulo == "CXP" && m.OrigenId == cxp.Id);
        Assert.Equal(2500.00m, movBanco.MontoBs);
        Assert.Equal(2500.00m, movBanco.MontoMonedaCuenta);

        var cxpAct = await context.CuentasPorPagar.SingleAsync(c => c.Id == cxp.Id);
        Assert.Equal(2.96m, cxpAct.SaldoPendienteUSD);
        Assert.Equal("Pendiente", cxpAct.Estado);

        var histRes = Assert.IsType<OkObjectResult>(await ctrl.GetAbonosCXP(cxp.Id, empresaId: 1));
        Assert.Single(Assert.IsAssignableFrom<IEnumerable<object>>(histRes.Value));
    }
}
