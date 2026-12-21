using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class ControlTasaDiariaTests
{
    private sealed class StubBcvVigenteProvider : IBcvVigenteProvider
    {
        private readonly ResultadoConsultaBcv _resultado;
        private readonly TytedContext _context;

        public StubBcvVigenteProvider(TytedContext context, ResultadoConsultaBcv resultado)
        {
            _context = context;
            _resultado = resultado;
        }

        public Task<ResultadoConsultaBcv> ConsultarVigenteAsync(TimeSpan? timeoutTotal = null, CancellationToken ct = default)
            => Task.FromResult(_resultado);

        public async Task<TasaBcvConsultaCache> ConsultarYGuardarCacheAsync(TimeSpan? timeoutTotal = null, CancellationToken ct = default)
        {
            var entry = new TasaBcvConsultaCache
            {
                FechaConsultaUtc = DateTime.UtcNow,
                FechaTrabajoVen = FechaVenezuelaHelper.HoyVenezuelaString(),
                ValorBcv = _resultado.Disponible && _resultado.Valor.HasValue ? _resultado.Valor.Value : 0m,
                FechaValorBcv = _resultado.FechaValor,
                Fuente = _resultado.Fuente,
                Exitosa = _resultado.Disponible && _resultado.Valor is > 0,
                DetalleError = _resultado.DetalleError
            };
            _context.TasasBcvConsultasCache.Add(entry);
            await _context.SaveChangesAsync(ct);
            return entry;
        }
    }

    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int id, string username, string rol = "AdminEmpresa")
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static TasaDeCambioController CrearController(
        TytedContext context,
        ClaimsPrincipal user,
        ResultadoConsultaBcv? bcvStub = null)
    {
        var bcvService = new BcvTasaService(context);
        var access = new EmpresaAccessService(context);
        var live = new StubBcvVigenteProvider(
            context,
            bcvStub ?? new ResultadoConsultaBcv(true, 52.3456m, "Viernes, 19 Diciembre 2026", "BCV Oficial", null));

        return new TasaDeCambioController(context, bcvService, access, live)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = user }
            }
        };
    }

    private static JsonElement AJson(IActionResult result)
    {
        var ok = Assert.IsType<OkObjectResult>(result);
        return JsonSerializer.SerializeToElement(ok.Value);
    }

    private static async Task SembrarEmpresasYUsuariosAsync(TytedContext context)
    {
        context.Empresa.AddRange(
            new Empresa { Id = 1, RazonSocial = "Clínica Salud", RIF = "J299318337", TipoPerfil = "ERP_CLINICA" },
            new Empresa { Id = 2, RazonSocial = "Despacho Contable", RIF = "J400000061", TipoPerfil = "CONTABLE" }
        );
        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "cajero1", Rol = "AdminEmpresa", Activo = true },
            new Usuario { Id = 2, Username = "cajero2", Rol = "FacturacionCaja", Activo = true }
        );
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 2, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 1, RolEnEmpresa = "FacturacionCaja", Activo = true }
        );
        context.TasaDeCambio.Add(new TasaDeCambio
        {
            EmpresaId = 1,
            NombreTasa = "BCV",
            MonedaOrigen = "USD",
            MonedaDestino = "VES",
            Tasa = 51.8000m,
            FactorSugerido = 51.8000m,
            FechaVigencia = FechaVenezuelaHelper.AhoraVenezuela().Date.AddDays(-1),
            UsuarioRegistro = "BcvSyncBackgroundService",
            FechaRegistro = DateTime.UtcNow.AddDays(-1)
        });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task EstadoDia_EmpresaContable_NoAplicaControlDiario()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);
        var ctrl = CrearController(context, CrearUsuario(1, "cajero1"));

        var json = AJson(await ctrl.GetEstadoDia(empresaId: 2));

        Assert.False(json.GetProperty("aplicaControlDiario").GetBoolean());
        Assert.False(json.GetProperty("requiereConfirmacion").GetBoolean());
    }

    [Fact]
    public async Task EstadoDia_ClinicaSinConfirmar_ProponeBcvYFallbackOffline()
    {
        // Escenario A: BCV en línea disponible
        await using (var contextOnline = CrearContexto())
        {
            await SembrarEmpresasYUsuariosAsync(contextOnline);
            var ctrlOnline = CrearController(
                contextOnline,
                CrearUsuario(1, "cajero1"),
                new ResultadoConsultaBcv(true, 52.3456m, FechaVenezuelaHelper.HoyVenezuelaString(), "BCV Oficial", null));

            var jsonOnline = AJson(await ctrlOnline.GetEstadoDia(empresaId: 1));

            Assert.True(jsonOnline.GetProperty("aplicaControlDiario").GetBoolean());
            Assert.True(jsonOnline.GetProperty("requiereConfirmacion").GetBoolean());
            Assert.True(jsonOnline.GetProperty("bcvDisponible").GetBoolean());
            Assert.Equal(52.3456m, jsonOnline.GetProperty("tasaSugeridaBcv").GetDecimal());
            Assert.Equal(51.8000m, jsonOnline.GetProperty("tasaUltimaBd").GetDecimal());
        }

        // Escenario B: BCV caído -> expone bcvDisponible = false y fallback de BD
        await using (var contextOffline = CrearContexto())
        {
            await SembrarEmpresasYUsuariosAsync(contextOffline);
            var ctrlOffline = CrearController(
                contextOffline,
                CrearUsuario(1, "cajero1"),
                new ResultadoConsultaBcv(false, null, null, "N/A", "Timeout BCV"));

            var jsonOffline = AJson(await ctrlOffline.GetEstadoDia(empresaId: 1));

            Assert.True(jsonOffline.GetProperty("aplicaControlDiario").GetBoolean());
            Assert.True(jsonOffline.GetProperty("requiereConfirmacion").GetBoolean());
            Assert.False(jsonOffline.GetProperty("bcvDisponible").GetBoolean());
            Assert.Equal(JsonValueKind.Null, jsonOffline.GetProperty("tasaSugeridaBcv").ValueKind);
            Assert.Equal(51.8000m, jsonOffline.GetProperty("tasaUltimaBd").GetDecimal());
        }
    }

    [Fact]
    public async Task ConfirmarTasaDia_Concurrencia_NoDuplicaYRespetaPrimerUsuario()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);

        var ctrl1 = CrearController(context, CrearUsuario(1, "cajero1"));
        var ctrl2 = CrearController(context, CrearUsuario(2, "cajero2", "FacturacionCaja"));

        var res1 = AJson(await ctrl1.ConfirmarTasaDia(new ConfirmarTasaDiaDto
        {
            EmpresaId = 1,
            Modo = "BCV_AUTO",
            ValorTasa = 52.3456m,
            FechaValorBcv = FechaVenezuelaHelper.HoyVenezuelaString()
        }));

        Assert.False(res1.GetProperty("yaConfirmadaPorOtro").GetBoolean());
        Assert.Equal("cajero1", res1.GetProperty("usuarioResponsable").GetString());
        Assert.Equal(52.3456m, res1.GetProperty("valorTasaConfirmada").GetDecimal());

        var res2 = AJson(await ctrl2.ConfirmarTasaDia(new ConfirmarTasaDiaDto
        {
            EmpresaId = 1,
            Modo = "MANUAL_4D",
            ValorTasa = 55.0000m
        }));

        Assert.True(res2.GetProperty("yaConfirmadaPorOtro").GetBoolean());
        Assert.Equal("cajero1", res2.GetProperty("usuarioResponsable").GetString());
        Assert.Equal(52.3456m, res2.GetProperty("valorTasaConfirmada").GetDecimal());

        var confirmaciones = await context.ConfirmacionesTasasDiarias
            .Where(c => c.EmpresaId == 1)
            .ToListAsync();
        Assert.Single(confirmaciones);
        Assert.Equal("cajero1", confirmaciones[0].UsuarioResponsable);
    }

    [Fact]
    public async Task ConfirmarTasaDia_PromocionDesdeContingencia_ActualizaATasaOficial()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);

        var ctrl1 = CrearController(context, CrearUsuario(1, "cajero1"));
        var ctrl2 = CrearController(context, CrearUsuario(2, "cajero2", "FacturacionCaja"));

        // 1. Entrada inicial en contingencia usando la última tasa en BD
        var resCont = AJson(await ctrl1.ConfirmarTasaDia(new ConfirmarTasaDiaDto
        {
            EmpresaId = 1,
            Modo = "CONTINGENCIA_ULTIMA_BD"
        }));

        Assert.True(resCont.GetProperty("enContingencia").GetBoolean());
        Assert.Equal(51.8000m, resCont.GetProperty("valorTasaConfirmada").GetDecimal());
        Assert.Equal("CONTINGENCIA_ULTIMA_BD", resCont.GetProperty("origenConfirmacion").GetString());

        var estadoCont = AJson(await ctrl1.GetEstadoDia(empresaId: 1));
        Assert.True(estadoCont.GetProperty("enContingencia").GetBoolean());
        Assert.False(estadoCont.GetProperty("confirmadaHoy").GetBoolean());

        // 2. Promoción posterior a tasa oficial BCV del día
        var resPromo = AJson(await ctrl2.ConfirmarTasaDia(new ConfirmarTasaDiaDto
        {
            EmpresaId = 1,
            Modo = "BCV_AUTO",
            ValorTasa = 52.4567m,
            FechaValorBcv = FechaVenezuelaHelper.HoyVenezuelaString()
        }));

        Assert.False(resPromo.GetProperty("yaConfirmadaPorOtro").GetBoolean());
        Assert.False(resPromo.GetProperty("enContingencia").GetBoolean());
        Assert.Equal("BCV_AUTO", resPromo.GetProperty("origenConfirmacion").GetString());
        Assert.Equal("cajero2", resPromo.GetProperty("usuarioResponsable").GetString());
        Assert.Equal(52.4567m, resPromo.GetProperty("valorTasaConfirmada").GetDecimal());

        var estadoFinal = AJson(await ctrl1.GetEstadoDia(empresaId: 1));
        Assert.True(estadoFinal.GetProperty("confirmadaHoy").GetBoolean());
        Assert.False(estadoFinal.GetProperty("enContingencia").GetBoolean());
        Assert.False(estadoFinal.GetProperty("requiereConfirmacion").GetBoolean());
        Assert.Equal(52.4567m, estadoFinal.GetProperty("tasaActiva").GetDecimal());

        // Verificar que la confirmación del día no se duplicó y TasaDeCambio de hoy fue actualizada (upsert)
        var hoyDate = FechaVenezuelaHelper.HoyVenezuela().ToDateTime(TimeOnly.MinValue);
        var tasasHoy = await context.TasaDeCambio
            .Where(t => t.EmpresaId == 1 && t.NombreTasa == "BCV" && t.FechaVigencia.Date == hoyDate)
            .ToListAsync();
        Assert.Single(tasasHoy);
        Assert.Equal(52.4567m, tasasHoy[0].Tasa);
    }

    [Fact]
    public async Task GetTasaBcvPorFecha_FechaExactaRegistrada_DevuelveEsFechaExactaTrueY4Decimales()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);

        context.TasaDeCambio.Add(new TasaDeCambio
        {
            Tasa = 938.403712m,
            FechaVigencia = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Unspecified),
            NombreTasa = "BCV",
            MonedaOrigen = "USD",
            MonedaDestino = "VES",
            EmpresaId = null
        });
        await context.SaveChangesAsync();

        var ctrl = CrearController(context, CrearUsuario(1, "cajero1"));
        var res = AJson(await ctrl.GetTasaBcvPorFecha("2026-11-23", empresaId: 1));

        Assert.True(res.GetProperty("encontrada").GetBoolean());
        Assert.True(res.GetProperty("esFechaExacta").GetBoolean());
        Assert.Equal("2026-11-23", res.GetProperty("fechaConsultada").GetString());
        Assert.Equal("2026-11-23", res.GetProperty("fechaTasaAplicada").GetString());
        Assert.Equal(938.4037m, res.GetProperty("valorTasa").GetDecimal());
        Assert.Equal("BD_GLOBAL", res.GetProperty("origen").GetString());
    }

    [Fact]
    public async Task GetTasaBcvPorFecha_FinDeSemanaOSinRegistro_DevuelveUltimaTasaPreviaConEsFechaExactaFalse()
    {
        await using var context = CrearContexto();
        await SembrarEmpresasYUsuariosAsync(context);

        context.TasaDeCambio.Add(new TasaDeCambio
        {
            Tasa = 935.1234m,
            FechaVigencia = new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Unspecified),
            NombreTasa = "BCV",
            MonedaOrigen = "USD",
            MonedaDestino = "VES",
            EmpresaId = null
        });
        await context.SaveChangesAsync();

        var ctrl = CrearController(context, CrearUsuario(1, "cajero1"));

        // Consulta domingo 22/11/2026 -> debe retroceder al viernes 20/11/2026
        var resDomingo = AJson(await ctrl.GetTasaBcvPorFecha("2026-11-22", empresaId: 1));
        Assert.True(resDomingo.GetProperty("encontrada").GetBoolean());
        Assert.False(resDomingo.GetProperty("esFechaExacta").GetBoolean());
        Assert.Equal("2026-11-22", resDomingo.GetProperty("fechaConsultada").GetString());
        Assert.Equal("2026-11-20", resDomingo.GetProperty("fechaTasaAplicada").GetString());
        Assert.Equal(935.1234m, resDomingo.GetProperty("valorTasa").GetDecimal());

        // Fecha anterior a cualquier registro -> encontrada = false, valorTasa = 0
        var resSinRegistro = AJson(await ctrl.GetTasaBcvPorFecha("2026-01-01", empresaId: 1));
        Assert.False(resSinRegistro.GetProperty("encontrada").GetBoolean());
        Assert.False(resSinRegistro.GetProperty("esFechaExacta").GetBoolean());
        Assert.Equal(0m, resSinRegistro.GetProperty("valorTasa").GetDecimal());
    }
}
