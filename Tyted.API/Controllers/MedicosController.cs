// Tyted.API/Controllers/MedicosController.cs
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class MedicosController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public MedicosController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        /// <summary>
        /// Catálogo de médicos de la empresa (selector del módulo clínico).
        /// GET /api/Medicos?empresaId=… — ordenados alfabéticamente, activos y todos.
        /// </summary>
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Medico>>> GetMedicos([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");
            IQueryable<Medico> query = _context.Medicos
                .Include(m => m.ConceptoIslrSugerido)
                .Where(m => m.EmpresaId == empresaId);

            return await query.OrderBy(m => m.NombreCompleto).ToListAsync();
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<Medico>> GetMedico(int id)
        {
            var medico = await _context.Medicos.FindAsync(id);
            if (medico == null) return NotFound();

            await _access.ValidarAccesoYRolAsync(User, medico.EmpresaId, "AdminEmpresa", "Contador", "Auditor");
            return medico;
        }

        [HttpPost]
        public async Task<ActionResult<Medico>> Crear([FromBody] Medico medico)
        {
            if (medico == null) return BadRequest("Datos inválidos.");
            if (medico.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            medico.NombreCompleto = IdentificacionFiscalHelper.NormalizarTextoMaestro(medico.NombreCompleto);
            medico.Especialidad = IdentificacionFiscalHelper.NormalizarTextoMaestro(medico.Especialidad);
            if (string.IsNullOrWhiteSpace(medico.NombreCompleto) || string.IsNullOrWhiteSpace(medico.Rif))
                return BadRequest(new { message = "El nombre completo y el RIF del médico son obligatorios." });

            await _access.ValidarAccesoYRolAsync(User, medico.EmpresaId, "AdminEmpresa");

            var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
                medico.Rif,
                tipoIdentificacion: "RIF",
                exigirRif: true,
                permitirClienteEventual: false);
            if (!resDoc.EsValido)
                return BadRequest(new { message = resDoc.Error, dvSugerido = resDoc.DvSugerido });

            medico.Rif = resDoc.Canonico;
            var errIslrCrear = await ValidarPerfilIslrMedicoAsync(medico, medico.EmpresaId);
            if (errIslrCrear != null)
                return BadRequest(new { message = errIslrCrear });

            // Evita duplicados por RIF normalizado dentro de la misma empresa.
            var rifsExistentes = await _context.Medicos
                .AsNoTracking()
                .Where(m => m.EmpresaId == medico.EmpresaId)
                .Select(m => new { m.Id, m.Rif, m.NombreCompleto })
                .ToListAsync();
            var duplicado = rifsExistentes.FirstOrDefault(m =>
                IdentificacionFiscalHelper.LimpiarParaComparacion(m.Rif) == medico.Rif);
            if (duplicado != null)
                return Conflict(new { message = $"Ya existe un médico registrado con el RIF {resDoc.Formateado} ({duplicado.NombreCompleto})." });

            _context.Medicos.Add(medico);
            await _context.SaveChangesAsync();
            return Ok(medico);
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> Actualizar(int id, [FromBody] Medico medico)
        {
            if (medico == null || id != medico.Id)
                return BadRequest("El ID de la URL no coincide con el cuerpo de la petición.");

            var existente = await _context.Medicos.FirstOrDefaultAsync(m => m.Id == id);
            if (existente == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa");
            if (medico.EmpresaId != existente.EmpresaId)
                return BadRequest("No se puede cambiar la empresa del médico.");

            medico.NombreCompleto = IdentificacionFiscalHelper.NormalizarTextoMaestro(medico.NombreCompleto);
            medico.Especialidad = IdentificacionFiscalHelper.NormalizarTextoMaestro(medico.Especialidad);
            if (string.IsNullOrWhiteSpace(medico.NombreCompleto) || string.IsNullOrWhiteSpace(medico.Rif))
                return BadRequest(new { message = "El nombre completo y el RIF del médico son obligatorios." });

            var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
                medico.Rif,
                tipoIdentificacion: "RIF",
                exigirRif: true,
                permitirClienteEventual: false);
            if (!resDoc.EsValido)
                return BadRequest(new { message = resDoc.Error, dvSugerido = resDoc.DvSugerido });

            medico.Rif = resDoc.Canonico;
            var errIslrAct = await ValidarPerfilIslrMedicoAsync(medico, existente.EmpresaId);
            if (errIslrAct != null)
                return BadRequest(new { message = errIslrAct });

            var rifsExistentes = await _context.Medicos
                .AsNoTracking()
                .Where(m => m.EmpresaId == existente.EmpresaId && m.Id != id)
                .Select(m => new { m.Id, m.Rif, m.NombreCompleto })
                .ToListAsync();
            var duplicado = rifsExistentes.FirstOrDefault(m =>
                IdentificacionFiscalHelper.LimpiarParaComparacion(m.Rif) == medico.Rif);
            if (duplicado != null)
                return Conflict(new { message = $"Ya existe otro médico con el RIF {resDoc.Formateado} ({duplicado.NombreCompleto})." });

            _context.Entry(existente).CurrentValues.SetValues(medico);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await _context.Medicos.AnyAsync(m => m.Id == id)) return NotFound();
                throw;
            }

            return Ok(new { message = "Médico actualizado correctamente." });
        }

        private async Task<string?> ValidarPerfilIslrMedicoAsync(Medico medico, int empresaId)
        {
            if (string.IsNullOrWhiteSpace(medico.TipoPersonaISLR))
            {
                var pref = medico.Rif.Length > 0 ? medico.Rif[0] : 'V';
                medico.TipoPersonaISLR = (pref is 'V' or 'E') ? "PNR" : "PJD";
            }
            else
            {
                medico.TipoPersonaISLR = CatalogoIslr.NormalizarTipoSujeto(medico.TipoPersonaISLR);
                if (medico.TipoPersonaISLR is not ("PNR" or "PNNR" or "PJD" or "PJND"))
                    return "TipoPersonaISLR del médico debe ser PNR, PNNR, PJD o PJND.";
            }

            if (medico.ConceptoIslrSugeridoId.HasValue)
            {
                var valido = await _context.ConceptosOperacionales.AsNoTracking()
                    .AnyAsync(c => c.Id == medico.ConceptoIslrSugeridoId.Value && c.EmpresaId == empresaId && c.TipoOperacion == "ISLR");
                if (!valido)
                    return "El concepto ISLR sugerido no pertenece al catálogo ISLR de esta empresa.";
            }

            return null;
        }
    }
}