using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Models;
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
        public async Task<ActionResult<Pedido>> PostPedido([FromBody] Pedido pedido)
        {
            if (pedido == null || pedido.Detalles == null || !pedido.Detalles.Any())
            {
                return BadRequest("El pedido debe contener al menos un producto.");
            }
            if (pedido.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, pedido.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            try
            {
                // Aseguramos que el estado inicial sea siempre PENDIENTE
                pedido.Estado = "Pendiente";
                pedido.Fecha = DateTime.Now;

                var nuevoPedido = await _pedidoService.CrearPedidoAsync(pedido);
                return CreatedAtAction(nameof(GetPedidoById), new { id = nuevoPedido.Id }, nuevoPedido);
            }
            catch (Exception ex)
            {
                return BadRequest($"Error al crear el pedido: {ex.Message}");
            }
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<Pedido>> GetPedidoById(int id)
        {
            var pedido = await _pedidoService.ObtenerPedidoPorIdAsync(id);
            if (pedido == null) return NotFound("Pedido no encontrado");
            await _access.ValidarAccesoYRolAsync(User, pedido.EmpresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            return Ok(pedido);
        }
        
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Pedido>>> GetPedidosPendientes([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            try
            {
                // Deberías implementar este método en tu Service para filtrar por Estado == "Pendiente"
                var pedidos = await _pedidoService.ObtenerPedidosPendientesAsync(empresaId);
                return Ok(pedidos);
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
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

                // Este método en el service debe: 
                // 1. Crear la Venta, 2. Descontar Inventario, 3. Marcar Pedido como "Facturado"
                var venta = await _pedidoService.ConvertirPedidoAVentaAsync(
                    id, metodoPago, esCredito, empresaId, usuario, usuarioId.Value, caja.Id);
        
                return Ok(new { 
                    mensaje = "Pedido facturado con éxito", 
                    factura = venta.NumeroFactura,
                    ventaId = venta.VentaId 
                });
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> ActualizarPedido(int id, Pedido pedido)
        {
            // Lógica: Solo permitir si el pedido original está "Pendiente"
            // Debes implementar el método en PedidoService
            return Ok();
        }

        [HttpPatch("{id}/anular")]
        public async Task<IActionResult> AnularPedido(int id)
        {
            var pedido = await _pedidoService.ObtenerPedidoPorIdAsync(id);
            if (pedido == null) return NotFound("Pedido no encontrado.");
            await _access.ValidarAccesoYRolAsync(User, pedido.EmpresaId, "AdminEmpresa", "FacturacionCaja");
            try
            {
                await _pedidoService.AnularPedidoAsync(id, pedido.EmpresaId);
                return Ok(new { mensaje = "Pedido anulado correctamente." });
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }
    }
}