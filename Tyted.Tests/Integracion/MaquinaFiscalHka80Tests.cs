using System.IO.Compression;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class MaquinaFiscalHka80Tests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int usuarioId = 1, string username = "cajero1", string rol = "AdminEmpresa")
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task SembrarEmpresaComercialFiscalAsync(
        TytedContext context,
        string tipoContribuyente = "Contribuyente Especial",
        decimal stockInicial = 10m)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);

        context.Empresa.Add(new Empresa
        {
            Id = 80,
            RazonSocial = "Comercial HKA80 C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = tipoContribuyente,
            FormatoEmision = "MAQUINA_FISCAL",
            UrlAgenteFiscal = "http://localhost:5180",
            SerialMaquinaFiscal = "Z7C7016811",
            PuertoComFiscal = "COM3"
        });

        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Username = "cajero1",
            Rol = "AdminEmpresa",
            PasswordHash = "hash",
            Activo = true
        });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa
        {
            UsuarioId = 1,
            EmpresaId = 80,
            RolEnEmpresa = "AdminEmpresa",
            Activo = true
        });

        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 80,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = inicioMes,
            FechaFin = inicioMes.AddMonths(1).AddTicks(-1),
            Estado = "Abierto",
            Cerrado = false
        });

        context.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 80, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 80, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC Clientes", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 80, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Debito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 80, CodigoCuenta = "4.1.1", NombreCuenta = "Ventas Mercancia", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 80, CodigoCuenta = "2.1.5.02", NombreCuenta = "IGTF Percibido por Enterar (3%)", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 80, NombreConcepto = "Ventas Generales", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 80, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 80, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 80, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 },
            new ConceptoOperacional { Id = 5, EmpresaId = 80, NombreConcepto = "IGTF_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.5.02", CuentaContableId = 5 }
        );

        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 80, Nombre = "FARMACIA" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "MED16",
            EmpresaId = 80,
            Descripcion = "JARABE GRAVADO 16%",
            IdCategoria = 1,
            IdTasaIVA = 2,
            EsServicio = false,
            ControlaInventario = true,
            StockActual = stockInicial,
            NaturalezaItem = "PRODUCTO",
            ConceptoOperacionalId = 1
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 501,
            IdUnidad = 1,
            CodigoProd = "MED16",
            NombreUnidad = "UNIDAD",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 2.00m
        });

        context.Clientes.Add(new Cliente
        {
            Id = 200,
            EmpresaId = 80,
            Nombre = "MARIA RODRIGUEZ",
            Rif = "V15222333",
            TipoIdentificacion = "CI",
            Direccion = "MATURIN",
            Pais = "VE"
        });

        context.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 80,
            Usuario = "cajero1",
            IsAbierta = true,
            CuentaContableId = 1,
            FechaApertura = hoy
        });

        await context.SaveChangesAsync();
    }

    private static VentaService CrearVentaService(TytedContext ctx)
    {
        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        return new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
    }

    [Fact]
    public async Task PrevalidarVentaFiscal_CalculaBaseSinIvaEIgtf_SinDescontarInventario()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialFiscalAsync(ctx, "Contribuyente Especial", stockInicial: 10m);
        var ventaSvc = CrearVentaService(ctx);

        // Precio unitario USD = 2.00, Tasa = 50 => Base Bs = 100.00, IVA 16% = 16.00, Total con IVA = 116.00 Bs
        // Pago 100.00 Bs en EFECTIVO_USD (codigo 20) + 16.00 Bs en EFECTIVO_BS (codigo 01) => IGTF 3% = 3.00 Bs
        var venta = new Venta
        {
            EmpresaId = 80,
            ClienteId = 200,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "MAQUINA_FISCAL",
            MetodoPago = "MIXTO",
            Usuario = "cajero1",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "MED16", IdProductoUnidad = 501, Cantidad = 1m, PrecioUnitarioMonedaBase = 2.00m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 2.00m, MontoMonedaExt = 100.00m, TasaDeCambio = 50m },
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 0.32m, MontoMonedaExt = 16.00m, TasaDeCambio = 50m }
            }
        };

        var res = await ventaSvc.PrevalidarVentaFiscalAsync(venta, 1, "cajero1");

        Assert.True(res.Ok);
        Assert.Equal("J095186938", res.PayloadAgente.RifEmpresaEsperado);
        Assert.Single(res.PayloadAgente.Items);
        // Precio enviado a HKA80 siempre base SIN IVA
        Assert.Equal(100.00m, res.PayloadAgente.Items[0].PrecioUnitarioBs);
        Assert.False(res.PayloadAgente.Items[0].PrecioIncluyeIva);
        Assert.Equal(16m, res.PayloadAgente.Items[0].AlicuotaIva);

        Assert.Equal(100.00m, res.Resumen.SubtotalBaseBs);
        Assert.Equal(16.00m, res.Resumen.IvaBs);
        Assert.Equal(116.00m, res.Resumen.TotalConIvaBs);
        Assert.Equal(100.00m, res.Resumen.BaseIgtfBs);
        Assert.Equal(3.00m, res.Resumen.IgtfBs);
        Assert.Equal(119.00m, res.Resumen.TotalAPagarBs);

        // No debe descontar inventario ni guardar ventas en prevalidacion
        var prod = await ctx.Productos.FirstAsync(p => p.CodigoProd == "MED16");
        Assert.Equal(10m, prod.StockActual);
        Assert.Empty(await ctx.Ventas.ToListAsync());
    }

    [Fact]
    public async Task AltaVenta_MaquinaFiscal_SinNumeroControl_YBloqueaDuplicadoDeSerialYFactura()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialFiscalAsync(ctx, "Ordinario", stockInicial: 10m);
        var ventaSvc = CrearVentaService(ctx);

        var venta1 = new Venta
        {
            EmpresaId = 80,
            ClienteId = 200,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "MAQUINA_FISCAL",
            NumeroFacturaFiscal = "00002760",
            SerialMaquinaFiscal = "Z7C7016811",
            MetodoPago = "EFECTIVO_VES",
            Usuario = "cajero1",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "MED16", IdProductoUnidad = 501, Cantidad = 1m, PrecioUnitarioMonedaBase = 2.00m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 2.32m, MontoMonedaExt = 116.00m, TasaDeCambio = 50m }
            }
        };

        var guardada = await ventaSvc.RegistrarVentaAsync(venta1, 1);

        Assert.Null(guardada.NumeroControl);
        Assert.Equal("00002760", guardada.NumeroFactura);
        Assert.Equal("Z7C7016811", guardada.SerialMaquinaFiscal);
        Assert.Equal("MAQUINA_FISCAL", guardada.FormatoEmision);

        var ventaDuplicada = new Venta
        {
            EmpresaId = 80,
            ClienteId = 200,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "MAQUINA_FISCAL",
            NumeroFacturaFiscal = "00002760",
            SerialMaquinaFiscal = "Z7C7016811",
            MetodoPago = "EFECTIVO_VES",
            Usuario = "cajero1",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "MED16", IdProductoUnidad = 501, Cantidad = 1m, PrecioUnitarioMonedaBase = 2.00m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 2.32m, MontoMonedaExt = 116.00m, TasaDeCambio = 50m }
            }
        };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ventaSvc.RegistrarVentaAsync(ventaDuplicada, 1));
        Assert.Contains("00002760", ex.Message);
    }

    [Fact]
    public async Task RegistrarAnuladaFiscal_SinStockYEnLibroVentasEnCero()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialFiscalAsync(ctx, "Ordinario", stockInicial: 10m);
        var ventaSvc = CrearVentaService(ctx);
        var hoy = DateHelper.GetVenezuelaTime();

        var anulada = await ventaSvc.RegistrarAnuladaMaquinaFiscalAsync(new RegistrarAnuladaMaquinaFiscalDto
        {
            EmpresaId = 80,
            NumeroFactura = "00002761",
            SerialMaquinaFiscal = "Z7C7016811",
            NumeroReporteZ = "0710",
            FechaVenta = hoy,
            Motivo = "Error de digitacion antes de cerrar ticket"
        }, 1, "cajero1");

        Assert.True(anulada.IsAnulada);
        Assert.Equal("ANULADA_FISICA", anulada.EstadoFiscal);
        Assert.Equal(0m, anulada.TotalMonedaBase);
        Assert.Equal(0m, anulada.TotalMonedaExt);
        Assert.Null(anulada.NumeroControl);
        Assert.Equal("Z7C7016811", anulada.SerialMaquinaFiscal);

        var prod = await ctx.Productos.FirstAsync(p => p.CodigoProd == "MED16");
        Assert.Equal(10m, prod.StockActual);

        var libroSvc = new LibroVentasService(ctx);
        var libro = await libroSvc.GenerarLibroVentasAsync(80, hoy.Date.AddDays(-1), hoy.Date.AddDays(1));
        var fila = Assert.Single(libro.Filas);
        Assert.Equal("00002761", fila.NumeroFactura);
        Assert.Equal("Z7C7016811", fila.SerialMaquinaFiscal);
        Assert.Equal("0710", fila.NumeroZ);
        Assert.Equal(string.Empty, fila.NumeroControl);
        Assert.True(fila.IsAnulada);
        Assert.Equal(0m, fila.TotalVentasConIva);
    }

    [Fact]
    public async Task ReportesZ_CuadraConVentasDelDiaYBloqueaDuplicadoNumeroZ()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialFiscalAsync(ctx, "Ordinario", stockInicial: 10m);
        var ventaSvc = CrearVentaService(ctx);
        var hoy = FechaVenezuelaHelper.AhoraVenezuela().Date;

        var venta = new Venta
        {
            EmpresaId = 80,
            ClienteId = 200,
            CajaSesionId = 1,
            FechaVenta = hoy.AddHours(10),
            TasaDeCambio = 50m,
            FormatoEmision = "MAQUINA_FISCAL",
            NumeroFacturaFiscal = "00002762",
            SerialMaquinaFiscal = "Z7C7016811",
            MetodoPago = "EFECTIVO_VES",
            Usuario = "cajero1",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "MED16", IdProductoUnidad = 501, Cantidad = 1m, PrecioUnitarioMonedaBase = 2.00m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 2.32m, MontoMonedaExt = 116.00m, TasaDeCambio = 50m }
            }
        };
        var guardada = await ventaSvc.RegistrarVentaAsync(venta, 1);

        var rzController = new ReportesZController(ctx, new EmpresaAccessService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario() } }
        };

        var resOk = await rzController.RegistrarReporteZ(new RegistrarReporteZDto
        {
            EmpresaId = 80,
            SerialMaquinaFiscal = "Z7C7016811",
            NumeroZ = "0710",
            FechaReporte = hoy,
            FacturaDesde = "00002762",
            FacturaHasta = "00002762",
            CantidadFacturas = 1,
            Base16Bs = 100.00m,
            Iva16Bs = 16.00m,
            TotalVentasDiariasBs = 116.00m
        });

        var ok = Assert.IsType<OkObjectResult>(resOk);
        var reporte = Assert.IsType<ReporteZFiscal>(ok.Value);
        Assert.Equal(116.00m, reporte.TotalErpBs);
        Assert.Equal(0m, reporte.DiferenciaBs);

        var ventaEnBd = await ctx.Ventas.FirstAsync(v => v.VentaId == guardada.VentaId);
        Assert.Equal("0710", ventaEnBd.NumeroReporteZ);

        var resDup = await rzController.RegistrarReporteZ(new RegistrarReporteZDto
        {
            EmpresaId = 80,
            SerialMaquinaFiscal = "Z7C7016811",
            NumeroZ = "0710",
            FechaReporte = hoy,
            TotalVentasDiariasBs = 116.00m
        });
        Assert.IsType<ConflictObjectResult>(resDup);
    }

    private sealed class MockWebHostEnv(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tyted.API";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task EstacionesCaja_CrudCompletoYDescargarInstaladorConAppSettingsInyectado()
    {
        using var ctx = CrearContexto();
        await SembrarEmpresaComercialFiscalAsync(ctx, "Contribuyente Especial", stockInicial: 10m);

        var tempRoot = Path.Combine(Path.GetTempPath(), $"tyted_est_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var ctrl = new EstacionesCajaController(ctx, new EmpresaAccessService(ctx), new MockWebHostEnv(tempRoot))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario() } }
            };

            // 1. Crear estación
            var resPost = await ctrl.CrearEstacion(new UpsertEstacionCajaDto
            {
                EmpresaId = 80,
                Nombre = "Caja Principal 1",
                TipoEstacion = "CAJA_FISCAL",
                UrlAgenteFiscal = "http://localhost:5180",
                PuertoComDetectado = "com4",
                SerialMaquinaFiscal = "Z7C7016811"
            });
            var okPost = Assert.IsType<OkObjectResult>(resPost);
            var creada = Assert.IsType<EstacionCaja>(okPost.Value);
            Assert.Equal("COM4", creada.PuertoComDetectado);
            Assert.StartsWith("EST-", creada.CodigoEstacion);

            // 2. Listar y actualizar
            var okGet = Assert.IsType<OkObjectResult>(await ctrl.GetEstaciones(80));
            var lista = Assert.IsAssignableFrom<List<EstacionCaja>>(okGet.Value);
            Assert.Single(lista);

            var okPut = Assert.IsType<OkObjectResult>(await ctrl.ActualizarEstacion(creada.Id, new UpsertEstacionCajaDto
            {
                Nombre = "Caja Express 1",
                PuertoComDetectado = "COM6"
            }));
            var actualizada = Assert.IsType<EstacionCaja>(okPut.Value);
            Assert.Equal("Caja Express 1", actualizada.Nombre);
            Assert.Equal("COM6", actualizada.PuertoComDetectado);

            // 3. Descargar instalador ZIP y validar appsettings.json + Instalar-Caja.bat
            var fileRes = Assert.IsType<FileContentResult>(await ctrl.DescargarInstalador(80, creada.Id));
            Assert.Equal("application/zip", fileRes.ContentType);

            using var ms = new MemoryStream(fileRes.FileContents);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

            var entryApp = zip.GetEntry("appsettings.json");
            Assert.NotNull(entryApp);
            using (var sr = new StreamReader(entryApp!.Open()))
            {
                var doc = JsonDocument.Parse(await sr.ReadToEndAsync()).RootElement;
                var fp = doc.GetProperty("FiscalPrinter");
                Assert.Equal("J095186938", fp.GetProperty("RifEsperado").GetString());
                Assert.Equal("COM6", fp.GetProperty("PuertoCom").GetString());
                Assert.Equal("Z7C7016811", fp.GetProperty("SerialEsperado").GetString());
                var origenes = fp.GetProperty("OrigenesPermitidos").EnumerateArray().Select(x => x.GetString()).ToList();
                Assert.Contains("https://tyted.net", origenes);
            }

            var entryBat = zip.GetEntry("Instalar-Caja.bat");
            Assert.NotNull(entryBat);
            using (var srBat = new StreamReader(entryBat!.Open()))
            {
                var batText = await srBat.ReadToEndAsync();
                Assert.Contains("C:\\TytedFiscalAgent", batText);
                Assert.Contains("sc.exe create", batText);
                Assert.Contains("sc.exe failure", batText);
                Assert.Contains("http://localhost:5180/api/fiscal/estado", batText);
                Assert.Contains("Estado Impresora Fiscal.lnk", batText);
            }

            // 4. Eliminar estación
            Assert.IsType<OkObjectResult>(await ctrl.EliminarEstacion(creada.Id));
            Assert.Empty(await ctx.EstacionesCaja.ToListAsync());
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
