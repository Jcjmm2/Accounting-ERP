using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Models;
using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Net.Http.Json;
using Tyted.API.Helpers;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    // Sin AllowAnonymous a nivel de clase: este atributo anularía el [Authorize] de los POST.
    // Los GET de consulta se marcan [AllowAnonymous] de forma explícita.
    public class TasaDeCambioController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly BcvTasaService _bcv;
        private readonly EmpresaAccessService _access;
        private readonly IBcvVigenteProvider _bcvLive;

        public TasaDeCambioController(
            TytedContext context,
            BcvTasaService bcvService,
            EmpresaAccessService access,
            IBcvVigenteProvider? bcvLive = null)
        {
            _context = context;
            _bcv = bcvService;
            _access = access;
            _bcvLive = bcvLive ?? new BcvVigenteLiveService(context);
        }

        private static DateTime GetVenezuelaTime() => FechaVenezuelaHelper.AhoraVenezuela();

        private static DateOnly ConvertirAFechaVenezuela(DateTime fecha, TimeZoneInfo tzVen)
        {
            if (fecha.Kind == DateTimeKind.Utc)
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(fecha, tzVen));
            return DateOnly.FromDateTime(fecha);
        }

        private string ObtenerUsuarioJwt()
        {
            return User?.Identity?.Name
                ?? User?.FindFirst(ClaimTypes.Name)?.Value
                ?? User?.FindFirst("unique_name")?.Value
                ?? User?.FindFirst("username")?.Value
                ?? "Sistema";
        }

        [HttpGet]
        [Authorize]
        public async Task<ActionResult<IEnumerable<TasaDeCambio>>> GetHistorial([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
            return await _context.TasaDeCambio
                .Where(t => t.EmpresaId == empresaId || t.EmpresaId == null)
                .OrderByDescending(t => t.FechaVigencia)
                .ToListAsync();
        }

        [HttpPost("registrar-nueva-tasa")]
        [Authorize] // Escritura solo para usuarios autenticados; las lecturas GET siguen públicas
        public async Task<IActionResult> RegistrarTasa([FromBody] TasaRegistroDTO modelo)
        {
            // Validación de entrada para evitar registros en cero
            if (modelo == null || modelo.ValorTasa <= 0)
                return BadRequest("Tasa inválida");
            if (modelo.EmpresaId.HasValue)
            {
                if (modelo.EmpresaId.Value <= 0)
                    return BadRequest("empresaId debe ser mayor que cero.");
                await _access.ValidarAccesoYRolAsync(User, modelo.EmpresaId.Value, "AdminEmpresa");
            }
            else if (!await _access.EsAdminSistemaAsync(User))
            {
                return Forbid();
            }
            if (string.Equals(modelo.NombreTasa, "USDT", StringComparison.OrdinalIgnoreCase)
                && !modelo.EmpresaId.HasValue)
                return BadRequest("Una tasa USDT debe pertenecer a una empresa.");

            var nombreTasa = string.IsNullOrWhiteSpace(modelo.NombreTasa) ? "General" : modelo.NombreTasa.Trim();
            var fechaVig = (modelo.FechaVigencia ?? GetVenezuelaTime()).Date;

            // Inmutabilidad histórica BCV (Fase 4): si ya existe una tasa BCV registrada para
            // esa fecha valor anterior a hoy, se bloquea cualquier sobrescritura histórica.
            if (string.Equals(nombreTasa, "BCV", StringComparison.OrdinalIgnoreCase))
            {
                var hoyVzla = GetVenezuelaTime().Date;
                var existeFecha = await _context.TasaDeCambio
                    .AnyAsync(t => t.NombreTasa == "BCV" && t.FechaVigencia.Date == fechaVig);
                if (existeFecha && fechaVig < hoyVzla)
                {
                    return BadRequest(new
                    {
                        message = $"La tasa histórica BCV del {fechaVig:dd/MM/yyyy} está bloqueada y no puede modificarse ni sobrescribirse."
                    });
                }
            }

            var usuarioJwt = ObtenerUsuarioJwt();
            var valorRedondeado = Math.Round(modelo.ValorTasa, 4, MidpointRounding.AwayFromZero);
            var hoyVzlaDate = GetVenezuelaTime().Date;

            TasaDeCambio? tasaGuardada = null;
            if (fechaVig == hoyVzlaDate)
            {
                tasaGuardada = await _context.TasaDeCambio.FirstOrDefaultAsync(t =>
                    t.NombreTasa == nombreTasa
                    && t.EmpresaId == modelo.EmpresaId
                    && t.FechaVigencia.Date == fechaVig);
            }

            if (tasaGuardada != null)
            {
                tasaGuardada.Tasa = valorRedondeado;
                tasaGuardada.FactorSugerido = modelo.FactorSugerido ?? valorRedondeado;
                tasaGuardada.MonedaDestino = modelo.MonedaDestino ?? tasaGuardada.MonedaDestino;
                tasaGuardada.UsuarioRegistro = usuarioJwt;
                tasaGuardada.FechaRegistro = DateTime.UtcNow;
            }
            else
            {
                tasaGuardada = new TasaDeCambio
                {
                    Tasa = valorRedondeado,
                    FactorSugerido = modelo.FactorSugerido ?? valorRedondeado,
                    FechaVigencia = modelo.FechaVigencia ?? GetVenezuelaTime(),
                    NombreTasa = nombreTasa,
                    MonedaOrigen = "USD",
                    MonedaDestino = modelo.MonedaDestino ?? "VES",
                    UsuarioRegistro = usuarioJwt,
                    FechaRegistro = DateTime.UtcNow,
                    EmpresaId = modelo.EmpresaId
                };
                _context.TasaDeCambio.Add(tasaGuardada);
            }

            await _context.SaveChangesAsync();

            // Sincroniza ConfirmacionTasaDiaria cuando se guarda BCV de hoy en ERP_CLINICA
            if (modelo.EmpresaId.HasValue
                && string.Equals(nombreTasa, "BCV", StringComparison.OrdinalIgnoreCase)
                && fechaVig == hoyVzlaDate)
            {
                var empresa = await _context.Empresa.AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == modelo.EmpresaId.Value);
                if (empresa != null && (string.Equals(empresa.TipoPerfil, "ERP_CLINICA", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(empresa.TipoPerfil, "ERP_COMERCIAL", StringComparison.OrdinalIgnoreCase)))
                {
                    var hoyStr = FechaVenezuelaHelper.HoyVenezuelaString();
                    var confHoy = await _context.ConfirmacionesTasasDiarias
                        .FirstOrDefaultAsync(c => c.EmpresaId == modelo.EmpresaId.Value && c.FechaTrabajo == hoyStr);
                    if (confHoy == null)
                    {
                        _context.ConfirmacionesTasasDiarias.Add(new ConfirmacionTasaDiaria
                        {
                            EmpresaId = modelo.EmpresaId.Value,
                            FechaTrabajo = hoyStr,
                            ValorTasaConfirmada = valorRedondeado,
                            OrigenConfirmacion = "MANUAL_4D",
                            UsuarioResponsable = usuarioJwt,
                            FechaConfirmacionUtc = DateTime.UtcNow,
                            TasaDeCambioId = tasaGuardada.IdTasa,
                            Observacion = "Registrada desde módulo Tasa de Cambio"
                        });
                    }
                    else
                    {
                        confHoy.ValorTasaConfirmada = valorRedondeado;
                        confHoy.OrigenConfirmacion = "MANUAL_4D";
                        confHoy.UsuarioResponsable = usuarioJwt;
                        confHoy.FechaConfirmacionUtc = DateTime.UtcNow;
                        confHoy.TasaDeCambioId = tasaGuardada.IdTasa;
                    }
                    await _context.SaveChangesAsync();
                }
            }

            // Solo sincronizamos el inventario completo si la tasa es la base USDT
            if (tasaGuardada.NombreTasa.ToUpper() == "USDT" && tasaGuardada.EmpresaId.HasValue)
            {
                await SincronizarPreciosVes(tasaGuardada.Tasa, tasaGuardada.EmpresaId.Value);
            }

            return Ok(new
            {
                valor = tasaGuardada.Tasa,
                nombre = tasaGuardada.NombreTasa,
                origen = tasaGuardada.MonedaOrigen
            });
        }

        [HttpGet("ultima")]
        [Authorize]
        public async Task<IActionResult> GetUltimaTasa([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoAsync(User, empresaId);

            var hoyStr = FechaVenezuelaHelper.HoyVenezuelaString();
            var confHoy = await _context.ConfirmacionesTasasDiarias
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.FechaTrabajo == hoyStr);
            if (confHoy != null && confHoy.ValorTasaConfirmada > 0)
            {
                return Ok(new
                {
                    valor = confHoy.ValorTasaConfirmada,
                    fecha = confHoy.FechaConfirmacionUtc,
                    origenConfirmacion = confHoy.OrigenConfirmacion
                });
            }

            // Tasa global de arranque: último registro activo de la empresa (o global)
            // entre BCV y USDT, ordenado por FechaVigencia/Id desc. Ya no restringe a
            // USDT, para que la tasa BCV guardada no se pierda al recargar la app.
            var query = _context.TasaDeCambio
                .Where(t => t.Tasa > 0 && (t.NombreTasa == "BCV" || t.NombreTasa == "USDT"));

            query = query.Where(t => t.EmpresaId == empresaId || t.EmpresaId == null);

            var tasaActual = await query
                .OrderByDescending(t => t.FechaVigencia)
                .ThenByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.IdTasa)
                .FirstOrDefaultAsync();

            if (tasaActual == null) return Ok(new { valor = 1.0m });

            return Ok(new { valor = tasaActual.Tasa, fecha = tasaActual.FechaVigencia });
        }

        /// <summary>
        /// Consulta la tasa BCV oficial vigente para una fecha específica en hora de Venezuela (UTC-4),
        /// o la tasa BCV hábil inmediatamente anterior si esa fecha puntual no tiene registro.
        /// </summary>
        [HttpGet("por-fecha")]
        [Authorize]
        public async Task<IActionResult> GetTasaBcvPorFecha([FromQuery] string? fecha, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            if (string.IsNullOrWhiteSpace(fecha) ||
                !DateOnly.TryParseExact(fecha.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fechaObjetivo))
            {
                return BadRequest(new { message = "fecha es obligatoria en formato YYYY-MM-DD." });
            }

            await _access.ValidarAccesoAsync(User, empresaId);

            var tzVen = FechaVenezuelaHelper.ResolverZonaVenezuela();
            var fechaConsultadaStr = fechaObjetivo.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var candidatosRaw = await _context.TasaDeCambio
                .AsNoTracking()
                .Where(t => t.Tasa > 0 && t.NombreTasa == "BCV" && (t.EmpresaId == empresaId || t.EmpresaId == null))
                .Select(t => new
                {
                    t.IdTasa,
                    t.Tasa,
                    t.FechaVigencia,
                    t.FechaRegistro,
                    t.EmpresaId
                })
                .ToListAsync();

            var candidatos = candidatosRaw
                .Select(t => new
                {
                    t.IdTasa,
                    t.Tasa,
                    t.FechaVigencia,
                    t.FechaRegistro,
                    t.EmpresaId,
                    FechaVen = ConvertirAFechaVenezuela(t.FechaVigencia, tzVen)
                })
                .Where(t => t.FechaVen <= fechaObjetivo)
                .ToList();

            var exacta = candidatos
                .Where(t => t.FechaVen == fechaObjetivo)
                .OrderByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.FechaVigencia)
                .ThenByDescending(t => t.FechaRegistro)
                .ThenByDescending(t => t.IdTasa)
                .FirstOrDefault();

            if (exacta != null)
            {
                var valor = Math.Round(exacta.Tasa, 4, MidpointRounding.AwayFromZero);
                return Ok(new
                {
                    encontrada = true,
                    esFechaExacta = true,
                    fechaConsultada = fechaConsultadaStr,
                    fechaTasaAplicada = fechaConsultadaStr,
                    valorTasa = valor,
                    origen = exacta.EmpresaId.HasValue ? "BD_EMPRESA" : "BD_GLOBAL",
                    mensaje = $"Tasa BCV oficial del {fechaObjetivo.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}"
                });
            }

            var previa = candidatos
                .OrderByDescending(t => t.FechaVen)
                .ThenByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.FechaVigencia)
                .ThenByDescending(t => t.FechaRegistro)
                .ThenByDescending(t => t.IdTasa)
                .FirstOrDefault();

            if (previa != null)
            {
                var valor = Math.Round(previa.Tasa, 4, MidpointRounding.AwayFromZero);
                var fechaAplicadaStr = previa.FechaVen.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return Ok(new
                {
                    encontrada = true,
                    esFechaExacta = false,
                    fechaConsultada = fechaConsultadaStr,
                    fechaTasaAplicada = fechaAplicadaStr,
                    valorTasa = valor,
                    origen = previa.EmpresaId.HasValue ? "BD_EMPRESA" : "BD_GLOBAL",
                    mensaje = $"Sin tasa exacta para {fechaObjetivo.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}; usando última BCV previa del {previa.FechaVen.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}"
                });
            }

            return Ok(new
            {
                encontrada = false,
                esFechaExacta = false,
                fechaConsultada = fechaConsultadaStr,
                fechaTasaAplicada = (string?)null,
                valorTasa = 0m,
                origen = "SIN_REGISTRO",
                mensaje = $"No existen tasas BCV registradas para el {fechaObjetivo.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} ni fechas anteriores."
            });
        }

        [HttpGet("estado-dia")]
        [Authorize]
        public async Task<IActionResult> GetEstadoDia([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoAsync(User, empresaId);

            var empresa = await _context.Empresa.AsNoTracking().FirstOrDefaultAsync(e => e.Id == empresaId);
            if (empresa == null)
                return NotFound(new { message = "Empresa no encontrada." });

            if (!string.Equals(empresa.TipoPerfil, "ERP_CLINICA", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(empresa.TipoPerfil, "ERP_COMERCIAL", StringComparison.OrdinalIgnoreCase))
                return Ok(new { aplicaControlDiario = false, requiereConfirmacion = false });

            var hoyVen = FechaVenezuelaHelper.HoyVenezuela();
            var hoyStr = hoyVen.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var confHoy = await _context.ConfirmacionesTasasDiarias
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.FechaTrabajo == hoyStr);

            if (confHoy != null && !string.Equals(confHoy.OrigenConfirmacion, "CONTINGENCIA_ULTIMA_BD", StringComparison.OrdinalIgnoreCase))
            {
                return Ok(new
                {
                    aplicaControlDiario = true,
                    requiereConfirmacion = false,
                    confirmadaHoy = true,
                    enContingencia = false,
                    fechaTrabajo = hoyStr,
                    tasaActiva = confHoy.ValorTasaConfirmada,
                    fechaValorBcv = confHoy.FechaValorBcv,
                    usuarioResponsable = confHoy.UsuarioResponsable,
                    horaConfirmacion = confHoy.FechaConfirmacionUtc,
                    origenConfirmacion = confHoy.OrigenConfirmacion
                });
            }

            if (confHoy != null)
            {
                return Ok(new
                {
                    aplicaControlDiario = true,
                    requiereConfirmacion = false,
                    confirmadaHoy = false,
                    enContingencia = true,
                    fechaTrabajo = hoyStr,
                    tasaActiva = confHoy.ValorTasaConfirmada,
                    usuarioResponsable = confHoy.UsuarioResponsable,
                    horaConfirmacion = confHoy.FechaConfirmacionUtc,
                    origenConfirmacion = confHoy.OrigenConfirmacion
                });
            }

            var limiteCache = DateTime.UtcNow.AddHours(-4);
            var cacheHoy = await _context.TasasBcvConsultasCache
                .AsNoTracking()
                .Where(c => c.FechaTrabajoVen == hoyStr && c.Exitosa && c.ValorBcv > 0 && c.FechaConsultaUtc >= limiteCache)
                .OrderByDescending(c => c.FechaConsultaUtc)
                .FirstOrDefaultAsync();

            bool bcvDisponible = cacheHoy != null;
            decimal? tasaSugeridaBcv = cacheHoy?.ValorBcv;
            string? fechaValorBcv = cacheHoy?.FechaValorBcv;
            string fuenteBcv = cacheHoy?.Fuente ?? "N/A";
            string? detalleErrorBcv = cacheHoy?.DetalleError;

            if (cacheHoy == null)
            {
                try
                {
                    var nuevaCache = await _bcvLive.ConsultarYGuardarCacheAsync(
                        TimeSpan.FromSeconds(7),
                        HttpContext?.RequestAborted ?? default);
                    bcvDisponible = nuevaCache.Exitosa && nuevaCache.ValorBcv > 0;
                    tasaSugeridaBcv = bcvDisponible ? nuevaCache.ValorBcv : null;
                    fechaValorBcv = nuevaCache.FechaValorBcv;
                    fuenteBcv = nuevaCache.Fuente;
                    detalleErrorBcv = nuevaCache.DetalleError;
                }
                catch (Exception ex)
                {
                    bcvDisponible = false;
                    tasaSugeridaBcv = null;
                    fuenteBcv = "N/A";
                    detalleErrorBcv = ex.Message;
                }
            }

            var ultimaBd = await _context.TasaDeCambio
                .AsNoTracking()
                .Where(t => t.Tasa > 0 && t.NombreTasa == "BCV" && (t.EmpresaId == empresaId || t.EmpresaId == null))
                .OrderByDescending(t => t.FechaVigencia)
                .ThenByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.IdTasa)
                .FirstOrDefaultAsync();

            var alertaFechaValor = bcvDisponible
                ? FechaVenezuelaHelper.EvaluarAlertaFechaValor(fechaValorBcv, hoyVen)
                : null;

            return Ok(new
            {
                aplicaControlDiario = true,
                requiereConfirmacion = true,
                fechaTrabajo = hoyStr,
                bcvDisponible,
                tasaSugeridaBcv,
                fechaValorBcv,
                fuenteBcv,
                detalleErrorBcv,
                alertaFechaValor,
                tasaUltimaBd = ultimaBd != null ? Math.Round(ultimaBd.Tasa, 4) : (decimal?)null,
                fechaUltimaBd = ultimaBd?.FechaVigencia,
                usuarioUltimaBd = ultimaBd?.UsuarioRegistro
            });
        }

        [HttpPost("confirmar-tasa-dia")]
        [Authorize]
        public async Task<IActionResult> ConfirmarTasaDia([FromBody] ConfirmarTasaDiaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "EmpresaId es obligatorio." });

            await _access.ValidarAccesoAsync(User, dto.EmpresaId);

            var empresa = await _context.Empresa.AsNoTracking().FirstOrDefaultAsync(e => e.Id == dto.EmpresaId);
            if (empresa == null)
                return NotFound(new { message = "Empresa no encontrada." });
            if (!string.Equals(empresa.TipoPerfil, "ERP_CLINICA", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(empresa.TipoPerfil, "ERP_COMERCIAL", StringComparison.OrdinalIgnoreCase))
                return BadRequest(new { message = "La confirmación diaria guiada aplica únicamente a empresas ERP_CLINICA o ERP_COMERCIAL." });

            var modo = string.IsNullOrWhiteSpace(dto.Modo) ? "BCV_AUTO" : dto.Modo.Trim().ToUpperInvariant();
            if (modo is not ("BCV_AUTO" or "MANUAL_4D" or "CONTINGENCIA_ULTIMA_BD"))
                return BadRequest(new { message = "Modo de confirmación inválido. Use BCV_AUTO, MANUAL_4D o CONTINGENCIA_ULTIMA_BD." });

            var usuarioJwt = ObtenerUsuarioJwt();
            var hoyVen = FechaVenezuelaHelper.HoyVenezuela();
            var hoyStr = hoyVen.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var existing = await _context.ConfirmacionesTasasDiarias
                .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId && c.FechaTrabajo == hoyStr);

            if (existing != null && !string.Equals(existing.OrigenConfirmacion, "CONTINGENCIA_ULTIMA_BD", StringComparison.OrdinalIgnoreCase))
            {
                return Ok(new
                {
                    yaConfirmadaPorOtro = true,
                    enContingencia = false,
                    fechaTrabajo = hoyStr,
                    valorTasaConfirmada = existing.ValorTasaConfirmada,
                    usuarioResponsable = existing.UsuarioResponsable,
                    fechaConfirmacion = existing.FechaConfirmacionUtc,
                    origenConfirmacion = existing.OrigenConfirmacion,
                    message = $"La tasa del día ya fue confirmada por {existing.UsuarioResponsable}."
                });
            }

            if (modo == "CONTINGENCIA_ULTIMA_BD")
            {
                if (existing != null && string.Equals(existing.OrigenConfirmacion, "CONTINGENCIA_ULTIMA_BD", StringComparison.OrdinalIgnoreCase))
                {
                    return Ok(new
                    {
                        yaConfirmadaPorOtro = true,
                        enContingencia = true,
                        fechaTrabajo = hoyStr,
                        valorTasaConfirmada = existing.ValorTasaConfirmada,
                        usuarioResponsable = existing.UsuarioResponsable,
                        fechaConfirmacion = existing.FechaConfirmacionUtc,
                        origenConfirmacion = existing.OrigenConfirmacion,
                        message = $"La contingencia del día ya fue activada por {existing.UsuarioResponsable}."
                    });
                }

                var ultimaBd = await _context.TasaDeCambio
                    .AsNoTracking()
                    .Where(t => t.Tasa > 0 && t.NombreTasa == "BCV" && (t.EmpresaId == dto.EmpresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.FechaVigencia)
                    .ThenByDescending(t => t.EmpresaId == dto.EmpresaId)
                    .ThenByDescending(t => t.IdTasa)
                    .FirstOrDefaultAsync();

                if (ultimaBd == null || ultimaBd.Tasa <= 0)
                    return BadRequest(new { message = "No existe una tasa BCV previa en base de datos para trabajar en contingencia." });

                var valorCont = Math.Round(ultimaBd.Tasa, 4, MidpointRounding.AwayFromZero);
                var nuevaCont = new ConfirmacionTasaDiaria
                {
                    EmpresaId = dto.EmpresaId,
                    FechaTrabajo = hoyStr,
                    ValorTasaConfirmada = valorCont,
                    FechaValorBcv = ultimaBd.FechaVigencia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    OrigenConfirmacion = "CONTINGENCIA_ULTIMA_BD",
                    UsuarioResponsable = usuarioJwt,
                    FechaConfirmacionUtc = DateTime.UtcNow,
                    TasaDeCambioId = ultimaBd.IdTasa,
                    Observacion = string.IsNullOrWhiteSpace(dto.Observacion) ? "Contingencia por indisponibilidad BCV" : dto.Observacion.Trim()
                };

                try
                {
                    _context.ConfirmacionesTasasDiarias.Add(nuevaCont);
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    _context.ChangeTracker.Clear();
                    var ganadora = await _context.ConfirmacionesTasasDiarias
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId && c.FechaTrabajo == hoyStr);
                    if (ganadora != null)
                    {
                        return Ok(new
                        {
                            yaConfirmadaPorOtro = true,
                            enContingencia = string.Equals(ganadora.OrigenConfirmacion, "CONTINGENCIA_ULTIMA_BD", StringComparison.OrdinalIgnoreCase),
                            fechaTrabajo = hoyStr,
                            valorTasaConfirmada = ganadora.ValorTasaConfirmada,
                            usuarioResponsable = ganadora.UsuarioResponsable,
                            fechaConfirmacion = ganadora.FechaConfirmacionUtc,
                            origenConfirmacion = ganadora.OrigenConfirmacion,
                            message = $"La tasa del día ya fue confirmada por {ganadora.UsuarioResponsable}."
                        });
                    }
                    throw;
                }

                return Ok(new
                {
                    yaConfirmadaPorOtro = false,
                    enContingencia = true,
                    fechaTrabajo = hoyStr,
                    valorTasaConfirmada = nuevaCont.ValorTasaConfirmada,
                    usuarioResponsable = nuevaCont.UsuarioResponsable,
                    fechaConfirmacion = nuevaCont.FechaConfirmacionUtc,
                    origenConfirmacion = nuevaCont.OrigenConfirmacion
                });
            }

            // Modos oficiales: BCV_AUTO o MANUAL_4D
            if (!dto.ValorTasa.HasValue || dto.ValorTasa.Value <= 0m)
                return BadRequest(new { message = "El valor de la tasa BCV debe ser mayor a cero." });

            var valorConfirmado = Math.Round(dto.ValorTasa.Value, 4, MidpointRounding.AwayFromZero);
            var fechaHoyDt = hoyVen.ToDateTime(TimeOnly.MinValue);

            var tasaDia = await _context.TasaDeCambio.FirstOrDefaultAsync(t =>
                t.NombreTasa == "BCV"
                && t.EmpresaId == dto.EmpresaId
                && t.FechaVigencia.Date == fechaHoyDt.Date);

            if (tasaDia != null)
            {
                tasaDia.Tasa = valorConfirmado;
                tasaDia.FactorSugerido = 1m;
                tasaDia.UsuarioRegistro = usuarioJwt;
                tasaDia.FechaRegistro = DateTime.UtcNow;
            }
            else
            {
                tasaDia = new TasaDeCambio
                {
                    Tasa = valorConfirmado,
                    FactorSugerido = 1m,
                    FechaVigencia = fechaHoyDt,
                    NombreTasa = "BCV",
                    MonedaOrigen = "USD",
                    MonedaDestino = "VES",
                    UsuarioRegistro = usuarioJwt,
                    FechaRegistro = DateTime.UtcNow,
                    EmpresaId = dto.EmpresaId
                };
                _context.TasaDeCambio.Add(tasaDia);
            }

            try
            {
                await _context.SaveChangesAsync();

                if (existing != null)
                {
                    // Promueve desde CONTINGENCIA_ULTIMA_BD a confirmación oficial
                    existing.ValorTasaConfirmada = valorConfirmado;
                    existing.FechaValorBcv = dto.FechaValorBcv?.Trim();
                    existing.OrigenConfirmacion = modo;
                    existing.UsuarioResponsable = usuarioJwt;
                    existing.FechaConfirmacionUtc = DateTime.UtcNow;
                    existing.TasaDeCambioId = tasaDia.IdTasa;
                    existing.Observacion = string.IsNullOrWhiteSpace(dto.Observacion)
                        ? "Promovida desde contingencia a tasa oficial"
                        : dto.Observacion.Trim();
                }
                else
                {
                    existing = new ConfirmacionTasaDiaria
                    {
                        EmpresaId = dto.EmpresaId,
                        FechaTrabajo = hoyStr,
                        ValorTasaConfirmada = valorConfirmado,
                        FechaValorBcv = dto.FechaValorBcv?.Trim(),
                        OrigenConfirmacion = modo,
                        UsuarioResponsable = usuarioJwt,
                        FechaConfirmacionUtc = DateTime.UtcNow,
                        TasaDeCambioId = tasaDia.IdTasa,
                        Observacion = dto.Observacion?.Trim()
                    };
                    _context.ConfirmacionesTasasDiarias.Add(existing);
                }

                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                _context.ChangeTracker.Clear();
                var ganadora = await _context.ConfirmacionesTasasDiarias
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId && c.FechaTrabajo == hoyStr);
                if (ganadora != null)
                {
                    return Ok(new
                    {
                        yaConfirmadaPorOtro = true,
                        enContingencia = string.Equals(ganadora.OrigenConfirmacion, "CONTINGENCIA_ULTIMA_BD", StringComparison.OrdinalIgnoreCase),
                        fechaTrabajo = hoyStr,
                        valorTasaConfirmada = ganadora.ValorTasaConfirmada,
                        usuarioResponsable = ganadora.UsuarioResponsable,
                        fechaConfirmacion = ganadora.FechaConfirmacionUtc,
                        origenConfirmacion = ganadora.OrigenConfirmacion,
                        message = $"La tasa del día ya fue confirmada por {ganadora.UsuarioResponsable}."
                    });
                }
                throw;
            }

            return Ok(new
            {
                yaConfirmadaPorOtro = false,
                enContingencia = false,
                fechaTrabajo = hoyStr,
                valorTasaConfirmada = existing.ValorTasaConfirmada,
                usuarioResponsable = existing.UsuarioResponsable,
                fechaConfirmacion = existing.FechaConfirmacionUtc,
                origenConfirmacion = existing.OrigenConfirmacion
            });
        }

        [HttpGet("bcv-vigente")]
        [AllowAnonymous]
        public async Task<IActionResult> GetBcvVigente()
        {
            var res = await _bcvLive.ConsultarVigenteAsync(
                TimeSpan.FromSeconds(12),
                HttpContext?.RequestAborted ?? default);

            return Ok(new
            {
                fechaValor = res.FechaValor,
                valor = res.Disponible ? res.Valor : null,
                fuente = res.Fuente,
                detalleError = res.DetalleError
            });
        }

        [HttpPost("importar-historico-bcv")]
        [Authorize]
        public async Task<IActionResult> ImportarHistoricoBcv(
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] int? empresaId,
            [FromBody] RangoHistoricoDto? body)
        {
            if (!await _access.EsAdminSistemaAsync(User))
            {
                if (empresaId.HasValue && empresaId.Value > 0)
                    await _access.ValidarAccesoYRolAsync(User, empresaId.Value, "AdminEmpresa", "Contador");
                else
                    return Forbid();
            }
            var hoyVzla = DateTime.UtcNow.AddHours(-4).Date;
            var mesInicioTrimestre = ((hoyVzla.Month - 1) / 3) * 3 + 1;

            var fechaDesde = (desde ?? body?.Desde ?? new DateTime(hoyVzla.Year, mesInicioTrimestre, 1)).Date;
            var fechaHasta = (hasta ?? body?.Hasta ?? hoyVzla).Date;

            if (fechaHasta < fechaDesde)
                return BadRequest(new { message = "La fecha 'hasta' no puede ser anterior a 'desde'." });

            try
            {
                // Serie histórica oficial desde ve.dolarapi.com (accesible desde el VPS,
                // a diferencia de www.bcv.org.ve que suele estar bloqueado).
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                var serie = await http.GetFromJsonAsync<List<System.Text.Json.JsonElement>>(
                    "https://ve.dolarapi.com/v1/historicos/dolares/oficial");

                if (serie == null || serie.Count == 0)
                    return StatusCode(502, new { message = "La fuente histórica oficial devolvió una lista vacía." });

                // Cargar FECHAS VALOR ya existentes de tasa BCV en el rango para evitar
                // duplicados (el índice único se define sobre FechaVigencia, no sobre
                // FechaRegistro).
                var fechasExistentes = await _context.TasaDeCambio
                    .Where(t => t.NombreTasa == "BCV"
                             && t.FechaVigencia.Date >= fechaDesde
                             && t.FechaVigencia.Date <= fechaHasta)
                    .Select(t => t.FechaVigencia.Date)
                    .ToListAsync();

                var conjuntoExistentes = new HashSet<DateTime>(fechasExistentes);
                int guardadas = 0;
                int omitidas = 0;

                foreach (var item in serie)
                {
                    if (!item.TryGetProperty("fecha", out var fechaProp) ||
                        !DateTime.TryParse(fechaProp.GetString(), out var fechaItem))
                        continue;

                    var dia = fechaItem.Date;
                    if (dia < fechaDesde || dia > fechaHasta)
                        continue;

                    decimal valor = 0m;
                    if (item.TryGetProperty("promedio", out var promProp) && promProp.ValueKind == System.Text.Json.JsonValueKind.Number)
                        valor = promProp.GetDecimal();
                    else if (item.TryGetProperty("venta", out var ventaProp) && ventaProp.ValueKind == System.Text.Json.JsonValueKind.Number)
                        valor = ventaProp.GetDecimal();

                    if (valor <= 0) continue;

                    if (conjuntoExistentes.Contains(dia))
                    {
                        omitidas++;
                        continue;
                    }

                    _context.TasaDeCambio.Add(new TasaDeCambio
                    {
                        Tasa = Math.Round(valor, 4),
                        FechaVigencia = dia,
                        NombreTasa = "BCV",
                        MonedaOrigen = "USD",
                        MonedaDestino = "VES",
                        FactorSugerido = 1m,
                        FechaRegistro = DateTime.UtcNow,
                        UsuarioRegistro = User?.Identity?.Name ?? "Importador_BCV",
                        EmpresaId = null
                    });

                    conjuntoExistentes.Add(dia);
                    guardadas++;
                }

                if (guardadas > 0)
                    await _context.SaveChangesAsync();

                return Ok(new
                {
                    guardadas,
                    omitidas,
                    desde = fechaDesde.ToString("yyyy-MM-dd"),
                    hasta = fechaHasta.ToString("yyyy-MM-dd"),
                    fuente = "BCV Histórico Respaldo"
                });
            }
            catch (Exception ex)
            {
                return StatusCode(502, new
                {
                    message = $"Error al procesar el histórico BCV: {ex.InnerException?.Message ?? ex.Message}"
                });
            }
        }

        [HttpGet("comparativa-compras")]
        [Authorize]
        public async Task<IActionResult> GetComparativa([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");
            try 
            {
                var listaTasas = await _context.TasaDeCambio
                    .Where(t => t.Tasa > 0 && (t.EmpresaId == empresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.FechaVigencia)
                    .Take(15)
                    .ToListAsync();

                if (listaTasas == null || !listaTasas.Any()) return Ok(new List<object>());

                var resultado = listaTasas.Select(t => new {
                    idTasa = t.IdTasa,
                    nombreTasa = string.IsNullOrEmpty(t.NombreTasa) ? "General" : t.NombreTasa,
                    tasa = t.Tasa,
                    fecha = t.FechaVigencia.ToString("dd/MM/yyyy hh:mm tt")
                });

                return Ok(resultado);
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error interno: {ex.Message}");
            }
        }

        private async Task SincronizarPreciosVes(decimal tasa, int empresaId)
        {
            var unidades = await _context.ProductosUnidad
                .Where(u => u.Producto.EmpresaId == empresaId)
                .ToListAsync();
            foreach (var u in unidades)
            {
                u.CostoUnitarioMonedaExt = u.CostoUnitarioMonedaBase * tasa;
                u.PrecioMonedaExt = Math.Round((u.PrecioMonedaBase ?? 0) * tasa, 2);
                if (u.Precio2MonedaBase.HasValue)
                    u.Precio2MonedaExt = Math.Round(u.Precio2MonedaBase.Value * tasa, 2);
                if (u.Precio3MonedaBase.HasValue)
                    u.Precio3MonedaExt = Math.Round(u.Precio3MonedaBase.Value * tasa, 2);
            }
            await _context.SaveChangesAsync();
        }
    }

    public class TasaRegistroDTO
    {
        [JsonPropertyName("valorTasa")]
    public decimal ValorTasa { get; set; }

    [JsonPropertyName("nombreTasa")]
    public string? NombreTasa { get; set; }

    [JsonPropertyName("monedaOrigen")] // Campo nuevo para la proporción
    public string? MonedaOrigen { get; set; }

    [JsonPropertyName("monedaDestino")]
    public string? MonedaDestino { get; set; }

    [JsonPropertyName("factorSugerido")]
    public decimal? FactorSugerido { get; set; }

    [JsonPropertyName("usuario")]
    public string? Usuario { get; set; }
    [JsonPropertyName("empresaId")]
    public int? EmpresaId { get; set; }

    [JsonPropertyName("fechaVigencia")]
    public DateTime? FechaVigencia { get; set; }
    }

    /// <summary>Rango de fechas para la importación histórica del BCV.</summary>
    public record RangoHistoricoDto(DateTime? Desde, DateTime? Hasta);

    public class ConfirmarTasaDiaDto
    {
        public int EmpresaId { get; set; }
        /// <summary>BCV_AUTO | MANUAL_4D | CONTINGENCIA_ULTIMA_BD</summary>
        public string Modo { get; set; } = "BCV_AUTO";
        public decimal? ValorTasa { get; set; }
        public string? FechaValorBcv { get; set; }
        public string? Observacion { get; set; }
    }
}
