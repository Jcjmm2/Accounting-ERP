using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Helpers;

namespace Tyted.API.Services
{
    public class PedidoService
    {
        private readonly TytedContext _context;
        private readonly VentaService _ventaService;
        private readonly TasaService _tasaService;

        public PedidoService(TytedContext context, VentaService ventaService, TasaService tasaService)
        {
            _context = context;
            _ventaService = ventaService;
            _tasaService = tasaService;
        }

        // ==========================================
        // 1. MÉTODOS DE CONSULTA (PROYECCIÓN PLANA)
        // ==========================================

        public async Task<List<PedidoResumenDto>> ObtenerPedidosPendientesDtoAsync(int empresaId)
        {
            return await _context.Pedidos
                .AsNoTracking()
                .Where(p => p.EmpresaId == empresaId && p.Estado == "Pendiente")
                .OrderByDescending(p => p.Fecha)
                .ThenByDescending(p => p.Id)
                .Select(p => new PedidoResumenDto
                {
                    Id = p.Id,
                    Fecha = p.Fecha,
                    Estado = p.Estado,
                    MontoTotalUSD = p.MontoTotalUSD,
                    TipoFolio = p.TipoFolio,
                    HabitacionCama = p.HabitacionCama,
                    CantidadLineas = p.Detalles != null ? p.Detalles.Count : 0,
                    TotalUnidades = p.Detalles != null ? p.Detalles.Sum(d => d.Cantidad ?? 0m) : 0m,
                    ClienteId = p.ClienteId,
                    ClienteNombre = p.Cliente != null ? p.Cliente.Nombre : string.Empty,
                    ClienteRif = p.Cliente != null ? (p.Cliente.Rif ?? string.Empty) : string.Empty,
                    Paciente = p.Paciente
                })
                .ToListAsync();
        }

