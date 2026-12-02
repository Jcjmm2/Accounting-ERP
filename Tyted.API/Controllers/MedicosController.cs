// Tyted.API/Controllers/MedicosController.cs
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "AdministradorSistema,Administrador,Cajero")]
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
        public async Task<ActionResult<IEnumerable<Medico>>> GetMedicos([FromQuery] int? empresaId)
        {
            IQueryable<Medico> query = _context.Medicos;

            if (empresaId.HasValue)
            {
                await _access.ValidarAccesoAsync(User, empresaId.Value);
                query = query.Where(m => m.EmpresaId == empresaId.Value);
            }

            return await query.OrderBy(m => m.NombreCompleto).ToListAsync();
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<Medico>> GetMedico(int id)
        {
            var medico = await _context.Medicos.FindAsync(id);
            if (medico == null) return NotFound();

            await _access.ValidarAccesoAsync(User, medico.EmpresaId);
            return medico;
        }

        [HttpPost]
        public async Task<ActionResult<Medico>> Crear([FromBody] Medico medico)
        {
            if (medico == null) return BadRequest("Datos inválidos.");
            if (string.IsNullOrWhiteSpace(medico.NombreCompleto) || string.IsNullOrWhiteSpace(medico.Rif))
                return BadRequest(new { message = "El nombre completo y el RIF del médico son obligatorios." });

            await _access.ValidarAccesoYRolAsync(User, medico.EmpresaId, "AdminEmpresa", "Contador");

            // Evita duplicados por RIF dentro de la misma empresa.
            bool existe = await _context.Medicos.AnyAsync(m =>
                m.EmpresaId == medico.EmpresaId && m.Rif == medico.Rif);
            if (existe)
                return BadRequest(new { message = "Ya existe un médico con ese RIF en la empresa." });

            _context.Medicos.Add(medico);
            await _context.SaveChangesAsync();
            return Ok(medico);
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> Actualizar(int id, [FromBody] Medico medico)
        {
            if (id != medico.Id)
                return BadRequest("El ID de la URL no coincide con el cuerpo de la petición.");

            await _access.ValidarAccesoYRolAsync(User, medico.EmpresaId, "AdminEmpresa", "Contador");

            _context.Entry(medico).State = EntityState.Modified;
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
    }
}