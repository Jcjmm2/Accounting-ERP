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

public class RetencionIvaRecibidaYLibroVentasTests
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
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(ClaimTypes.Role, "AdministradorSistema")
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<(Empresa empresa, Cliente cliente, CuentaBancaria banco, int ctaBancoContableId, int ctaIvaRetClientesId, int ctaCxcId)> SembrarBaseAsync(
        TytedContext context, string tipoPerfil = "CONTABLE")
    {
        var empresa = new Empresa
        {
            RazonSocial = "Empresa Prueba C.A.",
            RIF = "J-99999999-0",
            TipoContribuyente = "Especial",
            TipoPerfil = tipoPerfil
        };
        context.Empresa.Add(empresa);
        await context.SaveChangesAsync();

        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = empresa.Id, RolEnEmpresa = "AdministradorSistema", Activo = true });

        context.PeriodosContables.AddRange(
            new PeriodoContable
            {
                EmpresaId = empresa.Id,
                Anio = 2026,
                Mes = 9,
                TipoPeriodo = "Mensual",
                Nombre = "Septiembre 2026",
                FechaInicio = new DateTime(2026, 9, 1),
                FechaFin = new DateTime(2026, 9, 30, 23, 59, 59),
                Estado = "Abierto",
                Cerrado = false
            },
            new PeriodoContable
            {
                EmpresaId = empresa.Id,
                Anio = 2026,
                Mes = 10,
                TipoPeriodo = "Mensual",
                Nombre = "Octubre 2026",
                FechaInicio = new DateTime(2026, 10, 1),
                FechaFin = new DateTime(2026, 10, 31, 23, 59, 59),
                Estado = "Abierto",
                Cerrado = false
            });

        var ctaCaja = new CuentaContable { EmpresaId = empresa.Id, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja General", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true };
        var ctaBanco = new CuentaContable { EmpresaId = empresa.Id, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "Banco Mercantil", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true };
        var ctaCxc = new CuentaContable { EmpresaId = empresa.Id, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true };
        var ctaIvaRet = new CuentaContable { EmpresaId = empresa.Id, CodigoCuenta = "1.1.5.99", NombreCuenta = "IVA Retenido Clientes Custom", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true };
        context.CuentasContables.AddRange(ctaCaja, ctaBanco, ctaCxc, ctaIvaRet);
        await context.SaveChangesAsync();

        // Concepto Operacional SISTEMA configurable: apunta IVA_RETENIDO_CLIENTES a 1.1.5.99
        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { EmpresaId = empresa.Id, NombreConcepto = "IVA_RETENIDO_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.99" },
            new ConceptoOperacional { EmpresaId = empresa.Id, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01" },
            new ConceptoOperacional { EmpresaId = empresa.Id, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01" });

        var cliente = new Cliente
        {
            EmpresaId = empresa.Id,
            Rif = "J-30123456-7",
            Nombre = "SEGUROS CARACAS C.A.",
            PermitirCredito = true
        };
        context.Clientes.Add(cliente);

        var banco = new CuentaBancaria
        {
            EmpresaId = empresa.Id,
            Banco = "Mercantil",
            NumeroCuenta = "0105-0001-1234567890",
            TipoCuenta = "CORRIENTE",
            Moneda = "VES",
            CuentaContableId = ctaBanco.Id,
            Activa = true
        };
        context.CuentasBancarias.Add(banco);
        await context.SaveChangesAsync();

        return (empresa, cliente, banco, ctaBanco.Id, ctaIvaRet.Id, ctaCxc.Id);
    }

    [Fact]
    public async Task Contable_RegistraYContabilizaConConceptoOperacional_Idempotente()
    {
        await using var context = CrearContexto();
        var (empresa, cliente, _, _, ctaIvaRetId, ctaCxcId) = await SembrarBaseAsync(context, "CONTABLE");

        var venta = new Venta
        {
            EmpresaId = empresa.Id,
            ClienteId = cliente.Id,
            FechaVenta = new DateTime(2026, 10, 5),
            NumeroFactura = "00001001",
            NumeroControl = "00-001001",
            TipoTransaccion = "01",
            Origen = "Fiscal",
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 5000m,
            IvaMonedaExt = 800m,
            TotalMonedaExt = 5800m
        };
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var service = new RetencionIvaRecibidaService(context, motor);

        var (retencion, asiento) = await service.CrearAsync(new CrearRetencionIvaRecibidaDto
        {
            EmpresaId = empresa.Id,
            ClienteId = cliente.Id,
            NumeroComprobante = "20261000000001",
            FechaComprobante = new DateTime(2026, 10, 6),
            FechaRecepcion = new DateTime(2026, 10, 8),
            PorcentajeRetencion = 75,
            CuentaContrapartidaClave = "CXC_CLIENTES",
            ContabilizarAuto = true,
            Detalles = new List<CrearRetencionIvaRecibidaDetalleDto>
            {
                new()
                {
                    VentaId = venta.VentaId,
                    NumeroFacturaAfectada = venta.NumeroFactura,
                    FechaFacturaAfectada = venta.FechaVenta,
                    BaseImponibleBs = 5000m,
                    IvaFacturaBs = 800m,
                    IvaRetenidoBs = 600m
                }
            }
        }, "contador", 1);

        Assert.Equal("01", retencion.TipoTransaccion);
        Assert.Equal(600m, retencion.MontoTotalRetenidoBs);
        Assert.NotNull(asiento);
        Assert.True(asiento!.Generada);
        Assert.Equal(600m, asiento.TotalDebe);
        Assert.Equal(600m, asiento.TotalHaber);
        Assert.Equal(asiento.AsientoId, retencion.AsientoContableId);

        var detallesAsiento = await context.AsientosDetalles
            .Where(d => d.AsientoContableId == asiento.AsientoId)
            .ToListAsync();
        Assert.Equal(600m, detallesAsiento.Single(d => d.CuentaContableId == ctaIvaRetId).Debe);
        Assert.Equal(600m, detallesAsiento.Single(d => d.CuentaContableId == ctaCxcId).Haber);

        // Segunda llamada idempotente no duplica el asiento
        var segundo = await service.ContabilizarAsync(retencion.Id, "CXC_CLIENTES", 1);
        Assert.False(segundo.Generada);
        Assert.Equal(asiento.AsientoId, segundo.AsientoId);
    }

    [Fact]
    public async Task ErpClinica_AbonarCxcConRetencionIva_RebajaSaldoYCuadraAsiento()
    {
        await using var context = CrearContexto();
        var (empresa, cliente, banco, ctaBancoId, ctaIvaRetId, ctaCxcId) = await SembrarBaseAsync(context, "ERP_CLINICA");

        // Factura de $100 Base + $16 IVA = $116 Total a tasa 50 Bs/$ (IVA = 800 Bs, Ret 75% = 600 Bs = $12)
        var venta = new Venta
        {
            EmpresaId = empresa.Id,
            ClienteId = cliente.Id,
            FechaVenta = new DateTime(2026, 10, 10),
            NumeroFactura = "00002050",
            NumeroControl = "00-002050",
            Origen = "POS",
            EsCredito = true,
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 100m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 116m,
            SubtotalMonedaExt = 5000m,
            IvaMonedaExt = 800m,
            TotalMonedaExt = 5800m
        };
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();

        var cxc = new CuentaPorCobrar
        {
            EmpresaId = empresa.Id,
            VentaId = venta.VentaId,
            ClienteDeudorId = cliente.Id,
            MontoTotalUSD = 116m,
            SaldoPendienteUSD = 116m,
            Estado = "Pendiente",
            TipoCartera = "PACIENTE",
            FechaEmision = new DateTime(2026, 10, 10),
            FechaVencimiento = new DateTime(2026, 10, 25),
            TasaOrigenBCV = 50m
        };
        context.CuentasPorCobrar.Add(cxc);
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancosService = new BancosService(context);
        var pagos = new PagosController(context, motor, new EmpresaAccessService(context), bancosService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // Cliente paga $104 en Banco (5200 Bs) + entrega retención 75% de 800 Bs = 600 Bs ($12) => Total $116
        var resultado = await pagos.AbonarCXC(new RegistrarAbonoDto
        {
            IdCuenta = cxc.Id,
            MontoAbonadoMonedaBase = 104m,
            MetodoPago = "Transferencia",
            CuentaBancariaId = banco.Id,
            Referencia = "REF-998877",
            TasaDeCambio = 50m,
            TieneRetencionIva = true,
            NumeroComprobanteRetencion = "20261000000099",
            FechaComprobanteRetencion = new DateTime(2026, 10, 12),
            FechaRecepcionRetencion = new DateTime(2026, 10, 15),
            PorcentajeRetencionIva = 75,
            MontoRetencionIvaBs = 600m
        }, empresaId: empresa.Id);

        Assert.IsType<OkObjectResult>(resultado);

        var cxcDb = await context.CuentasPorCobrar.FindAsync(cxc.Id);
        Assert.NotNull(cxcDb);
        Assert.Equal(0m, cxcDb!.SaldoPendienteUSD);
        Assert.Equal("Pagada", cxcDb.Estado);

        var retDb = await context.RetencionesIvaRecibidas.Include(r => r.Detalles)
            .SingleAsync(r => r.EmpresaId == empresa.Id);
        Assert.Equal("20261000000099", retDb.NumeroComprobante);
        Assert.Equal(600m, retDb.MontoTotalRetenidoBs);
        Assert.NotNull(retDb.AbonoCxcId);
        Assert.NotNull(retDb.AsientoContableId);
        Assert.Single(retDb.Detalles);
        Assert.Equal(venta.VentaId, retDb.Detalles[0].VentaId);

        // Verifica cuadre compuesto: Debe Banco (5200) + Debe IVA Retenido (600) == Haber CXC (5800)
        var asientoDetalles = await context.AsientosDetalles
            .Where(d => d.AsientoContableId == retDb.AsientoContableId!.Value)
            .ToListAsync();
        Assert.Equal(5200m, asientoDetalles.Single(d => d.CuentaContableId == ctaBancoId).Debe);
        Assert.Equal(600m, asientoDetalles.Single(d => d.CuentaContableId == ctaIvaRetId).Debe);
        Assert.Equal(5800m, asientoDetalles.Single(d => d.CuentaContableId == ctaCxcId).Haber);
        Assert.Equal(asientoDetalles.Sum(d => d.Debe), asientoDetalles.Sum(d => d.Haber));

        // Movimiento bancario debe registrarse SOLO por los 5200 Bs netos recibidos
        var movBanco = await context.MovimientosBancarios.SingleAsync(m => m.EmpresaId == empresa.Id);
        Assert.Equal(5200m, movBanco.MontoBs);
        Assert.Equal("REF-998877", movBanco.Referencia);
    }

    [Fact]
    public async Task LibroVentas_SeparaFilasRetencionYPeriodoActualVsAnterior()
    {
        await using var context = CrearContexto();
        var (empresa, cliente, _, _, _, _) = await SembrarBaseAsync(context, "CONTABLE");

        // Factura de SEPTIEMBRE 2026 (período anterior) y Factura de OCTUBRE 2026 (período actual)
        var vSept = new Venta
        {
            EmpresaId = empresa.Id,
            ClienteId = cliente.Id,
            FechaVenta = new DateTime(2026, 9, 25),
            NumeroFactura = "00000900",
            NumeroControl = "00-000900",
            TipoTransaccion = "01",
            SubtotalMonedaExt = 1000m,
            IvaMonedaExt = 160m,
            TotalMonedaExt = 1160m
        };
        var vOct = new Venta
        {
            EmpresaId = empresa.Id,
            ClienteId = cliente.Id,
            FechaVenta = new DateTime(2026, 10, 4),
            NumeroFactura = "00001010",
            NumeroControl = "00-001010",
            TipoTransaccion = "01",
            SubtotalMonedaExt = 2000m,
            IvaMonedaExt = 320m,
            TotalMonedaExt = 2320m
        };
        context.Ventas.AddRange(vSept, vOct);
        await context.SaveChangesAsync();

        // Retención recibida en OCTUBRE que afecta la factura de SEPTIEMBRE (período anterior) y la de OCTUBRE (mismo período)
        context.RetencionesIvaRecibidas.Add(new RetencionIvaRecibida
        {
            EmpresaId = empresa.Id,
            ClienteId = cliente.Id,
            NumeroComprobante = "20261000000500",
            TipoTransaccion = "01",
            FechaComprobante = new DateTime(2026, 10, 4),
            FechaRecepcion = new DateTime(2026, 10, 4),
            PorcentajeRetencion = 75,
            MontoTotalRetenidoBs = 360m,
            Estado = "Vigente",
            Detalles = new List<RetencionIvaRecibidaDetalle>
            {
                new()
                {
                    VentaId = vSept.VentaId,
                    NumeroFacturaAfectada = vSept.NumeroFactura,
                    FechaFacturaAfectada = vSept.FechaVenta,
                    BaseImponibleBs = 1000m,
                    IvaFacturaBs = 160m,
                    IvaRetenidoBs = 120m
                },
                new()
                {
                    VentaId = vOct.VentaId,
                    NumeroFacturaAfectada = vOct.NumeroFactura,
                    FechaFacturaAfectada = vOct.FechaVenta,
                    BaseImponibleBs = 2000m,
                    IvaFacturaBs = 320m,
                    IvaRetenidoBs = 240m
                }
            }
        });
        await context.SaveChangesAsync();

        var libroService = new LibroVentasService(context);
        var libro = await libroService.GenerarLibroVentasAsync(
            empresa.Id, new DateTime(2026, 10, 1), new DateTime(2026, 10, 31));

        // En octubre debe salir: 1 factura (vOct) + 2 filas independientes de retención = 3 filas
        Assert.Equal(3, libro.Filas.Count);

        // El 04/10 primero sale la factura emitida (vOct) y luego las retenciones del mismo día
        Assert.Equal("VENTA", libro.Filas[0].OrigenTipo);
        Assert.Equal("00001010", libro.Filas[0].NumeroFactura);
        Assert.Equal(0m, libro.Filas[0].IvaRetenido);
        Assert.Equal(string.Empty, libro.Filas[0].NumeroComprobanteRetencion);
        Assert.Equal(320m, libro.Filas[0].DebitoFiscalContribuyente);

        var filasRet = libro.Filas.Where(f => f.OrigenTipo == "RETENCION").ToList();
        Assert.Equal(2, filasRet.Count);
        Assert.All(filasRet, r =>
        {
            Assert.Equal("01", r.TipoDocumento);
            Assert.Equal(string.Empty, r.NumeroFactura);
            Assert.Equal(string.Empty, r.NumeroControl);
            Assert.Equal("20261000000500", r.NumeroComprobanteRetencion);
            Assert.Equal(0m, r.TotalVentasConIva);
            Assert.Equal(0m, r.BaseImponibleContribuyente);
            Assert.Equal(0m, r.DebitoFiscalContribuyente);
        });

        var retSept = filasRet.Single(r => r.NumeroFacturaAfectada == "00000900");
        var retOct = filasRet.Single(r => r.NumeroFacturaAfectada == "00001010");
        Assert.True(retSept.EsPeriodoAnterior);
        Assert.Equal(120m, retSept.IvaRetenido);
        Assert.False(retOct.EsPeriodoAnterior);
        Assert.Equal(240m, retOct.IvaRetenido);

        // Resumen Forma 30 exacto sin duplicar ventas/débitos
        Assert.Equal(320m, libro.Resumen.TotalDebitoFiscalPeriodo);
        Assert.Equal(240m, libro.Resumen.IvaRetenidoPeriodoActual);
        Assert.Equal(120m, libro.Resumen.IvaRetenidoPeriodosAnteriores);
        Assert.Equal(360m, libro.Resumen.TotalRetencionesIvaPeriodo);
    }
}
