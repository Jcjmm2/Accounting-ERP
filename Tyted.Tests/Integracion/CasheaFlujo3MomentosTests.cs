using System.Security.Claims;
using ClosedXML.Excel;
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

public class CasheaFlujo3MomentosTests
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

    private static async Task<(int BancoId, int OrdenId, Dictionary<string, int> Cuentas)> SembrarEscenarioNov2026Async(
        TytedContext context, decimal t0 = 899.2705m)
    {
        context.Empresa.Add(new Empresa
        {
            Id = 1, RazonSocial = "Clínica Cashea Nov 2026", RIF = "J-10000002-1",
            TipoPerfil = "ERP_CLINICA", TipoContribuyente = "Especial", TasaRetencionIvaDefecto = 75m
        });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdministradorSistema", Activo = true });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 1, Anio = 2026, Mes = 11, TipoPeriodo = "Mensual", Nombre = "Noviembre 2026",
            FechaInicio = new DateTime(2026, 11, 1), FechaFin = new DateTime(2026, 11, 30, 23, 59, 59),
            Estado = "Abierto", Cerrado = false
        });

        var defs = new[]
        {
            ("1.1.1.1.01", "Caja General", "Activo", "D"),
            ("1.1.1.2.01", "Banesco Banco Universal", "Activo", "D"),
            ("1.1.3.01", "Cuentas por Cobrar", "Activo", "D"),
            ("1.1.3.02", "CxC Cashea por Liquidar", "Activo", "D"),
            ("1.1.3.03", "CxC Reintegro Cashea", "Activo", "D"),
            ("1.1.4.03", "Gasto Anticipado Comisiones Cashea", "Activo", "D"),
            ("1.1.4.04", "Gasto Anticipado Factoring Cashea", "Activo", "D"),
            ("1.1.5.02", "IVA Crédito Fiscal", "Activo", "D"),
            ("2.1.1.01", "Proveedores", "Pasivo", "C"),
            ("2.1.1.02", "ISLR Retenido por Pagar", "Pasivo", "C"),
            ("2.1.5.01", "IVA Retenido por Entregar", "Pasivo", "C"),
            ("2.1.5.02", "Provisión Retenciones Cashea por Emitir", "Pasivo", "C"),
            ("4.1.1", "Ingresos Servicios Clínicos", "Ingreso", "C"),
            ("4.2.1.01", "Diferencial Cambiario Favorable", "Ingreso", "C"),
            ("5.1.2", "Gastos Operativos", "Gasto", "D"),
            ("5.1.2.05", "Comisión Tecnológica Cashea", "Gasto", "D"),
            ("5.1.2.06", "Descuento Factoring Casa Bolsa", "Gasto", "D"),
            ("5.1.2.07", "IVA Gasto Exento Cashea", "Gasto", "D"),
            ("5.2.1.01", "Diferencial Cambiario Desfavorable", "Gasto", "D"),
            ("5.2.1.02", "Ajuste por Redondeo", "Gasto", "D"),
            ("5.2.1.03", "CASHEA_DIF_RET_IVA", "Gasto", "D"),
            ("5.2.1.04", "CASHEA_DIF_RET_ISLR", "Gasto", "D"),
            ("5.2.1.05", "CASHEA_DIF_REDONDEO_IVA", "Gasto", "D"),
            ("5.2.1.06", "CASHEA_DIF_CAMBIO_FACTURA", "Gasto", "D")
        };

        var ctas = new Dictionary<string, int>();
        foreach (var (cod, nom, tipo, nat) in defs)
        {
            var c = new CuentaContable
            {
                EmpresaId = 1, CodigoCuenta = cod, NombreCuenta = nom,
                TipoCuenta = tipo, Naturaleza = nat, EsMovimiento = true, Nivel = 5, Activa = true
            };
            context.CuentasContables.Add(c);
            await context.SaveChangesAsync();
            ctas[cod] = c.Id;
        }

        var banco = new CuentaBancaria
        {
            EmpresaId = 1, Banco = "Banesco", NumeroCuenta = "0134-0001-01",
            TipoCuenta = "CORRIENTE", Moneda = "VES", CuentaContableId = ctas["1.1.1.2.01"], Activa = true
        };
        context.CuentasBancarias.Add(banco);
        var cliente = new Cliente { Id = 10, EmpresaId = 1, Nombre = "Paciente Noviembre", Rif = "V-20111222-3", EsPaciente = true };
        context.Clientes.Add(cliente);
        await context.SaveChangesAsync();

        var venta = new Venta
        {
            EmpresaId = 1, ClienteId = cliente.Id, NumeroFactura = "00017001",
            FechaVenta = new DateTime(2026, 11, 5, 10, 0, 0), TasaDeCambio = t0,
            EsVentaCashea = true, NumeroOrdenCashea = "241592285",
            MontoInicialCasheaUSD = 24.00m, MontoFinanciadoCasheaUSD = 36.00m,
            SubtotalMonedaBase = 60.00m, TotalMonedaBase = 60.00m,
            SubtotalMonedaExt = Math.Round(60.00m * t0, 2), TotalMonedaExt = Math.Round(60.00m * t0, 2)
        };
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();

        var cxc = new CuentaPorCobrar
        {
            EmpresaId = 1, VentaId = venta.VentaId, ClienteDeudorId = cliente.Id,
            TipoCartera = "CASHEA", MontoTotalUSD = 36.00m, SaldoPendienteUSD = 36.00m,
            TasaOrigenBCV = t0, FechaEmision = venta.FechaVenta, FechaVencimiento = venta.FechaVenta.AddDays(15),
            Estado = "Pendiente"
        };
        context.CuentasPorCobrar.Add(cxc);
        await context.SaveChangesAsync();

        var orden = new OrdenCashea
        {
            EmpresaId = 1, VentaId = venta.VentaId, CuentaPorCobrarId = cxc.Id,
            NumeroOrdenCashea = "241592285", NumeroFactura = venta.NumeroFactura,
            FechaEmision = venta.FechaVenta, TasaEmisionBCV = t0,
            MontoFacturaUSD = 60.00m, MontoInicialUSD = 24.00m,
            MontoFinanciadoUSD = 36.00m, MontoPendienteUSD = 36.00m,
            Estado = "PENDIENTE_LIQUIDAR"
        };
        context.OrdenesCashea.Add(orden);
        await context.SaveChangesAsync();

        return (banco.Id, orden.Id, ctas);
    }

    private static MemoryStream CrearExcelCasheaNov2026()
    {
        var wb = new XLWorkbook();

        // Hoja 1: Reporte Semanal
        var ws1 = wb.Worksheets.Add("Reporte Semanal");
        ws1.Cell(1, 1).Value = "Período: Del 02/11/2026 Hasta 08/11/2026";
        var rows = new (string Label, decimal Val)[]
        {
            ("Ventas Totales", 60.00m),
            ("Monto Pagado en Caja", 24.00m),
            ("Monto Financiado", 36.00m),
            ("Porcentaje Financiado", 0.60m),
            ("Servicios Prestados", 2.40m),
            ("IVA 16%", 0.38m),
            ("IVA retenido por aliado (75%)", 0.29m),
            ("IVA a pagar a CASHEA", 0.10m),
            ("ISLR retenido por aliado", 0.05m),
            ("Total Servicios Tecnológicos", 2.44m),
            ("Compra de Ordenes del periodo", 1m),
            ("Monto financiado a desembolsar", 36.00m),
            ("Descuento sobre Monto financiado a desembolsar", 1.44m),
            ("Total a desembolsar de ordenes compradas", 34.56m),
            ("AJUSTES PERIODOS ANTERIORES", 0.00m),
            ("CUPONES", 0.00m),
            ("Total a pagar Cashea", 32.12m)
        };
        for (int i = 0; i < rows.Length; i++)
        {
            ws1.Cell(i + 3, 1).Value = rows[i].Label;
            ws1.Cell(i + 3, 2).Value = rows[i].Val;
        }

        // Hoja 2: Servicios Prestados
        var ws2 = wb.Worksheets.Add("Servicios Prestados");
        ws2.Cell(1, 1).Value = "Orden";
        ws2.Cell(1, 2).Value = "Tasa Comision";
        ws2.Cell(2, 1).Value = "241592285";
        ws2.Cell(2, 2).Value = 0.04m;

        // Hoja 3: Órdenes_FCB (3 filas repetidas por cuota para orden 241592285)
        var ws3 = wb.Worksheets.Add("Órdenes_FCB");
        ws3.Cell(1, 1).Value = "Número de orden";
        ws3.Cell(1, 2).Value = "Fecha de Compra";
        ws3.Cell(1, 3).Value = "Cédula de usuario";
        ws3.Cell(1, 4).Value = "Monto total de la orden";
        ws3.Cell(1, 5).Value = "Monto Financiado";
        for (int r = 2; r <= 4; r++)
        {
            ws3.Cell(r, 1).Value = "241592285";
            ws3.Cell(r, 2).Value = "05/11/2026";
            ws3.Cell(r, 3).Value = "V-20111222";
            ws3.Cell(r, 4).Value = 60.00m;
            ws3.Cell(r, 5).Value = 12.00m;
        }

        wb.Worksheets.Add("Ajustes");
        wb.Worksheets.Add("Ordenes Canceladas dentro del p");

        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public async Task Caso6_1_y_6_2_ParserExcelAgrupaCuotasYValidaToleranciaRedondeo()
    {
        await using var context = CrearContexto();
        const decimal t1 = 899.2705m;
        await SembrarEscenarioNov2026Async(context, t1);

        var parser = new CasheaExcelParserService(context);
        using var stream = CrearExcelCasheaNov2026();
        var res = await parser.AnalizarExcelAsync(stream, "Reporte_Factoring Casa de Bolsa_Nov.xlsx", 1, margenDias: 3);

        // 6.1: 3 filas de orden 241592285 -> 1 sola orden agrupada ($60 Total, $24 Inicial 40%, $36 Financiado 60%, 3 cuotas)
        var ord = Assert.Single(res.OrdenesAgrupadas);
        Assert.Equal("241592285", ord.NumeroOrdenCashea);
        Assert.Equal(3, ord.CantidadCuotas);
        Assert.Equal(60.00m, ord.MontoTotalOrdenUSD);
        Assert.Equal(24.00m, ord.MontoInicialUSD);
        Assert.Equal(36.00m, ord.MontoFinanciadoUSD);
        Assert.Equal(40.00m, ord.PorcentajeInicial);
        Assert.Equal(60.00m, ord.PorcentajeFinanciado);

        // 6.2: Tolerancia Excel ignorando "IVA a pagar = 0.10", neto = 32.12
        Assert.True(res.CuadreServiciosTecnologicosOk);
        Assert.Equal(0.00m, res.DiferenciaCuadreServiciosUSD);
        Assert.Equal(32.12m, res.TotalAPagarCasheaNetoUSD);
        Assert.True(res.RetencionesYaDescontadasPorCashea);
        Assert.Single(res.CandidatosErp);
    }

    [Fact]
    public async Task Caso6_3_y_6_4_y_6_5_Flujo3Momentos_CuadreExactoYUmbral409()
    {
        await using var context = CrearContexto();
        const decimal t1 = 899.2705m;
        var (bancoId, ordenId, ctas) = await SembrarEscenarioNov2026Async(context, t1);

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var cashea = new CasheaService(context, motor, bancos);
        var controller = new CasheaController(context, new EmpresaAccessService(context), cashea, new CasheaExcelParserService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // ---------------------------------------------------------------------
        // 6.3 MOMENTO 1 (ANTICIPADO_BRUTO, sin factura fiscal ni cert. bursátil)
        // ---------------------------------------------------------------------
        var lote = await cashea.LiquidarLoteSemanalAsync(1, new LiquidarLoteCasheaDto
        {
            EmpresaId = 1,
            NumeroLote = "CASHEA-NOV-01",
            FechaInicioPeriodo = new DateTime(2026, 11, 2),
            FechaFinPeriodo = new DateTime(2026, 11, 8),
            FechaLiquidacion = new DateTime(2026, 11, 10),
            TasaLiquidacionBCV = t1,
            CuentaBancariaId = bancoId,
            ReferenciaBancaria = "TRF-NOV-3212",
            TieneFacturaFiscal = false,
            TieneCertificadoBursatil = false,
            MontoBrutoFinanciadoExcelUSD = 36.00m,
            MontoComisionTecExcelUSD = 2.40m,
            MontoIvaExcelUSD = 0.38m,
            MontoRetIvaExcelUSD = 0.29m,
            MontoRetIslrExcelUSD = 0.05m,
            MontoFactoringExcelUSD = 1.44m,
            MontoNetoBancarioExcelUSD = 32.12m,
            CompensacionDescontoRetenciones = true,
            OrdenIds = new List<int> { ordenId }
        }, 1);

        Assert.Equal("LIQUIDADO_PENDIENTE_FISCAL", lote.Estado);
        Assert.Equal(28884.57m, lote.MontoNetoBancarioBs);
        Assert.Equal(2499.97m, lote.MontoAnticipoComisionBs);
        Assert.Equal(1294.95m, lote.MontoAnticipoFactoringBs);
        Assert.Equal(260.79m, lote.MontoPasivoProvRetIvaBs);
        Assert.Equal(44.96m, lote.MontoPasivoProvRetIslrBs);

        var asientoM1 = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == lote.AsientoCompuestoId);
        Assert.Equal(32679.49m, asientoM1.Detalles.Sum(d => d.Debe));
        Assert.Equal(32679.49m, asientoM1.Detalles.Sum(d => d.Haber));

        // ---------------------------------------------------------------------
        // 6.5 STRESS TEST MOMENTO 2B (T2 = 938,40 -> dif 102,99 Bs > 1% => 409)
        // ---------------------------------------------------------------------
        var res409 = await controller.CerrarFacturaFiscal(lote.Id, new CerrarFacturaFiscalCasheaDto
        {
            EmpresaId = 1,
            NumeroFacturaCashea = "FAC-CASHEA-938",
            NumeroControlCashea = "SNAT/2024/000999",
            FechaFacturaCashea = new DateTime(2026, 11, 20),
            TasaFacturaCasheaBCV = 938.40m,
            BaseImponibleFacturaBs = 2252.16m,
            IvaFacturaBs = 360.35m,
            RetencionIvaSeniatBs = 270.26m,
            RetencionIslrSeniatBs = 45.04m,
            ConfirmarDiferenciaSuperiorUmbral = false
        });
        var conflictObj = Assert.IsType<ConflictObjectResult>(res409);
        var conflict = Assert.IsType<CerrarFacturaFiscalConflictDto>(conflictObj.Value);
        Assert.True(conflict.RequiereConfirmacionContador);
        Assert.Equal(102.99m, conflict.DiferenciaNetaBs);
        Assert.Equal(3.94m, conflict.DiferenciaPorcentaje);
        Assert.Equal(0.11m, conflict.DiferenciaUSD);
        Assert.True(conflict.ExcedePorcentaje);
        Assert.False(conflict.ExcedeMontoUSD);

        // ---------------------------------------------------------------------
        // 6.4 MOMENTO 2A (misma tasa 899,2705 -> dif 7,19 Bs <= 25,04 y <= $0,50)
        // ---------------------------------------------------------------------
        var resOkM2 = await controller.CerrarFacturaFiscal(lote.Id, new CerrarFacturaFiscalCasheaDto
        {
            EmpresaId = 1,
            NumeroFacturaCashea = "FAC-CASHEA-899",
            NumeroControlCashea = "SNAT/2024/000102",
            FechaFacturaCashea = new DateTime(2026, 11, 12),
            TasaFacturaCasheaBCV = t1,
            BaseImponibleFacturaBs = 2158.25m,
            IvaFacturaBs = 345.32m,
            RetencionIvaSeniatBs = 258.99m,
            RetencionIslrSeniatBs = 43.17m,
            ConfirmarDiferenciaSuperiorUmbral = false
        });
        var okM2 = Assert.IsType<OkObjectResult>(resOkM2);
        var loteM2 = Assert.IsType<LoteLiquidacionCashea>(okM2.Value);
        Assert.True(loteM2.TieneFacturaFiscal);
        Assert.Equal("LIQUIDADO_PENDIENTE_FISCAL", loteM2.Estado); // Falta cert. bursátil

        var asientoM2 = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == loteM2.AsientoCierreFiscalId);
        Assert.Equal(2809.32m, asientoM2.Detalles.Sum(d => d.Debe));
        Assert.Equal(2809.32m, asientoM2.Detalles.Sum(d => d.Haber));

        // Verifica las 3 diferencias exactas en CasheaLotesDiferencias
        var difs = await context.CasheaLotesDiferencias.Where(d => d.CasheaLoteId == loteM2.Id).ToListAsync();
        Assert.Equal(3.60m, difs.Single(d => d.ConceptoCodigo == "CASHEA_DIF_REDONDEO_IVA").MontoBs);
        Assert.Equal(1.80m, difs.Single(d => d.ConceptoCodigo == "CASHEA_DIF_RET_IVA").MontoBs);
        Assert.Equal(1.79m, difs.Single(d => d.ConceptoCodigo == "CASHEA_DIF_RET_ISLR").MontoBs);
        Assert.All(difs, d => Assert.Equal("HABER", d.Naturaleza));

        // ---------------------------------------------------------------------
        // MOMENTO 2B: Cierre del Certificado Bursátil -> CERRADO_FISCAL
        // ---------------------------------------------------------------------
        var resCert = await controller.CerrarFactoring(lote.Id, new CerrarFactoringCasheaDto
        {
            EmpresaId = 1,
            SoporteCasaBolsa = "CB-NOV-2026-01",
            FechaCertificadoBursatil = new DateTime(2026, 11, 15)
        });
        var okCert = Assert.IsType<OkObjectResult>(resCert);
        var loteFinal = Assert.IsType<LoteLiquidacionCashea>(okCert.Value);
        Assert.True(loteFinal.TieneCertificadoBursatil);
        Assert.Equal("CERRADO_FISCAL", loteFinal.Estado);
        var asientoFact = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == loteFinal.AsientoFactoringId);
        Assert.Equal(1294.95m, asientoFact.Detalles.Sum(d => d.Debe));
        Assert.Equal(1294.95m, asientoFact.Detalles.Sum(d => d.Haber));
    }
}
