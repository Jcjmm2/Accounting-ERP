using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class IslrFase1MatrizYUtTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearAdminSistemaClaims()
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(ClaimTypes.Role, "AdministradorSistema")
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public async Task ConfigService_ConsultaUtHistoricaPorFechaVigencia()
    {
        await using var context = CrearContexto();
        var configService = new ConfigService(context);

        await configService.SetUnidadTributariaVigenteAsync(9m, "G.O. 2024", new DateTime(2024, 1, 1));
        await configService.SetUnidadTributariaVigenteAsync(43m, "G.O. 2025", new DateTime(2025, 5, 1));
        await configService.SetUnidadTributariaVigenteAsync(75m, "G.O. 2026", new DateTime(2026, 3, 1));

        var (ut2024, gac2024, _) = await configService.GetUnidadTributariaPorFechaAsync(new DateTime(2025, 2, 10));
        var (ut2025, gac2025, _) = await configService.GetUnidadTributariaPorFechaAsync(new DateTime(2025, 11, 20));
        var (ut2026, gac2026, _) = await configService.GetUnidadTributariaPorFechaAsync(new DateTime(2026, 12, 15));
        var (utVigente, _) = await configService.GetUnidadTributariaVigenteAsync();

        Assert.Equal(9m, ut2024);
        Assert.Equal("G.O. 2024", gac2024);
        Assert.Equal(43m, ut2025);
        Assert.Equal("G.O. 2025", gac2025);
        Assert.Equal(75m, ut2026);
        Assert.Equal("G.O. 2026", gac2026);
        Assert.Equal(75m, utVigente);
    }

    [Fact]
    public void CatalogoIslr_NormalizaTipoSujeto_Corrige038YCalculaFactoresUt()
    {
        Assert.Equal("PNR", CatalogoIslr.NormalizarTipoSujeto("PN-R"));
        Assert.Equal("PNNR", CatalogoIslr.NormalizarTipoSujeto("PN-NR"));
        Assert.Equal("PJD", CatalogoIslr.NormalizarTipoSujeto("PJ-D"));
        Assert.Equal("PJND", CatalogoIslr.NormalizarTipoSujeto("pj-nd"));

        Assert.Equal(0.833334m, CatalogoIslr.ObtenerFactorSustraendoUt(1m, true, "PN-R"));
        Assert.Equal(2.500002m, CatalogoIslr.ObtenerFactorSustraendoUt(3m, true, "PN-R"));
        Assert.Equal(0m, CatalogoIslr.ObtenerFactorSustraendoUt(5m, false, "PJ-D"));

        var fila038 = Assert.Single(CatalogoIslr.Completar, f => f.Codigo == "038");
        Assert.Equal("TEC-02", fila038.CodigoInterno);
        Assert.Equal("PJND", fila038.TipoPersona);
        Assert.Equal(50m, fila038.PorcentajeBase);
        Assert.Equal(0m, fila038.Porcentaje);
        Assert.True(fila038.EsTarifa2);
    }

    [Fact]
    public async Task SeedIslr_ResuelveCuentaSistemaDinamica_YPueblaMatrizYNomina()
    {
        await using var context = CrearContexto();
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Test", RIF = "J095089533" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", Activo = true });
        var ctaIslrPersonalizada = new CuentaContable
        {
            EmpresaId = 1,
            CodigoCuenta = "2.1.5.99",
            NombreCuenta = "ISLR Retenido por Enterar Personalizado",
            TipoCuenta = "Pasivo",
            Naturaleza = "C",
            EsMovimiento = true,
            Activa = true
        };
        context.CuentasContables.Add(ctaIslrPersonalizada);
        await context.SaveChangesAsync();

        context.ConceptosOperacionales.Add(new ConceptoOperacional
        {
            EmpresaId = 1,
            NombreConcepto = "ISLR_RETENCION",
            TipoOperacion = "SISTEMA",
            CuentaContable = "2.1.5.99",
            CuentaContableId = ctaIslrPersonalizada.Id
        });
        await context.SaveChangesAsync();

        var configService = new ConfigService(context);
        var ctrl = new ConceptosOperacionalesController(
            context,
            new EmpresaAccessService(context),
            new ConfigurationBuilder().Build(),
            configService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearAdminSistemaClaims() } }
        };

        var ok = Assert.IsType<OkObjectResult>(await ctrl.SeedIslr(empresaId: 1));
        Assert.NotNull(ok.Value);

        var conceptosIslr = await context.ConceptosOperacionales
            .AsNoTracking()
            .Where(c => c.EmpresaId == 1 && c.TipoOperacion == "ISLR")
            .ToListAsync();

        Assert.Equal(CatalogoIslr.Completar.Length, conceptosIslr.Count);
        Assert.All(conceptosIslr, c =>
        {
            Assert.Equal("2.1.5.99", c.CuentaContable);
            Assert.Equal(ctaIslrPersonalizada.Id, c.CuentaContableId);
        });

        var tec02 = Assert.Single(conceptosIslr, c => c.CodigoSeniat == "038");
        Assert.Equal("TEC-02", tec02.CodigoInterno);
        Assert.Equal("PJND", tec02.TipoPersona);
        Assert.Equal(50m, tec02.PorcentajeBaseImponible);
        Assert.True(tec02.EsTarifa2);

        var sal01 = Assert.Single(conceptosIslr, c => c.CodigoInterno == "SAL-01");
        Assert.True(sal01.PermiteControlNA);
        Assert.Null(sal01.CodigoSeniat);
    }

    [Fact]
    public void ValoresPorDefecto_Fase1_EstanAlineadosConReglasFiscales()
    {
        var empresa = new Empresa();
        Assert.Equal("ABONO_EN_CUENTA", empresa.MomentoRetencionIslrDefecto);
        Assert.False(empresa.IncluirFechaOperacionXml);

        var medico = new Medico();
        Assert.Equal("PNR", medico.TipoPersonaISLR);
        Assert.False(medico.EsExentoIslr);

        var ret = new RetencionIslrEmitida();
        Assert.Equal(100m, ret.PorcentajeBaseImponible);
        Assert.Equal("PENDIENTE", ret.EstadoDeclaracion);
        Assert.False(ret.EsTarifa2);
    }
}
