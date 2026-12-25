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

public class ValidarSupervisorPosTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int usuarioId, string username, string rol)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<(TytedContext ctx, VentasController ctrl)> PrepararControladorAsync()
    {
        var ctx = CrearContexto();
        ctx.Empresa.Add(new Empresa
        {
            Id = 95,
            RazonSocial = "Bodegón POS C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL"
        });

        ctx.Usuarios.AddRange(
            new Usuario
            {
                Id = 1,
                Username = "cajero1",
                NombreCompleto = "María Cajera",
                Rol = "FacturacionCaja",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Cajero123!"),
                Activo = true
            },
            new Usuario
            {
                Id = 2,
                Username = "admin.pos",
                NombreCompleto = "Carlos Supervisor",
                Rol = "AdminEmpresa",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Sup12345!"),
                Activo = true
            },
            new Usuario
            {
                Id = 3,
                Username = "superadmin",
                NombreCompleto = "Root Sistema",
                Rol = "AdministradorSistema",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Root999!"),
                Activo = true
            }
        );

        ctx.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 95, RolEnEmpresa = "FacturacionCaja", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 95, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );

        await ctx.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
        var ctrl = new VentasController(ventaSvc, ctx, motor, new EmpresaAccessService(ctx), new LibroVentasService(ctx))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "cajero1", "FacturacionCaja") }
            }
        };

        return (ctx, ctrl);
    }

    [Fact]
    public async Task ValidarSupervisor_CredencialesValidasAdminEmpresaYGlobal_Retorna200()
    {
        var (ctx, ctrl) = await PrepararControladorAsync();
        await using var _ = ctx;

        var res1 = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "ADMIN.POS",
            Clave = "Sup12345!",
            Motivo = "Cambio a Nivel 2"
        });
        var ok1 = Assert.IsType<OkObjectResult>(res1);
        Assert.Contains("admin.pos", ok1.Value?.ToString());
        Assert.Contains("Carlos Supervisor", ok1.Value?.ToString());

        var res2 = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "superadmin",
            Clave = "Root999!",
            Motivo = "Precio manual"
        });
        var ok2 = Assert.IsType<OkObjectResult>(res2);
        Assert.Contains("superadmin", ok2.Value?.ToString());
    }

    [Fact]
    public async Task ValidarSupervisor_ContrasenaIncorrecta_Retorna401()
    {
        var (ctx, ctrl) = await PrepararControladorAsync();
        await using var _ = ctx;

        var res = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "admin.pos",
            Clave = "ClaveEquivocada"
        });
        var unauth = Assert.IsType<UnauthorizedObjectResult>(res);
        Assert.Equal(401, unauth.StatusCode);
    }

    [Fact]
    public async Task ValidarSupervisor_UsuarioCajeroSinRolSupervisor_Retorna403()
    {
        var (ctx, ctrl) = await PrepararControladorAsync();
        await using var _ = ctx;

        var res = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "cajero1",
            Clave = "Cajero123!"
        });
        var obj = Assert.IsType<ObjectResult>(res);
        Assert.Equal(403, obj.StatusCode);
    }
}
