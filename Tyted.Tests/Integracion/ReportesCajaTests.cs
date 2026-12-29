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

public class ReportesCajaTests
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
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static VentasController CrearController(TytedContext ctx, ClaimsPrincipal user)
    {
        var motor = new MotorAsientosAutomaticos(ctx, new AsientoContableService(ctx), new MappingContable());
        var ventaSvc = new VentaService(ctx, new CorrelativoService(ctx), motor, new BancosService(ctx));
        var access = new EmpresaAccessService(ctx);
        var ctrl = new VentasController(ventaSvc, ctx, motor, access, new LibroVentasService(ctx), null, new ReporteCajaService(ctx))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        return ctrl;
    }

    private static async Task SembrarEscenarioAsync(TytedContext ctx)
    {
        var hoy = FechaVenezuelaHelper.AhoraVenezuela();

        ctx.Empresa.Add(new Empresa
        {
            Id = 17,
            RazonSocial = "BODEGON EL NAVEGANTE C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Ordinario",
            FormatoEmision = "TICKET_NO_FISCAL"
        });

        ctx.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "admin_sys", Rol = "AdministradorSistema", PasswordHash = "h", Activo = true },
            new Usuario { Id = 2, Username = "maria_adm", Rol = "AdminEmpresa", PasswordHash = "h", Activo = true },
            new Usuario { Id = 3, Username = "cajero_a", Rol = "FacturacionCaja", PasswordHash = "h", Activo = true },
            new Usuario { Id = 4, Username = "cajero_b", Rol = "FacturacionCaja", PasswordHash = "h", Activo = true }
        );
        ctx.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 17, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 3, EmpresaId = 17, RolEnEmpresa = "FacturacionCaja", Activo = true },
            new UsuarioEmpresa { UsuarioId = 4, EmpresaId = 17, RolEnEmpresa = "FacturacionCaja", Activo = true }
        );

        ctx.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 17, Nombre = "LICORES" });
        ctx.Productos.AddRange(
            new Producto { CodigoProd = "RON01", EmpresaId = 17, Descripcion = "RON ANEJO 0.70L", IdCategoria = 1, IdTasaIVA = 1 },
            new Producto { CodigoProd = "CER01", EmpresaId = 17, Descripcion = "CERVEZA PACK", IdCategoria = 1, IdTasaIVA = 1 }
        );
        ctx.Clientes.Add(new Cliente
        {
            Id = 10,
            EmpresaId = 17,
            Nombre = "CLIENTE EVENTUAL",
            Rif = "V000000000",
            TipoIdentificacion = "RIF"
        });
        ctx.CuentasBancarias.Add(new CuentaBancaria
        {
            Id = 5,
            EmpresaId = 17,
            Banco = "BANESCO",
            NumeroCuenta = "0134000000000001",
            Moneda = "VES",
            Activa = true
        });

        ctx.CajaSesiones.AddRange(
            new CajaSesion
            {
                Id = 101,
                EmpresaId = 17,
                Usuario = "cajero_a",
                FechaApertura = hoy.AddHours(-4),
                FechaCierre = hoy.AddHours(-1),
                MontoAperturaUSD = 20m,
                MontoAperturaVES = 1000m,
                MontoCierreEfectivoUSD = 15m,
                ObservacionesCierre = "Cierre turno mañana",
                IsAbierta = false
            },
            new CajaSesion
            {
                Id = 102,
                EmpresaId = 17,
                Usuario = "cajero_b",
                FechaApertura = hoy.AddHours(-2),
                IsAbierta = true
            }
        );

        // Venta 1 (Contado Bs + Efectivo USD, tasa 50)
        // Subtotal 10 USD (500 Bs) + IVA 0 = 10 USD (500 Bs)
        // Pago: 5 USD ($5 = 250 Bs) + 250 Bs efectivo Bs = 500 Bs (exacto)
        ctx.Ventas.Add(new Venta
        {
            VentaId = 1001,
            EmpresaId = 17,
            CajaSesionId = 101,
            ClienteId = 10,
            Usuario = "cajero_a",
            FechaVenta = hoy.AddHours(-3),
            NumeroFactura = "NF-00000001",
            FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false,
            EstadoFiscal = "NO_FISCAL",
            Origen = "POS",
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 10m,
            TotalMonedaBase = 10m,
            TotalAPagarMonedaBase = 10m,
            SubtotalMonedaExt = 500m,
            TotalMonedaExt = 500m,
            TotalAPagarMonedaExt = 500m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 5m, MontoMonedaExt = 250m, TasaDeCambio = 1m },
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 5m, MontoMonedaExt = 250m, TasaDeCambio = 50m }
            },
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "RON01", NombreUnidad = "UNIDAD", Cantidad = 2m, PrecioUnitarioMonedaBase = 5m, SubtotalLineaMonedaBase = 10m, TotalLineaMonedaBase = 10m, SubtotalLineaMonedaExt = 500m, TotalLineaMonedaExt = 500m, DescripcionSnapshot = "RON ANEJO 0.70L" }
            }
        });

        // Venta 2 (Mixta con efectivo bruto entregado + vuelto + crédito)
        // Total: 20 USD (1000 Bs). Pago recibido bruto en EFECTIVO_VES: 600 Bs (12 USD), cuando crédito es 10 USD (500 Bs) -> neto cobrado = 500 Bs (10 USD), vuelto = 100 Bs (2 USD)
        ctx.Ventas.Add(new Venta
        {
            VentaId = 1002,
            EmpresaId = 17,
            CajaSesionId = 101,
            ClienteId = 10,
            Usuario = "cajero_a",
            FechaVenta = hoy.AddHours(-2),
            NumeroFactura = "00000001",
            FormatoEmision = "FORMA_LIBRE",
            EsDocumentoFiscal = true,
            EstadoFiscal = "EMITIDA",
            Origen = "POS",
            EsVentaMixta = true,
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 20m,
            TotalMonedaBase = 20m,
            TotalAPagarMonedaBase = 20m,
            SubtotalMonedaExt = 1000m,
            TotalMonedaExt = 1000m,
            TotalAPagarMonedaExt = 1000m,
            MontoInicialPagadoUSD = 10m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 12m, MontoMonedaExt = 600m, TasaDeCambio = 50m, CuentaBancariaId = 5 }
            },
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "RON01", NombreUnidad = "UNIDAD", Cantidad = 1m, PrecioUnitarioMonedaBase = 10m, SubtotalLineaMonedaBase = 10m, TotalLineaMonedaBase = 10m, SubtotalLineaMonedaExt = 500m, TotalLineaMonedaExt = 500m, DescripcionSnapshot = "RON ANEJO 0.70L" },
                new() { CodigoProd = "CER01", NombreUnidad = "CAJA", Cantidad = 2m, PrecioUnitarioMonedaBase = 5m, SubtotalLineaMonedaBase = 10m, TotalLineaMonedaBase = 10m, SubtotalLineaMonedaExt = 500m, TotalLineaMonedaExt = 500m, DescripcionSnapshot = "CERVEZA PACK" }
            }
        });

        // Venta 3: ANULADA_NO_FISCAL (NO debe sumar en facturado, pagos ni productos)
        ctx.Ventas.Add(new Venta
        {
            VentaId = 1003,
            EmpresaId = 17,
            CajaSesionId = 101,
            ClienteId = 10,
            Usuario = "cajero_a",
            FechaVenta = hoy.AddHours(-2),
            NumeroFactura = "NF-00000002",
            FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false,
            IsAnulada = true,
            EstadoFiscal = "ANULADA_NO_FISCAL",
            Origen = "POS",
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 99m,
            TotalMonedaBase = 99m,
            TotalAPagarMonedaBase = 99m,
            SubtotalMonedaExt = 4950m,
            TotalMonedaExt = 4950m,
            TotalAPagarMonedaExt = 4950m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "PAGO_MOVIL", MontoMonedaBase = 99m, MontoMonedaExt = 4950m, TasaDeCambio = 50m }
            },
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "RON01", NombreUnidad = "UNIDAD", Cantidad = 10m, PrecioUnitarioMonedaBase = 9.9m, SubtotalLineaMonedaBase = 99m, TotalLineaMonedaBase = 99m, SubtotalLineaMonedaExt = 4950m, TotalLineaMonedaExt = 4950m }
            }
        });

        // Venta 4 en sesión 102 de cajero_b
        ctx.Ventas.Add(new Venta
        {
            VentaId = 1004,
            EmpresaId = 17,
            CajaSesionId = 102,
            ClienteId = 10,
            Usuario = "cajero_b",
            FechaVenta = hoy.AddHours(-1),
            NumeroFactura = "NF-00000003",
            FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false,
            EstadoFiscal = "NO_FISCAL",
            Origen = "POS",
            TasaDeCambio = 50m,
            SubtotalMonedaBase = 8m,
            TotalMonedaBase = 8m,
            TotalAPagarMonedaBase = 8m,
            SubtotalMonedaExt = 400m,
            TotalMonedaExt = 400m,
            TotalAPagarMonedaExt = 400m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "PAGO_MOVIL", MontoMonedaBase = 8m, MontoMonedaExt = 400m, TasaDeCambio = 50m, Referencia = "PM123" }
            },
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "CER01", NombreUnidad = "CAJA", Cantidad = 1m, PrecioUnitarioMonedaBase = 8m, SubtotalLineaMonedaBase = 8m, TotalLineaMonedaBase = 8m, SubtotalLineaMonedaExt = 400m, TotalLineaMonedaExt = 400m }
            }
        });

        await ctx.SaveChangesAsync();
    }

    [Theory]
    [InlineData("RESUMEN")]
    [InlineData("PRODUCTOS")]
    [InlineData("DOCUMENTOS")]
    [InlineData("COMPLETO")]
    public async Task ReporteCierreCaja_NivelesYConciliacionExacta_ExcluyeAnuladas(string nivel)
    {
        using var ctx = CrearContexto();
        await SembrarEscenarioAsync(ctx);
        var ctrlAdmin = CrearController(ctx, CrearUsuario(2, "maria_adm", "AdminEmpresa"));

        var res = Assert.IsType<OkObjectResult>(await ctrlAdmin.GetReporteCierreCaja(
            empresaId: 17,
            cajaSesionId: 101,
            nivel: nivel));
        var dto = Assert.IsType<ReporteCierreCajaDto>(res.Value);

        Assert.Equal(nivel, dto.Nivel);
        Assert.Equal(2, dto.ResumenFacturado.CantidadValidas);
        Assert.Equal(1, dto.ResumenFacturado.CantidadFiscales);
        Assert.Equal(1, dto.ResumenFacturado.CantidadNoFiscales);
        Assert.Equal(1, dto.ResumenFacturado.CantidadAnuladas);

        // Facturado neto válido: 10 USD (Venta 1) + 20 USD (Venta 2) = 30 USD / 1500 Bs
        Assert.Equal(30m, dto.ResumenFacturado.TotalFacturadoUSD);
        Assert.Equal(1500m, dto.ResumenFacturado.TotalFacturadoBs);
        // En Venta 2, Bruto Pagos = 600 Bs (12 USD), Total = 1000 Bs (20 USD), Crédito = 0? Wait:
        // En Venta 2 Pagos = 12 USD -> Crédito calculado = Total (20) - Pagos (12) = 8 USD (400 Bs), Vuelto = 0 porque 12 <= 20!
        var sumaMetodosUsd = dto.MetodosPago.Sum(m => m.MontoUSD);
        var sumaMetodosBs = dto.MetodosPago.Sum(m => m.MontoBs);
        Assert.Equal(dto.ResumenFacturado.TotalFacturadoUSD, Math.Round(sumaMetodosUsd + dto.ResumenFacturado.TotalCreditoFinanciadoUSD + dto.ResumenFacturado.TotalAnticiposAplicadosUSD, 2));
        Assert.Equal(dto.ResumenFacturado.TotalFacturadoBs, Math.Round(sumaMetodosBs + dto.ResumenFacturado.TotalCreditoFinanciadoBs + dto.ResumenFacturado.TotalAnticiposAplicadosBs, 2));

        // Pago Móvil de Venta 3 (anulada) NO debe aparecer en sesión 101
        Assert.DoesNotContain(dto.MetodosPago, m => m.Codigo == "PAGO_MOVIL");

        if (nivel is "PRODUCTOS" or "COMPLETO")
        {
            Assert.NotNull(dto.ProductosVendidos);
            var ron = Assert.Single(dto.ProductosVendidos!, p => p.CodigoProd == "RON01");
            Assert.Equal(3m, ron.CantidadTotal); // 2 de Venta 1 + 1 de Venta 2 (10 de Venta 3 anulada excluidos)
            Assert.Equal(1000m, ron.TotalBs);
        }
        else
        {
            Assert.Null(dto.ProductosVendidos);
        }

        if (nivel is "DOCUMENTOS" or "COMPLETO")
        {
            Assert.NotNull(dto.Documentos);
            Assert.Equal(3, dto.Documentos!.Count);
            if (nivel == "COMPLETO")
            {
                Assert.All(dto.Documentos!, d => Assert.NotNull(d.Detalles));
            }
            else
            {
                Assert.All(dto.Documentos!, d => Assert.Null(d.Detalles));
            }
        }
        else
        {
            Assert.Null(dto.Documentos);
        }
    }

    [Fact]
    public async Task ReporteCierreCaja_SeguridadPorRol_BloqueaCajeroAJenoYPermiteSupervisores()
    {
        using var ctx = CrearContexto();
        await SembrarEscenarioAsync(ctx);

        var ctrlCajeroA = CrearController(ctx, CrearUsuario(3, "cajero_a", "FacturacionCaja"));
        var ctrlAdminEmpresa = CrearController(ctx, CrearUsuario(2, "maria_adm", "AdminEmpresa"));
        var ctrlAdminSis = CrearController(ctx, CrearUsuario(1, "admin_sys", "AdministradorSistema"));

        // 1. Cajero A en sesiones-caja: aunque pida usuario=cajero_b, solo ve su propia sesión 101
        var sesCajeroRes = Assert.IsType<OkObjectResult>(await ctrlCajeroA.GetSesionesCaja(17, usuario: "cajero_b"));
        var sesCajero = Assert.IsType<List<SesionCajaResumenDto>>(sesCajeroRes.Value);
        Assert.Single(sesCajero);
        Assert.Equal(101, sesCajero[0].Id);

        // 2. Cajero A intenta ver/reimprimir sesión 102 de cajero_b -> 403 Forbidden
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ctrlCajeroA.GetReporteCierreCaja(empresaId: 17, cajaSesionId: 102));

        // 3. Cajero A intenta ver consolidado de todos los usuarios (usuario = null) -> 403 Forbidden
        await Assert.ThrowsAsync<ForbiddenAccessException>(() =>
            ctrlCajeroA.GetReporteCierreCaja(empresaId: 17, usuario: null));

        // 4. AdminEmpresa sí puede consultar sesión 102 de cajero_b
        var resAdmEmp = Assert.IsType<OkObjectResult>(await ctrlAdminEmpresa.GetReporteCierreCaja(empresaId: 17, cajaSesionId: 102));
        var dto102 = Assert.IsType<ReporteCierreCajaDto>(resAdmEmp.Value);
        Assert.Equal(8m, dto102.ResumenFacturado.TotalFacturadoUSD);

        // 5. AdministradorSistema sí puede consultar consolidado completo de todos los cajeros (30 + 8 = 38 USD)
        var resAdmSis = Assert.IsType<OkObjectResult>(await ctrlAdminSis.GetReporteCierreCaja(empresaId: 17, usuario: null, nivel: "COMPLETO"));
        var dtoAll = Assert.IsType<ReporteCierreCajaDto>(resAdmSis.Value);
        Assert.Equal(38m, dtoAll.ResumenFacturado.TotalFacturadoUSD);
        Assert.Equal(1900m, dtoAll.ResumenFacturado.TotalFacturadoBs);
    }

    [Fact]
    public async Task ReporteCierreCaja_Documentos_ResuelveMetodosYReferenciasEnSesionYConsolidado()
    {
        using var ctx = CrearContexto();
        var hoy = FechaVenezuelaHelper.AhoraVenezuela();

        ctx.Empresa.Add(new Empresa
        {
            Id = 18,
            RazonSocial = "COMERCIAL NAVEGANTE C.A.",
            RIF = "J095186938",
            TipoPerfil = "ERP_COMERCIAL",
            TipoContribuyente = "Ordinario",
            FormatoEmision = "TICKET_NO_FISCAL"
        });
        ctx.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "admin_sys", Rol = "AdministradorSistema", PasswordHash = "h", Activo = true },
            new Usuario { Id = 2, Username = "cajero1", Rol = "FacturacionCaja", PasswordHash = "h", Activo = true }
        );
        ctx.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 18, RolEnEmpresa = "FacturacionCaja", Activo = true });
        ctx.Clientes.Add(new Cliente { Id = 20, EmpresaId = 18, Nombre = "MARIA PEREZ", Rif = "V123456780", TipoIdentificacion = "V" });
        ctx.CuentasBancarias.Add(new CuentaBancaria { Id = 7, EmpresaId = 18, Banco = "BANESCO", NumeroCuenta = "013499998888", Moneda = "VES", Activa = true });
        ctx.CajaSesiones.Add(new CajaSesion { Id = 201, EmpresaId = 18, Usuario = "cajero1", FechaApertura = hoy.AddHours(-3), IsAbierta = true });

        // 1. 1 pago PAGO_MOVIL con referencia
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2001, EmpresaId = 18, CajaSesionId = 201, ClienteId = 20, Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-50), NumeroFactura = "NF-0001", FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false, EstadoFiscal = "NO_FISCAL", Origen = "POS", TasaDeCambio = 50m,
            MetodoPago = "PAGO_MOVIL", SubtotalMonedaBase = 20m, TotalMonedaBase = 20m, TotalAPagarMonedaBase = 20m,
            SubtotalMonedaExt = 1000m, TotalMonedaExt = 1000m, TotalAPagarMonedaExt = 1000m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "PAGO_MOVIL", MontoMonedaBase = 20m, MontoMonedaExt = 1000m, TasaDeCambio = 50m, CuentaBancariaId = 7, Referencia = "045812" }
            }
        });

        // 2. Pago combinado EFECTIVO_VES (1.500,00) + PAGO_MOVIL (2.838,33) con referencia
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2002, EmpresaId = 18, CajaSesionId = 201, ClienteId = 20, Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-40), NumeroFactura = "NF-0002", FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false, EstadoFiscal = "NO_FISCAL", Origen = "POS", TasaDeCambio = 50m,
            MetodoPago = "EFECTIVO_VES", SubtotalMonedaBase = 86.77m, TotalMonedaBase = 86.77m, TotalAPagarMonedaBase = 86.77m,
            SubtotalMonedaExt = 4338.33m, TotalMonedaExt = 4338.33m, TotalAPagarMonedaExt = 4338.33m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 30m, MontoMonedaExt = 1500m, TasaDeCambio = 50m },
                new() { MetodoPago = "PAGO_MOVIL", MontoMonedaBase = 56.77m, MontoMonedaExt = 2838.33m, TasaDeCambio = 50m, CuentaBancariaId = 7, Referencia = "991204" }
            }
        });

        // 3. Crédito puro
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2003, EmpresaId = 18, CajaSesionId = 201, ClienteId = 20, Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-30), NumeroFactura = "NF-0003", FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false, EstadoFiscal = "NO_FISCAL", Origen = "POS", TasaDeCambio = 50m,
            EsCredito = true, MetodoPago = "CREDITO", SubtotalMonedaBase = 15m, TotalMonedaBase = 15m, TotalAPagarMonedaBase = 15m,
            SubtotalMonedaExt = 750m, TotalMonedaExt = 750m, TotalAPagarMonedaExt = 750m
        });

        // 4. Mixta con inicial
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2004, EmpresaId = 18, CajaSesionId = 201, ClienteId = 20, Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-20), NumeroFactura = "NF-0004", FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false, EstadoFiscal = "NO_FISCAL", Origen = "POS", TasaDeCambio = 50m,
            EsVentaMixta = true, MetodoPago = "MIXTO", SubtotalMonedaBase = 25m, TotalMonedaBase = 25m, TotalAPagarMonedaBase = 25m,
            SubtotalMonedaExt = 1250m, TotalMonedaExt = 1250m, TotalAPagarMonedaExt = 1250m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_VES", MontoMonedaBase = 12m, MontoMonedaExt = 600m, TasaDeCambio = 50m }
            }
        });

        // 5. Cashea con inicial USD + Cashea sin inicial
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2005, EmpresaId = 18, CajaSesionId = 201, ClienteId = 20, Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-15), NumeroFactura = "NF-0005", FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false, EstadoFiscal = "NO_FISCAL", Origen = "POS", TasaDeCambio = 50m,
            EsVentaCashea = true, MetodoPago = "CASHEA_MIXTO", MontoFinanciadoCasheaUSD = 30m,
            SubtotalMonedaBase = 40m, TotalMonedaBase = 40m, TotalAPagarMonedaBase = 40m,
            SubtotalMonedaExt = 2000m, TotalMonedaExt = 2000m, TotalAPagarMonedaExt = 2000m,
            Pagos = new List<VentaPago>
            {
                new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 10m, MontoMonedaExt = 500m, TasaDeCambio = 1m }
            }
        });
        ctx.Ventas.Add(new Venta
        {
            VentaId = 2006, EmpresaId = 18, CajaSesionId = 201, ClienteId = 20, Usuario = "cajero1",
            FechaVenta = hoy.AddMinutes(-10), NumeroFactura = "NF-0006", FormatoEmision = "TICKET_NO_FISCAL",
            EsDocumentoFiscal = false, EstadoFiscal = "NO_FISCAL", Origen = "POS", TasaDeCambio = 50m,
            EsVentaCashea = true, MetodoPago = "CASHEA", MontoFinanciadoCasheaUSD = 20m,
            SubtotalMonedaBase = 20m, TotalMonedaBase = 20m, TotalAPagarMonedaBase = 20m,
            SubtotalMonedaExt = 1000m, TotalMonedaExt = 1000m, TotalAPagarMonedaExt = 1000m
        });

        await ctx.SaveChangesAsync();

        var ctrlAdmin = CrearController(ctx, CrearUsuario(1, "admin_sys", "AdministradorSistema"));

        // Validar tanto en Sesión Individual (Reimprimir Cierre) como en Consolidado por Rango
        var resSesion = Assert.IsType<OkObjectResult>(await ctrlAdmin.GetReporteCierreCaja(empresaId: 18, cajaSesionId: 201, nivel: "DOCUMENTOS"));
        var resRango = Assert.IsType<OkObjectResult>(await ctrlAdmin.GetReporteCierreCaja(empresaId: 18, desde: hoy.Date, hasta: hoy.Date, nivel: "COMPLETO"));

        foreach (var dto in new[] { Assert.IsType<ReporteCierreCajaDto>(resSesion.Value), Assert.IsType<ReporteCierreCajaDto>(resRango.Value) })
        {
            Assert.NotNull(dto.Documentos);
            Assert.Equal(6, dto.Documentos!.Count);

            var d1 = dto.Documentos.Single(d => d.VentaId == 2001);
            Assert.Equal("PAGO_MOVIL", d1.MetodoPago);
            Assert.Equal("Pago Móvil (Bs.)", d1.MetodosPagoTexto);
            Assert.Equal("045812", d1.Referencias);
            var p1 = Assert.Single(d1.Pagos);
            Assert.Equal("PAGO_MOVIL", p1.CodigoMetodo);
            Assert.Equal("PAGO_MOVIL", p1.MetodoPago);
            Assert.Equal("BANESCO · 013499998888", p1.Banco);

            var d2 = dto.Documentos.Single(d => d.VentaId == 2002);
            Assert.Equal("Efectivo Bs. (Bs. 1.500,00) + Pago Móvil (Bs.) (Bs. 2.838,33)", d2.MetodosPagoTexto);
            Assert.Equal("991204", d2.Referencias);
            Assert.Equal(2, d2.Pagos.Count);

            var d3 = dto.Documentos.Single(d => d.VentaId == 2003);
            Assert.Equal("CREDITO", d3.CondicionPago);
            Assert.Equal("Crédito", d3.MetodosPagoTexto);
            Assert.Equal(string.Empty, d3.Referencias);

            var d4 = dto.Documentos.Single(d => d.VentaId == 2004);
            Assert.Equal("MIXTO", d4.CondicionPago);
            Assert.Equal("Efectivo Bs. (Bs. 600,00) + Crédito", d4.MetodosPagoTexto);

            var d5 = dto.Documentos.Single(d => d.VentaId == 2005);
            Assert.Equal("CASHEA", d5.CondicionPago);
            Assert.Equal("Efectivo USD ($) ($10,00) + Cashea", d5.MetodosPagoTexto);

            var d6 = dto.Documentos.Single(d => d.VentaId == 2006);
            Assert.Equal("Cashea", d6.MetodosPagoTexto);

            // Totales facturados y crédito intactos (20 + 86.77 + 15 + 25 + 40 + 20 = 206.77 USD)
            Assert.Equal(206.77m, dto.ResumenFacturado.TotalFacturadoUSD);
        }
    }
}
