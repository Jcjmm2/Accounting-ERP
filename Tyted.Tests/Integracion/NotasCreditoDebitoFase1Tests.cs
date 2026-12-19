using System.Security.Claims;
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

public class NotasCreditoDebitoFase1Tests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static VentasController CrearVentasController(
        TytedContext context,
        int usuarioId = 1,
        string username = "supervisor",
        string rol = "AdminEmpresa")
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        var access = new EmpresaAccessService(context);
        var controller = new VentasController(ventaService, context, motor, access, new LibroVentasService(context));

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        return controller;
    }

    private static async Task<(int ClienteId, int FacturaId, int DetServId, int DetInsId, int DetHonId)> SembrarFacturaBaseAsync(
        TytedContext context,
        bool emisionResumida = true)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);
        var finMes = inicioMes.AddMonths(1).AddTicks(-1);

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
            new Usuario
            {
                Id = 1,
                Username = "supervisor",
                Rol = "AdminEmpresa",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("ClaveSup123!"),
                Activo = true
            },
            new Usuario
            {
                Id = 2,
                Username = "cajero",
                Rol = "FacturacionCaja",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Cajero123!"),
                Activo = true
            });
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

        context.CuentasContables.AddRange(
            new CuentaContable { Id = 1, EmpresaId = 6, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 6, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 6, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 6, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 6, CodigoCuenta = "4.1.1", NombreCuenta = "Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 6, EmpresaId = 6, CodigoCuenta = "4.1.9.01", NombreCuenta = "Devoluciones y Descuentos en Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 7, EmpresaId = 6, CodigoCuenta = "2.1.4.01", NombreCuenta = "Anticipos de Pacientes", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 8, EmpresaId = 6, CodigoCuenta = "2.1.4.02", NombreCuenta = "Reembolsos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 10, EmpresaId = 6, NombreConcepto = "Servicios Médicos", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 5 },
            new ConceptoOperacional { Id = 11, EmpresaId = 6, NombreConcepto = "HONORARIOS_MEDICOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.1.08", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 12, EmpresaId = 6, NombreConcepto = "DEVOLUCIONES_DESCUENTOS_VENTAS", TipoOperacion = "SISTEMA", CuentaContable = "4.1.9.01", CuentaContableId = 6 },
            new ConceptoOperacional { Id = 13, EmpresaId = 6, NombreConcepto = "ANTICIPOS_PACIENTES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.01", CuentaContableId = 7 },
            new ConceptoOperacional { Id = 14, EmpresaId = 6, NombreConcepto = "REEMBOLSOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.02", CuentaContableId = 8 }
        );

        var cliente = new Cliente
        {
            Id = 50,
            EmpresaId = 6,
            Nombre = "SEGUROS CARACAS C.A.",
            Rif = "J000389233",
            TipoIdentificacion = "RIF",
            Direccion = "CARACAS"
        };
        context.Clientes.Add(cliente);

        var medico = new Medico
        {
            Id = 70,
            EmpresaId = 6,
            NombreCompleto = "DR. JUAN PEREZ",
            Rif = "V123456789",
            Especialidad = "CARDIOLOGIA",
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        };
        context.Medicos.Add(medico);

        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );
        context.Categorias.Add(new Categoria { IdCategoria = 20, EmpresaId = 6, Nombre = "SERVICIOS CLINICOS" });

        context.Productos.AddRange(
            new Producto { CodigoProd = "SERV01", EmpresaId = 6, Descripcion = "CONSULTA ESPECIALIZADA", IdCategoria = 20, IdTasaIVA = 1, EsServicio = true, ControlaInventario = false, NaturalezaItem = "SERVICIO", CategoriaFiscalClinica = "ATENCION_CLINICA", ConceptoOperacionalId = 10 },
            new Producto { CodigoProd = "INS01", EmpresaId = 6, Descripcion = "KIT QUIRURGICO GRAVADO", IdCategoria = 20, IdTasaIVA = 2, EsServicio = false, ControlaInventario = true, StockActual = 50m, NaturalezaItem = "PRODUCTO", CategoriaFiscalClinica = "GRAVADOS_OTROS", ConceptoOperacionalId = 10 },
            new Producto { CodigoProd = "HON01", EmpresaId = 6, Descripcion = "HONORARIO CARDIOLOGIA", IdCategoria = 20, IdTasaIVA = 1, EsServicio = true, ControlaInventario = false, NaturalezaItem = "HONORARIO", CategoriaFiscalClinica = "HONORARIOS_TERCEROS", ConceptoOperacionalId = 11 }
        );
        context.ProductosUnidad.AddRange(
            new ProductosUnidad { IdProductoUnidad = 101, CodigoProd = "SERV01", NombreUnidad = "SERVICIO", CantidadEquivalente = 1m, PrecioMonedaBase = 50m },
            new ProductosUnidad { IdProductoUnidad = 102, CodigoProd = "INS01", NombreUnidad = "UNIDAD", CantidadEquivalente = 1m, PrecioMonedaBase = 20m },
            new ProductosUnidad { IdProductoUnidad = 103, CodigoProd = "HON01", NombreUnidad = "SERVICIO", CantidadEquivalente = 1m, PrecioMonedaBase = 100m }
        );

        var tasa = 50.0000m;
        var factura = new Venta
        {
            VentaId = 100,
            EmpresaId = 6,
            FechaVenta = hoy,
            TipoDocumento = "FAC",
            EstadoFiscal = "EMITIDA",
            TipoTransaccion = "01",
            NumeroFactura = "000001",
            NumeroControl = "00-000100",
            Origen = "POS",
            FormatoEmision = "FORMA_LIBRE",
            EmisionResumidaClinica = emisionResumida,
            ContieneTerceros = true,
            TasaDeCambio = tasa,
            ClienteId = 50,
            Paciente = "MARIA RODRIGUEZ",
            CedulaHistoria = "HC-000001",
            SubtotalMonedaBase = 250m, // 50 + (5*20=100) + 100
            IvaMonedaBase = 16m,       // 16% sobre 100
            TotalMonedaBase = 266m,
            SubtotalMonedaExt = 12500m,
            IvaMonedaExt = 800m,
            TotalMonedaExt = 13300m,
            Usuario = "cajero",
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    IdDetalle = 1001,
                    VentaId = 100,
                    CodigoProd = "SERV01",
                    IdProductoUnidad = 101,
                    NombreUnidad = "SERVICIO",
                    ConceptoOperacionalId = 10,
                    DescripcionSnapshot = "CONSULTA ESPECIALIZADA",
                    Cantidad = 1m,
                    TasaIVA = 0m,
                    PrecioUnitarioMonedaBase = 50m,
                    SubtotalLineaMonedaBase = 50m,
                    TotalLineaMonedaBase = 50m,
                    PrecioUnitarioMonedaExt = 2500m,
                    SubtotalLineaMonedaExt = 2500m,
                    IvaLineaMonedaExt = 0m,
                    TotalLineaMonedaExt = 2500m,
                    NaturalezaItem = "SERVICIO",
                    CategoriaFiscalClinica = "ATENCION_CLINICA"
                },
                new VentaDetalle
                {
                    IdDetalle = 1002,
                    VentaId = 100,
                    CodigoProd = "INS01",
                    IdProductoUnidad = 102,
                    NombreUnidad = "UNIDAD",
                    ConceptoOperacionalId = 10,
                    DescripcionSnapshot = "KIT QUIRURGICO GRAVADO",
                    Cantidad = 5m,
                    TasaIVA = 16m,
                    PrecioUnitarioMonedaBase = 20m,
                    SubtotalLineaMonedaBase = 100m,
                    TotalLineaMonedaBase = 116m,
                    PrecioUnitarioMonedaExt = 1000m,
                    SubtotalLineaMonedaExt = 5000m,
                    IvaLineaMonedaExt = 800m,
                    TotalLineaMonedaExt = 5800m,
                    NaturalezaItem = "PRODUCTO",
                    CategoriaFiscalClinica = "GRAVADOS_OTROS"
                },
                new VentaDetalle
                {
                    IdDetalle = 1003,
                    VentaId = 100,
                    CodigoProd = "HON01",
                    IdProductoUnidad = 103,
                    NombreUnidad = "SERVICIO",
                    ConceptoOperacionalId = 11,
                    DescripcionSnapshot = "HONORARIO CARDIOLOGIA",
                    Cantidad = 1m,
                    TasaIVA = 0m,
                    PrecioUnitarioMonedaBase = 100m,
                    SubtotalLineaMonedaBase = 100m,
                    TotalLineaMonedaBase = 100m,
                    PrecioUnitarioMonedaExt = 5000m,
                    SubtotalLineaMonedaExt = 5000m,
                    IvaLineaMonedaExt = 0m,
                    TotalLineaMonedaExt = 5000m,
                    EsCuentaDeTerceros = true,
                    MedicoId = 70,
                    MedicoNombre = "DR. JUAN PEREZ",
                    MedicoRif = "V123456789",
                    NaturalezaItem = "HONORARIO",
                    CategoriaFiscalClinica = "HONORARIOS_TERCEROS"
                }
            }
        };
        context.Ventas.Add(factura);
        await context.SaveChangesAsync();

        return (50, 100, 1001, 1002, 1003);
    }

    [Fact]
    public async Task NotaCreditoTotal_CorrelativoIndependiente_SnapshotEspejo_YEstadoAnuladaNc()
    {
        await using var context = CrearContexto();
        var (_, facturaId, _, _, _) = await SembrarFacturaBaseAsync(context, emisionResumida: true);
        var ctrl = CrearVentasController(context);

        var res = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Error en datos de facturación al emitir",
            NumeroControl = "00-000101",
            TasaDeCambio = 75m // Debe ser ignorada y forzada a 50.0000
        });

        var ok = Assert.IsType<OkObjectResult>(res);
        var nc = Assert.IsType<Venta>(ok.Value);

        Assert.Equal("NC", nc.TipoDocumento);
        Assert.Equal("02", nc.TipoTransaccion);
        Assert.Equal("000001", nc.NumeroFactura); // Correlativo NC independiente del FAC #000001
        Assert.Equal("00-000101", nc.NumeroControl);
        Assert.Equal(50.0000m, nc.TasaDeCambio);
        Assert.Equal(266m, nc.TotalMonedaBase); // Montos positivos en BD
        Assert.Equal(13300m, nc.TotalMonedaExt);
        Assert.True(nc.EmisionResumidaClinica);
        Assert.False(string.IsNullOrWhiteSpace(nc.SnapshotFiscalJson));

        var facActualizada = await context.Ventas.FindAsync(facturaId);
        Assert.Equal("ANULADA_NC", facActualizada!.EstadoFiscal);
        Assert.False(facActualizada.IsAnulada);

        // No debe permitir emitir una segunda NC sobre una factura ANULADA_NC
        var resSegundaNc = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_PARCIAL",
            MotivoAjuste = "Intento duplicado",
            NumeroControl = "00-000102",
            Lineas = new() { new CrearNotaAjusteLineaDto { DetalleOrigenId = 1001, Cantidad = 1m } }
        });
        Assert.IsType<BadRequestObjectResult>(resSegundaNc);
    }

    [Fact]
    public async Task NotaCreditoParcial_ControlAntiSobregiroPorRenglon()
    {
        await using var context = CrearContexto();
        var (_, facturaId, _, detInsId, _) = await SembrarFacturaBaseAsync(context, emisionResumida: false);
        var ctrl = CrearVentasController(context);

        // 1. Primera NC parcial: devuelve 2 de las 5 unidades del kit gravado
        var res1 = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_PARCIAL",
            MotivoAjuste = "Devolución parcial de 2 kits quirúrgicos",
            NumeroControl = "00-000101",
            Lineas = new() { new CrearNotaAjusteLineaDto { DetalleOrigenId = detInsId, Cantidad = 2m } }
        });
        var ok1 = Assert.IsType<OkObjectResult>(res1);
        var nc1 = Assert.IsType<Venta>(ok1.Value);

        Assert.Equal(40m, nc1.SubtotalMonedaBase);
        Assert.Equal(6.40m, nc1.IvaMonedaBase);
        Assert.Equal(46.40m, nc1.TotalMonedaBase);

        var fac = await context.Ventas.FindAsync(facturaId);
        Assert.Equal("EMITIDA", fac!.EstadoFiscal); // Sigue activa

        // Verificar saldos disponibles: quedan 3 unidades
        var resSaldos = await ctrl.GetSaldosAjusteFactura(facturaId, empresaId: 6);
        var okSaldos = Assert.IsType<OkObjectResult>(resSaldos.Result);
        var saldos = Assert.IsType<SaldoAjusteFacturaDto>(okSaldos.Value);
        var insSaldo = saldos.Detalles.Single(d => d.IdDetalle == detInsId);
        Assert.Equal(3m, insSaldo.CantidadDisponible);
        Assert.Equal(60m, insSaldo.SubtotalDisponibleUSD);

        // 2. Segunda NC parcial intentando acreditar 4 unidades (> 3 disponibles) -> bloqueada
        var resSobregiro = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_PARCIAL",
            MotivoAjuste = "Intento de sobregiro",
            NumeroControl = "00-000102",
            Lineas = new() { new CrearNotaAjusteLineaDto { DetalleOrigenId = detInsId, Cantidad = 4m } }
        });
        var bad = Assert.IsType<BadRequestObjectResult>(resSobregiro);
        Assert.Contains("anti-sobregiro", bad.Value!.ToString()!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NotaCreditoDescuento_BloqueaTasaOrigen_YPreservaCondicionTributaria()
    {
        await using var context = CrearContexto();
        var (_, facturaId, detServId, detInsId, _) = await SembrarFacturaBaseAsync(context);
        var ctrl = CrearVentasController(context);

        // Descuento 20% sobre consulta exenta ($50 -> $10) y 10% sobre kit gravado ($100 -> $10 + IVA 16%)
        var res = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            TipoDocumento = "NC",
            TipoAjuste = "DESCUENTO",
            MotivoAjuste = "Descuento comercial posterior por convenio",
            NumeroControl = "00-000103",
            TasaDeCambio = 88.8888m, // Debe ignorarse
            Lineas = new()
            {
                new CrearNotaAjusteLineaDto { DetalleOrigenId = detServId, PorcentajeDescuento = 20m },
                new CrearNotaAjusteLineaDto { DetalleOrigenId = detInsId, PorcentajeDescuento = 10m }
            }
        });

        var ok = Assert.IsType<OkObjectResult>(res);
        var nc = Assert.IsType<Venta>(ok.Value);

        Assert.Equal(50.0000m, nc.TasaDeCambio); // Bloqueada a factura origen
        Assert.Equal("02", nc.TipoTransaccion);
        Assert.Equal(20m, nc.SubtotalMonedaBase);
        Assert.Equal(1.60m, nc.IvaMonedaBase); // Solo 16% sobre los $10 del kit gravado
        Assert.Equal(21.60m, nc.TotalMonedaBase);
        Assert.Equal(1080m, nc.TotalMonedaExt);
    }

    [Fact]
    public async Task NotaDebitoReversoNc_RestauraEstadoEmitida_YCorrelativoNdPropio()
    {
        await using var context = CrearContexto();
        var (_, facturaId, _, _, _) = await SembrarFacturaBaseAsync(context);
        var ctrl = CrearVentasController(context);

        // 1. Emitir NC total -> factura pasa a ANULADA_NC
        var resNc = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "NC emitida por error operativo",
            NumeroControl = "00-000101"
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resNc).Value);
        Assert.Equal("ANULADA_NC", (await context.Ventas.FindAsync(facturaId))!.EstadoFiscal);

        // 2. Emitir ND Reverso de NC -> restaura EMITIDA
        var resNd = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            NotaRevertidaId = nc.VentaId,
            TipoDocumento = "ND",
            TipoAjuste = "REVERSO_NC",
            MotivoAjuste = "Reverso de NC #000001 emitida por equivocación",
            NumeroControl = "00-000102",
            TasaDeCambio = 95m // Debe heredar tasa de la factura / NC
        });
        var nd = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resNd).Value);

        Assert.Equal("ND", nd.TipoDocumento);
        Assert.Equal("02", nd.TipoTransaccion);
        Assert.Equal("000001", nd.NumeroFactura); // Serie ND independiente
        Assert.Equal(nc.VentaId, nd.NotaRevertidaId);
        Assert.Equal(50.0000m, nd.TasaDeCambio);
        Assert.Equal(266m, nd.TotalMonedaBase);

        var facRestaurada = await context.Ventas.FindAsync(facturaId);
        Assert.Equal("EMITIDA", facRestaurada!.EstadoFiscal);

        // 3. No permite revertir dos veces la misma NC
        var resNdDup = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            NotaRevertidaId = nc.VentaId,
            TipoDocumento = "ND",
            TipoAjuste = "REVERSO_NC",
            MotivoAjuste = "Doble reverso",
            NumeroControl = "00-000103"
        });
        Assert.IsType<BadRequestObjectResult>(resNdDup);
    }

    [Fact]
    public async Task AnulacionFisica_ExigeRetencionFisica_YAutorizacionSupervisor()
    {
        await using var context = CrearContexto();
        var (_, facturaId, _, _, _) = await SembrarFacturaBaseAsync(context);
        var ctrlCajero = CrearVentasController(context, usuarioId: 2, username: "cajero", rol: "FacturacionCaja");

        // 1. Bloqueado si no confirma retención física
        var resSinCheck = await ctrlCajero.AnularVenta(facturaId, new AnularVentaFisicaDto
        {
            EmpresaId = 6,
            Motivo = "Hoja atascada",
            ConfirmacionDocumentoNoEntregado = false,
            ClaveSupervisor = "ClaveSup123!"
        });
        Assert.IsType<BadRequestObjectResult>(resSinCheck);

        // 2. Bloqueado si cajero no ingresa clave válida de supervisor
        var resSinSup = await ctrlCajero.AnularVenta(facturaId, new AnularVentaFisicaDto
        {
            EmpresaId = 6,
            Motivo = "Hoja atascada",
            ConfirmacionDocumentoNoEntregado = true,
            ClaveSupervisor = "ClaveIncorrecta"
        });
        Assert.IsType<BadRequestObjectResult>(resSinSup);

        // 3. Éxito con período abierto + checkbox + clave supervisor válida
        var resOk = await ctrlCajero.AnularVenta(facturaId, new AnularVentaFisicaDto
        {
            EmpresaId = 6,
            Motivo = "Hoja dañada al imprimir en caja",
            ConfirmacionDocumentoNoEntregado = true,
            ClaveSupervisor = "ClaveSup123!"
        });
        Assert.IsType<OkObjectResult>(resOk);

        var fac = await context.Ventas.FindAsync(facturaId);
        Assert.True(fac!.IsAnulada);
        Assert.Equal("ANULADA_FISICA", fac.EstadoFiscal);
        Assert.Equal("03", fac.TipoTransaccion);
        Assert.True(fac.ConfirmacionRetencionFisica);
        Assert.Equal("supervisor", fac.UsuarioAnulacionFisica);
    }

    [Fact]
    public async Task LibroVentas_SignoNegativoEnNc_YColumnasFiscalesCompletas()
    {
        await using var context = CrearContexto();
        var (_, facturaId, detServId, detInsId, detHonId) = await SembrarFacturaBaseAsync(context);
        var ctrl = CrearVentasController(context);
        var hoy = DateHelper.GetVenezuelaTime();

        // Emitir NC parcial afectando servicio exento ($50), 2 kits gravados ($40 + IVA $6.40) y honorario médico ($100)
        var resNc = await ctrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = facturaId,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_PARCIAL",
            MotivoAjuste = "Ajuste parcial de ítem 1, 2 y 3",
            NumeroControl = "00-000101",
            Lineas = new()
            {
                new CrearNotaAjusteLineaDto { DetalleOrigenId = detServId, Cantidad = 1m },
                new CrearNotaAjusteLineaDto { DetalleOrigenId = detInsId, Cantidad = 2m },
                new CrearNotaAjusteLineaDto { DetalleOrigenId = detHonId, Cantidad = 1m }
            }
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(resNc).Value);

        var libroSvc = new LibroVentasService(context);
        var libro = await libroSvc.GenerarLibroVentasAsync(6, hoy.Date, hoy.Date);

        var filaFac = libro.Filas.Single(f => f.VentaId == facturaId);
        var filaNc = libro.Filas.Single(f => f.VentaId == nc.VentaId);

        Assert.Equal("01", filaFac.TipoDocumento);
        Assert.Equal("000001", filaFac.NumeroFactura);
        Assert.Equal(13300m, filaFac.TotalVentasConIva); // Total documento Bs (7500 propios + 800 IVA + 5000 terceros)
        Assert.Equal(5000m, filaFac.VentasCuentaTerceros);

        Assert.Equal("02", filaNc.TipoDocumento);
        Assert.Equal(string.Empty, filaNc.NumeroFactura);
        Assert.Equal("000001", filaNc.NumeroNotaCredito);
        Assert.Equal("000001", filaNc.NumeroFacturaAfectada);
        Assert.Equal(-9820m, filaNc.TotalVentasConIva);      // -(2500 + 2320 + 5000 terceros)
        Assert.Equal(-2500m, filaNc.VentasExentas);
        Assert.Equal(-2000m, filaNc.BaseImponibleContribuyente);
        Assert.Equal(-320m, filaNc.DebitoFiscalContribuyente);
        Assert.Equal(-5000m, filaNc.VentasCuentaTerceros);

        // Netos consolidados del período en Resumen
        Assert.Equal(3480m, libro.Resumen.TotalVentasConIva);   // 8300 - 4820
        Assert.Equal(0m, libro.Resumen.TotalVentasExentas);     // 2500 - 2500
        Assert.Equal(3000m, libro.Resumen.TotalBaseImponibleContribuyente); // 5000 - 2000
        Assert.Equal(480m, libro.Resumen.TotalDebitoFiscalContribuyente);   // 800 - 320
        Assert.Equal(0m, libro.Resumen.VentasCuentaTerceros);   // 5000 - 5000
    }
}
