using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class CasheaExcedenteClienteTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int id, string username, string rol)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<(
        int BancoId,
        int CtaAnticipoId,
        int CtaReembolsoId,
        int VentaId,
        int OrdenId,
        int ClienteId)> SembrarEscenarioFactura22Async(TytedContext context)
    {
        const decimal t0 = 939.7554m;

        context.Empresa.Add(new Empresa
        {
            Id = 6,
            RazonSocial = "Clínica Cácer C.A.",
            RIF = "J-40000006-1",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = "Especial",
            TasaRetencionIvaDefecto = 75m
        });

        context.Usuarios.AddRange(
            new Usuario
            {
                Id = 1,
                Username = "admin",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("SupClave123!"),
                Rol = "AdministradorSistema",
                Activo = true
            },
            new Usuario
            {
                Id = 2,
                Username = "contador1",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("ContClave123!"),
                Rol = "Contador",
                Activo = true
            });
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 6, RolEnEmpresa = "AdministradorSistema", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 6, RolEnEmpresa = "Contador", Activo = true });

        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 6,
            Anio = 2026,
            Mes = 12,
            TipoPeriodo = "Mensual",
            Nombre = "Diciembre 2026",
            FechaInicio = new DateTime(2026, 12, 1),
            FechaFin = new DateTime(2026, 12, 31, 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
        });

        var defs = new[]
        {
            ("1.1.1.1.01", "Caja Principal", "Activo", "D"),
            ("1.1.1.2.01", "Banesco Clínica", "Activo", "D"),
            ("1.1.3.01", "Cuentas por Cobrar", "Activo", "D"),
            ("1.1.3.02", "CxC Cashea por Liquidar", "Activo", "D"),
            ("1.1.3.03", "CxC Reintegro Cashea", "Activo", "D"),
            ("1.1.4.03", "Gasto Anticipado Comisiones Cashea", "Activo", "D"),
            ("1.1.4.04", "Gasto Anticipado Factoring Cashea", "Activo", "D"),
            ("1.1.5.02", "IVA Crédito Fiscal", "Activo", "D"),
            ("2.1.1.01", "Proveedores", "Pasivo", "C"),
            ("2.1.1.02", "ISLR Retenido por Pagar", "Pasivo", "C"),
            ("2.1.4.91", "Anticipos Pacientes Dinámica", "Pasivo", "C"),
            ("2.1.4.92", "Reembolsos por Pagar Dinámica", "Pasivo", "C"),
            ("2.1.5.01", "IVA Retenido por Entregar", "Pasivo", "C"),
            ("2.1.5.02", "Provisión Retenciones Cashea por Emitir", "Pasivo", "C"),
            ("4.1.1", "Ingresos Servicios Clínicos", "Ingreso", "C"),
            ("4.2.1.01", "Diferencial Cambiario Ganancia", "Ingreso", "C"),
            ("5.1.2", "Gastos Operativos", "Gasto", "D"),
            ("5.2.1.01", "Diferencial Cambiario Pérdida", "Gasto", "D"),
            ("5.2.1.02", "Ajuste por Redondeo", "Gasto", "D")
        };

        var ctas = new Dictionary<string, int>();
        foreach (var (cod, nom, tipo, nat) in defs)
        {
            var c = new CuentaContable
            {
                EmpresaId = 6,
                CodigoCuenta = cod,
                NombreCuenta = nom,
                TipoCuenta = tipo,
                Naturaleza = nat,
                EsMovimiento = true,
                Nivel = 5,
                Activa = true
            };
            context.CuentasContables.Add(c);
            await context.SaveChangesAsync();
            ctas[cod] = c.Id;
        }

        // Claves SISTEMA dinámicas (distintas a códigos quemados 2.1.4.01 / 2.1.4.02)
        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional
            {
                EmpresaId = 6,
                TipoOperacion = "SISTEMA",
                NombreConcepto = "ANTICIPOS_PACIENTES",
                CuentaContable = "2.1.4.91",
                CuentaContableId = ctas["2.1.4.91"],
                UsarNombreCuentaContable = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 6,
                TipoOperacion = "SISTEMA",
                NombreConcepto = "REEMBOLSOS_POR_PAGAR",
                CuentaContable = "2.1.4.92",
                CuentaContableId = ctas["2.1.4.92"],
                UsarNombreCuentaContable = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 6,
                TipoOperacion = "SISTEMA",
                NombreConcepto = "DIFERENCIAL_CAMBIARIO_GANANCIA",
                CuentaContable = "4.2.1.01",
                CuentaContableId = ctas["4.2.1.01"],
                UsarNombreCuentaContable = true
            },
            new ConceptoOperacional
            {
                EmpresaId = 6,
                TipoOperacion = "SISTEMA",
                NombreConcepto = "DIFERENCIAL_CAMBIARIO_PERDIDA",
                CuentaContable = "5.2.1.01",
                CuentaContableId = ctas["5.2.1.01"],
                UsarNombreCuentaContable = true
            });

        var banco = new CuentaBancaria
        {
            EmpresaId = 6,
            Banco = "Banesco",
            NumeroCuenta = "0134-0001-06",
            TipoCuenta = "CORRIENTE",
            Moneda = "VES",
            CuentaContableId = ctas["1.1.1.2.01"],
            Activa = true
        };
        context.CuentasBancarias.Add(banco);

        var cliente = new Cliente
        {
            Id = 14,
            EmpresaId = 6,
            Nombre = "NANCY JOSEFINA MOSQUEDA ASCANIO",
            Rif = "V-12345678-9",
            EsPaciente = true
        };
        context.Clientes.Add(cliente);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var access = new EmpresaAccessService(context);
        var cashea = new CasheaService(context, motor, new BancosService(context), access);
        await cashea.EnsureConfigAsync(6);
        var plan = await context.PlanesCashea.FirstAsync(p => p.EmpresaId == 6);

        var venta = new Venta
        {
            EmpresaId = 6,
            ClienteId = cliente.Id,
            PacienteId = cliente.Id,
            Paciente = cliente.Nombre,
            NumeroFactura = "000022",
            FechaVenta = new DateTime(2026, 12, 10),
            TasaDeCambio = t0,
            EsVentaCashea = true,
            NumeroOrdenCashea = "00005",
            MontoInicialPagadoUSD = 40.00m,
            MontoInicialCasheaUSD = 40.00m,
            MontoFinanciadoCasheaUSD = 20.00m,
            SubtotalMonedaBase = 60.00m,
            TotalMonedaBase = 60.00m,
            SubtotalMonedaExt = Math.Round(60.00m * t0, 2),
            TotalMonedaExt = Math.Round(60.00m * t0, 2)
        };
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();

        var cxc = new CuentaPorCobrar
        {
            EmpresaId = 6,
            VentaId = venta.VentaId,
            ClienteDeudorId = cliente.Id,
            TipoCartera = "CASHEA",
            MontoTotalUSD = 20.00m,
            SaldoPendienteUSD = 20.00m,
            TasaOrigenBCV = t0,
            FechaEmision = venta.FechaVenta,
            FechaVencimiento = venta.FechaVenta.AddDays(15),
            Estado = "Pendiente"
        };
        context.CuentasPorCobrar.Add(cxc);
        await context.SaveChangesAsync();

        var orden = new OrdenCashea
        {
            EmpresaId = 6,
            VentaId = venta.VentaId,
            CuentaPorCobrarId = cxc.Id,
            PlanCasheaId = plan.Id,
            NumeroOrdenCashea = "00005",
            NumeroFactura = "000022",
            FechaEmision = venta.FechaVenta,
            TasaEmisionBCV = t0,
            MontoFacturaUSD = 60.00m,
            MontoInicialUSD = 40.00m,
            MontoFinanciadoUSD = 20.00m,
            MontoPendienteUSD = 20.00m,
            Estado = "PENDIENTE_LIQUIDAR"
        };
        context.OrdenesCashea.Add(orden);
        await context.SaveChangesAsync();

        return (banco.Id, ctas["2.1.4.91"], ctas["2.1.4.92"], venta.VentaId, orden.Id, cliente.Id);
    }

    private static LiquidarLoteCasheaDto ConstruirDtoFactura22(
        int bancoId,
        int ordenId,
        ExcedenteClienteCasheaDto? excedente = null) => new()
    {
        EmpresaId = 6,
        NumeroLote = "LOTE-EXC-000022",
        FechaLiquidacion = new DateTime(2026, 12, 15, 14, 0, 0),
        TasaLiquidacionBCV = 939.9151m,
        CuentaBancariaId = bancoId,
        ReferenciaBancaria = "TRF-EXC-22",
        TieneFacturaFiscal = false,
        TieneCertificadoBursatil = false,
        MontoBrutoFinanciadoExcelUSD = 36.00m,
        MontoFinanciadoADesembolsarExcelUSD = 36.00m,
        MontoComisionTecExcelUSD = 2.40m,
        MontoIvaExcelUSD = 0.38m,
        MontoRetIvaExcelUSD = 0.29m,
        MontoRetIslrExcelUSD = 0.05m,
        MontoFactoringExcelUSD = 1.44m,
        MontoNetoBancarioExcelUSD = 32.12m,
        CompensacionDescontoRetenciones = true,
        OrdenIds = new List<int> { ordenId },
        ExcedenteCliente = excedente
    };

    private static CasheaController CrearCasheaController(TytedContext context, ClaimsPrincipal user)
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var access = new EmpresaAccessService(context);
        var bancos = new BancosService(context);
        var cashea = new CasheaService(context, motor, bancos, access);
        return new CasheaController(context, access, cashea)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
    }

    [Fact]
    public async Task Factura22_SinExcedenteCliente_RechazaCon400IndicandoExcedente16USD()
    {
        await using var context = CrearContexto();
        var (bancoId, _, _, _, ordenId, _) = await SembrarEscenarioFactura22Async(context);
        var ctrl = CrearCasheaController(context, CrearUsuario(1, "admin", "AdministradorSistema"));

        var res = await ctrl.LiquidarLote(ConstruirDtoFactura22(bancoId, ordenId, excedente: null));
        var bad = Assert.IsType<BadRequestObjectResult>(res);
        var json = JsonSerializer.Serialize(bad.Value);
        Assert.Contains("16.00", json);
        Assert.Contains("Cobro en exceso", json);
    }

    [Fact]
    public async Task Factura22_ExcedenteAnticipoPaciente_CuadraPartidaDobleCierraCxcYCreaAnticipoDisponible()
    {
        await using var context = CrearContexto();
        var (bancoId, ctaAnticipoId, _, ventaId, ordenId, clienteId) = await SembrarEscenarioFactura22Async(context);
        var ctrl = CrearCasheaController(context, CrearUsuario(1, "admin", "AdministradorSistema"));

        var res = await ctrl.LiquidarLote(ConstruirDtoFactura22(bancoId, ordenId, new ExcedenteClienteCasheaDto
        {
            DestinoExcedente = "ANTICIPO_PACIENTE",
            Motivo = "Inicial cobrada en exceso en caja sobre Fact. 000022",
            Distribucion = new List<DistribucionExcedenteCasheaDto>
            {
                new() { VentaId = ventaId, OrdenCasheaId = ordenId, ClienteId = clienteId, PacienteId = clienteId, MontoUSD = 16.00m }
            }
        }));

        var ok = Assert.IsType<OkObjectResult>(res);
        var lote = Assert.IsType<LoteLiquidacionCashea>(ok.Value);

        Assert.True(lote.TieneIncidenciaExcedente);
        Assert.Equal(16.00m, lote.MontoExcedenteClienteUSD);
        Assert.Equal(15038.64m, lote.MontoExcedenteClienteBs);
        Assert.Equal("ANTICIPO_PACIENTE", lote.DestinoExcedenteCliente);
        Assert.Equal(3.19m, lote.DiferencialCxcBs);
        Assert.NotNull(lote.AnticipoPacienteGeneradoId);

        // CxC y Orden quedan liquidadas en 0.00
        var ordenDb = await context.OrdenesCashea.SingleAsync(o => o.Id == ordenId);
        var cxcDb = await context.CuentasPorCobrar.SingleAsync(c => c.Id == ordenDb.CuentaPorCobrarId);
        Assert.Equal(0m, ordenDb.MontoPendienteUSD);
        Assert.Equal("LIQUIDADA", ordenDb.Estado);
        Assert.Equal(0m, cxcDb.SaldoPendienteUSD);
        Assert.Equal("Pagada", cxcDb.Estado);

        // Asiento compuesto Momento 1 cuadra y acredita 15.038,64 Bs. en ANTICIPOS_PACIENTES dinámica
        var asiento = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == lote.AsientoCompuestoId);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
        Assert.Equal(34156.52m, asiento.Detalles.Sum(d => d.Debe));
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == ctaAnticipoId && d.Haber == 15038.64m);

        // AnticipoPaciente creado y consultable por pacienteId / clienteId
        var anticipo = await context.AnticiposPacientes.SingleAsync(a => a.Id == lote.AnticipoPacienteGeneradoId);
        Assert.Equal("DISPONIBLE", anticipo.Estado);
        Assert.Equal(16.00m, anticipo.SaldoDisponibleUSD);
        Assert.Equal(15038.64m, anticipo.SaldoDisponibleVES);
        Assert.Equal(clienteId, anticipo.PacienteId);
        Assert.Equal(lote.Id, anticipo.LoteCasheaOrigenId);

        var antCtrl = new AnticiposController(
            context,
            new EmpresaAccessService(context),
            new BancosService(context),
            new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "admin", "AdministradorSistema") } }
        };
        var dispRes = Assert.IsType<OkObjectResult>(await antCtrl.ObtenerDisponibles(6, clienteId: clienteId));
        var dispJson = JsonSerializer.SerializeToElement(dispRes.Value);
        Assert.Equal(1, dispJson.GetArrayLength());
        Assert.Equal(anticipo.Id, dispJson[0].GetProperty("Id").GetInt32());
    }

    [Fact]
    public async Task Factura22_ExcedenteReembolsoPorPagar_AcreditaReembolsoYNoCreaAnticipo()
    {
        await using var context = CrearContexto();
        var (bancoId, _, ctaReembolsoId, ventaId, ordenId, clienteId) = await SembrarEscenarioFactura22Async(context);
        var ctrl = CrearCasheaController(context, CrearUsuario(1, "admin", "AdministradorSistema"));

        var res = await ctrl.LiquidarLote(ConstruirDtoFactura22(bancoId, ordenId, new ExcedenteClienteCasheaDto
        {
            DestinoExcedente = "REEMBOLSO_POR_PAGAR",
            Motivo = "Devolución directa al paciente Fact. 000022",
            Distribucion = new List<DistribucionExcedenteCasheaDto>
            {
                new() { VentaId = ventaId, OrdenCasheaId = ordenId, ClienteId = clienteId, PacienteId = clienteId, MontoUSD = 16.00m }
            }
        }));

        var ok = Assert.IsType<OkObjectResult>(res);
        var lote = Assert.IsType<LoteLiquidacionCashea>(ok.Value);
        Assert.Equal("REEMBOLSO_POR_PAGAR", lote.DestinoExcedenteCliente);
        Assert.Null(lote.AnticipoPacienteGeneradoId);
        Assert.Empty(await context.AnticiposPacientes.ToListAsync());

        var asiento = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == lote.AsientoCompuestoId);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == ctaReembolsoId && d.Haber == 15038.64m);
    }

    [Fact]
    public async Task Seguridad_OperadorNoSupervisorSinClaveValida_Rechazado()
    {
        await using var context = CrearContexto();
        var (bancoId, _, _, ventaId, ordenId, clienteId) = await SembrarEscenarioFactura22Async(context);
        var ctrlContador = CrearCasheaController(context, CrearUsuario(2, "contador1", "Contador"));

        var dtoSinClave = ConstruirDtoFactura22(bancoId, ordenId, new ExcedenteClienteCasheaDto
        {
            DestinoExcedente = "ANTICIPO_PACIENTE",
            Motivo = "Intento sin supervisor",
            Distribucion = new List<DistribucionExcedenteCasheaDto>
            {
                new() { VentaId = ventaId, OrdenCasheaId = ordenId, ClienteId = clienteId, PacienteId = clienteId, MontoUSD = 16.00m }
            }
        });

        var resSinClave = await ctrlContador.LiquidarLote(dtoSinClave);
        var obj = Assert.IsType<ObjectResult>(resSinClave);
        Assert.True(obj.StatusCode == 403 || obj.StatusCode == 400);

        // Con clave válida de supervisor sí procede y registra al supervisor autorizador
        dtoSinClave.ExcedenteCliente!.UsernameSupervisor = "admin";
        dtoSinClave.ExcedenteCliente!.ClaveSupervisor = "SupClave123!";
        var resOk = await ctrlContador.LiquidarLote(dtoSinClave);
        var ok = Assert.IsType<OkObjectResult>(resOk);
        var lote = Assert.IsType<LoteLiquidacionCashea>(ok.Value);
        Assert.Equal("admin", lote.SupervisorAutorizadorExcedente);
    }

    [Fact]
    public async Task DevolverAnticipo_RebajaSaldoACeroYGeneraAsientoBalanceado()
    {
        await using var context = CrearContexto();
        var (bancoId, ctaAnticipoId, _, ventaId, ordenId, clienteId) = await SembrarEscenarioFactura22Async(context);
        var adminUser = CrearUsuario(1, "admin", "AdministradorSistema");
        var casheaCtrl = CrearCasheaController(context, adminUser);

        var liqOk = Assert.IsType<OkObjectResult>(await casheaCtrl.LiquidarLote(
            ConstruirDtoFactura22(bancoId, ordenId, new ExcedenteClienteCasheaDto
            {
                DestinoExcedente = "ANTICIPO_PACIENTE",
                Motivo = "Cobro en exceso Fact. 000022",
                Distribucion = new List<DistribucionExcedenteCasheaDto>
                {
                    new() { VentaId = ventaId, OrdenCasheaId = ordenId, ClienteId = clienteId, PacienteId = clienteId, MontoUSD = 16.00m }
                }
            })));
        var lote = Assert.IsType<LoteLiquidacionCashea>(liqOk.Value);
        var anticipoId = lote.AnticipoPacienteGeneradoId!.Value;

        var bancosSvc = new BancosService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var antCtrl = new AnticiposController(context, new EmpresaAccessService(context), bancosSvc, motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = adminUser } }
        };

        var devRes = Assert.IsType<OkObjectResult>(await antCtrl.Devolver(anticipoId, new DevolverAnticipoDto
        {
            EmpresaId = 6,
            MontoUSD = 16.00m,
            TasaDeCambio = 939.9151m,
            CuentaBancariaId = bancoId,
            Referencia = "TRF-DEV-22",
            Motivo = "Devolución a paciente por cobro en exceso"
        }));
        var devJson = JsonSerializer.SerializeToElement(devRes.Value);
        Assert.Equal("DEVUELTO", devJson.GetProperty("Estado").GetString());
        Assert.Equal(0m, devJson.GetProperty("SaldoDisponibleUSD").GetDecimal());
        Assert.Equal(0m, devJson.GetProperty("SaldoDisponibleVES").GetDecimal());

        var asientoId = devJson.GetProperty("asientoId").GetInt32();
        var asientoDev = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == asientoId);
        Assert.Equal(asientoDev.Detalles.Sum(d => d.Debe), asientoDev.Detalles.Sum(d => d.Haber));
        Assert.Contains(asientoDev.Detalles, d => d.CuentaContableId == ctaAnticipoId && d.Debe == 15038.64m);
        var bancoCtaId = (await context.CuentasBancarias.FindAsync(bancoId))!.CuentaContableId;
        Assert.Contains(asientoDev.Detalles, d => d.CuentaContableId == bancoCtaId && d.Haber == 15038.64m);

        var movBancoDev = await context.MovimientosBancarios
            .SingleAsync(m => m.EmpresaId == 6 && m.TipoMovimiento == "DEVOLUCION_ANTICIPO" && m.OrigenId == anticipoId);
        Assert.Equal("EGRESO", movBancoDev.Tipo);
        Assert.Equal(15038.64m, movBancoDev.MontoBs);
    }
}
