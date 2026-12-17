using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Controllers;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class DuplicadoFiscalComprasGastosTests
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
            new Claim(ClaimTypes.Role, "AdminEmpresa")
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<(PeriodoContable Sept, PeriodoContable Oct, ProductosUnidad Unidad)> SembrarBaseAsync(TytedContext context)
    {
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Empresa Fiscal", RIF = "J-11111111-1" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });

        var sept = new PeriodoContable
        {
            EmpresaId = 1, Anio = 2026, Mes = 9, TipoPeriodo = "Mensual", Nombre = "Septiembre 2026",
            FechaInicio = new DateTime(2026, 9, 1), FechaFin = new DateTime(2026, 9, 30, 23, 59, 59),
            Estado = "Abierto", Cerrado = false
        };
        var oct = new PeriodoContable
        {
            EmpresaId = 1, Anio = 2026, Mes = 10, TipoPeriodo = "Mensual", Nombre = "Octubre 2026",
            FechaInicio = new DateTime(2026, 10, 1), FechaFin = new DateTime(2026, 10, 31, 23, 59, 59),
            Estado = "Abierto", Cerrado = false
        };
        context.PeriodosContables.AddRange(sept, oct);

        context.Proveedores.AddRange(
            new Proveedor { CodigoProv = 10, EmpresaId = 1, Razonsocial = "FARMATODO C.A.", RIF = "J-00020200-1" },
            new Proveedor { CodigoProv = 11, EmpresaId = 1, Razonsocial = "FARMATODO SUCURSAL", RIF = "j000202001" }
        );

        context.Productos.Add(new Producto
        {
            CodigoProd = "INS-01",
            EmpresaId = 1,
            Descripcion = "GUANTES DESCARTABLES",
            IdCategoria = 1,
            IdTasaIVA = 1,
            CodigoProv = 10,
            TipoArt = "Bien",
            EsServicio = false
        });
        var unidad = new ProductosUnidad
        {
            IdProductoUnidad = 100,
            CodigoProd = "INS-01",
            NombreUnidad = "CAJA",
            CantidadEquivalente = 1m
        };
        context.ProductosUnidad.Add(unidad);

        context.ConceptosOperacionales.Add(new ConceptoOperacional
        {
            Id = 50,
            EmpresaId = 1,
            TipoOperacion = "GASTO",
            NombreConcepto = "Servicios Públicos",
            CuentaContable = "5.1.2"
        });

        await context.SaveChangesAsync();
        return (sept, oct, unidad);
    }

    private static (ComprasController ComprasCtrl, GastosController GastosCtrl, GastosFiscalesController GastosFiscalesCtrl)
        CrearControladores(TytedContext context)
    {
        var user = CrearUsuarioAdmin();
        var access = new EmpresaAccessService(context);
        var validador = new ValidadorDuplicadoFiscalCompraService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var compraService = new CompraService(context, motor, validadorDuplicado: validador);
        var gastoService = new GastoService(context, validador);

        var comprasCtrl = new ComprasController(context, compraService, motor, access, validador)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        var gastosCtrl = new GastosController(gastoService, motor, context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        var gastosFiscalesCtrl = new GastosFiscalesController(context, access, motor, validador)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        return (comprasCtrl, gastosCtrl, gastosFiscalesCtrl);
    }

    private static Compra ConstruirCompraFiscal(int codigoProv, int periodoId, DateTime fecha, string factura, string control)
        => new Compra
        {
            EmpresaId = 1,
            CodigoProv = codigoProv,
            PeriodoFiscalId = periodoId,
            FechaCompra = fecha,
            NumeroFactura = factura,
            NumeroControl = control,
            TipoTransaccion = "01",
            TipoMoneda = "VES",
            TasaDeCambio = 50m,
            Detalles = new List<CompraDetalle>
            {
                new CompraDetalle
                {
                    CodigoProd = "INS-01",
                    IdProductoUnidad = 100,
                    UnidadCompra = "CAJA",
                    Cantidad = 1m,
                    CostoUnitarioMonedaExt = 1000m,
                    TasaIVA = 16m
                }
            }
        };

    [Fact]
    public async Task CompraVsCompra_ExactoYPorRifNormalizado_Retorna409Conflict()
    {
        await using var context = CrearContexto();
        var (sept, oct, _) = await SembrarBaseAsync(context);
        var (comprasCtrl, _, _) = CrearControladores(context);

        var primera = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, sept.Id, new DateTime(2026, 9, 10), " 00016001 ", "z7c0016001"));
        Assert.IsType<OkObjectResult>(primera.Result);

        // Segunda en otro periodo con mayúsculas/minúsculas distintas y proveedor duplicado por RIF normalizado
        var duplicada = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(11, oct.Id, new DateTime(2026, 10, 2), "00016001", "Z7C0016001"));

        var conflict = Assert.IsType<ConflictObjectResult>(duplicada.Result);
        var texto = conflict.Value?.ToString() ?? string.Empty;
        Assert.Contains("⛔ Factura duplicada:", texto);
        Assert.Contains("00016001", texto);
        Assert.Contains("Z7C0016001", texto);
        Assert.Contains("Compra", texto);
    }

    [Fact]
    public async Task CompraVsGasto_CruceEntrePeriodosYEdicion_Retorna409Conflict()
    {
        await using var context = CrearContexto();
        var (sept, oct, _) = await SembrarBaseAsync(context);
        var (comprasCtrl, gastosCtrl, gastosFiscalesCtrl) = CrearControladores(context);

        // 1. Compra en septiembre con serial en minúsculas (se normaliza al guardar)
        var resCompra = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, sept.Id, new DateTime(2026, 9, 15), "00021550", "z7c7034329"));
        var compraOk = Assert.IsType<OkObjectResult>(resCompra.Result);
        var compra = Assert.IsType<Compra>(compraOk.Value);
        Assert.Equal("Z7C7034329", compra.NumeroControl);

        // 2. Intentar registrar el MISMO documento en Gastos en octubre -> 409 Conflict
        var gastoDup = await gastosCtrl.CrearGasto(new CrearGastoFiscalDto
        {
            EmpresaId = 1,
            PeriodoFiscalId = oct.Id,
            Fecha = new DateTime(2026, 10, 4),
            Concepto = "Insumos varios",
            ConceptoOperacionalId = 50,
            CodigoProv = 10,
            NumeroFactura = "00021550",
            NumeroControl = "Z7C7034329",
            TipoTransaccion = "01",
            TasaDeCambio = 50m,
            Base16 = 500m,
            Iva16 = 80m
        });

        var conflictGasto = Assert.IsType<ConflictObjectResult>(gastoDup.Result);
        Assert.Contains("Compra", conflictGasto.Value?.ToString() ?? string.Empty);

        // 3. Registrar un gasto distinto y luego intentar editarlo al N°/Control de la compra -> 409 Conflict
        var gastoValido = await gastosCtrl.CrearGasto(new CrearGastoFiscalDto
        {
            EmpresaId = 1,
            PeriodoFiscalId = oct.Id,
            Fecha = new DateTime(2026, 10, 5),
            Concepto = "Otro gasto",
            ConceptoOperacionalId = 50,
            CodigoProv = 10,
            NumeroFactura = "00099999",
            NumeroControl = "Z7C7034329",
            TipoTransaccion = "01",
            TasaDeCambio = 50m,
            Base16 = 200m,
            Iva16 = 32m
        });
        var gastoOk = Assert.IsType<OkObjectResult>(gastoValido.Result);
        var gasto = Assert.IsType<Gasto>(gastoOk.Value);

        var editColision = await gastosFiscalesCtrl.Actualizar(gasto.Id, new ActualizarGastoFiscalDto
        {
            Fecha = new DateTime(2026, 10, 5),
            PeriodoFiscalId = oct.Id,
            ProveedorId = 10,
            NumeroFactura = "00021550",
            NumeroControl = "z7c7034329",
            TipoTransaccion = "01",
            ConceptoOperacionalId = 50,
            Concepto = "Otro gasto"
        });
        Assert.IsType<ConflictObjectResult>(editColision);

        // 4. Editar el gasto conservando su propio número -> permitido (excluye su propio ID)
        var editPropio = await gastosFiscalesCtrl.Actualizar(gasto.Id, new ActualizarGastoFiscalDto
        {
            Fecha = new DateTime(2026, 10, 6),
            PeriodoFiscalId = oct.Id,
            ProveedorId = 10,
            NumeroFactura = "00099999",
            NumeroControl = "Z7C7034329",
            TipoTransaccion = "01",
            ConceptoOperacionalId = 50,
            Concepto = "Otro gasto actualizado"
        });
        Assert.IsType<OkObjectResult>(editPropio);
    }

    [Fact]
    public async Task MaquinaFiscalVsFormaLibre_SerialRepetidoConFacturasDistintasPermitido_FormaLibreBloqueada()
    {
        await using var context = CrearContexto();
        var (sept, oct, _) = await SembrarBaseAsync(context);
        var (comprasCtrl, _, _) = CrearControladores(context);

        // Máquina fiscal Z7C7035750: dos facturas diferentes -> ambas permitidas
        var f1 = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, sept.Id, new DateTime(2026, 9, 10), "00021550", "Z7C7035750"));
        Assert.IsType<OkObjectResult>(f1.Result);

        var f2 = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, sept.Id, new DateTime(2026, 9, 11), "00021551", "Z7C7035750"));
        Assert.IsType<OkObjectResult>(f2.Result);

        // Mismo N° Factura (00021550) en distinta máquina fiscal (Z7C9999999) -> alerta 409 hasta confirmar
        var alertaMaquina = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, oct.Id, new DateTime(2026, 10, 1), "00021550", "Z7C9999999"));
        Assert.IsType<ConflictObjectResult>(alertaMaquina.Result);

        var confirmada = ConstruirCompraFiscal(10, oct.Id, new DateTime(2026, 10, 1), "00021550", "Z7C9999999");
        confirmada.ConfirmarDuplicadoMaquinaDistinta = true;
        var resConfirmada = await comprasCtrl.CrearCompraFiscal(confirmada);
        Assert.IsType<OkObjectResult>(resConfirmada.Result);

        // Forma Libre (00-001234): N° Control repetido con factura diferente -> bloqueo duro 409
        var fl1 = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, oct.Id, new DateTime(2026, 10, 2), "F-1001", "00-001234"));
        Assert.IsType<OkObjectResult>(fl1.Result);

        var fl2 = ConstruirCompraFiscal(10, oct.Id, new DateTime(2026, 10, 3), "F-1002", "00-001234");
        fl2.ConfirmarDuplicadoMaquinaDistinta = true; // no debe saltarse el bloqueo de Forma Libre
        var fl2Res = await comprasCtrl.CrearCompraFiscal(fl2);
        Assert.IsType<ConflictObjectResult>(fl2Res.Result);
    }

    [Fact]
    public async Task DocumentoAnulado_PermiteReRegistroDelMismoNumero()
    {
        await using var context = CrearContexto();
        var (sept, oct, _) = await SembrarBaseAsync(context);
        var (comprasCtrl, gastosCtrl, _) = CrearControladores(context);

        var primera = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, sept.Id, new DateTime(2026, 9, 20), "F-8800", "00-008800"));
        var compraCreada = Assert.IsType<Compra>(Assert.IsType<OkObjectResult>(primera.Result).Value);

        var anularRes = await comprasCtrl.AnularCompra(compraCreada.Id);
        Assert.IsType<OkObjectResult>(anularRes);

        // Ahora debe permitir volver a registrar tanto en Compra como en Gasto
        var reingreso = await comprasCtrl.CrearCompraFiscal(
            ConstruirCompraFiscal(10, oct.Id, new DateTime(2026, 10, 5), "F-8800", "00-008800"));
        Assert.IsType<OkObjectResult>(reingreso.Result);

        var check = await comprasCtrl.VerificarDuplicado(1, 10, "F-8800", "00-008800", "01", null, null);
        var checkOk = Assert.IsType<OkObjectResult>(check.Result);
        var resultado = Assert.IsType<ResultadoVerificacionDuplicadoFiscal>(checkOk.Value);
        Assert.True(resultado.ExisteExacto);

        // Y verificar que un gasto anulado no bloquee un alta posterior
        context.Gastos.Add(new Gasto
        {
            EmpresaId = 1,
            CodigoProv = 10,
            PeriodoFiscalId = sept.Id,
            Fecha = new DateTime(2026, 9, 21),
            Concepto = "Anulado previo",
            NumeroFactura = "G-7700",
            NumeroControl = "00-007700",
            TipoTransaccion = "01",
            IsAnulada = true,
            TotalMonedaExt = 100m
        });
        await context.SaveChangesAsync();

        var gastoNuevo = await gastosCtrl.CrearGasto(new CrearGastoFiscalDto
        {
            EmpresaId = 1,
            PeriodoFiscalId = oct.Id,
            Fecha = new DateTime(2026, 10, 8),
            Concepto = "Reingreso válido",
            ConceptoOperacionalId = 50,
            CodigoProv = 10,
            NumeroFactura = "G-7700",
            NumeroControl = "00-007700",
            TipoTransaccion = "01",
            TasaDeCambio = 50m,
            Base16 = 100m,
            Iva16 = 16m
        });
        Assert.IsType<OkObjectResult>(gastoNuevo.Result);
    }
}
