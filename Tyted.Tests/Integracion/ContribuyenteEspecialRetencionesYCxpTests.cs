using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Data;
using Tyted.API.DTOs;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class ContribuyenteEspecialRetencionesYCxpTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static async Task<(Empresa Especial, Empresa Ordinaria, CuentaBancaria BancoEspecial, ConceptoOperacional ConceptoGasto, ConceptoOperacional ConceptoIslr)> SembrarBaseAsync(TytedContext context)
    {
        var especial = new Empresa
        {
            Id = 1,
            RazonSocial = "CLINICA ESPECIAL C.A.",
            RIF = "J-30075094-9",
            TipoContribuyente = "Contribuyente Especial",
            TipoPerfil = "ERP_CLINICA",
            TasaRetencionIvaDefecto = 75
        };
        var ordinaria = new Empresa
        {
            Id = 2,
            RazonSocial = "COMERCIO ORDINARIO C.A.",
            RIF = "J-40012345-6",
            TipoContribuyente = "Contribuyente Ordinario",
            TipoPerfil = "ERP_COMERCIAL",
            TasaRetencionIvaDefecto = 0
        };
        context.Empresa.AddRange(especial, ordinaria);

        foreach (var empId in new[] { 1, 2 })
        {
            context.PeriodosContables.Add(new PeriodoContable
            {
                EmpresaId = empId,
                Anio = 2026,
                Mes = 12,
                TipoPeriodo = "Mensual",
                Nombre = "Diciembre 2026",
                FechaInicio = new DateTime(2026, 12, 1),
                FechaFin = new DateTime(2026, 12, 31, 23, 59, 59),
                Estado = "Abierto",
                Cerrado = false
            });

            var cuentas = new[]
            {
                ("1.1.1.1.01", "Caja General", "Activo", "D"),
                ("1.1.2.1.05", "Banesco VES", "Activo", "D"),
                ("1.1.2.01", "Inventario", "Activo", "D"),
                ("1.1.5.02", "IVA Crédito Fiscal", "Activo", "D"),
                ("2.1.1.01", "Proveedores", "Pasivo", "C"),
                ("2.1.1.02", "ISLR retenido por pagar", "Pasivo", "C"),
                ("2.1.5.01", "IVA Retenido por Entregar", "Pasivo", "C"),
                ("5.1.2", "Gastos Operativos", "Gasto", "D")
            };
            foreach (var (cod, nom, tipo, nat) in cuentas)
            {
                context.CuentasContables.Add(new CuentaContable
                {
                    EmpresaId = empId,
                    CodigoCuenta = cod,
                    NombreCuenta = nom,
                    TipoCuenta = tipo,
                    Naturaleza = nat,
                    EsMovimiento = true,
                    Nivel = 5,
                    Activa = true
                });
            }

            context.Proveedores.Add(new Proveedor
            {
                CodigoProv = empId * 10,
                EmpresaId = empId,
                Razonsocial = "DROGUERIA CENTRAL C.A.",
                RIF = "J-31234567-8"
            });

            context.Productos.Add(new Producto
            {
                CodigoProd = $"MED-{empId}",
                EmpresaId = empId,
                Descripcion = "SOLUCION FISIOLOGICA",
                ControlaInventario = true,
                EsServicio = false
            });
            context.ProductosUnidad.Add(new ProductosUnidad
            {
                IdProductoUnidad = empId * 100,
                CodigoProd = $"MED-{empId}",
                NombreUnidad = "UNIDAD",
                CantidadEquivalente = 1
            });
        }

        await context.SaveChangesAsync();

        var ctaBancoEsp = await context.CuentasContables.SingleAsync(c => c.EmpresaId == 1 && c.CodigoCuenta == "1.1.2.1.05");
        var ctaBancoOrd = await context.CuentasContables.SingleAsync(c => c.EmpresaId == 2 && c.CodigoCuenta == "1.1.2.1.05");
        var bancoEsp = new CuentaBancaria
        {
            EmpresaId = 1,
            Banco = "BANESCO",
            NumeroCuenta = "01340000000000000001",
            Moneda = "VES",
            TipoCuenta = "Corriente",
            Titular = "CLINICA ESPECIAL",
            CuentaContableId = ctaBancoEsp.Id,
            Activa = true
        };
        var bancoOrd = new CuentaBancaria
        {
            EmpresaId = 2,
            Banco = "MERCANTIL",
            NumeroCuenta = "01050000000000000002",
            Moneda = "VES",
            TipoCuenta = "Corriente",
            Titular = "COMERCIO ORDINARIO",
            CuentaContableId = ctaBancoOrd.Id,
            Activa = true
        };
        context.CuentasBancarias.AddRange(bancoEsp, bancoOrd);

        var ctaGasto = await context.CuentasContables.SingleAsync(c => c.EmpresaId == 1 && c.CodigoCuenta == "5.1.2");
        var ctaIslrOrd = await context.CuentasContables.SingleAsync(c => c.EmpresaId == 2 && c.CodigoCuenta == "2.1.1.02");
        var cGasto = new ConceptoOperacional
        {
            EmpresaId = 1,
            NombreConcepto = "Mantenimiento Médico",
            TipoOperacion = "GASTO",
            CuentaContable = "5.1.2",
            CuentaContableId = ctaGasto.Id
        };
        var cIslr = new ConceptoOperacional
        {
            EmpresaId = 2,
            NombreConcepto = "Servicios Profesionales PJ",
            TipoOperacion = "ISLR",
            CodigoSeniat = "002",
            PorcentajeRetencion = 5m,
            CuentaContable = "2.1.1.02",
            CuentaContableId = ctaIslrOrd.Id
        };
        context.ConceptosOperacionales.AddRange(cGasto, cIslr);
        await context.SaveChangesAsync();

        return (especial, ordinaria, bancoEsp, cGasto, cIslr);
    }

    private static MotorAsientosAutomaticos CrearMotor(TytedContext context) =>
        new(context, new AsientoContableService(context), new MappingContable());

    [Fact]
    public async Task Especial_CompraContado_ConRetencionIva75_ContabilizaYRegistraBancoPorNeto()
    {
        await using var context = CrearContexto();
        var (especial, _, bancoEsp, _, _) = await SembrarBaseAsync(context);
        var motor = CrearMotor(context);
        var bancos = new BancosService(context);
        var retIvaSvc = new RetencionIvaService(context, motor);
        var compraSvc = new CompraService(context, motor, bancos, null, retIvaSvc);

        // 1000 Bs base + 160 Bs IVA = 1160 Bs; Ret 75% IVA = 120 Bs -> Banco neto = 1040 Bs (tasa 10 -> 104 USD)
        var compra = new Compra
        {
            EmpresaId = especial.Id,
            CodigoProv = 10,
            FechaCompra = new DateTime(2026, 12, 10),
            NumeroFactura = "FAC-ESP-01",
            NumeroControl = "00-000101",
            TipoTransaccion = "01",
            TipoMoneda = "VES",
            TasaDeCambio = 10m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 1000m,
            IvaMonedaExt = 160m,
            TotalMonedaExt = 1160m,
            EsCredito = false,
            CuentaBancariaId = bancoEsp.Id,
            ReferenciaPago = "TRF-9001",
            PorcentajeRetencionIva = 75m,
            Detalles = new List<CompraDetalle>
            {
                new()
                {
                    CodigoProd = "MED-1",
                    IdProductoUnidad = 100,
                    UnidadCompra = "UNIDAD",
                    Cantidad = 1,
                    CostoUnitarioMonedaBase = 100m,
                    CostoUnitarioMonedaExt = 1000m,
                    TasaIVA = 16m
                }
            }
        };

        var registrada = await compraSvc.RegistrarCompraAsync(compra);
        Assert.NotNull(registrada.AsientoContableId);
        Assert.NotNull(registrada.RetencionIvaId);
        Assert.Equal(0, await context.CuentasPorPagar.CountAsync());

        var ret = await context.RetencionesIvaEmitidas.SingleAsync(r => r.Id == registrada.RetencionIvaId);
        Assert.Equal(120m, ret.MontoRetenidoBs);
        Assert.Equal(registrada.AsientoContableId, ret.AsientoContableId);

        // Movimiento bancario estrictamente por NETO (1040 Bs.), nunca 1160 Bs.
        var mov = await context.MovimientosBancarios.SingleAsync(m => m.OrigenModulo == "COMPRA" && m.OrigenId == registrada.Id);
        Assert.Equal(1040m, mov.MontoBs);

        // Partida doble en el asiento: Debe 1160 | Haber 120 IVA_RETENCION + 1040 Banco
        var asiento = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == registrada.AsientoContableId);
        Assert.Equal(1160m, asiento.Detalles.Sum(d => d.Debe));
        Assert.Equal(1160m, asiento.Detalles.Sum(d => d.Haber));
        var ctaIvaRet = await context.CuentasContables.SingleAsync(c => c.EmpresaId == 1 && c.CodigoCuenta == "2.1.5.01");
        Assert.Equal(120m, Assert.Single(asiento.Detalles, d => d.CuentaContableId == ctaIvaRet.Id).Haber);
        Assert.Equal(1040m, Assert.Single(asiento.Detalles, d => d.CuentaContableId == bancoEsp.CuentaContableId).Haber);
    }

    [Fact]
    public async Task Especial_CompraCredito_ConRetencionIva75_CreaCxpNetaYNoduplicaAlPagar()
    {
        await using var context = CrearContexto();
        var (especial, _, bancoEsp, _, _) = await SembrarBaseAsync(context);
        var motor = CrearMotor(context);
        var bancos = new BancosService(context);
        var retIvaSvc = new RetencionIvaService(context, motor);
        var retIslrSvc = new RetencionIslrService(context, motor, new ConfigService(context));
        var compraSvc = new CompraService(context, motor, bancos, null, retIvaSvc, retIslrSvc);
        var pagosSvc = new PagosProveedorService(context, motor, retIvaSvc, retIslrSvc, bancos);

        var compra = new Compra
        {
            EmpresaId = especial.Id,
            CodigoProv = 10,
            FechaCompra = new DateTime(2026, 12, 11),
            NumeroFactura = "FAC-CRE-02",
            NumeroControl = "00-000102",
            TipoTransaccion = "01",
            TipoMoneda = "VES",
            TasaDeCambio = 10m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 1000m,
            IvaMonedaExt = 160m,
            TotalMonedaExt = 1160m,
            EsCredito = true,
            PorcentajeRetencionIva = 75m,
            Detalles = new List<CompraDetalle>
            {
                new()
                {
                    CodigoProd = "MED-1",
                    IdProductoUnidad = 100,
                    UnidadCompra = "UNIDAD",
                    Cantidad = 1,
                    CostoUnitarioMonedaBase = 100m,
                    CostoUnitarioMonedaExt = 1000m,
                    TasaIVA = 16m
                }
            }
        };

        var registrada = await compraSvc.RegistrarCompraAsync(compra);
        var cxp = await context.CuentasPorPagar.SingleAsync(c => c.CompraId == registrada.Id);
        Assert.Equal(116m, cxp.MontoBrutoFacturaUSD);
        Assert.Equal(12m, cxp.MontoRetencionIvaUSD);
        Assert.Equal(104m, cxp.MontoTotalUSD);
        Assert.Equal(104m, cxp.SaldoPendienteUSD);

        // Intento de volver a retener IVA al pagar debe bloquearse
        await Assert.ThrowsAsync<InvalidOperationException>(() => pagosSvc.AbonarCxpAsync(new RegistrarAbonoDto
        {
            IdCuenta = cxp.Id,
            MonedaPago = "VES",
            MontoAbonadoBs = 1040m,
            MontoAbonadoMonedaBase = 104m,
            TasaDeCambio = 10m,
            FechaPago = new DateTime(2026, 12, 15),
            MetodoPago = "Transferencia",
            CuentaBancariaId = bancoEsp.Id,
            Referencia = "REF-DUP",
            EmitirRetencionIvaPorcentaje = 75
        }, especial.Id, 1, "TESTER"));

        // Pago normal del saldo neto (1040 Bs. = $104) sin volver a retener IVA
        var resPago = await pagosSvc.AbonarCxpAsync(new RegistrarAbonoDto
        {
            IdCuenta = cxp.Id,
            MonedaPago = "VES",
            MontoAbonadoBs = 1040m,
            MontoAbonadoMonedaBase = 104m,
            TasaDeCambio = 10m,
            FechaPago = new DateTime(2026, 12, 15),
            MetodoPago = "Transferencia",
            CuentaBancariaId = bancoEsp.Id,
            Referencia = "REF-OK"
        }, especial.Id, 1, "TESTER");

        Assert.Equal("Pagada", resPago.Estado);
        Assert.Equal(0m, resPago.SaldoDeudaUSD);
        Assert.Equal(1040m, resPago.MontoPagadoBs);
        var movCxp = await context.MovimientosBancarios.SingleAsync(m => m.OrigenModulo == "CXP" && m.OrigenId == cxp.Id);
        Assert.Equal(1040m, movCxp.MontoBs);
    }

    [Fact]
    public async Task Especial_CompraCreditoConCeroPorCiento_EmiteRetencionTardiaEnCxpAlPagar()
    {
        await using var context = CrearContexto();
        var (especial, _, bancoEsp, _, _) = await SembrarBaseAsync(context);
        var motor = CrearMotor(context);
        var bancos = new BancosService(context);
        var retIvaSvc = new RetencionIvaService(context, motor);
        var retIslrSvc = new RetencionIslrService(context, motor, new ConfigService(context));
        var compraSvc = new CompraService(context, motor, bancos, null, retIvaSvc, retIslrSvc);
        var pagosSvc = new PagosProveedorService(context, motor, retIvaSvc, retIslrSvc, bancos);

        // Guardada inicialmente con 0% retención -> CxP por bruto $116
        var compra = new Compra
        {
            EmpresaId = especial.Id,
            CodigoProv = 10,
            FechaCompra = new DateTime(2026, 12, 12),
            NumeroFactura = "FAC-CERO-03",
            NumeroControl = "00-000103",
            TipoTransaccion = "01",
            TipoMoneda = "VES",
            TasaDeCambio = 10m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 1000m,
            IvaMonedaExt = 160m,
            TotalMonedaExt = 1160m,
            EsCredito = true,
            PorcentajeRetencionIva = 0m,
            Detalles = new List<CompraDetalle>
            {
                new()
                {
                    CodigoProd = "MED-1",
                    IdProductoUnidad = 100,
                    UnidadCompra = "UNIDAD",
                    Cantidad = 1,
                    CostoUnitarioMonedaBase = 100m,
                    CostoUnitarioMonedaExt = 1000m,
                    TasaIVA = 16m
                }
            }
        };

        var registrada = await compraSvc.RegistrarCompraAsync(compra);
        var cxp = await context.CuentasPorPagar.SingleAsync(c => c.CompraId == registrada.Id);
        Assert.Equal(116m, cxp.SaldoPendienteUSD);

        // Al pagar en CxP, usuario decide aplicar 75% (120 Bs / $12) + paga neto 1040 Bs ($104)
        var resPago = await pagosSvc.AbonarCxpAsync(new RegistrarAbonoDto
        {
            IdCuenta = cxp.Id,
            MonedaPago = "VES",
            MontoAbonadoBs = 1040m,
            MontoAbonadoMonedaBase = 104m,
            TasaDeCambio = 10m,
            FechaPago = new DateTime(2026, 12, 18),
            MetodoPago = "Transferencia",
            CuentaBancariaId = bancoEsp.Id,
            Referencia = "REF-LATE-IVA",
            EmitirRetencionIvaPorcentaje = 75
        }, especial.Id, 1, "TESTER");

        Assert.Equal("Pagada", resPago.Estado);
        Assert.NotNull(resPago.RetencionIvaEmitidaId);
        Assert.Equal(1040m, resPago.MontoPagadoBs);

        var asiento = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == resPago.AsientoId);
        var ctaProv = await context.CuentasContables.SingleAsync(c => c.EmpresaId == 1 && c.CodigoCuenta == "2.1.1.01");
        var ctaIvaRet = await context.CuentasContables.SingleAsync(c => c.EmpresaId == 1 && c.CodigoCuenta == "2.1.5.01");
        Assert.Equal(1160m, Assert.Single(asiento.Detalles, d => d.CuentaContableId == ctaProv.Id).Debe);
        Assert.Equal(1040m, Assert.Single(asiento.Detalles, d => d.CuentaContableId == bancoEsp.CuentaContableId).Haber);
        Assert.Equal(120m, Assert.Single(asiento.Detalles, d => d.CuentaContableId == ctaIvaRet.Id).Haber);
    }

    [Fact]
    public async Task Especial_GastoCreditoConRetencionIva_GeneraTxtSeniat_YAnulaCoordinadamente_YOrdinarioBloqueadoIvaPeroPermiteIslr()
    {
        await using var context = CrearContexto();
        var (especial, ordinaria, _, cGasto, cIslr) = await SembrarBaseAsync(context);
        var motor = CrearMotor(context);
        var retIvaSvc = new RetencionIvaService(context, motor);
        var retIslrSvc = new RetencionIslrService(context, motor, new ConfigService(context));
        var gastoSvc = new GastoService(context, null, motor, retIvaSvc, retIslrSvc);

        // 1. Gasto a crédito SPE con Retención IVA 75%
        var gasto = await gastoSvc.CrearGastoAsync(new CrearGastoFiscalDto
        {
            EmpresaId = especial.Id,
            Fecha = new DateTime(2026, 12, 10),
            Concepto = "Mantenimiento preventivo RX",
            ConceptoOperacionalId = cGasto.Id,
            CodigoProv = 10,
            NumeroFactura = "GAS-0099",
            NumeroControl = "00-0099",
            TipoTransaccion = "01",
            TasaDeCambio = 10m,
            PorcentajeRetencionIva = 75m,
            EsCredito = true,
            Detalles = new List<CrearGastoFiscalDetalleDto>
            {
                new() { Descripcion = "Servicio técnico", MontoBase = 1000m, TasaIVA = 16m }
            }
        }, "TESTER");

        var rAsientoGasto = await motor.GenerarAsientoGastoAsync(gasto);
        Assert.True(rAsientoGasto.Generada);

        var retGasto = await context.RetencionesIvaEmitidas.Include(r => r.Gasto).SingleAsync(r => r.GastoId == gasto.Id);
        Assert.Equal(120m, retGasto.MontoRetenidoBs);
        var cxpGasto = await context.CuentasPorPagar.SingleAsync(c => c.GastoId == gasto.Id);
        Assert.Equal(104m, cxpGasto.SaldoPendienteUSD);

        // TXT SENIAT incluye la retención del Gasto con fecha y tipo del gasto
        var (bytesTxt, _) = DeclaracionesSeniatService.GenerarTxtIva(especial, new[] { retGasto }, 2026, 12, 1);
        var txt = System.Text.Encoding.GetEncoding("ISO-8859-1").GetString(bytesTxt);
        Assert.Contains("GAS-0099", txt);
        Assert.Contains("120,00", txt);

        // Anulación coordinada revierte asiento, anula retención y anula CxP
        await gastoSvc.AnularGastoAsync(gasto.Id, 1, "Error de facturación");
        Assert.True((await context.Gastos.SingleAsync(g => g.Id == gasto.Id)).IsAnulada);
        Assert.Equal("Anulada", (await context.RetencionesIvaEmitidas.SingleAsync(r => r.Id == retGasto.Id)).Estado);
        Assert.Equal("Anulada", (await context.CuentasPorPagar.SingleAsync(c => c.Id == cxpGasto.Id)).Estado);
        Assert.Equal(2, await context.AsientosContables.CountAsync(a => a.EmpresaId == especial.Id)); // original + reverso

        // 2. Contribuyente Ordinario: bloquea Retención IVA pero permite ISLR universal
        var compraOrd = new Compra
        {
            EmpresaId = ordinaria.Id,
            CodigoProv = 20,
            FechaCompra = new DateTime(2026, 12, 10),
            NumeroFactura = "ORD-01",
            NumeroControl = "00-001",
            TipoMoneda = "VES",
            TasaDeCambio = 10m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 1000m,
            IvaMonedaExt = 160m,
            TotalMonedaExt = 1160m,
            EsCredito = true
        };
        context.Compras.Add(compraOrd);
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            retIvaSvc.EmitirSobreDocumentoAsync(ordinaria.Id, 75, compraId: compraOrd.Id));

        var cxpOrd = new CuentaPorPagar
        {
            EmpresaId = ordinaria.Id,
            CompraId = compraOrd.Id,
            MontoBrutoFacturaUSD = 116m,
            MontoTotalUSD = 116m,
            SaldoPendienteUSD = 116m,
            FechaVencimiento = new DateTime(2026, 12, 25),
            Estado = "Pendiente"
        };
        context.CuentasPorPagar.Add(cxpOrd);
        await context.SaveChangesAsync();

        var bancoOrd = await context.CuentasBancarias.SingleAsync(b => b.EmpresaId == ordinaria.Id);
        var pagosOrdSvc = new PagosProveedorService(context, motor, retIvaSvc, retIslrSvc, new BancosService(context));
        var pagoOrd = await pagosOrdSvc.AbonarCxpAsync(new RegistrarAbonoDto
        {
            IdCuenta = cxpOrd.Id,
            MonedaPago = "VES",
            MontoAbonadoBs = 1110m, // 1160 - 50 ISLR (5% de 1000)
            MontoAbonadoMonedaBase = 111m,
            TasaDeCambio = 10m,
            FechaPago = new DateTime(2026, 12, 16),
            MetodoPago = "Transferencia",
            CuentaBancariaId = bancoOrd.Id,
            Referencia = "ORD-TRF-1",
            EmitirRetencionIslrConceptoId = cIslr.Id,
            EmitirRetencionIslrBaseBs = 1000m,
            EmitirRetencionIslrPorcentaje = 5m
        }, ordinaria.Id, 1, "TESTER");

        Assert.Equal("Pagada", pagoOrd.Estado);
        Assert.NotNull(pagoOrd.RetencionIslrEmitidaId);
        Assert.Equal(1110m, pagoOrd.MontoPagadoBs);
    }

    [Fact]
    public async Task PeriodoCerrado_AnularGastoConRetencion_BloqueaConMensajeClaro()
    {
        await using var context = CrearContexto();
        var (especial, _, _, cGasto, _) = await SembrarBaseAsync(context);
        var motor = CrearMotor(context);
        var retIvaSvc = new RetencionIvaService(context, motor);
        var retIslrSvc = new RetencionIslrService(context, motor, new ConfigService(context));
        var gastoSvc = new GastoService(context, null, motor, retIvaSvc, retIslrSvc);

        var gasto = await gastoSvc.CrearGastoAsync(new CrearGastoFiscalDto
        {
            EmpresaId = especial.Id,
            Fecha = new DateTime(2026, 12, 10),
            Concepto = "Gasto periodo por cerrar",
            ConceptoOperacionalId = cGasto.Id,
            CodigoProv = 10,
            NumeroFactura = "GAS-CERR-1",
            NumeroControl = "00-991",
            TipoTransaccion = "01",
            TasaDeCambio = 10m,
            PorcentajeRetencionIva = 75m,
            EsCredito = false,
            Detalles = new List<CrearGastoFiscalDetalleDto>
            {
                new() { Descripcion = "Alquiler", MontoBase = 500m, TasaIVA = 16m }
            }
        }, "TESTER");
        await motor.GenerarAsientoGastoAsync(gasto);

        var periodo = await context.PeriodosContables.SingleAsync(p => p.EmpresaId == especial.Id);
        periodo.Cerrado = true;
        periodo.Estado = "Cerrado";
        await context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gastoSvc.AnularGastoAsync(gasto.Id, 1, "Intento fuera de periodo"));
        Assert.Contains("periodo contable ABIERTO", ex.Message, StringComparison.OrdinalIgnoreCase);

        var retVigente = await context.RetencionesIvaEmitidas.SingleAsync(r => r.GastoId == gasto.Id);
        Assert.Equal("Emitida", retVigente.Estado);
    }
}
