using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    /// <summary>
    /// API de Retenciones de IVA Recibidas de Clientes (Libro de Ventas SENIAT):
    /// registro con FechaComprobante y FechaRecepcion, afectación multi-factura
    /// (incluyendo períodos anteriores), contabilización idempotente con
    /// Concepto Operacional IVA_RETENIDO_CLIENTES y anulación con reverso.
    /// </summary>
    [Route("api/RetencionesIvaRecibidas")]
    [ApiController]
    [Authorize]
    public class RetencionesIvaRecibidasController : ControllerBase
    {
        private readonly RetencionIvaRecibidaService _service;
        private readonly EmpresaAccessService _access;

        public RetencionesIvaRecibidasController(
            RetencionIvaRecibidaService service,
            EmpresaAccessService access)
        {
            _service = service;
            _access = access;
        }

        [HttpGet]
        public async Task<ActionResult<List<RetencionIvaRecibida>>> GetRetenciones(
            [FromQuery] int empresaId,
            [FromQuery] DateTime? fechaInicio,
            [FromQuery] DateTime? fechaFin)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var lista = await _service.GetListAsync(empresaId, fechaInicio, fechaFin);
            return Ok(lista);
        }

        [HttpGet("facturas-cliente")]
        public async Task<ActionResult> GetFacturasCliente(
            [FromQuery] int empresaId,
            [FromQuery] int clienteId)
        {
            if (empresaId <= 0 || clienteId <= 0)
                return BadRequest(new { message = "empresaId y clienteId son obligatorios." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var lista = await _service.GetFacturasClienteAsync(empresaId, clienteId);
            return Ok(lista);
        }

        [HttpPost]
        public async Task<ActionResult> Crear([FromBody] CrearRetencionIvaRecibidaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId,
                "AdminEmpresa", "Contador", "FacturacionCaja");

            try
            {
                var usuarioNombre = User.FindFirstValue(ClaimTypes.Name)
                    ?? User.Identity?.Name
                    ?? "SISTEMA";
                var usuarioId = _access.GetUsuarioId(User) ?? 1;

                var (retencion, asiento) = await _service.CrearAsync(dto, usuarioNombre, usuarioId);
                return Ok(new
                {
                    retencion,
                    asiento
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("{id}/contabilizar")]
        public async Task<ActionResult<MotorAsientosResponse>> Contabilizar(
            int id, [FromBody] ContabilizarRetencionIvaRecibidaDto? dto = null)
        {
            var retencion = await _service.GetPorIdAsync(id);
            if (retencion == null)
                return NotFound(new { message = "La retención de IVA recibida no existe." });

            await _access.ValidarAccesoYRolAsync(User, retencion.EmpresaId, "AdminEmpresa", "Contador");

            try
            {
                var usuarioId = _access.GetUsuarioId(User) ?? 1;
                var res = await _service.ContabilizarAsync(id, dto?.CuentaContrapartidaClave, usuarioId);
                return Ok(res);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPut("{id}/anular")]
        public async Task<ActionResult> Anular(int id, [FromBody] AnularRetencionIvaRecibidaDto? dto = null)
        {
            var retencion = await _service.GetPorIdAsync(id);
            if (retencion == null)
                return NotFound(new { message = "La retención de IVA recibida no existe." });

            await _access.ValidarAccesoYRolAsync(User, retencion.EmpresaId, "AdminEmpresa", "Contador");

            try
            {
                var usuarioId = _access.GetUsuarioId(User) ?? 1;
                var anulada = await _service.AnularAsync(id, dto?.Motivo, usuarioId);
                return Ok(anulada);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }
    }
}
