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

public class HonorariosNotasAjusteTests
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

    private static ClaimsPrincipal CrearUsuario(int usuarioId = 1, string username = "supervisor", string rol = "AdminEmpresa")
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuarioId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, rol)
        }, "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    private static VentasController CrearVentasController(TytedContext context)
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var controller = new VentasController(
            new VentaService(context, new CorrelativoService(context), motor, new BancosService(context)),
            context,
            motor,
            new EmpresaAccessService(context),
            new LibroVentasService(context));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = CrearUsuario() }
        };
        return controller;
    }

    private static LiquidacionesMedicosController CrearLiquidacionesController(TytedContext context)
    {
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var controller = new LiquidacionesMedicosController(
            context,
            new EmpresaAccessService(context),
            motor,
            new BancosService(context));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = CrearUsuario() }
        };
        return controller;
    }

    private static async Task<Venta> SembrarFacturaHonorarioAsync(TytedContext context, decimal montoUsd = 150m, decimal tasa = 50m)
    {
        var hoy = DateHelper.GetVenezuelaTime();
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);

        context.Empresa.Add(new Empresa
        {
            Id = 6,
            RazonSocial = "Clínica Salud Integral C.A.",
            RIF = "J400000061",
            TipoPerfil = "ERP_CLINICA",
            TipoContribuyente = "Ordinario",
            FormatoEmision = "FORMA_LIBRE"
        });
        context.Usuarios.Add(new Usuario
        {
            Id = 1,
            Username = "supervisor",
            Rol = "AdminEmpresa",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("ClaveSup123!"),
            Activo = true
        });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa
        {
            UsuarioId = 1,
            EmpresaId = 6,
            RolEnEmpresa = "AdminEmpresa",
            Activo = true
        });
        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 6,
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
            new CuentaContable { Id = 1, EmpresaId = 6, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 2, EmpresaId = 6, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 3, EmpresaId = 6, CodigoCuenta = "2.1.1.02", NombreCuenta = "ISLR Retenido por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { Id = 4, EmpresaId = 6, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 5, EmpresaId = 6, CodigoCuenta = "2.1.4.01", NombreCuenta = "Anticipos de Pacientes", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 6, EmpresaId = 6, CodigoCuenta = "2.1.4.02", NombreCuenta = "Reembolsos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { Id = 7, EmpresaId = 6, CodigoCuenta = "4.1.1", NombreCuenta = "Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true },
            new CuentaContable { Id = 8, EmpresaId = 6, CodigoCuenta = "4.1.9.01", NombreCuenta = "Devoluciones y Descuentos en Ventas", TipoCuenta = "Ingreso", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true }
        );

        context.ConceptosOperacionales.AddRange(
            new ConceptoOperacional { Id = 10, EmpresaId = 6, NombreConcepto = "Servicios Médicos", TipoOperacion = "VENTA", CuentaContable = "4.1.1", CuentaContableId = 7 },
            new ConceptoOperacional { Id = 11, EmpresaId = 6, NombreConcepto = "HONORARIOS_MEDICOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.1.08", CuentaContableId = 4 },
            new ConceptoOperacional { Id = 12, EmpresaId = 6, NombreConcepto = "DEVOLUCIONES_DESCUENTOS_VENTAS", TipoOperacion = "SISTEMA", CuentaContable = "4.1.9.01", CuentaContableId = 8 },
            new ConceptoOperacional { Id = 13, EmpresaId = 6, NombreConcepto = "ANTICIPOS_PACIENTES", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.01", CuentaContableId = 5 },
            new ConceptoOperacional { Id = 14, EmpresaId = 6, NombreConcepto = "REEMBOLSOS_POR_PAGAR", TipoOperacion = "SISTEMA", CuentaContable = "2.1.4.02", CuentaContableId = 6 },
            new ConceptoOperacional { Id = 15, EmpresaId = 6, NombreConcepto = "CXC_CLIENTES", TipoOperacion = "SISTEMA", CuentaContable = "1.1.3.01", CuentaContableId = 2 },
            new ConceptoOperacional { Id = 16, EmpresaId = 6, NombreConcepto = "ISLR_RETENIDO", TipoOperacion = "SISTEMA", CuentaContable = "2.1.1.02", CuentaContableId = 3 },
            new ConceptoOperacional { Id = 17, EmpresaId = 6, NombreConcepto = "DEVOLUCION_CONTADO_CAJA", TipoOperacion = "SISTEMA", CuentaContable = "1.1.1.1.01", CuentaContableId = 1 }
        );

        context.EmpresaConfigs.Add(new EmpresaConfig { EmpresaId = 6, Clave = "UnidadTributariaVigente", Valor = "9" });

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
        context.Medicos.Add(new Medico
        {
            Id = 70,
            EmpresaId = 6,
            NombreCompleto = "DR. JUAN PEREZ",
            Rif = "V123456789",
            Especialidad = "CARDIOLOGIA",
            PorcentajeComisionClinica = 20m,
            CuentaContablePasivo = "2.1.1.1.08",
            Activo = true
        });
        context.TasasIVA.Add(new TasaIVA { IdTasaIVA = 1, Nombre = "Exento", Porcentaje = 0m });
        context.Categorias.Add(new Categoria { IdCategoria = 20, EmpresaId = 6, Nombre = "HONORARIOS" });
        context.Productos.Add(new Producto
        {
            CodigoProd = "HON01",
            EmpresaId = 6,
            Descripcion = "HONORARIO CARDIOLOGIA",
            IdCategoria = 20,
            IdTasaIVA = 1,
            EsServicio = true,
            ControlaInventario = false,
            NaturalezaItem = "HONORARIO",
            CategoriaFiscalClinica = "HONORARIOS_TERCEROS",
            ConceptoOperacionalId = 11
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 103,
            CodigoProd = "HON01",
            NombreUnidad = "SERVICIO",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = montoUsd
        });

        var montoBs = Math.Round(montoUsd * tasa, 2);
        var factura = new Venta
        {
            VentaId = 100,
            EmpresaId = 6,
            FechaVenta = hoy,
            TipoDocumento = "FAC",
            EstadoFiscal = "EMITIDA",
            TipoTransaccion = "01",
            NumeroFactura = "000017",
            NumeroControl = "00-000017",
            Origen = "POS",
            FormatoEmision = "FORMA_LIBRE",
            ContieneTerceros = true,
            TasaDeCambio = tasa,
            ClienteId = 50,
            PacienteId = 50,
            Paciente = "MARIA RODRIGUEZ",
            SubtotalMonedaBase = montoUsd,
            TotalMonedaBase = montoUsd,
            SubtotalMonedaExt = montoBs,
            TotalMonedaExt = montoBs,
            TotalAPagarMonedaBase = montoUsd,
            TotalAPagarMonedaExt = montoBs,
            Usuario = "supervisor",
            Detalles = new List<VentaDetalle>
            {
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
                    PrecioUnitarioMonedaBase = montoUsd,
                    SubtotalLineaMonedaBase = montoUsd,
                    TotalLineaMonedaBase = montoUsd,
                    PrecioUnitarioMonedaExt = montoBs,
                    SubtotalLineaMonedaExt = montoBs,
                    TotalLineaMonedaExt = montoBs,
                    EsCuentaDeTerceros = true,
                    MedicoId = 70,
                    MedicoNombre = "DR. JUAN PEREZ",
                    MedicoRif = "V123456789",
                    PorcentajeComisionClinica = 20m,
                    NaturalezaItem = "HONORARIO"
                }
            }
        };
        context.Ventas.Add(factura);
        await context.SaveChangesAsync();
        return factura;
    }

    private static JsonDocument OkJson(IActionResult result)
    {
        if (result is BadRequestObjectResult bad)
            throw new Xunit.Sdk.XunitException($"BadRequest inesperado: {JsonSerializer.Serialize(bad.Value, JsonOpts)}");
        var ok = Assert.IsType<OkObjectResult>(result);
        return JsonDocument.Parse(JsonSerializer.Serialize(ok.Value, JsonOpts));
    }

    [Fact]
    public async Task FacturaNoLiquidada150_NcTotal150_CompensaAutomaticamente_CeroEnPendientesYCeroEnAjustes()
    {
        await using var context = CrearContexto();
        await SembrarFacturaHonorarioAsync(context, montoUsd: 150m, tasa: 50m);
        var ventasCtrl = CrearVentasController(context);
        var liqCtrl = CrearLiquidacionesController(context);

        var ncRes = await ventasCtrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Anulación total factura no liquidada",
            NumeroControl = "00-000018",
            DestinoExcedenteNC = "ANTICIPO"
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(ncRes).Value);

        // Ajuste debe guardarse como COMPENSADO_AUTO, nunca como PENDIENTE
        var ajuste = await context.AjustesHonorariosMedicos.SingleAsync(a => a.NotaAjusteId == nc.VentaId);
        Assert.False(ajuste.YaEstabaLiquidado);
        Assert.Equal("DEBITO_NC", ajuste.TipoAjuste);
        Assert.Equal("COMPENSADO_AUTO", ajuste.Estado);

        // GetHonorariosPendientes: 0 filas en items, 0 filas en ajustesPendientes, 1 fila en compensadosAuto
        using var pendDoc = OkJson(await liqCtrl.GetHonorariosPendientes(6, null));
        Assert.Equal(0, pendDoc.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(0, pendDoc.RootElement.GetProperty("ajustesPendientes").GetArrayLength());
        Assert.Equal(1, pendDoc.RootElement.GetProperty("compensadosAuto").GetArrayLength());

        // Rechaza intentar aplicarlo manualmente en CrearLiquidacion (doble descuento bloqueado)
        // Aunque el detalle no está pendiente, verificamos el bloqueo explícito sobre ajusteHonorarioIds
        var badLiq = await liqCtrl.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 6,
            MedicoId = 70,
            VentaDetalleIds = new List<int> { 1003 },
            AjusteHonorarioIds = new List<int> { ajuste.Id }
        });
        Assert.IsType<BadRequestObjectResult>(badLiq);

        // Si se emite una ND REVERSO_NC sobre esa NC, el ajuste COMPENSADO_AUTO pasa a ANULADO y vuelve a items
        var ndRevRes = await ventasCtrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            NotaRevertidaId = nc.VentaId,
            TipoDocumento = "ND",
            TipoAjuste = "REVERSO_NC",
            MotivoAjuste = "Reverso NC errónea",
            NumeroControl = "00-000019"
        });
        Assert.IsType<OkObjectResult>(ndRevRes);
        var ajusteRecargado = await context.AjustesHonorariosMedicos.FindAsync(ajuste.Id);
        Assert.Equal("ANULADO", ajusteRecargado!.Estado);

        using var pendTrasRev = OkJson(await liqCtrl.GetHonorariosPendientes(6, null));
        Assert.Equal(1, pendTrasRev.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(150m, pendTrasRev.RootElement.GetProperty("items")[0].GetProperty("montoBrutoUSD").GetDecimal());
    }

    [Fact]
    public async Task FacturaNoLiquidada150_NcParcial50_NeteaTablaSuperiorEn100YCeroEnAjustes_YLiquidaSobreNeto()
    {
        await using var context = CrearContexto();
        await SembrarFacturaHonorarioAsync(context, montoUsd: 150m, tasa: 50m);
        var ventasCtrl = CrearVentasController(context);
        var liqCtrl = CrearLiquidacionesController(context);

        var ncRes = await ventasCtrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "DESCUENTO",
            MotivoAjuste = "Rebaja parcial de honorario",
            NumeroControl = "00-000020",
            DestinoExcedenteNC = "ANTICIPO",
            Lineas = new List<CrearNotaAjusteLineaDto>
            {
                new CrearNotaAjusteLineaDto
                {
                    DetalleOrigenId = 1003,
                    Cantidad = 1m,
                    MontoAjusteUSD = 50m
                }
            }
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(ncRes).Value);

        var ajuste = await context.AjustesHonorariosMedicos.SingleAsync(a => a.NotaAjusteId == nc.VentaId);
        Assert.False(ajuste.YaEstabaLiquidado);
        Assert.Equal("DEBITO_NC", ajuste.TipoAjuste);
        Assert.Equal("APLICADO_EN_PENDIENTE", ajuste.Estado);

        // Tabla superior: 1 fila por $100 netos ($150 orig - $50 NC). Bloque inferior: 0 filas
        using var pendDoc = OkJson(await liqCtrl.GetHonorariosPendientes(6, null));
        var items = pendDoc.RootElement.GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(100m, items[0].GetProperty("montoBrutoUSD").GetDecimal());
        Assert.Equal(150m, items[0].GetProperty("montoOriginalUSD").GetDecimal());
        Assert.Equal(50m, items[0].GetProperty("montoAjustadoNcUSD").GetDecimal());
        Assert.Equal(0, pendDoc.RootElement.GetProperty("ajustesPendientes").GetArrayLength());

        // Al liquidar: Bruto = $100 (5000 Bs), Comisión 20% = $20 (1000 Bs), Neto antes ISLR = 4000 Bs, ISLR 3% = 120 Bs, Neto a pagar = 3880 Bs
        var liqRes = await liqCtrl.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 6,
            MedicoId = 70,
            VentaDetalleIds = new List<int> { 1003 },
            AjusteHonorarioIds = new List<int>(),
            PorcentajeComisionClinica = 20m,
            PorcentajeIslr = 3m,
            AplicaSustraendo = false,
            TasaDeCambio = 50m,
            PagarInmediatamente = false
        });
        var liq = Assert.IsType<LiquidacionMedico>(Assert.IsType<OkObjectResult>(liqRes).Value);
        Assert.Equal(100m, liq.TotalBrutoUSD);
        Assert.Equal(5000m, liq.TotalBrutoBs);
        Assert.Equal(20m, liq.MontoComisionClinicaUSD);
        Assert.Equal(120m, liq.MontoIslrRetenidoBs);
        Assert.Equal(3880m, liq.NetoAPagarMedicoBs);

        // Ajuste parcial quedó marcado como APLICADO vinculado a la liquidación
        var ajustePost = await context.AjustesHonorariosMedicos.FindAsync(ajuste.Id);
        Assert.Equal("APLICADO", ajustePost!.Estado);
        Assert.Equal(liq.Id, ajustePost.LiquidacionAplicadaId);
    }

    [Fact]
    public async Task FacturaYaLiquidada150_NcTotal150_CeroEnItemsYUnDebitoEnAjustesPendientes()
    {
        await using var context = CrearContexto();
        await SembrarFacturaHonorarioAsync(context, montoUsd: 150m, tasa: 50m);
        var ventasCtrl = CrearVentasController(context);
        var liqCtrl = CrearLiquidacionesController(context);

        // 1. Liquidar primero la factura de $150
        var liqRes = await liqCtrl.CrearLiquidacion(new CrearLiquidacionMedicoDto
        {
            EmpresaId = 6,
            MedicoId = 70,
            VentaDetalleIds = new List<int> { 1003 },
            PorcentajeComisionClinica = 20m,
            PorcentajeIslr = 3m,
            AplicaSustraendo = false,
            TasaDeCambio = 50m,
            PagarInmediatamente = false
        });
        var liqInicial = Assert.IsType<LiquidacionMedico>(Assert.IsType<OkObjectResult>(liqRes).Value);

        // 2. Emitir NC Total por $150 con supervisor
        var ncRes = await ventasCtrl.EmitirNotaAjuste(new CrearNotaAjusteVentaDto
        {
            EmpresaId = 6,
            FacturaOrigenId = 100,
            TipoDocumento = "NC",
            TipoAjuste = "ANULACION_TOTAL",
            MotivoAjuste = "Anulación posterior a liquidación",
            NumeroControl = "00-000021",
            DestinoExcedenteNC = "ANTICIPO",
            ClaveSupervisor = "ClaveSup123!"
        });
        var nc = Assert.IsType<Venta>(Assert.IsType<OkObjectResult>(ncRes).Value);

        var ajuste = await context.AjustesHonorariosMedicos.SingleAsync(a => a.NotaAjusteId == nc.VentaId);
        Assert.True(ajuste.YaEstabaLiquidado);
        Assert.Equal(liqInicial.Id, ajuste.LiquidacionOrigenId);
        Assert.Equal("DEBITO_NC", ajuste.TipoAjuste);
        Assert.Equal("PENDIENTE", ajuste.Estado);

        // 3. GetHonorariosPendientes: 0 filas en items, 1 fila DEBITO_NC (-$150) en ajustesPendientes
        using var pendDoc = OkJson(await liqCtrl.GetHonorariosPendientes(6, null));
        Assert.Equal(0, pendDoc.RootElement.GetProperty("items").GetArrayLength());
        var ajustes = pendDoc.RootElement.GetProperty("ajustesPendientes");
        Assert.Equal(1, ajustes.GetArrayLength());
        Assert.Equal("DEBITO_NC", ajustes[0].GetProperty("tipoAjuste").GetString());
        Assert.Equal(-150m, ajustes[0].GetProperty("montoBrutoUSD").GetDecimal());
        Assert.True(ajustes[0].GetProperty("yaEstabaLiquidado").GetBoolean());
    }
}
