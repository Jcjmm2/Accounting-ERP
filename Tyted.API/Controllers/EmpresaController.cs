using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class EmpresaController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        // Perfiles de entorno admitidos. Se mantiene como string (no enum) para
        // poder sumar perfiles futuros sin migración; esta lista es la única
        // fuente de verdad para validar el valor que llega del frontend.
        private static readonly string[] PerfilesValidos = { "CONTABLE", "ERP_CLINICA", "ERP_COMERCIAL" };
        private static readonly string[] FormatosEmisionValidos = { "FORMA_LIBRE", "DIGITAL", "MAQUINA_FISCAL", "TICKET_NO_FISCAL" };
        private static readonly string[] FormatosPapelNoFiscalValidos = { "80MM", "CARTA" };
        private static readonly string[] MomentosRetencionIslrValidos = { "ABONO_EN_CUENTA", "AL_PAGAR" };
        private static readonly string[] MetodosCalculoMargenValidos = { "SOBRE_COSTO", "MARGEN_VENTA" };

        private sealed class MetodoPagoConfigItemDto
        {
            public string Codigo { get; set; } = string.Empty;
            public string Label { get; set; } = string.Empty;
            public string Moneda { get; set; } = "VES";
            public bool Activo { get; set; } = true;
            public int Orden { get; set; }
            public bool RequiereBanco { get; set; }
            public bool RequiereRef { get; set; }
        }

        private static string? NormalizarYValidarMargenesYMetodosPago(Empresa empresa)
        {
            empresa.MetodoCalculoMargen = string.IsNullOrWhiteSpace(empresa.MetodoCalculoMargen)
                ? "SOBRE_COSTO"
                : empresa.MetodoCalculoMargen.Trim().ToUpperInvariant();
            if (!MetodosCalculoMargenValidos.Contains(empresa.MetodoCalculoMargen))
                return "MetodoCalculoMargen inválido. Use: SOBRE_COSTO o MARGEN_VENTA.";

            decimal? ValidarMargen(decimal? val, string nombre)
            {
                if (!val.HasValue) return null;
                var v = Math.Round(val.Value, 2, MidpointRounding.AwayFromZero);
                if (v < 0m)
                    throw new ArgumentException($"{nombre} no puede ser negativo.");
                if (empresa.MetodoCalculoMargen == "MARGEN_VENTA" && v >= 100m)
                    throw new ArgumentException($"{nombre} en modo Margen sobre Venta debe ser menor a 100%.");
                if (empresa.MetodoCalculoMargen == "SOBRE_COSTO" && v > 1000m)
                    throw new ArgumentException($"{nombre} en modo Sobre el Costo no puede superar 1000%.");
                return v;
            }

            try
            {
                empresa.MargenPrecio1Defecto = ValidarMargen(empresa.MargenPrecio1Defecto, "Margen Precio 1");
                empresa.MargenPrecio2Defecto = ValidarMargen(empresa.MargenPrecio2Defecto, "Margen Precio 2");
                empresa.MargenPrecio3Defecto = ValidarMargen(empresa.MargenPrecio3Defecto, "Margen Precio 3");
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }

            empresa.MetodoPagoDefecto = string.IsNullOrWhiteSpace(empresa.MetodoPagoDefecto)
                ? null
                : empresa.MetodoPagoDefecto.Trim().ToUpperInvariant();

            if (!string.IsNullOrWhiteSpace(empresa.MetodosPagoConfigJson))
            {
                List<MetodoPagoConfigItemDto>? items;
                try
                {
                    items = System.Text.Json.JsonSerializer.Deserialize<List<MetodoPagoConfigItemDto>>(
                        empresa.MetodosPagoConfigJson,
                        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch
                {
                    return "MetodosPagoConfigJson debe ser un arreglo JSON válido.";
                }

                if (items == null || items.Count == 0)
                    return "MetodosPagoConfigJson debe contener al menos un método de pago.";

                var normalizados = new List<MetodoPagoConfigItemDto>();
                foreach (var it in items)
                {
                    var cod = (it.Codigo ?? string.Empty).Trim().ToUpperInvariant();
                    if (string.IsNullOrWhiteSpace(cod)) continue;
                    var mon = (cod == "EFECTIVO_USD" || cod == "ZELLE" || string.Equals(it.Moneda?.Trim(), "USD", StringComparison.OrdinalIgnoreCase))
                        ? "USD"
                        : "VES";
                    normalizados.Add(new MetodoPagoConfigItemDto
                    {
                        Codigo = cod,
                        Label = string.IsNullOrWhiteSpace(it.Label) ? cod : it.Label.Trim(),
                        Moneda = mon,
                        Activo = it.Activo,
                        Orden = it.Orden,
                        RequiereBanco = it.RequiereBanco,
                        RequiereRef = it.RequiereRef
                    });
                }

                var activos = normalizados.Where(m => m.Activo).OrderBy(m => m.Orden).ToList();
                if (activos.Count == 0)
                    return "Debe mantener al menos un método de pago activo en caja.";

                if (string.IsNullOrWhiteSpace(empresa.MetodoPagoDefecto)
                    || !activos.Any(m => string.Equals(m.Codigo, empresa.MetodoPagoDefecto, StringComparison.OrdinalIgnoreCase)))
                {
                    empresa.MetodoPagoDefecto = activos[0].Codigo;
                }

                empresa.MetodosPagoConfigJson = System.Text.Json.JsonSerializer.Serialize(
                    normalizados.OrderBy(m => m.Orden).ToList(),
                    new System.Text.Json.JsonSerializerOptions
                    {
                        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
                    });
            }
            else
            {
                empresa.MetodosPagoConfigJson = null;
            }

            return null;
        }

        public EmpresaController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        /// <summary>Normaliza y valida TipoPerfil; devuelve el valor válido o lanza BadRequest.</summary>
        private static bool EsPerfilValido(string? tipoPerfil)
            => !string.IsNullOrWhiteSpace(tipoPerfil) && PerfilesValidos.Contains(tipoPerfil.Trim().ToUpperInvariant());

        private static bool EsFormatoEmisionValido(string? formato)
            => !string.IsNullOrWhiteSpace(formato) && FormatosEmisionValidos.Contains(formato.Trim().ToUpperInvariant());

        private static bool EsMomentoRetencionIslrValido(string? momento)
            => !string.IsNullOrWhiteSpace(momento) && MomentosRetencionIslrValidos.Contains(momento.Trim().ToUpperInvariant());

        /// <summary>Valida y normaliza el tamaño de papel para documentos no fiscales (solo ERP_COMERCIAL: 80MM o CARTA).</summary>
        private static string? NormalizarYValidarFormatoPapelNoFiscal(Empresa empresa)
        {
            if (!string.Equals(empresa.TipoPerfil, "ERP_COMERCIAL", StringComparison.OrdinalIgnoreCase))
            {
                empresa.FormatoPapelNoFiscal = "80MM";
                return null;
            }

            if (string.IsNullOrWhiteSpace(empresa.FormatoPapelNoFiscal))
            {
                empresa.FormatoPapelNoFiscal = "80MM";
                return null;
            }

            var norm = empresa.FormatoPapelNoFiscal.Trim().ToUpperInvariant();
            if (!FormatosPapelNoFiscalValidos.Contains(norm))
                return "Formato de papel no fiscal inválido. Use: 80MM o CARTA.";

            empresa.FormatoPapelNoFiscal = norm;
            return null;
        }

        // --- MÉTODOS PARA DATOS DE LA EMPRESA (Encabezado) ---

        /// <summary>
        /// Empresas visibles para el usuario autenticado (selector global).
        /// AdministradorSistema: TODAS. Demás roles: sólo las asignadas.
        /// La empresa predeterminada del usuario se ordena de PRIMERA.
        /// </summary>
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Empresa>>> GetEmpresas()
        {
            var usuarioId = _access.GetUsuarioId(User);
            if (usuarioId == null) return Unauthorized();

            // IDs permitidos (null => todas, para AdministradorSistema)
            var permitidas = await _access.EmpresasPermitidasAsync(usuarioId.Value);

            var query = _context.Empresa.AsQueryable();
            if (permitidas != null)
                query = query.Where(e => permitidas.Contains(e.Id));

            var empresas = await query.OrderBy(e => e.RazonSocial).ToListAsync();

            // Ordenar de primera la empresa predeterminada del usuario (si la tiene
            // en su lista visible). Así el frontend, al tomar lista[0] sin valor
            // guardado en localStorage, selecciona la correcta.
            var predeterminadaId = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.Id == usuarioId.Value)
                .Select(u => u.EmpresaPredeterminadaId)
                .FirstOrDefaultAsync();

            if (predeterminadaId.HasValue)
            {
                empresas = empresas
                    .OrderByDescending(e => e.Id == predeterminadaId.Value)
                    .ThenBy(e => e.RazonSocial)
                    .ToList();
            }

            return Ok(empresas);
        }

        /// <summary>
        /// Catálogo COMPLETO de empresas, restringido a administradores. Lo usa
        /// la pantalla de Usuarios para asignar accesos (no depende del selector
        /// filtrado, evitando acoplar "catálogo que asigno" con "selector en el
        /// que trabajo"). Un Administrador (no Sistema) sólo ve aquí las suyas.
        /// </summary>
        [HttpGet("todas")]
        public async Task<ActionResult<IEnumerable<Empresa>>> GetTodasLasEmpresas()
        {
            var usuarioId = _access.GetUsuarioId(User);
            if (usuarioId == null) return Unauthorized();

            var permitidas = await _access.EmpresasPermitidasAsync(usuarioId.Value);

            var query = _context.Empresa.AsQueryable();
            if (permitidas != null)
                query = query.Where(e => permitidas.Contains(e.Id));

            var empresas = await query.OrderBy(e => e.RazonSocial).ToListAsync();
            if (!await _access.EsAdminSistemaAsync(User))
            {
                var administrables = new List<Empresa>();
                foreach (var empresa in empresas)
                {
                    try
                    {
                        await _access.ValidarAccesoYRolAsync(User, empresa.Id, "AdminEmpresa");
                        administrables.Add(empresa);
                    }
                    catch (ForbiddenAccessException)
                    {
                    }
                }
                empresas = administrables;
            }
            return Ok(empresas);
        }

        /// <summary>
        /// Rol efectivo del usuario autenticado DENTRO de una empresa concreta.
        /// Resuelve RolEnEmpresa (tabla intermedia) y, si está vacío, cae al rol
        /// global del usuario. Lo consume el frontend para filtrar el menú por el
        /// rol real que la persona ejerce en la empresa activa (un mismo usuario
        /// puede ser Contador en una empresa y Auditor en otra).
        /// </summary>
        [HttpGet("mi-acceso")]
        public async Task<ActionResult<object>> GetMiAcceso([FromQuery] int empresaId)
        {
            var usuarioId = _access.GetUsuarioId(User);
            if (usuarioId == null) return Unauthorized();
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoAsync(User, empresaId);

            var rolGlobal = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.Id == usuarioId.Value)
                .Select(u => u.Rol)
                .FirstOrDefaultAsync() ?? string.Empty;

            var rolEnEmpresa = await _context.UsuariosEmpresas
                .AsNoTracking()
                .Where(ue => ue.UsuarioId == usuarioId.Value && ue.EmpresaId == empresaId)
                .Select(ue => ue.RolEnEmpresa)
                .FirstOrDefaultAsync() ?? string.Empty;

            // Rol efectivo: el definido en la empresa si se especificó; si no, el global.
            var rolEfectivo = string.IsNullOrWhiteSpace(rolEnEmpresa) ? rolGlobal : rolEnEmpresa;

            return Ok(new
            {
                empresaId,
                rolEnEmpresa,
                rolGlobal,
                rolEfectivo
            });
        }

        [HttpGet("configuracion")]
        public async Task<ActionResult<Empresa>> GetEmpresa([FromQuery] int? id)
        {
            if (!id.HasValue)
                return BadRequest(new { message = "Indique la empresa (id)." });

            var empresa = await _context.Empresa.FirstOrDefaultAsync(e => e.Id == id.Value);

            if (empresa == null) return NotFound("No se han configurado los datos de la empresa.");

            await _access.ValidarAccesoAsync(User, empresa.Id);

            return empresa;
        }

        [HttpGet("contexto")]
        public async Task<ActionResult<object>> GetContexto([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "Indique la empresa (empresaId)." });

            var empresa = await _context.Empresa.FirstOrDefaultAsync(e => e.Id == empresaId);

            if (empresa == null)
            {
                return NotFound(new { message = "No hay empresas definidas." });
            }

            await _access.ValidarAccesoAsync(User, empresa.Id);

            var periodo = await _context.PeriodosContables
                .Where(p => p.EmpresaId == empresa.Id)
                .OrderByDescending(p => p.FechaFin)
                .FirstOrDefaultAsync();

            return Ok(new
            {
                empresa,
                periodo
            });
        }

        [HttpPut("configuracion")]
        public async Task<IActionResult> UpdateEmpresa([FromBody] Empresa empresa)
        {
            if (empresa == null)
                return BadRequest("La información de la empresa es requerida.");

            // VALIDACIÓN DEL PERFIL DE ENTORNO: sólo se admiten valores conocidos.
            if (!string.IsNullOrWhiteSpace(empresa.TipoPerfil))
            {
                empresa.TipoPerfil = empresa.TipoPerfil.Trim().ToUpperInvariant();
                if (!EsPerfilValido(empresa.TipoPerfil))
                    return BadRequest($"Perfil de empresa inválido. Use: {string.Join(", ", PerfilesValidos)}.");
            }
            else
            {
                empresa.TipoPerfil = "CONTABLE";
            }

            if (!string.IsNullOrWhiteSpace(empresa.FormatoEmision))
            {
                empresa.FormatoEmision = empresa.FormatoEmision.Trim().ToUpperInvariant();
                if (empresa.FormatoEmision == "IMPRENTA_DIGITAL")
                    empresa.FormatoEmision = "DIGITAL";
                if (!EsFormatoEmisionValido(empresa.FormatoEmision))
                    return BadRequest($"Formato de emisión inválido. Use: {string.Join(", ", FormatosEmisionValidos)}.");
            }
            else
            {
                empresa.FormatoEmision = "FORMA_LIBRE";
            }

            if (!string.IsNullOrWhiteSpace(empresa.MomentoRetencionIslrDefecto))
            {
                empresa.MomentoRetencionIslrDefecto = empresa.MomentoRetencionIslrDefecto.Trim().ToUpperInvariant();
                if (!EsMomentoRetencionIslrValido(empresa.MomentoRetencionIslrDefecto))
                    return BadRequest($"Momento de retención ISLR inválido. Use: {string.Join(", ", MomentosRetencionIslrValidos)}.");
            }
            else
            {
                empresa.MomentoRetencionIslrDefecto = "ABONO_EN_CUENTA";
            }

            if (string.Equals(empresa.TipoPerfil, "ERP_CLINICA", StringComparison.OrdinalIgnoreCase))
            {
                empresa.HabilitarCashea = true;
                empresa.HabilitarModuloLicores = false;
                empresa.NumeroLicenciaLicores = null;
                empresa.PermitirFacturarSinStock = false;
            }
            else if (string.Equals(empresa.TipoPerfil, "CONTABLE", StringComparison.OrdinalIgnoreCase))
            {
                empresa.HabilitarCashea = false;
                empresa.HabilitarModuloLicores = false;
                empresa.NumeroLicenciaLicores = null;
                empresa.PermitirFacturarSinStock = false;
            }
            else
            {
                empresa.NumeroLicenciaLicores = string.IsNullOrWhiteSpace(empresa.NumeroLicenciaLicores)
                    ? null
                    : empresa.NumeroLicenciaLicores.Trim();
            }

            empresa.UrlAgenteFiscal = string.IsNullOrWhiteSpace(empresa.UrlAgenteFiscal)
                ? "http://localhost:5180"
                : empresa.UrlAgenteFiscal.Trim().TrimEnd('/');
            empresa.PuertoComFiscal = string.IsNullOrWhiteSpace(empresa.PuertoComFiscal)
                ? "COM3"
                : empresa.PuertoComFiscal.Trim().ToUpperInvariant();
            empresa.SerialMaquinaFiscal = string.IsNullOrWhiteSpace(empresa.SerialMaquinaFiscal)
                ? null
                : empresa.SerialMaquinaFiscal.Trim().ToUpperInvariant();

            if (!string.IsNullOrWhiteSpace(empresa.MapaMediosPagoFiscalJson))
            {
                try
                {
                    var mapa = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(empresa.MapaMediosPagoFiscalJson);
                    if (mapa != null)
                    {
                        foreach (var kv in mapa)
                        {
                            var k = (kv.Key ?? string.Empty).Trim().ToUpperInvariant();
                            var v = (kv.Value ?? string.Empty).Trim().PadLeft(2, '0');
                            if ((k.Contains("USD") || k.Contains("ZELLE") || k.Contains("DIVISA")) && v == "07")
                                return BadRequest("El medio fiscal '07' (Divisas sin (*)) está bloqueado para pagos en divisas; use '20'–'24'.");
                        }
                    }
                }
                catch
                {
                    return BadRequest("MapaMediosPagoFiscalJson debe ser un objeto JSON válido.");
                }
            }

            if (empresa.Id <= 0)
                return BadRequest("Debe indicar una empresa existente.");

            var errPapelNoFiscal = NormalizarYValidarFormatoPapelNoFiscal(empresa);
            if (errPapelNoFiscal != null)
                return BadRequest(errPapelNoFiscal);

            var errMargenPagos = NormalizarYValidarMargenesYMetodosPago(empresa);
            if (errMargenPagos != null)
                return BadRequest(errMargenPagos);

            var empresaExistente = await _context.Empresa.FindAsync(empresa.Id);

            if (empresaExistente == null)
                return NotFound("La empresa no existe.");
            else
            {
                await _access.ValidarAccesoYRolAsync(User, empresaExistente.Id, "AdminEmpresa", "AdministradorSistema", "SuperAdmin");
                _context.Entry(empresaExistente).CurrentValues.SetValues(empresa);
            }

            try
            {
                await _context.SaveChangesAsync();
                return Ok(new { message = "Datos de empresa actualizados correctamente", empresa = empresaExistente });
            }
            catch (Exception ex)
            {
                return BadRequest($"Error al actualizar: {ex.Message}");
            }
        }

        // --- MÉTODOS PARA CONFIGURACIONES DEL SISTEMA (Modo Moneda, Stock, etc.) ---

        // Obtener todas las configuraciones (útil para una pantalla de ajustes)
        [HttpGet("ajustes")]
        public async Task<ActionResult<IEnumerable<EmpresaConfig>>> GetAjustes([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoAsync(User, empresaId);
            return await _context.EmpresaConfigs
                .Where(c => c.EmpresaId == empresaId || c.EmpresaId == null)
                .OrderByDescending(c => c.EmpresaId == empresaId)
                .ToListAsync();
        }

        // Actualizar una configuración específica por su Clave
        [HttpPut("ajustes/{clave}")]
        public async Task<IActionResult> UpdateAjuste(
            string clave,
            [FromBody] string nuevoValor,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa");
            var config = await _context.EmpresaConfigs
                .FirstOrDefaultAsync(c => c.Clave == clave && c.EmpresaId == empresaId);

            if (config == null)
            {
                config = new EmpresaConfig
                {
                    EmpresaId = empresaId,
                    Clave = clave,
                    Valor = nuevoValor
                };
                _context.EmpresaConfigs.Add(config);
            }

            // Validaciones específicas para el Modo de Impresión
            if (clave == "ModoImpresionFactura")
            {
                var opcionesValidas = new[] { "AMBAS", "SOLO_BASE", "SOLO_EXT" };
                if (!opcionesValidas.Contains(nuevoValor.ToUpper()))
                {
                    return BadRequest("Valor inválido. Use: AMBAS, SOLO_BASE o SOLO_EXT.");
                }
                config.Valor = nuevoValor.ToUpper();
            }
            else
            {
                config.Valor = nuevoValor;
            }

            await _context.SaveChangesAsync();
            return Ok(new { message = $"Ajuste '{clave}' actualizado a '{config.Valor}'" });
        }
        // --- NUEVO MÉTODO PARA CREAR EMPRESAS ---
    [HttpPost]
    public async Task<ActionResult<Empresa>> CreateEmpresa([FromBody] Empresa empresa)
    {
        if (empresa == null)
            return BadRequest("La información de la empresa es requerida.");

        var creadorId = _access.GetUsuarioId(User);
        if (!creadorId.HasValue)
            return Unauthorized();

        if (!await _access.EsAdminSistemaAsync(User))
        {
            var empresasDelCreador = await _access.EmpresasPermitidasAsync(creadorId.Value) ?? new List<int>();
            var puedeCrear = false;
            foreach (var empresaId in empresasDelCreador)
            {
                try
                {
                    await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "AdministradorSistema", "SuperAdmin");
                    puedeCrear = true;
                    break;
                }
                catch (ForbiddenAccessException)
                {
                }
            }
            if (!puedeCrear) return Forbid();
        }

        // VALIDACIÓN DEL PERFIL DE ENTORNO (default: CONTABLE para no romper el
        // comportamiento de las empresas históricas).
        if (string.IsNullOrWhiteSpace(empresa.TipoPerfil))
        {
            empresa.TipoPerfil = "CONTABLE";
        }
        else
        {
            empresa.TipoPerfil = empresa.TipoPerfil.Trim().ToUpperInvariant();
            if (!EsPerfilValido(empresa.TipoPerfil))
                return BadRequest($"Perfil de empresa inválido. Use: {string.Join(", ", PerfilesValidos)}.");
        }

        if (string.IsNullOrWhiteSpace(empresa.FormatoEmision))
        {
            empresa.FormatoEmision = "FORMA_LIBRE";
        }
        else
        {
            empresa.FormatoEmision = empresa.FormatoEmision.Trim().ToUpperInvariant();
            if (empresa.FormatoEmision == "IMPRENTA_DIGITAL")
                empresa.FormatoEmision = "DIGITAL";
            if (!EsFormatoEmisionValido(empresa.FormatoEmision))
                return BadRequest($"Formato de emisión inválido. Use: {string.Join(", ", FormatosEmisionValidos)}.");
        }

        if (string.IsNullOrWhiteSpace(empresa.MomentoRetencionIslrDefecto))
        {
            empresa.MomentoRetencionIslrDefecto = "ABONO_EN_CUENTA";
        }
        else
        {
            empresa.MomentoRetencionIslrDefecto = empresa.MomentoRetencionIslrDefecto.Trim().ToUpperInvariant();
            if (!EsMomentoRetencionIslrValido(empresa.MomentoRetencionIslrDefecto))
                return BadRequest($"Momento de retención ISLR inválido. Use: {string.Join(", ", MomentosRetencionIslrValidos)}.");
        }

        if (string.Equals(empresa.TipoPerfil, "ERP_CLINICA", StringComparison.OrdinalIgnoreCase))
        {
            empresa.HabilitarCashea = true;
            empresa.HabilitarModuloLicores = false;
            empresa.NumeroLicenciaLicores = null;
            empresa.PermitirFacturarSinStock = false;
        }
        else if (string.Equals(empresa.TipoPerfil, "CONTABLE", StringComparison.OrdinalIgnoreCase))
        {
            empresa.HabilitarCashea = false;
            empresa.HabilitarModuloLicores = false;
            empresa.NumeroLicenciaLicores = null;
            empresa.PermitirFacturarSinStock = false;
        }
        else
        {
            empresa.NumeroLicenciaLicores = string.IsNullOrWhiteSpace(empresa.NumeroLicenciaLicores)
                ? null
                : empresa.NumeroLicenciaLicores.Trim();
        }

        var errPapelNoFiscal = NormalizarYValidarFormatoPapelNoFiscal(empresa);
        if (errPapelNoFiscal != null)
            return BadRequest(errPapelNoFiscal);

        var errMargenPagos = NormalizarYValidarMargenesYMetodosPago(empresa);
        if (errMargenPagos != null)
            return BadRequest(errMargenPagos);

        // Opcional: Validar si ya existe un RIF igual
        var existeRif = await _context.Empresa.AnyAsync(e => e.RIF == empresa.RIF);
        if (existeRif)
            return BadRequest("Ya existe una empresa registrada con ese RIF.");

        _context.Empresa.Add(empresa);
        await _context.SaveChangesAsync();

        _context.UsuariosEmpresas.Add(new UsuarioEmpresa
        {
            UsuarioId = creadorId.Value,
            EmpresaId = empresa.Id,
            RolEnEmpresa = "AdminEmpresa",
            Activo = true
        });
        await _context.SaveChangesAsync();

        if (string.Equals(empresa.TipoPerfil, "ERP_COMERCIAL", StringComparison.OrdinalIgnoreCase))
        {
            await Helpers.ClienteEventualHelper.ObtenerOAsegurarClienteEventualAsync(_context, empresa.Id);
        }

        return Ok(empresa);
    }
    }
}