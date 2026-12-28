using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Middleware;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class PresenciaUsuariosTests
{
    private sealed class StubTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public StubTimeProvider(DateTimeOffset inicio) => _utcNow = inicio;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Avanzar(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearPrincipal(string userId, string username, string rol)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<bool> EvaluarAuthorizeEnMetodoAsync(ClaimsPrincipal user, string nombreMetodo)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        using var sp = services.BuildServiceProvider();

        var policyProvider = sp.GetRequiredService<IAuthorizationPolicyProvider>();
        var authService = sp.GetRequiredService<IAuthorizationService>();

        var tipo = typeof(SistemaPresenciaController);
        var metodo = tipo.GetMethod(nombreMetodo) ?? throw new InvalidOperationException($"Método {nombreMetodo} no encontrado.");
        var attrs = tipo.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Concat(metodo.GetCustomAttributes<AuthorizeAttribute>(inherit: true))
            .ToArray();

        var policy = await AuthorizationPolicy.CombineAsync(policyProvider, attrs);
        if (policy == null) return true;

        var res = await authService.AuthorizeAsync(user, resource: null, policy: policy);
        return res.Succeeded;
    }

    [Fact]
    public void MismaSesion_MiddlewareYHeartbeat_NoDuplicaYConservaContexto()
    {
        var reloj = new StubTimeProvider(new DateTimeOffset(2026, 12, 28, 13, 0, 0, TimeSpan.Zero));
        var svc = new PresenciaUsuariosService(reloj);

        // 1. Middleware registra actividad sin empresaId ni moduloActual
        svc.RegistrarActividadDesdeMiddleware("15", "maria", "AdminEmpresa", "/api/Ventas", "190.10.20.30");
        var activos1 = svc.ObtenerActivos(5);
        Assert.Single(activos1);
        Assert.Null(activos1[0].EmpresaId);

        // 2. Heartbeat fija empresaId = 17 y moduloActual = "pos" sobre la misma clave
        reloj.Avanzar(TimeSpan.FromSeconds(10));
        svc.RegistrarHeartbeat("15", "maria", "AdminEmpresa", 17, "BODEGON EL NAVEGANTE", "pos", "190.10.20.30");
        var activos2 = svc.ObtenerActivos(5);
        Assert.Single(activos2);
        Assert.Equal(17, activos2[0].EmpresaId);
        Assert.Equal("BODEGON EL NAVEGANTE", activos2[0].EmpresaNombre);
        Assert.Equal("pos", activos2[0].ModuloActual);

        // 3. Llamada posterior de middleware actualiza ruta/hora pero NO borra empresaId ni moduloActual
        reloj.Avanzar(TimeSpan.FromSeconds(15));
        svc.RegistrarActividadDesdeMiddleware("15", "maria", "AdminEmpresa", "/api/Productos", "190.10.20.30");
        var activos3 = svc.ObtenerActivos(5);
        Assert.Single(activos3);
        Assert.Equal(17, activos3[0].EmpresaId);
        Assert.Equal("BODEGON EL NAVEGANTE", activos3[0].EmpresaNombre);
        Assert.Equal("pos", activos3[0].ModuloActual);
        Assert.Equal("/api/Productos", activos3[0].UltimaRutaApi);
    }

    [Fact]
    public void FiltradoVentana_ExcluyeAdmin_PurgaMayorA30Min_YToggleMantenimiento()
    {
        var reloj = new StubTimeProvider(new DateTimeOffset(2026, 12, 28, 13, 0, 0, TimeSpan.Zero));
        var svc = new PresenciaUsuariosService(reloj);

        svc.RegistrarHeartbeat("1", "admin", "AdministradorSistema", 17, "BODEGON", "dashboard", "1.1.1.1");
        svc.RegistrarHeartbeat("2", "cajero_antiguo", "FacturacionCaja", 17, "BODEGON", "pos", "2.2.2.2");

        // Avanzamos 12 minutos: cajero_antiguo sale de ventana de 5 min pero sigue dentro de 15 y <30 min
        reloj.Avanzar(TimeSpan.FromMinutes(12));
        svc.RegistrarHeartbeat("1", "admin", "AdministradorSistema", 17, "BODEGON", "dashboard", "1.1.1.1");
        svc.RegistrarHeartbeat("3", "cajero_reciente", "FacturacionCaja", 6, "CLINICA", "facturacion-clinica", "3.3.3.3");

        var ventana5SinAdmin = svc.ObtenerActivos(5, excluirUsername: "admin", excluirUserId: "1");
        Assert.Single(ventana5SinAdmin);
        Assert.Equal("cajero_reciente", ventana5SinAdmin[0].Username);

        var ventana15SinAdmin = svc.ObtenerActivos(15, excluirUsername: "admin", excluirUserId: "1");
        Assert.Equal(2, ventana15SinAdmin.Count);

        // Avanzamos 20 minutos más (cajero_antiguo supera 30 min -> purgado definitivamente)
        reloj.Avanzar(TimeSpan.FromMinutes(20));
        var ventana60 = svc.ObtenerActivos(60);
        Assert.DoesNotContain(ventana60, s => s.Username == "cajero_antiguo");

        // Toggle aviso de mantenimiento
        Assert.False(svc.AvisoMantenimientoActivo);
        var act = svc.ConfigurarAvisoMantenimiento(true, "Deploy en 5 min.", "admin");
        Assert.True(act.Activo);
        Assert.Equal("Deploy en 5 min.", svc.MensajeMantenimiento);
        Assert.Equal("admin", svc.ActivadoPor);

        var desact = svc.ConfigurarAvisoMantenimiento(false, null, "admin");
        Assert.False(desact.Activo);
        Assert.Null(svc.MensajeMantenimiento);
    }

    [Fact]
    public async Task ControladorYMiddleware_Autorizacion403Cajero_200AdminYCajasAbiertas()
    {
        using var ctx = CrearContexto();
        ctx.Empresa.Add(new Empresa { Id = 17, RazonSocial = "BODEGON EL NAVEGANTE", TipoPerfil = "ERP_COMERCIAL" });
        ctx.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 17,
            Usuario = "cajero1",
            FechaApertura = DateTime.Now.AddMinutes(-25),
            IsAbierta = true
        });
        ctx.Ventas.Add(new Venta
        {
            VentaId = 1,
            EmpresaId = 17,
            ClienteId = 1,
            FechaVenta = FechaVenezuelaHelper.AhoraVenezuela().AddMinutes(-7),
            TotalMonedaBase = 10m,
            TotalMonedaExt = 500m
        });
        await ctx.SaveChangesAsync();

        var presencia = new PresenciaUsuariosService();
        var userCajero = CrearPrincipal("22", "cajero1", "FacturacionCaja");
        var userAdmin = CrearPrincipal("1", "admin", "AdministradorSistema");

        // 1. Verificar políticas [Authorize] reales de ASP.NET Core (403 para cajero vs 200 para AdministradorSistema)
        Assert.True(await EvaluarAuthorizeEnMetodoAsync(userCajero, nameof(SistemaPresenciaController.Heartbeat)));
        Assert.False(await EvaluarAuthorizeEnMetodoAsync(userCajero, nameof(SistemaPresenciaController.GetUsuariosActivos)));
        Assert.False(await EvaluarAuthorizeEnMetodoAsync(userCajero, nameof(SistemaPresenciaController.ConfigurarAvisoMantenimiento)));

        Assert.True(await EvaluarAuthorizeEnMetodoAsync(userAdmin, nameof(SistemaPresenciaController.GetUsuariosActivos)));
        Assert.True(await EvaluarAuthorizeEnMetodoAsync(userAdmin, nameof(SistemaPresenciaController.ConfigurarAvisoMantenimiento)));

        // 2. Simular middleware registrando una petición de cajero1 con X-Real-IP
        var mw = new PresenciaUsuariosMiddleware(_ => Task.CompletedTask);
        var httpMw = new DefaultHttpContext { User = userCajero };
        httpMw.Request.Path = "/api/Ventas";
        httpMw.Request.Headers["X-Real-IP"] = "200.1.2.3";
        await mw.InvokeAsync(httpMw, presencia);

        // 3. Heartbeat de cajero1 enriquece empresa y módulo sin duplicar sesión
        var httpCajero = new DefaultHttpContext { User = userCajero };
        httpCajero.Request.Headers["X-Real-IP"] = "200.1.2.3";
        var ctrlCajero = new SistemaPresenciaController(presencia, ctx)
        {
            ControllerContext = new ControllerContext { HttpContext = httpCajero }
        };
        var hbRes = Assert.IsType<OkObjectResult>(ctrlCajero.Heartbeat(new HeartbeatRequestDto
        {
            EmpresaId = 17,
            EmpresaNombre = "BODEGON EL NAVEGANTE",
            ModuloActual = "pos"
        }));
        Assert.NotNull(hbRes.Value);

        // 4. AdministradorSistema consulta usuarios-activos (200 OK) y ve a cajero1 + caja abierta + última venta
        var ctrlAdmin = new SistemaPresenciaController(presencia, ctx)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = userAdmin } }
        };
        var adminRes = Assert.IsType<OkObjectResult>(await ctrlAdmin.GetUsuariosActivos(5));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(adminRes.Value));

        Assert.False(doc.RootElement.GetProperty("seguroParaDeploy").GetBoolean());
        Assert.Equal(1, doc.RootElement.GetProperty("totalOtrosActivos").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("cajasAbiertas").GetArrayLength());
        Assert.True(doc.RootElement.GetProperty("minutosDesdeUltimaVenta").GetInt32() >= 6);

        var sesiones = doc.RootElement.GetProperty("sesiones").EnumerateArray().ToList();
        Assert.Single(sesiones);
        Assert.Equal("cajero1", sesiones[0].GetProperty("username").GetString());
        Assert.Equal("pos", sesiones[0].GetProperty("moduloActual").GetString());
        Assert.Equal("200.1.2.3", sesiones[0].GetProperty("ip").GetString());

        // 5. AdministradorSistema activa aviso de mantenimiento y el siguiente heartbeat lo refleja
        var avisoRes = Assert.IsType<OkObjectResult>(ctrlAdmin.ConfigurarAvisoMantenimiento(new AvisoMantenimientoRequestDto
        {
            Activo = true,
            Mensaje = "Reinicio programado en 5 min"
        }));
        Assert.NotNull(avisoRes.Value);

        var hb2 = Assert.IsType<OkObjectResult>(ctrlCajero.Heartbeat(new HeartbeatRequestDto
        {
            EmpresaId = 17,
            EmpresaNombre = "BODEGON EL NAVEGANTE",
            ModuloActual = "pos"
        }));
        using var hbDoc = JsonDocument.Parse(JsonSerializer.Serialize(hb2.Value));
        Assert.True(hbDoc.RootElement.GetProperty("mantenimiento").GetProperty("activo").GetBoolean());
        Assert.Equal("Reinicio programado en 5 min", hbDoc.RootElement.GetProperty("mantenimiento").GetProperty("mensaje").GetString());
    }
}
