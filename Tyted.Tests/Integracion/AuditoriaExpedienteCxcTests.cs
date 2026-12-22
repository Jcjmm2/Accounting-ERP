using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.DTOs;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class AuditoriaExpedienteCxcTests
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

    [Fact]
    public async Task Clinica_AuditoriaDesdeNacimientoHistoria_MuestraPacientePagadorAnticiposYAbonos()
    {
        await using var context = CrearContexto();
        context.Empresa.AddRange(
            new Empresa { Id = 1, RazonSocial = "Clínica Salud C.A.", RIF = "J-11111111-1", TipoPerfil = "ERP_CLINICA" },
            new Empresa { Id = 2, RazonSocial = "Comercial Norte C.A.", RIF = "J-22222222-2", TipoPerfil = "ERP_COMERCIAL" },
            new Empresa { Id = 3, RazonSocial = "Despacho Contable", RIF = "J-33333333-3", TipoPerfil = "CONTABLE" }
        );
        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Username = "cajero_audit",
            NombreCompleto = "Cajero Auditor",
            Rol = "AdminEmpresa",
            PasswordHash = "hash",
            Activo = true
        });
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 2, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 3, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );

        // Plan de cuentas y periodo para AbonarCXC
        var hoy = DateTime.Now;
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 1,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = "Mes Actual",
            FechaInicio = new DateTime(hoy.Year, hoy.Month, 1),
            FechaFin = new DateTime(hoy.Year, hoy.Month, DateTime.DaysInMonth(hoy.Year, hoy.Month), 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
        });
        var ctaBanco = new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "Banco Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true };
        var ctaCxc = new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true };
        context.CuentasContables.AddRange(ctaBanco, ctaCxc);
        await context.SaveChangesAsync();

        var banco = new CuentaBancaria
        {
            EmpresaId = 1,
            Banco = "BANESCO",
            NumeroCuenta = "01340000111122223333",
            Moneda = "VES",
            TipoCuenta = "Corriente",
            Titular = "Clínica Salud C.A.",
            CuentaContableId = ctaBanco.Id,
            Activa = true
        };
        context.CuentasBancarias.Add(banco);
        context.TasaDeCambio.Add(new TasaDeCambio { EmpresaId = 1, MonedaOrigen = "USD", MonedaDestino = "VES", Tasa = 500m, FechaVigencia = hoy });
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var hcService = new HistoriaClinicaService(context, access);
        var audService = new AuditoriaExpedienteCxcService(context, access);
        var claims = CrearClaims(1, "cajero_audit", "AdminEmpresa");

        var cliCtrl = new ClientesController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = claims } }
        };

        // 1. Nacimiento de Historia Clínica (HC-000001) para Paciente y alta de Aseguradora Pagadora
        var pacRes = Assert.IsType<OkObjectResult>(await cliCtrl.Crear(new Cliente
        {
            EmpresaId = 1,
            Nombre = "MARÍA GÓMEZ",
            Rif = "V-15000111-7",
            EsPaciente = true
        }));
        var paciente = Assert.IsType<Cliente>(pacRes.Value);
        Assert.Equal("HC-000001", paciente.NumeroHistoriaClinica);

        var pagRes = Assert.IsType<OkObjectResult>(await cliCtrl.Crear(new Cliente
        {
            EmpresaId = 1,
            Nombre = "SEGUROS CARACAS C.A.",
            Rif = "J-30000001-0",
            EsPaciente = false
        }));
        var pagador = Assert.IsType<Cliente>(pagRes.Value);

        // 2. Anticipo del paciente aplicado parcialmente y factura emitida a nombre de la Aseguradora
        var anticipo = new AnticipoPaciente
        {
            EmpresaId = 1,
            Fecha = hoy.AddDays(-3),
            PacienteId = paciente.Id,
            Departamento = "ADMISION",
            MetodoPago = "EFECTIVO_USD",
            MontoUSD = 20m,
            MontoVES = 10000m,
            TasaDeCambio = 500m,
            SaldoDisponibleUSD = 0m,
            SaldoDisponibleVES = 0m,
            Estado = "APLICADO_TOTAL",
            Usuario = "cajero_audit"
        };
        context.AnticiposPacientes.Add(anticipo);

        var venta = new Venta
        {
            EmpresaId = 1,
            FechaVenta = hoy.AddDays(-2),
            NumeroFactura = "000100",
            NumeroControl = "00-000100",
            ClienteId = pagador.Id,
            PacienteId = paciente.Id,
            Paciente = paciente.Nombre,
            CedulaHistoria = paciente.NumeroHistoriaClinica,
            TipoMoneda = "USD",
            TasaDeCambio = 500m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 0m,
            TotalMonedaBase = 100m,
            TotalAPagarMonedaBase = 100m,
            SubtotalMonedaExt = 50000m,
            IvaMonedaExt = 0m,
            TotalMonedaExt = 50000m,
            TotalAPagarMonedaExt = 50000m,
            EsCredito = true,
            EsVentaMixta = true,
            TotalAplicadoAnticiposUSD = 20m,
            TotalAplicadoAnticiposVES = 10000m,
            Usuario = "cajero_audit",
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "ZELLE", MontoMonedaBase = 30m, MontoMonedaExt = 15000m, TasaDeCambio = 500m, Referencia = "ZEL-100" }
            }
        };
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();

        context.VentasAnticiposAplicados.Add(new VentaAnticipoAplicado
        {
            EmpresaId = 1,
            VentaId = venta.VentaId,
            AnticipoPacienteId = anticipo.Id,
            MontoAplicadoUSD = 20m,
            MontoAplicadoVES = 10000m,
            FechaAplicacion = hoy.AddDays(-2)
        });

        var cxc = new CuentaPorCobrar
        {
            EmpresaId = 1,
            VentaId = venta.VentaId,
            ClienteDeudorId = pagador.Id,
            TipoCartera = "PACIENTE",
            MontoTotalUSD = 50m,
            SaldoPendienteUSD = 50m,
            TasaOrigenBCV = 500m,
            FechaEmision = hoy.AddDays(-2),
            FechaVencimiento = hoy.AddDays(10),
            Estado = "Pendiente"
        };
        context.CuentasPorCobrar.Add(cxc);
        await context.SaveChangesAsync();

        // 3. Registrar abono completo de la CxC verificando campos de auditoría en AbonoCXC
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var pagosCtrl = new PagosController(context, motor, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = claims } }
        };

        var abonoRes = Assert.IsType<OkObjectResult>(await pagosCtrl.AbonarCXC(new RegistrarAbonoDto
        {
            IdCuenta = cxc.Id,
            MontoAbonadoMonedaBase = 50m,
            MetodoPago = "Transferencia",
            CuentaBancariaId = banco.Id,
            Referencia = "TRF-998877",
            TasaDeCambio = 510m,
            Notas = "Liquidación aseguradora"
        }, empresaId: 1));
        Assert.NotNull(abonoRes.Value);

        var abonoDb = await context.AbonosCXC.SingleAsync(a => a.CuentaPorCobrarId == cxc.Id);
        Assert.Equal(1, abonoDb.EmpresaId);
        Assert.Equal("cajero_audit", abonoDb.Usuario);
        Assert.Equal(510m, abonoDb.TasaDeCambio);
        Assert.Equal(25500m, abonoDb.MontoAbonadoBs);
        Assert.NotNull(abonoDb.AsientoContableId);

        // 4. Auditoría en modo HISTORIA (Paciente) y modo PAGADOR (Aseguradora)
        var hcCtrl = new HistoriasClinicasController(context, access, hcService, audService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = claims } }
        };

        var detHistRes = Assert.IsType<OkObjectResult>(await hcCtrl.GetDetalleAuditoriaFinanciera(
            empresaId: 1, modo: "HISTORIA", historiaClinicaId: paciente.HistoriaClinicaId));
        var detHist = Assert.IsType<AuditoriaExpedienteResponseDto>(detHistRes.Value);

        Assert.Equal("HC-000001", detHist.Cabecera.NumeroHistoria);
        Assert.Equal(100m, detHist.Resumen.TotalFacturadoUSD);
        Assert.Equal(20m, detHist.Resumen.TotalAnticiposRecibidosUSD);
        Assert.Equal(20m, detHist.Resumen.TotalAnticiposAplicadosUSD);
        Assert.Equal(30m, detHist.Resumen.TotalPagadoCajaAlEmitirUSD);
        Assert.Equal(50m, detHist.Resumen.TotalAbonadoCxcCashUSD);
        Assert.Equal(0m, detHist.Resumen.SaldoPendienteCxcUSD);
        Assert.Single(detHist.ResumenContrapartes);
        Assert.Equal("SEGUROS CARACAS C.A.", detHist.ResumenContrapartes[0].Nombre);
        Assert.Contains(detHist.LineaTiempo, t => t.TipoEvento == "NACIMIENTO_HC");
        Assert.Contains(detHist.LineaTiempo, t => t.TipoEvento == "ANTICIPO_RECIBIDO");
        Assert.Contains(detHist.LineaTiempo, t => t.TipoEvento == "FACTURA_EMITIDA");
        Assert.Contains(detHist.LineaTiempo, t => t.TipoEvento == "ABONO_CXC" && t.Usuario == "cajero_audit");

        var detPagRes = Assert.IsType<OkObjectResult>(await hcCtrl.GetDetalleAuditoriaFinanciera(
            empresaId: 1, modo: "PAGADOR", clienteId: pagador.Id));
        var detPag = Assert.IsType<AuditoriaExpedienteResponseDto>(detPagRes.Value);
        Assert.Single(detPag.Facturas);
        Assert.Equal("MARÍA GÓMEZ", detPag.Facturas[0].PacienteNombre);
        Assert.Equal("HC-000001", detPag.Facturas[0].NumeroHistoriaClinica);
        Assert.False(detPag.Facturas[0].EsMismoPagador);

        // 5. Verificar estado PAGADAS y GetAbonosCXC en PagosController
        var pagadasRes = Assert.IsType<OkObjectResult>(await pagosCtrl.GetCXCPendientes(
            empresaId: 1, estadoFiltro: "PAGADAS"));
        var pagadasList = Assert.IsAssignableFrom<IEnumerable<object>>(pagadasRes.Value);
        Assert.Single(pagadasList);

        var histAbonosRes = Assert.IsType<OkObjectResult>(await pagosCtrl.GetAbonosCXC(cxc.Id, empresaId: 1));
        var histAbonos = Assert.IsAssignableFrom<IEnumerable<object>>(histAbonosRes.Value);
        Assert.Single(histAbonos);

        // 6. ERP_COMERCIAL permitido en modo PAGADOR; CONTABLE bloqueado
        var cliComercial = new Cliente { EmpresaId = 2, Nombre = "DISTRIBUIDORA ALFA", Rif = "J-40000001-1" };
        context.Clientes.Add(cliComercial);
        await context.SaveChangesAsync();

        var comRes = Assert.IsType<OkObjectResult>(await hcCtrl.GetDetalleAuditoriaFinanciera(
            empresaId: 2, modo: "PAGADOR", clienteId: cliComercial.Id));
        var detCom = Assert.IsType<AuditoriaExpedienteResponseDto>(comRes.Value);
        Assert.Equal("ERP_COMERCIAL", detCom.TipoPerfilEmpresa);

        var contRes = await hcCtrl.BuscarAuditoriaFinanciera(empresaId: 3, modo: "PAGADOR", termino: "");
        Assert.IsType<BadRequestObjectResult>(contRes);
    }
}
