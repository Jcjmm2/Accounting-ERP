using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class FacturacionClinicaResumidaTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static VentasController CrearVentasController(TytedContext context, int usuarioId = 1, string username = "cajero")
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        var access = new EmpresaAccessService(context);
        var controller = new VentasController(ventaService, context, motor, access);

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, "AdminEmpresa")
        }, "TestAuth");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        return controller;
    }

    private static async Task<(int ClienteId, int PacienteId, int Medico1Id, int Medico2Id, int Medico3Id, Dictionary<string, int> Unidades)> SembrarClinicaAsync(TytedContext context)
    {
        context.Empresa.Add(new Empresa
        {
            Id = 6,
            RazonSocial = "Clínica Integrada C.A.",
            RIF = "J-40000006-1",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = "Ordinario",
            FormatoEmision = "FORMA_LIBRE"
        });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "cajero", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 6, RolEnEmpresa = "AdminEmpresa", Activo = true });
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

        var cuentas = new[]
        {
            new CuentaContable { EmpresaId = 6, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 6, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 6, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 6, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 6, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true }
        };
        context.CuentasContables.AddRange(cuentas);
        await context.SaveChangesAsync();

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 6, NombreConcepto = "Servicios Clínicos Exentos", TipoOperacion = "VENTA", CuentaContable = "4.1.1" },
            new ConceptoOperacional { Id = 2, EmpresaId = 6, NombreConcepto = "Honorarios Médicos (Art. 10 LIVA)", TipoOperacion = "VENTA", CuentaContable = "2.1.1.1.08" }
        );

        var cliente = new Cliente
        {
            Id = 100,
            EmpresaId = 6,
            Nombre = "Seguros Salud C.A.",
            Rif = "J-30001234-5",
            Direccion = "Ciudad Bolívar",
            EsPaciente = false
        };
        var paciente = new Cliente
        {
            Id = 101,
            EmpresaId = 6,
            Nombre = "María Pérez",
            Rif = "V-18555444-1",
            NumeroHistoriaClinica = "HC-000018",
            EsPaciente = true
        };
        context.Clientes.AddRange(cliente, paciente);

        var med1 = new Medico { Id = 1, EmpresaId = 6, NombreCompleto = "Dr. Carlos Gómez", Rif = "V-11111111-1", Especialidad = "Infectología", CuentaContablePasivo = "2.1.1.1.08", Activo = true };
        var med2 = new Medico { Id = 2, EmpresaId = 6, NombreCompleto = "Dra. Elena Ruiz", Rif = "V-22222222-2", Especialidad = "Anestesiología", CuentaContablePasivo = "2.1.1.1.08", Activo = true };
        var med3 = new Medico { Id = 3, EmpresaId = 6, NombreCompleto = "Dr. Pedro Silva", Rif = "V-33333333-3", Especialidad = "Cirugía General", CuentaContablePasivo = "2.1.1.1.08", Activo = true };
        context.Medicos.AddRange(med1, med2, med3);

        context.Categorias.AddRange(
            new Categoria { IdCategoria = 10, EmpresaId = 6, Nombre = "IMAGENOLOGIA", ModoImpresionFiscal = "AGRUPADO_CATEGORIA", EtiquetaFiscalResumen = "Estudios de Imagenología", EsInsumoDescartable = false },
            new Categoria { IdCategoria = 11, EmpresaId = 6, Nombre = "SERVICIOS CLINICOS", ModoImpresionFiscal = "AGRUPADO_CATEGORIA", EtiquetaFiscalResumen = "Servicio de Enfermería y Atención Clínica Integral", EsInsumoDescartable = false },
            new Categoria { IdCategoria = 12, EmpresaId = 6, Nombre = "INSUMOS DESCARTABLES", ModoImpresionFiscal = "INTEGRADO_A_SERVICIO", CategoriaPadreFiscalId = 11, EsInsumoDescartable = true },
            new Categoria { IdCategoria = 13, EmpresaId = 6, Nombre = "MEDICAMENTOS", ModoImpresionFiscal = "AGRUPADO_CATEGORIA", EtiquetaFiscalResumen = "Suministro de Medicamentos en Atención Clínica", EsInsumoDescartable = false },
            new Categoria { IdCategoria = 14, EmpresaId = 6, Nombre = "HONORARIOS MEDICOS", ModoImpresionFiscal = "DETALLADO", EsInsumoDescartable = false }
        );

        var specs = new (string Cod, string Desc, string Nat, int CatId, string CatFis, bool DescFlag, bool Inv, decimal Stock, int ConceptoId, decimal PrecioUsd)[]
        {
            ("LAB-01", "RX Tórax AP/LAT", "SERVICIO", 10, "IMG_LAB", false, false, 0m, 1, 6.00m),
            ("IMG-01", "Eco Abdominal", "SERVICIO", 10, "IMG_LAB", false, false, 0m, 1, 6.00m),
            ("SRV-01", "Uso de Quirófano", "SERVICIO", 11, "ATENCION_CLINICA", false, false, 0m, 1, 20.00m),
            ("SRV-02", "Atención Enfermería 24h", "SERVICIO", 11, "ATENCION_CLINICA", false, false, 0m, 1, 15.00m),
            ("SRV-03", "Sala de Recuperación", "SERVICIO", 11, "ATENCION_CLINICA", false, false, 0m, 1, 10.00m),
            ("INS-01", "Guantes Estériles", "PRODUCTO", 12, "ATENCION_CLINICA", true, true, 50m, 1, 2.00m),
            ("INS-02", "Gasas Quirúrgicas", "PRODUCTO", 12, "ATENCION_CLINICA", true, true, 50m, 1, 2.00m),
            ("INS-03", "Jeringa 10cc", "PRODUCTO", 12, "ATENCION_CLINICA", true, true, 50m, 1, 2.00m),
            ("INS-04", "Bata Descartable", "PRODUCTO", 12, "ATENCION_CLINICA", true, true, 50m, 1, 2.00m),
            ("INS-05", "Macrogotero", "PRODUCTO", 12, "ATENCION_CLINICA", true, true, 50m, 1, 3.34m),
            ("INS-06", "Algodón Estéril", "PRODUCTO", 12, "ATENCION_CLINICA", true, true, 50m, 1, 0.01m),
            ("MED-01", "Antibiótico Ampolla", "PRODUCTO", 13, "MEDICAMENTOS", false, true, 20m, 1, 3.00m),
            ("MED-02", "Analgésico IV", "PRODUCTO", 13, "MEDICAMENTOS", false, true, 20m, 1, 4.00m),
            ("MED-03", "Protector Gástrico", "PRODUCTO", 13, "MEDICAMENTOS", false, true, 20m, 1, 1.48m),
            ("HON-01", "INFECTOLOGIA", "HONORARIO", 14, "HONORARIOS_TERCEROS", false, false, 0m, 2, 150.00m),
            ("HON-02", "MEDICO ESPECIALISTA", "HONORARIO", 14, "HONORARIOS_TERCEROS", false, false, 0m, 2, 100.00m),
            ("HON-03", "PRIMER AYUDANTE", "HONORARIO", 14, "HONORARIOS_TERCEROS", false, false, 0m, 2, 60.00m)
        };

        var unidades = new Dictionary<string, int>();
        int idxUnidad = 500;
        foreach (var s in specs)
        {
            context.Productos.Add(new Producto
            {
                CodigoProd = s.Cod,
                EmpresaId = 6,
                IdCategoria = s.CatId,
                IdTasaIVA = 1,
                CodigoProv = 1,
                Descripcion = s.Desc,
                EsServicio = s.Nat != "PRODUCTO",
                ControlaInventario = s.Inv,
                StockActual = s.Stock,
                ConceptoOperacionalId = s.ConceptoId,
                NaturalezaItem = s.Nat,
                CategoriaFiscalClinica = s.CatFis,
                EsInsumoDescartable = s.DescFlag
            });
            var pu = new ProductosUnidad
            {
                IdProductoUnidad = idxUnidad++,
                CodigoProd = s.Cod,
                IdUnidad = 1,
                NombreUnidad = s.Inv ? "CAJA/UNIDAD" : "SERVICIO",
                CantidadEquivalente = 1m,
                PrecioMonedaBase = s.PrecioUsd
            };
            context.ProductosUnidad.Add(pu);
            unidades[s.Cod] = pu.IdProductoUnidad;
        }

        context.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 6,
            FechaApertura = new DateTime(2026, 12, 1),
            MontoAperturaUSD = 0m,
            Usuario = "cajero",
            CuentaContableId = cuentas.Single(c => c.CodigoCuenta == "1.1.1.1.01").Id,
            IsAbierta = true
        });
        await context.SaveChangesAsync();

        return (cliente.Id, paciente.Id, med1.Id, med2.Id, med3.Id, unidades);
    }

    private static VentaDetalle CrearDetalle(
        string cod,
        int idUnidad,
        string unidad,
        decimal cantidad,
        decimal precioUsd,
        decimal tasa,
        int conceptoId,
        string catFiscal,
        bool esDescartable,
        string descSnap,
        bool terceros = false,
        int? medicoId = null,
        string? medicoNombre = null,
        string? medicoRif = null)
    {
        var precioBs = Math.Round(precioUsd * tasa, 2, MidpointRounding.AwayFromZero);
        var subBs = Math.Round(precioBs * cantidad, 2, MidpointRounding.AwayFromZero);
        return new VentaDetalle
        {
            CodigoProd = cod,
            IdProductoUnidad = idUnidad,
            NombreUnidad = unidad,
            Cantidad = cantidad,
            PrecioUnitarioMonedaBase = precioUsd,
            SubtotalLineaMonedaBase = Math.Round(precioUsd * cantidad, 2),
            TasaIVA = 0m,
            TotalLineaMonedaBase = Math.Round(precioUsd * cantidad, 2),
            PrecioUnitarioMonedaExt = precioBs,
            SubtotalLineaMonedaExt = subBs,
            IvaLineaMonedaExt = 0m,
            TotalLineaMonedaExt = subBs,
            ConceptoOperacionalId = conceptoId,
            CategoriaFiscalClinica = catFiscal,
            EsInsumoDescartable = esDescartable,
            DescripcionSnapshot = descSnap,
            EsCuentaDeTerceros = terceros,
            MedicoId = medicoId,
            MedicoNombre = medicoNombre,
            MedicoRif = medicoRif
        };
    }

    [Fact]
    public async Task Factura000018_ResumidaYAnexo_CuadranAlCentimo_DescuentaStock_YReimprimeInmutable()
    {
        await using var context = CrearContexto();
        var (clienteId, pacienteId, med1, med2, med3, u) = await SembrarClinicaAsync(context);
        var controller = CrearVentasController(context);
        const decimal tasa = 938.4037m;

        var detalles = new List<VentaDetalle>
        {
            // IMG_LAB = 28,152.10 Bs. ($30.00)
            CrearDetalle("LAB-01", u["LAB-01"], "SERVICIO", 3m, 6.00m, tasa, 1, "IMG_LAB", false, "Perfil Preoperatorio"),
            CrearDetalle("IMG-01", u["IMG-01"], "SERVICIO", 2m, 6.00m, tasa, 1, "IMG_LAB", false, "Eco Abdominal"),
            // ATENCION_CLINICA (servicios + descartables accesorios) = 56,013.33 Bs.
            CrearDetalle("SRV-01", u["SRV-01"], "SERVICIO", 1m, 20.00m, tasa, 1, "ATENCION_CLINICA", false, "Uso de Quirófano"),
            CrearDetalle("SRV-02", u["SRV-02"], "SERVICIO", 1m, 15.00m, tasa, 1, "ATENCION_CLINICA", false, "Atención Enfermería 24h"),
            CrearDetalle("SRV-03", u["SRV-03"], "SERVICIO", 1m, 10.00m, tasa, 1, "ATENCION_CLINICA", false, "Sala de Recuperación"),
            CrearDetalle("INS-01", u["INS-01"], "CAJA", 1m, 2.00m, tasa, 1, "ATENCION_CLINICA", true, "Guantes Estériles"),
            CrearDetalle("INS-02", u["INS-02"], "CAJA", 1m, 2.00m, tasa, 1, "ATENCION_CLINICA", true, "Gasas Quirúrgicas"),
            CrearDetalle("INS-03", u["INS-03"], "CAJA", 1m, 2.00m, tasa, 1, "ATENCION_CLINICA", true, "Jeringa 10cc"),
            CrearDetalle("INS-04", u["INS-04"], "CAJA", 1m, 2.00m, tasa, 1, "ATENCION_CLINICA", true, "Bata Descartable"),
            CrearDetalle("INS-05", u["INS-05"], "CAJA", 2m, 3.34m, tasa, 1, "ATENCION_CLINICA", true, "Macrogotero"),
            CrearDetalle("INS-06", u["INS-06"], "CAJA", 1m, 0.01m, tasa, 1, "ATENCION_CLINICA", true, "Algodón Estéril"),
            // MEDICAMENTOS = 10,772.87 Bs.
            CrearDetalle("MED-01", u["MED-01"], "AMP", 2m, 3.00m, tasa, 1, "MEDICAMENTOS", false, "Antibiótico Ampolla"),
            CrearDetalle("MED-02", u["MED-02"], "AMP", 1m, 4.00m, tasa, 1, "MEDICAMENTOS", false, "Analgésico IV"),
            CrearDetalle("MED-03", u["MED-03"], "TAB", 1m, 1.48m, tasa, 1, "MEDICAMENTOS", false, "Protector Gástrico"),
            // HONORARIOS_TERCEROS (3 médicos, nunca agrupados) = 290,905.15 Bs. ($310.00)
            CrearDetalle("HON-01", u["HON-01"], "SERVICIO", 1m, 150.00m, tasa, 2, "HONORARIOS_TERCEROS", false, "Honorarios Cirujano", true, med1, "Dr. Carlos Gómez", "V-11111111-1"),
            CrearDetalle("HON-02", u["HON-02"], "SERVICIO", 1m, 100.00m, tasa, 2, "HONORARIOS_TERCEROS", false, "Honorarios Anestesiólogo", true, med2, "Dra. Elena Ruiz", "V-22222222-2"),
            CrearDetalle("HON-03", u["HON-03"], "SERVICIO", 1m, 60.00m, tasa, 2, "HONORARIOS_TERCEROS", false, "Honorarios 1er Ayudante", true, med3, "Dr. Pedro Silva", "V-33333333-3")
        };

        var totalBase = detalles.Sum(d => d.TotalLineaMonedaBase);
        var totalBs = detalles.Sum(d => d.SubtotalLineaMonedaExt);
        Assert.Equal(385843.45m, totalBs);

        var venta = new Venta
        {
            EmpresaId = 6,
            ClienteId = clienteId,
            PacienteId = pacienteId,
            Paciente = "María Pérez",
            CedulaHistoria = "HC-000018",
            MedicoTratanteId = med1,
            FechaVenta = new DateTime(2026, 12, 16, 10, 0, 0),
            FechaVencimiento = new DateTime(2026, 12, 31),
            EsCredito = true,
            TasaDia = tasa,
            TasaDeCambio = tasa,
            MetodoPago = "CREDITO",
            FormatoEmision = "FORMA_LIBRE",
            NumeroControl = "00-000018",
            EmisionResumidaClinica = true,
            ContieneTerceros = true,
            SubtotalMonedaBase = totalBase,
            TotalMonedaBase = totalBase,
            SubtotalMonedaExt = totalBs,
            TotalMonedaExt = totalBs,
            Detalles = detalles
        };

        var res = await controller.RegistrarVenta(venta);
        var okRes = Assert.IsType<OkObjectResult>(res);
        var emitida = Assert.IsType<Venta>(okRes.Value);

        // 1) Snapshot inmutable generado correctamente y sin agrupamiento de honorarios
        Assert.True(emitida.EmisionResumidaClinica);
        Assert.False(string.IsNullOrWhiteSpace(emitida.SnapshotFiscalJson));

        var snapshot = JsonSerializer.Deserialize<SnapshotFiscalClinicoDto>(
            emitida.SnapshotFiscalJson!,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        // Exactamente 6 líneas resumidas: 1 IMG_LAB (5 RX), 1 ATENCION_CLINICA (Servicios+Insumos), 1 MEDICAMENTOS, 3 HONORARIOS
        Assert.Equal(6, snapshot.Lineas.Count);
        var lineaImgLab = snapshot.Lineas.Single(l => l.CategoriaFiscalClinica == "IMG_LAB");
        var propioAtencion = snapshot.Lineas.Single(l => l.CategoriaFiscalClinica == "ATENCION_CLINICA").MontoBs;
        var propioMedicamentos = snapshot.Lineas.Single(l => l.CategoriaFiscalClinica == "MEDICAMENTOS").MontoBs;
        var honorariosSnapshot = snapshot.Lineas.Where(l => l.EsCuentaDeTerceros).ToList();

        Assert.Equal(5m, lineaImgLab.Cantidad);
        Assert.Equal(28152.10m, lineaImgLab.MontoBs);
        Assert.Equal(56013.33m, propioAtencion);
        Assert.Equal(10772.87m, propioMedicamentos);
        Assert.Equal(3, honorariosSnapshot.Count);
        Assert.Equal(290905.15m, honorariosSnapshot.Sum(h => h.MontoBs));
        Assert.Equal(94938.30m, lineaImgLab.MontoBs + propioAtencion + propioMedicamentos);
        Assert.Equal(385843.45m, snapshot.Lineas.Sum(l => l.MontoBs));
        Assert.Equal(0.00m, snapshot.Lineas.Sum(l => l.MontoBs) - emitida.Detalles.Sum(d => d.SubtotalLineaMonedaExt));

        // 2) Descuento real de inventario en VentasDetalle (descartables y medicinas)
        var ins05 = await context.Productos.SingleAsync(p => p.EmpresaId == 6 && p.CodigoProd == "INS-05");
        var med01 = await context.Productos.SingleAsync(p => p.EmpresaId == 6 && p.CodigoProd == "MED-01");
        Assert.Equal(48m, ins05.StockActual);
        Assert.Equal(18m, med01.StockActual);

        // 3) Asiento contable separa ingreso propio (4.1.1 = 94,938.30 Bs.) y terceros (2.1.1.1.08 = 290,905.15 Bs.)
        Assert.NotNull(emitida.AsientoContableId);
        var ctaIngresoId = await context.CuentasContables
            .Where(c => c.EmpresaId == 6 && c.CodigoCuenta == "4.1.1")
            .Select(c => c.Id)
            .SingleAsync();
        var ctaTercerosId = await context.CuentasContables
            .Where(c => c.EmpresaId == 6 && c.CodigoCuenta == "2.1.1.1.08")
            .Select(c => c.Id)
            .SingleAsync();
        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .SingleAsync(a => a.Id == emitida.AsientoContableId);
        Assert.Equal(asiento.Detalles.Sum(d => d.Debe), asiento.Detalles.Sum(d => d.Haber));
        Assert.Equal(94938.30m, asiento.Detalles.Where(m => m.CuentaContableId == ctaIngresoId).Sum(m => m.Haber));
        Assert.Equal(290905.15m, asiento.Detalles.Where(m => m.CuentaContableId == ctaTercerosId).Sum(m => m.Haber));

        // 4) Reimpresión vía GET /Ventas/{id}/documento-clinico sigue inmutable aunque cambie catálogo o se anule
        var prodSrv = await context.Productos.SingleAsync(p => p.EmpresaId == 6 && p.CodigoProd == "SRV-01");
        prodSrv.Descripcion = "CAMBIO FUTURO DE CATALOGO";
        await context.SaveChangesAsync();

        var docRes = await controller.GetDocumentoClinico(emitida.VentaId, 6);
        var okDoc = Assert.IsType<OkObjectResult>(docRes.Result);
        var docDto = Assert.IsType<DocumentoClinicoDto>(okDoc.Value);
        Assert.True(docDto.EmisionResumidaClinica);
        Assert.False(string.IsNullOrWhiteSpace(docDto.SnapshotFiscalJson));
        Assert.Equal(17, docDto.Detalles.Count);
        Assert.Equal("Uso de Quirófano", docDto.Detalles.Single(d => d.CodigoProd == "SRV-01").DescripcionSnapshot);
        Assert.Equal("00-000018", docDto.NumeroControl);
    }

    [Fact]
    public async Task CandadoAccesoriedadFiscal_RechazaInsumoDescartableExento_SinServicioOHistoria()
    {
        await using var context = CrearContexto();
        var (clienteId, _, _, _, _, u) = await SembrarClinicaAsync(context);
        var controller = CrearVentasController(context);
        const decimal tasa = 938.4037m;

        var ventaMostrador = new Venta
        {
            EmpresaId = 6,
            ClienteId = clienteId,
            PacienteId = null,
            CedulaHistoria = null,
            FechaVenta = new DateTime(2026, 12, 16, 11, 0, 0),
            EsCredito = false,
            TasaDia = tasa,
            TasaDeCambio = tasa,
            MetodoPago = "EFECTIVO_USD",
            FormatoEmision = "FORMA_LIBRE",
            NumeroControl = "00-000019",
            EmisionResumidaClinica = true,
            SubtotalMonedaBase = 2.00m,
            TotalMonedaBase = 2.00m,
            SubtotalMonedaExt = 1876.81m,
            TotalMonedaExt = 1876.81m,
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = "EFECTIVO_USD",
                    MontoMonedaBase = 2.00m,
                    MontoMonedaExt = 1876.81m,
                    TasaDeCambio = 1m
                }
            },
            Detalles = new List<VentaDetalle>
            {
                CrearDetalle("INS-01", u["INS-01"], "CAJA", 1m, 2.00m, tasa, 1, "ATENCION_CLINICA", true, "Guantes Estériles")
            }
        };

        var res = await controller.RegistrarVenta(ventaMostrador);
        var badReq = Assert.IsType<BadRequestObjectResult>(res);
        Assert.Contains("accesorios a un servicio clínico", badReq.Value?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetDocumentoClinico_VentaHistoricaSinSnapshot_DevuelveDescripcionRealYReconstruyeResumen()
    {
        await using var context = CrearContexto();
        var (clienteId, pacienteId, med1, med2, med3, u) = await SembrarClinicaAsync(context);
        var controller = CrearVentasController(context);
        const decimal tasa = 938.4037m;

        var detalles = new List<VentaDetalle>
        {
            CrearDetalle("LAB-01", u["LAB-01"], "SERVICIO", 3m, 6.00m, tasa, 1, null!, false, null!),
            CrearDetalle("IMG-01", u["IMG-01"], "SERVICIO", 2m, 6.00m, tasa, 1, null!, false, "IMG-01"),
            CrearDetalle("SRV-01", u["SRV-01"], "SERVICIO", 1m, 20.00m, tasa, 1, null!, false, null!),
            CrearDetalle("SRV-02", u["SRV-02"], "SERVICIO", 1m, 15.00m, tasa, 1, null!, false, null!),
            CrearDetalle("SRV-03", u["SRV-03"], "SERVICIO", 1m, 10.00m, tasa, 1, null!, false, null!),
            CrearDetalle("INS-01", u["INS-01"], "CAJA", 1m, 2.00m, tasa, 1, null!, false, null!),
            CrearDetalle("INS-02", u["INS-02"], "CAJA", 1m, 2.00m, tasa, 1, null!, false, null!),
            CrearDetalle("INS-03", u["INS-03"], "CAJA", 1m, 2.00m, tasa, 1, null!, false, null!),
            CrearDetalle("INS-04", u["INS-04"], "CAJA", 1m, 2.00m, tasa, 1, null!, false, null!),
            CrearDetalle("INS-05", u["INS-05"], "CAJA", 2m, 3.34m, tasa, 1, null!, false, null!),
            CrearDetalle("INS-06", u["INS-06"], "CAJA", 1m, 0.01m, tasa, 1, null!, false, null!),
            CrearDetalle("MED-01", u["MED-01"], "AMP", 2m, 3.00m, tasa, 1, null!, false, null!),
            CrearDetalle("MED-02", u["MED-02"], "AMP", 1m, 4.00m, tasa, 1, null!, false, null!),
            CrearDetalle("MED-03", u["MED-03"], "TAB", 1m, 1.48m, tasa, 1, null!, false, null!),
            CrearDetalle("HON-01", u["HON-01"], "SERVICIO", 1m, 150.00m, tasa, 2, null!, false, "HON-01", true, med1, "Dr. Carlos Gómez", "V-11111111-1"),
            CrearDetalle("HON-02", u["HON-02"], "SERVICIO", 1m, 100.00m, tasa, 2, null!, false, null!, true, med2, "Dra. Elena Ruiz", "V-22222222-2"),
            CrearDetalle("HON-03", u["HON-03"], "SERVICIO", 1m, 60.00m, tasa, 2, null!, false, null!, true, med3, "Dr. Pedro Silva", "V-33333333-3")
        };

        var totalBase = detalles.Sum(d => d.TotalLineaMonedaBase);
        var totalBs = detalles.Sum(d => d.SubtotalLineaMonedaExt);

        var ventaHist = new Venta
        {
            EmpresaId = 6,
            ClienteId = clienteId,
            PacienteId = pacienteId,
            Paciente = "María Pérez",
            CedulaHistoria = "HC-000018",
            MedicoTratanteId = med1,
            NumeroFactura = "000015",
            NumeroControl = "00-000015",
            FechaVenta = new DateTime(2026, 12, 10, 10, 0, 0),
            TasaDia = tasa,
            TasaDeCambio = tasa,
            MetodoPago = "CONTADO",
            EmisionResumidaClinica = false,
            SnapshotFiscalJson = null,
            SubtotalMonedaBase = totalBase,
            TotalMonedaBase = totalBase,
            SubtotalMonedaExt = totalBs,
            TotalMonedaExt = totalBs,
            Detalles = detalles
        };
        context.Ventas.Add(ventaHist);
        await context.SaveChangesAsync();

        var docRes = await controller.GetDocumentoClinico(ventaHist.VentaId, 6, forzarResumen: true);
        var okDoc = Assert.IsType<OkObjectResult>(docRes.Result);
        var docDto = Assert.IsType<DocumentoClinicoDto>(okDoc.Value);

        // 1) Nunca devuelve solo CodigoProd cuando existe el producto en catálogo
        var detSrv = docDto.Detalles.Single(d => d.CodigoProd == "SRV-01");
        Assert.Equal("Uso de Quirófano", detSrv.Descripcion);
        Assert.Equal("Uso de Quirófano", detSrv.DescripcionSnapshot);
        Assert.Equal(11, detSrv.CategoriaId);
        Assert.Equal("SERVICIOS CLINICOS", detSrv.CategoriaNombre);

        var detImg = docDto.Detalles.Single(d => d.CodigoProd == "IMG-01");
        Assert.Equal("Eco Abdominal", detImg.Descripcion);

        var detIns = docDto.Detalles.Single(d => d.CodigoProd == "INS-01");
        Assert.True(detIns.EsInsumoDescartable);
        Assert.Equal("INTEGRADO_A_SERVICIO", detIns.ModoImpresionFiscal);
        Assert.Equal(11, detIns.CategoriaPadreFiscalId);
        Assert.Equal("SERVICIOS CLINICOS", detIns.CategoriaPadreNombre);
        Assert.Equal("Servicio de Enfermería y Atención Clínica Integral", detIns.CategoriaPadreEtiqueta);

        // 2) Honorario conserva concepto ("INFECTOLOGIA") separado de Especialidad ("Infectología")
        var detHon = docDto.Detalles.Single(d => d.CodigoProd == "HON-01");
        Assert.Equal("INFECTOLOGIA", detHon.Descripcion);
        Assert.Equal("Dr. Carlos Gómez", detHon.MedicoNombre);
        Assert.Equal("V-11111111-1", detHon.MedicoRif);
        Assert.Equal("Infectología", detHon.MedicoEspecialidad);

        // 3) Reconstruye SnapshotFiscalJson con las 6 líneas exactas al céntimo
        Assert.True(docDto.EmisionResumidaClinica);
        Assert.False(string.IsNullOrWhiteSpace(docDto.SnapshotFiscalJson));
        var snap = JsonSerializer.Deserialize<SnapshotFiscalClinicoDto>(
            docDto.SnapshotFiscalJson!,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal(6, snap.Lineas.Count);
        Assert.Equal(385843.45m, snap.Lineas.Sum(l => l.MontoBs));
    }

    [Fact]
    public async Task AgrupadorClinico_RespetaNombreRealCategoria_CuandoEtiquetaResumenEsNula()
    {
        await using var context = CrearContexto();
        var (clienteId, pacienteId, med1, _, _, _) = await SembrarClinicaAsync(context);
        var controller = CrearVentasController(context);
        const decimal tasa = 938.4037m;

        context.Categorias.AddRange(
            new Categoria { IdCategoria = 20, EmpresaId = 6, Nombre = "SOLUCIONES", ModoImpresionFiscal = "AGRUPADO_CATEGORIA", EtiquetaFiscalResumen = null, EsInsumoDescartable = false },
            new Categoria { IdCategoria = 21, EmpresaId = 6, Nombre = "MATERIAL MEDICO-QUIRURGICO", ModoImpresionFiscal = "AGRUPADO_CATEGORIA", EtiquetaFiscalResumen = null, EsInsumoDescartable = true }
        );
        context.Productos.AddRange(
            new Producto { CodigoProd = "SOL-01", EmpresaId = 6, IdCategoria = 20, IdTasaIVA = 1, CodigoProv = 1, Descripcion = "Solución Fisiológica 0.9%", EsServicio = false, ControlaInventario = false, NaturalezaItem = "PRODUCTO", CategoriaFiscalClinica = "ATENCION_CLINICA", EsInsumoDescartable = false },
            new Producto { CodigoProd = "MMQ-01", EmpresaId = 6, IdCategoria = 21, IdTasaIVA = 1, CodigoProv = 1, Descripcion = "Gasa Estéril 4x4", EsServicio = false, ControlaInventario = false, NaturalezaItem = "PRODUCTO", CategoriaFiscalClinica = "ATENCION_CLINICA", EsInsumoDescartable = true }
        );
        var puSol = new ProductosUnidad { IdProductoUnidad = 601, CodigoProd = "SOL-01", IdUnidad = 1, NombreUnidad = "FRASCO", CantidadEquivalente = 1m, PrecioMonedaBase = 5.00m };
        var puMmq = new ProductosUnidad { IdProductoUnidad = 602, CodigoProd = "MMQ-01", IdUnidad = 1, NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, PrecioMonedaBase = 3.00m };
        context.ProductosUnidad.AddRange(puSol, puMmq);
        await context.SaveChangesAsync();

        var detalles = new List<VentaDetalle>
        {
            CrearDetalle("SOL-01", 601, "FRASCO", 1m, 5.00m, tasa, 1, "ATENCION_CLINICA", false, "Solución Fisiológica 0.9%"),
            CrearDetalle("MMQ-01", 602, "UNIDAD", 1m, 3.00m, tasa, 1, "ATENCION_CLINICA", true, "Gasa Estéril 4x4")
        };

        var venta = new Venta
        {
            EmpresaId = 6,
            ClienteId = clienteId,
            PacienteId = pacienteId,
            Paciente = "María Pérez",
            CedulaHistoria = "HC-000018",
            MedicoTratanteId = med1,
            FechaVenta = new DateTime(2026, 12, 16, 12, 0, 0),
            FechaVencimiento = new DateTime(2026, 12, 31),
            EsCredito = true,
            TasaDia = tasa,
            TasaDeCambio = tasa,
            MetodoPago = "CREDITO",
            FormatoEmision = "FORMA_LIBRE",
            NumeroControl = "00-000020",
            EmisionResumidaClinica = true,
            SubtotalMonedaBase = 8.00m,
            TotalMonedaBase = 8.00m,
            SubtotalMonedaExt = detalles.Sum(d => d.SubtotalLineaMonedaExt),
            TotalMonedaExt = detalles.Sum(d => d.SubtotalLineaMonedaExt),
            Detalles = detalles
        };

        var res = await controller.RegistrarVenta(venta);
        var okRes = Assert.IsType<OkObjectResult>(res);
        var emitida = Assert.IsType<Venta>(okRes.Value);

        var snapshot = JsonSerializer.Deserialize<SnapshotFiscalClinicoDto>(
            emitida.SnapshotFiscalJson!,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        Assert.Equal(2, snapshot.Lineas.Count);
        Assert.Contains(snapshot.Lineas, l => l.Descripcion.StartsWith("SOLUCIONES (Según Anexo No Fiscal", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(snapshot.Lineas, l => l.Descripcion.StartsWith("MATERIAL MEDICO-QUIRURGICO (Según Anexo No Fiscal", StringComparison.OrdinalIgnoreCase));
    }
}
