using System.IO.Compression;
using System.Security.Claims;
using System.Xml.Linq;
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

public class CasheaMomento1Tests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static async Task<(int BancoId, Dictionary<string, int> Cuentas, int Plan4Id, int Plan5Id)> SembrarClinicaAsync(
        TytedContext context)
    {
        context.Empresa.Add(new Empresa
        {
            Id = 6,
            RazonSocial = "Clínica Cácer C.A.",
            RIF = "J-40000006-1",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = "Especial",
            TasaRetencionIvaDefecto = 75m
        });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 6, RolEnEmpresa = "AdministradorSistema", Activo = true });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 6,
            Anio = 2026,
            Mes = 11,
            TipoPeriodo = "Mensual",
            Nombre = "Noviembre 2026",
            FechaInicio = new DateTime(2026, 11, 1),
            FechaFin = new DateTime(2026, 11, 30, 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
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
        context.Clientes.Add(new Cliente { Id = 10, EmpresaId = 6, Nombre = "Paciente Prueba", Rif = "V-20111222-3", EsPaciente = true });
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var cashea = new CasheaService(context, motor, new BancosService(context));
        await cashea.EnsureConfigAsync(6);
        var plan4 = await context.PlanesCashea.FirstAsync(p => p.EmpresaId == 6 && p.PorcentajeComisionTec == 4m);
        var plan5 = await context.PlanesCashea.FirstAsync(p => p.EmpresaId == 6 && p.PorcentajeComisionTec == 5m);
        return (banco.Id, ctas, plan4.Id, plan5.Id);
    }

    private static async Task<OrdenCashea> CrearOrdenAsync(
        TytedContext context,
        int planId,
        string numeroOrden,
        string numeroFactura,
        decimal totalUsd,
        decimal inicialUsd,
        decimal financiadoUsd,
        decimal t0,
        DateTime fecha)
    {
        var venta = new Venta
        {
            EmpresaId = 6,
            ClienteId = 10,
            NumeroFactura = numeroFactura,
            FechaVenta = fecha,
            TasaDeCambio = t0,
            EsVentaCashea = true,
            NumeroOrdenCashea = numeroOrden,
            MontoInicialCasheaUSD = inicialUsd,
            MontoFinanciadoCasheaUSD = financiadoUsd,
            SubtotalMonedaBase = totalUsd,
            TotalMonedaBase = totalUsd,
            SubtotalMonedaExt = Math.Round(totalUsd * t0, 2),
            TotalMonedaExt = Math.Round(totalUsd * t0, 2)
        };
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();

        var cxc = new CuentaPorCobrar
        {
            EmpresaId = 6,
            VentaId = venta.VentaId,
            ClienteDeudorId = 10,
            TipoCartera = "CASHEA",
            MontoTotalUSD = financiadoUsd,
            SaldoPendienteUSD = financiadoUsd,
            TasaOrigenBCV = t0,
            FechaEmision = fecha,
            FechaVencimiento = fecha.AddDays(15),
            Estado = "Pendiente"
        };
        context.CuentasPorCobrar.Add(cxc);
        await context.SaveChangesAsync();

        var orden = new OrdenCashea
        {
            EmpresaId = 6,
            VentaId = venta.VentaId,
            CuentaPorCobrarId = cxc.Id,
            PlanCasheaId = planId,
            NumeroOrdenCashea = numeroOrden,
            NumeroFactura = numeroFactura,
            FechaEmision = fecha,
            TasaEmisionBCV = t0,
            MontoFacturaUSD = totalUsd,
            MontoInicialUSD = inicialUsd,
            MontoFinanciadoUSD = financiadoUsd,
            MontoPendienteUSD = financiadoUsd,
            Estado = "PENDIENTE_LIQUIDAR"
        };
        context.OrdenesCashea.Add(orden);
        await context.SaveChangesAsync();
        return orden;
    }

    [Fact]
    public async Task Caso1_Orden60_SinFacturaNiCertificado_T1_940_7704_DebitaAnticipoFactoringYCuadraEnCero()
    {
        await using var context = CrearContexto();
        const decimal t0 = 940.7704m;
        const decimal t1 = 940.7704m;
        var (bancoId, ctas, plan4Id, _) = await SembrarClinicaAsync(context);
        var orden = await CrearOrdenAsync(
            context, plan4Id, "ORD-60-BUG", "00018001",
            totalUsd: 100.00m, inicialUsd: 40.00m, financiadoUsd: 60.00m,
            t0: t0, fecha: new DateTime(2026, 11, 20));

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var cashea = new CasheaService(context, motor, new BancosService(context));

        // Simula además el caso donde el frontend antes enviaba MontoFactoringExcelUSD = 0:
        // el backend no debe omitir el factoring (4% de $60 = $2.40 -> 2.257,85 Bs)
        var lote = await cashea.LiquidarLoteSemanalAsync(6, new LiquidarLoteCasheaDto
        {
            EmpresaId = 6,
            NumeroLote = "CASHEA-BUG-60",
            FechaLiquidacion = new DateTime(2026, 11, 25),
            TasaLiquidacionBCV = t1,
            CuentaBancariaId = bancoId,
            ReferenciaBancaria = "TRF-60",
            TieneFacturaFiscal = false,
            TieneCertificadoBursatil = false,
            MontoFactoringExcelUSD = 0m,
            CompensacionDescontoRetenciones = false,
            OrdenIds = new List<int> { orden.Id }
        }, 1);

        Assert.Equal("LIQUIDADO_PENDIENTE_FISCAL", lote.Estado);
        Assert.Equal(2.40m, lote.MontoDescuentoFactoringUSD);
        Assert.Equal(2257.85m, lote.MontoAnticipoFactoringBs);
        Assert.Equal(52.96m, lote.MontoNetoBancarioUSD);

        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == lote.AsientoCompuestoId);

        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == ctas["1.1.4.04"] && d.Debe == 2257.85m);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
    }

    private static MemoryStream CrearExcelClinicaCacer112026()
    {
        var wb = new XLWorkbook();

        // Hoja 1: Reporte Semanal (etiquetas en Columna B, montos en Columna D)
        var ws1 = wb.Worksheets.Add("Reporte Semanal");
        ws1.Cell(1, 2).Value = "Período: Del 16/11/2026 Hasta 22/11/2026";
        var rows = new (string Label, decimal Val)[]
        {
            ("Ventas Totales", 775.74m),
            ("Monto Pagado en Caja", 71.00m),
            ("Monto Financiado", 704.74m),
            ("Porcentaje Financiado", 0.9085m),
            ("Servicios Prestados", 38.79m),
            ("(+) IVA 16%", 6.21m),
            ("(-) IVA retenido por aliado", 4.66m),
            ("(-) ISLR retenido por aliado", 0.78m),
            ("Total Servicios Tecnológicos", 39.56m),
            ("Compra de Ordenes del periodo", 704.74m),
            ("Monto financiado a desembolsar", 498.86m),
            ("(-) Descuento sobre Monto financiado a desembolsar", 19.95m),
            ("Total a desembolsar de ordenes compradas", 478.91m),
            ("Total a pagar Cashea", 439.35m)
        };
        for (int i = 0; i < rows.Length; i++)
        {
            ws1.Cell(i + 3, 2).Value = rows[i].Label;
            ws1.Cell(i + 3, 4).Value = rows[i].Val;
        }

        // Hoja 2: Servicios Prestados
        var ws2 = wb.Worksheets.Add("Servicios Prestados");
        ws2.Cell(1, 1).Value = "Orden";
        ws2.Cell(1, 2).Value = "Tasa Comision";
        ws2.Cell(2, 1).Value = "249507933";
        ws2.Cell(2, 2).Value = 0.05m;

        // Hoja 3: Órdenes_FCB (3 órdenes de 3 cuotas sumando $293.00 + orden 249507933 de 6 cuotas por $411.74)
        var ws3 = wb.Worksheets.Add("Órdenes_FCB");
        ws3.Cell(1, 1).Value = "Número de orden";
        ws3.Cell(1, 2).Value = "Fecha de Compra";
        ws3.Cell(1, 3).Value = "Cédula de usuario";
        ws3.Cell(1, 4).Value = "Monto total de la orden";
        ws3.Cell(1, 5).Value = "Monto Financiado";

        int r = 2;
        void AgregarCuotas(string ord, decimal total, decimal financiadoTotal, int cuotas)
        {
            var cuota = Math.Round(financiadoTotal / cuotas, 2);
            var acum = 0m;
            for (int c = 1; c <= cuotas; c++)
            {
                var valCuota = c == cuotas ? financiadoTotal - acum : cuota;
                acum += valCuota;
                ws3.Cell(r, 1).Value = ord;
                ws3.Cell(r, 2).Value = "18/11/2026";
                ws3.Cell(r, 3).Value = "V-15000001";
                ws3.Cell(r, 4).Value = total;
                ws3.Cell(r, 5).Value = valCuota;
                r++;
            }
        }

        AgregarCuotas("249501001", 120.00m, 100.00m, 3);
        AgregarCuotas("249501002", 113.00m, 93.00m, 3);
        AgregarCuotas("249501003", 122.74m, 100.00m, 3);
        AgregarCuotas("249507933", 420.00m, 411.74m, 6);

        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public async Task Caso2_Excel112026_ParserYLiquidacionParcialCuota6_Cuadra50430YDeja20588EnCxC()
    {
        await using var context = CrearContexto();
        const decimal t1 = 1.0000m; // Tasa unitaria para validar cuadre exacto a $504.30 (= 504.30 Bs.)
        var (bancoId, ctas, _, plan5Id) = await SembrarClinicaAsync(context);

        var f = new DateTime(2026, 11, 18);
        var o1 = await CrearOrdenAsync(context, plan5Id, "249501001", "FAC-101", 120.00m, 20.00m, 100.00m, t1, f);
        var o2 = await CrearOrdenAsync(context, plan5Id, "249501002", "FAC-102", 113.00m, 20.00m, 93.00m, t1, f);
        var o3 = await CrearOrdenAsync(context, plan5Id, "249501003", "FAC-103", 122.74m, 22.74m, 100.00m, t1, f);
        var o6 = await CrearOrdenAsync(context, plan5Id, "249507933", "FAC-104", 420.00m, 8.26m, 411.74m, t1, f);

        // 1. Verificar Parser
        var parser = new CasheaExcelParserService(context);
        using var stream = CrearExcelClinicaCacer112026();
        var analisis = await parser.AnalizarExcelAsync(stream, "Reporte_Factoring Casa de Bolsa_112026.xlsx", 6);

        Assert.Equal(775.74m, analisis.VentasTotalesUSD);
        Assert.Equal(704.74m, analisis.MontoFinanciadoUSD);
        Assert.Equal(498.86m, analisis.MontoFinanciadoADesembolsarUSD);
        Assert.Equal(205.88m, analisis.MontoFinanciadoDiferidoUSD);
        Assert.Equal(38.79m, analisis.ServiciosPrestadosUSD);
        Assert.Equal(6.21m, analisis.Iva16USD);
        Assert.Equal(4.66m, analisis.IvaRetenidoAliadoUSD);
        Assert.Equal(0.78m, analisis.IslrRetenidoAliadoUSD);
        Assert.Equal(19.95m, analisis.DescuentoFactoringUSD);
        Assert.Equal(439.35m, analisis.TotalAPagarCasheaNetoUSD);
        Assert.Equal(5.00m, analisis.TasaComisionEfectivaPct);
        Assert.Equal(4.00m, analisis.TasaFactoringEfectivaPct);
        Assert.True(analisis.PlanCoincide);

        var ord6Excel = analisis.OrdenesAgrupadas.Single(x => x.NumeroOrdenCashea == "249507933");
        Assert.Equal(6, ord6Excel.CantidadCuotas);
        Assert.True(ord6Excel.EsDesembolsoParcial);

        // 2. Ejecutar Liquidación Momento 1 con desembolso parcial ($498.86 de $704.74)
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var cashea = new CasheaService(context, motor, new BancosService(context));

        var lote = await cashea.LiquidarLoteSemanalAsync(6, new LiquidarLoteCasheaDto
        {
            EmpresaId = 6,
            NumeroLote = "CASHEA-112026",
            FechaLiquidacion = new DateTime(2026, 11, 24),
            TasaLiquidacionBCV = t1,
            CuentaBancariaId = bancoId,
            ReferenciaBancaria = "TRF-112026",
            TieneFacturaFiscal = false,
            TieneCertificadoBursatil = false,
            MontoBrutoFinanciadoExcelUSD = analisis.MontoFinanciadoUSD,
            MontoFinanciadoADesembolsarExcelUSD = analisis.MontoFinanciadoADesembolsarUSD,
            MontoComisionTecExcelUSD = analisis.ServiciosPrestadosUSD,
            MontoIvaExcelUSD = analisis.Iva16USD,
            MontoRetIvaExcelUSD = analisis.IvaRetenidoAliadoUSD,
            MontoRetIslrExcelUSD = analisis.IslrRetenidoAliadoUSD,
            MontoFactoringExcelUSD = analisis.DescuentoFactoringUSD,
            MontoNetoBancarioExcelUSD = analisis.TotalAPagarCasheaNetoUSD,
            CompensacionDescontoRetenciones = analisis.RetencionesYaDescontadasPorCashea,
            OrdenIds = new List<int> { o1.Id, o2.Id, o3.Id, o6.Id },
            Lineas = new List<OverrideLineaLoteCasheaDto>
            {
                new() { OrdenCasheaId = o1.Id, CantidadCuotas = 3 },
                new() { OrdenCasheaId = o2.Id, CantidadCuotas = 3 },
                new() { OrdenCasheaId = o3.Id, CantidadCuotas = 3 },
                new() { OrdenCasheaId = o6.Id, CantidadCuotas = 6 }
            }
        }, 1);

        Assert.Equal("LIQUIDADO_PENDIENTE_FISCAL", lote.Estado);
        Assert.Equal(498.86m, lote.MontoBrutoFinanciadoUSD);
        Assert.Equal(498.86m, lote.MontoFinanciadoADesembolsarUSD);
        Assert.Equal(439.35m, lote.MontoNetoBancarioUSD);
        Assert.Equal(19.95m, lote.MontoDescuentoFactoringUSD);

        // Cuadre Momento 1 exacto: Debe = 504.30 / Haber = 504.30 (diferencia 0.00)
        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == lote.AsientoCompuestoId);
        Assert.Equal(504.30m, asiento.Detalles.Sum(d => d.Debe));
        Assert.Equal(504.30m, asiento.Detalles.Sum(d => d.Haber));
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == ctas["1.1.3.02"] && d.Haber == 498.86m);

        // Las 3 órdenes de 3 cuotas cerraron 100%; la orden 249507933 quedó pendiente con $205.88
        Assert.Equal("LIQUIDADA", (await context.OrdenesCashea.FindAsync(o1.Id))!.Estado);
        Assert.Equal("LIQUIDADA", (await context.OrdenesCashea.FindAsync(o2.Id))!.Estado);
        Assert.Equal("LIQUIDADA", (await context.OrdenesCashea.FindAsync(o3.Id))!.Estado);

        var o6Post = await context.OrdenesCashea.FindAsync(o6.Id);
        Assert.Equal("PENDIENTE_LIQUIDAR", o6Post!.Estado);
        Assert.Equal(205.88m, o6Post.MontoPendienteUSD);

        var cxc6 = await context.CuentasPorCobrar.FindAsync(o6Post.CuentaPorCobrarId);
        Assert.Equal("Parcial", cxc6!.Estado);
        Assert.Equal(205.88m, cxc6.SaldoPendienteUSD);
    }

    [Fact]
    public async Task Caso3_ExcelConNumFmt164Duplicado_SeLeeSinErrorYExtraeOrdenesYMontosExactos()
    {
        await using var context = CrearContexto();
        var (_, _, plan4Id, _) = await SembrarClinicaAsync(context);
        // Orden emitida el 27/10/2026 (como en Órdenes_FCB del archivo real) aunque Reporte Semanal diga 14/12/2026..20/12/2026
        await CrearOrdenAsync(context, plan4Id, "237000808", "000010", 100.00m, 40.00m, 60.00m, 930.0032m, new DateTime(2026, 10, 27));

        using var wb = new XLWorkbook();
        var ws1 = wb.Worksheets.Add("Reporte Semanal");
        ws1.Cell(8, 2).Value = "Período: Del 14/12/2026 Hasta 20/12/2026";
        ws1.Cell(12, 2).Value = "Ventas Totales (incluye IVA)"; ws1.Cell(12, 4).Value = 100.00m;
        ws1.Cell(13, 2).Value = "(-) Monto Pagado en Caja"; ws1.Cell(13, 4).Value = 40.00m;
        ws1.Cell(14, 2).Value = "Monto Financiado"; ws1.Cell(14, 4).Value = 60.00m;
        ws1.Cell(15, 2).Value = "Porcentaje Financiado"; ws1.Cell(15, 4).Value = 0.60m;
        ws1.Cell(18, 2).Value = "Servicios Prestados"; ws1.Cell(18, 4).Value = 4.00m;
        ws1.Cell(19, 2).Value = "(+) IVA 16%"; ws1.Cell(19, 4).Value = 0.64m;
        ws1.Cell(20, 2).Value = "(-) IVA retenido por aliado (75%)"; ws1.Cell(20, 4).Value = 0.00m;
        ws1.Cell(21, 2).Value = "IVA a pagar a CASHEA"; ws1.Cell(21, 4).Value = 0.64m;
        ws1.Cell(22, 2).Value = "(-) Total Servicios Tecnológicos"; ws1.Cell(22, 4).Value = 4.64m;
        ws1.Cell(25, 2).Value = "Compra de Ordenes del periodo"; ws1.Cell(25, 4).Value = 60.00m;
        ws1.Cell(26, 2).Value = "Monto financiado a desembolsar"; ws1.Cell(26, 4).Value = 60.00m;
        ws1.Cell(27, 2).Value = "(-) Descuento sobre Monto financiado a desembolsar"; ws1.Cell(27, 4).Value = 2.40m;
        ws1.Cell(28, 2).Value = "(+) Total a desembolsar de ordenes compradas"; ws1.Cell(28, 4).Value = 57.60m;
        ws1.Cell(41, 2).Value = "Total a pagar Cashea a CLÍNICA CACER, C.A."; ws1.Cell(41, 4).Value = 52.96m;
        ws1.Range("D12:D14").Style.NumberFormat.Format = "#,##0.00";

        var ws2 = wb.Worksheets.Add("Servicios Prestados");
        ws2.Cell(11, 2).Value = "Principal";
        ws2.Cell(12, 2).Value = "Tienda"; ws2.Cell(12, 3).Value = 0.04m; ws2.Cell(12, 4).Value = 4.00m;

        var ws3 = wb.Worksheets.Add("Órdenes_FCB");
        ws3.Cell(10, 1).Value = "Fecha de Compra";
        ws3.Cell(10, 2).Value = "Cédula de usuario";
        ws3.Cell(10, 3).Value = "Aliado";
        ws3.Cell(10, 4).Value = "Número de orden";
        ws3.Cell(10, 5).Value = "Monto total de la orden";
        ws3.Cell(10, 6).Value = "Monto Financiado";
        for (int r = 11; r <= 13; r++)
        {
            ws3.Cell(r, 1).Value = "27/10/2026";
            ws3.Cell(r, 2).Value = "27837454";
            ws3.Cell(r, 3).Value = "CLÍNICA CACER, C.A.";
            ws3.Cell(r, 4).Value = "237000808";
            ws3.Cell(r, 5).Value = 100.00m;
            ws3.Cell(r, 6).Value = 20.00m;
        }

        using var baseMs = new MemoryStream();
        wb.SaveAs(baseMs);

        // Inyectar explícitamente <numFmt numFmtId="164"/> duplicado en xl/styles.xml para reproducir Key: 164
        using var corruptMs = new MemoryStream();
        baseMs.Position = 0;
        using (var srcZip = new ZipArchive(baseMs, ZipArchiveMode.Read, leaveOpen: true))
        using (var dstZip = new ZipArchive(corruptMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in srcZip.Entries)
            {
                var dstEntry = dstZip.CreateEntry(entry.FullName);
                using var es = entry.Open();
                using var ds = dstEntry.Open();
                if (string.Equals(entry.FullName, "xl/styles.xml", StringComparison.OrdinalIgnoreCase))
                {
                    var doc = XDocument.Load(es);
                    var ns = doc.Root!.Name.Namespace;
                    var numFmts = doc.Root.Element(ns + "numFmts");
                    if (numFmts == null)
                    {
                        numFmts = new XElement(ns + "numFmts");
                        doc.Root.AddFirst(numFmts);
                    }
                    numFmts.Add(new XElement(ns + "numFmt", new XAttribute("numFmtId", "164"), new XAttribute("formatCode", "#,##0.00")));
                    numFmts.Add(new XElement(ns + "numFmt", new XAttribute("numFmtId", "164"), new XAttribute("formatCode", "#,##0.00")));
                    numFmts.SetAttributeValue("count", numFmts.Elements(ns + "numFmt").Count());
                    doc.Save(ds);
                }
                else
                {
                    es.CopyTo(ds);
                }
            }
        }

        corruptMs.Position = 0;
        // Confirmar que ClosedXML directo sí falla con Key: 164 antes de nuestro sanitizador
        Assert.Throws<ArgumentException>(() => new XLWorkbook(new MemoryStream(corruptMs.ToArray())));

        var parser = new CasheaExcelParserService(context);
        corruptMs.Position = 0;
        var res = await parser.AnalizarExcelAsync(corruptMs, "Reporte_Factoring Casa de Bolsa_112026 (1).xlsx", 6);

        Assert.Equal(100.00m, res.VentasTotalesUSD);
        Assert.Equal(40.00m, res.MontoPagadoCajaUSD);
        Assert.Equal(60.00m, res.MontoFinanciadoUSD);
        Assert.Equal(60.00m, res.MontoFinanciadoADesembolsarUSD);
        Assert.Equal(0.00m, res.MontoFinanciadoDiferidoUSD);
        Assert.Equal(4.00m, res.ServiciosPrestadosUSD);
        Assert.Equal(0.64m, res.Iva16USD);
        Assert.Equal(0.00m, res.IvaRetenidoAliadoUSD);
        Assert.Equal(2.40m, res.DescuentoFactoringUSD);
        Assert.Equal(52.96m, res.TotalAPagarCasheaNetoUSD);
        Assert.True(res.CuadreServiciosTecnologicosOk);
        Assert.False(res.RetencionesYaDescontadasPorCashea);
        Assert.Equal(4.00m, res.TasaComisionEfectivaPct);
        Assert.Equal(4.00m, res.TasaFactoringEfectivaPct);

        var ord = Assert.Single(res.OrdenesAgrupadas);
        Assert.Equal("237000808", ord.NumeroOrdenCashea);
        Assert.Equal(3, ord.CantidadCuotas);
        Assert.Equal(60.00m, ord.MontoFinanciadoUSD);

        var cand = Assert.Single(res.CandidatosErp);
        Assert.Equal("237000808", cand.NumeroOrdenCashea);
        Assert.Equal("Coincide N° Orden Cashea", cand.MotivoSugerencia);
    }

    [Fact]
    public async Task LiquidarLote_SinOverrideDiferencialTerceros_UsaPoliticaDeCasheaConfig()
    {
        await using var context = CrearContexto();
        var (bancoId, _, plan4Id, _) = await SembrarClinicaAsync(context);

        var ctaHonorarios = new CuentaContable
        {
            EmpresaId = 6,
            CodigoCuenta = "2.1.1.1.08",
            NombreCuenta = "Honorarios Médicos por Pagar",
            TipoCuenta = "Pasivo",
            Naturaleza = "C",
            EsMovimiento = true,
            Nivel = 5,
            Activa = true
        };
        context.CuentasContables.Add(ctaHonorarios);
        await context.SaveChangesAsync();

        var cfg = await context.CasheaConfigsEmpresa.FirstAsync(c => c.EmpresaId == 6);
        cfg.RegistrarDiferencialTerceros = true;
        await context.SaveChangesAsync();

        var orden = await CrearOrdenAsync(
            context, plan4Id, "ORD-TERC-CFG", "00018099",
            totalUsd: 100.00m, inicialUsd: 40.00m, financiadoUsd: 60.00m,
            t0: 900.0000m, fecha: new DateTime(2026, 11, 20));
        orden.MontoPropiosUSD = 50.00m;
        orden.MontoTercerosUSD = 50.00m;
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var cashea = new CasheaService(context, motor, new BancosService(context));

        // RegistrarDiferencialTerceros = null -> debe tomar true desde CasheaConfigEmpresa
        var lote = await cashea.LiquidarLoteSemanalAsync(6, new LiquidarLoteCasheaDto
        {
            EmpresaId = 6,
            NumeroLote = "CASHEA-CFG-TERC",
            FechaLiquidacion = new DateTime(2026, 11, 25),
            TasaLiquidacionBCV = 940.0000m,
            CuentaBancariaId = bancoId,
            ReferenciaBancaria = "TRF-TERC",
            TieneFacturaFiscal = false,
            TieneCertificadoBursatil = false,
            CompensacionDescontoRetenciones = false,
            RegistrarDiferencialTerceros = null,
            OrdenIds = new List<int> { orden.Id }
        }, 1);

        Assert.True(lote.DiferencialTercerosBs > 0m);
        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == lote.AsientoCompuestoId);

        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == ctaHonorarios.Id && d.Haber == lote.DiferencialTercerosBs);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
    }

    [Fact]
    public async Task Caso4_CoincidenciasMultiCriterio_OrdenesDiciembreContraExcelNoviembre_SugiereNiveles1a3SinOcultarPorFecha()
    {
        await using var context = CrearContexto();
        var (_, _, _, plan5Id) = await SembrarClinicaAsync(context);

        var fechaDic = new DateTime(2026, 12, 5);
        var o1 = await CrearOrdenAsync(context, plan5Id, "249501001", "FAC-201", 120.00m, 20.00m, 100.00m, 940m, fechaDic); // Nivel 1 (Orden exacta)
        var o2 = await CrearOrdenAsync(context, plan5Id, "00002", "FAC-202", 113.00m, 20.00m, 93.00m, 940m, fechaDic);      // Nivel 2 (Total + Financiado)
        var o3 = await CrearOrdenAsync(context, plan5Id, "00003", "FAC-203", 122.74m, 42.74m, 80.00m, 940m, fechaDic);      // Nivel 3 (Total ±1.00)
        var o6 = await CrearOrdenAsync(context, plan5Id, "00004", "FAC-204", 420.00m, 8.26m, 411.74m, 940m, fechaDic);      // Nivel 2 (Total + Financiado, 6 cuotas)
        var oExtra = await CrearOrdenAsync(context, plan5Id, "99999", "FAC-205", 99.00m, 40.00m, 59.00m, 940m, fechaDic);   // Nivel 4 (sin match)

        var parser = new CasheaExcelParserService(context);
        using var stream = CrearExcelClinicaCacer112026(); // Período Excel: 16/11/2026 - 22/11/2026
        var analisis = await parser.AnalizarExcelAsync(stream, "Reporte_Factoring Casa de Bolsa_112026.xlsx", 6, margenDias: 3);

        Assert.Equal(5, analisis.CandidatosErp.Count);

        var c1 = analisis.CandidatosErp.Single(c => c.OrdenCasheaId == o1.Id);
        var c2 = analisis.CandidatosErp.Single(c => c.OrdenCasheaId == o2.Id);
        var c3 = analisis.CandidatosErp.Single(c => c.OrdenCasheaId == o3.Id);
        var c6 = analisis.CandidatosErp.Single(c => c.OrdenCasheaId == o6.Id);
        var cEx = analisis.CandidatosErp.Single(c => c.OrdenCasheaId == oExtra.Id);

        Assert.Equal(100, c1.NivelCoincidencia);
        Assert.True(c1.EsCoincidenciaSugerida);
        Assert.Equal("249501001", c1.OrdenExcelSugerida);

        Assert.Equal(80, c2.NivelCoincidencia);
        Assert.True(c2.EsCoincidenciaSugerida);
        Assert.Equal("249501002", c2.OrdenExcelSugerida);

        Assert.Equal(60, c3.NivelCoincidencia);
        Assert.True(c3.EsCoincidenciaSugerida);
        Assert.Equal("249501003", c3.OrdenExcelSugerida);

        Assert.Equal(80, c6.NivelCoincidencia);
        Assert.True(c6.EsCoincidenciaSugerida);
        Assert.Equal("249507933", c6.OrdenExcelSugerida);
        Assert.Equal(6, c6.CantidadCuotasExcelSugerida);

        Assert.Equal(10, cEx.NivelCoincidencia);
        Assert.False(cEx.EsCoincidenciaSugerida);
        Assert.Equal("201112223", cEx.CedulaCliente);
    }

    [Fact]
    public async Task Caso5_CandadoAntiAnticipo_SeleccionParcial1De4Ordenes_RechazaCon400YNoCreaAnticipoFalso()
    {
        await using var context = CrearContexto();
        var (bancoId, _, _, plan5Id) = await SembrarClinicaAsync(context);

        var o1 = await CrearOrdenAsync(context, plan5Id, "249501001", "FAC-301", 120.00m, 20.00m, 100.00m, 1m, new DateTime(2026, 11, 18));
        await CrearOrdenAsync(context, plan5Id, "00002", "FAC-302", 113.00m, 20.00m, 93.00m, 1m, new DateTime(2026, 11, 18));
        await CrearOrdenAsync(context, plan5Id, "00003", "FAC-303", 122.74m, 22.74m, 100.00m, 1m, new DateTime(2026, 11, 18));
        await CrearOrdenAsync(context, plan5Id, "00004", "FAC-304", 420.00m, 8.26m, 411.74m, 1m, new DateTime(2026, 11, 18));

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var cashea = new CasheaService(context, motor, new BancosService(context), access);
        var admin = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(ClaimTypes.Role, "AdministradorSistema")
        }, "Test"));
        var ctrl = new CasheaController(context, access, cashea)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = admin } }
        };

        var dtoConAnticipoPrematuro = new LiquidarLoteCasheaDto
        {
            EmpresaId = 6,
            NumeroLote = "CASHEA-ANTI-ANT",
            FechaLiquidacion = new DateTime(2026, 11, 24),
            TasaLiquidacionBCV = 1.0000m,
            CuentaBancariaId = bancoId,
            ReferenciaBancaria = "TRF-ANTI-1",
            CantidadOrdenesExcel = 4,
            MontoBrutoFinanciadoExcelUSD = 704.74m,
            MontoFinanciadoADesembolsarExcelUSD = 498.86m,
            MontoComisionTecExcelUSD = 38.79m,
            MontoIvaExcelUSD = 6.21m,
            MontoRetIvaExcelUSD = 4.66m,
            MontoRetIslrExcelUSD = 0.78m,
            MontoFactoringExcelUSD = 19.95m,
            MontoNetoBancarioExcelUSD = 439.35m,
            CompensacionDescontoRetenciones = true,
            OrdenIds = new List<int> { o1.Id },
            ExcedenteCliente = new ExcedenteClienteCasheaDto
            {
                DestinoExcedente = "ANTICIPO_PACIENTE",
                Motivo = "Intento accidental antes de conciliar 4 órdenes",
                Distribucion = new List<DistribucionExcedenteCasheaDto>
                {
                    new() { VentaId = o1.VentaId, OrdenCasheaId = o1.Id, ClienteId = 10, PacienteId = 10, MontoUSD = 398.86m }
                }
            }
        };

        var res = await ctrl.LiquidarLote(dtoConAnticipoPrematuro);
        var bad = Assert.IsType<BadRequestObjectResult>(res);
        Assert.Contains("1 de 4", bad.Value!.ToString());
        Assert.Empty(await context.AnticiposPacientes.ToListAsync());

        dtoConAnticipoPrematuro.ExcedenteCliente = null;
        var resSinExcedente = await ctrl.LiquidarLote(dtoConAnticipoPrematuro);
        var bad2 = Assert.IsType<BadRequestObjectResult>(resSinExcedente);
        Assert.Contains("Faltan 3 de 4", bad2.Value!.ToString());
    }

    [Fact]
    public async Task Caso6_Liquidacion4OrdenesNivel2Y3_Cuota6VinculadaPorMonto_CuadraExactoSinAnticipos()
    {
        await using var context = CrearContexto();
        const decimal t1 = 1.0000m;
        var (bancoId, ctas, _, plan5Id) = await SembrarClinicaAsync(context);

        var fechaDic = new DateTime(2026, 12, 5);
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 6, Anio = 2026, Mes = 12, TipoPeriodo = "Mensual", Nombre = "Diciembre 2026",
            FechaInicio = new DateTime(2026, 12, 1), FechaFin = new DateTime(2026, 12, 31, 23, 59, 59),
            Estado = "Abierto", Cerrado = false
        });
        await context.SaveChangesAsync();

        var o1 = await CrearOrdenAsync(context, plan5Id, "249501001", "FAC-401", 120.00m, 20.00m, 100.00m, t1, fechaDic); // Nivel 1
        var o2 = await CrearOrdenAsync(context, plan5Id, "00002", "FAC-402", 113.00m, 20.00m, 93.00m, t1, fechaDic);      // Nivel 2 -> 249501002
        var o3 = await CrearOrdenAsync(context, plan5Id, "00003", "FAC-403", 122.00m, 22.00m, 100.00m, t1, fechaDic);     // Nivel 3 -> 249501003
        var o6 = await CrearOrdenAsync(context, plan5Id, "00004", "FAC-404", 420.00m, 8.26m, 411.74m, t1, fechaDic);      // Nivel 2 -> 249507933 (6 cuotas)

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var cashea = new CasheaService(context, motor, new BancosService(context), new EmpresaAccessService(context));

        var lote = await cashea.LiquidarLoteSemanalAsync(6, new LiquidarLoteCasheaDto
        {
            EmpresaId = 6,
            NumeroLote = "CASHEA-N23-CUOTA6",
            FechaLiquidacion = new DateTime(2026, 12, 10),
            TasaLiquidacionBCV = t1,
            CuentaBancariaId = bancoId,
            ReferenciaBancaria = "TRF-N23",
            CantidadOrdenesExcel = 4,
            TieneFacturaFiscal = false,
            TieneCertificadoBursatil = false,
            MontoBrutoFinanciadoExcelUSD = 704.74m,
            MontoFinanciadoADesembolsarExcelUSD = 498.86m,
            MontoComisionTecExcelUSD = 38.79m,
            MontoIvaExcelUSD = 6.21m,
            MontoRetIvaExcelUSD = 4.66m,
            MontoRetIslrExcelUSD = 0.78m,
            MontoFactoringExcelUSD = 19.95m,
            MontoNetoBancarioExcelUSD = 439.35m,
            CompensacionDescontoRetenciones = true,
            OrdenIds = new List<int> { o1.Id, o2.Id, o3.Id, o6.Id },
            Lineas = new List<OverrideLineaLoteCasheaDto>
            {
                new() { OrdenCasheaId = o1.Id, NumeroOrdenExcelVinculada = "249501001", CantidadCuotas = 3 },
                new() { OrdenCasheaId = o2.Id, NumeroOrdenExcelVinculada = "249501002", CantidadCuotas = 3 },
                new() { OrdenCasheaId = o3.Id, NumeroOrdenExcelVinculada = "249501003", CantidadCuotas = 3 },
                new() { OrdenCasheaId = o6.Id, NumeroOrdenExcelVinculada = "249507933", CantidadCuotas = 6 }
            }
        }, 1);

        Assert.False(lote.TieneIncidenciaExcedente);
        Assert.Equal(0m, lote.MontoExcedenteClienteUSD);
        Assert.Equal(498.86m, lote.MontoBrutoFinanciadoUSD);
        Assert.Equal(498.86m, lote.MontoFinanciadoADesembolsarUSD);
        Assert.Empty(await context.AnticiposPacientes.ToListAsync());

        var asiento = await context.AsientosContables.Include(a => a.Detalles).SingleAsync(a => a.Id == lote.AsientoCompuestoId);
        Assert.Equal(504.30m, asiento.Detalles.Sum(d => d.Debe));
        Assert.Equal(504.30m, asiento.Detalles.Sum(d => d.Haber));
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == ctas["1.1.3.02"] && d.Haber == 498.86m);

        var o6Post = await context.OrdenesCashea.FindAsync(o6.Id);
        Assert.Equal("PENDIENTE_LIQUIDAR", o6Post!.Estado);
        Assert.Equal(205.88m, o6Post.MontoPendienteUSD);
        Assert.Contains(lote.Detalles, d => d.OrdenCasheaId == o6.Id && (d.Notas ?? "").Contains("249507933"));
    }
}
