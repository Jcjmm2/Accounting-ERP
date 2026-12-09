using System.Security.Claims;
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

/// <summary>
/// Pruebas de los documentos del módulo FISCAL (Origen='Fiscal'):
/// ventas y compras declarativas SIN efectos en el POS ni en la gestión de
/// inventario (sin stock, sin kardex, sin caja), anulaciones sin reversión de
/// inventario, exclusiones del arqueo y altas de gastos contabilizados.
/// </summary>
public class DocumentosFiscalesTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            // Los servicios de venta/compra usan transacciones SQL; el proveedor
            // InMemory las ignora y emite un warning que se suprime aquí.
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new TytedContext(options);
    }

    /// <summary>Semilla para ventas: periodo, plan contable, producto/unidad y cliente eventual.</summary>
    private static async Task<int> SembrarBaseAsync(TytedContext context, bool incluirPeriodo = true, bool incluirPlanCuentas = true)
    {
        if (incluirPeriodo)
        {
            context.PeriodosContables.Add(new PeriodoContable
            {
                EmpresaId = 1,
                Anio = 2026,
                Mes = 10,
                TipoPeriodo = "Mensual",
                Nombre = "Octubre 2026",
                FechaInicio = new DateTime(2026, 10, 1),
                FechaFin = new DateTime(2026, 10, 31, 23, 59, 59),
                Estado = "Abierto",
                Cerrado = false
            });
        }

        if (incluirPlanCuentas)
        {
            context.CuentasContables.AddRange(
                new CuentaContable
                {
                    EmpresaId = 1, CodigoCuenta = "5.1.2", NombreCuenta = "Gastos",
                    TipoCuenta = "Gasto", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true
                },
                new CuentaContable
                {
                    EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja General",
                    TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true
                },
                new CuentaContable
                {
                    EmpresaId = 1, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar",
                    TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true
                },
                new CuentaContable
                {
                    EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal",
                    TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true
                },
                new CuentaContable
                {
                    EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos por Ventas",
                    TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true
                });
        }

        context.Clientes.Add(new Cliente { Id = 1, Rif = "V00000000", Nombre = "CLIENTE EVENTUAL" });

        context.Productos.Add(new Producto
        {
            CodigoProd = "PROD-1",
            IdCategoria = 1,
            IdTasaIVA = 1,
            CodigoProv = 1,
            Descripcion = "PRODUCTO DE PRUEBA",
            TipoArt = "Bien",
            CostoUnitarioBase = 5m,
            StockActual = 100m,
            StockMinimo = 1m
        });

        context.ProductosUnidad.Add(new ProductosUnidad
        {
            CodigoProd = "PROD-1",
            IdUnidad = 1,
            NombreUnidad = "UND",
            CantidadEquivalente = 1m,
            CostoUnitarioMonedaBase = 5m,
            PrecioMonedaBase = 10m
        });

        await context.SaveChangesAsync();
        return await context.ProductosUnidad
            .Where(u => u.CodigoProd == "PROD-1")
            .Select(u => u.IdProductoUnidad)
            .FirstAsync();
    }

    private static VentaService CrearVentaService(TytedContext context)
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        return new VentaService(context, new CorrelativoService(context), motor);
    }

    private static VentaDetalle LineaVenta(int idUnidad, decimal cantidad = 2m, decimal precio = 10m, decimal tasaIva = 16m) => new()
    {
        CodigoProd = "PROD-1",
        IdProductoUnidad = idUnidad,
        Cantidad = cantidad,
        PrecioUnitarioMonedaBase = precio,
        TasaIVA = tasaIva
    };

    private static CompraDetalle LineaCompra(int idUnidad, decimal cantidad = 3m, decimal costo = 5m, decimal tasaIva = 16m) => new()
    {
        CodigoProd = "PROD-1",
        IdProductoUnidad = idUnidad,
        UnidadCompra = "UND",
        Cantidad = cantidad,
        CostoUnitarioMonedaBase = costo,
        TasaIVA = tasaIva
    };

    [Fact]
    public async Task VentaFiscal_NoTocaStockNiKardex_YRecalculaTotales()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);

        var service = CrearVentaService(context);
        var venta = await service.CrearVentaFiscalAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            TipoTransaccion = "01",
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) } // 2 × $10 + 16% IVA
        });

        Assert.Equal("Fiscal", venta.Origen);
        Assert.False(string.IsNullOrEmpty(venta.NumeroFactura));
        // Totales recalculados en servidor: 20 base + 3.20 IVA = 23.20
        Assert.Equal(20m, venta.SubtotalMonedaBase);
        Assert.Equal(3.20m, venta.IvaMonedaBase);
        Assert.Equal(23.20m, venta.TotalMonedaBase);
        Assert.NotNull(venta.AsientoContableId);
        Assert.Equal(1, await context.AsientosContables.CountAsync());

        // SIN efectos de inventario: stock intacto y sin kardex
        var producto = await context.Productos.SingleAsync(p => p.CodigoProd == "PROD-1");
        Assert.Equal(100m, producto.StockActual);
        Assert.Equal(0, await context.InventarioMovimientos.CountAsync());
        Assert.Empty(venta.Pagos ?? new List<VentaPago>()); // sin pagos: no toca arqueo
    }

    [Fact]
    public async Task FormaLibreAnulada_SeRegistraSinCorrelativoNiEfectosContables()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);
        var service = CrearVentaService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 99,
            FechaVenta = new DateTime(2026, 10, 10),
            EsFormaLibreAnulada = true,
            NumeroControl = "FL-INVALIDO"
        }));

        var anulada = await service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            EsFormaLibreAnulada = true,
            NumeroControl = "FL-0001",
            ObservacionAnulacion = "Dañado por atasco de impresora"
        });

        Assert.True(anulada.IsAnulada);
        Assert.Equal("03", anulada.TipoTransaccion);
        Assert.Equal("FL-0001", anulada.NumeroControl);
        Assert.Equal("S/N", anulada.NumeroFactura);
        Assert.Equal("Dañado por atasco de impresora", anulada.ObservacionAnulacion);
        Assert.Equal(0m, anulada.TasaDeCambio);
        Assert.Equal(0m, anulada.SubtotalMonedaBase);
        Assert.Equal(0m, anulada.IvaMonedaBase);
        Assert.Equal(0m, anulada.TotalMonedaBase);
        Assert.Equal(0m, anulada.SubtotalMonedaExt);
        Assert.Equal(0m, anulada.IvaMonedaExt);
        Assert.Equal(0m, anulada.TotalMonedaExt);
        Assert.Empty(anulada.Detalles);
        Assert.Null(anulada.AsientoContableId);
        Assert.Equal(0, await context.AsientosContables.CountAsync());
        Assert.Equal(0, await context.InventarioMovimientos.CountAsync());
        Assert.Equal(0, await context.MovimientosCaja.CountAsync());

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            EsFormaLibreAnulada = true,
            NumeroControl = "FL-0001"
        }));

        context.Ventas.Add(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            NumeroFactura = "FACT-ANULADA-7"
        });
        await context.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            EsFormaLibreAnulada = true,
            NumeroControl = "FL-FACTURA-DUP",
            NumeroFactura = "fact-anulada-7"
        }));

        var siguienteFactura = await service.CrearVentaFiscalAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 11),
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });

        Assert.Equal("000001", siguienteFactura.NumeroFactura);
    }

    [Fact]
    public async Task VentaPos_SeContabilizaEnElMismoRegistro()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);

        var venta = await CrearVentaService(context).RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });

        Assert.NotNull(venta.AsientoContableId);
        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == venta.AsientoContableId);
        Assert.Equal("MotorFiscal", asiento.OrigenGeneracion);
        Assert.Equal(venta.TotalMonedaExt, asiento.TotalDebe);
        Assert.Equal(venta.TotalMonedaExt, asiento.TotalHaber);
        Assert.Equal(1, await context.AsientosContables.CountAsync());
    }

    [Fact]
    public async Task VentaPos_RedondeaRenglonesBsYCuadraIVAAgregadoExactamente()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);

        var venta = await CrearVentaService(context).RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            TasaDeCambio = 36.123m,
            Detalles = new List<VentaDetalle>
            {
                LineaVenta(uid, cantidad: 3m, precio: 10.01m, tasaIva: 16m),
                LineaVenta(uid, cantidad: 1m, precio: 2.01m, tasaIva: 0m)
            }
        });

        var gravada = venta.Detalles.Single(d => d.TasaIVA > 0m);
        Assert.Equal(361.59m, gravada.PrecioUnitarioMonedaExt);
        Assert.Equal(1084.77m, gravada.SubtotalLineaMonedaExt);
        Assert.Equal(173.56m, venta.IvaMonedaExt);
        Assert.Equal(1084.77m, venta.Detalles
            .Where(d => d.TasaIVA > 0m)
            .Sum(d => d.SubtotalLineaMonedaExt));
        Assert.Equal(
            Math.Round(venta.SubtotalMonedaExt + venta.IvaMonedaExt, 2, MidpointRounding.AwayFromZero),
            venta.TotalMonedaExt);
        Assert.Equal(1330.94m, venta.TotalMonedaExt);
        Assert.Equal(venta.IvaMonedaExt, venta.Detalles.Sum(d => d.IvaLineaMonedaExt));
    }

    [Fact]
    public async Task VentaPos_SinPlanContableNoSeRegistraSinAsiento()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context, incluirPlanCuentas: false);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CrearVentaService(context).RegistrarVentaAsync(new Venta
            {
                EmpresaId = 1,
                ClienteId = 1,
                FechaVenta = new DateTime(2026, 10, 10),
                TasaDeCambio = 1m,
                Detalles = new List<VentaDetalle> { LineaVenta(uid) }
            }));

        Assert.Contains("no se pudo generar su asiento contable", ex.Message);
        Assert.Equal(0, await context.Ventas.CountAsync());
        Assert.Equal(0, await context.AsientosContables.CountAsync());
    }

    [Fact]
    public async Task VentaFiscal_AnulacionSinReversionDeStock()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);

        var service = CrearVentaService(context);
        var venta = await service.CrearVentaFiscalAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10), // dentro del periodo sembrado (regla «fecha ∈ periodo»)
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });

        var anulada = await service.AnularVentaAsync(venta.VentaId);
        Assert.True(anulada);

        var reloaded = await context.Ventas.SingleAsync(v => v.VentaId == venta.VentaId);
        Assert.True(reloaded.IsAnulada);

        // La venta fiscal nunca descontó stock: la anulación no lo devuelve
        var producto = await context.Productos.SingleAsync(p => p.CodigoProd == "PROD-1");
        Assert.Equal(100m, producto.StockActual);
        Assert.Equal(0, await context.InventarioMovimientos.CountAsync());
    }

    [Fact]
    public async Task ReporteDiario_ExcluyeVentasFiscales()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);

        context.CajaSesiones.Add(new CajaSesion
        {
            FechaApertura = DateTime.Now.AddHours(-2),
            MontoAperturaUSD = 50m,
            Usuario = "CAJERO1",
            IsAbierta = true
        });

        // El reporte diario se calcula para la sesión de caja activa exacta.
        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            Usuario = "CAJERO1",
            MontoAperturaUSD = 50m,
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        // Venta POS directa (origen por defecto)
        context.Ventas.Add(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            CajaSesionId = sesion.Id,
            FechaVenta = DateTime.Now.AddMinutes(-30),
            NumeroFactura = "000-POS",
            Origen = "POS",
            TotalMonedaBase = 100m,
            TotalMonedaExt = 100m
        });
        await context.SaveChangesAsync();

        // Venta fiscal del módulo (no debe sumar en el arqueo)
        var service = CrearVentaService(context);
        var fiscal = await service.CrearVentaFiscalAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10), // dentro del periodo sembrado (regla «fecha ∈ periodo»)
            Detalles = new List<VentaDetalle> { LineaVenta(uid) } // total 23.20
        });

        var reporte = await service.GetReporteDiarioAsync(null, null, 1);
        Assert.Equal(1, reporte.CantidadVentas);
        Assert.Equal(100m, reporte.TotalVendidoUSD); // sólo la POS
        Assert.Equal("Fiscal", fiscal.Origen);
    }

    [Fact]
    public async Task CompraFiscal_NoTocaStockCostosNiKardex_YAnulacionSinReversion()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);

        var service = new CompraService(context);
        var compra = await service.CrearCompraFiscalAsync(new Compra
        {
            EmpresaId = 1,
            CodigoProv = 1,
            FechaCompra = new DateTime(2026, 10, 11),
            NumeroFactura = "F-900",
            NumeroControl = "00-00012345",
            TipoTransaccion = "01",
            TipoMoneda = "USD",
            TasaDeCambio = 1m,
            Detalles = new List<CompraDetalle> { LineaCompra(uid) } // 3 × $5 + 16% IVA
        });

        Assert.Equal("Fiscal", compra.Origen);
        // Totales del calculados en servidor: 15 base + 2.40 IVA = 17.40
        Assert.Equal(15m, compra.SubtotalMonedaBase);
        Assert.Equal(2.40m, compra.IvaMonedaBase);
        Assert.Equal(17.40m, compra.TotalMonedaBase);

        // SIN stock, SIN costos, SIN kardex
        var producto = await context.Productos.SingleAsync(p => p.CodigoProd == "PROD-1");
        Assert.Equal(100m, producto.StockActual);
        Assert.Equal(5m, producto.CostoUnitarioBase);
        Assert.Equal(0, await context.InventarioMovimientos.CountAsync());

        // Anulación fiscal sin reversión de inventario
        await service.AnularCompraAsync(compra.Id);
        var reloaded = await context.Compras.SingleAsync(c => c.Id == compra.Id);
        Assert.True(reloaded.IsAnulada);
        Assert.Equal(100m, producto.StockActual);
        Assert.Equal(0, await context.InventarioMovimientos.CountAsync());
    }

    [Fact]
    public async Task Gasto_CreaYContabilizaBalanceado_EIdempotente()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context, incluirPeriodo: true, incluirPlanCuentas: true);

        var gastoService = new GastoService(context);
        var gasto = await gastoService.CrearGastoAsync(new Gasto
        {
            EmpresaId = 1,
            Fecha = new DateTime(2026, 10, 12),
            Concepto = "Pago de servicios públicos",
            Categoria = "SERVICIO",
            NumeroFactura = "B-100",
            NumeroControl = "S/N",
            Monto = 100m
        }, usuario: "TESTER");

        Assert.Equal("Fiscal", gasto.Origen);
        Assert.False(gasto.IsAnulada);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var r = await motor.GenerarAsientoGastoAsync(gasto);

        Assert.True(r.Generada);
        Assert.Equal(100m, r.TotalDebe);
        Assert.Equal(100m, r.TotalHaber);

        var asiento = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == r.AsientoId);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
        // Debe Gastos 5.1.2 | Haber Caja 1.1.1.1.01
        Assert.Equal(2, asiento.Detalles.Count);
        Assert.Equal(gasto.AsientoContableId, r.AsientoId);

        // Idempotencia: segunda contabilización no duplica
        var segundo = await motor.GenerarAsientoGastoAsync(gasto);
        Assert.False(segundo.Generada);
        Assert.Equal(1, await context.AsientosContables.CountAsync());
    }

    [Fact]
    public async Task Gasto_FueraDePeriodoAbierto_SeRechaza()
    {
        await using var context = CrearContexto();
        await SembrarBaseAsync(context); // sólo octubre abierto

        var gastoService = new GastoService(context);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gastoService.CrearGastoAsync(new Gasto
            {
                EmpresaId = 1,
                Fecha = new DateTime(2026, 11, 5),
                Concepto = "Gasto fuera de periodo",
                NumeroFactura = "B-200",
                NumeroControl = "S/N",
                Monto = 10m
            }));

        Assert.Contains("periodo contable ABIERTO", ex.Message);
    }

    [Fact]
    public async Task ObtenerFiltradas_FiltroOrigenSeparaPosDeFiscal()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);

        context.Ventas.Add(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            NumeroFactura = "000-POS",
            Origen = "POS",
            TotalMonedaBase = 50m
        });
        await context.SaveChangesAsync();

        var service = CrearVentaService(context);
        var fiscal = await service.CrearVentaFiscalAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10), // dentro del periodo sembrado (regla «fecha ∈ periodo»)
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });

        var soloPos = (await service.ObtenerFiltradasAsync(empresaId: 1, origen: "POS")).ToList();
        var soloFiscal = (await service.ObtenerFiltradasAsync(empresaId: 1, origen: "Fiscal")).ToList();

        var unicaPos = Assert.Single(soloPos);
        Assert.Equal("POS", unicaPos.Origen);
        var unicaFiscal = Assert.Single(soloFiscal);
        Assert.Equal(fiscal.VentaId, unicaFiscal.VentaId);
    }

    [Fact]
    public async Task VentaFiscal_ConNumeroFacturaManual_RespetaValorYNoAlteraCorrelativoPos()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Test", RIF = "J-10000001-1", TipoPerfil = "ERP_CLINICA" });
        await context.SaveChangesAsync();

        var service = CrearVentaService(context);
        var fiscalManual = await service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 12),
            NumeroFactura = "009500",
            TipoMoneda = "USD",
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });

        Assert.Equal("009500", fiscalManual.NumeroFactura);
        Assert.Equal("Fiscal", fiscalManual.Origen);

        var pos = await service.RegistrarVentaAsync(new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 13),
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });

        Assert.Equal("000001", pos.NumeroFactura);
    }

    [Fact]
    public async Task VentaFiscal_NumeroFacturaDuplicado_RechazaSiActiva_PermiteSiAnteriorAnulada()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);
        var service = CrearVentaService(context);

        var activa = await service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 12),
            NumeroFactura = "FAC-777",
            TipoMoneda = "USD",
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });

        var exDup = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 13),
            NumeroFactura = "fac-777",
            TipoMoneda = "USD",
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        }));
        Assert.Contains("FAC-777", exDup.Message, StringComparison.OrdinalIgnoreCase);

        activa.IsAnulada = true;
        await context.SaveChangesAsync();

        var reemplazo = await service.CrearVentaFiscalAsync(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 14),
            NumeroFactura = "FAC-777",
            TipoMoneda = "USD",
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });
        Assert.Equal("FAC-777", reemplazo.NumeroFactura);
        Assert.False(reemplazo.IsAnulada);
    }

    [Fact]
    public async Task VentasController_NumeroFacturaManual_RespetaRolesYPerfilEmpresa()
    {
        await using var context = CrearContexto();
        var uid = await SembrarBaseAsync(context);
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Demo", RIF = "J-20000001-1", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.AddRange(
            new Usuario { Id = 10, Username = "admin_clinica", PasswordHash = "x", Rol = "AdminEmpresa", Activo = true },
            new Usuario { Id = 11, Username = "contador1", PasswordHash = "x", Rol = "Contador", Activo = true });
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 10, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 11, EmpresaId = 1, RolEnEmpresa = "Contador", Activo = true });
        var ventaPos = new Venta
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 10),
            NumeroFactura = "POS-001",
            Origen = "POS",
            IsAnulada = false
        };
        context.Ventas.Add(ventaPos);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var ventaService = new VentaService(context, new CorrelativoService(context), motor);
        var access = new EmpresaAccessService(context);

        static VentasController BuildController(VentaService vs, TytedContext ctx, MotorAsientosAutomaticos m, EmpresaAccessService acc, int userId, string username, string rol)
        {
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Name, username),
                new Claim(ClaimTypes.Role, rol)
            }, "Test");
            return new VentasController(vs, ctx, m, acc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
                }
            };
        }

        var ctrlAdminClinica = BuildController(ventaService, context, motor, access, 10, "admin_clinica", "AdminEmpresa");
        var resCrearBloq = await ctrlAdminClinica.CrearVentaFiscal(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 11),
            NumeroFactura = "FAC-MANUAL-1",
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });
        Assert.IsType<BadRequestObjectResult>(resCrearBloq);

        var resEditPosBloq = await ctrlAdminClinica.ActualizarFiscalVenta(ventaPos.VentaId, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            NumeroFactura = "POS-EDITADO"
        });
        Assert.IsType<BadRequestObjectResult>(resEditPosBloq.Result);

        var ctrlContador = BuildController(ventaService, context, motor, access, 11, "contador1", "Contador");
        var resCrearOk = await ctrlContador.CrearVentaFiscal(new CrearVentaFiscalDto
        {
            EmpresaId = 1,
            ClienteId = 1,
            FechaVenta = new DateTime(2026, 10, 12),
            NumeroFactura = "FAC-100",
            TasaDeCambio = 1m,
            Detalles = new List<VentaDetalle> { LineaVenta(uid) }
        });
        var okCrear = Assert.IsType<OkObjectResult>(resCrearOk);
        var creada = Assert.IsType<Venta>(okCrear.Value);
        Assert.Equal("FAC-100", creada.NumeroFactura);

        var resEditDup = await ctrlContador.ActualizarFiscalVenta(creada.VentaId, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "01",
            NumeroFactura = "POS-001"
        });
        Assert.IsType<BadRequestObjectResult>(resEditDup.Result);

        var resEditOk = await ctrlContador.ActualizarFiscalVenta(creada.VentaId, new ActualizarDocumentoFiscalDto
        {
            TipoTransaccion = "02",
            NumeroFactura = "FAC-101",
            NumeroControl = "00-00101"
        });
        var okEdit = Assert.IsType<OkObjectResult>(resEditOk.Result);
        var actualizada = Assert.IsType<Venta>(okEdit.Value);
        Assert.Equal("FAC-101", actualizada.NumeroFactura);
        Assert.Equal("02", actualizada.TipoTransaccion);
        Assert.Equal("00-00101", actualizada.NumeroControl);
    }
}