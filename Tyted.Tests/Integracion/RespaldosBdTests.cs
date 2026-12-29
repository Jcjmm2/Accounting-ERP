using System.Reflection;
using System.Security.Claims;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class RespaldosBdTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearPrincipal(int userId, string username, string rol)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<bool> EvaluarAuthorizeAsync(ClaimsPrincipal user, string metodoNombre)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        using var sp = services.BuildServiceProvider();

        var policyProvider = sp.GetRequiredService<IAuthorizationPolicyProvider>();
        var authService = sp.GetRequiredService<IAuthorizationService>();

        var tipo = typeof(SistemaRespaldosController);
        var metodo = tipo.GetMethod(metodoNombre) ?? throw new InvalidOperationException($"Método {metodoNombre} no existe.");
        var attrs = tipo.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Concat(metodo.GetCustomAttributes<AuthorizeAttribute>(inherit: true))
            .ToArray();

        var policy = await AuthorizationPolicy.CombineAsync(policyProvider, attrs);
        if (policy == null) return true;

        var res = await authService.AuthorizeAsync(user, resource: null, policy: policy);
        return res.Succeeded;
    }

    public class S3StubProxy : DispatchProxy
    {
        public List<S3Object> Objetos { get; set; } = new();
        public string PresignedUrl { get; set; } = "https://r2.example.r2.cloudflarestorage.com/tyted-backups/postgres/Tyted_20261229T100000Z.sql.gz?X-Amz-Signature=ok";

        public static IAmazonS3 Crear(List<S3Object>? objetos = null, string? url = null)
        {
            var proxy = Create<IAmazonS3, S3StubProxy>();
            var inst = (S3StubProxy)(object)proxy;
            if (objetos != null) inst.Objetos = objetos;
            if (url != null) inst.PresignedUrl = url;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var nombre = targetMethod?.Name ?? string.Empty;
            if (nombre == nameof(IAmazonS3.Dispose))
                return null;

            if (nombre == nameof(IAmazonS3.ListObjectsV2Async))
            {
                return Task.FromResult(new ListObjectsV2Response
                {
                    S3Objects = Objetos,
                    IsTruncated = false
                });
            }

            if (nombre == nameof(IAmazonS3.GetPreSignedURLAsync))
                return Task.FromResult(PresignedUrl);

            if (nombre == nameof(IAmazonS3.GetPreSignedURL))
                return PresignedUrl;

            throw new NotImplementedException($"Método S3 no simulado: {nombre}");
        }
    }

    private static SistemaRespaldosController CrearController(
        TytedContext ctx,
        IRespaldosBdService svc,
        ClaimsPrincipal user)
    {
        return new SistemaRespaldosController(svc, ctx, NullLogger<SistemaRespaldosController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
    }

    [Fact]
    public async Task Autorizacion_SoloAdministradorSistemaPuedeAcceder()
    {
        var cajero = CrearPrincipal(3, "cajero1", "FacturacionCaja");
        var adminEmp = CrearPrincipal(2, "maria", "AdminEmpresa");
        var superAdmin = CrearPrincipal(4, "super", "SuperAdmin");
        var adminSis = CrearPrincipal(1, "admin", "AdministradorSistema");

        foreach (var metodo in new[]
        {
            nameof(SistemaRespaldosController.GetResumen),
            nameof(SistemaRespaldosController.GetEstado),
            nameof(SistemaRespaldosController.EjecutarRespaldo),
            nameof(SistemaRespaldosController.DescargarR2),
            nameof(SistemaRespaldosController.DescargarLocal)
        })
        {
            Assert.False(await EvaluarAuthorizeAsync(cajero, metodo));
            Assert.False(await EvaluarAuthorizeAsync(adminEmp, metodo));
            Assert.False(await EvaluarAuthorizeAsync(superAdmin, metodo));
            Assert.True(await EvaluarAuthorizeAsync(adminSis, metodo));
        }

        using var ctx = CrearContexto();
        var svc = new RespaldosBdService(
            new RespaldosBdOpciones { BackupsDir = Path.Combine(Path.GetTempPath(), $"inexistente_{Guid.NewGuid():N}") },
            NullLogger<RespaldosBdService>.Instance);

        var ctrl = CrearController(ctx, svc, adminSis);
        var ok = Assert.IsType<OkObjectResult>(await ctrl.GetResumen(CancellationToken.None));
        Assert.IsType<RespaldosBdResumenDto>(ok.Value);
    }

    [Theory]
    [InlineData("../etc/passwd")]
    [InlineData("..\\secrets.sql.gz")]
    [InlineData("sub/file.sql.gz")]
    [InlineData("archivo.txt")]
    [InlineData("")]
    public async Task Descargas_PathTraversalOExtensionInvalida_RetornaBadRequest400(string archivoInvalido)
    {
        using var ctx = CrearContexto();
        var tempDir = Path.Combine(Path.GetTempPath(), $"tyted_bk_pt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var svc = new RespaldosBdService(
                new RespaldosBdOpciones
                {
                    BackupsDir = tempDir,
                    S3Endpoint = "https://acc.r2.cloudflarestorage.com",
                    S3Bucket = "tyted-backups",
                    S3AccessKeyId = "ak",
                    S3SecretAccessKey = "sk"
                },
                NullLogger<RespaldosBdService>.Instance,
                () => S3StubProxy.Crear());

            var ctrl = CrearController(ctx, svc, CrearPrincipal(1, "admin", "AdministradorSistema"));

            var resR2 = await ctrl.DescargarR2(new DescargaRespaldoRequestDto { Archivo = archivoInvalido, Clave = "x" }, CancellationToken.None);
            Assert.IsType<BadRequestObjectResult>(resR2);

            var resLocal = await ctrl.DescargarLocal(new DescargaRespaldoRequestDto { Archivo = archivoInvalido, Clave = "x" }, CancellationToken.None);
            Assert.IsType<BadRequestObjectResult>(resLocal);

            Assert.False(svc.EsNombreArchivoValido(archivoInvalido));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Descargas_RequiereContrasenaValidaDeAdministradorSistema()
    {
        using var ctx = CrearContexto();
        ctx.Usuarios.Add(new Usuario
        {
            Id = 1,
            Username = "admin_sys",
            Rol = "AdministradorSistema",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("ClaveAdmin#2026"),
            Activo = true
        });
        await ctx.SaveChangesAsync();

        var tempDir = Path.Combine(Path.GetTempPath(), $"tyted_bk_dl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        const string nombreArchivo = "Tyted_20261229T100000Z.sql.gz";
        await File.WriteAllBytesAsync(Path.Combine(tempDir, nombreArchivo), new byte[] { 0x1F, 0x8B, 0x08, 0x00 });

        try
        {
            var svc = new RespaldosBdService(
                new RespaldosBdOpciones
                {
                    BackupsDir = tempDir,
                    S3Endpoint = "https://acc.r2.cloudflarestorage.com",
                    S3Bucket = "tyted-backups",
                    S3AccessKeyId = "ak",
                    S3SecretAccessKey = "sk"
                },
                NullLogger<RespaldosBdService>.Instance,
                () => S3StubProxy.Crear(new List<S3Object>
                {
                    new() { Key = $"postgres/{nombreArchivo}", Size = 4096, LastModified = DateTime.UtcNow.AddHours(-2) }
                }));

            var ctrl = CrearController(ctx, svc, CrearPrincipal(1, "admin_sys", "AdministradorSistema"));

            // 1. Clave incorrecta o vacía -> 401
            Assert.IsType<UnauthorizedObjectResult>(await ctrl.DescargarR2(
                new DescargaRespaldoRequestDto { Archivo = nombreArchivo, Clave = "ClaveIncorrecta" },
                CancellationToken.None));
            Assert.IsType<UnauthorizedObjectResult>(await ctrl.DescargarLocal(
                new DescargaRespaldoRequestDto { Archivo = nombreArchivo, Clave = "" },
                CancellationToken.None));

            // 2. Clave válida en R2 -> 200 con URL prefirmada
            var okR2 = Assert.IsType<OkObjectResult>(await ctrl.DescargarR2(
                new DescargaRespaldoRequestDto { Archivo = nombreArchivo, Clave = "ClaveAdmin#2026" },
                CancellationToken.None));
            var jsonR2 = System.Text.Json.JsonSerializer.Serialize(okR2.Value);
            Assert.Contains("https://r2.example.r2.cloudflarestorage.com", jsonR2);
            Assert.Contains("180", jsonR2);

            // 3. Clave válida en Local -> FileStreamResult application/gzip
            var resLocal = await ctrl.DescargarLocal(
                new DescargaRespaldoRequestDto { Archivo = nombreArchivo, Clave = "ClaveAdmin#2026" },
                CancellationToken.None);
            var fileRes = Assert.IsType<FileStreamResult>(resLocal);
            Assert.Equal("application/gzip", fileRes.ContentType);
            Assert.Equal(nombreArchivo, fileRes.FileDownloadName);
            await fileRes.FileStream.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DispararRespaldoManual_LockYConcurrencia_Retorna202YLuego409()
    {
        using var ctx = CrearContexto();
        var tempDir = Path.Combine(Path.GetTempPath(), $"tyted_bk_lock_{Guid.NewGuid():N}");
        var ipcDir = Path.Combine(tempDir, "ipc");
        Directory.CreateDirectory(ipcDir);

        try
        {
            var svc = new RespaldosBdService(
                new RespaldosBdOpciones { BackupsDir = tempDir },
                NullLogger<RespaldosBdService>.Instance);

            var ctrl = CrearController(ctx, svc, CrearPrincipal(1, "admin_sys", "AdministradorSistema"));

            // 1. Primer disparo -> 202 Accepted y crea trigger_manual
            var res1 = Assert.IsType<ObjectResult>(await ctrl.EjecutarRespaldo(CancellationToken.None));
            Assert.Equal(202, res1.StatusCode);

            var triggerPath = Path.Combine(ipcDir, "trigger_manual");
            Assert.True(File.Exists(triggerPath));
            var contenido = await File.ReadAllTextAsync(triggerPath);
            Assert.StartsWith("admin_sys", contenido);

            // Estado reporta SOLICITADO
            var estadoSol = await svc.ObtenerEstadoAsync();
            Assert.Equal("SOLICITADO", estadoSol.Estado);

            // 2. Segundo disparo mientras existe trigger_manual -> 409 Conflict
            var res2 = Assert.IsType<ObjectResult>(await ctrl.EjecutarRespaldo(CancellationToken.None));
            Assert.Equal(409, res2.StatusCode);

            // 3. Si el contenedor ya tomó el trigger y creó running.lock -> 409 Conflict y estado RUNNING
            File.Delete(triggerPath);
            await File.WriteAllTextAsync(Path.Combine(ipcDir, "running.lock"), "MANUAL|admin_sys");

            var estadoRun = await svc.ObtenerEstadoAsync();
            Assert.Equal("RUNNING", estadoRun.Estado);

            var res3 = Assert.IsType<ObjectResult>(await ctrl.EjecutarRespaldo(CancellationToken.None));
            Assert.Equal(409, res3.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DegradacionLimpia_SinCredencialesR2NiVolumenLocal_NoLanzaExcepciones()
    {
        using var ctx = CrearContexto();
        var dirInexistente = Path.Combine(Path.GetTempPath(), $"tyted_bk_missing_{Guid.NewGuid():N}");

        var svc = new RespaldosBdService(
            new RespaldosBdOpciones
            {
                BackupsDir = dirInexistente,
                S3Endpoint = null,
                S3Bucket = null,
                S3AccessKeyId = null,
                S3SecretAccessKey = null
            },
            NullLogger<RespaldosBdService>.Instance);

        var ctrl = CrearController(ctx, svc, CrearPrincipal(1, "admin_sys", "AdministradorSistema"));

        var res = Assert.IsType<OkObjectResult>(await ctrl.GetResumen(CancellationToken.None));
        var dto = Assert.IsType<RespaldosBdResumenDto>(res.Value);
        Assert.False(dto.R2Configurado);
        Assert.False(dto.VolumenLocalDisponible);
        Assert.True(dto.AlertaDesactualizado);
        Assert.Empty(dto.RespaldosR2);
        Assert.Empty(dto.RespaldosLocales);

        var resEst = Assert.IsType<OkObjectResult>(await ctrl.GetEstado(CancellationToken.None));
        var estDto = Assert.IsType<EstadoProcesoRespaldoDto>(resEst.Value);
        Assert.Equal("IDLE", estDto.Estado);
        Assert.False(estDto.R2Configurado);
        Assert.False(estDto.VolumenLocalDisponible);

        // Disparo sin volumen montado -> 503 controlado
        var res503 = Assert.IsType<ObjectResult>(await ctrl.EjecutarRespaldo(CancellationToken.None));
        Assert.Equal(503, res503.StatusCode);
    }
}
