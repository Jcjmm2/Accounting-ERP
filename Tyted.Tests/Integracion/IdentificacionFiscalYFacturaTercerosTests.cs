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

public class IdentificacionFiscalYFacturaTercerosTests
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

    [Theory]
    [InlineData("V-05700266-0", 9, "V-05700266-9")]
    [InlineData("V-04982746-1", 2, "V-04982746-2")]
    public void ValidarYNormalizarDocumento_RechazaDvInvalido_EIndicaDvEsperado(string rawRif, int dvEsperado, string formateadoEsperado)
    {
        var res = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(rawRif, "RIF", exigirRif: true);
        Assert.False(res.EsValido);
        Assert.Equal(dvEsperado, res.DvSugerido);
        Assert.Contains(dvEsperado.ToString(), res.Error ?? string.Empty);
        Assert.Contains(formateadoEsperado, res.Error ?? string.Empty);
    }

    [Theory]
    [InlineData("V-19514810-0", "V195148100")]
    [InlineData("V-14961648-5", "V149616485")]
    [InlineData("J-29931833-7", "J299318337")]
    public void ValidarYNormalizarDocumento_AceptaYNormalizaACanonico(string rawRif, string canonicoEsperado)
    {
        var res = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(rawRif, "RIF", exigirRif: true);
        Assert.True(res.EsValido);
        Assert.Equal(canonicoEsperado, res.Canonico);
        Assert.Equal("RIF", res.TipoIdentificacion);
    }

    [Fact]
    public void ValidarYNormalizarDocumento_ModoCi_SoloClientesNaturalesVE_YRechazaProveedoresYJuridicos()
    {
        var ciOk = IdentificacionFiscalHelper.ValidarYNormalizarDocumento("V-16.222.200", "CI", exigirRif: false);
        Assert.True(ciOk.EsValido);
        Assert.Equal("V16222200", ciOk.Canonico);
        Assert.Equal("CI", ciOk.TipoIdentificacion);

        var ciExigiendoRif = IdentificacionFiscalHelper.ValidarYNormalizarDocumento("V-16.222.200", "CI", exigirRif: true);
        Assert.False(ciExigiendoRif.EsValido);

        var ciJuridico = IdentificacionFiscalHelper.ValidarYNormalizarDocumento("J-29931833-7", "CI", exigirRif: false);
        Assert.False(ciJuridico.EsValido);

        var ciGobierno = IdentificacionFiscalHelper.ValidarYNormalizarDocumento("G-20000110-1", "CI", exigirRif: false);
        Assert.False(ciGobierno.EsValido);
    }

    [Fact]
    public void NormalizarTextoMaestro_PreservaEnieYColapsaEspaciosEnMayusculas()
    {
        var normalizado = IdentificacionFiscalHelper.NormalizarTextoMaestro("  Miliana  Josefina Meneses Muñoz ");
        Assert.Equal("MILIANA JOSEFINA MENESES MUÑOZ", normalizado);

        var seniat = IdentificacionFiscalHelper.SanitizarParaSeniat("  Miliana  Josefina Meneses Muñoz — Clínica ");
        Assert.Equal("Miliana Josefina Meneses Munoz Clinica", seniat);
    }

    [Fact]
    public async Task ControladoresMaestros_NormalizanEnMayusculas_RechazanMod11InvalidoY409Duplicado()
    {
        await using var context = CrearContexto();
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Test", RIF = "J299318337", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.Add(new Usuario { Id = 1, Username = "admin", Rol = "AdminEmpresa", Activo = true });
        context.UsuariosEmpresas.Add(new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true });
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var hcService = new HistoriaClinicaService(context, access);
        var user = CrearUsuarioAdmin();

        var clientesCtrl = new ClientesController(context, access, hcService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        var provCtrl = new ProveedoresController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
        var medCtrl = new MedicosController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };

        // 1. Cliente con CI y nombre con Ñ + espacios múltiples
        var cliCiRes = await clientesCtrl.Crear(new Cliente
        {
            EmpresaId = 1,
            Nombre = "  Miliana  Josefina Meneses Muñoz ",
            Direccion = "  Av. Bolívar  c/ Calle Ñ ",
            Rif = "V-16.222.200",
            TipoIdentificacion = "CI"
        });
        var cliCiOk = Assert.IsType<OkObjectResult>(cliCiRes);
        var cliCi = Assert.IsType<Cliente>(cliCiOk.Value);
        Assert.Equal("V16222200", cliCi.Rif);
        Assert.Equal("CI", cliCi.TipoIdentificacion);
        Assert.Equal("MILIANA JOSEFINA MENESES MUÑOZ", cliCi.Nombre);
        Assert.Equal("AV. BOLÍVAR C/ CALLE Ñ", cliCi.Direccion);

        // 2. Duplicado en Clientes -> 409 Conflict
        var cliDup = await clientesCtrl.Crear(new Cliente
        {
            EmpresaId = 1,
            Nombre = "OTRA",
            Rif = "V16222200",
            TipoIdentificacion = "CI"
        });
        Assert.IsType<ConflictObjectResult>(cliDup);

        // 3. Proveedor con DV incorrecto -> 400 BadRequest; con DV válido -> canónico + 409 duplicado
        var provMal = await provCtrl.PostProveedor(new Proveedor
        {
            EmpresaId = 1,
            Razonsocial = "insumos médicos",
            RIF = "V-05700266-0"
        });
        Assert.IsType<BadRequestObjectResult>(provMal.Result);

        var provBien = await provCtrl.PostProveedor(new Proveedor
        {
            EmpresaId = 1,
            Razonsocial = "  Insumos   Médicos Muñoz ",
            RIF = "J-29931833-7"
        });
        var provOk = Assert.IsType<CreatedAtActionResult>(provBien.Result);
        var prov = Assert.IsType<Proveedor>(provOk.Value);
        Assert.Equal("J299318337", prov.RIF);
        Assert.Equal("INSUMOS MÉDICOS MUÑOZ", prov.Razonsocial);

        var provDup = await provCtrl.PostProveedor(new Proveedor
        {
            EmpresaId = 1,
            Razonsocial = "DUPLICADO",
            RIF = "J299318337"
        });
        Assert.IsType<ConflictObjectResult>(provDup.Result);

        // 4. Médico con CI o DV incorrecto rechazado; válido -> canónico + mayúsculas
        var medMal = await medCtrl.Crear(new Medico
        {
            EmpresaId = 1,
            NombreCompleto = "Dr. Prueba",
            Rif = "V-04982746-1"
        });
        Assert.IsType<BadRequestObjectResult>(medMal.Result);

        var medBien = await medCtrl.Crear(new Medico
        {
            EmpresaId = 1,
            NombreCompleto = "  Dr. Carlos  Peña ",
            Especialidad = "  Cirugía   General ",
            Rif = "V-19514810-0"
        });
        var medOk = Assert.IsType<OkObjectResult>(medBien.Result);
        var med = Assert.IsType<Medico>(medOk.Value);
        Assert.Equal("V195148100", med.Rif);
        Assert.Equal("DR. CARLOS PEÑA", med.NombreCompleto);
        Assert.Equal("CIRUGÍA GENERAL", med.Especialidad);
    }

    [Fact]
    public async Task FacturaSoloIngresosPropios_MarcaContieneTercerosFalse_SinLineasDeHonorarios()
    {
        await using var context = CrearContexto();
        context.Empresa.Add(new Empresa
        {
            Id = 1,
            RazonSocial = "Clínica Propia",
            RIF = "J299318337",
            TipoPerfil = "ERP_CLINICA",
            FormatoEmision = "FORMA_LIBRE"
        });
        context.Clientes.Add(new Cliente
        {
            Id = 10,
            EmpresaId = 1,
            Nombre = "MARÍA PÉREZ",
            Rif = "V195148100",
            TipoIdentificacion = "RIF",
            EsPaciente = true
        });
        context.Categorias.Add(new Categoria { IdCategoria = 1, EmpresaId = 1, Nombre = "LABORATORIO" });
        context.TasasIVA.Add(new TasaIVA { IdTasaIVA = 1, Nombre = "EXENTO", Porcentaje = 0m });
        context.Productos.Add(new Producto
        {
            CodigoProd = "LAB-01",
            EmpresaId = 1,
            Descripcion = "HEMATOLOGÍA COMPLETA",
            IdCategoria = 1,
            IdTasaIVA = 1,
            TipoArt = "Servicio",
            EsServicio = true,
            ControlaInventario = false,
            NaturalezaItem = "SERVICIO",
            CategoriaFiscalClinica = "IMG_LAB"
        });
        context.ProductosUnidad.Add(new ProductosUnidad
        {
            IdProductoUnidad = 1,
            CodigoProd = "LAB-01",
            NombreUnidad = "SERVICIO",
            CantidadEquivalente = 1m,
            PrecioMonedaBase = 25m
        });
        context.CajaSesiones.Add(new CajaSesion
        {
            Id = 1,
            EmpresaId = 1,
            Usuario = "cajero1",
            FechaApertura = DateTime.UtcNow,
            IsAbierta = true
        });
        context.CuentasContables.AddRange(
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.1.1.01", NombreCuenta = "Caja Principal", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 5, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.3.01", NombreCuenta = "Cuentas por Cobrar", TipoCuenta = "Activo", Naturaleza = "D", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "1.1.5.01", NombreCuenta = "IVA Débito Fiscal", TipoCuenta = "Pasivo", Naturaleza = "C", EsMovimiento = true, Nivel = 4, Activa = true },
            new CuentaContable { EmpresaId = 1, CodigoCuenta = "4.1.1", NombreCuenta = "Ingresos Servicios Clínicos", TipoCuenta = "Ingreso", Naturaleza = "C", EsMovimiento = true, Nivel = 3, Activa = true }
        );
        context.PeriodosContables.Add(new PeriodoContable
        {
            Id = 1,
            EmpresaId = 1,
            Anio = DateTime.UtcNow.Year,
            Mes = DateTime.UtcNow.Month,
            TipoPeriodo = "Mensual",
            Nombre = "Actual",
            FechaInicio = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1),
            FechaFin = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, DateTime.DaysInMonth(DateTime.UtcNow.Year, DateTime.UtcNow.Month), 23, 59, 59),
            Estado = "Abierto",
            Cerrado = false
        });
        await context.SaveChangesAsync();

        var motor = new MotorAsientosAutomaticos(context, new AsientoContableService(context), new MappingContable());
        var ventaService = new VentaService(context, new CorrelativoService(context), motor);

        var venta = new Venta
        {
            EmpresaId = 1,
            ClienteId = 10,
            PacienteId = 10,
            FechaVenta = DateTime.UtcNow,
            TasaDeCambio = 50m,
            TotalMonedaBase = 25m,
            TotalMonedaExt = 1250m,
            SubtotalMonedaBase = 25m,
            SubtotalMonedaExt = 1250m,
            MetodoPago = "EFECTIVO_USD",
            Usuario = "cajero1",
            NumeroControl = "00-016160",
            EmisionResumidaClinica = true,
            ContieneTerceros = false,
            Detalles = new List<VentaDetalle>
            {
                new VentaDetalle
                {
                    CodigoProd = "LAB-01",
                    IdProductoUnidad = 1,
                    Cantidad = 1m,
                    PrecioUnitarioMonedaBase = 25m,
                    SubtotalLineaMonedaBase = 25m,
                    TotalLineaMonedaBase = 25m,
                    PrecioUnitarioMonedaExt = 1250m,
                    SubtotalLineaMonedaExt = 1250m,
                    TotalLineaMonedaExt = 1250m,
                    TasaIVA = 0m,
                    EsCuentaDeTerceros = false,
                    CategoriaFiscalClinica = "IMG_LAB",
                    DescripcionSnapshot = "HEMATOLOGÍA COMPLETA"
                }
            }
        };

        var creada = await ventaService.RegistrarVentaAsync(venta);
        Assert.False(creada.ContieneTerceros);
        Assert.All(creada.Detalles, d => Assert.False(d.EsCuentaDeTerceros));
    }
}
