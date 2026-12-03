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

namespace Tyted.Tests;

public class MultiTenantIsolationTests
{
    private static (TytedContext Context, ClaimsPrincipal User) CreateFixture(string role)
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new TytedContext(options);
        context.Empresa.AddRange(
            new Empresa { Id = 1, RazonSocial = "Empresa A", RIF = "J-1" },
            new Empresa { Id = 2, RazonSocial = "Empresa B", RIF = "J-2" });
        context.Usuarios.Add(new Usuario
        {
            Id = 10,
            Username = "usuario.a",
            Rol = role,
            Activo = true
        });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa
        {
            UsuarioId = 10,
            EmpresaId = 1,
            RolEnEmpresa = role,
            Activo = true
        });
        context.SaveChanges();

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "10"),
            new Claim(ClaimTypes.Name, "usuario.a"),
            new Claim(ClaimTypes.Role, role)
        }, "Test");
        return (context, new ClaimsPrincipal(identity));
    }

    private static TController WithUser<TController>(TController controller, ClaimsPrincipal user)
        where TController : ControllerBase
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
        return controller;
    }

    [Fact]
    public async Task Productos_Medicos_Facturas_YCxc_NoExponenEmpresaAjena()
    {
        var (context, user) = CreateFixture("Contador");
        await using (context)
        {
            context.Productos.Add(new Producto { CodigoProd = "B-1", Descripcion = "Producto B", EmpresaId = 2 });
            context.Medicos.Add(new Medico { Id = 20, EmpresaId = 2, NombreCompleto = "Médico B", Rif = "V-2" });
            context.Clientes.Add(new Cliente { Id = 21, Nombre = "Cliente B", EmpresaId = 2 });
            var ventaEmpresaB = new Venta { EmpresaId = 2, ClienteId = 21 };
            context.Ventas.Add(ventaEmpresaB);
            context.CuentasPorCobrar.Add(new CuentaPorCobrar { Id = 40, EmpresaId = 2, Estado = "Pendiente" });
            await context.SaveChangesAsync();
            var persistedSale = await context.Ventas.SingleAsync();
            Assert.Equal(2, persistedSale.EmpresaId);

            var access = new EmpresaAccessService(context);
            var productos = WithUser(new ProductosController(context, access), user);
            var medicos = WithUser(new MedicosController(context, access), user);
            var facturas = WithUser(new FacturaController(context, access), user);
            var pagos = WithUser(new PagosController(context, null!, access), user);

            await Assert.ThrowsAsync<ForbiddenAccessException>(() => productos.GetProductos(2));
            await Assert.ThrowsAsync<ForbiddenAccessException>(() => medicos.GetMedicos(2));
            await Assert.ThrowsAsync<ForbiddenAccessException>(() => facturas.GenerarFactura(persistedSale.VentaId));
            await Assert.ThrowsAsync<ForbiddenAccessException>(() => pagos.GetCXCPendientes(2));
        }
    }

    [Fact]
    public async Task LecturasConEmpresaAusente_DevuelvenBadRequest()
    {
        var (context, user) = CreateFixture("Contador");
        await using (context)
        {
            var controller = WithUser(
                new ProductosController(context, new EmpresaAccessService(context)),
                user);

            var result = await controller.GetProductos(0);

            Assert.IsType<BadRequestObjectResult>(result.Result);
        }
    }

    [Fact]
    public async Task VentaYAjusteDeInventario_NoAceptanEmpresaAjena()
    {
        var (context, user) = CreateFixture("FacturacionCaja");
        await using (context)
        {
            var access = new EmpresaAccessService(context);
            var ventas = WithUser(
                new VentasController(null!, context, null!, access),
                user);
            var inventario = WithUser(new InventarioController(context, access), user);

            await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
                ventas.RegistrarVenta(new Venta { EmpresaId = 2 }));
            await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
                inventario.RegistrarAjuste(null!, 2));
        }
    }

    [Fact]
    public async Task Caja_NoPuedeAbrirseEnEmpresaAjena()
    {
        var (context, user) = CreateFixture("FacturacionCaja");
        await using (context)
        {
            var controller = WithUser(
                new VentasController(null!, context, null!, new EmpresaAccessService(context)),
                user);

            await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
                controller.AbrirCaja(new AbrirCajaDto { EmpresaId = 2 }));
        }
    }

    [Fact]
    public async Task RolFacturacionCaja_NoPuedeCerrarPeriodo()
    {
        var (context, user) = CreateFixture("FacturacionCaja");
        await using (context)
        {
            context.PeriodosContables.Add(new PeriodoContable
            {
                Id = 50,
                EmpresaId = 1,
                Anio = DateTime.UtcNow.Year,
                Mes = DateTime.UtcNow.Month,
                Estado = "Abierto"
            });
            await context.SaveChangesAsync();

            var controller = WithUser(
                new PeriodosContablesController(
                    null!,
                    new EmpresaAccessService(context),
                    context),
                user);

            await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
                controller.CerrarPeriodo(50, null));
        }
    }
}