        public async Task<PedidoCompletoDto?> ObtenerPedidoCompletoDtoAsync(int id, int? empresaId = null)
        {
            var query = _context.Pedidos.AsNoTracking().Where(p => p.Id == id);
            if (empresaId.HasValue && empresaId.Value > 0)
                query = query.Where(p => p.EmpresaId == empresaId.Value);

            var cabecera = await query
                .Select(p => new PedidoCompletoDto
                {
                    Id = p.Id,
                    EmpresaId = p.EmpresaId,
                    Fecha = p.Fecha,
                    Estado = p.Estado,
                    MontoTotalUSD = p.MontoTotalUSD,
                    ClienteId = p.ClienteId,
                    BeneficiarioId = p.BeneficiarioId,
                    PacienteId = p.PacienteId,
                    Paciente = p.Paciente,
                    CedulaHistoria = p.CedulaHistoria,
                    MedicoTratanteId = p.MedicoTratanteId,
                    NumeroCartaAval = p.NumeroCartaAval,
                    TipoFolio = p.TipoFolio,
                    HabitacionCama = p.HabitacionCama,
                    FechaIngreso = p.FechaIngreso,
                    CondicionPago = p.CondicionPago,
                    FinanciadorTipo = p.FinanciadorTipo,
                    PlanCasheaId = p.PlanCasheaId,
                    NumeroOrdenCashea = p.NumeroOrdenCashea,
                    CasheaSinInicial = p.CasheaSinInicial,
                    Cliente = p.Cliente != null ? new PedidoClienteDto
                    {
                        Id = p.Cliente.Id,
                        Nombre = p.Cliente.Nombre,
                        Rif = p.Cliente.Rif,
                        Direccion = p.Cliente.Direccion,
                        Telefono = p.Cliente.Telefono,
                        EsPaciente = p.Cliente.EsPaciente,
                        NumeroHistoriaClinica = p.Cliente.NumeroHistoriaClinica
                    } : null
                })
                .FirstOrDefaultAsync();

            if (cabecera == null) return null;

            var detallesRaw = await _context.PedidosDetalle
                .AsNoTracking()
                .Where(d => d.PedidoId == id)
                .OrderBy(d => d.Id)
                .ToListAsync();

            if (detallesRaw.Count == 0)
                return cabecera;

            var unidadIds = detallesRaw
                .Select(d => d.IdProductoUnidad)
                .Where(uid => uid > 0)
                .Distinct()
                .ToList();

            var unidadesMap = unidadIds.Count > 0
                ? await _context.ProductosUnidad
                    .AsNoTracking()
                    .Where(u => unidadIds.Contains(u.IdProductoUnidad))
                    .ToDictionaryAsync(u => u.IdProductoUnidad)
                : new Dictionary<int, ProductosUnidad>();

            var codigosProd = detallesRaw
                .Select(d => !string.IsNullOrWhiteSpace(d.CodigoProd)
                    ? d.CodigoProd!
                    : (unidadesMap.TryGetValue(d.IdProductoUnidad, out var u) ? u.CodigoProd : string.Empty))
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct()
                .ToList();

            var productosMap = codigosProd.Count > 0
                ? await _context.Productos
                    .AsNoTracking()
                    .Include(p => p.TasaIVA)
                    .Where(p => p.EmpresaId == cabecera.EmpresaId && codigosProd.Contains(p.CodigoProd))
                    .ToDictionaryAsync(p => p.CodigoProd, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, Producto>(StringComparer.OrdinalIgnoreCase);

            cabecera.Detalles = detallesRaw.Select(d =>
            {
                unidadesMap.TryGetValue(d.IdProductoUnidad, out var unidad);
                var codigo = !string.IsNullOrWhiteSpace(d.CodigoProd)
                    ? d.CodigoProd!
                    : (unidad?.CodigoProd ?? string.Empty);
                productosMap.TryGetValue(codigo, out var prod);

                var cant = d.Cantidad ?? 0m;
                var precio = d.PrecioUnitarioUSD ?? 0m;
                var sub = d.SubtotalUSD ?? Math.Round(precio * cant, 2, MidpointRounding.AwayFromZero);
                var esServicio = prod?.EsServicio ?? true;
                var naturaleza = !string.IsNullOrWhiteSpace(prod?.NaturalezaItem)
                    ? prod!.NaturalezaItem
                    : (esServicio ? "SERVICIO" : "PRODUCTO");

                return new PedidoDetalleDto
                {
                    Id = d.Id ?? 0,
                    CodigoProd = codigo,
                    IdProductoUnidad = d.IdProductoUnidad,
                    Descripcion = prod?.Descripcion ?? codigo,
                    Unidad = unidad?.NombreUnidad ?? "UND",
                    EsServicio = esServicio,
                    PorcentajeIva = prod?.TasaIVA?.Porcentaje ?? 0m,
                    ConceptoOperacionalId = prod?.ConceptoOperacionalId,
                    NaturalezaItem = naturaleza,
                    StockActual = prod?.StockActual ?? 0m,
                    Cantidad = cant,
                    PrecioUnitarioUSD = precio,
                    SubtotalUSD = sub,
                    MedicoId = d.MedicoId,
                    MedicoNombre = d.MedicoNombre,
                    MedicoRif = d.MedicoRif,
                    PorcentajeComisionClinica = d.PorcentajeComisionClinica,
                    CostoUnitarioMonedaBase = d.CostoUnitarioMonedaBase,
                    PorcentajeMargenAplicado = d.PorcentajeMargenAplicado
                };
            }).ToList();

            return cabecera;
        }

        public async Task<IEnumerable<Pedido>> ObtenerPedidosPendientesAsync(int empresaId)
        {
            return await _context.Pedidos
                .AsNoTracking()
                .Include(p => p.Cliente)
                .Where(p => p.EmpresaId == empresaId && p.Estado == "Pendiente")
                .OrderByDescending(p => p.Fecha)
                .ToListAsync();
        }

        public async Task<Pedido?> ObtenerPedidoPorIdAsync(int id)
        {
            return await _context.Pedidos
                .AsNoTracking()
                .Include(p => p.Cliente)
                .Include(p => p.Detalles)
                    .ThenInclude(d => d.ProductoUnidadNavigation)
                        .ThenInclude(pu => pu.Producto)
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        public async Task<Pedido?> GetPedido(int id)
        {
            return await _context.Pedidos
                .AsNoTracking()
                .Include(p => p.Detalles)
                    .ThenInclude(d => d.Producto)
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        // ==========================================
        // 2. MÉTODOS DE GESTIÓN (ESCRITURA)
        // ==========================================

        private async Task<(List<PedidoDetalle> Detalles, decimal MontoTotalUSD)> ConstruirDetallesYTotalAsync(
            int empresaId,
            IEnumerable<GuardarPedidoDetalleDto> detallesDto)
        {
            var items = detallesDto?.ToList() ?? new List<GuardarPedidoDetalleDto>();
            if (items.Count == 0)
                throw new InvalidOperationException("El pedido no puede estar vacío.");

            var unidadIds = items.Select(d => d.IdProductoUnidad).Distinct().ToList();
            var unidadesMap = await _context.ProductosUnidad
                .AsNoTracking()
                .Where(u => unidadIds.Contains(u.IdProductoUnidad))
                .ToDictionaryAsync(u => u.IdProductoUnidad);

            var codigosNecesarios = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in items)
            {
                if (!unidadesMap.TryGetValue(d.IdProductoUnidad, out var unidad))
                    throw new InvalidOperationException($"La unidad de producto {d.IdProductoUnidad} no existe.");
                if (!string.IsNullOrWhiteSpace(d.CodigoProd)
                    && !string.Equals(unidad.CodigoProd, d.CodigoProd.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"La unidad {d.IdProductoUnidad} no corresponde al producto {d.CodigoProd}.");
                codigosNecesarios.Add(unidad.CodigoProd);
            }

            var productosMap = await _context.Productos
                .AsNoTracking()
                .Include(p => p.TasaIVA)
                .Where(p => p.EmpresaId == empresaId && codigosNecesarios.Contains(p.CodigoProd))
                .ToDictionaryAsync(p => p.CodigoProd, StringComparer.OrdinalIgnoreCase);

            if (productosMap.Count != codigosNecesarios.Count)
                throw new InvalidOperationException("Uno o más productos no pertenecen a la empresa del pedido.");

            var lista = new List<PedidoDetalle>(items.Count);
            decimal totalPedido = 0m;

            foreach (var d in items)
            {
                var unidad = unidadesMap[d.IdProductoUnidad];
                var prod = productosMap[unidad.CodigoProd];
                var pctIva = prod.TasaIVA?.Porcentaje ?? 0m;
                var cant = d.Cantidad;
                var precio = d.PrecioUnitarioUSD;
                var sub = Math.Round(precio * cant, 2, MidpointRounding.AwayFromZero);
                var iva = pctIva > 0m ? Math.Round(sub * (pctIva / 100m), 2, MidpointRounding.AwayFromZero) : 0m;
                totalPedido += sub + iva;

                lista.Add(new PedidoDetalle
                {
                    CodigoProd = unidad.CodigoProd,
                    IdProductoUnidad = d.IdProductoUnidad,
                    Cantidad = cant,
                    PrecioUnitarioUSD = precio,
                    SubtotalUSD = sub,
                    MedicoId = d.MedicoId,
                    MedicoNombre = string.IsNullOrWhiteSpace(d.MedicoNombre) ? null : d.MedicoNombre.Trim(),
                    MedicoRif = string.IsNullOrWhiteSpace(d.MedicoRif) ? null : d.MedicoRif.Trim(),
                    PorcentajeComisionClinica = d.PorcentajeComisionClinica,
                    CostoUnitarioMonedaBase = d.CostoUnitarioMonedaBase,
                    PorcentajeMargenAplicado = d.PorcentajeMargenAplicado
                });
            }

            return (lista, Math.Round(totalPedido, 2, MidpointRounding.AwayFromZero));
        }

        public async Task<PedidoCompletoDto> CrearPedidoDesdeDtoAsync(GuardarPedidoDto dto)
        {
            if (dto == null || dto.Detalles == null || dto.Detalles.Count == 0)
                throw new InvalidOperationException("El pedido debe contener al menos un ítem.");
            if (!await _context.Clientes.AnyAsync(c => c.Id == dto.ClienteId && c.EmpresaId == dto.EmpresaId))
                throw new InvalidOperationException("El cliente no pertenece a la empresa del pedido.");

            var (detalles, totalServer) = await ConstruirDetallesYTotalAsync(dto.EmpresaId, dto.Detalles);

            var pedido = new Pedido
            {
                EmpresaId = dto.EmpresaId,
                ClienteId = dto.ClienteId,
                BeneficiarioId = dto.BeneficiarioId ?? dto.ClienteId,
                PacienteId = dto.PacienteId,
                Paciente = string.IsNullOrWhiteSpace(dto.Paciente) ? null : dto.Paciente.Trim(),
                CedulaHistoria = string.IsNullOrWhiteSpace(dto.CedulaHistoria) ? null : dto.CedulaHistoria.Trim(),
                MedicoTratanteId = dto.MedicoTratanteId,
                NumeroCartaAval = string.IsNullOrWhiteSpace(dto.NumeroCartaAval) ? null : dto.NumeroCartaAval.Trim(),
                TipoFolio = string.IsNullOrWhiteSpace(dto.TipoFolio) ? "CONSULTA" : dto.TipoFolio.Trim().ToUpperInvariant(),
                HabitacionCama = string.IsNullOrWhiteSpace(dto.HabitacionCama) ? null : dto.HabitacionCama.Trim(),
                FechaIngreso = dto.FechaIngreso,
                CondicionPago = string.IsNullOrWhiteSpace(dto.CondicionPago) ? null : dto.CondicionPago.Trim(),
                FinanciadorTipo = string.IsNullOrWhiteSpace(dto.FinanciadorTipo) ? null : dto.FinanciadorTipo.Trim(),
                PlanCasheaId = dto.PlanCasheaId,
                NumeroOrdenCashea = string.IsNullOrWhiteSpace(dto.NumeroOrdenCashea) ? null : dto.NumeroOrdenCashea.Trim(),
                CasheaSinInicial = dto.CasheaSinInicial,
                Fecha = DateHelper.GetVenezuelaTime(),
                Estado = "Pendiente",
                MontoTotalUSD = totalServer,
                Detalles = detalles
            };

            _context.Pedidos.Add(pedido);
            await _context.SaveChangesAsync();
            return (await ObtenerPedidoCompletoDtoAsync(pedido.Id, pedido.EmpresaId))!;
        }

        public async Task<PedidoCompletoDto?> ActualizarPedidoAsync(int id, GuardarPedidoDto dto)
        {
            if (dto == null || dto.Detalles == null || dto.Detalles.Count == 0)
                throw new InvalidOperationException("El pedido debe contener al menos un ítem.");

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var pedido = await _context.Pedidos
                    .Include(p => p.Detalles)
                    .FirstOrDefaultAsync(p => p.Id == id && p.EmpresaId == dto.EmpresaId);
                if (pedido == null)
                    return null;
                if (!string.Equals(pedido.Estado, "Pendiente", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Solo se pueden actualizar cuentas en espera en estado Pendiente.");

                if (!await _context.Clientes.AnyAsync(c => c.Id == dto.ClienteId && c.EmpresaId == dto.EmpresaId))
                    throw new InvalidOperationException("El cliente no pertenece a la empresa del pedido.");

                var (nuevosDetalles, totalServer) = await ConstruirDetallesYTotalAsync(dto.EmpresaId, dto.Detalles);

                if (pedido.Detalles != null && pedido.Detalles.Count > 0)
                {
                    _context.PedidosDetalle.RemoveRange(pedido.Detalles);
                    pedido.Detalles.Clear();
                }
                else
                {
                    pedido.Detalles = new List<PedidoDetalle>();
                }

                pedido.ClienteId = dto.ClienteId;
                pedido.BeneficiarioId = dto.BeneficiarioId ?? dto.ClienteId;
                pedido.PacienteId = dto.PacienteId;
                pedido.Paciente = string.IsNullOrWhiteSpace(dto.Paciente) ? null : dto.Paciente.Trim();
                pedido.CedulaHistoria = string.IsNullOrWhiteSpace(dto.CedulaHistoria) ? null : dto.CedulaHistoria.Trim();
                pedido.MedicoTratanteId = dto.MedicoTratanteId;
                pedido.NumeroCartaAval = string.IsNullOrWhiteSpace(dto.NumeroCartaAval) ? null : dto.NumeroCartaAval.Trim();
                pedido.TipoFolio = string.IsNullOrWhiteSpace(dto.TipoFolio) ? "CONSULTA" : dto.TipoFolio.Trim().ToUpperInvariant();
                pedido.HabitacionCama = string.IsNullOrWhiteSpace(dto.HabitacionCama) ? null : dto.HabitacionCama.Trim();
                pedido.FechaIngreso = dto.FechaIngreso ?? pedido.FechaIngreso;
                pedido.CondicionPago = string.IsNullOrWhiteSpace(dto.CondicionPago) ? null : dto.CondicionPago.Trim();
                pedido.FinanciadorTipo = string.IsNullOrWhiteSpace(dto.FinanciadorTipo) ? null : dto.FinanciadorTipo.Trim();
                pedido.PlanCasheaId = dto.PlanCasheaId;
                pedido.NumeroOrdenCashea = string.IsNullOrWhiteSpace(dto.NumeroOrdenCashea) ? null : dto.NumeroOrdenCashea.Trim();
                pedido.CasheaSinInicial = dto.CasheaSinInicial;
                pedido.Fecha = DateHelper.GetVenezuelaTime();
                pedido.MontoTotalUSD = totalServer;
                foreach (var nd in nuevosDetalles)
                {
                    nd.PedidoId = pedido.Id;
                    pedido.Detalles.Add(nd);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return await ObtenerPedidoCompletoDtoAsync(pedido.Id, pedido.EmpresaId);
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<Pedido> CrearPedidoAsync(Pedido pedido)
        {
            if (pedido.Detalles == null || !pedido.Detalles.Any())
                throw new Exception("El pedido no puede estar vacío.");
            if (!await _context.Clientes.AnyAsync(c =>
                    c.Id == pedido.ClienteId && c.EmpresaId == pedido.EmpresaId))
                throw new InvalidOperationException("El cliente no pertenece a la empresa del pedido.");

            var productosIds = pedido.Detalles
                .Where(d => d.CodigoProd != null)
                .Select(d => d.CodigoProd!)
                .Distinct()
                .ToList();
            var cantidadProductos = await _context.Productos
                .CountAsync(p => p.EmpresaId == pedido.EmpresaId && productosIds.Contains(p.CodigoProd));
            if (cantidadProductos != productosIds.Count)
                throw new InvalidOperationException("Uno o más productos no pertenecen a la empresa del pedido.");

            foreach (var detalle in pedido.Detalles)
            {
                var unidadValida = await _context.ProductosUnidad.AnyAsync(u =>
                    u.IdProductoUnidad == detalle.IdProductoUnidad
                    && u.CodigoProd == detalle.CodigoProd);
                if (!unidadValida)
                    throw new InvalidOperationException("Una unidad de producto no pertenece al pedido.");
            }

            // Configuración inicial del pedido
            pedido.Fecha = DateHelper.GetVenezuelaTime();
            pedido.Estado = "Pendiente";
            
            // Seguridad: Recalcular totales en servidor para evitar manipulaciones del cliente
            pedido.MontoTotalUSD = pedido.Detalles.Sum(d => (d.PrecioUnitarioUSD ?? 0) * (d.Cantidad ?? 0));

            _context.Pedidos.Add(pedido);
            await _context.SaveChangesAsync();
            return pedido;
        }

        public async Task AnularPedidoAsync(int id, int empresaId)
        {
            var pedido = await _context.Pedidos.FirstOrDefaultAsync(p => p.Id == id && p.EmpresaId == empresaId);
            if (pedido == null) throw new Exception("Pedido no encontrado");
            if (pedido.Estado != "Pendiente") throw new Exception("Solo se pueden anular pedidos pendientes");

            pedido.Estado = "Anulado";
            await _context.SaveChangesAsync();
        }

        // ==========================================
        // 3. PROCESAMIENTO (CONVERSIÓN A VENTA)
        // ==========================================

        public async Task<Venta> ConvertirPedidoAVentaAsync(
            int pedidoId,
            string metodoPago,
            bool esCredito,
            int empresaId,
            string usuario,
            int usuarioId,
            int cajaSesionId)
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var pedido = await _context.Pedidos
                    .Include(p => p.Detalles)
                    .FirstOrDefaultAsync(p => p.Id == pedidoId && p.EmpresaId == empresaId);

                if (pedido == null) throw new Exception("Pedido no encontrado.");
                if (pedido.Estado != "Pendiente") throw new Exception("El pedido ya no está pendiente.");

                // Obtenemos la tasa actual para la facturación
                decimal tasaActual = await _tasaService.GetTasaActualAsync();

                // MAPEADO A MODELO VENTA (Cumpliendo con Venta.cs y VentaDetalle.cs)
                var nuevaVenta = new Venta
                {
                    ClienteId = pedido.ClienteId,
                    EmpresaId = empresaId,
                    Usuario = usuario,
                    CajaSesionId = cajaSesionId,
                    FechaVenta = DateHelper.GetVenezuelaTime(),
                    MetodoPago = metodoPago,
                    EsCredito = esCredito,
                    FechaVencimiento = esCredito ? DateHelper.GetVenezuelaTime().AddDays(15) : null,
                    TipoMoneda = "USD",
                    TasaDeCambio = tasaActual,
                    
                    // Totales en Moneda Base (USD)
                    TotalMonedaBase = pedido.MontoTotalUSD,
                    SubtotalMonedaBase = pedido.MontoTotalUSD,
                    
                    // Totales en Moneda Extranjera (VES)
                    TotalMonedaExt = Math.Round(pedido.MontoTotalUSD * tasaActual, 2),
                    SubtotalMonedaExt = Math.Round(pedido.MontoTotalUSD * tasaActual, 2),

                    Detalles = pedido.Detalles.Select(d => new VentaDetalle
                    {
                        CodigoProd = d.CodigoProd,
                        Cantidad = d.Cantidad ?? 0,
                        
                        // Campos Moneda Base (USD)
                        PrecioUnitarioMonedaBase = d.PrecioUnitarioUSD ?? 0,
                        SubtotalLineaMonedaBase = d.SubtotalUSD ?? 0,
                        TotalLineaMonedaBase = d.SubtotalUSD ?? 0,

                        // Campos Moneda Extranjera (VES)
                        PrecioUnitarioMonedaExt = Math.Round((d.PrecioUnitarioUSD ?? 0) * tasaActual, 2),
                        SubtotalLineaMonedaExt = Math.Round((d.SubtotalUSD ?? 0) * tasaActual, 2),
                        TotalLineaMonedaExt = Math.Round((d.SubtotalUSD ?? 0) * tasaActual, 2),

                        TasaIVA = 16.00m, 
                        IdProductoUnidad = d.IdProductoUnidad > 0 ? d.IdProductoUnidad : 1 
                    }).ToList()
                };

                // Registrar venta (Afecta Stock, Caja y CxC mediante VentaService)
                var ventaProcesada = await _ventaService.RegistrarVentaAsync(nuevaVenta, usuarioId);

                // Marcar pedido como finalizado
                pedido.Estado = "Facturado";
                _context.Pedidos.Update(pedido);
                
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return ventaProcesada;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                throw new Exception($"Error en conversión: {ex.Message}");
            }
        }
    }
}