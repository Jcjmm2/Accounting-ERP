using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class TesoreriaClinicaTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuarioAdmin()
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "cajero1"),
            new Claim(ClaimTypes.Role, "AdminEmpresa")
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<(Dictionary<string, int> Cuentas, int BancoMercantilId, int BancoBanescoPosId, int ClienteId, int IdProdUnidad)> SembrarBaseAsync(TytedContext context)
    {
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Cacer Test", RIF = "J-55555555-5", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "cajero1", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });

        context.PeriodosContables.AddRange(
            new PeriodoContable
            {
                EmpresaId = 1, Anio = 2026, Mes = 12, TipoPeriodo = "Mensual", Nombre = "Diciembre 2026",
                FechaInicio = new DateTime(2026, 12, 1), FechaFin = new DateTime(2026, 12, 31, 23, 59, 59),
                Estado = "Abierto", Cerrado = false
            },
            new PeriodoContable
            {
                EmpresaId = 1, Anio = DateTime.Now.Year, Mes = DateTime.Now.Month, TipoPeriodo = "Mensual", Nombre = "Actual",
                FechaInicio = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1),
                FechaFin = new DateTime(DateTime.Now.Year, DateTime.Now.Month, DateTime.DaysInMonth(DateTime.Now.Year, DateTime.Now.Month), 23, 59, 59),
                Estado = "Abierto", Cerrado = false
            });

        var ctas = new[]
        {
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "Mercantil Corriente", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.02", NombreCuenta = "Banesco POS Bs", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.02", NombreCuenta = "CxC Cashea por Liquidar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.4.02", NombreCuenta = "Anticipo ISLR Retenido POS", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.4.01", NombreCuenta = "Anticipos de Pacientes", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Comisiones Bancarias", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 3, Activa = true }
        };
        context.CuentasContables.AddRange(ctas);
        await context.SaveChangesAsync();
        var map = ctas.ToDictionary(c => c.CodigoCuenta, c => c.Id);

        var bMercantil = new CuentaBancaria { EmpresaId = 1, Banco = "Mercantil", NumeroCuenta = "0105-0001", TipoCuenta = "CORRIENTE", Moneda = "VES", CuentaContableId = map["1.1.1.2.01"], Activa = true };
        var bBanescoPos = new CuentaBancaria { EmpresaId = 1, Banco = "Banesco POS", NumeroCuenta = "0134-0001", TipoCuenta = "PUNTO_VENTA", Moneda = "VES", CuentaContableId = map["1.1.1.2.02"], Activa = true };
        context.CuentasBancarias.AddRange(bMercantil, bBanescoPos);

        var cli = new Cliente { EmpresaId = 1, Nombre = "Erick Moreno / Rosa Brizuela", Rif = "V-15222333-4", EsPaciente = true };
        var cliCashea = new Cliente { EmpresaId = 1, Nombre = "Grupo Cashea VE, C.A.", Rif = "J-50193407-0" };
        context.Clientes.AddRange(cli, cliCashea);

        context.Productos.Add(new Producto
        {
            CodigoProd = "QUIR-01", EmpresaId = 1, IdCategoria = 1, IdTasaIVA = 0, CodigoProv = 1,
            Descripcion = "Servicio Quirúrgico / Consulta", TipoArt = "Servicio", ControlaInventario = false
        });
        var uni = new ProductosUnidad { CodigoProd = "QUIR-01", IdUnidad = 1, NombreUnidad = "Servicio", CantidadEquivalente = 1m };
        context.ProductosUnidad.Add(uni);
        await context.SaveChangesAsync();

        context.CasheaConfigsEmpresa.Add(new CasheaConfigEmpresa
        {
            EmpresaId = 1, ClienteCasheaId = cliCashea.Id, CuentaCxcCasheaCodigo = "1.1.3.02", Activa = true
        });
        await context.SaveChangesAsync();

        return (map, bMercantil.Id, bBanescoPos.Id, cli.Id, uni.IdProductoUnidad);
    }

    [Fact]
    public async Task CasoErickMoreno_Anticipo1140EnCashAplicadoDiaSiguiente_ConciliacionDiariaCero()
    {
        await using var context = CrearContexto();
        var (map, _, _, pacienteId, idUni) = await SembrarBaseAsync(context);

        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            FechaApertura = new DateTime(2026, 12, 1, 8, 0, 0),
            MontoAperturaUSD = 50m,
            CuentaContableId = map["1.1.1.1.01"],
            Usuario = "cajero1",
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancosService = new BancosService(context);
        var anticiposCtrl = new AnticiposController(context, access, bancosService, motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };
        var bancosCtrl = new BancosController(context, access, bancosService, motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // Día 1: Anticipo en Cash USD $1.140,00 a tasa BCV 935,48 (Bs. 1.066.447,20)
        var resAnt = await anticiposCtrl.Crear(new CrearAnticipoPacienteDto
        {
            EmpresaId = 1,
            PacienteId = pacienteId,
            Fecha = new DateTime(2026, 12, 1, 10, 0, 0),
            Departamento = "QUIROFANO",
            MetodoPago = "EFECTIVO_USD",
            MontoUSD = 1140m,
            TasaDeCambio = 935.48m,
            Observacion = "Caso Erick Moreno depósito pre-op"
        });
        Assert.IsType<OkObjectResult>(resAnt);

        var anticipo = await context.AnticiposPacientes.SingleAsync();
        Assert.Equal(1140m, anticipo.SaldoDisponibleUSD);
        Assert.Equal(1066447.20m, anticipo.SaldoDisponibleVES);
        Assert.Equal("DISPONIBLE", anticipo.Estado);

        // Reporte Día 1: Facturado = 0, Recibido = 1.066.447,20, AnticiposRecibidos = 1.066.447,20 => DifConciliacion = 0
        var repDia1Res = Assert.IsType<OkObjectResult>(await bancosCtrl.GetReporteCajaDiaria(1, new DateTime(2026, 12, 1), new DateTime(2026, 12, 1)));
        var repDia1Json = JsonDocument.Parse(JsonSerializer.Serialize(repDia1Res.Value)).RootElement;
        var res1 = repDia1Json.GetProperty("resumenEjecutivo");
        Assert.Equal(0m, res1.GetProperty("totalFacturadoBs").GetDecimal());
        Assert.Equal(1066447.20m, res1.GetProperty("totalRecibidoBs").GetDecimal());
        Assert.Equal(1066447.20m, res1.GetProperty("anticiposRecibidosHoyBs").GetDecimal());
        Assert.Equal(0m, res1.GetProperty("diferenciaConciliacionBs").GetDecimal());

        // Día 2: Factura por $1.140,00 (Bs. 1.066.447,20) liquidada íntegramente con el anticipo previo
        var movsCajaAntes = await context.MovimientosCaja.CountAsync();
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancosService);
        var venta = await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = pacienteId,
            CajaSesionId = sesion.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 12, 2, 11, 0, 0),
            TasaDeCambio = 935.48m,
            SubtotalMonedaBase = 1140m,
            TotalMonedaBase = 1140m,
            AplicacionesAnticipo = new List<AplicacionAnticipoVentaDto>
            {
                new AplicacionAnticipoVentaDto { AnticipoPacienteId = anticipo.Id, MontoUSD = 1140m }
            },
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "QUIR-01", IdProductoUnidad = idUni, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 1140m, SubtotalLineaMonedaBase = 1140m, TotalLineaMonedaBase = 1140m,
                    PrecioUnitarioMonedaExt = 1066447.20m, SubtotalLineaMonedaExt = 1066447.20m, TotalLineaMonedaExt = 1066447.20m
                }
            }
        }, 1);

        // No debe duplicar entradas en MovimientoCaja ni en MovimientoBancario
        Assert.Equal(movsCajaAntes, await context.MovimientosCaja.CountAsync());
        Assert.Empty(await context.MovimientosBancarios.ToListAsync());

        var anticipoPost = await context.AnticiposPacientes.SingleAsync();
        Assert.Equal("APLICADO_TOTAL", anticipoPost.Estado);
        Assert.Equal(0m, anticipoPost.SaldoDisponibleUSD);
        Assert.Equal(0m, anticipoPost.SaldoDisponibleVES);

        // Asiento de la factura debe debitar 2.1.4.01 Anticipos de Pacientes por Bs. 1.066.447,20
        var asientoVenta = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == venta.AsientoContableId);
        Assert.Contains(asientoVenta.Detalles, d => d.CuentaContableId == map["2.1.4.01"] && d.Debe == 1066447.20m);
        Assert.Contains(asientoVenta.Detalles, d => d.CuentaContableId == map["4.1.1"] && d.Haber == 1066447.20m);

        // Reporte Día 2: Facturado = 1.066.447,20, Recibido = 0, AnticiposAplicados = 1.066.447,20 => DifConciliacion = 0
        var repDia2Res = Assert.IsType<OkObjectResult>(await bancosCtrl.GetReporteCajaDiaria(1, new DateTime(2026, 12, 2), new DateTime(2026, 12, 2)));
        var repDia2Json = JsonDocument.Parse(JsonSerializer.Serialize(repDia2Res.Value)).RootElement;
        var res2 = repDia2Json.GetProperty("resumenEjecutivo");
        Assert.Equal(1066447.20m, res2.GetProperty("totalFacturadoBs").GetDecimal());
        Assert.Equal(0m, res2.GetProperty("totalRecibidoBs").GetDecimal());
        Assert.Equal(1066447.20m, res2.GetProperty("anticiposAplicadosHoyBs").GetDecimal());
        Assert.Equal(0m, res2.GetProperty("diferenciaConciliacionBs").GetDecimal());
    }

    [Fact]
    public async Task CasoRosaBrizuela_VentaMixtaConTransferenciaMercantil_Puente1a1YCxCExacta()
    {
        await using var context = CrearContexto();
        var (map, bMercantilId, _, clienteId, idUni) = await SembrarBaseAsync(context);

        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            FechaApertura = new DateTime(2026, 12, 5, 8, 0, 0),
            MontoAperturaUSD = 20m,
            CuentaContableId = map["1.1.1.1.01"],
            Usuario = "cajero1",
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancosService = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancosService);

        // Total Factura: 78.721,32 Bs (tasa 100 para paridad exacta USD 787,21)
        // Inicial Transferencia Mercantil Ref 063384848894: 23.620,87 Bs (236,21 USD) -> CxC = 55.100,45 Bs (551,00 USD)
        var venta = await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = clienteId,
            CajaSesionId = sesion.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 12, 5, 11, 30, 0),
            TasaDeCambio = 100m,
            EsVentaMixta = true,
            FinanciadorTipo = "PACIENTE",
            SubtotalMonedaBase = 787.2132m,
            TotalMonedaBase = 787.21m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "QUIR-01", IdProductoUnidad = idUni, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 787.2132m, SubtotalLineaMonedaBase = 787.2132m, TotalLineaMonedaBase = 787.2132m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = "TRANSFERENCIA",
                    MontoMonedaBase = 236.21m,
                    MontoMonedaExt = 23620.87m,
                    TasaDeCambio = 100m,
                    CuentaBancariaId = bMercantilId,
                    Referencia = "063384848894"
                }
            }
        }, 1);

        var cxc = await context.CuentasPorCobrar.SingleAsync(c => c.VentaId == venta.VentaId);
        Assert.Equal(551.00m, cxc.SaldoPendienteUSD);

        // La transferencia entra al puente de caja conservando banco sugerido y referencia exacta
        var mc = await context.MovimientosCaja.SingleAsync(m => m.OrigenId == venta.VentaId && m.OrigenModulo == "VENTA");
        Assert.Equal("TRANSFERENCIA", mc.MetodoPago);
        Assert.Equal("063384848894", mc.Referencia);
        Assert.Equal(bMercantilId, mc.CuentaBancariaSugeridaId);

        // El tesorero aprueba 1 a 1 al banco conservando la referencia exacta para cruce CSV
        var bancosCtrl = new BancosController(context, access, bancosService, motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };
        var resLiq = await bancosCtrl.LiquidarCajaABanco(new LiquidarCajaBancosDto
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 12, 6),
            TasaDeCambio = 100m,
            Lotes = new List<LoteLiquidacionCajaDto>
            {
                new LoteLiquidacionCajaDto
                {
                    MovimientoCajaIds = new List<int> { mc.Id },
                    CuentaBancariaDestinoId = bMercantilId,
                    LiquidarComoIndividuales = true,
                    MontoLiquidarCuenta = 23620.87m
                }
            }
        });
        Assert.IsType<OkObjectResult>(resLiq);

        var movBanco = await context.MovimientosBancarios.SingleAsync();
        Assert.Equal(bMercantilId, movBanco.CuentaBancariaId);
        Assert.Equal("063384848894", movBanco.Referencia);
        Assert.Equal(23620.87m, movBanco.MontoBs);
        Assert.Equal("PENDIENTE", movBanco.EstadoConciliacion);

        // El reporte diario del 2026-12-05 debe cuadrar matemáticamente: Facturado (78.721,32) - Recibido (23.620,87) - CxC (55.100,45) = 0,00
        var repRes = Assert.IsType<OkObjectResult>(await bancosCtrl.GetReporteCajaDiaria(1, new DateTime(2026, 12, 5), new DateTime(2026, 12, 5)));
        var repJson = JsonDocument.Parse(JsonSerializer.Serialize(repRes.Value)).RootElement;
        var res = repJson.GetProperty("resumenEjecutivo");
        Assert.Equal(78721.32m, res.GetProperty("totalFacturadoBs").GetDecimal());
        Assert.Equal(23620.87m, res.GetProperty("totalRecibidoBs").GetDecimal());
        Assert.Equal(55100.45m, res.GetProperty("saldoEnviadoACxCBs").GetDecimal());
        Assert.Equal(0m, res.GetProperty("diferenciaConciliacionBs").GetDecimal());
    }

    [Fact]
    public async Task LiquidacionLotePOS_ConComisionYRetencionIslrPos_CuadraPartidaDoble()
    {
        await using var context = CrearContexto();
        var (map, _, bBanescoPosId, clienteId, idUni) = await SembrarBaseAsync(context);

        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            FechaApertura = new DateTime(2026, 12, 7, 8, 0, 0),
            MontoAperturaUSD = 10m,
            CuentaContableId = map["1.1.1.1.01"],
            Usuario = "cajero1",
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancosService = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancosService);

        await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = clienteId,
            CajaSesionId = sesion.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 12, 7, 10, 0, 0),
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 200m,
            TotalMonedaBase = 200m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "QUIR-01", IdProductoUnidad = idUni, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 200m, SubtotalLineaMonedaBase = 200m, TotalLineaMonedaBase = 200m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = "PUNTO_VENTA",
                    MontoMonedaBase = 200m,
                    MontoMonedaExt = 10000m,
                    TasaDeCambio = 50m,
                    CuentaBancariaId = bBanescoPosId,
                    Referencia = "LOTE-001"
                }
            }
        }, 1);

        var mcPos = await context.MovimientosCaja.SingleAsync(m => m.MetodoPago == "PUNTO_VENTA");
        var bancosCtrl = new BancosController(context, access, bancosService, motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        var resLiq = await bancosCtrl.LiquidarCajaABanco(new LiquidarCajaBancosDto
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 12, 7),
            TasaDeCambio = 50m,
            Lotes = new List<LoteLiquidacionCajaDto>
            {
                new LoteLiquidacionCajaDto
                {
                    MovimientoCajaIds = new List<int> { mcPos.Id },
                    CuentaBancariaDestinoId = bBanescoPosId,
                    ReferenciaLote = "CIERRE-POS-01",
                    MontoLiquidarCuenta = 10000m,
                    ComisionBancariaBs = 150m,
                    RetencionIslrPosBs = 100m
                }
            }
        });
        Assert.IsType<OkObjectResult>(resLiq);

        var movBanco = await context.MovimientosBancarios.SingleAsync();
        Assert.Equal(9750m, movBanco.MontoBs);
        Assert.Equal(150m, movBanco.ComisionBancariaBs);
        Assert.Equal(100m, movBanco.RetencionIslrPosBs);

        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == movBanco.AsientoContableId);
        Assert.Equal(10000m, asiento.Detalles.Sum(d => d.Debe));
        Assert.Equal(10000m, asiento.Detalles.Sum(d => d.Haber));
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == map["1.1.1.2.02"] && d.Debe == 9750m);
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == map["5.1.2"] && d.Debe == 150m);
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == map["1.1.4.02"] && d.Debe == 100m);
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == map["1.1.1.1.01"] && d.Haber == 10000m);
    }

    [Fact]
    public async Task VentaClinicaCashea60ConInicial40YSinPlanPrevio_CreaCxCConClienteDeudorYOrdenCashea()
    {
        await using var context = CrearContexto();
        var (map, bMercantilId, _, clienteId, idUni) = await SembrarBaseAsync(context);

        Assert.Empty(await context.PlanesCashea.ToListAsync());

        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            FechaApertura = new DateTime(2026, 12, 10, 8, 0, 0),
            MontoAperturaUSD = 10m,
            CuentaContableId = map["1.1.1.1.01"],
            Usuario = "cajero1",
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancosService = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancosService);

        var tasa = 938.40m;
        var venta = await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = clienteId,
            CajaSesionId = sesion.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 12, 10, 10, 30, 0),
            TasaDeCambio = tasa,
            EsCredito = false,
            EsVentaMixta = true,
            EsVentaCashea = true,
            FinanciadorTipo = "CASHEA",
            PlanCasheaId = null,
            NumeroOrdenCashea = "CSH-000015",
            MontoInicialCasheaUSD = 40.00m,
            MontoFinanciadoCasheaUSD = 20.00m,
            SubtotalMonedaBase = 60.00m,
            TotalMonedaBase = 60.00m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "QUIR-01", IdProductoUnidad = idUni, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 60.00m, SubtotalLineaMonedaBase = 60.00m, TotalLineaMonedaBase = 60.00m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = "TRANSFERENCIA",
                    MontoMonedaBase = 40.00m,
                    MontoMonedaExt = Math.Round(40.00m * tasa, 2),
                    TasaDeCambio = tasa,
                    CuentaBancariaId = bMercantilId,
                    Referencia = "REF-40USD"
                }
            }
        }, 1);

        Assert.NotNull(venta.FechaVencimiento);
        Assert.NotNull(venta.PlanCasheaId);
        Assert.True(await context.PlanesCashea.AnyAsync(p => p.EmpresaId == 1 && p.Activo));

        var cxc = await context.CuentasPorCobrar.SingleAsync(c => c.VentaId == venta.VentaId);
        Assert.Equal(venta.ClienteId, cxc.ClienteDeudorId);
        Assert.Equal(20.00m, cxc.SaldoPendienteUSD);
        Assert.Equal("CASHEA", cxc.TipoCartera);
        Assert.NotNull(cxc.OrdenCasheaId);
        Assert.Equal("Pendiente", cxc.Estado);

        var orden = await context.OrdenesCashea.SingleAsync(o => o.Id == cxc.OrdenCasheaId!.Value);
        Assert.Equal("CSH-000015", orden.NumeroOrdenCashea);
        Assert.Equal(20.00m, orden.MontoFinanciadoUSD);

        // La consulta de pendientes (CxC) retorna esa factura incluso con EsCredito = false
        var pagosCtrl = new PagosController(context, motor, access, bancosService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };
        var resCxC = await pagosCtrl.GetCXCPendientes(1, null);
        var okCxC = Assert.IsType<OkObjectResult>(resCxC);
        var jsonCxC = JsonDocument.Parse(JsonSerializer.Serialize(okCxC.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })).RootElement;
        Assert.Equal(1, jsonCxC.GetArrayLength());
        var itemCxC = jsonCxC[0];
        Assert.Equal(venta.ClienteId, itemCxC.GetProperty("clienteDeudorId").GetInt32());
        Assert.Equal(20.00m, itemCxC.GetProperty("saldoRestanteUSD").GetDecimal());
        Assert.Equal("CASHEA", itemCxC.GetProperty("tipoCartera").GetString());

        // El listado de ventas (ObtenerFiltradasAsync) marca EstadoCobro = Pendiente con SaldoPendienteCxCUSD = 20.00
        var ventasListado = (await ventaService.ObtenerFiltradasAsync(null, null, 1, null)).ToList();
        var vListada = Assert.Single(ventasListado, v => v.VentaId == venta.VentaId);
        Assert.Equal("Pendiente", vListada.EstadoCobro);
        Assert.Equal(20.00m, vListada.SaldoPendienteCxCUSD);
    }

    [Fact]
    public async Task VentaClinicaCasheaSinInicial_411Con17_CreaOrdenYCxcYDebita100PorCientoCashea()
    {
        await using var context = CrearContexto();
        var (map, _, _, clienteId, idUni) = await SembrarBaseAsync(context);

        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            FechaApertura = new DateTime(2026, 12, 10, 8, 0, 0),
            MontoAperturaUSD = 10m,
            CuentaContableId = map["1.1.1.1.01"],
            Usuario = "cajero1",
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancosService = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancosService);
        var ventasCtrl = new VentasController(ventaService, context, motor, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        var tasa = 938.40m;
        var res = await ventasCtrl.RegistrarVenta(new Venta
        {
            EmpresaId = 1,
            ClienteId = clienteId,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 12, 10, 11, 0, 0),
            TasaDeCambio = tasa,
            EsCredito = false,
            EsVentaMixta = true,
            EsVentaCashea = true,
            FinanciadorTipo = "CASHEA",
            PlanCasheaId = null,
            NumeroOrdenCashea = "CSH-00411",
            MontoInicialCasheaUSD = 0m,
            MontoFinanciadoCasheaUSD = 411.17m,
            CuentaCajaId = null,
            SubtotalMonedaBase = 411.17m,
            TotalMonedaBase = 411.17m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "QUIR-01",
                    IdProductoUnidad = idUni,
                    NombreUnidad = "Servicio",
                    Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 411.17m,
                    SubtotalLineaMonedaBase = 411.17m,
                    TotalLineaMonedaBase = 411.17m
                }
            },
            Pagos = new List<VentaPago>()
        });

        var ok = Assert.IsType<OkObjectResult>(res);
        var venta = Assert.IsType<Venta>(ok.Value);
        Assert.Equal(0m, venta.MontoInicialCasheaUSD);
        Assert.Equal(411.17m, venta.MontoFinanciadoCasheaUSD);
        Assert.Null(venta.CuentaCajaId);

        Assert.Empty(await context.MovimientosCaja.ToListAsync());
        Assert.Empty(await context.MovimientosBancarios.ToListAsync());

        var orden = await context.OrdenesCashea.SingleAsync(o => o.VentaId == venta.VentaId);
        Assert.Equal("CSH-00411", orden.NumeroOrdenCashea);
        Assert.Equal(411.17m, orden.MontoFacturaUSD);
        Assert.Equal(0m, orden.MontoInicialUSD);
        Assert.Equal(411.17m, orden.MontoFinanciadoUSD);
        Assert.Equal(411.17m, orden.MontoPendienteUSD);
        Assert.Equal("PENDIENTE_LIQUIDAR", orden.Estado);

        var cxc = await context.CuentasPorCobrar.SingleAsync(c => c.VentaId == venta.VentaId);
        Assert.Equal(venta.ClienteId, cxc.ClienteDeudorId);
        Assert.Equal(411.17m, cxc.SaldoPendienteUSD);
        Assert.Equal("CASHEA", cxc.TipoCartera);
        Assert.Equal("Pendiente", cxc.Estado);
        Assert.Equal(orden.Id, cxc.OrdenCasheaId);

        Assert.NotNull(venta.AsientoContableId);
        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == venta.AsientoContableId!.Value);
        var totalDebe = asiento.Detalles.Sum(d => d.Debe);
        var totalHaber = asiento.Detalles.Sum(d => d.Haber);
        Assert.Equal(totalHaber, totalDebe);
        Assert.Equal(venta.TotalMonedaExt, totalDebe);

        // 100% al Debe en CxC Cashea (1.1.3.02), sin líneas en Caja (1.1.1.1.01) ni líneas en 0.00
        var lineaCashea = Assert.Single(asiento.Detalles, d => d.Debe > 0m);
        Assert.Equal(map["1.1.3.02"], lineaCashea.CuentaContableId);
        Assert.Equal(venta.TotalMonedaExt, lineaCashea.Debe);
        Assert.DoesNotContain(asiento.Detalles, d => d.CuentaContableId == map["1.1.1.1.01"]);
        Assert.DoesNotContain(asiento.Detalles, d => d.Debe == 0m && d.Haber == 0m);
    }
}
