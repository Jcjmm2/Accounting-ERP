using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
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

public class DevolucionCajaYTasaHistoricaTests
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles
    };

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

    private static VentasController CrearVentasController(
        TytedContext context,
        int usuarioId = 2,
        string username = "cajero",
        string rol = "FacturacionCaja")
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        var access = new EmpresaAccessService(context);
        var controller = new VentasController(ventaService, context, motor, access, new LibroVentasService(context));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = CrearUsuario(usuarioId, username, rol) }
        };
        return controller;
    }

    private static BancosController CrearBancosController(
        TytedContext context,
        int usuarioId = 1,
        string username = "supervisor",
        string rol = "AdminEmpresa")
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var controller = new BancosController(context, new EmpresaAccessService(context), new BancosService(context), motor);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = CrearUsuario(usuarioId, username, rol) }
        };
        return controller;
    }

    private static Venta AssertOkVenta(IActionResult result)
    {
        if (result is BadRequestObjectResult bad)
            throw new Xunit.Sdk.XunitException($"Se esperaba OkObjectResult pero devolvió BadRequest: {JsonSerializer.Serialize(bad.Value, JsonOpts)}");
        var ok = Assert.IsType<OkObjectResult>(result);
        return Assert.IsType<Venta>(ok.Value);
    }

    private static JsonDocument AssertOkJson(IActionResult result)
    {
        if (result is BadRequestObjectResult bad)
            throw new Xunit.Sdk.XunitException($"Se esperaba OkObjectResult pero devolvió BadRequest: {JsonSerializer.Serialize(bad.Value, JsonOpts)}");
        var ok = Assert.IsType<OkObjectResult>(result);
        return JsonDocument.Parse(JsonSerializer.Serialize(ok.Value, JsonOpts));
    }

    private static async Task SembrarBaseAsync(TytedContext context, decimal tasaHoy = 60m)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);
        var finMes = inicioMes.AddMonths(1).AddTicks(-1);
        var ayer = hoy.AddDays(-1);
        var mesAnteriorInicio = new DateTime(ayer.Year, ayer.Month, 1);

        context.Empresa.Add(new Empresa
        {
            Id = 6,
            RazonSocial = "Clínica Salud Integral C.A.",
            RIF = "J400000061",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = "Ordinario",
            FormatoEmision = "FORMA_LIBRE"
        });
        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "supervisor", Rol = "AdminEmpresa", PasswordHash = BCrypt.Net.BCrypt.HashPassword("ClaveSup123!"), Activo = true },
            new Usuario { Id = 2, Username = "cajero", Rol = "FacturacionCaja", PasswordHash = BCrypt.Net.BCrypt.HashPassword("Cajero123!"), Activo = true }
        );
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 6, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 6, RolEnEmpresa = "FacturacionCaja", Activo = true }
        );
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 6,
            Anio = hoy.Year,
            Mes = hoy.Month,
            TipoPeriodo = "Mensual",
            Nombre = $"{hoy:yyyy-MM}",
            FechaInicio = inicioMes,
            FechaFin = finMes,
            Estado = "Abierto",
            Cerrado = false
        });
        if (ayer.Month != hoy.Month || ayer.Year != hoy.Year)
        {
            context.PeriodosContables.Add(new PeriodoContable
            {
                EmpresaId = 6,
                Anio = ayer.Year,
                Mes = ayer.Month,
                TipoPeriodo = "Mensual",
                Nombre = $"{ayer:yyyy-MM}",
                FechaInicio = mesAnteriorInicio,
                FechaFin = mesAnteriorInicio.AddMonths(1).AddTicks(-1),
                Estado = "Abierto",
                Cerrado = false
            });
        }

        context.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 6, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 6, CodigoCuenta = "1.1.1.2.01", NombreCuenta = "Banco Mercantil", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 6, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 6, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 6, CodigoCuenta = "2.1.4.01", NombreCuenta = "Anticipos de Pacientes", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 6, EmpresaId = 6, CodigoCuenta = "2.1.4.02", NombreCuenta = "Reembolsos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 7, EmpresaId = 6, CodigoCuenta = "4.1.1", NombreCuenta = "Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 8, EmpresaId = 6, CodigoCuenta = "4.1.9.01", NombreCuenta = "Devoluciones y Descuentos en Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 9, EmpresaId = 6, CodigoCuenta = "4.2.1.01", NombreCuenta = "Diferencial Cambiario Ganancia", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 10, EmpresaId = 6, CodigoCuenta = "5.3.1.01", NombreCuenta = "Diferencial Cambiario Pérdida", TipoCuenta = "Egreso", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 10, EmpresaId = 6, NombreConcepto = "Servicios Médicos", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 7 },
            new ConceptoOperacional { Id = 11, EmpresaId = 6, NombreConcepto = "DEVOLUCIONES_DESCUENTOS_VENTAS", TipoOperacion = "SISTEMA", CuentaContable = "4.1.9.01", CuentaContableId = 8 },
            new ConceptoOperacional { Id = 12, EmpresaId = 6, NombreConcepto = "DEVOLUCION_CONTADO_CAJA", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 },
            new ConceptoOperacional { Id = 13, EmpresaId = 6, NombreConcepto = "ANTICIPOS_PACIENTES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.01", CuentaContableId = 5 },
            new ConceptoOperacional { Id = 14, EmpresaId = 6, NombreConcepto = "REEMBOLSOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.02", CuentaContableId = 6 },
            new ConceptoOperacional { Id = 15, EmpresaId = 6, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 3 },
            new ConceptoOperacional { Id = 16, EmpresaId = 6, NombreConcepto = "IVA_DEBITO", TipoOperacion = "SISTEMA", CuentaContable = "1.1.5.01", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 17, EmpresaId = 6, NombreConcepto = "DIFERENCIAL_CAMBIARIO_GANANCIA", TipoOperacion = "SISTEMA", CuentaContable = "4.2.1.01", CuentaContableId = 9 },
            new ConceptoOperacional { Id = 18, EmpresaId = 6, NombreConcepto = "DIFERENCIAL_CAMBIARIO_PERDIDA", TipoOperacion = "SISTEMA", CuentaContable = "5.3.1.01", CuentaContableId = 10 }
        );

        context.EmpresaConfigs.Add(new EmpresaConfig { EmpresaId = 6, Clave = "UnidadTributariaVigente", Valor = "9" });

        context.CuentasBancarias.Add(new CuentaBancaria
        {
            Id = 30,
            EmpresaId = 6,
            Banco = "BANCO MERCANTIL",
            NumeroCuenta = "01050000112233445566",
            TipoCuenta = "Corriente",
            Moneda = "VES",
            Titular = "CLINICA SALUD INTEGRAL CA",
            CuentaContableId = 2,
            Activa = true
        });

        context.Clientes.Add(new Cliente
        {
            Id = 50,
            EmpresaId = 6,
            Nombre = "MARIA RODRIGUEZ",
            Rif = "V15222333",
            TipoIdentificacion = "CI",
            Direccion = "CARACAS",
            EsPaciente = true
        });

        context.TasasIVA.Add(new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m });
        context.Categorias.Add(new Categoria { IdCategoria = 20, EmpresaId = 6, Nombre = "SERVICIOS CLINICOS" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "SERV01",
            EmpresaId = 6,
            Descripcion = "CONSULTA",
            IdCategoria = 20,
            IdTasaIVA = 1,
            EsServicio = true,
            ControlaInventario = false,
            NaturalezaItem = "SERVICIO",
            CategoriaFiscalClinica = "ATENCION_CLINICA",
            ConceptoOperacionalId = 10
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 101,
            CodigoProd = "SERV01",
            NombreUnidad = "SERVICIO",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 50m
        });
        context.TasaDeCambio.Add(new TasaDeCambio
        {
            EmpresaId = 6,
            MonedaOrigen = "USD",
            MonedaDestino = "VES",
            Tasa = tasaHoy,
            FechaVigencia = hoy
        });

        await context.SaveChangesAsync();
    }

    private static async Task<Venta> CrearFacturaContadoAsync(
        TytedContext context,
        decimal tasaFactura,
        DateTime fechaFactura,
        string metodoPago = "EFECTIVO_USD",
        decimal montoUsd = 50m)
    {
        var sesionHist = new CajaSesion
        {
            EmpresaId = 6,
            Usuario = "cajero",
            FechaApertura = fechaFactura,
            FechaCierre = fechaFactura.AddHours(4),
            IsAbierta = false
        };
        context.CajaSesiones.Add(sesionHist);
        await context.SaveChangesAsync();

        var montoBs = Math.Round(montoUsd * tasaFactura, 2);
        var monedaMov = metodoPago == "EFECTIVO_VES" || metodoPago == "PUNTO_VENTA" || metodoPago == "TRANSFERENCIA" || metodoPago == "PAGO_MOVIL"
            ? "VES"
            : "USD";

        var factura = new Venta
        {
            EmpresaId = 6,
            ClienteId = 50,
            PacienteId = 50,
            Paciente = "MARIA RODRIGUEZ",
            FechaVenta = fechaFactura,
            NumeroFactura = "000101",
            NumeroControl = "00-000101",
            TipoDocumento = "FAC",
            TipoTransaccion = "01",
            EstadoFiscal = "EMITIDA",
            Origen = "POS",
            FormatoEmision = "FORMA_LIBRE",
            TasaDeCambio = tasaFactura,
            SubtotalMonedaBase = montoUsd,
            TotalMonedaBase = montoUsd,
            SubtotalMonedaExt = montoBs,
            TotalMonedaExt = montoBs,
            TotalAPagarMonedaBase = montoUsd,
            TotalAPagarMonedaExt = montoBs,
            EsCredito = false,
            Usuario = "cajero",
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "SERV01",
                    IdProductoUnidad = 101,
                    NombreUnidad = "SERVICIO",
                    ConceptoOperacionalId = 10,
                    DescripcionSnapshot = "CONSULTA",
                    NaturalezaItem = "SERVICIO",
                    Cantidad = 1m,
                    TasaIVA = 0m,
                    PrecioUnitarioMonedaBase = montoUsd,
                    SubtotalLineaMonedaBase = montoUsd,
                    TotalLineaMonedaBase = montoUsd,
                    PrecioUnitarioMonedaExt = montoBs,
                    SubtotalLineaMonedaExt = montoBs,
                    TotalLineaMonedaExt = montoBs
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = metodoPago,
                    MontoMonedaBase = montoUsd,
                    MontoMonedaExt = monedaMov == "VES" ? montoBs : montoUsd,
                    TasaDeCambio = monedaMov == "VES" ? tasaFactura : 1m,
                    Referencia = metodoPago == "PUNTO_VENTA" ? "LOT01" : null
                }
            }
        };
        context.Ventas.Add(factura);
        await context.SaveChangesAsync();

        context.MovimientosCaja.Add(new MovimientoCaja
        {
            EmpresaId = 6,
            CajaSesionId = sesionHist.Id,
            CuentaContableCajaId = 1,
            Fecha = fechaFactura,
            Tipo = "INGRESO",
            MetodoPago = metodoPago,
            Moneda = monedaMov,
            OrigenModulo = "VENTA",
            OrigenId = factura.VentaId,
            MontoUSD = montoUsd,
            MontoVES = montoBs,
            EstadoLiquidacion = "PENDIENTE_BANCO",
            Concepto = $"FAC {factura.NumeroFactura}"
        });
        await context.SaveChangesAsync();
        return factura;
    }

    [Fact]
    public async Task NC_DevolucionCajaContado_BloqueaCajaCerrada_YCuandoAbiertaGeneraEgresoYAsiento()
    {
        using var context = CrearContexto();
        await SembrarBaseAsync(context, tasaHoy: 60m);
        var ayer = DateHelper.GetVenezuelaTime().AddDays(-1);
        var factura = await CrearFacturaContadoAsync(context, tasaFactura: 50m, fechaFactura: ayer, metodoPago: "EFECTIVO_USD", montoUsd: 50m);
        var controller = CrearVentasController(context, usuarioId: 2, username: "cajero", rol: "FacturacionCaja");

        var dtoSinCaja = new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = factura.VentaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Error en datos de paciente",
            NumeroControl = "00-000102",
            DestinoExcedenteNC = "DEVOLUCION_CAJA_CONTADO",
            MetodoPagoDevolucion = "EFECTIVO_USD"
        };

        // 1. Bloqueada cuando no hay CajaSesion abierta
        var badRes = await controller.EmitirNotaAjuste(dtoSinCaja);
        Assert.IsType<BadRequestObjectResult>(badRes);

        // 2. Abre caja hoy para el cajero y emite NC con devolución a caja
        var hoy = DateHelper.GetVenezuelaTime();
        var sesionHoy = new CajaSesion
        {
            EmpresaId = 6,
            Usuario = "cajero",
            FechaApertura = hoy,
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesionHoy);
        await context.SaveChangesAsync();

        var nc = AssertOkVenta(await controller.EmitirNotaAjuste(dtoSinCaja));
        Assert.Equal("NC", nc.TipoDocumento);
        Assert.Equal("DEVOLUCION_CAJA_CONTADO", nc.DestinoExcedenteNC);
        var maxDestinoLen = context.Model.FindEntityType(typeof(Venta))!.FindProperty(nameof(Venta.DestinoExcedenteNC))!.GetMaxLength();
        Assert.True(maxDestinoLen >= nc.DestinoExcedenteNC!.Length, $"DestinoExcedenteNC excede MaxLength ({nc.DestinoExcedenteNC.Length} > {maxDestinoLen})");
        Assert.Equal(50m, nc.TasaDeCambio); // Mantiene tasa histórica de la factura origen
        Assert.Equal(2500m, nc.TotalMonedaExt);

        // Verifica que NO se creó anticipo de paciente
        Assert.Empty(await context.AnticiposPacientes.ToListAsync());

        // Verifica MovimientoCaja EGRESO en sesión abierta a tasa histórica
        var egreso = await context.MovimientosCaja.FirstOrDefaultAsync(m => m.OrigenModulo == "VENTA" && m.OrigenId == nc.VentaId && m.Tipo == "EGRESO");
        Assert.NotNull(egreso);
        Assert.Equal("EGRESO", egreso!.Tipo);
        Assert.Equal(sesionHoy.Id, egreso.CajaSesionId);
        Assert.Equal("EFECTIVO_USD", egreso.MetodoPago);
        Assert.Equal(50m, egreso.MontoUSD);
        Assert.Equal(2500m, egreso.MontoVES);

        // Verifica Asiento Contable cuadrado acreditando DEVOLUCION_CONTADO_CAJA (1.1.1.1.01) y no REEMBOLSOS_POR_PAGAR (2.1.4.02)
        var asiento = await context.AsientosContables
            .Include(a => a.Detalles)
            .FirstOrDefaultAsync(a => a.Id == nc.AsientoContableId);
        Assert.NotNull(asiento);
        Assert.Equal(2500m, asiento!.TotalDebe);
        Assert.Equal(2500m, asiento.TotalHaber);
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == 1 && d.Haber == 2500m); // 1.1.1.1.01
        Assert.DoesNotContain(asiento.Detalles, d => d.CuentaContableId == 6); // 2.1.4.02
        Assert.Contains(asiento.Detalles, d => d.CuentaContableId == 8 && d.Debe == 2500m);  // 4.1.9.01
    }

    [Fact]
    public async Task ND_CargoAdicional_PermiteElegirEntreTasaHistoricaYTasaVigente()
    {
        using var context = CrearContexto();
        await SembrarBaseAsync(context, tasaHoy: 60m);
        var ayer = DateHelper.GetVenezuelaTime().AddDays(-1);
        var factura = await CrearFacturaContadoAsync(context, tasaFactura: 50m, fechaFactura: ayer, metodoPago: "EFECTIVO_USD", montoUsd: 50m);
        var controller = CrearVentasController(context, usuarioId: 1, username: "supervisor", rol: "AdminEmpresa");

        // Caso A: UsarTasaHistoricaOrigen = true -> conserva 50.00
        var ndHist = AssertOkVenta(await controller.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = factura.VentaId,
            TipoDocumento = "ND",
            TipoAjuste = "CARGO_ADICIONAL",
            MotivoAjuste = "Cargo omitido tasa histórica",
            NumeroControl = "00-000103",
            UsarTasaHistoricaOrigen = true,
            Lineas = new List<CrearNotaAjusteLineaDto>
            {
                new CrearNotaAjusteLineaDto
                {
                    CodigoProd = "SERV01",
                    IdProductoUnidad = 101,
                    ConceptoOperacionalId = 10,
                    Descripcion = "CARGO ADICIONAL HIST",
                    Cantidad = 1m,
                    PrecioUnitarioUSD = 10m
                }
            }
        }));
        Assert.Equal(50m, ndHist.TasaDeCambio);
        Assert.Equal(500m, ndHist.TotalMonedaExt);

        // Caso B: UsarTasaHistoricaOrigen = false -> aplica tasa vigente (60.00)
        var ndHoy = AssertOkVenta(await controller.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = factura.VentaId,
            TipoDocumento = "ND",
            TipoAjuste = "CARGO_ADICIONAL",
            MotivoAjuste = "Cargo adicional tasa BCV del día",
            NumeroControl = "00-000104",
            UsarTasaHistoricaOrigen = false,
            Lineas = new List<CrearNotaAjusteLineaDto>
            {
                new CrearNotaAjusteLineaDto
                {
                    CodigoProd = "SERV01",
                    IdProductoUnidad = 101,
                    ConceptoOperacionalId = 10,
                    Descripcion = "CARGO ADICIONAL HOY",
                    Cantidad = 1m,
                    PrecioUnitarioUSD = 10m
                }
            }
        }));
        Assert.Equal(60m, ndHoy.TasaDeCambio);
        Assert.Equal(600m, ndHoy.TotalMonedaExt);
    }

    [Fact]
    public async Task RefacturacionConTasaHistorica_ExigeSupervisorSiCambiaFecha_YCuadraCajaYBancoEnCero()
    {
        using var context = CrearContexto();
        await SembrarBaseAsync(context, tasaHoy: 60m);
        var ayer = DateHelper.GetVenezuelaTime().AddDays(-1);
        var hoy = DateHelper.GetVenezuelaTime();
        var factura = await CrearFacturaContadoAsync(context, tasaFactura: 50m, fechaFactura: ayer, metodoPago: "EFECTIVO_USD", montoUsd: 50m);

        var sesionHoy = new CajaSesion
        {
            EmpresaId = 6,
            Usuario = "cajero",
            FechaApertura = hoy,
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesionHoy);
        await context.SaveChangesAsync();

        var controller = CrearVentasController(context, usuarioId: 2, username: "cajero", rol: "FacturacionCaja");

        // Emitir NC con devolución a caja
        var nc = AssertOkVenta(await controller.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = factura.VentaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Cambio de razón social",
            NumeroControl = "00-000105",
            DestinoExcedenteNC = "DEVOLUCION_CAJA_CONTADO",
            MetodoPagoDevolucion = "EFECTIVO_USD"
        }));

        // 1. Intentar re-facturar con UsaTasaHistoricaOrigen = true SIN clave de supervisor (fecha distinta) -> 400 BadRequest
        Venta ConstruirReemplazo(string? claveSup, string? userSup) => new Venta
        {
            EmpresaId = 6,
            ClienteId = 50,
            FechaVenta = hoy,
            TasaDeCambio = 60m, // El backend debe bloquear en 50m
            SubtotalMonedaBase = 50m,
            TotalMonedaBase = 50m,
            NotaCreditoReemplazoId = nc.VentaId,
            UsaTasaHistoricaOrigen = true,
            UsarTasaHistoricaOrigen = true,
            ClaveSupervisor = claveSup,
            UsernameSupervisor = userSup,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "SERV01",
                    IdProductoUnidad = 101,
                    ConceptoOperacionalId = 10,
                    Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 50m,
                    SubtotalLineaMonedaBase = 50m,
                    TotalLineaMonedaBase = 50m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = "EFECTIVO_USD",
                    MontoMonedaBase = 50m,
                    MontoMonedaExt = 2500m,
                    TasaDeCambio = 1m
                }
            }
        };

        var sinSupRes = await controller.RegistrarVenta(ConstruirReemplazo(null, null));
        Assert.IsType<BadRequestObjectResult>(sinSupRes);

        // 2. Autorizado con clave de supervisor -> éxito, tasa histórica 50m y SupervisorAutorizadorTasa = "supervisor"
        var ventaNueva = AssertOkVenta(await controller.RegistrarVenta(ConstruirReemplazo("ClaveSup123!", "supervisor")));
        Assert.Equal(50m, ventaNueva.TasaDeCambio);
        Assert.Equal(2500m, ventaNueva.TotalMonedaExt);
        Assert.True(ventaNueva.UsaTasaHistoricaOrigen);
        Assert.Equal("supervisor", ventaNueva.SupervisorAutorizadorTasa);

        // 3. Arqueo / ConsultarCuadreCaja con $0.00 en caja (egreso -$50 + ingreso +$50 = $0.00) debe dar Cuadrado
        using var cuadreDoc = AssertOkJson(await controller.ConsultarCuadreCaja(new ArqueoCajaDTO
        {
            EmpresaId = 6,
            Usuario = "cajero",
            EfectivoUSDDeclarado = 0m,
            EfectivoVESDeclarado = 0m,
            PuntoVentaDeclarado = 0m,
            TransferenciaDeclarado = 0m,
            PagoMovilDeclarado = 0m,
            ZelleDeclarado = 0m
        }));
        Assert.Equal("Cuadrado", cuadreDoc.RootElement.GetProperty("Estado").GetString());
        Assert.Equal(0m, cuadreDoc.RootElement.GetProperty("DiferenciaUSD").GetDecimal());

        // 4. Liquidación de Caja a Banco: los 2 movimientos de la sesión de hoy (EGRESO -$50 / -2500 Bs y INGRESO +$50 / +2500 Bs) netean en 0,00
        var bancosController = CrearBancosController(context);
        var movIdsHoy = await context.MovimientosCaja
            .Where(m => m.CajaSesionId == sesionHoy.Id)
            .Select(m => m.Id)
            .ToListAsync();
        Assert.Equal(2, movIdsHoy.Count);

        using var liqDoc = AssertOkJson(await bancosController.LiquidarCajaABanco(new LiquidarCajaBancosDto
        {
            EmpresaId = 6,
            Fecha = hoy,
            TasaDeCambio = 50m,
            Lotes = new List<LoteLiquidacionCajaDto>
            {
                new LoteLiquidacionCajaDto
                {
                    MovimientoCajaIds = movIdsHoy,
                    CuentaBancariaDestinoId = 30
                }
            }
        }));
        var primerRes = liqDoc.RootElement.GetProperty("resultados")[0];
        Assert.True(primerRes.GetProperty("compensadoEnCero").GetBoolean());
        Assert.Equal(0m, primerRes.GetProperty("montoBanco").GetDecimal());

        var movsPost = await context.MovimientosCaja.Where(m => movIdsHoy.Contains(m.Id)).ToListAsync();
        Assert.All(movsPost, m => Assert.Equal("LIQUIDADO_BANCO", m.EstadoLiquidacion));
    }

    [Fact]
    public async Task RefacturacionATasaVigenteHoy_CompensaCajaEnCeroYAbsorbeDiferencialEnContabilidad()
    {
        using var context = CrearContexto();
        await SembrarBaseAsync(context, tasaHoy: 60m);
        var ayer = DateHelper.GetVenezuelaTime().AddDays(-1);
        var hoy = DateHelper.GetVenezuelaTime();
        var factura = await CrearFacturaContadoAsync(context, tasaFactura: 50m, fechaFactura: ayer, metodoPago: "EFECTIVO_USD", montoUsd: 50m);

        var sesionHoy = new CajaSesion
        {
            EmpresaId = 6,
            Usuario = "cajero",
            FechaApertura = hoy,
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesionHoy);
        await context.SaveChangesAsync();

        var controller = CrearVentasController(context, usuarioId: 2, username: "cajero", rol: "FacturacionCaja");

        // Emitir NC con devolución a caja (sale -$50 / -2.500 Bs.)
        var nc = AssertOkVenta(await controller.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = factura.VentaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Refacturar a tasa BCV del día",
            NumeroControl = "00-000106",
            DestinoExcedenteNC = "DEVOLUCION_CAJA_CONTADO",
            MetodoPagoDevolucion = "EFECTIVO_USD"
        }));

        // Re-facturar usando tasa de hoy (60 Bs/$): factura de $50 = 3.000 Bs.
        // Como esos $50 ya estaban en caja a 50 Bs/$ (2.500 Bs.), entran 2.500 Bs. a Caja neteando 1.1.1.1.01 en 0,00
        // y la diferencia de 500 Bs. se registra en diferencial cambiario manteniendo partida doble.
        var ventaNueva = AssertOkVenta(await controller.RegistrarVenta(new Venta
        {
            EmpresaId = 6,
            ClienteId = 50,
            FechaVenta = hoy,
            TasaDeCambio = 60m,
            SubtotalMonedaBase = 50m,
            TotalMonedaBase = 50m,
            NotaCreditoReemplazoId = nc.VentaId,
            UsaTasaHistoricaOrigen = false,
            UsarTasaHistoricaOrigen = false,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "SERV01",
                    IdProductoUnidad = 101,
                    ConceptoOperacionalId = 10,
                    Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 50m,
                    SubtotalLineaMonedaBase = 50m,
                    TotalLineaMonedaBase = 50m
                }
            },
            Pagos = new List<VentaPago>
            {
                new VentaPago
                {
                    MetodoPago = "EFECTIVO_USD",
                    MontoMonedaBase = 50m,
                    MontoMonedaExt = 3000m,
                    TasaDeCambio = 1m
                }
            }
        }));
        Assert.Equal(60m, ventaNueva.TasaDeCambio);
        Assert.Equal(3000m, ventaNueva.TotalMonedaExt);
        Assert.False(ventaNueva.UsaTasaHistoricaOrigen);

        // Verificar que la suma de movimientos de Caja de hoy netea en 0,00 USD y 0,00 Bs.
        var movsHoy = await context.MovimientosCaja.Where(m => m.CajaSesionId == sesionHoy.Id).ToListAsync();
        var netoUsd = movsHoy.Sum(m => (m.Tipo == "EGRESO" ? -1m : 1m) * m.MontoUSD);
        var netoBs = movsHoy.Sum(m => (m.Tipo == "EGRESO" ? -1m : 1m) * m.MontoVES);
        Assert.Equal(0m, Math.Round(netoUsd, 2));
        Assert.Equal(0m, Math.Round(netoBs, 2));

        // Verificar asiento contable de la nueva venta: Caja Debe = 2500 (neteando los 2500 Haber de la NC), Ingreso Haber = 3000, Diferencial = 500
        var asientoNueva = await context.AsientosContables
            .Include(a => a.Detalles)
            .FirstOrDefaultAsync(a => a.Id == ventaNueva.AsientoContableId);
        Assert.NotNull(asientoNueva);
        Assert.Equal(asientoNueva!.TotalDebe, asientoNueva.TotalHaber);
        var movCajaAsiento = asientoNueva.Detalles.Where(d => d.CuentaContableId == 1).Sum(d => d.Debe - d.Haber);
        Assert.Equal(2500m, movCajaAsiento);

        // Saldo total en cuenta contable de Caja (1.1.1.1.01) entre la NC y la re-facturación = 0,00 Bs.
        var asientoNc = await context.AsientosContables
            .Include(a => a.Detalles)
            .FirstOrDefaultAsync(a => a.Id == nc.AsientoContableId);
        var saldoNetoCajaContable = asientoNc!.Detalles.Where(d => d.CuentaContableId == 1).Sum(d => d.Debe - d.Haber)
                                  + movCajaAsiento;
        Assert.Equal(0m, saldoNetoCajaContable);

        // Cuadre de caja en $0.00 = Cuadrado
        using var cuadreDoc = AssertOkJson(await controller.ConsultarCuadreCaja(new ArqueoCajaDTO
        {
            EmpresaId = 6,
            Usuario = "cajero",
            EfectivoUSDDeclarado = 0m,
            EfectivoVESDeclarado = 0m
        }));
        Assert.Equal("Cuadrado", cuadreDoc.RootElement.GetProperty("Estado").GetString());
        Assert.Equal(0m, cuadreDoc.RootElement.GetProperty("DiferenciaUSD").GetDecimal());
    }
}
