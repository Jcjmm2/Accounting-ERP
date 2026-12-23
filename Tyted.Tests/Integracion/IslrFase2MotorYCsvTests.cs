using System.Security.Claims;
using System.Text;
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

public class IslrFase2MotorYCsvTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearAdminClaims()
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(ClaimTypes.Role, "AdminEmpresa")
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<(TytedContext ctx, MotorCalculoIslrService motorIslr, RetencionIslrService retSvc, Proveedor provPnr, Proveedor provPjnd, Proveedor provExento, Proveedor provRadio)> CrearEscenarioAsync()
    {
        var ctx = CrearContexto();
        ctx.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Prueba", RIF = "J095089533" });
        ctx.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdminEmpresa", Activo = true });
        ctx.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });

        ctx.PeriodosContables.Add(new PeriodoContable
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

        var ctaProv = new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Activa = true };
        var ctaIslr = new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.02", NombreCuenta = "ISLR por Enterar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Activa = true };
        var ctaGasto = new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Gastos", TipoCuenta = "Egreso", Naturaleza = "D", EsMovimiento = true, Activa = true };
        ctx.CuentasContables.AddRange(ctaProv, ctaIslr, ctaGasto);
        await ctx.SaveChangesAsync();

        ctx.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "PROVEEDORES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.01", CuentaContableId = ctaProv.Id },
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "ISLR_RETENCION", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id }
        );

        var configSvc = new ConfigService(ctx);
        await configSvc.SetUnidadTributariaVigenteAsync(43m, "G.O. Test", new DateTime(2025, 1, 1));

        ctx.ConceptosOperacionales.AddRange(
            new ConceptoOperacional
            {
                EmpresaId = 1, NombreConcepto = "Honorarios PNR", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id,
                CodigoInterno = "HON-01", CodigoSeniat = "002", TipoPersona = "PNR", PorcentajeBaseImponible = 100m, PorcentajeRetencion = 3m,
                EsTarifa2 = false, AplicaSustraendo = true, FactorSustraendoUt = 2.500002m, MontoSustraendoBs = 107.50m, Activo = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 1, NombreConcepto = "Honorarios PNNR", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id,
                CodigoInterno = "HON-02", CodigoSeniat = "003", TipoPersona = "PNNR", PorcentajeBaseImponible = 90m, PorcentajeRetencion = 34m,
                EsTarifa2 = false, AplicaSustraendo = false, Activo = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 1, NombreConcepto = "Servicios Tecnológicos PJND", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id,
                CodigoInterno = "TEC-02", CodigoSeniat = "038", TipoPersona = "PJND", PorcentajeBaseImponible = 50m, PorcentajeRetencion = 0m,
                EsTarifa2 = true, AplicaSustraendo = false, Activo = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 1, NombreConcepto = "Publicidad Medios Generales", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id,
                CodigoInterno = "PUB-03", CodigoSeniat = "084", TipoPersona = "PJD", PorcentajeBaseImponible = 100m, PorcentajeRetencion = 5m, Activo = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 1, NombreConcepto = "Publicidad Radioemisora", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id,
                CodigoInterno = "PUB-04", CodigoSeniat = "084", TipoPersona = "PJD", PorcentajeBaseImponible = 100m, PorcentajeRetencion = 3m, Activo = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 1, NombreConcepto = "Contratistas PJD", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id,
                CodigoInterno = "CON-03", CodigoSeniat = "055", TipoPersona = "PJD", PorcentajeBaseImponible = 100m, PorcentajeRetencion = 2m, Activo = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 1, NombreConcepto = "Regalías sin Código SENIAT", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CuentaContableId = ctaIslr.Id,
                CodigoInterno = "REG-02", CodigoSeniat = null, TipoPersona = "PJND", PorcentajeBaseImponible = 90m, PorcentajeRetencion = 0m,
                EsTarifa2 = true, Activo = true
            }
        );

        var provPnr = new Proveedor { EmpresaId = 1, RIF = "V141452904", Razonsocial = "MEDICO NATURAL", PersonaISLR = "PNR", Activo = true };
        var provPjnd = new Proveedor { EmpresaId = 1, RIF = "J300000001", Razonsocial = "TECH EXTERIOR INC", PersonaISLR = "PJND", Activo = true };
        var provExento = new Proveedor { EmpresaId = 1, RIF = "J095180476", Razonsocial = "FUNDACION EXENTA", PersonaISLR = "PJD", EsExentoIslr = true, Activo = true };
        var provRadio = new Proveedor { EmpresaId = 1, RIF = "J300000002", Razonsocial = "EMISORA RADIO FM", PersonaISLR = "PJD", EsRadioemisora = true, Activo = true };
        ctx.Proveedores.AddRange(provPnr, provPjnd, provExento, provRadio);
        await ctx.SaveChangesAsync();

        var motorContable = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var motorIslr = new MotorCalculoIslrService(ctx, configSvc);
        var retSvc = new RetencionIslrService(ctx, motorContable, configSvc, motorIslr);
        return (ctx, motorIslr, retSvc, provPnr, provPjnd, provExento, provRadio);
    }

    [Fact]
    public async Task Pnr_BajoYSobreUmbralMinimo_NoEmiteBajoUmbralYCalculaExactoSobreUmbral()
    {
        var (ctx, motorIslr, retSvc, provPnr, _, _, _) = await CrearEscenarioAsync();
        await using var _ = ctx;

        var hon01 = await ctx.ConceptosOperacionales.SingleAsync(c => c.CodigoInterno == "HON-01");
        var gastoBajo1 = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 10), Concepto = "Honorario bajo 1", CodigoProv = provPnr.CodigoProv, NumeroFactura = "F-01", NumeroControl = "00-01", TasaDeCambio = 1m, Monto = 3000m, MontoMonedaExt = 3000m };
        var gastoBajo2 = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 11), Concepto = "Honorario bajo 2", CodigoProv = provPnr.CodigoProv, NumeroFactura = "F-02", NumeroControl = "00-02", TasaDeCambio = 1m, Monto = 3583.34m, MontoMonedaExt = 3583.34m };
        var gastoAlto = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 12), Concepto = "Honorario alto", CodigoProv = provPnr.CodigoProv, NumeroFactura = "F-03", NumeroControl = "00-03", TasaDeCambio = 1m, Monto = 10000m, MontoMonedaExt = 10000m };
        ctx.Gastos.AddRange(gastoBajo1, gastoBajo2, gastoAlto);
        await ctx.SaveChangesAsync();

        // 1. Bajo umbral: 3.000 Bs. y 3.583,34 Bs. -> 0,00 Bs., no emite ni consume correlativo
        var resBajo1 = await retSvc.EmitirConResultadoAsync(1, 3000m, 3m, 1m, gastoId: gastoBajo1.Id, conceptoOperacionalId: hon01.Id);
        var resBajo2 = await retSvc.EmitirConResultadoAsync(1, 3583.34m, 3m, 1m, gastoId: gastoBajo2.Id, conceptoOperacionalId: hon01.Id);

        Assert.False(resBajo1.Emitida);
        Assert.Equal(0m, resBajo1.Calculo!.MontoRetenidoBs);
        Assert.False(resBajo1.Calculo.SuperaMinimo);
        Assert.False(resBajo2.Emitida);
        Assert.Equal(0m, resBajo2.Calculo!.MontoRetenidoBs);
        Assert.Equal(0, await ctx.RetencionesIslrEmitidas.CountAsync());

        // 2. Sobre umbral: 10.000 Bs. -> Sustraendo 107,50 Bs., Retenido 192,50 Bs., correlativo sigue en #1
        var simAlto = await motorIslr.SimularCalculoAsync(new SolicitudCalculoIslr { EmpresaId = 1, GastoId = gastoAlto.Id, ConceptoOperacionalId = hon01.Id });
        Assert.True(simAlto.DebeEmitirComprobante);
        Assert.Equal(107.50m, simAlto.SustraendoBs);
        Assert.Equal(192.50m, simAlto.MontoRetenidoBs);

        var resAlto = await retSvc.EmitirConResultadoAsync(1, 10000m, 3m, 1m, gastoId: gastoAlto.Id, conceptoOperacionalId: hon01.Id);
        Assert.True(resAlto.Emitida);
        Assert.EndsWith("00000001", resAlto.Retencion!.NumeroComprobante);
        Assert.Equal(192.50m, resAlto.Retencion.MontoRetenidoBs);
    }

    [Fact]
    public async Task Pnnr_ConBaseParcial90PorCiento_CalculaExacto()
    {
        var (ctx, motorIslr, _, _, _, _, _) = await CrearEscenarioAsync();
        await using var _ = ctx;

        var hon02 = await ctx.ConceptosOperacionales.SingleAsync(c => c.CodigoInterno == "HON-02");
        var provNoRes = new Proveedor { EmpresaId = 1, RIF = "E812345670", Razonsocial = "CONSULTOR NO RESIDENTE", PersonaISLR = "PNNR", Activo = true };
        ctx.Proveedores.Add(provNoRes);
        await ctx.SaveChangesAsync();

        var gasto = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 15), Concepto = "Honorario extranjero", CodigoProv = provNoRes.CodigoProv, NumeroFactura = "F-10", NumeroControl = "00-10", TasaDeCambio = 1m, Monto = 10000m, MontoMonedaExt = 10000m };
        ctx.Gastos.Add(gasto);
        await ctx.SaveChangesAsync();

        var sim = await motorIslr.SimularCalculoAsync(new SolicitudCalculoIslr { EmpresaId = 1, GastoId = gasto.Id, ConceptoOperacionalId = hon02.Id });
        Assert.True(sim.DebeEmitirComprobante);
        Assert.Equal(90m, sim.PorcentajeBaseImponible);
        Assert.Equal(9000.00m, sim.BaseGravableBs);
        Assert.Equal(34m, sim.PorcentajeAplicado);
        Assert.Equal(3060.00m, sim.MontoRetenidoBs);
    }

    [Fact]
    public async Task Pjnd_Tarifa2AcumulativaAnual_TresPagosYAnulacionReversoExacto()
    {
        var (ctx, _, retSvc, _, provPjnd, _, _) = await CrearEscenarioAsync();
        await using var _ = ctx;

        var tec02 = await ctx.ConceptosOperacionales.SingleAsync(c => c.CodigoInterno == "TEC-02");
        var g1 = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 1), Concepto = "Tec 1", CodigoProv = provPjnd.CodigoProv, NumeroFactura = "T-01", NumeroControl = "00-01", TasaDeCambio = 1m, Monto = 120000m, MontoMonedaExt = 120000m };
        var g2 = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 5), Concepto = "Tec 2", CodigoProv = provPjnd.CodigoProv, NumeroFactura = "T-02", NumeroControl = "00-02", TasaDeCambio = 1m, Monto = 100000m, MontoMonedaExt = 100000m };
        var g3 = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 10), Concepto = "Tec 3", CodigoProv = provPjnd.CodigoProv, NumeroFactura = "T-03", NumeroControl = "00-03", TasaDeCambio = 1m, Monto = 100000m, MontoMonedaExt = 100000m };
        ctx.Gastos.AddRange(g1, g2, g3);
        await ctx.SaveChangesAsync();

        var r1 = await retSvc.EmitirConResultadoAsync(1, 120000m, 0m, 1m, gastoId: g1.Id, conceptoOperacionalId: tec02.Id);
        var r2 = await retSvc.EmitirConResultadoAsync(1, 100000m, 0m, 1m, gastoId: g2.Id, conceptoOperacionalId: tec02.Id);
        var r3 = await retSvc.EmitirConResultadoAsync(1, 100000m, 0m, 1m, gastoId: g3.Id, conceptoOperacionalId: tec02.Id);

        Assert.Equal(9000.00m, r1.Retencion!.MontoRetenidoBs);
        Assert.Equal(15m, r1.Retencion.PorcentajeRetencion);
        Assert.True(r1.Retencion.EsTarifa2);

        Assert.Equal(9180.00m, r2.Retencion!.MontoRetenidoBs);
        Assert.Equal(22m, r2.Retencion.PorcentajeRetencion);

        Assert.Equal(14720.00m, r3.Retencion!.MontoRetenidoBs);
        Assert.Equal(34m, r3.Retencion.PorcentajeRetencion);

        Assert.Equal(32900.00m, r1.Retencion.MontoRetenidoBs + r2.Retencion.MontoRetenidoBs + r3.Retencion.MontoRetenidoBs);

        // Anular el pago #3 debe restaurar el acumulado exactamente a 2558.1395 UT
        await retSvc.AnularAsync(r3.Retencion, "Error en factura T-03");
        var acum = await ctx.AcumuladosTarifa2Islr.AsNoTracking()
            .SingleAsync(a => a.EmpresaId == 1 && a.AnioFiscal == 2026 && a.RifSujeto == "J300000001");
        Assert.Equal(2558.1395m, Math.Round(acum.BaseAcumuladaUt, 4, MidpointRounding.AwayFromZero));
    }

    [Fact]
    public async Task Excepciones_Exento_Radioemisora_FacturaMixta_YSinCodigoSeniat()
    {
        var (ctx, motorIslr, retSvc, provPnr, provPjnd, provExento, provRadio) = await CrearEscenarioAsync();
        await using var _ = ctx;

        var pub03 = await ctx.ConceptosOperacionales.SingleAsync(c => c.CodigoInterno == "PUB-03");
        var con03 = await ctx.ConceptosOperacionales.SingleAsync(c => c.CodigoInterno == "CON-03");
        var regSinSeniat = await ctx.ConceptosOperacionales.SingleAsync(c => c.CodigoInterno == "REG-02");

        // 1. Exento ISLR
        var gastoEx = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 12), Concepto = "Aporte", CodigoProv = provExento.CodigoProv, NumeroFactura = "EX-1", NumeroControl = "00-1", TasaDeCambio = 1m, Monto = 5000m, MontoMonedaExt = 5000m };
        ctx.Gastos.Add(gastoEx);
        await ctx.SaveChangesAsync();

        var resExento = await retSvc.EmitirConResultadoAsync(1, 5000m, 2m, 1m, gastoId: gastoEx.Id, conceptoOperacionalId: con03.Id);
        Assert.False(resExento.Emitida);
        Assert.Equal(0m, resExento.Calculo!.MontoRetenidoBs);
        Assert.Contains("exento", resExento.Motivo, StringComparison.OrdinalIgnoreCase);

        // 2. Radioemisora redirige PUB-03 (5%) -> PUB-04 (3%)
        var gastoRad = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 12), Concepto = "Cuña radial", CodigoProv = provRadio.CodigoProv, NumeroFactura = "RD-1", NumeroControl = "00-2", TasaDeCambio = 1m, Monto = 10000m, MontoMonedaExt = 10000m };
        ctx.Gastos.Add(gastoRad);
        await ctx.SaveChangesAsync();

        var simRadio = await motorIslr.SimularCalculoAsync(new SolicitudCalculoIslr { EmpresaId = 1, GastoId = gastoRad.Id, ConceptoOperacionalId = pub03.Id });
        Assert.True(simRadio.AjustadoPorRadioemisora);
        Assert.Equal("PUB-04", simRadio.CodigoInternoAplicado);
        Assert.Equal(3m, simRadio.PorcentajeAplicado);
        Assert.Equal(300.00m, simRadio.MontoRetenidoBs);

        // 3. Factura mixta (500 Bs. bienes + 200 Bs. servicios + IVA) -> solo retiene sobre 200 Bs.
        var cat = new Categoria { EmpresaId = 1, Nombre = "General" };
        var tasaIva = new TasaIVA { Nombre = "16%", Porcentaje = 16m };
        ctx.Categorias.Add(cat);
        ctx.TasasIVA.Add(tasaIva);
        await ctx.SaveChangesAsync();

        var prodBien = new Producto { CodigoProd = "BIEN-1", EmpresaId = 1, IdCategoria = cat.IdCategoria, IdTasaIVA = tasaIva.IdTasaIVA, CodigoProv = provPnr.CodigoProv, Descripcion = "Resma Papel", EsServicio = false, SujetoRetencionIslr = false };
        var prodServ = new Producto { CodigoProd = "SERV-1", EmpresaId = 1, IdCategoria = cat.IdCategoria, IdTasaIVA = tasaIva.IdTasaIVA, CodigoProv = provPnr.CodigoProv, Descripcion = "Mantenimiento PC", EsServicio = true, SujetoRetencionIslr = null };
        ctx.Productos.AddRange(prodBien, prodServ);

        var compraMixta = new Compra
        {
            EmpresaId = 1, CodigoProv = provRadio.CodigoProv, NumeroFactura = "MX-1", NumeroControl = "00-99",
            FechaCompra = new DateTime(2026, 12, 14), TipoMoneda = "BS", TasaDeCambio = 1m,
            SubtotalMonedaBase = 700m, SubtotalMonedaExt = 700m, IvaMonedaExt = 112m, TotalMonedaExt = 812m,
            Detalles = new List<CompraDetalle>
            {
                new() { CodigoProd = "BIEN-1", UnidadCompra = "UNIDAD", Cantidad = 1, CostoUnitarioMonedaBase = 500m, CostoUnitarioMonedaExt = 500m, SubtotalLineaMonedaBase = 500m, SubtotalLineaMonedaExt = 500m, TasaIVA = 16m },
                new() { CodigoProd = "SERV-1", UnidadCompra = "UNIDAD", Cantidad = 1, CostoUnitarioMonedaBase = 200m, CostoUnitarioMonedaExt = 200m, SubtotalLineaMonedaBase = 200m, SubtotalLineaMonedaExt = 200m, TasaIVA = 16m }
            }
        };
        ctx.Compras.Add(compraMixta);
        await ctx.SaveChangesAsync();

        var simMixta = await motorIslr.SimularCalculoAsync(new SolicitudCalculoIslr { EmpresaId = 1, CompraId = compraMixta.Id, ConceptoOperacionalId = con03.Id });
        Assert.True(simMixta.EsFacturaMixta);
        Assert.Equal(500.00m, simMixta.MontoExcluidoBienesBs);
        Assert.Equal(200.00m, simMixta.BaseRetenibleNetaBs);
        Assert.Equal(4.00m, simMixta.MontoRetenidoBs); // 2% de 200

        // 4. Concepto sin Código SENIAT rechaza emisión fiscal
        var gastoSinCod = new Gasto { EmpresaId = 1, Fecha = new DateTime(2026, 12, 14), Concepto = "Regalía", CodigoProv = provPjnd.CodigoProv, NumeroFactura = "RG-1", NumeroControl = "00-55", TasaDeCambio = 1m, Monto = 5000m, MontoMonedaExt = 5000m };
        ctx.Gastos.Add(gastoSinCod);
        await ctx.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            retSvc.EmitirConResultadoAsync(1, 5000m, 0m, 1m, gastoId: gastoSinCod.Id, conceptoOperacionalId: regSinSeniat.Id));
        Assert.Contains("Código SENIAT XML de 3 dígitos", ex.Message);
    }

    [Fact]
    public async Task ImportarCsvIslr_NormalizaTiposLimpiaPrefijosYPreservaCodigoSeniat()
    {
        var (ctx, _, _, _, _, _, _) = await CrearEscenarioAsync();
        await using var _ = ctx;

        var csv = string.Join('\n',
            "codigo_interno,codigo_seniat_xml,concepto,tipo_sujeto,pct_base,pct_retencion,es_tarifa_2,aplica_sustraendo,factor_sustraendo_ut,activo",
            "HON-01,,Honorarios profesionales no mercantiles,PN-R,100.00,3.00,false,true,2.500002,true",
            "1. REG-02,,Regalias y participaciones analogas,PJ-ND,90.00,0.00,true,false,0.000000,true",
            "AST-02,,Asistencia tecnica del exterior,PJ-ND,30.00,0.00,true,false,0.000000,true"
        );

        var httpCtx = new DefaultHttpContext { User = CrearAdminClaims() };
        httpCtx.Request.ContentType = "application/json";
        var jsonBytes = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { csvTexto = csv }));
        httpCtx.Request.Body = new MemoryStream(jsonBytes);

        var ctrl = new ConceptosOperacionalesController(
            ctx,
            new EmpresaAccessService(ctx),
            new ConfigurationBuilder().Build(),
            new ConfigService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = httpCtx }
        };

        var ok = Assert.IsType<OkObjectResult>(await ctrl.ImportarCsvIslr(empresaId: 1));
        Assert.NotNull(ok.Value);

        // HON-01 tenía CodigoSeniat "002" y el CSV vino vacío -> debe conservarse "002"
        var hon01 = await ctx.ConceptosOperacionales.AsNoTracking().SingleAsync(c => c.EmpresaId == 1 && c.CodigoInterno == "HON-01");
        Assert.Equal("002", hon01.CodigoSeniat);
        Assert.Equal("PNR", hon01.TipoPersona);
        Assert.Equal("2.1.1.02", hon01.CuentaContable);

        // "1. REG-02" limpiado a "REG-02" y PJ-ND normalizado a "PJND"
        var reg02 = await ctx.ConceptosOperacionales.AsNoTracking().SingleAsync(c => c.EmpresaId == 1 && c.CodigoInterno == "REG-02");
        Assert.Equal("PJND", reg02.TipoPersona);
        Assert.True(reg02.EsTarifa2);
        Assert.Equal(90.00m, reg02.PorcentajeBaseImponible);

        var ast02 = await ctx.ConceptosOperacionales.AsNoTracking().SingleAsync(c => c.EmpresaId == 1 && c.CodigoInterno == "AST-02");
        Assert.Equal("PJND", ast02.TipoPersona);
        Assert.Equal(30.00m, ast02.PorcentajeBaseImponible);
        Assert.Equal("2.1.1.02", ast02.CuentaContable);
    }
}
