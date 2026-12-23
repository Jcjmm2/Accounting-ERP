using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.DTOs;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class IslrFase3IntegracionTests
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

    private static MotorAsientosAutomaticos CrearMotor(TytedContext ctx)
        => new(ctx, new AsientoContableService(ctx), new MappingContable());

    private static async Task<(
        TytedContext ctx,
        ConceptoOperacional honPnr,
        ConceptoOperacional honPjd,
        ConceptoOperacional servPjd,
        CuentaBancaria banco,
        MotorCalculoIslrService motorIslr,
        RetencionIslrService retIslrSvc)> CrearEscenarioAsync(string momentoDefecto = "ABONO_EN_CUENTA")
    {
        var ctx = CrearContexto();
        ctx.Empresa.Add(new Empresa
        {
            Id = 1,
            RazonSocial = "Clínica Fase 3 C.A.",
            RIF = "J400000061",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = "Ordinario",
            MomentoRetencionIslrDefecto = momentoDefecto
        });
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

        var ctas = new[]
        {
            new CuentaContable { Id = 1, EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 1, CodigoCuenta = "1.1.2.1.05", NombreCuenta = "Banesco VES", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 1, CodigoCuenta = "1.1.2.01", NombreCuenta = "Inventario", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 1, CodigoCuenta = "1.1.5.02", NombreCuenta = "IVA Crédito Fiscal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 6, EmpresaId = 1, CodigoCuenta = "2.1.1.02", NombreCuenta = "ISLR Retenido por Enterar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 7, EmpresaId = 1, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 8, EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Activa = true },
            new CuentaContable { Id = 9, EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Gastos Operativos", TipoCuenta = "Egreso", Naturaleza = "D", EsMovimiento = true, Activa = true }
        };
        ctx.CuentasContables.AddRange(ctas);

        var banco = new CuentaBancaria
        {
            Id = 1,
            EmpresaId = 1,
            Banco = "BANESCO",
            NumeroCuenta = "01340000000000000001",
            Moneda = "VES",
            TipoCuenta = "Corriente",
            Titular = "CLINICA FASE 3",
            CuentaContableId = 2,
            Activa = true
        };
        ctx.CuentasBancarias.Add(banco);

        ctx.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "PROVEEDORES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.01", CuentaContableId = 5 },
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "CXP_PROVEEDORES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.01", CuentaContableId = 5 },
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "INVENTARIO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.2.01", CuentaContableId = 3 },
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "IVA_CREDITO_FISCAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.02", CuentaContableId = 4 },
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "HONORARIOS_MEDICOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.1.08", CuentaContableId = 7 },
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "ISLR_RETENIDO_POR_ENTERAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.02", CuentaContableId = 6 },
            new ConceptoOperacional { EmpresaId = 1, NombreConcepto = "COMISION_CLINICA", TipoOperacion = "SISTEMA", CuentaContable = "4.1.1", CuentaContableId = 8 }
        );

        var configSvc = new ConfigService(ctx);
        await configSvc.SetUnidadTributariaVigenteAsync(43m, "G.O. Test", new DateTime(2025, 1, 1));

        var honPnr = new ConceptoOperacional
        {
            EmpresaId = 1,
            NombreConcepto = "Honorarios Médicos PNR",
            TipoOperacion = "ISLR",
            CuentaContable = "2.1.1.02",
            CuentaContableId = 6,
            CodigoInterno = "HON-01",
            CodigoSeniat = "002",
            TipoPersona = "PNR",
            PorcentajeBaseImponible = 100m,
            PorcentajeRetencion = 3m,
            EsTarifa2 = false,
            AplicaSustraendo = true,
            FactorSustraendoUt = 2.500002m,
            MontoSustraendoBs = 107.50m,
            Activo = true
        };
        var honPjd = new ConceptoOperacional
        {
            EmpresaId = 1,
            NombreConcepto = "Honorarios Profesionales PJD",
            TipoOperacion = "ISLR",
            CuentaContable = "2.1.1.02",
            CuentaContableId = 6,
            CodigoInterno = "HON-03",
            CodigoSeniat = "004",
            TipoPersona = "PJD",
            PorcentajeBaseImponible = 100m,
            PorcentajeRetencion = 5m,
            EsTarifa2 = false,
            AplicaSustraendo = false,
            Activo = true
        };
        var servPjd = new ConceptoOperacional
        {
            EmpresaId = 1,
            NombreConcepto = "Servicios Técnicos PJD",
            TipoOperacion = "ISLR",
            CuentaContable = "2.1.1.02",
            CuentaContableId = 6,
            CodigoInterno = "SRV-02",
            CodigoSeniat = "024",
            TipoPersona = "PJD",
            PorcentajeBaseImponible = 100m,
            PorcentajeRetencion = 2m,
            EsTarifa2 = false,
            AplicaSustraendo = false,
            Activo = true
        };
        ctx.ConceptosOperacionales.AddRange(honPnr, honPjd, servPjd);

        ctx.Clientes.Add(new Cliente
        {
            Id = 50,
            EmpresaId = 1,
            Nombre = "PACIENTE PRUEBA",
            Rif = "V15000111",
            TipoIdentificacion = "CI",
            Direccion = "CARACAS",
            EsPaciente = true
        });

        await ctx.SaveChangesAsync();

        var motor = CrearMotor(ctx);
        var motorIslr = new MotorCalculoIslrService(ctx, configSvc);
        var retIslrSvc = new RetencionIslrService(ctx, motor, configSvc, motorIslr);
        return (ctx, honPnr, honPjd, servPjd, banco, motorIslr, retIslrSvc);
    }

    private static async Task<VentaDetalle> CrearVentaDetalleHonorarioAsync(
        TytedContext ctx,
        int medicoId,
        decimal montoUsd,
        decimal tasa = 10m,
        int? ventaId = null)
    {
        var vid = ventaId ?? (await ctx.Ventas.CountAsync()) + 1;
        var detId = (await ctx.VentasDetalle.CountAsync()) + 1001;
        var montoBs = Math.Round(montoUsd * tasa, 2);
        if (!await ctx.Productos.AnyAsync(p => p.CodigoProd == "HON01" && p.EmpresaId == 1))
        {
            ctx.Productos.Add(new Producto
            {
                CodigoProd = "HON01",
                EmpresaId = 1,
                Descripcion = "CONSULTA ESPECIALISTA",
                EsServicio = true,
                ControlaInventario = false,
                NaturalezaItem = "HONORARIO"
            });
            ctx.ProductosUnidad.Add(new ProductosUnidad
            {
                IdProductoUnidad = 9901,
                CodigoProd = "HON01",
                NombreUnidad = "SERVICIO",
                CantidadEquivalente = 1m,
                PrecioMonedaBase = montoUsd
            });
        }
        var venta = new Venta
        {
            VentaId = vid,
            EmpresaId = 1,
            ClienteId = 50,
            NumeroFactura = $"F-{vid:D6}",
            FechaVenta = new DateTime(2026, 12, 10, 12, 0, 0),
            TasaDeCambio = tasa,
            SubtotalMonedaBase = montoUsd,
            TotalMonedaBase = montoUsd,
            SubtotalMonedaExt = montoBs,
            TotalMonedaExt = montoBs,
            TotalAPagarMonedaBase = montoUsd,
            TotalAPagarMonedaExt = montoBs,
            TipoDocumento = "FAC",
            EstadoFiscal = "EMITIDA"
        };
        var det = new VentaDetalle
        {
            IdDetalle = detId,
            VentaId = vid,
            CodigoProd = "HON01",
            IdProductoUnidad = 9901,
            NombreUnidad = "SERVICIO",
            DescripcionSnapshot = "CONSULTA ESPECIALISTA",
            Cantidad = 1m,
            PrecioUnitarioMonedaBase = montoUsd,
            SubtotalLineaMonedaBase = montoUsd,
            TotalLineaMonedaBase = montoUsd,
            PrecioUnitarioMonedaExt = montoBs,
            SubtotalLineaMonedaExt = montoBs,
            TotalLineaMonedaExt = montoBs,
            EsCuentaDeTerceros = true,
            MedicoId = medicoId,
            NaturalezaItem = "HONORARIO"
        };
        venta.Detalles.Add(det);
        ctx.Ventas.Add(venta);
        await ctx.SaveChangesAsync();
        return det;
    }

    [Fact]
    public async Task LiquidacionMedico_PNR_GeneraRetencionYSinDobleAsientoEnPago()
    {
        var (ctx, honPnr, _, _, banco, motorIslr, retIslrSvc) = await CrearEscenarioAsync();
        var medico = new Medico
        {
            Id = 10,
            EmpresaId = 1,
            NombreCompleto = "DR. CARLOS MENDOZA",
            Rif = "V12345678",
            Especialidad = "INFECTOLOGIA",
            TipoPersonaISLR = "PNR",
            ConceptoIslrSugeridoId = honPnr.Id,
            PorcentajeComisionClinica = 0m,
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        };
        ctx.Medicos.Add(medico);
        await ctx.SaveChangesAsync();

        // 500 USD * 10 Bs/$ = 5,000 Bs (> 3,583.33 Bs mínimo tributario PNR @ UT 43 Bs)
        var det = await CrearVentaDetalleHonorarioAsync(ctx, medico.Id, 500m, 10m);

        var motor = CrearMotor(ctx);
        var controller = new LiquidacionesMedicosController(
            ctx, new EmpresaAccessService(ctx), motor, new BancosService(ctx),
            motorIslr, retIslrSvc, new ConfigService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearAdminClaims() } }
        };

        var resCrear = await controller.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 1,
            MedicoId = medico.Id,
            VentaDetalleIds = new List<int> { det.IdDetalle },
            ConceptoIslrId = honPnr.Id,
            NumeroFacturaMedico = "000123",
            NumeroControlMedico = "00-000123",
            FechaLiquidacion = new DateTime(2026, 12, 12),
            TasaDeCambio = 10m
        });

        var okCrear = Assert.IsType<OkObjectResult>(resCrear);
        var liq = Assert.IsType<LiquidacionMedico>(okCrear.Value);

        // 5,000 * 3% - 107.50 = 42.50 Bs
        Assert.Equal(3m, liq.PorcentajeIslr);
        Assert.Equal(107.50m, liq.MontoSustraendoBs);
        Assert.Equal(42.50m, liq.MontoIslrRetenidoBs);
        Assert.Equal(4957.50m, liq.NetoAPagarMedicoBs);

        var ret = await ctx.RetencionesIslrEmitidas.SingleAsync(r => r.LiquidacionMedicoId == liq.Id);
        Assert.Equal("000123", ret.NumeroFactura);
        Assert.Equal("00-000123", ret.NumeroControl);
        Assert.Equal(42.50m, ret.MontoRetenidoBs);
        Assert.Null(ret.AsientoContableId); // Se contabiliza una sola vez en AsientoLiquidacionId

        var asientoLiq = await ctx.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == liq.AsientoLiquidacionId);
        Assert.Equal(asientoLiq.Detalles.Sum(d => d.Debe), asientoLiq.Detalles.Sum(d => d.Haber));
        Assert.Equal(42.50m, Assert.Single(asientoLiq.Detalles, d => d.CuentaContableId == 6).Haber);

        // Pagar posteriormente: NO crea segunda retención ni duplica ISLR por enterar
        var resPago = await controller.PagarLiquidacion(liq.Id, new PagarLiquidacionMedicoDto
        {
            CuentaBancariaId = banco.Id,
            ReferenciaPago = "TRF-9988",
            FechaPago = new DateTime(2026, 12, 15),
            TasaDeCambio = 10m
        });
        Assert.IsType<OkObjectResult>(resPago);

        Assert.Equal(1, await ctx.RetencionesIslrEmitidas.CountAsync(r => r.LiquidacionMedicoId == liq.Id));
        var asientoPago = await ctx.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == liq.AsientoPagoId);
        Assert.DoesNotContain(asientoPago.Detalles, d => d.CuentaContableId == 6);
    }

    [Fact]
    public async Task LiquidacionMedico_PJD_SinSustraendo_Y_ExentoIslr_NoEmiteComprobante()
    {
        var (ctx, _, honPjd, _, _, motorIslr, retIslrSvc) = await CrearEscenarioAsync();
        var medicoPjd = new Medico
        {
            Id = 20,
            EmpresaId = 1,
            NombreCompleto = "UNIDAD MEDICA NORTE C.A.",
            Rif = "J312345678",
            Especialidad = "IMAGENOLOGIA",
            TipoPersonaISLR = "PJD",
            ConceptoIslrSugeridoId = honPjd.Id,
            PorcentajeComisionClinica = 0m,
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        };
        var medicoExento = new Medico
        {
            Id = 21,
            EmpresaId = 1,
            NombreCompleto = "FUNDACION SALUD EXENTA",
            Rif = "J400099991",
            Especialidad = "PEDIATRIA",
            TipoPersonaISLR = "PJD",
            EsExentoIslr = true,
            PorcentajeComisionClinica = 0m,
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        };
        ctx.Medicos.AddRange(medicoPjd, medicoExento);
        await ctx.SaveChangesAsync();

        var detPjd = await CrearVentaDetalleHonorarioAsync(ctx, medicoPjd.Id, 200m, 10m);
        var detExento = await CrearVentaDetalleHonorarioAsync(ctx, medicoExento.Id, 500m, 10m);

        var controller = new LiquidacionesMedicosController(
            ctx, new EmpresaAccessService(ctx), CrearMotor(ctx), new BancosService(ctx),
            motorIslr, retIslrSvc, new ConfigService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearAdminClaims() } }
        };

        var r1 = Assert.IsType<OkObjectResult>(await controller.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 1,
            MedicoId = medicoPjd.Id,
            VentaDetalleIds = new List<int> { detPjd.IdDetalle },
            ConceptoIslrId = honPjd.Id,
            FechaLiquidacion = new DateTime(2026, 12, 12),
            TasaDeCambio = 10m
        }));
        var liqPjd = Assert.IsType<LiquidacionMedico>(r1.Value);
        Assert.Equal(5m, liqPjd.PorcentajeIslr);
        Assert.Equal(0m, liqPjd.MontoSustraendoBs);
        Assert.Equal(100m, liqPjd.MontoIslrRetenidoBs); // 2,000 * 5% sin sustraendo

        var r2 = Assert.IsType<OkObjectResult>(await controller.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 1,
            MedicoId = medicoExento.Id,
            VentaDetalleIds = new List<int> { detExento.IdDetalle },
            ConceptoIslrId = honPjd.Id,
            FechaLiquidacion = new DateTime(2026, 12, 12),
            TasaDeCambio = 10m
        }));
        var liqExento = Assert.IsType<LiquidacionMedico>(r2.Value);
        Assert.Equal(0m, liqExento.PorcentajeIslr);
        Assert.Equal(0m, liqExento.MontoIslrRetenidoBs);
        Assert.Equal(0, await ctx.RetencionesIslrEmitidas.CountAsync(r => r.LiquidacionMedicoId == liqExento.Id));
    }

    [Fact]
    public async Task LiquidacionMedico_Anular_AnulaRetencionEmitida_Y_BloqueaSiDeclarada()
    {
        var (ctx, _, honPjd, _, _, motorIslr, retIslrSvc) = await CrearEscenarioAsync();
        var medico = new Medico
        {
            Id = 30,
            EmpresaId = 1,
            NombreCompleto = "SERVICIOS MEDICOS DEL SUR C.A.",
            Rif = "J309998881",
            Especialidad = "CIRUGIA",
            TipoPersonaISLR = "PJD",
            ConceptoIslrSugeridoId = honPjd.Id,
            PorcentajeComisionClinica = 0m,
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        };
        ctx.Medicos.Add(medico);
        await ctx.SaveChangesAsync();

        var det1 = await CrearVentaDetalleHonorarioAsync(ctx, medico.Id, 200m, 10m);
        var det2 = await CrearVentaDetalleHonorarioAsync(ctx, medico.Id, 300m, 10m);

        var controller = new LiquidacionesMedicosController(
            ctx, new EmpresaAccessService(ctx), CrearMotor(ctx), new BancosService(ctx),
            motorIslr, retIslrSvc, new ConfigService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearAdminClaims() } }
        };

        var liq1 = Assert.IsType<LiquidacionMedico>(Assert.IsType<OkObjectResult>(await controller.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 1,
            MedicoId = medico.Id,
            VentaDetalleIds = new List<int> { det1.IdDetalle },
            FechaLiquidacion = new DateTime(2026, 12, 12),
            TasaDeCambio = 10m
        })).Value);

        var liq2 = Assert.IsType<LiquidacionMedico>(Assert.IsType<OkObjectResult>(await controller.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 1,
            MedicoId = medico.Id,
            VentaDetalleIds = new List<int> { det2.IdDetalle },
            FechaLiquidacion = new DateTime(2026, 12, 13),
            TasaDeCambio = 10m
        })).Value);

        // Caso A: PENDIENTE -> anula liquidación y retención ISLR vinculada
        var resAnular1 = await controller.AnularLiquidacion(liq1.Id);
        Assert.IsType<OkObjectResult>(resAnular1);
        var ret1 = await ctx.RetencionesIslrEmitidas.SingleAsync(r => r.LiquidacionMedicoId == liq1.Id);
        Assert.Equal("Anulada", ret1.Estado);

        // Caso B: DECLARADA -> bloquea anulación con 400 BadRequest
        var ret2 = await ctx.RetencionesIslrEmitidas.SingleAsync(r => r.LiquidacionMedicoId == liq2.Id);
        ret2.EstadoDeclaracion = "DECLARADA";
        await ctx.SaveChangesAsync();

        var resAnular2 = await controller.AnularLiquidacion(liq2.Id);
        Assert.IsType<BadRequestObjectResult>(resAnular2);
        var liq2Db = await ctx.LiquidacionesMedicos.SingleAsync(l => l.Id == liq2.Id);
        Assert.NotEqual("Anulada", liq2Db.Estado);
    }

    [Fact]
    public async Task CompraMixta_BienesYServicios_AbonoEnCuenta_RetieneSoloServicios_Y_SoloBienesRetieneCero()
    {
        var (ctx, _, _, servPjd, _, _, retIslrSvc) = await CrearEscenarioAsync("ABONO_EN_CUENTA");
        var prov = new Proveedor
        {
            CodigoProv = 10,
            EmpresaId = 1,
            Razonsocial = "TECNOLOGIA Y SUMINISTROS C.A.",
            RIF = "J311112223",
            PersonaISLR = "PJD",
            ConceptoIslrSugeridoId = servPjd.Id
        };
        ctx.Proveedores.AddRange(prov);
        ctx.Productos.AddRange(
            new Producto { CodigoProd = "BIEN-01", EmpresaId = 1, Descripcion = "INSUMO QUIRURGICO", ControlaInventario = true, EsServicio = false, SujetoRetencionIslr = false },
            new Producto { CodigoProd = "SERV-01", EmpresaId = 1, Descripcion = "MANTENIMIENTO EQUIPO", ControlaInventario = false, EsServicio = true, SujetoRetencionIslr = true }
        );
        ctx.ProductosUnidad.AddRange(
            new ProductosUnidad { IdProductoUnidad = 101, CodigoProd = "BIEN-01", NombreUnidad = "UNIDAD", CantidadEquivalente = 1m },
            new ProductosUnidad { IdProductoUnidad = 102, CodigoProd = "SERV-01", NombreUnidad = "SERVICIO", CantidadEquivalente = 1m }
        );
        await ctx.SaveChangesAsync();

        var motor = CrearMotor(ctx);
        var compraSvc = new CompraService(ctx, motor, new BancosService(ctx), null, new RetencionIvaService(ctx, motor), retIslrSvc);

        // Compra mixta: 100 USD bienes (1,000 Bs) + 200 USD servicios (2,000 Bs) @ tasa 10, exento IVA para aislar cálculo
        var compraMixta = new Compra
        {
            EmpresaId = 1,
            CodigoProv = 10,
            FechaCompra = new DateTime(2026, 12, 12),
            NumeroFactura = "MIX-001",
            NumeroControl = "00-001001",
            TipoTransaccion = "01",
            TipoMoneda = "VES",
            TasaDeCambio = 10m,
            SubtotalMonedaBase = 300m,
            IvaMonedaBase = 0m,
            TotalMonedaBase = 300m,
            SubtotalMonedaExt = 3000m,
            IvaMonedaExt = 0m,
            TotalMonedaExt = 3000m,
            EsCredito = true,
            ConceptoIslrId = servPjd.Id,
            BaseIslrBs = 2000m, // Solo línea de servicio (el backend también filtra líneas mixtas)
            Detalles = new List<CompraDetalle>
            {
                new() { IdProductoUnidad = 101, CodigoProd = "BIEN-01", UnidadCompra = "UNIDAD", Cantidad = 1m, CostoUnitarioMonedaBase = 100m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 100m, CostoUnitarioMonedaExt = 1000m, SubtotalLineaMonedaExt = 1000m, TotalLineaMonedaExt = 1000m },
                new() { IdProductoUnidad = 102, CodigoProd = "SERV-01", UnidadCompra = "SERVICIO", Cantidad = 1m, CostoUnitarioMonedaBase = 200m, SubtotalLineaMonedaBase = 200m, TotalLineaMonedaBase = 200m, CostoUnitarioMonedaExt = 2000m, SubtotalLineaMonedaExt = 2000m, TotalLineaMonedaExt = 2000m }
            }
        };

        var regMixta = await compraSvc.RegistrarCompraAsync(compraMixta);
        Assert.NotNull(regMixta.RetencionIslrId);
        var ret = await ctx.RetencionesIslrEmitidas.SingleAsync(r => r.Id == regMixta.RetencionIslrId);
        Assert.Equal(2000m, ret.BaseImponibleBs); // Excluye los 1,000 Bs de bienes
        Assert.Equal(40m, ret.MontoRetenidoBs);    // 2,000 * 2% = 40 Bs (= 4.00 USD)

        var cxp = await ctx.CuentasPorPagar.SingleAsync(c => c.CompraId == regMixta.Id);
        Assert.Equal(4m, cxp.MontoRetencionIslrUSD);
        Assert.Equal(296m, cxp.SaldoPendienteUSD);

        var asiento = await ctx.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == regMixta.AsientoContableId);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
        Assert.Equal(40m, Assert.Single(asiento.Detalles, d => d.CuentaContableId == 6).Haber);

        // Compra 100% bienes muebles -> 0 ISLR
        var compraSoloBienes = new Compra
        {
            EmpresaId = 1,
            CodigoProv = 10,
            FechaCompra = new DateTime(2026, 12, 13),
            NumeroFactura = "BIEN-002",
            NumeroControl = "00-001002",
            TipoTransaccion = "01",
            TipoMoneda = "VES",
            TasaDeCambio = 10m,
            SubtotalMonedaBase = 100m,
            TotalMonedaBase = 100m,
            SubtotalMonedaExt = 1000m,
            TotalMonedaExt = 1000m,
            EsCredito = true,
            ConceptoIslrId = servPjd.Id,
            Detalles = new List<CompraDetalle>
            {
                new() { IdProductoUnidad = 101, CodigoProd = "BIEN-01", UnidadCompra = "UNIDAD", Cantidad = 1m, CostoUnitarioMonedaBase = 100m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 100m, CostoUnitarioMonedaExt = 1000m, SubtotalLineaMonedaExt = 1000m, TotalLineaMonedaExt = 1000m }
            }
        };

        var regBienes = await compraSvc.RegistrarCompraAsync(compraSoloBienes);
        Assert.Null(regBienes.RetencionIslrId);
    }

    [Fact]
    public async Task PagoProveedor_AlPagar_EmiteConFechaYTasaPago_Y_RechazaDuplicado()
    {
        var (ctx, _, _, servPjd, banco, _, retIslrSvc) = await CrearEscenarioAsync("AL_PAGAR");
        ctx.Proveedores.Add(new Proveedor
        {
            CodigoProv = 11,
            EmpresaId = 1,
            Razonsocial = "SERVICIOS DIGITALES C.A.",
            RIF = "J315556664",
            PersonaISLR = "PJD",
            ConceptoIslrSugeridoId = servPjd.Id
        });
        ctx.Productos.Add(new Producto
        {
            CodigoProd = "SRV-02",
            EmpresaId = 1,
            Descripcion = "SOPORTE TECNICO",
            ControlaInventario = false,
            EsServicio = true,
            SujetoRetencionIslr = true
        });
        ctx.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 201,
            CodigoProd = "SRV-02",
            NombreUnidad = "SERVICIO",
            CantidadEquivalente = 1m
        });
        await ctx.SaveChangesAsync();

        var motor = CrearMotor(ctx);
        var bancosSvc = new BancosService(ctx);
        var retIvaSvc = new RetencionIvaService(ctx, motor);
        var compraSvc = new CompraService(ctx, motor, bancosSvc, null, retIvaSvc, retIslrSvc);
        var pagosSvc = new PagosProveedorService(ctx, motor, retIvaSvc, retIslrSvc, bancosSvc);

        // Compra registrada a tasa 50 Bs/$ con AL_PAGAR -> NO emite ISLR al causar
        var reg = await compraSvc.RegistrarCompraAsync(new Compra
        {
            EmpresaId = 1,
            CodigoProv = 11,
            FechaCompra = new DateTime(2026, 12, 10),
            NumeroFactura = "SRV-100",
            NumeroControl = "00-002100",
            TipoTransaccion = "01",
            TipoMoneda = "USD",
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 100m,
            TotalMonedaBase = 100m,
            SubtotalMonedaExt = 5000m,
            TotalMonedaExt = 5000m,
            EsCredito = true,
            ConceptoIslrId = servPjd.Id,
            Detalles = new List<CompraDetalle>
            {
                new() { IdProductoUnidad = 201, CodigoProd = "SRV-02", UnidadCompra = "SERVICIO", Cantidad = 1m, CostoUnitarioMonedaBase = 100m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 100m, CostoUnitarioMonedaExt = 5000m, SubtotalLineaMonedaExt = 5000m, TotalLineaMonedaExt = 5000m }
            }
        });
        Assert.Null(reg.RetencionIslrId);

        var cxp = await ctx.CuentasPorPagar.SingleAsync(c => c.CompraId == reg.Id);
        var fechaPago = new DateTime(2026, 12, 20);

        // Abono parcial (50 USD) emitiendo ISLR sobre base de la fecha/tasa de pago (55 Bs/$ -> 100 USD * 55 = 5,500 Bs * 2% = 110 Bs)
        var resPago = await pagosSvc.AbonarCxpAsync(new RegistrarAbonoDto
        {
            IdCuenta = cxp.Id,
            MontoAbonadoMonedaBase = 50m,
            MonedaPago = "BS",
            MetodoPago = "Transferencia",
            Referencia = "TRF-2026",
            CuentaBancariaId = banco.Id,
            FechaPago = fechaPago,
            TasaDeCambio = 55m,
            EmitirRetencionIslrConceptoId = servPjd.Id,
            EmitirRetencionIslrBaseBs = 5500m,
            Notas = "Abono con retención ISLR al pagar"
        }, empresaId: 1, usuarioId: 1, usuarioNombre: "admin");

        Assert.NotNull(resPago.RetencionIslrEmitidaId);
        var ret = await ctx.RetencionesIslrEmitidas.SingleAsync(r => r.Id == resPago.RetencionIslrEmitidaId);
        Assert.Equal(fechaPago.Date, ret.FechaRetencion.Date);
        Assert.Equal(110m, ret.MontoRetenidoBs); // 5,500 * 2% = 110 Bs con tasa 55

        // Intento duplicado en segundo abono debe ser rechazado
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await pagosSvc.AbonarCxpAsync(new RegistrarAbonoDto
            {
                IdCuenta = cxp.Id,
                MontoAbonadoMonedaBase = 10m,
                MonedaPago = "BS",
                MetodoPago = "Transferencia",
                Referencia = "TRF-2027",
                CuentaBancariaId = banco.Id,
                FechaPago = fechaPago,
                TasaDeCambio = 55m,
                EmitirRetencionIslrConceptoId = servPjd.Id,
                EmitirRetencionIslrBaseBs = 550m,
                Notas = "Intento duplicado"
            }, empresaId: 1, usuarioId: 1, usuarioNombre: "admin");
        });
    }
}
