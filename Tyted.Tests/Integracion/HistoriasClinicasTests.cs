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

public class HistoriasClinicasTests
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

    private static async Task SembrarEmpresasYUsuariosAsync(TytedContext context)
    {
        context.Empresa.AddRange(
            new Empresa { Id = 1, RazonSocial = "Clínica Salud", RIF = "J-11111111-1", TipoPerfil = "ERP_CLINICA" },
            new Empresa { Id = 2, RazonSocial = "Comercial Contable", RIF = "J-22222222-2", TipoPerfil = "CONTABLE" }
        );

        context.Usuarios.AddRange(
            new Usuario
            {
                Id = 1,
                Username = "admin_clinica",
                NombreCompleto = "Supervisor Clínica",
                Rol = "AdminEmpresa",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("ClaveSuper123!"),
                Activo = true
            },
            new Usuario
            {
                Id = 2,
                Username = "cajero1",
                NombreCompleto = "Cajero Turno",
                Rol = "FacturacionCaja",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Cajero123!"),
                Activo = true
            }
        );

        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 2, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 1, RolEnEmpresa = "FacturacionCaja", Activo = true }
        );

        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task EmpresaClinica_AsignaHistoriaAutomaticaHC000001_YNoAfectaEmpresaContable()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);
        var access = new EmpresaAccessService(context);
        var hcService = new HistoriaClinicaService(context, access);
        var ctrl = new ClientesController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(2, "cajero1", "FacturacionCaja") } }
        };
        var ctrlAdmin = new ClientesController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(1, "admin_clinica", "AdminEmpresa") } }
        };

        var r1 = Assert.IsType<OkObjectResult>(await ctrl.Crear(new Cliente
        {
            EmpresaId = 1, Nombre = "MARÍA PÉREZ", Rif = "V-15000111-1", EsPaciente = false
        }));
        var p1 = Assert.IsType<Cliente>(r1.Value);
        Assert.True(p1.EsPaciente);
        Assert.Equal("HC-000001", p1.NumeroHistoriaClinica);
        Assert.NotNull(p1.HistoriaClinicaId);

        var r2 = Assert.IsType<OkObjectResult>(await ctrl.Crear(new Cliente
        {
            EmpresaId = 1, Nombre = "CARLOS RUIZ", Rif = "V-16000222-2", EsPaciente = true
        }));
        var p2 = Assert.IsType<Cliente>(r2.Value);
        Assert.Equal("HC-000002", p2.NumeroHistoriaClinica);

        // En empresa CONTABLE NO debe autogenerar historia clínica
        var rContable = Assert.IsType<OkObjectResult>(await ctrlAdmin.Crear(new Cliente
        {
            EmpresaId = 2, Nombre = "CLIENTE CONTABLE", Rif = "V-17000333-3", EsPaciente = false
        }));
        var cContable = Assert.IsType<Cliente>(rContable.Value);
        Assert.Null(cContable.NumeroHistoriaClinica);
        Assert.Null(cContable.HistoriaClinicaId);

        Assert.Equal(2, await context.HistoriasClinicas.CountAsync());
        Assert.Equal(2, await context.HistoriasClinicasAuditoria.CountAsync(a => a.TipoEvento == "CREACION"));
    }

    [Fact]
    public async Task CorregirCedula_CajeroRequiereClaveSupervisorValida_YRegistraAuditoria()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);
        var access = new EmpresaAccessService(context);
        var hcService = new HistoriaClinicaService(context, access);
        var clientesCtrl = new ClientesController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(2, "cajero1", "FacturacionCaja") } }
        };
        var hcCtrl = new HistoriasClinicasController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(2, "cajero1", "FacturacionCaja") } }
        };

        var ok = Assert.IsType<OkObjectResult>(await clientesCtrl.Crear(new Cliente
        {
            EmpresaId = 1, Nombre = "JUAN GÓMEZ", Rif = "V-18000444-9", EsPaciente = true
        }));
        var pac = Assert.IsType<Cliente>(ok.Value);

        // Sin clave de supervisor debe rechazarse
        var badSinClave = await hcCtrl.CorregirOFusionar(new CorregirOFusionarHistoriaDto
        {
            EmpresaId = 1, ClienteOrigenId = pac.Id, NuevaCedula = "V-18000444-4", Motivo = "Error de tipeo"
        });
        Assert.IsType<BadRequestObjectResult>(badSinClave);

        // Con clave incorrecta debe rechazarse
        var badClaveMala = await hcCtrl.CorregirOFusionar(new CorregirOFusionarHistoriaDto
        {
            EmpresaId = 1, ClienteOrigenId = pac.Id, NuevaCedula = "V-18000444-4",
            ClaveSupervisor = "Incorrecta", Motivo = "Error de tipeo"
        });
        Assert.IsType<BadRequestObjectResult>(badClaveMala);

        // Con clave válida del supervisor AdminEmpresa debe aprobarse y dejar auditoría
        var okSuper = await hcCtrl.CorregirOFusionar(new CorregirOFusionarHistoriaDto
        {
            EmpresaId = 1, ClienteOrigenId = pac.Id, NuevaCedula = "V-18000444-4",
            ClaveSupervisor = "ClaveSuper123!", Motivo = "Error en último dígito"
        });
        Assert.IsType<OkObjectResult>(okSuper);

        var pacPost = await context.Clientes.SingleAsync(c => c.Id == pac.Id);
        Assert.Equal("V-18000444-4", pacPost.Rif);
        Assert.Equal("HC-000001", pacPost.NumeroHistoriaClinica);

        var audit = await context.HistoriasClinicasAuditoria.SingleAsync(a => a.TipoEvento == "CORRECCION_CEDULA");
        Assert.Equal("V-18000444-9", audit.CedulaAnterior);
        Assert.Equal("V-18000444-4", audit.CedulaNueva);
        Assert.Equal("cajero1", audit.UsuarioSolicitante);
        Assert.Equal("admin_clinica", audit.SupervisorAutorizador);
    }

    [Fact]
    public async Task FusionPacienteDuplicado_TransfiereVentasAnticiposCxC_YRegistraHistoricoAntesDespues()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);
        var access = new EmpresaAccessService(context);
        var hcService = new HistoriaClinicaService(context, access);
        var clientesCtrl = new ClientesController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(1, "admin_clinica", "AdminEmpresa") } }
        };
        var hcCtrl = new HistoriasClinicasController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(1, "admin_clinica", "AdminEmpresa") } }
        };

        var p1 = Assert.IsType<Cliente>(Assert.IsType<OkObjectResult>(await clientesCtrl.Crear(new Cliente
        {
            EmpresaId = 1, Nombre = "ANA TORRES", Rif = "V-11111111-1", EsPaciente = true
        })).Value);

        var pDuplicado = Assert.IsType<Cliente>(Assert.IsType<OkObjectResult>(await clientesCtrl.Crear(new Cliente
        {
            EmpresaId = 1, Nombre = "ANA TORRES (MAL TIPEO)", Rif = "V-11111112-1", EsPaciente = true
        })).Value);

        Assert.Equal("HC-000001", p1.NumeroHistoriaClinica);
        Assert.Equal("HC-000002", pDuplicado.NumeroHistoriaClinica);

        context.Ventas.Add(new Venta
        {
            EmpresaId = 1, ClienteId = pDuplicado.Id, PacienteId = pDuplicado.Id,
            NumeroFactura = "FAC-TEST-99", TasaDeCambio = 100m, TotalMonedaBase = 50m, TotalMonedaExt = 5000m,
            Usuario = "cajero1"
        });
        context.AnticiposPacientes.Add(new AnticipoPaciente
        {
            EmpresaId = 1, PacienteId = pDuplicado.Id, MetodoPago = "EFECTIVO_USD",
            MontoUSD = 30m, MontoVES = 3000m, TasaDeCambio = 100m, SaldoDisponibleUSD = 30m, SaldoDisponibleVES = 3000m,
            Estado = "DISPONIBLE", Usuario = "cajero1"
        });
        context.CuentasPorCobrar.Add(new CuentaPorCobrar
        {
            EmpresaId = 1, VentaId = 1, ClienteDeudorId = pDuplicado.Id,
            MontoTotalUSD = 50m, SaldoPendienteUSD = 50m, Estado = "Pendiente"
        });
        await context.SaveChangesAsync();

        var resFusion = await hcCtrl.CorregirOFusionar(new CorregirOFusionarHistoriaDto
        {
            EmpresaId = 1,
            ClienteOrigenId = pDuplicado.Id,
            HistoriaClinicaDestinoId = p1.HistoriaClinicaId,
            NuevaCedula = "V-11111111-8",
            Motivo = "Fusión de ficha duplicada por error en cédula"
        });
        Assert.IsType<OkObjectResult>(resFusion);

        // El duplicado fue eliminado y todas las operaciones ahora pertenecen al titular de HC-000001
        Assert.Single(await context.Clientes.ToListAsync());
        var titular = await context.Clientes.SingleAsync();
        Assert.Equal(p1.Id, titular.Id);
        Assert.Equal("HC-000001", titular.NumeroHistoriaClinica);
        Assert.Equal("V-11111111-8", titular.Rif);

        var ventaTrans = await context.Ventas.SingleAsync();
        Assert.Equal(p1.Id, ventaTrans.ClienteId);
        Assert.Equal(p1.Id, ventaTrans.PacienteId);

        var antTrans = await context.AnticiposPacientes.SingleAsync();
        Assert.Equal(p1.Id, antTrans.PacienteId);

        var cxcTrans = await context.CuentasPorCobrar.SingleAsync();
        Assert.Equal(p1.Id, cxcTrans.ClienteDeudorId);

        var hcVieja = await context.HistoriasClinicas.SingleAsync(h => h.NumeroHistoria == "HC-000002");
        Assert.False(hcVieja.Activa);

        var auditFusion = await context.HistoriasClinicasAuditoria.SingleAsync(a => a.TipoEvento == "FUSION_PACIENTE");
        Assert.Equal("HC-000002", auditFusion.HistoriaAnterior);
        Assert.Equal("HC-000001", auditFusion.HistoriaNueva);
        Assert.Equal("V-11111112-1", auditFusion.CedulaAnterior);
        Assert.Equal("V-11111111-8", auditFusion.CedulaNueva);
        Assert.Contains("Ventas", auditFusion.RegistrosReasignados);
        Assert.Contains("Anticipos:1", auditFusion.RegistrosReasignados);
    }
}
