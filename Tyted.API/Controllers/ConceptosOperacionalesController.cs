using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    /// <summary>
    /// Catálogo de CONCEPTOS DE OPERACIÓN por empresa (GASTO/VENTA/COMPRA):
    /// puente entre los formularios del módulo fiscal y el plan de cuentas.
    /// El frontend envía el Id del concepto; el motor contable usa su
    /// CuentaContable para generar la partida doble.
    /// </summary>
    [Route("api/conceptos-operacionales")]
    [ApiController]
    [Authorize]
    public class ConceptosOperacionalesController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly IConfiguration _config;
        private readonly ConfigService _configService;

        public ConceptosOperacionalesController(
            TytedContext context,
            EmpresaAccessService access,
            IConfiguration config,
            ConfigService configService)
        {
            _context = context;
            _access = access;
            _config = config;
            _configService = configService;
        }

        // -------------------------------------------------------------------------
        // TIPOS VÁLIDOS DEL CATÁLOGO
        // ISLR es una familia propia (retenciones del Decreto 1.808) gestionada
        // por el panel de Conceptos Operacionales. Excluirla del whitelist hacía
        // fallar con 400 cualquier alta/edición de un concepto ISLR desde el
        // frontend (PUT/POST /api/conceptos-operacionales).
        // -------------------------------------------------------------------------
        private static readonly string[] TiposValidos = { "COMPRA", "VENTA", "GASTO", "ISLR", "SISTEMA" };

        /// <summary>
        /// Normaliza los atributos fiscales ISLR del concepto. Sólo aplican cuando
        /// TipoOperacion == "ISLR" (en los demás tipos se limpian). El sustraendo
        /// se calcula SIEMPRE en el servidor con la Unidad Tributaria VIGENTE
        /// (configuración global cambiable por Gaceta Oficial); nunca se acepta
        /// un monto enviado por el cliente.
        /// </summary>
        private static void AplicarAtributosIslr(ConceptoOperacional concepto, decimal unidadTributariaVigente)
        {
            if (concepto.TipoOperacion != "ISLR")
            {
                concepto.CodigoSeniat = null;
                concepto.TipoPersona = null;
                concepto.PorcentajeRetencion = null;
                concepto.AplicaSustraendo = false;
                concepto.MontoSustraendoBs = null;
                return;
            }

            concepto.CodigoSeniat = string.IsNullOrWhiteSpace(concepto.CodigoSeniat)
                ? null
                : concepto.CodigoSeniat.Trim();
            concepto.TipoPersona = string.IsNullOrWhiteSpace(concepto.TipoPersona)
                ? "PNR"
                : concepto.TipoPersona.Trim().ToUpper();

            // El sustraendo sólo existe para personas naturales residentes (PNR).
            concepto.MontoSustraendoBs =
                concepto.AplicaSustraendo
                && concepto.TipoPersona == "PNR"
                && concepto.PorcentajeRetencion is > 0
                    ? CatalogoIslr.CalcularSustraendo(concepto.PorcentajeRetencion.Value, unidadTributariaVigente)
                    : null;
        }

        /// <summary>
        /// Normaliza la sujeción a ISLR de los conceptos tipo GASTO (modo
        /// híbrido): fuera de GASTO se limpia; si está marcada, el concepto
        /// ISLR sugerido debe existir y ser de tipo ISLR de la MISMA empresa.
        /// Es SÓLO una preselección para el formulario de gastos: la emisión
        /// de la retención siempre es explícita por documento.
        /// </summary>
        private async Task<string?> ValidarSujecionIslrAsync(ConceptoOperacional concepto)
        {
            if (concepto.TipoOperacion != "GASTO" || !concepto.AplicaRetencionIslr)
            {
                concepto.AplicaRetencionIslr = false;
                concepto.ConceptoIslrSugeridoId = null;
                return null;
            }

            // Marcada sin sugerido: el usuario elegirá el concepto ISLR en el
            // momento de emitir la retención sobre cada gasto.
            if (!concepto.ConceptoIslrSugeridoId.HasValue)
                return null;

            var sugerido = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == concepto.ConceptoIslrSugeridoId.Value);

            if (sugerido is null || sugerido.EmpresaId != concepto.EmpresaId || sugerido.TipoOperacion != "ISLR")
                return "El concepto ISLR sugerido no existe, no es de tipo ISLR o pertenece a otra empresa.";

            return null;
        }

        // GET: api/conceptos-operacionales?empresaId=1&tipo=GASTO
        [HttpGet]
        public async Task<ActionResult<IEnumerable<ConceptoOperacionalDto>>> GetConceptos(
            [FromQuery] int empresaId,
            [FromQuery] string? tipo)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");

            var query = _context.ConceptosOperacionales
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId);

            if (!string.IsNullOrWhiteSpace(tipo))
                query = query.Where(c => c.TipoOperacion == tipo.ToUpper());

            var conceptos = await query.ToListAsync();
            var cuentasEmpresa = await _context.CuentasContables
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId)
                .ToListAsync();

            var cuentasPorId = cuentasEmpresa.ToDictionary(c => c.Id);
            var cuentasPorCodigo = cuentasEmpresa
                .GroupBy(c => c.CodigoCuenta.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var resultado = conceptos
                .Select(c => MapearConceptoDto(c, cuentasPorId, cuentasPorCodigo))
                .OrderBy(c => c.NombreMostrar)
                .ToList();

            return Ok(resultado);
        }

        // POST: api/conceptos-operacionales/importar
        [HttpPost("importar")]
        [HttpPost("/api/Fiscal/ConceptosOperacionales/importar")]
        public async Task<IActionResult> ImportarConceptos([FromBody] ImportarConceptosRequest request)
        {
            if (request is null || request.EmpresaOrigenId <= 0 || request.EmpresaDestinoId <= 0)
                return BadRequest(new { message = "Indique la empresa origen y la empresa destino." });

            if (request.EmpresaOrigenId == request.EmpresaDestinoId)
                return BadRequest(new { message = "La empresa origen y la empresa destino deben ser distintas." });

            await _access.ValidarAccesoYRolAsync(User, request.EmpresaOrigenId, "AdminEmpresa");
            await _access.ValidarAccesoYRolAsync(User, request.EmpresaDestinoId, "AdminEmpresa");

            var origen = await _context.ConceptosOperacionales
                .AsNoTracking()
                .Where(c => c.EmpresaId == request.EmpresaOrigenId)
                .OrderBy(c => c.TipoOperacion)
                .ThenBy(c => c.NombreConcepto)
                .ToListAsync();

            if (origen.Count == 0)
                return NotFound(new { message = "La empresa origen no tiene conceptos operacionales para importar." });

            using var transaccion = await _context.Database.BeginTransactionAsync();

            var destinoActual = await _context.ConceptosOperacionales
                .Where(c => c.EmpresaId == request.EmpresaDestinoId)
                .ToListAsync();

            if (destinoActual.Count > 0)
                _context.ConceptosOperacionales.RemoveRange(destinoActual);

            var cuentasDestinoPorCodigo = (await _context.CuentasContables
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == request.EmpresaDestinoId)
                    .ToListAsync())
                .GroupBy(c => c.CodigoCuenta.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var clon = origen.Select(c =>
            {
                cuentasDestinoPorCodigo.TryGetValue((c.CuentaContable ?? string.Empty).Trim(), out var ctaDest);
                return new ConceptoOperacional
                {
                    EmpresaId = request.EmpresaDestinoId,
                    NombreConcepto = c.NombreConcepto,
                    TipoOperacion = c.TipoOperacion,
                    CuentaContable = c.CuentaContable,
                    CuentaContableId = ctaDest?.Id,
                    UsarNombreCuentaContable = c.UsarNombreCuentaContable,
                    CodigoSeniat = c.CodigoSeniat,
                    TipoPersona = c.TipoPersona,
                    PorcentajeRetencion = c.PorcentajeRetencion,
                    AplicaSustraendo = c.AplicaSustraendo,
                    MontoSustraendoBs = c.MontoSustraendoBs,
                    AplicaRetencionIslr = c.AplicaRetencionIslr,
                    ConceptoIslrSugeridoId = null
                };
            }).ToList();

            await _context.ConceptosOperacionales.AddRangeAsync(clon);
            await _context.SaveChangesAsync();

            var conceptosDestino = await _context.ConceptosOperacionales
                .Where(c => c.EmpresaId == request.EmpresaDestinoId)
                .ToListAsync();

            var mapaOrigenDestino = new Dictionary<int, int>();
            foreach (var fuente in origen)
            {
                var destino = conceptosDestino.FirstOrDefault(c =>
                    c.EmpresaId == request.EmpresaDestinoId &&
                    c.TipoOperacion == fuente.TipoOperacion &&
                    c.NombreConcepto == fuente.NombreConcepto);

                if (destino is not null)
                    mapaOrigenDestino[fuente.Id] = destino.Id;
            }

            var referenciasCorregidas = 0;
            foreach (var fuente in origen.Where(c => c.ConceptoIslrSugeridoId.HasValue))
            {
                if (!mapaOrigenDestino.TryGetValue(fuente.Id, out var destinoId))
                    continue;

                if (!mapaOrigenDestino.TryGetValue(fuente.ConceptoIslrSugeridoId.Value, out var sugeridoDestinoId))
                    continue;

                var destinoConcepto = conceptosDestino.First(c => c.Id == destinoId);
                destinoConcepto.ConceptoIslrSugeridoId = sugeridoDestinoId;
                referenciasCorregidas++;
            }

            if (referenciasCorregidas > 0)
                await _context.SaveChangesAsync();

            await transaccion.CommitAsync();

            return Ok(new
            {
                message = $"Se importaron {conceptosDestino.Count} conceptos operacionales desde la empresa {request.EmpresaOrigenId} hacia la empresa {request.EmpresaDestinoId}.",
                importados = conceptosDestino.Count,
                empresaOrigenId = request.EmpresaOrigenId,
                empresaDestinoId = request.EmpresaDestinoId,
                reemplazados = destinoActual.Count,
                referenciasCorregidas
            });
        }

        // GET: api/conceptos-operacionales/5
        [HttpGet("{id}")]
        public async Task<ActionResult<ConceptoOperacionalDto>> GetConcepto(int id)
        {
            var concepto = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == id);

            if (concepto == null) return NotFound();

            // AISLAMIENTO POR EMPRESA: la empresa se toma de la fila en BD.
            await _access.ValidarAccesoYRolAsync(User, concepto.EmpresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");

            var cuentasEmpresa = await _context.CuentasContables
                .AsNoTracking()
                .Where(c => c.EmpresaId == concepto.EmpresaId)
                .ToListAsync();
            var cuentasPorId = cuentasEmpresa.ToDictionary(c => c.Id);
            var cuentasPorCodigo = cuentasEmpresa
                .GroupBy(c => c.CodigoCuenta.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            return Ok(MapearConceptoDto(concepto, cuentasPorId, cuentasPorCodigo));
        }

        // POST: api/conceptos-operacionales
        [HttpPost]
        public async Task<ActionResult<ConceptoOperacional>> PostConcepto(ConceptoOperacional concepto)
        {
            if (concepto is null)
                return BadRequest(new { message = "Datos del concepto inválidos." });

            await _access.ValidarAccesoYRolAsync(User, concepto.EmpresaId, "AdminEmpresa", "Contador");

            concepto.TipoOperacion = (concepto.TipoOperacion ?? "GASTO").ToUpper();
            if (!TiposValidos.Contains(concepto.TipoOperacion))
                return BadRequest(new { message = "El tipo de operación debe ser COMPRA, VENTA, GASTO, ISLR o SISTEMA." });

            var errorCuenta = await ResolverYValidarCuentaContableAsync(concepto);
            if (errorCuenta != null)
                return BadRequest(new { message = errorCuenta });

            if (string.IsNullOrWhiteSpace(concepto.NombreConcepto))
                return BadRequest(new { message = "El nombre del concepto es obligatorio." });
            concepto.NombreConcepto = concepto.NombreConcepto.Trim();

            // Atributos fiscales ISLR: normaliza persona/código SENIAT y calcula el
            // sustraendo en el SERVIDOR con la Unidad Tributaria VIGENTE.
            var utVigente = (await _configService.GetUnidadTributariaVigenteAsync()).Valor;
            AplicarAtributosIslr(concepto, utVigente);

            // Sujección ISLR de conceptos GASTO (modo híbrido): valida la marca
            // y el concepto ISLR sugerido (preselección; nunca emisión automática).
            var errorSujecion = await ValidarSujecionIslrAsync(concepto);
            if (errorSujecion != null)
                return BadRequest(new { message = errorSujecion });

            var duplicado = await _context.ConceptosOperacionales.AnyAsync(c =>
                c.EmpresaId == concepto.EmpresaId
                && c.NombreConcepto == concepto.NombreConcepto);
            if (duplicado)
                return BadRequest(new { message = "Ya existe un concepto con ese nombre para esta empresa." });

            _context.ConceptosOperacionales.Add(concepto);
            await _context.SaveChangesAsync();
            return CreatedAtAction(nameof(GetConcepto), new { id = concepto.Id }, concepto);
        }

        // PUT: api/conceptos-operacionales/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutConcepto(int id, ConceptoOperacional datos)
        {
            var concepto = await _context.ConceptosOperacionales.FindAsync(id);
            if (concepto == null) return NotFound();

            // AISLAMIENTO POR EMPRESA (misma regla que GET/POST): la empresa se
            // toma de la fila en BD, nunca del payload del cliente.
            await _access.ValidarAccesoYRolAsync(User, concepto.EmpresaId, "AdminEmpresa", "Contador");

            if (!string.IsNullOrWhiteSpace(datos.TipoOperacion))
            {
                var tipo = datos.TipoOperacion.ToUpper();
                if (!TiposValidos.Contains(tipo))
                    return BadRequest(new { message = "El tipo de operación debe ser COMPRA, VENTA, GASTO, ISLR o SISTEMA." });
                concepto.TipoOperacion = tipo;
            }

            concepto.UsarNombreCuentaContable = datos.UsarNombreCuentaContable;
            concepto.CuentaContableId = datos.CuentaContableId;
            concepto.CuentaContable = datos.CuentaContable?.Trim() ?? concepto.CuentaContable;
            if (!string.IsNullOrWhiteSpace(datos.NombreConcepto))
                concepto.NombreConcepto = datos.NombreConcepto.Trim();

            var errorCuenta = await ResolverYValidarCuentaContableAsync(concepto);
            if (errorCuenta != null)
                return BadRequest(new { message = errorCuenta });

            if (string.IsNullOrWhiteSpace(concepto.NombreConcepto))
                return BadRequest(new { message = "El nombre del concepto es obligatorio." });

            // Atributos fiscales ISLR (Decreto 1.808): el formulario los envía en
            // cada guardado; sin este bloque la edición NO persistía el código
            // SENIAT, la tarifa, el tipo de persona ni el sustraendo.
            concepto.CodigoSeniat = datos.CodigoSeniat;
            concepto.TipoPersona = datos.TipoPersona;
            concepto.PorcentajeRetencion = datos.PorcentajeRetencion;
            concepto.AplicaSustraendo = datos.AplicaSustraendo;
            var utVigente = (await _configService.GetUnidadTributariaVigenteAsync()).Valor;
            AplicarAtributosIslr(concepto, utVigente);

            // Sujección ISLR de conceptos GASTO (modo híbrido): persiste la
            // marca y el concepto sugerido; fuera de GASTO se limpia.
            concepto.AplicaRetencionIslr = datos.AplicaRetencionIslr;
            concepto.ConceptoIslrSugeridoId = datos.ConceptoIslrSugeridoId;
            var errorSujecion = await ValidarSujecionIslrAsync(concepto);
            if (errorSujecion != null)
                return BadRequest(new { message = errorSujecion });

            // Paridad con POST: el nombre debe ser único por empresa.
            var duplicado = await _context.ConceptosOperacionales.AnyAsync(c =>
                c.EmpresaId == concepto.EmpresaId
                && c.Id != id
                && c.NombreConcepto == concepto.NombreConcepto);
            if (duplicado)
                return BadRequest(new { message = "Ya existe un concepto con ese nombre para esta empresa." });

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await _context.ConceptosOperacionales.AnyAsync(c => c.Id == id))
                    return NotFound();
                throw;
            }
            return NoContent();
        }

        // DELETE: api/conceptos-operacionales/5 (bloqueado si ya está en uso)
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteConcepto(int id)
        {
            var concepto = await _context.ConceptosOperacionales.FindAsync(id);
            if (concepto == null) return NotFound();

            // AISLAMIENTO POR EMPRESA: la empresa se toma de la fila en BD.
            await _access.ValidarAccesoYRolAsync(User, concepto.EmpresaId, "AdminEmpresa", "Contador");

            var enUso = await _context.Gastos.AnyAsync(g => g.ConceptoOperacionalId == id)
                || await _context.VentasDetalle.AnyAsync(d => d.ConceptoOperacionalId == id);
            if (enUso)
                return BadRequest(new { message = "El concepto está en uso por gastos o ventas; no puede eliminarse." });

            _context.ConceptosOperacionales.Remove(concepto);
            await _context.SaveChangesAsync();
            return NoContent();
        }

        // -------------------------------------------------------------------------
        // SEMILLA DEL CATÁLOGO DE RETENCIONES ISLR (DECRETO 1.808)
        // POST: api/conceptos-operacionales/seed-islr?empresaId=1
        // Precarga el catálogo completo de conceptos de retención de ISLR de la
        // empresa (códigos SENIAT, tarifas PNR/PNNR/PJD y sustraendo para personas
        // naturales residentes). Idempotente: sólo inserta los que falten. La cuenta
        // por defecto es el pasivo "ISLR retenido por pagar" del mapping; el
        // administrador puede reasignarla desde el panel.
        // -------------------------------------------------------------------------
        [HttpPost("seed-islr")]
        public async Task<IActionResult> SeedIslr([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "Indique la empresa (empresaId)." });

            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador");

            var cuentaDefault = _config["Contabilidad:Mapping:IslrRetenidoPorPagar"] ?? "2.1.1.02";

            var existentes = await _context.ConceptosOperacionales
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.TipoOperacion == "ISLR")
                .Select(c => c.CodigoSeniat)
                .ToListAsync();

            // UT vigente (configuración global cambiable por Gaceta Oficial).
            var utVigente = (await _configService.GetUnidadTributariaVigenteAsync()).Valor;

            var creados = 0;
            foreach (var fila in CatalogoIslr.Completar)
            {
                if (existentes.Contains(fila.Codigo)) continue;

                _context.ConceptosOperacionales.Add(new ConceptoOperacional
                {
                    EmpresaId = empresaId,
                    NombreConcepto = $"{fila.Nombre} ({fila.TipoPersona})",
                    TipoOperacion = "ISLR",
                    CuentaContable = cuentaDefault,
                    CodigoSeniat = fila.Codigo,
                    TipoPersona = fila.TipoPersona,
                    PorcentajeRetencion = fila.Porcentaje,
                    AplicaSustraendo = fila.AplicaSustraendo,
                    MontoSustraendoBs = fila.AplicaSustraendo
                        ? CatalogoIslr.CalcularSustraendo(fila.Porcentaje, utVigente)
                        : null
                });
                creados++;
            }

            await _context.SaveChangesAsync();
            return Ok(new
            {
                mensaje = $"Catálogo ISLR precargado: {creados} conceptos nuevos de {CatalogoIslr.Completar.Length}.",
                creados,
                totalCatalogo = CatalogoIslr.Completar.Length,
                cuentaDefault,
                unidadTributaria = utVigente
            });
        }

        // -------------------------------------------------------------------------
        // UNIDAD TRIBUTARIA VIGENTE (política de estado: se decreta por Gaceta
        // Oficial). Configuración GLOBAL; al cambiarla se recalcula el sustraendo
        // (Bs.) de todos los conceptos ISLR del sistema. Las retenciones YA
        // emitidas NO se modifican (sustraendo congelado en cada comprobante).
        // -------------------------------------------------------------------------
        [HttpGet("ut-vigente")]
        public async Task<IActionResult> GetUtVigente()
        {
            var (valor, gaceta) = await _configService.GetUnidadTributariaVigenteAsync();
            return Ok(new { valor, gaceta });
        }

        [HttpPut("ut-vigente")]
        public async Task<IActionResult> SetUtVigente([FromBody] ActualizarUtVigenteRequest request)
        {
            if (!await _access.EsAdminSistemaAsync(User))
                return Forbid();
            if (request is null || request.Valor <= 0)
                return BadRequest(new { message = "Indique el valor de la Unidad Tributaria vigente (mayor a cero)." });

            await _configService.SetUnidadTributariaVigenteAsync(request.Valor, request.Gaceta);
            // Recálculo atómico de los sustraendos cacheados de los conceptos ISLR.
            var recalculados = await _configService.RecalcularSustraendosIslrAsync(request.Valor);

            return Ok(new
            {
                message = $"Unidad Tributaria vigente actualizada a Bs. {request.Valor:0.####}. " +
                          $"Sustraendos recalculados en {recalculados} concepto(s) ISLR. " +
                          "Las retenciones ya emitidas no se modifican.",
                valor = request.Valor,
                gaceta = request.Gaceta,
                recalculados
            });
        }

        // -------------------------------------------------------------------------
        // SINCRONIZACIÓN MASIVA CON EL PLAN DE CUENTAS DE LA EMPRESA
        // POST: api/conceptos-operacionales/sincronizar-plan-cuentas?empresaId=1
        // -------------------------------------------------------------------------
        [HttpPost("sincronizar-plan-cuentas")]
        public async Task<IActionResult> SincronizarPlanCuentas([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "AdministradorSistema");

            var cuentasEmpresa = await _context.CuentasContables
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId)
                .ToListAsync();

            var cuentasPorId = cuentasEmpresa.ToDictionary(c => c.Id);
            var cuentasPorCodigo = cuentasEmpresa
                .GroupBy(c => c.CodigoCuenta.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var conceptosEmpresa = await _context.ConceptosOperacionales
                .Where(c => c.EmpresaId == empresaId)
                .ToListAsync();

            var nombresEnUso = new HashSet<string>(
                conceptosEmpresa.Select(c => c.NombreConcepto.Trim()),
                StringComparer.OrdinalIgnoreCase);

            int actualizados = 0;
            int creados = 0;
            var detallesAlerta = new List<object>();

            // 1. Vincular y actualizar existentes (NUNCA eliminar conceptos con historial)
            foreach (var c in conceptosEmpresa)
            {
                var cta = ResolverCuentaEnMemoria(c, cuentasPorId, cuentasPorCodigo);
                if (cta == null)
                {
                    detallesAlerta.Add(new
                    {
                        conceptoId = c.Id,
                        nombre = c.NombreConcepto,
                        tipo = c.TipoOperacion,
                        codigo = c.CuentaContable,
                        motivo = "No existe en el Plan de Cuentas"
                    });
                    continue;
                }

                if (!cta.Activa || !cta.EsMovimiento)
                {
                    detallesAlerta.Add(new
                    {
                        conceptoId = c.Id,
                        nombre = c.NombreConcepto,
                        tipo = c.TipoOperacion,
                        codigo = cta.CodigoCuenta,
                        motivo = !cta.Activa ? "Cuenta inactiva" : "Cuenta agrupadora/título (no admite movimiento)"
                    });
                }

                bool modificado = false;
                if (c.CuentaContableId != cta.Id)
                {
                    c.CuentaContableId = cta.Id;
                    modificado = true;
                }

                if (!string.Equals((c.CuentaContable ?? string.Empty).Trim(), cta.CodigoCuenta.Trim(), StringComparison.Ordinal))
                {
                    c.CuentaContable = cta.CodigoCuenta.Trim();
                    modificado = true;
                }

                // Candado: claves internas de SISTEMA nunca cambian de nombre
                if (!string.Equals(c.TipoOperacion, "SISTEMA", StringComparison.OrdinalIgnoreCase)
                    && c.UsarNombreCuentaContable
                    && !string.IsNullOrWhiteSpace(cta.NombreCuenta))
                {
                    var nombreNuevo = cta.NombreCuenta.Trim();
                    if (!string.Equals(c.NombreConcepto, nombreNuevo, StringComparison.Ordinal))
                    {
                        if (!nombresEnUso.Contains(nombreNuevo))
                        {
                            nombresEnUso.Remove(c.NombreConcepto.Trim());
                            c.NombreConcepto = nombreNuevo;
                            nombresEnUso.Add(nombreNuevo);
                            modificado = true;
                        }
                    }
                }

                if (modificado) actualizados++;
            }

            // 2. Alta automática de cuentas activas y de movimiento faltantes (4.1* -> VENTA, 5.*/6.* -> GASTO)
            foreach (var cta in cuentasEmpresa
                .Where(x => x.Activa && x.EsMovimiento)
                .OrderBy(x => x.CodigoCuenta))
            {
                var codigo = (cta.CodigoCuenta ?? string.Empty).Trim();
                string? tipoDestino = null;
                if (codigo.StartsWith("4.1", StringComparison.OrdinalIgnoreCase))
                    tipoDestino = "VENTA";
                else if (codigo.StartsWith("5.", StringComparison.OrdinalIgnoreCase)
                    || codigo.StartsWith("6.", StringComparison.OrdinalIgnoreCase))
                    tipoDestino = "GASTO";

                if (tipoDestino == null)
                    continue;

                bool yaCubierta = conceptosEmpresa.Any(c =>
                {
                    bool mismaCuenta = (c.CuentaContableId.HasValue && c.CuentaContableId.Value == cta.Id)
                        || string.Equals((c.CuentaContable ?? string.Empty).Trim(), codigo, StringComparison.OrdinalIgnoreCase);
                    if (!mismaCuenta) return false;

                    if (tipoDestino == "VENTA")
                        return string.Equals(c.TipoOperacion, "VENTA", StringComparison.OrdinalIgnoreCase);

                    return string.Equals(c.TipoOperacion, "GASTO", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(c.TipoOperacion, "COMPRA", StringComparison.OrdinalIgnoreCase);
                });

                if (yaCubierta)
                    continue;

                var nombreBase = string.IsNullOrWhiteSpace(cta.NombreCuenta) ? codigo : cta.NombreCuenta.Trim();
                var nombreFinal = nombresEnUso.Contains(nombreBase) ? $"{nombreBase} ({codigo})" : nombreBase;
                if (nombresEnUso.Contains(nombreFinal))
                    nombreFinal = $"{nombreFinal} [{tipoDestino}]";

                nombresEnUso.Add(nombreFinal);
                var nuevoConcepto = new ConceptoOperacional
                {
                    EmpresaId = empresaId,
                    NombreConcepto = nombreFinal,
                    TipoOperacion = tipoDestino,
                    CuentaContable = codigo,
                    CuentaContableId = cta.Id,
                    UsarNombreCuentaContable = true
                };
                conceptosEmpresa.Add(nuevoConcepto);
                _context.ConceptosOperacionales.Add(nuevoConcepto);
                creados++;
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                actualizados,
                creados,
                cuentasConAlerta = detallesAlerta.Count,
                detallesAlerta
            });
        }

        private async Task<string?> ResolverYValidarCuentaContableAsync(ConceptoOperacional concepto)
        {
            var codigo = (concepto.CuentaContable ?? string.Empty).Trim();
            CuentaContable? cuenta = null;

            if (concepto.CuentaContableId.HasValue && concepto.CuentaContableId.Value > 0)
            {
                cuenta = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == concepto.CuentaContableId.Value && c.EmpresaId == concepto.EmpresaId);
                if (cuenta == null)
                    return "La cuenta contable indicada no existe en el Plan de Cuentas de esta empresa.";
            }
            else if (!string.IsNullOrWhiteSpace(codigo))
            {
                cuenta = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.EmpresaId == concepto.EmpresaId && c.CodigoCuenta == codigo);
            }

            bool empresaTienePlan = await _context.CuentasContables
                .AsNoTracking()
                .AnyAsync(c => c.EmpresaId == concepto.EmpresaId);

            if (cuenta == null)
            {
                if (empresaTienePlan || concepto.CuentaContableId.HasValue)
                    return $"La cuenta contable '{codigo}' no existe en el Plan de Cuentas de esta empresa.";

                // Sin Plan de Cuentas sembrado (escenarios aislados de prueba ISLR)
                concepto.CuentaContable = codigo;
                return null;
            }

            if (!cuenta.Activa)
                return $"La cuenta contable {cuenta.CodigoCuenta} - {cuenta.NombreCuenta} está inactiva.";

            if (!cuenta.EsMovimiento)
                return $"La cuenta contable {cuenta.CodigoCuenta} - {cuenta.NombreCuenta} es una cuenta agrupadora/título y no admite movimientos.";

            concepto.CuentaContableId = cuenta.Id;
            concepto.CuentaContable = cuenta.CodigoCuenta.Trim();

            if (!string.Equals(concepto.TipoOperacion, "SISTEMA", StringComparison.OrdinalIgnoreCase)
                && concepto.UsarNombreCuentaContable
                && !string.IsNullOrWhiteSpace(cuenta.NombreCuenta))
            {
                concepto.NombreConcepto = cuenta.NombreCuenta.Trim();
            }

            return null;
        }

        private static CuentaContable? ResolverCuentaEnMemoria(
            ConceptoOperacional c,
            IDictionary<int, CuentaContable> cuentasPorId,
            IDictionary<string, CuentaContable> cuentasPorCodigo)
        {
            if (c.CuentaContableId.HasValue && cuentasPorId.TryGetValue(c.CuentaContableId.Value, out var byId))
                return byId;
            var codigo = (c.CuentaContable ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(codigo) && cuentasPorCodigo.TryGetValue(codigo, out var byCode))
                return byCode;
            return null;
        }

        private static ConceptoOperacionalDto MapearConceptoDto(
            ConceptoOperacional c,
            IDictionary<int, CuentaContable> cuentasPorId,
            IDictionary<string, CuentaContable> cuentasPorCodigo)
        {
            var cta = ResolverCuentaEnMemoria(c, cuentasPorId, cuentasPorCodigo);
            bool esSistema = string.Equals(c.TipoOperacion, "SISTEMA", StringComparison.OrdinalIgnoreCase);
            string nombreEfectivo = (!esSistema && c.UsarNombreCuentaContable && !string.IsNullOrWhiteSpace(cta?.NombreCuenta))
                ? cta!.NombreCuenta
                : c.NombreConcepto;

            bool cuentaExiste = cta != null;
            bool cuentaActiva = cta?.Activa ?? false;
            bool esMovimiento = cta?.EsMovimiento ?? false;

            return new ConceptoOperacionalDto
            {
                Id = c.Id,
                EmpresaId = c.EmpresaId,
                Tipo = c.TipoOperacion,
                TipoOperacion = c.TipoOperacion,
                ClaveSistema = esSistema ? c.NombreConcepto : null,
                CuentaContable = c.CuentaContable,
                CuentaContableId = c.CuentaContableId ?? cta?.Id,
                UsarNombreCuentaContable = c.UsarNombreCuentaContable,
                Activo = true,
                NombreCuentaContable = cta?.NombreCuenta,
                NombrePersonalizado = c.NombreConcepto,
                NombreMostrar = nombreEfectivo,
                NombreConcepto = nombreEfectivo,
                CuentaExiste = cuentaExiste,
                CuentaActiva = cuentaActiva,
                EsMovimiento = esMovimiento,
                CuentaValida = cuentaExiste && cuentaActiva && esMovimiento,
                CodigoSeniat = c.CodigoSeniat,
                TipoPersona = c.TipoPersona,
                PorcentajeRetencion = c.PorcentajeRetencion,
                AplicaSustraendo = c.AplicaSustraendo,
                MontoSustraendoBs = c.MontoSustraendoBs,
                AplicaRetencionIslr = c.AplicaRetencionIslr,
                ConceptoIslrSugeridoId = c.ConceptoIslrSugeridoId
            };
        }
    }

    public class ConceptoOperacionalDto
    {
        public int Id { get; set; }
        public int EmpresaId { get; set; }
        public string Tipo { get; set; } = string.Empty;
        public string TipoOperacion { get; set; } = string.Empty;
        public string? ClaveSistema { get; set; }
        public string CuentaContable { get; set; } = string.Empty;
        public int? CuentaContableId { get; set; }
        public bool UsarNombreCuentaContable { get; set; }
        public bool Activo { get; set; } = true;
        public string? NombreCuentaContable { get; set; }
        public string NombrePersonalizado { get; set; } = string.Empty;
        public string NombreMostrar { get; set; } = string.Empty;
        public string NombreConcepto { get; set; } = string.Empty;
        public bool CuentaExiste { get; set; }
        public bool CuentaActiva { get; set; }
        public bool EsMovimiento { get; set; }
        public bool CuentaValida { get; set; }
        public string? CodigoSeniat { get; set; }
        public string? TipoPersona { get; set; }
        public decimal? PorcentajeRetencion { get; set; }
        public bool AplicaSustraendo { get; set; }
        public decimal? MontoSustraendoBs { get; set; }
        public bool AplicaRetencionIslr { get; set; }
        public int? ConceptoIslrSugeridoId { get; set; }
    }

    /// <summary>Solicitud de actualización de la Unidad Tributaria vigente (Gaceta Oficial).</summary>
    public class ActualizarUtVigenteRequest
    {
        /// <summary>Nuevo valor de la UT en Bolívares (decretado en Gaceta Oficial).</summary>
        public decimal Valor { get; set; }

        /// <summary>Referencia de la Gaceta Oficial/Resolución (ej: «G.O. N° 6.906 de 30/12/2024»).</summary>
        public string? Gaceta { get; set; }
    }

    public class ImportarConceptosRequest
    {
        public int EmpresaOrigenId { get; set; }
        public int EmpresaDestinoId { get; set; }
    }
}
