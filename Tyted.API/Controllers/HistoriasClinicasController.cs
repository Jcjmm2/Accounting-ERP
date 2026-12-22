using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Services;

#nullable enable

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class HistoriasClinicasController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly HistoriaClinicaService _historias;
        private readonly AuditoriaExpedienteCxcService _auditoriaFinanciera;

        public HistoriasClinicasController(
            TytedContext context,
            EmpresaAccessService access,
            HistoriaClinicaService? historias = null,
            AuditoriaExpedienteCxcService? auditoriaFinanciera = null)
        {
            _context = context;
            _access = access;
            _historias = historias ?? new HistoriaClinicaService(context, access);
            _auditoriaFinanciera = auditoriaFinanciera ?? new AuditoriaExpedienteCxcService(context, access);
        }

        [HttpGet]
        public async Task<IActionResult> Listar([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            if (!await _historias.EsEmpresaClinicaAsync(empresaId))
                return BadRequest(new { message = "La base de historias clínicas solo aplica para empresas con perfil ERP_CLINICA." });

            var historias = await _context.HistoriasClinicas
                .AsNoTracking()
                .Where(h => h.EmpresaId == empresaId && h.Activa)
                .OrderByDescending(h => h.CorrelativoNumerico)
                .ThenByDescending(h => h.Id)
                .Take(100)
                .ToListAsync();

            var ids = historias.Select(h => h.Id).ToList();
            var clientesPorHc = await _context.Clientes
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.HistoriaClinicaId.HasValue && ids.Contains(c.HistoriaClinicaId.Value))
                .ToDictionaryAsync(c => c.HistoriaClinicaId!.Value, c => c.Id);

            return Ok(historias.Select(h => new
            {
                h.Id,
                h.EmpresaId,
                h.NumeroHistoria,
                h.CorrelativoNumerico,
                h.CedulaPrincipal,
                h.NombrePaciente,
                h.Telefono,
                h.FechaNacimiento,
                h.FechaCreacion,
                ClienteTitularId = clientesPorHc.TryGetValue(h.Id, out var cid) ? (int?)cid : null
            }));
        }

        [HttpGet("buscar")]
        public async Task<IActionResult> Buscar([FromQuery] int empresaId, [FromQuery] string termino = "")
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            if (!await _historias.EsEmpresaClinicaAsync(empresaId))
                return Ok(Array.Empty<object>());

            var q = _context.HistoriasClinicas
                .AsNoTracking()
                .Where(h => h.EmpresaId == empresaId && h.Activa);

            var term = (termino ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(term))
            {
                q = q.Where(h => h.NumeroHistoria.Contains(term)
                    || (h.CedulaPrincipal != null && h.CedulaPrincipal.Contains(term))
                    || h.NombrePaciente.Contains(term));
            }

            var lista = await q
                .OrderByDescending(h => h.CorrelativoNumerico)
                .Take(20)
                .ToListAsync();

            var ids = lista.Select(h => h.Id).ToList();
            var clientes = await _context.Clientes
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.HistoriaClinicaId.HasValue && ids.Contains(c.HistoriaClinicaId.Value))
                .ToListAsync();
            var mapClientes = clientes
                .GroupBy(c => c.HistoriaClinicaId!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            return Ok(lista.Select(h =>
            {
                mapClientes.TryGetValue(h.Id, out var cli);
                return new
                {
                    h.Id,
                    h.NumeroHistoria,
                    h.CedulaPrincipal,
                    h.NombrePaciente,
                    h.Telefono,
                    ClienteTitularId = cli?.Id,
                    ClienteNombre = cli?.Nombre ?? h.NombrePaciente,
                    ClienteRif = cli?.Rif ?? h.CedulaPrincipal
                };
            }));
        }

        [HttpGet("auditoria")]
        public async Task<IActionResult> GetAuditoria([FromQuery] int empresaId, [FromQuery] int? historiaClinicaId = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var q = _context.HistoriasClinicasAuditoria
                .AsNoTracking()
                .Where(a => a.EmpresaId == empresaId);

            if (historiaClinicaId.HasValue && historiaClinicaId.Value > 0)
                q = q.Where(a => a.HistoriaClinicaId == historiaClinicaId.Value);

            var historial = await q
                .OrderByDescending(a => a.Fecha)
                .ThenByDescending(a => a.Id)
                .Take(100)
                .ToListAsync();

            return Ok(historial);
        }

        [HttpGet("auditoria-financiera/buscar")]
        public async Task<IActionResult> BuscarAuditoriaFinanciera(
            [FromQuery] int empresaId,
            [FromQuery] string? modo = null,
            [FromQuery] string? termino = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            try
            {
                var lista = await _auditoriaFinanciera.BuscarObjetivosAsync(empresaId, modo, termino);
                return Ok(lista);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("auditoria-financiera/detalle")]
        public async Task<IActionResult> GetDetalleAuditoriaFinanciera(
            [FromQuery] int empresaId,
            [FromQuery] string? modo = null,
            [FromQuery] int? historiaClinicaId = null,
            [FromQuery] int? clienteId = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            try
            {
                var detalle = await _auditoriaFinanciera.ObtenerDetalleAuditoriaAsync(
                    empresaId, modo, historiaClinicaId, clienteId);
                return Ok(detalle);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("corregir-o-fusionar")]
        public async Task<IActionResult> CorregirOFusionar([FromBody] CorregirOFusionarHistoriaDto dto)
        {
            if (dto is null || dto.EmpresaId <= 0 || dto.ClienteOrigenId <= 0)
                return BadRequest(new { message = "empresaId y clienteOrigenId son obligatorios." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            if (!await _historias.EsEmpresaClinicaAsync(dto.EmpresaId))
                return BadRequest(new { message = "Solo empresas con perfil ERP_CLINICA gestionan historias clínicas." });

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var supervisor = await _historias.ValidarAutorizacionSupervisorAsync(
                    dto.EmpresaId, User, dto.ClaveSupervisor, dto.UsernameSupervisor);

                var usuarioSolicitante = User.FindFirstValue(ClaimTypes.Name)
                    ?? User.FindFirstValue("unique_name")
                    ?? "Usuario";

                var (titular, historia, auditoria) = await _historias.CorregirOFusionarAsync(
                    dto.EmpresaId,
                    dto.ClienteOrigenId,
                    dto.NuevaCedula,
                    dto.NuevoNombre,
                    dto.HistoriaClinicaDestinoId,
                    dto.Motivo,
                    usuarioSolicitante,
                    supervisor,
                    dto.TipoIdentificacion);

                await tx.CommitAsync();

                return Ok(new
                {
                    message = auditoria.TipoEvento == "FUSION_PACIENTE"
                        ? $"Fusión completada bajo historia {historia.NumeroHistoria}."
                        : $"Ficha actualizada bajo historia {historia.NumeroHistoria}.",
                    titular = new
                    {
                        titular.Id,
                        titular.EmpresaId,
                        titular.Nombre,
                        titular.Rif,
                        titular.TipoIdentificacion,
                        titular.EsPaciente,
                        titular.HistoriaClinicaId,
                        titular.NumeroHistoriaClinica,
                        titular.Telefono,
                        titular.Direccion
                    },
                    historia = new
                    {
                        historia.Id,
                        historia.NumeroHistoria,
                        historia.CedulaPrincipal,
                        historia.NombrePaciente
                    },
                    auditoria
                });
            }
            catch (DuplicadoFiscalException ex)
            {
                await tx.RollbackAsync();
                return Conflict(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                await tx.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }
    }

    public class CorregirOFusionarHistoriaDto
    {
        public int EmpresaId { get; set; }
        public int ClienteOrigenId { get; set; }
        public string? NuevaCedula { get; set; }
        public string? TipoIdentificacion { get; set; }
        public string? NuevoNombre { get; set; }
        public int? HistoriaClinicaDestinoId { get; set; }
        public string? Motivo { get; set; }
        public string? UsernameSupervisor { get; set; }
        public string? ClaveSupervisor { get; set; }
    }
}
