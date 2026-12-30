using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;
using static Tyted.API.Controllers.ProductosController;

namespace Tyted.Tests.Integracion;

public class ProductosYUnidadesTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int id, string username, string rol)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public async Task PostProducto_Y_ActualizarPreciosMasivo_CreaUnidades_Preserva4DecimalesUsd_YSincronizaBs()
    {
        await using var context = CrearContexto();
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Test", RIF = "J-10000001-1", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "almacen", Rol = "AlmacenCompras", Activo = true },
            new Usuario { Id = 2, Username = "caja", Rol = "FacturacionCaja", Activo = true });
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AlmacenCompras", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 1, RolEnEmpresa = "FacturacionCaja", Activo = true });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 1, Nombre = "FARMACIA", PorcentajeMargen = 30m });
        context.TasasIVA.Add(new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m });
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD" });
        context.ConceptosOperacionales.Add(new ConceptoOperacional
        {
            Id = 1, EmpresaId = 1, NombreConcepto = "Farmacia", TipoOperacion = "VENTA", CuentaContable = "4.1.1"
        });
        context.TasaDeCambio.Add(new TasaDeCambio
        {
            EmpresaId = 1, MonedaOrigen = "USD", MonedaDestino = "VES", Tasa = 50m, FechaVigencia = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var ctrlAlmacen = new ProductosController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "almacen", "AlmacenCompras") } }
        };

        var resCrear = await ctrlAlmacen.PostProducto(new ActualizarProductoCompletoDto
        {
            EmpresaId = 1,
            CodigoProd = "MED-001",
            Descripcion = "Acetaminofen 500mg",
            IdCategoria = 1,
            IdTasaIVA = 1,
            ConceptoOperacionalId = 1,
            CostoUnitarioBase = 2.50m,
            NaturalezaItem = "PRODUCTO",
            StockMinimo = 5m,
            Unidades = new List<UnidadPrecioDto>
            {
                new()
                {
                    IdUnidad = 1,
                    NombreUnidad = "UNIDAD",
                    CantidadEquivalente = 1m,
                    Precio1 = 5.555m,
                    Precio2 = 5.00m,
                    Precio3 = 4.50m
                }
            }
        });
        var created = Assert.IsType<CreatedAtActionResult>(resCrear.Result);
        var prod = await context.Productos.SingleAsync(p => p.CodigoProd == "MED-001");
        Assert.Equal(2.50m, prod.CostoUnitarioBase);

        var unidad = await context.ProductosUnidad.SingleAsync(u => u.CodigoProd == "MED-001");
        Assert.Equal(5.555m, unidad.PrecioMonedaBase);
        Assert.Equal(277.75m, unidad.PrecioMonedaExt);

        var resMasivo = await ctrlAlmacen.ActualizarPreciosMasivo(new List<Tyted.API.Controllers.ActualizarPrecioDTO>
        {
            new() { IdProductoUnidad = unidad.IdProductoUnidad, Precio1 = 6.126m, Precio2 = 5.50m, Precio3 = 5.00m }
        }, empresaId: 1);
        Assert.IsType<OkObjectResult>(resMasivo);

        await context.Entry(unidad).ReloadAsync();
        Assert.Equal(6.126m, unidad.PrecioMonedaBase);
        Assert.Equal(306.30m, unidad.PrecioMonedaExt);

        var ctrlCaja = new ProductosController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(2, "caja", "FacturacionCaja") } }
        };
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => ctrlCaja.ActualizarPreciosMasivo(
            new List<Tyted.API.Controllers.ActualizarPrecioDTO> { new() { IdProductoUnidad = unidad.IdProductoUnidad, Precio1 = 7m } },
            empresaId: 1));
    }

    [Fact]
    public async Task UnidadesMedidaController_HabilitaAdminEmpresaYAlmacenCompras_RechazaContador()
    {
        await using var context = CrearContexto();
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Test", RIF = "J-10000001-1", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "admin_emp", Rol = "AdminEmpresa", Activo = true },
            new Usuario { Id = 2, Username = "almacen", Rol = "AlmacenCompras", Activo = true },
            new Usuario { Id = 3, Username = "contador", Rol = "Contador", Activo = true });
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 1, RolEnEmpresa = "AlmacenCompras", Activo = true },
            new UsuarioEmpresa { UsuarioId = 3, EmpresaId = 1, RolEnEmpresa = "Contador", Activo = true });
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);

        var ctrlAdminEmp = new UnidadesMedidaController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "admin_emp", "AdminEmpresa") } }
        };
        var resAdmin = await ctrlAdminEmp.PostUnidad(new UnidadMedida { NombreUnidad = "ampolla" }, empresaId: 1);
        Assert.IsType<CreatedAtActionResult>(resAdmin.Result);

        var ctrlAlmacen = new UnidadesMedidaController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(2, "almacen", "AlmacenCompras") } }
        };
        var resAlmacen = await ctrlAlmacen.PostUnidad(new UnidadMedida { NombreUnidad = "blister" }, empresaId: 1);
        Assert.IsType<CreatedAtActionResult>(resAlmacen.Result);

        var ctrlContador = new UnidadesMedidaController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuario(3, "contador", "Contador") } }
        };
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ctrlContador.PostUnidad(new UnidadMedida { NombreUnidad = "caja" }, empresaId: 1));
    }
}
