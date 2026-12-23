using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.Tests.Integracion;

public class ProveedoresFiscalTests
{
    private static TytedContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<TytedContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new TytedContext(options);
    }

    private static ClaimsPrincipal CrearClaims(int userId, string username, string role)
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, role)
        }, "Test");
        return new ClaimsPrincipal(identity);
    }

    private static async Task<TytedContext> CrearBasePruebaAsync()
    {
        var context = CrearContexto();
        context.Empresa.Add(new Empresa { Id = 1, RazonSocial = "Clínica Prueba", RIF = "J-09508953-3", TipoPerfil = "ERP_CLINICA" });
        context.Usuarios.AddRange(
            new Usuario { Id = 1, Username = "admin_emp", NombreCompleto = "Admin Empresa", Rol = "AdminEmpresa", PasswordHash = "x", Activo = true },
            new Usuario { Id = 2, Username = "contador_emp", NombreCompleto = "Contador Empresa", Rol = "Contador", PasswordHash = "x", Activo = true }
        );
        context.UsuariosEmpresas.AddRange(
            new UsuarioEmpresa { UsuarioId = 1, EmpresaId = 1, RolEnEmpresa = "AdminEmpresa", Activo = true },
            new UsuarioEmpresa { UsuarioId = 2, EmpresaId = 1, RolEnEmpresa = "Contador", Activo = true }
        );
        await context.SaveChangesAsync();
        return context;
    }

    [Fact]
    public async Task PostProveedor_NormalizaRifYMayusculas_EInfierePersonaIslr()
    {
        await using var context = await CrearBasePruebaAsync();
        var access = new EmpresaAccessService(context);
        var ctrl = new ProveedoresController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(2, "contador_emp", "Contador") } }
        };

        var resNatural = await ctrl.PostProveedor(new Proveedor
        {
            EmpresaId = 1,
            RIF = "v-14145290-4",
            Razonsocial = "  servicios   médicos   muñoz  ",
            Direccion = "av. bolívar   con calle paez",
            Email = "dr.munoz@clinica.ve",
            CondicionIva = "Ordinario",
            DiasCredito = 15
        });

        var createdNatural = Assert.IsType<CreatedAtActionResult>(resNatural.Result);
        var pNatural = Assert.IsType<Proveedor>(createdNatural.Value);
        Assert.Equal("V141452904", pNatural.RIF);
        Assert.Equal("SERVICIOS MÉDICOS MUÑOZ", pNatural.Razonsocial);
        Assert.Equal("AV. BOLÍVAR CON CALLE PAEZ", pNatural.Direccion);
        Assert.Equal("PNR", pNatural.PersonaISLR);
        Assert.True(pNatural.Activo);

        var resJuridico = await ctrl.PostProveedor(new Proveedor
        {
            EmpresaId = 1,
            RIF = "j-09518047-6",
            Razonsocial = "  farmacia   prueba, c.a. ",
            CondicionIva = "Especial",
            PorcentajeRetencionIvaHabitual = 75
        });

        var createdJuridico = Assert.IsType<CreatedAtActionResult>(resJuridico.Result);
        var pJuridico = Assert.IsType<Proveedor>(createdJuridico.Value);
        Assert.Equal("J095180476", pJuridico.RIF);
        Assert.Equal("FARMACIA PRUEBA, C.A.", pJuridico.Razonsocial);
        Assert.Equal("PJD", pJuridico.PersonaISLR);
        Assert.Equal("Especial", pJuridico.CondicionIva);
        Assert.Equal(75, pJuridico.PorcentajeRetencionIvaHabitual);
    }

    [Fact]
    public async Task PutProveedor_ConHistorialFiscal_BloqueaCambioRifSinConfirmacionYExigeAdminEmpresa()
    {
        await using var context = await CrearBasePruebaAsync();
        var prov = new Proveedor
        {
            EmpresaId = 1,
            RIF = "J095180476",
            Razonsocial = "FARMACIA PRUEBA, C.A.",
            PersonaISLR = "PJD",
            CondicionIva = "Ordinario",
            DiasCredito = 15,
            Activo = true
        };
        context.Proveedores.Add(prov);
        await context.SaveChangesAsync();

        context.Compras.Add(new Compra
        {
            EmpresaId = 1,
            CodigoProv = prov.CodigoProv,
            NumeroFactura = "000123",
            NumeroControl = "00-000123",
            FechaCompra = new DateTime(2026, 12, 20),
            TipoMoneda = "BS",
            TasaDeCambio = 940m,
            TotalMonedaBase = 10m,
            TotalMonedaExt = 9400m
        });
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);

        // Contador sin ConfirmarCambioRifConHistorial -> 409 Conflict
        var ctrlContador = new ProveedoresController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(2, "contador_emp", "Contador") } }
        };
        var resSinConfirmar = await ctrlContador.PutProveedor(prov.CodigoProv, new Proveedor
        {
            CodigoProv = prov.CodigoProv,
            EmpresaId = 1,
            RIF = "J-09508953-3",
            Razonsocial = "FARMACIA PRUEBA, C.A.",
            PersonaISLR = "PJD",
            CondicionIva = "Ordinario",
            DiasCredito = 15,
            Activo = true,
            ConfirmarCambioRifConHistorial = false
        });
        Assert.IsType<ConflictObjectResult>(resSinConfirmar);

        // Contador incluso con ConfirmarCambioRifConHistorial = true -> ForbiddenAccessException
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => ctrlContador.PutProveedor(prov.CodigoProv, new Proveedor
        {
            CodigoProv = prov.CodigoProv,
            EmpresaId = 1,
            RIF = "J-09508953-3",
            Razonsocial = "FARMACIA PRUEBA, C.A.",
            PersonaISLR = "PJD",
            CondicionIva = "Ordinario",
            DiasCredito = 15,
            Activo = true,
            ConfirmarCambioRifConHistorial = true
        }));

        // AdminEmpresa con ConfirmarCambioRifConHistorial = true -> 200 OK y actualiza RIF canónico
        var ctrlAdmin = new ProveedoresController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(1, "admin_emp", "AdminEmpresa") } }
        };
        var resAdmin = await ctrlAdmin.PutProveedor(prov.CodigoProv, new Proveedor
        {
            CodigoProv = prov.CodigoProv,
            EmpresaId = 1,
            RIF = "J-09508953-3",
            Razonsocial = "FARMACIA PRUEBA, C.A.",
            PersonaISLR = "PJD",
            CondicionIva = "Ordinario",
            DiasCredito = 15,
            Activo = true,
            ConfirmarCambioRifConHistorial = true
        });
        var okAdmin = Assert.IsType<OkObjectResult>(resAdmin);
        var actualizado = Assert.IsType<Proveedor>(okAdmin.Value);
        Assert.Equal("J095089533", actualizado.RIF);
    }

    [Fact]
    public async Task DeleteProveedor_ConHistorialInactivaLogicamente_SinHistorialEliminaFisicamente()
    {
        await using var context = await CrearBasePruebaAsync();
        var provConHistorial = new Proveedor
        {
            EmpresaId = 1,
            RIF = "J095180476",
            Razonsocial = "PROVEEDOR CON HISTORIAL",
            PersonaISLR = "PJD",
            Activo = true
        };
        var provSinHistorial = new Proveedor
        {
            EmpresaId = 1,
            RIF = "J095089533",
            Razonsocial = "PROVEEDOR SIN HISTORIAL",
            PersonaISLR = "PJD",
            Activo = true
        };
        context.Proveedores.AddRange(provConHistorial, provSinHistorial);
        await context.SaveChangesAsync();

        context.Gastos.Add(new Gasto
        {
            EmpresaId = 1,
            CodigoProv = provConHistorial.CodigoProv,
            Concepto = "Servicio prueba",
            NumeroFactura = "G-001",
            NumeroControl = "00-001",
            Fecha = new DateTime(2026, 12, 20),
            TasaDeCambio = 940m,
            Monto = 5m,
            MontoMonedaExt = 4700m,
            TotalMonedaExt = 4700m
        });
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var ctrl = new ProveedoresController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(1, "admin_emp", "AdminEmpresa") } }
        };

        var resConHistorial = Assert.IsType<OkObjectResult>(await ctrl.DeleteProveedor(provConHistorial.CodigoProv));
        Assert.NotNull(resConHistorial.Value);
        var reloadCon = await context.Proveedores.AsNoTracking().FirstOrDefaultAsync(p => p.CodigoProv == provConHistorial.CodigoProv);
        Assert.NotNull(reloadCon);
        Assert.False(reloadCon!.Activo);

        Assert.IsType<OkObjectResult>(await ctrl.DeleteProveedor(provSinHistorial.CodigoProv));
        var reloadSin = await context.Proveedores.AsNoTracking().FirstOrDefaultAsync(p => p.CodigoProv == provSinHistorial.CodigoProv);
        Assert.Null(reloadSin);
    }

    [Fact]
    public async Task GetYBuscarProveedores_SoportaRifConOSinGuionesRazonSocialEIncluirInactivos()
    {
        await using var context = await CrearBasePruebaAsync();
        context.Proveedores.AddRange(
            new Proveedor { EmpresaId = 1, RIF = "J095180476", Razonsocial = "FARMACIA CENTRAL, C.A.", PersonaISLR = "PJD", Activo = true },
            new Proveedor { EmpresaId = 1, RIF = "J095089533", Razonsocial = "DISTRIBUIDORA INACTIVA", PersonaISLR = "PJD", Activo = false }
        );
        await context.SaveChangesAsync();

        var access = new EmpresaAccessService(context);
        var ctrl = new ProveedoresController(context, access)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = CrearClaims(2, "contador_emp", "Contador") } }
        };

        // Búsqueda por RIF con guiones
        var resConGuiones = await ctrl.BuscarProveedores("J-09518047-6", empresaId: 1);
        var okConGuiones = Assert.IsType<OkObjectResult>(resConGuiones.Result);
        var listaConGuiones = Assert.IsAssignableFrom<IEnumerable<Proveedor>>(okConGuiones.Value).ToList();
        Assert.Single(listaConGuiones);
        Assert.Equal("J095180476", listaConGuiones[0].RIF);

        // Búsqueda por RIF sin guiones
        var resSinGuiones = await ctrl.BuscarProveedores("095180476", empresaId: 1);
        var okSinGuiones = Assert.IsType<OkObjectResult>(resSinGuiones.Result);
        Assert.Single(Assert.IsAssignableFrom<IEnumerable<Proveedor>>(okSinGuiones.Value));

        // Búsqueda por Razón Social case-insensitive
        var resNombre = await ctrl.BuscarProveedores("farmacia", empresaId: 1);
        var okNombre = Assert.IsType<OkObjectResult>(resNombre.Result);
        Assert.Single(Assert.IsAssignableFrom<IEnumerable<Proveedor>>(okNombre.Value));

        // Respetar incluirInactivos
        var soloActivos = await ctrl.GetProveedores(rif: null, razonsocial: null, empresaId: 1, incluirInactivos: false);
        Assert.Single(soloActivos.Value!);

        var todos = await ctrl.GetProveedores(rif: null, razonsocial: null, empresaId: 1, incluirInactivos: true);
        Assert.Equal(2, todos.Value!.Count());
    }
}
