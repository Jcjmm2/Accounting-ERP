using System.Security.Claims;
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

public class ValidarSupervisorPosTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearUsuario(int usuarioId, string username, string rol)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<(TytedContext ctx, VentasController ctrl)> PrepararControladorAsync()
    {
        var ctx = CrearContexto();
        ctx.Empresa.Add(new Empresa
        {
            Id = 95,
            RazonSocial = "Bodegón POS C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL"
        });

        ctx.Usuarios.AddRange(
            new Usuario
            {
                Id = 1,
                Username = "cajero1",
                NombreCompleto = "María Cajera",
                Rol = "FacturacionCaja",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Cajero123!"),
                Activo = true
            },
            new Usuario
            {
                Id = 2,
                Username = "admin.pos",
                NombreCompleto = "Carlos Supervisor",
                Rol = "AdminEmpresa",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Sup12345!"),
                Activo = true
            },
            new Usuario
            {
                Id = 3,
                Username = "superadmin",
                NombreCompleto = "Root Sistema",
                Rol = "AdministradorSistema",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Root999!"),
                Activo = true
            }
        );

        ctx.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 95, RolEnEmpresa = "FacturacionCaja", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 95, RolEnEmpresa = "AdminEmpresa", Activo = true }
        );

        await ctx.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
        var ctrl = new VentasController(ventaSvc, ctx, motor, new EmpresaAccessService(ctx), new LibroVentasService(ctx))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = CrearUsuario(1, "cajero1", "FacturacionCaja") }
            }
        };

        return (ctx, ctrl);
    }

    [Fact]
    public async Task ValidarSupervisor_CredencialesValidasAdminEmpresaYGlobal_Retorna200()
    {
        var (ctx, ctrl) = await PrepararControladorAsync();
        await using var _ = ctx;

        var res1 = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "ADMIN.POS",
            Clave = "Sup12345!",
            Motivo = "Cambio a Nivel 2"
        });
        var ok1 = Assert.IsType<OkObjectResult>(res1);
        Assert.Contains("admin.pos", ok1.Value?.ToString());
        Assert.Contains("Carlos Supervisor", ok1.Value?.ToString());

        var res2 = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "superadmin",
            Clave = "Root999!",
            Motivo = "Precio manual"
        });
        var ok2 = Assert.IsType<OkObjectResult>(res2);
        Assert.Contains("superadmin", ok2.Value?.ToString());
    }

    [Fact]
    public async Task ValidarSupervisor_ContrasenaIncorrecta_Retorna401()
    {
        var (ctx, ctrl) = await PrepararControladorAsync();
        await using var _ = ctx;

        var res = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "admin.pos",
            Clave = "ClaveEquivocada"
        });
        var unauth = Assert.IsType<UnauthorizedObjectResult>(res);
        Assert.Equal(401, unauth.StatusCode);
    }

    [Fact]
    public async Task ValidarSupervisor_UsuarioCajeroSinRolSupervisor_Retorna403()
    {
        var (ctx, ctrl) = await PrepararControladorAsync();
        await using var _ = ctx;

        var res = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "cajero1",
            Clave = "Cajero123!"
        });
        var obj = Assert.IsType<ObjectResult>(res);
        Assert.Equal(403, obj.StatusCode);
    }

    [Fact]
    public async Task RegistrarVentaPos_FuerzaIvaDesdeBd_YExigeTokenSupervisorParaP2OManual()
    {
        var (ctx, ctrl) = await PrepararControladorAsync();
        await using var _ = ctx;

        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);

        ctx.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 95,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = inicioMes,
            FechaFin = inicioMes.AddMonths(1).AddTicks(-1),
            Estado = "Abierto",
            Cerrado = false
        });
        ctx.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 95, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 95, CodigoCuenta = "1.1.3.01", NombreCuenta = "CxC", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 95, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Debito", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 95, CodigoCuenta = "4.1.1", NombreCuenta = "Ventas", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true }
        );
        ctx.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 1, EmpresaId = 95, NombreConcepto = "Ventas", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 2, EmpresaId = 95, NombreConcepto = "CAJA_PRINCIPAL", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 3, EmpresaId = 95, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 4, EmpresaId = 95, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 3 }
        );
        ctx.TasasIVA.Add(new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m });
        ctx.UnidadesMedida.Add(new UnidadMedida { IdUnidad = 1, NombreUnidad = "UNIDAD", CodigoUnece = "NIU" });
        ctx.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 95, Nombre = "BEBIDAS" });
        ctx.Productos.Add(new Producto
        {
            CodigoProd = "ZULIA01",
            EmpresaId = 95,
            Descripcion = "CERVEZA ZULIA 295ML",
            IdCategoria = 1,
            IdTasaIVA = 2,
            StockActual = 100m,
            ControlaInventario = true,
            NaturalezaItem = "PRODUCTO",
            ConceptoOperacionalId = 1
        });
        ctx.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 701,
            CodigoProd = "ZULIA01",
            IdUnidad = 1,
            NombreUnidad = "UNIDAD",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 0.8621m, // 10 x 0.8621 x 1.16 = $10.00 exactos
            Precio2MonedaBase = 0.7500m
        });
        ctx.Clientes.Add(new Cliente { Id = 50, EmpresaId = 95, Nombre = "CLIENT TEST", Rif = "V12345678", TipoIdentificacion = "CI" });
        ctx.CajaSesiones.Add(new CajaSesion { Id = 10, EmpresaId = 95, Usuario = "cajero1", IsAbierta = true, CuentaContableId = 1, FechaApertura = hoy });
        await ctx.SaveChangesAsync();

        // 1. Cajero intenta enviar P2 sin token de supervisor -> rechazado
        var rechazo = await ctrl.RegistrarVenta(new Venta
        {
            EmpresaId = 95,
            ClienteId = 50,
            TasaDeCambio = 950.6466m,
            FormatoEmision = "FORMA_LIBRE",
            NumeroControl = "00-000001",
            MetodoPago = "EFECTIVO_USD",
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 8.70m, MontoMonedaExt = 8270.63m } },
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "ZULIA01", IdProductoUnidad = 701, Cantidad = 10m, PrecioUnitarioMonedaBase = 0.7500m, TasaIVA = 16m, NivelPrecio = "P2" }
            }
        });
        var badReq = Assert.IsType<BadRequestObjectResult>(rechazo);
        Assert.Contains("Autorización requerida", badReq.Value?.ToString(), StringComparison.OrdinalIgnoreCase);

        // 2. Cajero valida supervisor y obtiene autorizacionToken HMAC
        var authRes = await ctrl.ValidarSupervisor(new ValidarSupervisorPosDto
        {
            EmpresaId = 95,
            Username = "admin.pos",
            Clave = "Sup12345!",
            Motivo = "P2 autorizado"
        });
        var authOk = Assert.IsType<OkObjectResult>(authRes);
        var jsonAuth = System.Text.Json.JsonSerializer.Serialize(authOk.Value);
        using var docAuth = System.Text.Json.JsonDocument.Parse(jsonAuth);
        var token = docAuth.RootElement.GetProperty("autorizacionToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));

        // 3. Cajero envía P1 (0.8621m) e intenta alterar TasaIVA a 0% -> servidor fuerza 16% de BD y suma $10.00 exactos
        var okRes = await ctrl.RegistrarVenta(new Venta
        {
            EmpresaId = 95,
            ClienteId = 50,
            TasaDeCambio = 950.6466m,
            FormatoEmision = "FORMA_LIBRE",
            NumeroControl = "00-000001",
            MetodoPago = "EFECTIVO_USD",
            AutorizacionPrecioToken = token,
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 10.00m, MontoMonedaExt = 9506.48m } },
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "ZULIA01", IdProductoUnidad = 701, Cantidad = 10m, PrecioUnitarioMonedaBase = 0.8621m, TasaIVA = 0m, NivelPrecio = "P1" }
            }
        });
        var okVenta = Assert.IsType<OkObjectResult>(okRes);
        var guardada = Assert.IsType<Venta>(okVenta.Value);
        Assert.Equal(10.00m, guardada.TotalMonedaBase);
        var det = Assert.Single(guardada.Detalles);
        Assert.Equal(16m, det.TasaIVA); // Forzado desde TasasIVA en BD
        Assert.Equal(0.8621m, det.PrecioUnitarioMonedaBase); // 4 decimales intactos

        // 4. Cajero con token HMAC válido emite venta P2 (0.7500m) -> servidor sella AutorizadoPorPrecio = admin.pos
        var okP2Res = await ctrl.RegistrarVenta(new Venta
        {
            EmpresaId = 95,
            ClienteId = 50,
            TasaDeCambio = 950.6466m,
            FormatoEmision = "FORMA_LIBRE",
            NumeroControl = "00-000002",
            MetodoPago = "EFECTIVO_USD",
            AutorizacionPrecioToken = token,
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 8.70m, MontoMonedaExt = 8270.63m } },
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "ZULIA01", IdProductoUnidad = 701, Cantidad = 10m, PrecioUnitarioMonedaBase = 0.7500m, TasaIVA = 16m, NivelPrecio = "P2", AutorizadoPorPrecio = "spoofed_user" }
            }
        });
        var okP2 = Assert.IsType<OkObjectResult>(okP2Res);
        var guardadaP2 = Assert.IsType<Venta>(okP2.Value);
        var detP2 = Assert.Single(guardadaP2.Detalles);
        Assert.Equal("P2", detP2.NivelPrecio);
        Assert.Equal("admin.pos", detP2.AutorizadoPorPrecio); // Verifica supervisor real del token, no spoofing
    }
}
