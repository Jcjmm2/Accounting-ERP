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

public class PuenteCajaBancosTests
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

    private static async Task<(Dictionary<string, int> Cuentas, int BancoBanescoId, int BancoMercantilId, int BancoZelleId, int IdProdUnidad)> SembrarBaseAsync(TytedContext context)
    {
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Caja-Banco", RIF = "J-55555555-5", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "cajero1", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });
        context.PeriodosContables.AddRange(
            new PeriodoContable
            {
                EmpresaId = 1, Anio = 2026, Mes = 10, TipoPeriodo = "Mensual", Nombre = "Octubre 2026",
                FechaInicio = new DateTime(2026, 10, 1), FechaFin = new DateTime(2026, 10, 31, 23, 59, 59),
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
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "Banesco POS Bs", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.02", NombreCuenta = "Mercantil POS Bs", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.03", NombreCuenta = "BofA Zelle USD", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Comisiones Bancarias", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 3, Activa = true }
        };
        context.CuentasContables.AddRange(ctas);
        await context.SaveChangesAsync();
        var map = ctas.ToDictionary(c => c.CodigoCuenta, c => c.Id);

        var bBanesco = new CuentaBancaria { EmpresaId = 1, Banco = "Banesco POS", NumeroCuenta = "0134-1", TipoCuenta = "PUNTO_VENTA", Moneda = "VES", CuentaContableId = map["1.1.1.2.01"], Activa = true };
        var bMercantil = new CuentaBancaria { EmpresaId = 1, Banco = "Mercantil POS", NumeroCuenta = "0105-1", TipoCuenta = "PUNTO_VENTA", Moneda = "VES", CuentaContableId = map["1.1.1.2.02"], Activa = true };
        var bZelle = new CuentaBancaria { EmpresaId = 1, Banco = "BofA Zelle", NumeroCuenta = "ZELLE-1", TipoCuenta = "ZELLE", Moneda = "USD", CuentaContableId = map["1.1.1.2.03"], Activa = true };
        context.CuentasBancarias.AddRange(bBanesco, bMercantil, bZelle);

        context.Clientes.Add(new Cliente { Id = 1, EmpresaId = 1, Nombre = "Paciente Turno", Rif = "V-10101010-1" });
        context.Productos.Add(new Producto { CodigoProd = "SERV-1", EmpresaId = 1, IdCategoria = 1, IdTasaIVA = 1, CodigoProv = 1, Descripcion = "Consulta", TipoArt = "Servicio", ControlaInventario = false });
        var uni = new ProductosUnidad { CodigoProd = "SERV-1", IdUnidad = 1, NombreUnidad = "Servicio", CantidadEquivalente = 1m };
        context.ProductosUnidad.Add(uni);
        await context.SaveChangesAsync();

        return (map, bBanesco.Id, bMercantil.Id, bZelle.Id, uni.IdProductoUnidad);
    }

    [Fact]
    public async Task FacturacionConTurno_GeneraMovimientosCajaYSeLiquidanAgrupadosABancoConDepositoParcial()
    {
        await using var context = CrearContexto();
        var (map, bBanescoId, bMercantilId, _, idUni) = await SembrarBaseAsync(context);

        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            FechaApertura = new DateTime(2026, 10, 15, 8, 0, 0),
            MontoAperturaUSD = 50m,
            CuentaContableId = map["1.1.1.1.01"],
            Usuario = "cajero1",
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancosService = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancosService);

        // Factura 1: pago mixto ($100 Efectivo USD + 2500 Bs POS Banesco)
        var v1 = await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            CajaSesionId = sesion.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 10, 15, 10, 0, 0),
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 150m,
            SubtotalMonedaExt = 7500m,
            TotalMonedaBase = 150m,
            TotalMonedaExt = 7500m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "SERV-1", IdProductoUnidad = idUni, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 150m, SubtotalLineaMonedaBase = 150m, TotalLineaMonedaBase = 150m,
                    PrecioUnitarioMonedaExt = 7500m, SubtotalLineaMonedaExt = 7500m, TotalLineaMonedaExt = 7500m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 100m, MontoMonedaExt = 5000m, TasaDeCambio = 1m },
                new VentaPago { MetodoPago = "PUNTO_VENTA", MontoMonedaBase = 50m, MontoMonedaExt = 2500m, TasaDeCambio = 50m, CuentaBancariaId = bBanescoId, Referencia = "V-01" }
            }
        }, 1);

        // Factura 2: POS Banesco (1500 Bs) + POS Mercantil (1000 Bs)
        var v2 = await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            CajaSesionId = sesion.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 10, 15, 11, 0, 0),
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 50m,
            SubtotalMonedaExt = 2500m,
            TotalMonedaBase = 50m,
            TotalMonedaExt = 2500m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "SERV-1", IdProductoUnidad = idUni, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 50m, SubtotalLineaMonedaBase = 50m, TotalLineaMonedaBase = 50m,
                    PrecioUnitarioMonedaExt = 2500m, SubtotalLineaMonedaExt = 2500m, TotalLineaMonedaExt = 2500m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago { MetodoPago = "PUNTO_VENTA", MontoMonedaBase = 30m, MontoMonedaExt = 1500m, TasaDeCambio = 50m, CuentaBancariaId = bBanescoId, Referencia = "V-02" },
                new VentaPago { MetodoPago = "PUNTO_VENTA", MontoMonedaBase = 20m, MontoMonedaExt = 1000m, TasaDeCambio = 50m, CuentaBancariaId = bMercantilId, Referencia = "M-01" }
            }
        }, 1);

        // Durante el turno: NO debe haber MovimientoBancario directo todavía, solo 4 MovimientoCaja
        Assert.Empty(await context.MovimientosBancarios.ToListAsync());
        var movsCaja = await context.MovimientosCaja.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(4, movsCaja.Count);
        Assert.All(movsCaja, m => Assert.Equal("PENDIENTE_CIERRE", m.EstadoLiquidacion));

        // Liquidar agrupado:
        // - Grupo Banesco POS (2 ops: 2500 + 1500 = 4000 Bs, con comisión 40 Bs -> neto 3960 Bs)
        // - Grupo Mercantil POS (1 op: 1000 Bs)
        // - Efectivo USD ($100 en caja -> deposito parcial de $70 a banco, quedan $30 en caja)
        var access = new EmpresaAccessService(context);
        var bancosCtrl = new BancosController(context, access, bancosService, motor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        var idsBanesco = movsCaja.Where(m => m.CuentaBancariaSugeridaId == bBanescoId).Select(m => m.Id).ToList();
        var idsMercantil = movsCaja.Where(m => m.CuentaBancariaSugeridaId == bMercantilId).Select(m => m.Id).ToList();
        var idsEfectivo = movsCaja.Where(m => m.MetodoPago == "EFECTIVO_USD").Select(m => m.Id).ToList();

        var bZelleId = (await context.CuentasBancarias.FirstAsync(b => b.TipoCuenta == "ZELLE")).Id;

        var resLiq = await bancosCtrl.LiquidarCajaABanco(new LiquidarCajaBancosDto
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 10, 15),
            TasaDeCambio = 50m,
            Lotes = new List<LoteLiquidacionCajaDto>
            {
                new LoteLiquidacionCajaDto { MovimientoCajaIds = idsBanesco, CuentaBancariaDestinoId = bBanescoId, ReferenciaLote = "LOTE-B01", ComisionBancariaBs = 40m, CuentaComisionId = map["5.1.2"] },
                new LoteLiquidacionCajaDto { MovimientoCajaIds = idsMercantil, CuentaBancariaDestinoId = bMercantilId, ReferenciaLote = "LOTE-M01" },
                new LoteLiquidacionCajaDto { MovimientoCajaIds = idsEfectivo, CuentaBancariaDestinoId = bZelleId, ReferenciaLote = "DEP-001", MontoLiquidarCuenta = 70m }
            }
        });

        Assert.IsType<OkObjectResult>(resLiq);

        // Ahora deben existir 3 MovimientoBancario consolidados (1 por lote/banco)
        var movsBanco = await context.MovimientosBancarios.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(3, movsBanco.Count);
        Assert.Contains(movsBanco, m => m.CuentaBancariaId == bBanescoId && m.TipoMovimiento == "CIERRE_LOTE_POS" && m.MontoBs == 3960m && m.Referencia == "LOTE-B01");
        Assert.Contains(movsBanco, m => m.CuentaBancariaId == bMercantilId && m.TipoMovimiento == "CIERRE_LOTE_POS" && m.MontoBs == 1000m && m.Referencia == "LOTE-M01");
        Assert.Contains(movsBanco, m => m.CuentaBancariaId == bZelleId && m.TipoMovimiento == "DEPOSITO_CAJA" && m.MontoMonedaCuenta == 70m);

        // Debe existir 1 MovimientoCaja remanente por los $30 que quedaron en gaveta
        var remanente = await context.MovimientosCaja.SingleAsync(m => m.EstadoLiquidacion == "PENDIENTE_DEPOSITO");
        Assert.Equal(30m, remanente.MontoUSD);

        // Anular v1 debe bloquearse porque sus cobros ya fueron liquidados a banco
        await Assert.ThrowsAsync<InvalidOperationException>(() => ventaService.AnularVentaAsync(v1.VentaId, 1));
    }

    [Fact]
    public async Task PagosCxcYCxp_ExigeBancoYReferenciaEnMediosElectronicos_YRegistraCajaEnEfectivo()
    {
        await using var context = CrearContexto();
        var (map, _, _, bZelleId, _) = await SembrarBaseAsync(context);

        var cxc = new CuentaPorCobrar
        {
            EmpresaId = 1,
            VentaId = 1,
            MontoTotalUSD = 100m,
            SaldoPendienteUSD = 100m,
            Estado = "Pendiente",
            FechaVencimiento = new DateTime(2026, 10, 30)
        };
        context.CuentasPorCobrar.Add(cxc);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var pagos = new PagosController(context, motor, new EmpresaAccessService(context), new BancosService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // 1. Transferencia/Zelle sin banco debe ser rechazada
        var badSinBanco = await pagos.AbonarCXC(new RegistrarAbonoDto
        {
            IdCuenta = cxc.Id,
            MetodoPago = "Zelle",
            MontoAbonadoMonedaBase = 40m,
            Referencia = "Z-100",
            TasaDeCambio = 50m
        }, empresaId: 1);
        Assert.IsType<BadRequestObjectResult>(badSinBanco);

        // 2. Zelle con banco y referencia genera MovimientoBancario vinculante
        var okZelle = await pagos.AbonarCXC(new RegistrarAbonoDto
        {
            IdCuenta = cxc.Id,
            MetodoPago = "Zelle",
            CuentaBancariaId = bZelleId,
            Referencia = "Z-100",
            MontoAbonadoMonedaBase = 40m,
            TasaDeCambio = 50m
        }, empresaId: 1);
        Assert.IsType<OkObjectResult>(okZelle);

        var movBanco = await context.MovimientosBancarios.SingleAsync();
        Assert.Equal("CXC", movBanco.OrigenModulo);
        Assert.Equal(40m, movBanco.MontoMonedaCuenta);

        // 3. Efectivo USD registra MovimientoCaja PENDIENTE_DEPOSITO (sin tocar bancos aún)
        var okEfectivo = await pagos.AbonarCXC(new RegistrarAbonoDto
        {
            IdCuenta = cxc.Id,
            MetodoPago = "Efectivo USD",
            CuentaContableId = map["1.1.1.1.01"],
            MontoAbonadoMonedaBase = 60m,
            TasaDeCambio = 50m
        }, empresaId: 1);
        Assert.IsType<OkObjectResult>(okEfectivo);

        Assert.Single(await context.MovimientosBancarios.ToListAsync());
        var movCaja = await context.MovimientosCaja.SingleAsync();
        Assert.Equal("CXC", movCaja.OrigenModulo);
        Assert.Equal("PENDIENTE_DEPOSITO", movCaja.EstadoLiquidacion);
        Assert.Equal(60m, movCaja.MontoUSD);
    }
}
