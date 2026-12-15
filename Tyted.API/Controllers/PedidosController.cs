using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Models.DTOs;
using Tyted.API.Services;
using Tyted.API.Data;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class PedidosController : ControllerBase
    {
        private readonly PedidoService _pedidoService;
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public PedidosController(PedidoService pedidoService, TytedContext context, EmpresaAccessService access)
        {
            _pedidoService = pedidoService;
            _context = context;
            _access = access;
        }

        [HttpPost]
        public async Task<ActionResult<PedidoCompletoDto>> PostPedido([FromBody] GuardarPedidoDto pedido)
        {
            if (pedido == null || pedido.Detalles == null || pedido.Detalles.Count == 0)
                return BadRequest(new { message = "El pedido debe contener al menos un producto." });

            if (pedido.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, pedido.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            try
            {
                var nuevoPedido = await _pedidoService.CrearPedidoDesdeDtoAsync(pedido);
                return CreatedAtAction(nameof(GetPedidoById), new { id = nuevoPedido.Id, empresaId = nuevoPedido.EmpresaId }, nuevoPedido);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = $"Error al crear el pedido: {ex.Message}" });
            }
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<PedidoCompletoDto>> GetPedidoById(int id, [FromQuery] int? empresaId = null)
        {
            var pedido = await _pedidoService.ObtenerPedidoCompletoDtoAsync(id, empresaId);
            if (pedido == null)
                return NotFound(new { message = "Pedido no encontrado." });

            await _access.ValidarAccesoYRolAsync(User, pedido.EmpresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            return Ok(pedido);
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<PedidoResumenDto>>> GetPedidosPendientes([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            try
            {
                var pedidos = await _pedidoService.ObtenerPedidosPendientesDtoAsync(empresaId);
                return Ok(pedidos);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("{id}/facturar")]
        public async Task<IActionResult> FacturarPedido(
            int id,
            [FromQuery] int empresaId,
            [FromQuery] string metodoPago = "Efectivo",
            [FromQuery] bool esCredito = false)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "FacturacionCaja");
            try
            {
                var usuario = User.FindFirstValue(ClaimTypes.Name)
                    ?? User.Identity?.Name
                    ?? User.FindFirstValue("unique_name");
                var usuarioId = _access.GetUsuarioId(User);
                if (string.IsNullOrWhiteSpace(usuario) || !usuarioId.HasValue)
                    return Unauthorized("No se pudo identificar al usuario autenticado.");
                var caja = await _context.CajaSesiones.FirstOrDefaultAsync(c =>
                    c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuario);
                if (caja == null)
                    return BadRequest("No hay una sesión de caja abierta para esta empresa.");
                await _access.ValidarPeriodoAbiertoAsync(empresaId, DateTime.Now);

                var venta = await _pedidoService.ConvertirPedidoAVentaAsync(
                    id, metodoPago, esCredito, empresaId, usuario, usuarioId.Value, caja.Id);

                return Ok(new
                {
                    mensaje = "Pedido facturado con éxito",
                    factura = venta.NumeroFactura,
                    ventaId = venta.VentaId
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPut("{id}")]
        public async Task<ActionResult<PedidoCompletoDto>> ActualizarPedido(int id, [FromBody] GuardarPedidoDto pedido)
        {
            if (pedido == null || pedido.Detalles == null || pedido.Detalles.Count == 0)
                return BadRequest(new { message = "El pedido debe contener al menos un ítem." });
            if (pedido.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, pedido.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            try
            {
                var actualizado = await _pedidoService.ActualizarPedidoAsync(id, pedido);
                if (actualizado == null)
                    return NotFound(new { message = "Pedido no encontrado en esta empresa." });

                return Ok(actualizado);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> EliminarOAnularPedido(int id, [FromQuery] int? empresaId = null)
        {
            var pedido = await _pedidoService.ObtenerPedidoCompletoDtoAsync(id, empresaId);
            if (pedido == null)
                return NotFound(new { message = "Pedido no encontrado." });

            await _access.ValidarAccesoYRolAsync(User, pedido.EmpresaId, "AdminEmpresa", "FacturacionCaja");
            try
            {
                await _pedidoService.AnularPedidoAsync(id, pedido.EmpresaId);
                return Ok(new { id, estado = "Anulado", mensaje = "Cuenta en espera descartada correctamente." });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPatch("{id}/anular")]
        public async Task<IActionResult> AnularPedido(int id, [FromQuery] int? empresaId = null)
        {
            return await EliminarOAnularPedido(id, empresaId);
        }
    }
}