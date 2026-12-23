using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class IslrFase4XmlCierreArcTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static DeclaracionesController CrearController(TytedContext context, string rol = "AdminEmpresa", int usuarioId = 1)
    {
        if (!context.Usuarios.Any(u => u.Id == usuarioId))
        {
            context.Usuarios.Add(new Usuario
            {
                Id = usuarioId,
                Username = $"user{usuarioId}",
                NombreCompleto = $"Usuario {rol}",
                Rol = rol,
                Activo = true
            });
        }
        if (!context.UsuariosEmpresas.Any(ue => ue.UsuarioId == usuarioId && ue.EmpresaId == 1))
        {
            context.UsuariosEmpresas.Add(new UsuarioEmpresa
            {
                UsuarioId = usuarioId,
                EmpresaId = 1,
                RolEnEmpresa = rol,
                Activo = true
            });
        }
        context.SaveChanges();

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, $"user{usuarioId}"),
            new Claim(ClaimTypes.Role, rol)
        }, "Test");

        return new DeclaracionesController(context, new EmpresaAccessService(context))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    private static readonly JsonSerializerOptions JsonCamel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static JsonDocument AsJson(IActionResult actionResult)
    {
        var obj = Assert.IsType<OkObjectResult>(actionResult);
        return JsonDocument.Parse(JsonSerializer.Serialize(obj.Value, JsonCamel));
    }

    private static void SembrarBaseContable(TytedContext ctx, int empresaId = 1)
    {
        ctx.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = empresaId,
            Anio = 2026,
            Mes = 12,
            TipoPeriodo = "Mensual",
            Nombre = "Diciembre 2026",
            FechaInicio = new DateTime(2026, 12, 1),
            FechaFin = new DateTime(2026, 12, 31, 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
        });
        ctx.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = empresaId, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = empresaId, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = empresaId, CodigoCuenta = "2.1.1.02", NombreCuenta = "ISLR por Enterar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Activa = true }
        );
        ctx.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { EmpresaId = empresaId, NombreConcepto = "PROVEEDORES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.01", CuentaContableId = 2 },
            new ConceptoOperacional { EmpresaId = empresaId, NombreConcepto = "ISLR_RETENIDO_POR_ENTERAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.02", CuentaContableId = 3 }
        );
    }

    [Fact]
    public async Task XmlIslr_ConsolidaCompraGastoMedicoYTarifa2_Utf8SinBom_ConYSinFechaOperacion()
    {
        using var ctx = CrearContexto();
        var empresa = new Empresa
        {
            Id = 1,
            RazonSocial = "Clínica Blindada C.A.",
            RIF = "J-400000061",
            IncluirFechaOperacionXml = false
        };
        ctx.Empresa.Add(empresa);

        var provCompra = new Proveedor { CodigoProv = 1, EmpresaId = 1, Razonsocial = "PROVEEDOR COMPRA", RIF = "J-301112223" };
        var provGasto = new Proveedor { CodigoProv = 2, EmpresaId = 1, Razonsocial = "PROVEEDOR EXTERIOR", RIF = "J-309998887" };
        var medico = new Medico { Id = 10, EmpresaId = 1, NombreCompleto = "DR. PEDRO PEREZ", Rif = "v-145556660", Especialidad = "CIRUGIA" };
        ctx.Proveedores.AddRange(provCompra, provGasto);
        ctx.Medicos.Add(medico);

        var conCompra = new ConceptoOperacional { Id = 101, EmpresaId = 1, NombreConcepto = "Servicios", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CodigoSeniat = "024", PermiteControlNA = false };
        var conTarifa2 = new ConceptoOperacional { Id = 102, EmpresaId = 1, NombreConcepto = "Asistencia Técnica PJND", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CodigoSeniat = "038", EsTarifa2 = true, PermiteControlNA = true };
        var conMedico = new ConceptoOperacional { Id = 103, EmpresaId = 1, NombreConcepto = "Honorarios PNR", TipoOperacion = "ISLR", CuentaContable = "2.1.1.02", CodigoSeniat = "002", PermiteControlNA = true };
        ctx.ConceptosOperacionales.AddRange(conCompra, conTarifa2, conMedico);

        var compra = new Compra { Id = 11, EmpresaId = 1, CodigoProv = 1, TipoMoneda = "VES", NumeroFactura = "FC-001", NumeroControl = "00-001234", FechaCompra = new DateTime(2026, 12, 5) };
        var gasto = new Gasto { Id = 22, EmpresaId = 1, CodigoProv = 2, Concepto = "Licencia", NumeroFactura = "FG-002", NumeroControl = "NA", Fecha = new DateTime(2026, 12, 8) };
        var liq = new LiquidacionMedico
        {
            Id = 33,
            EmpresaId = 1,
            MedicoId = 10,
            NumeroLiquidacion = "LIQ-202612-0001",
            NumeroFacturaMedico = "HM-550",
            NumeroControlMedico = null, // Debe viajar como "NA"
            FechaLiquidacion = new DateTime(2026, 12, 10)
        };
        ctx.Compras.Add(compra);
        ctx.Gastos.Add(gasto);
        ctx.LiquidacionesMedicos.Add(liq);

        ctx.RetencionesIslrEmitidas.AddRange(
            // 1) Compra
            new RetencionIslrEmitida
            {
                EmpresaId = 1, CompraId = 11, ConceptoOperacionalId = 101,
                FechaRetencion = new DateTime(2026, 12, 5), NumeroComprobante = "20261200000001",
                ProveedorRif = "J-301112223", NumeroFactura = "FC-001", NumeroControl = "00-001234",
                CodigoConcepto = "024", BaseImponibleBs = 10000m, PorcentajeRetencion = 2m, MontoRetenidoBs = 200m, Estado = "Emitida"
            },
            // 2) Gasto Tarifa 2 PJND tramo 22.00%
            new RetencionIslrEmitida
            {
                EmpresaId = 1, GastoId = 22, ConceptoOperacionalId = 102, EsTarifa2 = true,
                FechaRetencion = new DateTime(2026, 12, 8), NumeroComprobante = "20261200000002",
                ProveedorRif = "J-309998887", NumeroFactura = "FG-002", NumeroControl = "NA",
                CodigoConcepto = "038", BaseImponibleBs = 50000m, PorcentajeRetencion = 22m, MontoRetenidoBs = 11000m, Estado = "Emitida"
            },
            // 3) Liquidación Médica
            new RetencionIslrEmitida
            {
                EmpresaId = 1, LiquidacionMedicoId = 33, ConceptoOperacionalId = 103,
                FechaRetencion = new DateTime(2026, 12, 10), NumeroComprobante = "20261200000003",
                ProveedorRif = "V145556660", NumeroFactura = "LIQ-202612-0001", NumeroControl = null,
                CodigoConcepto = "002", BaseImponibleBs = 8000m, PorcentajeRetencion = 3m, MontoRetenidoBs = 132.50m, Estado = "Emitida"
            },
            // 4) Anulada (debe excluirse)
            new RetencionIslrEmitida
            {
                EmpresaId = 1, CompraId = 11, ConceptoOperacionalId = 101,
                FechaRetencion = new DateTime(2026, 12, 11), NumeroComprobante = "20261200000004",
                ProveedorRif = "J-301112223", NumeroFactura = "FC-999", NumeroControl = "00-009999",
                CodigoConcepto = "024", BaseImponibleBs = 1000m, PorcentajeRetencion = 2m, MontoRetenidoBs = 20m, Estado = "Anulada"
            },
            // 5) Monto retenido en 0.00 (debe excluirse)
            new RetencionIslrEmitida
            {
                EmpresaId = 1, CompraId = 11, ConceptoOperacionalId = 103,
                FechaRetencion = new DateTime(2026, 12, 12), NumeroComprobante = "20261200000005",
                ProveedorRif = "V145556660", NumeroFactura = "FC-000", NumeroControl = "00-000001",
                CodigoConcepto = "002", BaseImponibleBs = 100m, PorcentajeRetencion = 3m, MontoRetenidoBs = 0m, Estado = "Emitida"
            }
        );
        await ctx.SaveChangesAsync();

        var controller = CrearController(ctx);
        var resXml1 = await controller.GetXmlIslr(empresaId: 1, periodo: "202612");
        var file1 = Assert.IsType<FileContentResult>(resXml1);

        // UTF-8 SIN BOM
        Assert.False(file1.FileContents.Length >= 3
            && file1.FileContents[0] == 0xEF
            && file1.FileContents[1] == 0xBB
            && file1.FileContents[2] == 0xBF);

        var xmlDoc1 = XDocument.Parse(Encoding.UTF8.GetString(file1.FileContents));
        Assert.Equal("RelacionRetencionesISLR", xmlDoc1.Root!.Name.LocalName);
        Assert.Equal("J400000061", xmlDoc1.Root.Attribute("RifAgente")!.Value);
        Assert.Equal("202612", xmlDoc1.Root.Attribute("Periodo")!.Value);

        var detalles1 = xmlDoc1.Root.Elements("DetalleRetencion").ToList();
        Assert.Equal(3, detalles1.Count); // Solo Compra + Gasto Tarifa2 + Médico (excluye Anulada y 0.00)

        // Sin <FechaOperacion> cuando IncluirFechaOperacionXml == false
        Assert.All(detalles1, d => Assert.Null(d.Element("FechaOperacion")));

        // Verificar Tarifa 2 real 22.00
        var detTarifa2 = detalles1.Single(d => d.Element("CodigoConcepto")!.Value == "038");
        Assert.Equal("22.00", detTarifa2.Element("PorcentajeRetencion")!.Value);
        Assert.Equal("NA", detTarifa2.Element("NumeroControl")!.Value);

        // Verificar Liquidación Médica
        var detMed = detalles1.Single(d => d.Element("CodigoConcepto")!.Value == "002");
        Assert.Equal("V145556660", detMed.Element("RifRetenido")!.Value);
        Assert.Equal("HM550", detMed.Element("NumeroFactura")!.Value);
        Assert.Equal("NA", detMed.Element("NumeroControl")!.Value);

        // Activar IncluirFechaOperacionXml = true
        var empTrack = await ctx.Empresa.FirstAsync(e => e.Id == 1);
        empTrack.IncluirFechaOperacionXml = true;
        await ctx.SaveChangesAsync();

        var file2 = Assert.IsType<FileContentResult>(await controller.GetXmlIslr(empresaId: 1, periodo: "202612"));
        var xmlDoc2 = XDocument.Parse(Encoding.UTF8.GetString(file2.FileContents));
        var detalles2 = xmlDoc2.Root!.Elements("DetalleRetencion").ToList();
        Assert.Equal("05/12/2026", detalles2[0].Element("FechaOperacion")!.Value);
        Assert.Equal("08/12/2026", detalles2[1].Element("FechaOperacion")!.Value);
        Assert.Equal("10/12/2026", detalles2[2].Element("FechaOperacion")!.Value);
    }

    [Fact]
    public async Task PreValidacionXml_DetectaCodigoSeniatInvalido_YFechaFueraDePeriodo_YBloqueaXmlCon400()
    {
        using var ctx = CrearContexto();
        var empresa = new Empresa { Id = 1, RazonSocial = "Clínica Prueba C.A.", RIF = "J400000061" };
        ctx.Empresa.Add(empresa);
        var conceptoSinSeniat = new ConceptoOperacional
        {
            Id = 50,
            EmpresaId = 1,
            NombreConcepto = "Sin código",
            TipoOperacion = "ISLR",
            CuentaContable = "2.1.1.02",
            CodigoSeniat = "AB", // Inválido: no son 3 dígitos
            PermiteControlNA = false
        };
        ctx.ConceptosOperacionales.Add(conceptoSinSeniat);
        ctx.Proveedores.Add(new Proveedor { CodigoProv = 1, EmpresaId = 1, Razonsocial = "PROV", RIF = "J301112223" });
        ctx.Compras.Add(new Compra { Id = 9, EmpresaId = 1, CodigoProv = 1, TipoMoneda = "VES", NumeroFactura = "F-9", NumeroControl = "" });
        ctx.RetencionesIslrEmitidas.Add(new RetencionIslrEmitida
        {
            EmpresaId = 1,
            CompraId = 9,
            ConceptoOperacionalId = 50,
            FechaRetencion = new DateTime(2026, 12, 14),
            NumeroComprobante = "20261200000099",
            ProveedorRif = "J301112223",
            NumeroFactura = "F-9",
            NumeroControl = "",
            CodigoConcepto = "AB",
            BaseImponibleBs = 2000m,
            PorcentajeRetencion = 2m,
            MontoRetenidoBs = 40m,
            Estado = "Emitida"
        });
        await ctx.SaveChangesAsync();

        var controller = CrearController(ctx);

        // 1) Endpoint validar-xml detecta errores de código SENIAT y N° Control vacío
        var valJson = AsJson(await controller.ValidarXmlIslr(empresaId: 1, periodo: "202612"));
        Assert.False(valJson.RootElement.GetProperty("valido").GetBoolean());
        Assert.True(valJson.RootElement.GetProperty("errores").GetArrayLength() >= 2);

        // 2) Endpoint islr/xml bloquea con 400 BadRequest
        var badXml = await controller.GetXmlIslr(empresaId: 1, periodo: "202612");
        Assert.IsType<BadRequestObjectResult>(badXml);

        // 3) Validación directa detecta fecha fuera del período (mes 11 vs período 202612)
        var retFueraMes = new RetencionIslrEmitida
        {
            EmpresaId = 1,
            FechaRetencion = new DateTime(2026, 11, 29),
            NumeroComprobante = "20261100000001",
            ProveedorRif = "J301112223",
            NumeroFactura = "F-11",
            NumeroControl = "00-000011",
            CodigoConcepto = "024",
            BaseImponibleBs = 1000m,
            PorcentajeRetencion = 2m,
            MontoRetenidoBs = 20m,
            Estado = "Emitida"
        };
        var resFuera = DeclaracionesSeniatService.ValidarXmlIslr(empresa, new[] { retFueraMes }, 2026, 12);
        Assert.False(resFuera.Valido);
        Assert.Contains(resFuera.Errores, e => e.Campo == "FechaOperacion");
    }

    [Fact]
    public async Task CierreMensual_MarcaDeclaradaYBloqueaAnulacion_ReabrirSoloSupervisorVuelveAPendiente()
    {
        using var ctx = CrearContexto();
        SembrarBaseContable(ctx, empresaId: 1);
        ctx.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Prueba C.A.", RIF = "J400000061" });
        ctx.Proveedores.Add(new Proveedor { CodigoProv = 1, EmpresaId = 1, Razonsocial = "PROV C.A.", RIF = "J301112223" });
        ctx.ConceptosOperacionales.Add(new ConceptoOperacional
        {
            Id = 200, EmpresaId = 1, NombreConcepto = "Servicios", TipoOperacion = "ISLR",
            CuentaContable = "2.1.1.02", CodigoSeniat = "024", PorcentajeRetencion = 2m
        });
        ctx.Compras.Add(new Compra
        {
            Id = 77, EmpresaId = 1, CodigoProv = 1, TipoMoneda = "VES", NumeroFactura = "F-77", NumeroControl = "00-000077",
            FechaCompra = new DateTime(2026, 12, 10), TotalMonedaBase = 100m, TotalMonedaExt = 1000m
        });
        var ret = new RetencionIslrEmitida
        {
            Id = 500, EmpresaId = 1, CompraId = 77, ConceptoOperacionalId = 200,
            FechaRetencion = new DateTime(2026, 12, 10), NumeroComprobante = "20261200000077",
            ProveedorRif = "J301112223", NumeroFactura = "F-77", NumeroControl = "00-000077",
            CodigoConcepto = "024", BaseImponibleBs = 1000m, PorcentajeRetencion = 2m, MontoRetenidoBs = 20m,
            Estado = "Emitida", EstadoDeclaracion = "PENDIENTE"
        };
        ctx.RetencionesIslrEmitidas.Add(ret);
        await ctx.SaveChangesAsync();

        var ctrlAdmin = CrearController(ctx, rol: "AdminEmpresa", usuarioId: 1);
        var ctrlContador = CrearController(ctx, rol: "Contador", usuarioId: 2);

        // 1) Cerrar período
        var resCierre = await ctrlContador.CerrarPeriodoIslr(new CerrarPeriodoIslrRequest
        {
            EmpresaId = 1,
            Periodo = "202612",
            FechaDeclaracion = new DateTime(2027, 1, 8),
            NumeroPlanillaPago = "PLAN-9988"
        });
        var jsonCierre = AsJson(resCierre);
        Assert.Equal("DECLARADA", jsonCierre.RootElement.GetProperty("estadoPeriodo").GetString());

        var retDb = await ctx.RetencionesIslrEmitidas.SingleAsync(r => r.Id == 500);
        Assert.Equal("DECLARADA", retDb.EstadoDeclaracion);
        Assert.Equal("202612", retDb.PeriodoEnterado);

        // 2) Anulación de retención o compra declarada se bloquea con error tributario claro
        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var retSvc = new RetencionIslrService(ctx, motor, new ConfigService(ctx));
        var compraSvc = new CompraService(ctx, motor, new BancosService(ctx), null, new RetencionIvaService(ctx, motor), retSvc);

        var exRet = await Assert.ThrowsAsync<InvalidOperationException>(() => retSvc.AnularAsync(retDb, "Intento post cierre"));
        Assert.Contains("ya fue declarado", exRet.Message);

        var exCompra = await Assert.ThrowsAsync<InvalidOperationException>(() => compraSvc.AnularCompraAsync(77, usuarioId: 1));
        Assert.Contains("ya fue declarado", exCompra.Message);

        // 3) Contador NO puede reabrir; AdminEmpresa SÍ puede con motivo obligatorio
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => ctrlContador.ReabrirPeriodoIslr(new ReabrirPeriodoIslrRequest
        {
            EmpresaId = 1,
            Periodo = "202612",
            Motivo = "Sustitutiva"
        }));

        var resReabrir = await ctrlAdmin.ReabrirPeriodoIslr(new ReabrirPeriodoIslrRequest
        {
            EmpresaId = 1,
            Periodo = "202612",
            Motivo = "Ajuste nota de crédito en sustitutiva"
        });
        var jsonReabrir = AsJson(resReabrir);
        Assert.Equal("PENDIENTE", jsonReabrir.RootElement.GetProperty("estadoPeriodo").GetString());

        retDb = await ctx.RetencionesIslrEmitidas.SingleAsync(r => r.Id == 500);
        Assert.Equal("PENDIENTE", retDb.EstadoDeclaracion);
        Assert.Null(retDb.PeriodoEnterado);
    }

    [Fact]
    public async Task ArcAnual_ConsolidaMismoRifDeGastoYLiquidacionMedico_ConAcumuladosMensualesExactos()
    {
        using var ctx = CrearContexto();
        ctx.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Consolidada C.A.", RIF = "J400000061", Direccion = "CARACAS" });
        ctx.Proveedores.Add(new Proveedor { CodigoProv = 1, EmpresaId = 1, Razonsocial = "DR. LUIS GOMEZ (SERV)", RIF = "V-123456789", PersonaISLR = "PNR" });
        ctx.Medicos.Add(new Medico { Id = 5, EmpresaId = 1, NombreCompleto = "DR. LUIS GOMEZ", Rif = "v123456789", TipoPersonaISLR = "PNR", Especialidad = "CARDIOLOGIA" });
        ctx.ConceptosOperacionales.Add(new ConceptoOperacional
        {
            Id = 300, EmpresaId = 1, NombreConcepto = "Honorarios PNR", TipoOperacion = "ISLR",
            CuentaContable = "2.1.1.02", CodigoSeniat = "002"
        });
        ctx.Gastos.Add(new Gasto { Id = 41, EmpresaId = 1, CodigoProv = 1, NumeroFactura = "G-01", NumeroControl = "00-001", Concepto = "Asesoría", Fecha = new DateTime(2026, 3, 15) });
        ctx.LiquidacionesMedicos.Add(new LiquidacionMedico { Id = 61, EmpresaId = 1, MedicoId = 5, NumeroLiquidacion = "LIQ-1", NumeroFacturaMedico = "HM-10", FechaLiquidacion = new DateTime(2026, 10, 20) });

        ctx.RetencionesIslrEmitidas.AddRange(
            // Marzo (Gasto): Base 5,000 Bs, Retenido 42.50 Bs, Sustraendo 107.50 Bs
            new RetencionIslrEmitida
            {
                EmpresaId = 1, GastoId = 41, ConceptoOperacionalId = 300,
                FechaRetencion = new DateTime(2026, 3, 15), NumeroComprobante = "20260300000001",
                ProveedorRif = "V123456789", ProveedorNombre = "DR. LUIS GOMEZ",
                NumeroFactura = "G-01", CodigoConcepto = "002",
                BaseImponibleBs = 5000m, PorcentajeRetencion = 3m, SustraendoBs = 107.50m, MontoRetenidoBs = 42.50m,
                Estado = "Emitida"
            },
            // Octubre (Médico): Base 10,000 Bs, Retenido 192.50 Bs, Sustraendo 107.50 Bs
            new RetencionIslrEmitida
            {
                EmpresaId = 1, LiquidacionMedicoId = 61, ConceptoOperacionalId = 300,
                FechaRetencion = new DateTime(2026, 10, 20), NumeroComprobante = "20261000000002",
                ProveedorRif = "V-12345678-9", ProveedorNombre = "DR. LUIS GOMEZ",
                NumeroFactura = "HM-10", CodigoConcepto = "002",
                BaseImponibleBs = 10000m, PorcentajeRetencion = 3m, SustraendoBs = 107.50m, MontoRetenidoBs = 192.50m,
                Estado = "Emitida"
            }
        );
        await ctx.SaveChangesAsync();

        var ctrl = CrearController(ctx);
        var benJson = AsJson(await ctrl.GetBeneficiariosArc(empresaId: 1, anio: 2026));
        var lista = benJson.RootElement;
        Assert.Equal(1, lista.GetArrayLength());

        var unico = lista[0];
        Assert.Equal("V123456789", unico.GetProperty("rif").GetString());
        Assert.Equal(2, unico.GetProperty("cantidadComprobantes").GetInt32());
        Assert.Equal(15000m, unico.GetProperty("totalBaseBs").GetDecimal());
        Assert.Equal(235m, unico.GetProperty("totalRetenidoBs").GetDecimal());
        var origenes = unico.GetProperty("origenes").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("Proveedor", origenes);
        Assert.Contains("Médico", origenes);

        var detJson = AsJson(await ctrl.GetDetalleArc(empresaId: 1, anio: 2026, rif: "V-123456789"));
        var meses = detJson.RootElement.GetProperty("meses").EnumerateArray().ToList();
        Assert.Equal(12, meses.Count);

        var marzo = meses[2]; // index 2 = Mes 3
        Assert.Equal(5000m, marzo.GetProperty("montoPagadoAbonadoBs").GetDecimal());
        Assert.Equal(42.50m, marzo.GetProperty("impuestoRetenidoBs").GetDecimal());
        Assert.Equal(5000m, marzo.GetProperty("acumuladoPagadoBs").GetDecimal());
        Assert.Equal(42.50m, marzo.GetProperty("acumuladoRetenidoBs").GetDecimal());

        var octubre = meses[9]; // index 9 = Mes 10
        Assert.Equal(10000m, octubre.GetProperty("montoPagadoAbonadoBs").GetDecimal());
        Assert.Equal(192.50m, octubre.GetProperty("impuestoRetenidoBs").GetDecimal());
        Assert.Equal(15000m, octubre.GetProperty("acumuladoPagadoBs").GetDecimal());
        Assert.Equal(235m, octubre.GetProperty("acumuladoRetenidoBs").GetDecimal());

        var totAnuales = detJson.RootElement.GetProperty("totalesAnuales");
        Assert.Equal(15000m, totAnuales.GetProperty("totalPagadoAbonadoBs").GetDecimal());
        Assert.Equal(235m, totAnuales.GetProperty("totalImpuestoRetenidoBs").GetDecimal());
    }
}
