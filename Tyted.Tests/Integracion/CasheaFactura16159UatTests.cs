using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class CasheaFactura16159UatTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static async Task<(int BancoId, int ProdClinicaUni, int ProdMedicoUni, int MedicoId)> SembrarBaseUatAsync(TytedContext context)
    {
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica UAT C.A.", RIF = "J-10000001-1", TipoPerfil = "ERP_CLINICA", TipoContribuyente = "Ordinario" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "uat", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 1, Anio = 2026, Mes = 10, TipoPeriodo = "Mensual", Nombre = "Octubre 2026",
            FechaInicio = new DateTime(2026, 10, 1), FechaFin = new DateTime(2026, 10, 31, 23, 59, 59),
            Estado = "Abierto", Cerrado = false
        });

        var cuentas = new[]
        {
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "Banesco Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.02", NombreCuenta = "CxC Cashea por Liquidar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.03", NombreCuenta = "CxC Reintegro Retenciones Cashea", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.02", NombreCuenta = "IVA Crédito Fiscal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.01", NombreCuenta = "Proveedores", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.02", NombreCuenta = "ISLR Retenido por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.2.1.01", NombreCuenta = "Diferencial Cambiario Favorable", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Gastos Operativos", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2.05", NombreCuenta = "Comisión Tecnológica Cashea", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.1.2.06", NombreCuenta = "Descuento Factoring Casa Bolsa", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.2.1.01", NombreCuenta = "Diferencial Cambiario Desfavorable", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "5.2.1.02", NombreCuenta = "Ajuste por Redondeo", TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true }
        };
        context.CuentasContables.AddRange(cuentas);
        await context.SaveChangesAsync();

        var bancoId = cuentas.Single(c => c.CodigoCuenta == "1.1.1.2.01").Id;
        var cuentaBanco = new CuentaBancaria
        {
            EmpresaId = 1, Banco = "Banesco", NumeroCuenta = "0134-0001-01",
            TipoCuenta = "CORRIENTE", Moneda = "VES", CuentaContableId = bancoId, Activa = true
        };
        context.CuentasBancarias.Add(cuentaBanco);

        context.Clientes.Add(new Cliente { Id = 10, EmpresaId = 1, Nombre = "Julieth Romero", Rif = "V-20111222-3", EsPaciente = true });
        var medico = new Medico
        {
            Id = 5, EmpresaId = 1, NombreCompleto = "Dr. Médico Tratante", Rif = "V-12333444-5",
            CuentaContablePasivo = "2.1.1.1.08", PorcentajeComisionClinica = 0m, Activo = true
        };
        context.Medicos.Add(medico);

        context.Productos.AddRange(
            new Producto { CodigoProd = "CLIN-30", EmpresaId = 1, IdCategoria = 1, IdTasaIVA = 1, CodigoProv = 1, Descripcion = "Uso de Consultorio/Equipos", TipoArt = "Servicio", ControlaInventario = false },
            new Producto { CodigoProd = "MED-70", EmpresaId = 1, IdCategoria = 1, IdTasaIVA = 1, CodigoProv = 1, Descripcion = "Honorarios Médicos", TipoArt = "Servicio", ControlaInventario = false }
        );
        var uClin = new ProductosUnidad { CodigoProd = "CLIN-30", IdUnidad = 1, NombreUnidad = "Servicio", CantidadEquivalente = 1m };
        var uMed = new ProductosUnidad { CodigoProd = "MED-70", IdUnidad = 1, NombreUnidad = "Servicio", CantidadEquivalente = 1m };
        context.ProductosUnidad.AddRange(uClin, uMed);

        context.CajaSesiones.Add(new CajaSesion
        {
            Id = 1, EmpresaId = 1, FechaApertura = new DateTime(2026, 10, 1),
            MontoAperturaUSD = 100m, Usuario = "uat",
            CuentaContableId = cuentas.Single(c => c.CodigoCuenta == "1.1.1.1.01").Id,
            IsAbierta = true
        });
        await context.SaveChangesAsync();

        return (cuentaBanco.Id, uClin.IdProductoUnidad, uMed.IdProductoUnidad, medico.Id);
    }

    [Fact]
    public async Task Uat_Factura16159_Desdoblamiento40_60_LiquidacionSemanal_YCuadreExactoUsdYBs()
    {
        await using var context = CrearContexto();
        var (bancoId, uClin, uMed, medicoId) = await SembrarBaseUatAsync(context);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var casheaService = new CasheaService(context, motor, bancos);
        await casheaService.EnsureConfigAsync(1);
        var plan = await context.PlanesCashea.FirstAsync(p => p.EmpresaId == 1);

        // Clínica asume 100% / Médico 0% por defecto
        Assert.Equal(100m, plan.PorcentajeAsumeClinica);
        Assert.Equal(0m, plan.PorcentajeAsumeMedico);

        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        const decimal t0 = 887.3000m;
        const decimal t1 = 914.0218m;

        var venta16159 = await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 10,
            CajaSesionId = 1,
            Usuario = "uat",
            NumeroFactura = "00016159",
            FechaVenta = new DateTime(2026, 10, 1, 10, 0, 0),
            TasaDeCambio = t0,
            EsVentaCashea = true,
            PlanCasheaId = plan.Id,
            NumeroOrdenCashea = "CSH-16159",
            MontoInicialCasheaUSD = 40.00m,
            MontoFinanciadoCasheaUSD = 60.00m,
            SubtotalMonedaBase = 100.00m,
            SubtotalMonedaExt = 88730.00m,
            TotalMonedaBase = 100.00m,
            TotalMonedaExt = 88730.00m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "CLIN-30", IdProductoUnidad = uClin, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 30.00m, SubtotalLineaMonedaBase = 30.00m, TotalLineaMonedaBase = 30.00m,
                    PrecioUnitarioMonedaExt = 26619.00m, SubtotalLineaMonedaExt = 26619.00m, TotalLineaMonedaExt = 26619.00m
                },
                new VentaDetalle
                {
                    CodigoProd = "MED-70", IdProductoUnidad = uMed, NombreUnidad = "Servicio", Cantidad = 1m,
                    EsCuentaDeTerceros = true, MedicoId = medicoId,
                    PrecioUnitarioMonedaBase = 70.00m, SubtotalLineaMonedaBase = 70.00m, TotalLineaMonedaBase = 70.00m,
                    PrecioUnitarioMonedaExt = 62111.00m, SubtotalLineaMonedaExt = 62111.00m, TotalLineaMonedaExt = 62111.00m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago { MetodoPago = "PAGO_MOVIL", MontoMonedaBase = 40.00m, MontoMonedaExt = 35492.00m, TasaDeCambio = t0, Referencia = "PM-16159" }
            }
        }, 1);

        // Fase 2 verificada: Tramo A en Caja + Tramo B subrogado a Grupo Cashea VE
        var movCaja = await context.MovimientosCaja.SingleAsync();
        Assert.Equal(40.00m, movCaja.MontoUSD);
        Assert.Equal(35492.00m, movCaja.MontoVES);
        Assert.Equal("PENDIENTE_CIERRE", movCaja.EstadoLiquidacion);

        var orden = await context.OrdenesCashea.SingleAsync();
        Assert.Equal(60.00m, orden.MontoFinanciadoUSD);
        Assert.Equal(30.00m, orden.MontoPropiosUSD);
        Assert.Equal(70.00m, orden.MontoTercerosUSD);
        Assert.Equal(t0, orden.TasaEmisionBCV);

        var cxc = await context.CuentasPorCobrar.SingleAsync();
        Assert.Equal("CASHEA", cxc.TipoCartera);
        Assert.Equal(60.00m, cxc.SaldoPendienteUSD);

        // Fase 3 & 4: Liquidación semanal 19 días después a T1 = 914,0218
        var lote = await casheaService.LiquidarLoteSemanalAsync(1, new LiquidarLoteCasheaDto
        {
            EmpresaId = 1,
            NumeroLote = "LOTE-UAT-16159",
            FechaLiquidacion = new DateTime(2026, 10, 20, 14, 0, 0),
            TasaLiquidacionBCV = t1,
            CuentaBancariaId = bancoId,
            ReferenciaBancaria = "TRF-CASHEA-16159",
            NumeroFacturaCashea = "DIG-000102",
            NumeroControlCashea = "SNAT/2024/000102",
            SoporteCasaBolsa = "CB-2026-009",
            CompensacionDescontoRetenciones = false,
            RegistrarDiferencialTerceros = true,
            OrdenIds = new List<int> { orden.Id }
        }, 1);

        // Cuadre exacto en USD ($100,00 = $40,00 + $52,96 + $4,64 + $2,40)
        Assert.Equal(60.00m, lote.MontoBrutoFinanciadoUSD);
        Assert.Equal(4.00m, lote.MontoComisionTecUSD);
        Assert.Equal(0.64m, lote.MontoIvaComisionUSD);
        Assert.Equal(2.40m, lote.MontoDescuentoFactoringUSD);
        Assert.Equal(52.96m, lote.MontoNetoBancarioUSD);
        Assert.Equal(100.00m, movCaja.MontoUSD + lote.MontoNetoBancarioUSD + lote.MontoComisionTecUSD + lote.MontoIvaComisionUSD + lote.MontoDescuentoFactoringUSD);

        // Cuadre exacto en Bolívares y diferenciales cambiarios
        Assert.Equal(48406.59m, lote.MontoNetoBancarioBs);
        Assert.Equal(73.12m, lote.MontoIslrRetenidoBs);
        Assert.Equal(73.12m, lote.MontoReintegroRetencionesBs);
        Assert.Equal(1603.31m, lote.DiferencialCxcBs);
        Assert.Equal(-188.12m, lote.DiferencialComisionesBs);
        Assert.Equal(1870.53m, lote.DiferencialTercerosBs);

        // Asiento compuesto balanceado al céntimo
        var asientoCompuesto = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == lote.AsientoCompuestoId);
        Assert.Equal(asientoCompuesto.Detalles.Sum(d => d.Debe), asientoCompuesto.Detalles.Sum(d => d.Haber));

        // Reintegro CxC creado y orden liquidada
        var cxcReintegro = await context.CuentasPorCobrar.SingleAsync(c => c.TipoCartera == "REINTEGRO_RETENCION");
        Assert.Equal(73.12m, cxcReintegro.SaldoRevaluadoBs);
        Assert.Equal("LIQUIDADA", (await context.OrdenesCashea.FindAsync(orden.Id))!.Estado);

        // Rentabilidad: 19 días exactos
        dynamic rep = await casheaService.GetReporteRentabilidadAsync(1, null, null);
        Assert.Equal(19d, (double)rep.GetType().GetProperty("diasPromedioLiquidacion")!.GetValue(rep)!);
    }

    [Fact]
    public async Task RevaluacionCierreMes_VenNif_RevaluaOrdenesEnTransitoYGeneraAsiento()
    {
        await using var context = CrearContexto();
        var (_, uClin, _, _) = await SembrarBaseUatAsync(context);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var casheaService = new CasheaService(context, motor, bancos);
        var cfg = await casheaService.EnsureConfigAsync(1);
        var plan = await context.PlanesCashea.FirstAsync(p => p.EmpresaId == 1);

        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        await ventaService.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 10,
            CajaSesionId = 1,
            Usuario = "uat",
            NumeroFactura = "00016200",
            FechaVenta = new DateTime(2026, 10, 25),
            TasaDeCambio = 900.0000m,
            EsVentaCashea = true,
            PlanCasheaId = plan.Id,
            NumeroOrdenCashea = "CSH-16200",
            MontoInicialCasheaUSD = 40.00m,
            MontoFinanciadoCasheaUSD = 60.00m,
            SubtotalMonedaBase = 100.00m,
            SubtotalMonedaExt = 90000.00m,
            TotalMonedaBase = 100.00m,
            TotalMonedaExt = 90000.00m,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "CLIN-30", IdProductoUnidad = uClin, NombreUnidad = "Servicio", Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 100.00m, SubtotalLineaMonedaBase = 100.00m, TotalLineaMonedaBase = 100.00m,
                    PrecioUnitarioMonedaExt = 90000.00m, SubtotalLineaMonedaExt = 90000.00m, TotalLineaMonedaExt = 90000.00m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 40.00m, MontoMonedaExt = 36000.00m, TasaDeCambio = 1m }
            }
        }, 1);

        var res = await casheaService.RevaluarCierreMesAsync(1, new DateTime(2026, 10, 31), 920.0000m, 1);
        var difProp = (decimal)res.GetType().GetProperty("diferencialNetoBs")!.GetValue(res)!;
        // $60 * (920 - 900) = +1200.00 Bs
        Assert.Equal(1200.00m, difProp);

        var cxc = await context.CuentasPorCobrar.SingleAsync(c => c.TipoCartera == "CASHEA");
        Assert.Equal(920.0000m, cxc.TasaUltimaRevaluacionBCV);
        Assert.Equal(55200.00m, cxc.SaldoRevaluadoBs);
    }
}
