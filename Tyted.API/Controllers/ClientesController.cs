using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Data;
using Tyted.API.Helpers;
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

        [HttpGet("eventual")]
        public async Task<IActionResult> ObtenerOCrearEventual([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var empresaExiste = await _context.Empresa.AsNoTracking().AnyAsync(e => e.Id == empresaId);
            if (!empresaExiste)
                return NotFound(new { message = "Empresa no encontrada." });

            var eventual = await ClienteEventualHelper.ObtenerOAsegurarClienteEventualAsync(_context, empresaId);
            return Ok(eventual);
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
            var termUpper = IdentificacionFiscalHelper.NormalizarTextoMaestro(term);
            var termDoc = IdentificacionFiscalHelper.LimpiarParaComparacion(term);
            var clientes = await query
                .Where(c => (c.Rif != null && (c.Rif.ToUpper().Contains(termUpper) || (termDoc.Length > 0 && c.Rif.Replace("-", "").Replace(".", "").ToUpper().Contains(termDoc))))
                    || c.Nombre.ToUpper().Contains(termUpper)
                    || (c.NumeroHistoriaClinica != null && c.NumeroHistoriaClinica.ToUpper().Contains(termUpper)))
                .OrderBy(c => c.Nombre)
                .Take(15)
                .ToListAsync();
            return Ok(clientes);
        }
        [HttpPost]
        public async Task<IActionResult> Crear([FromBody] Cliente cliente)
        {
            if (cliente == null) return BadRequest("Datos inválidos.");
            if (cliente.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            cliente.Nombre = IdentificacionFiscalHelper.NormalizarTextoMaestro(cliente.Nombre);
            cliente.Direccion = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(cliente.Direccion);
            if (cliente.Direccion?.Length > 255) cliente.Direccion = cliente.Direccion[..255];
            cliente.Email = string.IsNullOrWhiteSpace(cliente.Email) ? null : cliente.Email.Trim();
            cliente.Telefono = string.IsNullOrWhiteSpace(cliente.Telefono) ? null : cliente.Telefono.Trim();
            cliente.Pais = string.IsNullOrWhiteSpace(cliente.Pais) ? "VE" : cliente.Pais.Trim().ToUpperInvariant();
            if (cliente.Pais.Length > 2) cliente.Pais = cliente.Pais[..2];

            if (string.IsNullOrWhiteSpace(cliente.Nombre))
                return BadRequest(new { message = "El nombre o razón social es obligatorio." });

            // Unificación Cliente–Paciente: un paciente puede registrarse sin RIF
            // si aporta N° de Historia Clínica (Rif es nullable en BD; el índice
            // único compuesto (EmpresaId, Rif) permite múltiples NULL por empresa).
            if (string.IsNullOrWhiteSpace(cliente.Rif) && string.IsNullOrWhiteSpace(cliente.NumeroHistoriaClinica))
                return BadRequest(new { message = "Indique el RIF / Cédula o el N° de Historia Clínica." });

            await _access.ValidarAccesoYRolAsync(User, cliente.EmpresaId,
                "AdminEmpresa", "Contador", "FacturacionCaja");

            if (!string.IsNullOrWhiteSpace(cliente.Rif))
            {
                var docLimpio = IdentificacionFiscalHelper.LimpiarParaComparacion(cliente.Rif);
                var exigirRif = docLimpio.Length > 0 && docLimpio[0] is 'J' or 'G' or 'C';
                var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
                    cliente.Rif,
                    cliente.TipoIdentificacion,
                    exigirRif: exigirRif,
                    permitirClienteEventual: true);
                if (!resDoc.EsValido)
                    return BadRequest(new { message = resDoc.Error, dvSugerido = resDoc.DvSugerido });

                cliente.Rif = resDoc.Canonico;
                cliente.TipoIdentificacion = resDoc.TipoIdentificacion;

                var rifsExistentes = await _context.Clientes
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == cliente.EmpresaId && c.Rif != null)
                    .Select(c => new { c.Id, c.Rif, c.Nombre })
                    .ToListAsync();
                var duplicado = rifsExistentes.FirstOrDefault(c =>
                    IdentificacionFiscalHelper.LimpiarParaComparacion(c.Rif) == cliente.Rif);
                if (duplicado != null)
                    return Conflict(new { message = $"Ya existe un cliente registrado con el documento {resDoc.Formateado} ({duplicado.Nombre})." });
            }
            else
            {
                cliente.Rif = null;
                cliente.TipoIdentificacion = "CI";
            }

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

            if (!string.IsNullOrWhiteSpace(cliente.Nombre))
                existente.Nombre = IdentificacionFiscalHelper.NormalizarTextoMaestro(cliente.Nombre);
            existente.Direccion = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(cliente.Direccion);
            if (existente.Direccion?.Length > 255) existente.Direccion = existente.Direccion[..255];
            existente.Telefono = string.IsNullOrWhiteSpace(cliente.Telefono) ? null : cliente.Telefono.Trim();
            existente.Email = string.IsNullOrWhiteSpace(cliente.Email) ? null : cliente.Email.Trim();
            if (!string.IsNullOrWhiteSpace(cliente.Pais))
            {
                var p = cliente.Pais.Trim().ToUpperInvariant();
                existente.Pais = p.Length > 2 ? p[..2] : p;
            }
            existente.PermitirCredito = cliente.PermitirCredito;
            existente.LimiteCreditoUSD = cliente.LimiteCreditoUSD;

            if (!string.IsNullOrWhiteSpace(cliente.Rif))
            {
                var docLimpio = IdentificacionFiscalHelper.LimpiarParaComparacion(cliente.Rif);
                var exigirRif = docLimpio.Length > 0 && docLimpio[0] is 'J' or 'G' or 'C';
                var tipoDoc = string.IsNullOrWhiteSpace(cliente.TipoIdentificacion)
                    ? existente.TipoIdentificacion
                    : cliente.TipoIdentificacion;
                var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
                    cliente.Rif,
                    tipoDoc,
                    exigirRif: exigirRif,
                    permitirClienteEventual: true);
                if (!resDoc.EsValido)
                    return BadRequest(new { message = resDoc.Error, dvSugerido = resDoc.DvSugerido });

                var rifsExistentes = await _context.Clientes
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == existente.EmpresaId && c.Id != id && c.Rif != null)
                    .Select(c => new { c.Id, c.Rif, c.Nombre })
                    .ToListAsync();
                var duplicado = rifsExistentes.FirstOrDefault(c =>
                    IdentificacionFiscalHelper.LimpiarParaComparacion(c.Rif) == resDoc.Canonico);
                if (duplicado != null)
                    return Conflict(new { message = $"Ya existe otro cliente con el documento {resDoc.Formateado} ({duplicado.Nombre})." });

                existente.Rif = resDoc.Canonico;
                existente.TipoIdentificacion = resDoc.TipoIdentificacion;
            }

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