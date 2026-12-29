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

public class EmpresaMargenesYMetodosPagoTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int usuarioId = 1, string username = "admin", string rol = "AdminEmpresa")
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<EmpresaController> CrearControllerAsync(TytedContext ctx)
    {
        ctx.Empresa.Add(new Empresa
        {
            Id = 98,
            RazonSocial = "Bodegón Test C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "TICKET_NO_FISCAL"
        });
        ctx.Usuarios.Add(new Usuario
        {
            Id = 1,
            Username = "admin",
            Rol = "AdminEmpresa",
            PasswordHash = "hash",
            Activo = true
        });
        ctx.UsuariosEmpresas.Add(new UsuarioEmpresa
        {
            UsuarioId = 1,
            EmpresaId = 98,
            RolEnEmpresa = "AdminEmpresa",
            Activo = true
        });
        await ctx.SaveChangesAsync();

        return new EmpresaController(ctx, new EmpresaAccessService(ctx))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "admin", "AdminEmpresa") }
            }
        };
    }

    [Fact]
    public async Task UpdateYGetEmpresa_PersisteSinStockLicoresMargenesNoJerarquicosYMetodosPago()
    {
        using var ctx = CrearContexto();
        var ctrl = await CrearControllerAsync(ctx);

        var metodosJson = """
        [
          {"codigo":"EFECTIVO_USD","label":"Efectivo USD ($)","moneda":"USD","activo":true,"orden":2,"requiereBanco":false,"requiereRef":false},
          {"codigo":"EFECTIVO_VES","label":"Efectivo Bs.","moneda":"VES","activo":true,"orden":1,"requiereBanco":false,"requiereRef":false},
          {"codigo":"BIOPAGO","label":"Biopago BDV (Bs.)","moneda":"VES","activo":true,"orden":3,"requiereBanco":true,"requiereRef":false}
        ]
        """;

        var resPut = await ctrl.UpdateEmpresa(new Empresa
        {
            Id = 98,
            RazonSocial = "Bodegón Test C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "TICKET_NO_FISCAL",
            FormatoPapelNoFiscal = "carta",
            PermitirFacturarSinStock = true,
            HabilitarModuloLicores = true,
            NumeroLicenciaLicores = "LIC-98",
            MargenPrecio1Defecto = 10m,
            MargenPrecio2Defecto = 6m,
            MargenPrecio3Defecto = 15m, // No jerárquico: P3 > P1 > P2 permitido
            MetodoCalculoMargen = "SOBRE_COSTO",
            MetodosPagoConfigJson = metodosJson,
            MetodoPagoDefecto = "BIOPAGO"
        });
        Assert.IsType<OkObjectResult>(resPut);

        var resGet = await ctrl.GetEmpresas();
        var okGet = Assert.IsType<OkObjectResult>(resGet.Result);
        var lista = Assert.IsAssignableFrom<IEnumerable<Empresa>>(okGet.Value);
        var emp = Assert.Single(lista, e => e.Id == 98);

        Assert.Equal("TICKET_NO_FISCAL", emp.FormatoEmision);
        Assert.Equal("CARTA", emp.FormatoPapelNoFiscal);
        Assert.True(emp.PermitirFacturarSinStock);
        Assert.True(emp.HabilitarModuloLicores);
        Assert.Equal("LIC-98", emp.NumeroLicenciaLicores);
        Assert.Equal(10m, emp.MargenPrecio1Defecto);
        Assert.Equal(6m, emp.MargenPrecio2Defecto);
        Assert.Equal(15m, emp.MargenPrecio3Defecto);
        Assert.Equal("SOBRE_COSTO", emp.MetodoCalculoMargen);
        Assert.Equal("BIOPAGO", emp.MetodoPagoDefecto);
        Assert.Contains("BIOPAGO", emp.MetodosPagoConfigJson);
    }

    [Fact]
    public async Task UpdateEmpresa_RechazaTodosLosMetodosInactivos_YAutoseleccionaDefectoSiEstaInactivo()
    {
        using var ctx = CrearContexto();
        var ctrl = await CrearControllerAsync(ctx);

        var todosInactivosJson = """
        [
          {"codigo":"EFECTIVO_USD","label":"Efectivo USD","moneda":"USD","activo":false,"orden":1},
          {"codigo":"EFECTIVO_VES","label":"Efectivo Bs.","moneda":"VES","activo":false,"orden":2}
        ]
        """;

        var bad = await ctrl.UpdateEmpresa(new Empresa
        {
            Id = 98,
            RazonSocial = "Bodegón Test C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "FORMA_LIBRE",
            MetodosPagoConfigJson = todosInactivosJson,
            MetodoPagoDefecto = "EFECTIVO_USD"
        });
        var badReq = Assert.IsType<BadRequestObjectResult>(bad);
        Assert.Contains("al menos un método", badReq.Value?.ToString(), StringComparison.OrdinalIgnoreCase);

        var mixtoJson = """
        [
          {"codigo":"EFECTIVO_USD","label":"Efectivo USD","moneda":"USD","activo":false,"orden":1},
          {"codigo":"PAGO_MOVIL","label":"Pago Móvil","moneda":"VES","activo":true,"orden":2},
          {"codigo":"EFECTIVO_VES","label":"Efectivo Bs.","moneda":"VES","activo":true,"orden":3}
        ]
        """;

        var ok = await ctrl.UpdateEmpresa(new Empresa
        {
            Id = 98,
            RazonSocial = "Bodegón Test C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "FORMA_LIBRE",
            MetodosPagoConfigJson = mixtoJson,
            MetodoPagoDefecto = "EFECTIVO_USD" // está inactivo -> debe normalizar al primero activo (PAGO_MOVIL)
        });
        Assert.IsType<OkObjectResult>(ok);

        var emp = await ctx.Empresa.AsNoTracking().SingleAsync(e => e.Id == 98);
        Assert.Equal("PAGO_MOVIL", emp.MetodoPagoDefecto);
    }

    [Fact]
    public async Task UpdateEmpresa_RechazaMargenVentaMayorOIgualA100()
    {
        using var ctx = CrearContexto();
        var ctrl = await CrearControllerAsync(ctx);

        var bad = await ctrl.UpdateEmpresa(new Empresa
        {
            Id = 98,
            RazonSocial = "Bodegón Test C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            MetodoCalculoMargen = "MARGEN_VENTA",
            MargenPrecio1Defecto = 100m
        });
        Assert.IsType<BadRequestObjectResult>(bad);
    }

    [Fact]
    public async Task CreateEmpresa_DeserializaPayloadFrontendConMargenesNullYMetodosJson_RetornaOk()
    {
        using var ctx = CrearContexto();
        var ctrl = await CrearControllerAsync(ctx);

        var jsonPayload = """
        {
          "razonSocial": "LICORES Y VIVERES NUEVA CAMPIÑA, C.A.",
          "rif": "J305076308",
          "direccion": "",
          "telefono": "",
          "email": "",
          "tipoContribuyente": "Ordinario",
          "tasaRetencionIvaDefecto": 0,
          "tipoPerfil": "ERP_COMERCIAL",
          "formatoEmision": "FORMA_LIBRE",
          "habilitarCashea": false,
          "habilitarModuloLicores": false,
          "numeroLicenciaLicores": null,
          "permitirFacturarSinStock": false,
          "momentoRetencionIslrDefecto": "ABONO_EN_CUENTA",
          "incluirFechaOperacionXml": false,
          "urlAgenteFiscal": "http://localhost:5180",
          "apiKeyAgenteFiscal": "",
          "serialMaquinaFiscal": "",
          "puertoComFiscal": "COM3",
          "margenPrecio1Defecto": null,
          "margenPrecio2Defecto": null,
          "margenPrecio3Defecto": null,
          "metodoCalculoMargen": "SOBRE_COSTO",
          "metodosPagoConfigJson": "[{\"codigo\":\"EFECTIVO_USD\",\"label\":\"Efectivo USD ($)\",\"moneda\":\"USD\",\"activo\":true,\"orden\":1}]",
          "metodoPagoDefecto": "EFECTIVO_USD"
        }
        """;

        var opts = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var empresa = System.Text.Json.JsonSerializer.Deserialize<Empresa>(jsonPayload, opts);
        Assert.NotNull(empresa);

        var res = await ctrl.CreateEmpresa(empresa!);
        var ok = Assert.IsType<OkObjectResult>(res.Result);
        var creada = Assert.IsType<Empresa>(ok.Value);
        Assert.Equal("LICORES Y VIVERES NUEVA CAMPIÑA, C.A.", creada.RazonSocial);
        Assert.Equal("J305076308", creada.RIF);
        Assert.Null(creada.MargenPrecio1Defecto);
        Assert.Equal("EFECTIVO_USD", creada.MetodoPagoDefecto);

        // Para ERP_COMERCIAL debe crear Cliente Eventual automáticamente
        var eventual = await ctx.Clientes.AsNoTracking().FirstOrDefaultAsync(c => c.EmpresaId == creada.Id);
        Assert.NotNull(eventual);
    }

    [Fact]
    public async Task UpdateEmpresa_ValidaFormatoPapelNoFiscal_YLoFuerzaA80MmFueraDeErpComercial()
    {
        using var ctx = CrearContexto();
        var ctrl = await CrearControllerAsync(ctx);

        var invalido = await ctrl.UpdateEmpresa(new Empresa
        {
            Id = 98,
            RazonSocial = "Bodegón Test C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            FormatoEmision = "TICKET_NO_FISCAL",
            FormatoPapelNoFiscal = "OFICIO"
        });
        Assert.IsType<BadRequestObjectResult>(invalido);

        var okClinica = await ctrl.UpdateEmpresa(new Empresa
        {
            Id = 98,
            RazonSocial = "Clínica Test C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_CLINICA",
            FormatoEmision = "FORMA_LIBRE",
            FormatoPapelNoFiscal = "CARTA"
        });
        Assert.IsType<OkObjectResult>(okClinica);

        var empClinica = await ctx.Empresa.AsNoTracking().SingleAsync(e => e.Id == 98);
        Assert.Equal("80MM", empClinica.FormatoPapelNoFiscal);
    }
}
