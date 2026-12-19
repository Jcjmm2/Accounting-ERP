using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Controllers.Contabilidad;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class BancosCuentasPlanCuentasTests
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

    private static (BancosController BancosCtrl, CuentaContableController ContabCtrl) CrearControladores(TytedContext context)
    {
        var user = CrearUsuarioAdmin();
        var access = new EmpresaAccessService(context);
        var bancosService = new BancosService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var planService = new PlanCuentasService(context);

        var bancosCtrl = new BancosController(context, access, bancosService, motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        var contabCtrl = new CuentaContableController(planService, access, context)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        return (bancosCtrl, contabCtrl);
    }

    private static async Task SembrarBaseAsync(TytedContext context)
    {
        context.Empresa.AddRange(
            new Empresa { Id = 1, RazonSocial = "Clínica Alpha", RIF = "J299318337" },
            new Empresa { Id = 2, RazonSocial = "Empresa Beta", RIF = "J400000061" }
        );
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 2, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );

        context.CuentasContables.AddRange(
            new CuentaContable { Id = 10, EmpresaId = 1, CodigoCuenta = "1.1.1", NombreCuenta = "EFECTIVO Y BANCOS", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = false, Nivel = 3, Activa = true },
            new CuentaContable { Id = 11, EmpresaId = 1, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "BANESCO INACTIVO", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = false },
            new CuentaContable { Id = 12, EmpresaId = 1, CodigoCuenta = "110205", NombreCuenta = "MERCANTIL CORRIENTE", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 13, EmpresaId = 1, CodigoCuenta = "1.1.2.90", NombreCuenta = "BOFA ZELLE USD", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 20, EmpresaId = 2, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "BANCO OTRA EMPRESA", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true }
        );
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task CrearCuentaBancaria_RechazaCuentaTituloOInactiva_Con400()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);
        var (bancosCtrl, _) = CrearControladores(context);

        var resTitulo = await bancosCtrl.CrearCuentaBancaria(new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = 10, // EsMovimiento = false
            Banco = "Banesco",
            NumeroCuenta = "0134-0001"
        });
        Assert.IsType<BadRequestObjectResult>(resTitulo);

        var resInactiva = await bancosCtrl.CrearCuentaBancaria(new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = 11, // Activa = false
            Banco = "Banesco",
            NumeroCuenta = "0134-0002"
        });
        Assert.IsType<BadRequestObjectResult>(resInactiva);

        var resOtraEmpresa = await bancosCtrl.CrearCuentaBancaria(new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = 20, // EmpresaId = 2
            Banco = "Banco Ajeno",
            NumeroCuenta = "0105-0001"
        });
        Assert.IsType<BadRequestObjectResult>(resOtraEmpresa);
    }

    [Fact]
    public async Task CrearYEditarCuentaBancaria_RechazaCuentaOcupada409_YPermiteCodigoNo111()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context);
        var (bancosCtrl, contabCtrl) = CrearControladores(context);

        // 1. Crear cuenta bancaria usando código "110205" (sin prefijo 1.1.1.*) y normalizando mayúsculas
        var resCreada = await bancosCtrl.CrearCuentaBancaria(new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = 12,
            Banco = "  banco mercantil ",
            Titular = "  clínica alpha c.a. ",
            NumeroCuenta = "0105-0012-34",
            TipoCuenta = "corriente",
            Moneda = "VES"
        });
        var ok1 = Assert.IsType<OkObjectResult>(resCreada);
        var banco1 = Assert.IsType<CuentaBancaria>(ok1.Value);
        Assert.Equal("BANCO MERCANTIL", banco1.Banco);
        Assert.Equal("CLÍNICA ALPHA C.A.", banco1.Titular);

        // 2. Intentar vincular otra cuenta bancaria a la misma CuentaContableId 12 -> 409 Conflict
        var resDup = await bancosCtrl.CrearCuentaBancaria(new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = 12,
            Banco = "Mercantil 2",
            NumeroCuenta = "0105-9999"
        });
        var conflict = Assert.IsType<ConflictObjectResult>(resDup);
        Assert.Contains("BANCO MERCANTIL", conflict.Value?.ToString() ?? string.Empty);

        // 3. Crear subcuenta rápida desde Contabilidad y reasignarla por PUT /api/Bancos/cuentas/{id}
        var resNuevaCta = await contabCtrl.CrearCuenta(new CuentaContable
        {
            EmpresaId = 1,
            PadreCuentaId = 10,
            CodigoCuenta = "1.1.1.05",
            NombreCuenta = "banesco verde",
            TipoCuenta = "Activo",
            Naturaleza = "D",
            EsMovimiento = true,
            Activa = true
        });
        var okCta = Assert.IsType<OkObjectResult>(resNuevaCta.Result);
        var ctaCreada = Assert.IsType<CuentaContable>(okCta.Value);
        Assert.Equal("BANESCO VERDE", ctaCreada.NombreCuenta);

        // Crear un segundo banco con cuenta 13 primero
        var res2 = await bancosCtrl.CrearCuentaBancaria(new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = 13,
            Banco = "BofA Zelle",
            NumeroCuenta = "zelle@alpha.com",
            Moneda = "USD"
        });
        var banco2 = Assert.IsType<CuentaBancaria>(Assert.IsType<OkObjectResult>(res2).Value);

        // Intentar editar banco2 hacia CuentaContableId 12 (ocupada por banco1) -> 409 Conflict
        var editDup = await bancosCtrl.ActualizarCuentaBancaria(banco2.Id, new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = 12,
            Banco = "BofA Zelle",
            NumeroCuenta = "zelle@alpha.com",
            Moneda = "USD",
            Activa = true
        });
        Assert.IsType<ConflictObjectResult>(editDup);

        // Editar banco1 reasignando a la subcuenta recién creada
        var editOk = await bancosCtrl.ActualizarCuentaBancaria(banco1.Id, new CuentaBancaria
        {
            EmpresaId = 1,
            CuentaContableId = ctaCreada.Id,
            Banco = "banesco actualizado",
            Titular = "nuevo titular",
            NumeroCuenta = "0134-0099",
            TipoCuenta = "CORRIENTE",
            Moneda = "VES",
            Activa = true
        });
        Assert.IsType<OkObjectResult>(editOk);

        var bancoDb = await context.CuentasBancarias.AsNoTracking().SingleAsync(b => b.Id == banco1.Id);
        Assert.Equal(ctaCreada.Id, bancoDb.CuentaContableId);
        Assert.Equal("BANESCO ACTUALIZADO", bancoDb.Banco);
        Assert.Equal("NUEVO TITULAR", bancoDb.Titular);

        // GET /api/Bancos/cuentas devuelve el nombre actualizado del Plan de Cuentas
        var getLista = Assert.IsType<OkObjectResult>(await bancosCtrl.GetCuentasBancarias(1));
        var items = Assert.IsAssignableFrom<IEnumerable<object>>(getLista.Value).ToList();
        Assert.Equal(2, items.Count);
        Assert.Contains(items, x => (x.ToString() ?? "").Contains("BANESCO VERDE"));
    }
}
