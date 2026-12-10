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
    public class ClientesController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly HistoriaClinicaService _historias;

        public ClientesController(TytedContext context, EmpresaAccessService access, HistoriaClinicaService? historias = null)
        {
            _context = context;
            _access = access;
            _historias = historias ?? new HistoriaClinicaService(context, access);
        }

        [HttpGet("buscar/{termino}")]
        public async Task<IActionResult> Buscar(string termino, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            // Busca por RIF o Nombre para agilidad en el POS.
            if (string.IsNullOrWhiteSpace(termino))
                return Ok(new List<Cliente>());

            IQueryable<Cliente> query = _context.Clientes.Where(c => c.EmpresaId == empresaId);

            var term = termino.Trim();
            var clientes = await query
                .Where(c => (c.Rif != null && c.Rif.Contains(term))
                    || c.Nombre.Contains(term)
                    || (c.NumeroHistoriaClinica != null && c.NumeroHistoriaClinica.Contains(term)))
                .OrderBy(c => c.Nombre)
                .Take(15)
                .ToListAsync();
            return Ok(clientes);
        }
        [HttpPost]
        public async Task<IActionResult> Crear([FromBody] Cliente cliente)
        {
            if (cliente == null) return BadRequest("Datos inválidos.");

            cliente.Rif = string.IsNullOrWhiteSpace(cliente.Rif) ? null : cliente.Rif.Trim().ToUpperInvariant();
            cliente.Nombre = (cliente.Nombre ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(cliente.Nombre))
                return BadRequest(new { message = "El nombre o razón social es obligatorio." });

            // Unificación Cliente–Paciente: un paciente puede registrarse sin RIF
            // si aporta N° de Historia Clínica (Rif es nullable en BD; el índice
            // único compuesto (EmpresaId, Rif) permite múltiples NULL por empresa).
            if (cliente.Rif == null && string.IsNullOrWhiteSpace(cliente.NumeroHistoriaClinica))
                return BadRequest(new { message = "Indique el RIF o el N° de Historia Clínica." });

            await _access.ValidarAccesoYRolAsync(User, cliente.EmpresaId,
                "AdminEmpresa", "Contador", "FacturacionCaja");

            // Duplicado de RIF validado POR EMPRESA (solo cuando hay RIF: NULL no colisiona).
            if (cliente.Rif != null &&
                await _context.Clientes.AnyAsync(c => c.Rif == cliente.Rif && c.EmpresaId == cliente.EmpresaId))
                return BadRequest("El RIF ya está registrado para esta empresa.");

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                _context.Clientes.Add(cliente);
                await _context.SaveChangesAsync();

                var usuarioActual = User?.Identity?.Name ?? "Sistema";
                await _historias.AsignarHistoriaAlCrearClienteAsync(cliente, usuarioActual);
                await _context.SaveChangesAsync();

                await tx.CommitAsync();
                return Ok(cliente);
            }
            catch (InvalidOperationException ex)
            {
                await tx.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }
        [HttpPut("{id}")]
        public async Task<IActionResult> Actualizar(int id, [FromBody] Cliente cliente)
        {
            if (id != cliente.Id) return BadRequest("El ID del cliente no coincide");

            var existente = await _context.Clientes.FindAsync(id);
            if (existente == null) return NotFound("El cliente no existe.");

            await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId,
                "AdminEmpresa", "Contador", "FacturacionCaja");

            // Datos maestros. El RIF y la EmpresaId NO se modifican (integridad
            // contable/fiscal y aislamiento multiempresa).
            if (!string.IsNullOrWhiteSpace(cliente.Nombre))
                existente.Nombre = cliente.Nombre.Trim();
            existente.Direccion = cliente.Direccion;
            existente.Telefono = cliente.Telefono;
            existente.Email = cliente.Email;
            existente.PermitirCredito = cliente.PermitirCredito;
            existente.LimiteCreditoUSD = cliente.LimiteCreditoUSD;

            // --- SECTOR SALUD: campos clínicos de la unificación Cliente–Paciente ---
            existente.EsPaciente = cliente.EsPaciente;
            existente.NumeroHistoriaClinica = cliente.NumeroHistoriaClinica;
            existente.FechaNacimiento = cliente.FechaNacimiento;

            await _context.SaveChangesAsync();
            return Ok(new { message = "Cliente actualizado correctamente." });
        }
        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] int empresaId, [FromQuery] bool? soloPacientes)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            var query = _context.Clientes.Where(c => c.EmpresaId == empresaId);

            if (soloPacientes == true)
            {
                // Pacientes (personas naturales V-/E-/P-) y registros marcados
                // explícitamente como pacientes del módulo clínico.
                query = query.Where(c => c.EsPaciente
                    || (c.Rif != null && (c.Rif.StartsWith("V") || c.Rif.StartsWith("v")
                    || c.Rif.StartsWith("E") || c.Rif.StartsWith("e")
                    || c.Rif.StartsWith("P") || c.Rif.StartsWith("p"))));
            }
            else
            {
                // Retorna los últimos 20 clientes registrados para que la tabla no esté vacía
                query = query.OrderByDescending(c => c.Id).Take(20);
            }

            var clientes = await query.ToListAsync();
            return Ok(clientes);
        }
        [HttpDelete("{id}")]
        public async Task<IActionResult> Eliminar(int id)
        {
            var cliente = await _context.Clientes.FindAsync(id);
    
            if (cliente == null)
            {
                return NotFound("El cliente no existe.");
            }

            await _access.ValidarAccesoYRolAsync(User, cliente.EmpresaId,
                "AdminEmpresa", "Contador");

            try
            {
                _context.Clientes.Remove(cliente);
                await _context.SaveChangesAsync();
                return Ok(new { message = "Cliente eliminado correctamente" });
            }
            catch (DbUpdateException)
            {
                // Esto ocurre si el cliente ya tiene facturas o ventas asociadas
                return BadRequest("No se puede eliminar el cliente porque tiene registros relacionados (facturas/ventas).");
            }
        }
    }
}