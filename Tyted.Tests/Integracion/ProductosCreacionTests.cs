using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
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
    public async Task PostProducto_Honorario211108_CodigoBarrasVacio_GuardaExitosamente_YRechazaCuenta41()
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
            new ConceptoOperacional { Id = 20, EmpresaId = 6, NombreConcepto = "Honorarios Médicos (Art. 10 LIVA)", TipoOperacion = "VENTA", CuentaContable = "2.1.1.1.08" },
            new ConceptoOperacional { Id = 21, EmpresaId = 6, NombreConcepto = "Servicios de Internet Satelital", TipoOperacion = "VENTA", CuentaContable = "4.1.1.1.01" },
            new ConceptoOperacional { Id = 22, EmpresaId = 7, NombreConcepto = "Honorarios Médicos (Art. 10 LIVA)", TipoOperacion = "VENTA", CuentaContable = "2.1.1.1.08" }
        );
        await context.SaveChangesAsync();

        var ctrl = new ProductosController(context, new EmpresaAccessService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // 1. Honorario válido con 2.1.1.1.08 y CodigoBarras vacío ("")
        var dtoValido = new ProductosController.ActualizarProductoCompletoDto
        {
            EmpresaId = 6,
            CodigoProd = "HON001",
            Descripcion = "INFECTOLOGIA",
            IdCategoria = 10,
            IdTasaIVA = 1,
            CodigoBarras = "   ",
            NaturalezaItem = "HONORARIO",
            ConceptoOperacionalId = 20,
            TipoArt = "Servicio",
            Unidades = new List<ProductosController.UnidadPrecioDto>
            {
                new() { IdUnidad = 1, NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, CodigoBarras = "", Precio1 = 0m, Precio2 = 0m, Precio3 = 0m }
            }
        };

        var res = await ctrl.PostProducto(dtoValido);
        var created = Assert.IsType<CreatedAtActionResult>(res.Result);
        var json = JsonDocument.Parse(JsonSerializer.Serialize(created.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })).RootElement;
        Assert.Equal("HON001", json.GetProperty("codigoProd").GetString());
        Assert.Equal(6, json.GetProperty("empresaId").GetInt32());

        var prodDb = await context.Productos.Include(p => p.UnidadesDeVenta).SingleAsync(p => p.CodigoProd == "HON001");
        Assert.Null(prodDb.CodigoBarras);
        var unidadDb = Assert.Single(prodDb.UnidadesDeVenta);
        Assert.Null(unidadDb.CodigoBarras);
        Assert.True(await context.Proveedores.AnyAsync(p => p.EmpresaId == 6 && p.CodigoProv == prodDb.CodigoProv));

        // 2. Honorario con cuenta de ingresos 4.1* debe rechazarse con 400 BadRequest
        var dtoCuenta41 = new ProductosController.ActualizarProductoCompletoDto
        {
            EmpresaId = 6,
            CodigoProd = "HON002",
            Descripcion = "CARDIOLOGIA",
            IdCategoria = 10,
            IdTasaIVA = 1,
            NaturalezaItem = "HONORARIO",
            ConceptoOperacionalId = 21,
            TipoArt = "Servicio",
            Unidades = new List<ProductosController.UnidadPrecioDto>
            {
                new() { IdUnidad = 1, NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, Precio1 = 50m }
            }
        };
        var badReq = await ctrl.PostProducto(dtoCuenta41);
        var badObj = Assert.IsType<BadRequestObjectResult>(badReq.Result);
        var badJson = JsonSerializer.Serialize(badObj.Value);
        Assert.Contains("2.1.1.1.08", badJson);

        // 3. Código repetido en otra empresa devuelve 409 Conflict claro
        var dtoOtraEmpresa = new ProductosController.ActualizarProductoCompletoDto
        {
            EmpresaId = 7,
            CodigoProd = "HON001",
            Descripcion = "INFECTOLOGIA 2",
            IdCategoria = 11,
            IdTasaIVA = 1,
            NaturalezaItem = "HONORARIO",
            ConceptoOperacionalId = 22,
            TipoArt = "Servicio",
            Unidades = new List<ProductosController.UnidadPrecioDto>
            {
                new() { IdUnidad = 1, NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, Precio1 = 50m }
            }
        };
        var dupRes = await ctrl.PostProducto(dtoOtraEmpresa);
        Assert.IsType<ConflictObjectResult>(dupRes.Result);
    }

    [Fact]
    public void DbInitializer_AseguraCuenta211108YConceptoVentaIdempotenteParaClinicasExistentes()
    {
        using var context = CrearContexto();
        context.Empresa.Add(new Empresa { Id = 6, RazonSocial = "Clínica Existente", RIF = "J-60000000-6", TipoPerfil = "ERP_CLINICA" });
        context.ConceptosOperacionales.Add(new ConceptoOperacional
        {
            EmpresaId = 6,
            NombreConcepto = "Servicios Médicos",
            TipoOperacion = "VENTA",
            CuentaContable = "4.1.1.1.01"
        });
        context.SaveChanges();

        DbInitializer.AsegurarCuentaHonorariosMedicos(context);
        DbInitializer.AsegurarCuentaHonorariosMedicos(context);

        var cuenta = context.CuentasContables.Single(c => c.EmpresaId == 6 && c.CodigoCuenta == "2.1.1.1.08");
        Assert.True(cuenta.Activa);
        Assert.True(cuenta.EsMovimiento);

        var conceptos21 = context.ConceptosOperacionales
            .Where(c => c.EmpresaId == 6 && c.TipoOperacion == "VENTA" && c.CuentaContable == "2.1.1.1.08")
            .ToList();
        Assert.Single(conceptos21);
    }
}
