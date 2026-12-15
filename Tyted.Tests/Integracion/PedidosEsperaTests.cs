using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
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

public class PedidosEsperaTests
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
            new Claim(ClaimTypes.Name, "cajero1"),
            new Claim(ClaimTypes.Role, "AdminEmpresa")
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public async Task PedidoClinicoConLineasRepetidas3535_DtoPlanoSinRef_YFacturacionCierraIdempotente()
    {
        await using var context = CrearContexto();

        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Cacer Test", RIF = "J-55555555-5", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "cajero1", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });

        context.PeriodosContables.Add(new PeriodoContable
        {
            EmpresaId = 1,
            Anio = 2026,
            Mes = 12,
            TipoPeriodo = "Mensual",
            Nombre = "Diciembre 2026",
            FechaInicio = new DateTime(2026, 12, 1),
            FechaFin = new DateTime(2026, 12, 31, 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
        });

        var ctas = new[]
        {
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "2.1.1.1.08", NombreCuenta = "Honorarios Médicos por Pagar", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true }
        };
        context.CuentasContables.AddRange(ctas);

        context.TasasIVA.AddRange(
            new TasaIVA { IdTasaIVA = 1, Nombre = "Exento 0%", Porcentaje = 0m },
            new TasaIVA { IdTasaIVA = 2, Nombre = "General 16%", Porcentaje = 16m }
        );

        var cliente = new Cliente
        {
            EmpresaId = 1,
            Nombre = "Ana María Pérez",
            Rif = "V-18123456-7",
            Direccion = "Av. Principal",
            Telefono = "0414-1234567",
            EsPaciente = true,
            NumeroHistoriaClinica = "HC-000012"
        };
        context.Clientes.Add(cliente);

        var med1 = new Medico
        {
            EmpresaId = 1,
            NombreCompleto = "Dr. Carlos Gómez",
            Rif = "V-10111222-3",
            CuentaContablePasivo = "2.1.1.1.08",
            PorcentajeComisionClinica = 10m,
            Activo = true
        };
        var med2 = new Medico
        {
            EmpresaId = 1,
            NombreCompleto = "Dra. Elena Rivas",
            Rif = "V-11222333-4",
            CuentaContablePasivo = "2.1.1.1.08",
            PorcentajeComisionClinica = 15m,
            Activo = true
        };
        context.Medicos.AddRange(med1, med2);

        context.Productos.AddRange(
            new Producto
            {
                CodigoProd = "SERV-CONS",
                EmpresaId = 1,
                IdCategoria = 1,
                IdTasaIVA = 1,
                CodigoProv = 1,
                Descripcion = "Uso de Quirófano",
                TipoArt = "Servicio",
                EsServicio = true,
                NaturalezaItem = "SERVICIO",
                ControlaInventario = false
            },
            new Producto
            {
                CodigoProd = "FARM-KIT",
                EmpresaId = 1,
                IdCategoria = 1,
                IdTasaIVA = 2,
                CodigoProv = 1,
                Descripcion = "Kit Quirúrgico",
                TipoArt = "Bien",
                EsServicio = false,
                NaturalezaItem = "PRODUCTO",
                ControlaInventario = true,
                StockActual = 20m
            },
            new Producto
            {
                CodigoProd = "HON-ANEST",
                EmpresaId = 1,
                IdCategoria = 1,
                IdTasaIVA = 1,
                CodigoProv = 1,
                Descripcion = "ANESTESIOLOGO",
                TipoArt = "Servicio",
                EsServicio = true,
                NaturalezaItem = "HONORARIO",
                ControlaInventario = false
            }
        );

        var uServ = new ProductosUnidad { IdProductoUnidad = 1001, CodigoProd = "SERV-CONS", IdUnidad = 1, NombreUnidad = "Servicio", CantidadEquivalente = 1m };
        var uFarm = new ProductosUnidad { IdProductoUnidad = 1002, CodigoProd = "FARM-KIT", IdUnidad = 1, NombreUnidad = "Unidad", CantidadEquivalente = 1m };
        var uAnest = new ProductosUnidad { IdProductoUnidad = 3535, CodigoProd = "HON-ANEST", IdUnidad = 1, NombreUnidad = "Honorario", CantidadEquivalente = 1m };
        context.ProductosUnidad.AddRange(uServ, uFarm, uAnest);
        await context.SaveChangesAsync();

        var sesion = new CajaSesion
        {
            EmpresaId = 1,
            FechaApertura = new DateTime(2026, 12, 15, 8, 0, 0),
            MontoAperturaUSD = 10m,
            CuentaContableId = ctas.Single(c => c.CodigoCuenta == "1.1.1.1.01").Id,
            Usuario = "cajero1",
            IsAbierta = true
        };
        context.CajaSesiones.Add(sesion);
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var bancos = new BancosService(context);
        var ventaService = new VentaService(context, new CorrelativoService(context), motor, bancos);
        var pedidoService = new PedidoService(context, ventaService, new TasaService(context));

        var pedidosCtrl = new PedidosController(pedidoService, context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };
        var ventasCtrl = new VentasController(ventaService, context, motor, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearUsuarioAdmin() } }
        };

        // 1. Crear pedido con múltiples líneas incluyendo 2 líneas repetidas de IdProductoUnidad = 3535 con distinto precio y médico
        var crearRes = await pedidosCtrl.PostPedido(new GuardarPedidoDto
        {
            EmpresaId = 1,
            ClienteId = cliente.Id,
            BeneficiarioId = cliente.Id,
            PacienteId = cliente.Id,
            Paciente = cliente.Nombre,
            CedulaHistoria = cliente.NumeroHistoriaClinica,
            MedicoTratanteId = med1.Id,
            NumeroCartaAval = "AV-900",
            TipoFolio = "HOSPITALIZACION",
            HabitacionCama = "Hab 204",
            CondicionPago = "contado",
            FinanciadorTipo = "PACIENTE",
            Detalles = new List<GuardarPedidoDetalleDto>
            {
                new() { CodigoProd = "SERV-CONS", IdProductoUnidad = 1001, Cantidad = 1m, PrecioUnitarioUSD = 200m },
                new() { CodigoProd = "FARM-KIT", IdProductoUnidad = 1002, Cantidad = 2m, PrecioUnitarioUSD = 50m },
                new()
                {
                    CodigoProd = "HON-ANEST", IdProductoUnidad = 3535, Cantidad = 1m, PrecioUnitarioUSD = 150m,
                    MedicoId = med1.Id, MedicoNombre = med1.NombreCompleto, MedicoRif = med1.Rif, PorcentajeComisionClinica = med1.PorcentajeComisionClinica
                },
                new()
                {
                    CodigoProd = "HON-ANEST", IdProductoUnidad = 3535, Cantidad = 1m, PrecioUnitarioUSD = 100m,
                    MedicoId = med2.Id, MedicoNombre = med2.NombreCompleto, MedicoRif = med2.Rif, PorcentajeComisionClinica = med2.PorcentajeComisionClinica
                }
            }
        });

        var created = Assert.IsType<CreatedAtActionResult>(crearRes.Result);
        var creadoDto = Assert.IsType<PedidoCompletoDto>(created.Value);

        // 2. Consultar GET /api/Pedidos/{id}?empresaId=1 y validar DTO plano sin $ref ni pérdida de líneas
        var getRes = await pedidosCtrl.GetPedidoById(creadoDto.Id, 1);
        var okGet = Assert.IsType<OkObjectResult>(getRes.Result);
        var dto = Assert.IsType<PedidoCompletoDto>(okGet.Value);

        var jsonOpts = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReferenceHandler = ReferenceHandler.IgnoreCycles
        };
        var json = JsonSerializer.Serialize(dto, jsonOpts);
        Assert.DoesNotContain("\"$ref\"", json);
        Assert.DoesNotContain("\"$values\"", json);

        Assert.Equal(4, dto.Detalles.Count);
        Assert.Equal("Uso de Quirófano", dto.Detalles[0].Descripcion);
        Assert.Equal("Kit Quirúrgico", dto.Detalles[1].Descripcion);
        Assert.Equal(16m, dto.Detalles[1].PorcentajeIva);
        Assert.Equal("Unidad", dto.Detalles[1].Unidad);

        var honorarios3535 = dto.Detalles.Where(d => d.IdProductoUnidad == 3535).ToList();
        Assert.Equal(2, honorarios3535.Count);
        Assert.Equal(150m, honorarios3535[0].PrecioUnitarioUSD);
        Assert.Equal(med1.Id, honorarios3535[0].MedicoId);
        Assert.Equal(med1.NombreCompleto, honorarios3535[0].MedicoNombre);
        Assert.Equal("ANESTESIOLOGO", honorarios3535[0].Descripcion);

        Assert.Equal(100m, honorarios3535[1].PrecioUnitarioUSD);
        Assert.Equal(med2.Id, honorarios3535[1].MedicoId);
        Assert.Equal(med2.NombreCompleto, honorarios3535[1].MedicoNombre);
        Assert.Equal("ANESTESIOLOGO", honorarios3535[1].Descripcion);

        // Verificar resumen en GET /api/Pedidos?empresaId=1
        var listRes = await pedidosCtrl.GetPedidosPendientes(1);
        var okList = Assert.IsType<OkObjectResult>(listRes.Result);
        var resumenes = Assert.IsAssignableFrom<IEnumerable<PedidoResumenDto>>(okList.Value).ToList();
        var itemRes = Assert.Single(resumenes);
        Assert.Equal(4, itemRes.CantidadLineas);
        Assert.Equal(5m, itemRes.TotalUnidades);

        // 3. Registrar venta(s) enviando PedidoId (simulando partición en 2 hojas) y verificar cierre automático idempotente
        var tasa = 940m;
        var v1Res = await ventasCtrl.RegistrarVenta(new Venta
        {
            EmpresaId = 1,
            ClienteId = cliente.Id,
            PedidoId = dto.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 12, 15, 10, 0, 0),
            TasaDeCambio = tasa,
            SubtotalMonedaBase = 300m,
            IvaMonedaBase = 16m,
            TotalMonedaBase = 316m,
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "SERV-CONS", IdProductoUnidad = 1001, Cantidad = 1m, PrecioUnitarioMonedaBase = 200m, SubtotalLineaMonedaBase = 200m, TotalLineaMonedaBase = 200m, TasaIVA = 0m },
                new() { CodigoProd = "FARM-KIT", IdProductoUnidad = 1002, Cantidad = 2m, PrecioUnitarioMonedaBase = 50m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 116m, TasaIVA = 16m }
            },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 316m, TasaDeCambio = 1m } }
        });
        Assert.IsType<OkObjectResult>(v1Res);

        var v2Res = await ventasCtrl.RegistrarVenta(new Venta
        {
            EmpresaId = 1,
            ClienteId = cliente.Id,
            PedidoId = dto.Id,
            Usuario = "cajero1",
            FechaVenta = new DateTime(2026, 12, 15, 10, 1, 0),
            TasaDeCambio = tasa,
            SubtotalMonedaBase = 250m,
            IvaMonedaBase = 0m,
            TotalMonedaBase = 250m,
            Detalles = new List<VentaDetalle>
            {
                new() { CodigoProd = "HON-ANEST", IdProductoUnidad = 3535, Cantidad = 1m, PrecioUnitarioMonedaBase = 150m, SubtotalLineaMonedaBase = 150m, TotalLineaMonedaBase = 150m, EsCuentaDeTerceros = true, MedicoId = med1.Id },
                new() { CodigoProd = "HON-ANEST", IdProductoUnidad = 3535, Cantidad = 1m, PrecioUnitarioMonedaBase = 100m, SubtotalLineaMonedaBase = 100m, TotalLineaMonedaBase = 100m, EsCuentaDeTerceros = true, MedicoId = med2.Id }
            },
            Pagos = new List<VentaPago> { new() { MetodoPago = "EFECTIVO_USD", MontoMonedaBase = 250m, TasaDeCambio = 1m } }
        });
        Assert.IsType<OkObjectResult>(v2Res);

        var pedidoFinal = await context.Pedidos.SingleAsync(p => p.Id == dto.Id);
        Assert.Equal("Facturado", pedidoFinal.Estado);

        // Ya no aparece como pendiente en GET /api/Pedidos?empresaId=1
        var listPostRes = await pedidosCtrl.GetPedidosPendientes(1);
        var okPostList = Assert.IsType<OkObjectResult>(listPostRes.Result);
        Assert.Empty(Assert.IsAssignableFrom<IEnumerable<PedidoResumenDto>>(okPostList.Value));
    }
}
