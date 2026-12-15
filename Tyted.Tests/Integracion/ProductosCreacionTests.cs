using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class ProductosCreacionTests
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
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public void ProductosController_NoTieneRutasHttpPostAmbiguas()
    {
        var postAttrs = typeof(ProductosController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .SelectMany(m => m.GetCustomAttributes<HttpPostAttribute>().Select(a => (Method: m.Name, Template: a.Template ?? string.Empty)))
            .ToList();

        var sinRuta = postAttrs.Where(x => string.IsNullOrEmpty(x.Template)).ToList();
        Assert.Single(sinRuta);
        Assert.Equal(nameof(ProductosController.PostProducto), sinRuta[0].Method);
    }

    [Fact]
    public async Task PostProducto_EmpresaSinProveedores_CreaProveedorGenericoYGuardaHonorario()
    {
        await using var context = CrearContexto();

        context.Empresa.AddRange(
            new Empresa { Id = 6, RazonSocial = "Clínica Empresa 6", RIF = "J-60000000-6", TipoPerfil = "ERP_CLINICA" },
            new Empresa { Id = 7, RazonSocial = "Clínica Empresa 7", RIF = "J-70000000-7", TipoPerfil = "ERP_CLINICA" }
        );
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdministradorSistema", Activo = true });
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 6, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 7, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );
        context.TasasIVA.Add(new TasaIVA { IdTasaIVA = 1, Nombre = "Exento (0%)", Porcentaje = 0m });
        context.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD" });
        context.Categorias.AddRange(
            new Categoria { IdCategoria = 10, EmpresaId = 6, Nombre = "SERVICIOS ESPEC", PorcentajeMargen = 0m },
            new Categoria { IdCategoria = 11, EmpresaId = 7, Nombre = "SERVICIOS ESPEC", PorcentajeMargen = 0m }
        );
        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 20, EmpresaId = 6, NombreConcepto = "Honorarios Médicos", TipoOperacion = "VENTA", CuentaContable = "2.1.1.1.08" },
            new ConceptoOperacional { Id = 21, EmpresaId = 7, NombreConcepto = "Honorarios Médicos", TipoOperacion = "VENTA", CuentaContable = "2.1.1.1.08" }
        );
        await context.SaveChangesAsync();

        var ctrl = new ProductosController(context, new EmpresaAccessService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        var dto = new ProductosController.ActualizarProductoCompletoDto
        {
            EmpresaId = 6,
            CodigoProd = "HON001",
            Descripcion = "INFECTOLOGIA",
            IdCategoria = 10,
            IdTasaIVA = 1,
            NaturalezaItem = "HONORARIO",
            ConceptoOperacionalId = 20,
            TipoArt = "Servicio",
            Unidades = new List<ProductosController.UnidadPrecioDto>
            {
                new() { IdUnidad = 1, NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, Precio1 = 0m, Precio2 = 0m, Precio3 = 0m }
            }
        };

        var res = await ctrl.PostProducto(dto);
        var created = Assert.IsType<CreatedAtActionResult>(res.Result);
        var prod = Assert.IsType<Producto>(created.Value);
        Assert.Equal("HON001", prod.CodigoProd);
        Assert.True(prod.CodigoProv > 0);
        Assert.True(await context.Proveedores.AnyAsync(p => p.EmpresaId == 6 && p.CodigoProv == prod.CodigoProv));
        Assert.Single(await context.ProductosUnidad.Where(u => u.CodigoProd == "HON001").ToListAsync());

        // Código repetido en otra empresa devuelve 409 Conflict claro en lugar de 500
        var dtoOtraEmpresa = new ProductosController.ActualizarProductoCompletoDto
        {
            EmpresaId = 7,
            CodigoProd = "HON001",
            Descripcion = "INFECTOLOGIA 2",
            IdCategoria = 11,
            IdTasaIVA = 1,
            NaturalezaItem = "HONORARIO",
            ConceptoOperacionalId = 21,
            TipoArt = "Servicio",
            Unidades = new List<ProductosController.UnidadPrecioDto>
            {
                new() { IdUnidad = 1, NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, Precio1 = 50m }
            }
        };
        var dupRes = await ctrl.PostProducto(dtoOtraEmpresa);
        Assert.IsType<ConflictObjectResult>(dupRes.Result);
    }
}
