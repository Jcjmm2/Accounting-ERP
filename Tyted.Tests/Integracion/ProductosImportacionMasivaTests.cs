using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class ProductosImportacionMasivaTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int id = 1, string rol = "AdminEmpresa")
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, "admin"),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task SembrarBaseComercialAsync(TytedContext ctx, decimal tasaBcv = 50m)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        ctx.Empresa.AddRange(
            new Empresa
            {
                Id = 17,
                RazonSocial = "Bodegon El Navegante C.A.",
                RIF = "J501234567",
                TipoPerfil = "ERP_COMERCIAL",
                FormatoEmision = "MAQUINA_FISCAL",
                TipoContribuyente = "Ordinario",
                HabilitarModuloLicores = true,
                NumeroLicenciaLicores = "LIC-NAV-2026"
            },
            new Empresa
            {
                Id = 6,
                RazonSocial = "Clinica Demo C.A.",
                RIF = "J400000061",
                TipoPerfil = "ERP_CLINICA",
                FormatoEmision = "FORMA_LIBRE",
                HabilitarModuloLicores = false
            }
        );

        ctx.Usuarios.Add(new Usuario
        {
            Id = 1,
            Username = "admin",
            Rol = "AdministradorSistema",
            PasswordHash = "hash",
            Activo = true
        });
        ctx.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 17, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 6, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );

        ctx.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );
        ctx.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });

        ctx.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 17, CodigoCuenta = "4.1.1.1.01", NombreCuenta = "Ventas Gravadas", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 17, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Terceros", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 17, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true }
        );

        ctx.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 10, EmpresaId = 17, NombreConcepto = "Ventas Generales", TipoOperacion = "VENTA", CuentaContable = "4.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 11, EmpresaId = 17, NombreConcepto = "Honorarios Pasivo", TipoOperacion = "VENTA", CuentaContable = "2.1.1.1.08", CuentaContableId = 2 }
        );

        ctx.TasaDeCambio.Add(new TasaDeCambio
        {
            EmpresaId = 17,
            MonedaOrigen = "USD",
            MonedaDestino = "VES",
            Tasa = tasaBcv,
            FechaVigencia = hoy
        });

        ctx.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 17,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = new DateTime(hoy.Year, hoy.Month, 1),
            FechaFin = new DateTime(hoy.Year, hoy.Month, 1).AddMonths(1).AddTicks(-1),
            Estado = "Abierto",
            Cerrado = false
        });

        ctx.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 17,
            Usuario = "admin",
            IsAbierta = true,
            CuentaContableId = 3,
            FechaApertura = hoy
        });

        ctx.Clientes.Add(new Cliente
        {
            Id = 90,
            EmpresaId = 17,
            Nombre = "CLIENTE PRUEBA",
            Rif = "V15222333",
            TipoIdentificacion = "CI",
            Direccion = "MATURIN",
            Pais = "VE"
        });

        await ctx.SaveChangesAsync();
    }

    private static ProductosController CrearProductosControllerConJson(TytedContext ctx, object bodyObj)
    {
        var json = JsonSerializer.Serialize(bodyObj);
        var httpCtx = new DefaultHttpContext { User = CrearUsuario() };
        httpCtx.Request.ContentType = "application/json";
        var bytes = Encoding.UTF8.GetBytes(json);
        httpCtx.Request.Body = new MemoryStream(bytes);
        httpCtx.Request.ContentLength = bytes.Length;

        return new ProductosController(ctx, new EmpresaAccessService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = httpCtx }
        };
    }

    [Fact]
    public async Task EmpresaController_ModuloLicores_PermitidoEnComercialYForzadoFalseEnClinica()
    {
        await using var ctx = CrearContexto();
        await SembrarBaseComercialAsync(ctx);

        var empCtrl = new EmpresaController(ctx, new EmpresaAccessService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "AdministradorSistema") } }
        };

        // Intentar activar HabilitarModuloLicores en ERP_CLINICA -> fuerza false y limpia licencia
        var clinicaUpd = new Empresa
        {
            Id = 6,
            RazonSocial = "Clinica Demo C.A.",
            RIF = "J400000061",
            TipoPerfil = "ERP_CLINICA",
            FormatoEmision = "FORMA_LIBRE",
            TipoContribuyente = "Ordinario",
            HabilitarModuloLicores = true,
            NumeroLicenciaLicores = "LIC-INDEBIDA"
        };
        var resClin = await empCtrl.UpdateEmpresa(clinicaUpd);
        Assert.IsType<OkObjectResult>(resClin);

        var clinEnBd = await ctx.Empresa.AsNoTracking().FirstAsync(e => e.Id == 6);
        Assert.False(clinEnBd.HabilitarModuloLicores);
        Assert.Null(clinEnBd.NumeroLicenciaLicores);

        // Activar en ERP_COMERCIAL -> persiste true y licencia
        var comUpd = new Empresa
        {
            Id = 17,
            RazonSocial = "Bodegon El Navegante C.A.",
            RIF = "J501234567",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "MAQUINA_FISCAL",
            TipoContribuyente = "Ordinario",
            HabilitarModuloLicores = true,
            NumeroLicenciaLicores = "LIC-NAV-2026-99"
        };
        Assert.IsType<OkObjectResult>(await empCtrl.UpdateEmpresa(comUpd));

        var comEnBd = await ctx.Empresa.AsNoTracking().FirstAsync(e => e.Id == 17);
        Assert.True(comEnBd.HabilitarModuloLicores);
        Assert.Equal("LIC-NAV-2026-99", comEnBd.NumeroLicenciaLicores);
    }

    [Fact]
    public async Task ImportarTsv_ComasDecimalesYCamposLicores_DryRunLuegoPersisteConStockCero()
    {
        await using var ctx = CrearContexto();
        await SembrarBaseComercialAsync(ctx, tasaBcv: 50m);

        var tsv = string.Join("\r\n",
            "CodigoProd\tDescripcion\tDescripcionCorta\tCodigoBarras\tCategoria\tPorcentajeIVA\tNaturalezaItem\tConceptoVenta\tCostoBaseUSD\tStockMinimo\tPermiteDesglose\tManejaImpuestoLicor\tCapacidadLitros\tUnidadCapacidad\tGradosAlcohol\tOrigenEspecie\tUnidad\tEquivalencia\tCodigoBarrasUnidad\tPrecio1USD\tAlertaRevision",
            "NAV-100\tWHISKY OLD PARR 12 ANOS IMPORTADO 750ML\tOLD PARR 12A 750ML\t5000281015248\tLICORES\t16\tPRODUCTO\t4.1.1.1.01\t9,0652\t6\tFALSE\tTRUE\t0,7500\tLTS\t40,00\tIMPORTADO\tUNIDAD\t1\t5000281015248\t9,97\tOK");

        // 1. DryRun = true -> valida sin guardar en BD
        var ctrlDry = CrearProductosControllerConJson(ctx, new
        {
            empresaId = 17,
            csvTexto = tsv,
            dryRun = true,
            autoCrearCategorias = true,
            autoCrearUnidades = true
        });
        var okDry = Assert.IsType<OkObjectResult>(await ctrlDry.ImportarCsv(17, dryRun: true));
        var resDry = Assert.IsType<ImportarProductosResultadoDto>(okDry.Value);

        Assert.True(resDry.Valido);
        Assert.Equal("TAB", resDry.SeparadorDetectado);
        Assert.Equal(1, resDry.Nuevos);
        Assert.Contains("LICORES", resDry.CategoriasACrear);
        Assert.Empty(await ctx.Productos.ToListAsync());

        // 2. DryRun = false -> persiste producto, categoría automática y campos licores con StockActual == 0
        var ctrlSave = CrearProductosControllerConJson(ctx, new
        {
            empresaId = 17,
            csvTexto = tsv,
            dryRun = false,
            autoCrearCategorias = true,
            autoCrearUnidades = true
        });
        var okSave = Assert.IsType<OkObjectResult>(await ctrlSave.ImportarCsv(17, dryRun: false));
        var resSave = Assert.IsType<ImportarProductosResultadoDto>(okSave.Value);
        Assert.True(resSave.Valido);
        Assert.Equal(1, resSave.Nuevos);

        var prod = await ctx.Productos.Include(p => p.UnidadesDeVenta).FirstAsync(p => p.CodigoProd == "NAV-100");
        Assert.Equal("OLD PARR 12A 750ML", prod.DescripcionCorta);
        Assert.Equal(9.0652m, prod.CostoUnitarioBase);
        Assert.Equal(0m, prod.StockActual);
        Assert.Equal(0.7500m, prod.CapacidadLitros);
        Assert.Equal("LTS", prod.UnidadCapacidad);
        Assert.Equal(40.00m, prod.GradosAlcohol);
        Assert.Equal("IMPORTADO", prod.OrigenEspecie);
        Assert.True(prod.ManejaImpuestoLicor);
        var uni = Assert.Single(prod.UnidadesDeVenta);
        Assert.Equal(9.97m, uni.PrecioMonedaBase);
        Assert.Equal(498.50m, uni.PrecioMonedaExt);

        // PrevalidarVentaFiscalAsync usa DescripcionCorta para ticket térmico cuando existe
        prod.StockActual = 10m;
        await ctx.SaveChangesAsync();
        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
        var preval = await ventaSvc.PrevalidarVentaFiscalAsync(new Venta
        {
            EmpresaId = 17,
            ClienteId = 90,
            CajaSesionId = 1,
            TasaDeCambio = 50m,
            FormatoEmision = "MAQUINA_FISCAL",
            MetodoPago = "EFECTIVO_VES",
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "NAV-100", IdProductoUnidad = uni.IdProductoUnidad, Cantidad = 1m, PrecioUnitarioMonedaBase = 9.97m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 11.57m, MontoMonedaExt = 578.26m, TasaDeCambio = 50m }
            }
        }, 1, "admin");
        Assert.Equal("OLD PARR 12A 750ML", preval.PayloadAgente.Items[0].Descripcion);
    }

    [Fact]
    public async Task ImportarCsv_MultiplesPresentaciones_AgrupaYCalculaBsConTasaBcv()
    {
        await using var ctx = CrearContexto();
        await SembrarBaseComercialAsync(ctx, tasaBcv: 60m);

        var csv = string.Join("\r\n",
            "CodigoProd;Descripcion;Categoria;PorcentajeIVA;NaturalezaItem;ConceptoVenta;CostoBaseUSD;StockMinimo;Unidad;Equivalencia;CodigoBarrasUnidad;Precio1USD;Precio2USD",
            "NAV-200;CERVEZA PILSEN LATA 355ML;CERVEZAS;16;PRODUCTO;4.1.1.1.01;0.7500;48;UNIDAD;1;7591002100018;1.20;1.15",
            "NAV-200;CERVEZA PILSEN LATA 355ML;CERVEZAS;16;PRODUCTO;4.1.1.1.01;0.7500;48;CAJA;24;7591002100025;26.40;25.20");

        var res = await ProductoImportacionService.ProcesarAsync(ctx, new ImportarProductosCsvOpciones
        {
            EmpresaId = 17,
            CsvTexto = csv,
            DryRun = false,
            AutoCrearCategorias = true,
            AutoCrearUnidades = true
        });

        Assert.True(res.Valido);
        Assert.Equal(2, res.TotalFilas);
        Assert.Equal(1, res.TotalProductos);
        Assert.Equal(1, res.Nuevos);
        Assert.Contains("CAJA", res.UnidadesACrear);

        var prod = await ctx.Productos.Include(p => p.UnidadesDeVenta).FirstAsync(p => p.CodigoProd == "NAV-200");
        Assert.Equal(2, prod.UnidadesDeVenta.Count);

        var uni = prod.UnidadesDeVenta.First(u => u.NombreUnidad == "UNIDAD");
        var caja = prod.UnidadesDeVenta.First(u => u.NombreUnidad == "CAJA");
        Assert.Equal(1m, uni.CantidadEquivalente);
        Assert.Equal(72.00m, uni.PrecioMonedaExt); // 1.20 * 60
        Assert.Equal(24m, caja.CantidadEquivalente);
        Assert.Equal(1584.00m, caja.PrecioMonedaExt); // 26.40 * 60
    }

    [Fact]
    public async Task ImportarCsv_UpsertPreservaStockActualYPresentacionesPrevias()
    {
        await using var ctx = CrearContexto();
        await SembrarBaseComercialAsync(ctx, tasaBcv: 50m);

        var cat = new Categoria { IdCategoria = 5, EmpresaId = 17, Nombre = "VIVERES" };
        var uniCaja = new UnidadMedida { IdUnidad = 2, NombreUnidad = "CAJA", CodigoUnece = "BX" };
        ctx.Categorias.Add(cat);
        ctx.UnidadesMedida.Add(uniCaja);

        var prodExist = new Producto
        {
            CodigoProd = "NAV-300",
            EmpresaId = 17,
            CodigoProv = 1,
            Descripcion = "HARINA ANTERIOR",
            IdCategoria = 5,
            IdTasaIVA = 1,
            NaturalezaItem = "PRODUCTO",
            ControlaInventario = true,
            StockActual = 15m,
            CostoUnitarioBase = 0.80m
        };
        ctx.Productos.Add(prodExist);
        ctx.ProductosUnidad.AddRange(
            new ProductosUnidad { IdProductoUnidad = 50, CodigoProd = "NAV-300", IdUnidad = 1, NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, PrecioMonedaBase = 1.10m },
            new ProductosUnidad { IdProductoUnidad = 51, CodigoProd = "NAV-300", IdUnidad = 2, NombreUnidad = "CAJA", CantidadEquivalente = 20m, PrecioMonedaBase = 21.00m }
        );
        await ctx.SaveChangesAsync();

        var csvUpsert = string.Join("\r\n",
            "CodigoProd;Descripcion;Categoria;PorcentajeIVA;NaturalezaItem;ConceptoVenta;CostoBaseUSD;Unidad;Equivalencia;Precio1USD",
            "NAV-300;HARINA PAN ACTUALIZADA 1KG;VIVERES;0;PRODUCTO;4.1.1.1.01;0.95;UNIDAD;1;1.35");

        var res = await ProductoImportacionService.ProcesarAsync(ctx, new ImportarProductosCsvOpciones
        {
            EmpresaId = 17,
            CsvTexto = csvUpsert,
            DryRun = false,
            Modo = "UPSERT"
        });

        Assert.True(res.Valido);
        Assert.Equal(1, res.Actualizados);

        var act = await ctx.Productos.Include(p => p.UnidadesDeVenta).FirstAsync(p => p.CodigoProd == "NAV-300");
        Assert.Equal("HARINA PAN ACTUALIZADA 1KG", act.Descripcion);
        Assert.Equal(15m, act.StockActual); // Intacto
        Assert.Equal(2, act.UnidadesDeVenta.Count); // Conserva CAJA sin borrarla
        Assert.Equal(1.35m, act.UnidadesDeVenta.First(u => u.NombreUnidad == "UNIDAD").PrecioMonedaBase);
        Assert.Equal(21.00m, act.UnidadesDeVenta.First(u => u.NombreUnidad == "CAJA").PrecioMonedaBase);
    }

    [Fact]
    public async Task ImportarCsv_PreciosIncluyenIva_DesglosaBaseCorrectamente()
    {
        await using var ctx = CrearContexto();
        await SembrarBaseComercialAsync(ctx, tasaBcv: 50m);

        var csv = string.Join("\r\n",
            "CodigoProd;Descripcion;Categoria;PorcentajeIVA;Unidad;Equivalencia;Precio1USD",
            "NAV-400;LICOR CON IVA INCLUIDO;LICORES;16;UNIDAD;1;11.60");

        var res = await ProductoImportacionService.ProcesarAsync(ctx, new ImportarProductosCsvOpciones
        {
            EmpresaId = 17,
            CsvTexto = csv,
            DryRun = false,
            PreciosIncluyenIva = true
        });

        Assert.True(res.Valido);
        var prod = await ctx.Productos.Include(p => p.UnidadesDeVenta).FirstAsync(p => p.CodigoProd == "NAV-400");
        var u = Assert.Single(prod.UnidadesDeVenta);
        Assert.Equal(10.00m, u.PrecioMonedaBase);
    }

    [Fact]
    public async Task ImportarCsv_ValidacionesBloqueantes_RechazaYNoGrabaNingunaFila()
    {
        await using var ctx = CrearContexto();
        await SembrarBaseComercialAsync(ctx);

        // Sembrar producto existente en empresa 6 con código ocupado
        ctx.Categorias.Add(new Categoria { IdCategoria = 99, EmpresaId = 6, Nombre = "FARMACIA" });
        ctx.Productos.Add(new Producto
        {
            CodigoProd = "OCUPADO-01",
            EmpresaId = 6,
            CodigoProv = 1,
            Descripcion = "OTRA EMPRESA",
            IdCategoria = 99,
            IdTasaIVA = 1,
            NaturalezaItem = "PRODUCTO"
        });
        await ctx.SaveChangesAsync();

        var csv = string.Join("\r\n",
            "CodigoProd;Descripcion;CodigoBarras;Categoria;PorcentajeIVA;NaturalezaItem;ConceptoVenta;Unidad;Equivalencia;Precio1USD",
            "NAV-VALIDO;PRODUCTO QUE NO DEBE GRABARSE;7590001000011;LICORES;16;PRODUCTO;4.1.1.1.01;UNIDAD;1;5.00",
            "OCUPADO-01;CODIGO DE OTRA EMPRESA;7590001000028;LICORES;16;PRODUCTO;4.1.1.1.01;UNIDAD;1;5.00",
            "NAV-SCI;BARRAS EN NOTACION CIENTIFICA;7.59E+12;LICORES;16;PRODUCTO;4.1.1.1.01;UNIDAD;1;5.00",
            "NAV-CTA21;CUENTA PASIVO PARA PRODUCTO;7590001000035;LICORES;16;PRODUCTO;2.1.1.1.08;UNIDAD;1;5.00");

        var ctrl = CrearProductosControllerConJson(ctx, new
        {
            empresaId = 17,
            csvTexto = csv,
            dryRun = false
        });

        var action = await ctrl.ImportarCsv(17, dryRun: false);
        var bad = Assert.IsType<BadRequestObjectResult>(action);
        var res = Assert.IsType<ImportarProductosResultadoDto>(bad.Value);

        Assert.False(res.Valido);
        Assert.Contains(res.Errores, e => e.CodigoProd == "OCUPADO-01" && e.Mensaje.Contains("otra empresa", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(res.Errores, e => e.CodigoProd == "NAV-SCI" && e.Mensaje.Contains("notación científica", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(res.Errores, e => e.CodigoProd == "NAV-CTA21" && e.Mensaje.Contains("2.1", StringComparison.OrdinalIgnoreCase));

        // Todo-o-nada: NAV-VALIDO tampoco se debe haber guardado
        Assert.False(await ctx.Productos.AnyAsync(p => p.EmpresaId == 17));
    }
}
