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
    public class ProductosController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public ProductosController(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
                        
        }

        // GET: api/Productos
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Producto>>> GetProductos([FromQuery] int empresaId, [FromQuery] bool soloInventariables = false)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
            var query = _context.Productos
                .AsNoTracking()
                .Include(p => p.Categoria)
                .Include(p => p.TasaIVA)
                .Include(p => p.UnidadesDeVenta)
                .AsQueryable();

            query = query.Where(p => p.EmpresaId == empresaId);

            if (soloInventariables)
                query = query.Where(p => p.ControlaInventario && p.NaturalezaItem == "PRODUCTO");

            var lista = await query.ToListAsync();
            foreach (var p in lista)
                AplicarClasificacionFiscalPorDefecto(p);
            return lista;
        }

        // GET: api/Productos/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Producto>> GetProducto(string id, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
            var producto = await _context.Productos
                .AsNoTracking()
                .Include(p => p.UnidadesDeVenta)
                .Include(p => p.Categoria)
                .Include(p => p.TasaIVA)
                .FirstOrDefaultAsync(p => p.CodigoProd == id && p.EmpresaId == empresaId);

            if (producto == null) return NotFound();

            AplicarClasificacionFiscalPorDefecto(producto);
            return producto;
        }

        // POST: api/Productos
        [HttpPost]
        public async Task<ActionResult<Producto>> PostProducto([FromBody] ActualizarProductoCompletoDto dto)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.CodigoProd) || string.IsNullOrWhiteSpace(dto.Descripcion))
            {
                return BadRequest(new { message = "Código y descripción del producto/servicio son obligatorios." });
            }

            if (dto.EmpresaId <= 0)
                return BadRequest(new { message = "EmpresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "AlmacenCompras");

            var codigoNorm = dto.CodigoProd.Trim().ToUpperInvariant();
            if (codigoNorm.Length > 100)
                return BadRequest(new { message = "El código del ítem no puede exceder 100 caracteres." });

            var descNorm = dto.Descripcion.Trim();
            if (descNorm.Length > 510)
                return BadRequest(new { message = "La descripción no puede exceder 510 caracteres." });

            var (errorLicores, descCortaNorm, capLitrosNorm, unidadCapNorm, gradosNorm, origenNorm) = NormalizarCamposComercialYLicores(dto);
            if (errorLicores != null)
                return BadRequest(new { message = errorLicores });

            if (await _context.Productos.AnyAsync(p => p.CodigoProd == codigoNorm && p.EmpresaId == dto.EmpresaId))
                return Conflict(new { message = $"Ya existe un ítem con el código {codigoNorm} en esta empresa." });

            if (await _context.Productos.AnyAsync(p => p.CodigoProd == codigoNorm))
                return Conflict(new { message = $"El código {codigoNorm} ya está registrado en otra empresa. Use un código único." });

            var naturaleza = NormalizarNaturaleza(dto.NaturalezaItem ?? dto.TipoArt);
            if (naturaleza == null)
                return BadRequest(new { message = "NaturalezaItem no válida." });

            if (dto.IdCategoria <= 0)
                return BadRequest(new { message = "Debe seleccionar una Categoría válida." });

            if (!dto.ConceptoOperacionalId.HasValue || dto.ConceptoOperacionalId.Value <= 0)
                return BadRequest(new { message = "ConceptoOperacionalId es obligatorio." });

            if (!await _context.Categorias.AnyAsync(c =>
                    c.IdCategoria == dto.IdCategoria && c.EmpresaId == dto.EmpresaId))
                return BadRequest(new { message = "La categoría seleccionada no pertenece a la empresa activa." });

            var errorConcepto = await ValidarConceptoPorNaturalezaAsync(dto.EmpresaId, naturaleza, dto.ConceptoOperacionalId);
            if (errorConcepto != null)
                return BadRequest(new { message = errorConcepto });

            if (dto.Unidades == null || dto.Unidades.Count == 0)
                return BadRequest(new { message = "Debe agregar al menos una presentación de venta y precio." });

            var idsUnidadSolicitados = dto.Unidades.Select(u => u.IdUnidad).Distinct().ToList();
            if (idsUnidadSolicitados.Any(id => id <= 0))
                return BadRequest(new { message = "Debe seleccionar una unidad de medida válida en todas las presentaciones." });

            var unidadesValidasCount = await _context.UnidadesMedida
                .CountAsync(u => idsUnidadSolicitados.Contains(u.IdUnidad));
            if (unidadesValidasCount != idsUnidadSolicitados.Count)
                return BadRequest(new { message = "Una o más unidades de medida seleccionadas no existen en el catálogo." });

            var tasaIvaId = dto.IdTasaIVA;
            var tasaIvaObj = tasaIvaId > 0
                ? await _context.TasasIVA.AsNoTracking().FirstOrDefaultAsync(t => t.IdTasaIVA == tasaIvaId)
                : null;
            if (tasaIvaObj == null)
            {
                tasaIvaObj = await _context.TasasIVA.AsNoTracking().FirstOrDefaultAsync();
                if (tasaIvaObj == null)
                    return BadRequest(new { message = "Debe seleccionar una Tasa de IVA válida." });
                tasaIvaId = tasaIvaObj.IdTasaIVA;
            }

            if (!string.IsNullOrWhiteSpace(dto.CategoriaFiscalClinica)
                && !ClasificacionFiscalClinicaHelper.EsCategoriaValida(dto.CategoriaFiscalClinica))
            {
                return BadRequest(new { message = "CategoriaFiscalClinica no válida." });
            }

            var (catFiscal, esDescartable) = ClasificacionFiscalClinicaHelper.Resolver(
                dto.CategoriaFiscalClinica,
                dto.EsInsumoDescartable,
                naturaleza,
                tasaIvaObj.Porcentaje,
                naturaleza != "PRODUCTO");

            var codigoProv = dto.CodigoProv.GetValueOrDefault();
            if (codigoProv > 0)
            {
                if (!await _context.Proveedores.AnyAsync(p => p.CodigoProv == codigoProv))
                    return BadRequest(new { message = $"El proveedor indicado (ID {codigoProv}) no existe." });
            }
            else
            {
                codigoProv = await _context.Proveedores
                    .Where(p => p.EmpresaId == dto.EmpresaId)
                    .Select(p => p.CodigoProv)
                    .FirstOrDefaultAsync();
                if (codigoProv <= 0)
                {
                    // Servicios/honorarios o empresas sin proveedor previo: crea proveedor genérico por empresa
                    var provGenerico = new Proveedor
                    {
                        EmpresaId = dto.EmpresaId,
                        Razonsocial = "PROVEEDOR GENERAL / SERVICIOS",
                        RIF = $"J-GEN-{dto.EmpresaId:D6}"
                    };
                    _context.Proveedores.Add(provGenerico);
                    await _context.SaveChangesAsync();
                    codigoProv = provGenerico.CodigoProv;
                }
            }

            var costoBase = Math.Round(Math.Max(0m, dto.CostoUnitarioBase ?? 0m), 4);
            var producto = new Producto
            {
                CodigoProd = codigoNorm,
                Descripcion = descNorm,
                IdCategoria = dto.IdCategoria,
                IdTasaIVA = tasaIvaId,
                CodigoProv = codigoProv,
                TipoArt = naturaleza == "PRODUCTO" ? "Bien" : "Servicio",
                CostoUnitarioBase = costoBase,
                StockActual = 0m,
                StockMinimo = Math.Max(0m, dto.StockMinimo),
                CodigoBarras = string.IsNullOrWhiteSpace(dto.CodigoBarras) ? null : dto.CodigoBarras.Trim(),
                ManejaImpuestoLicor = dto.ManejaImpuestoLicor ?? false,
                ImpuestoLicorPorcentaje = dto.ImpuestoLicorPorcentaje ?? 0m,
                PermiteDesglose = dto.PermiteDesglose,
                EmpresaId = dto.EmpresaId,
                NaturalezaItem = naturaleza,
                ControlaInventario = naturaleza == "PRODUCTO",
                EsServicio = naturaleza != "PRODUCTO",
                ConceptoOperacionalId = dto.ConceptoOperacionalId,
                CostoServicioBase = dto.CostoServicioBase,
                PorcentajeMargenDefecto = dto.PorcentajeMargenDefecto,
                CategoriaFiscalClinica = catFiscal,
                EsInsumoDescartable = esDescartable,
                SujetoRetencionIslr = dto.SujetoRetencionIslr,
                DescripcionCorta = descCortaNorm,
                CapacidadLitros = capLitrosNorm,
                UnidadCapacidad = unidadCapNorm,
                GradosAlcohol = gradosNorm,
                OrigenEspecie = origenNorm
            };

            try
            {
                _context.Productos.Add(producto);
                var tasaActual = await ObtenerTasaVigenteAsync(dto.EmpresaId);
                var errorUnidad = SincronizarUnidadesProducto(producto, dto.Unidades, tasaActual, esCreacion: true);
                if (errorUnidad != null)
                    return BadRequest(new { message = errorUnidad });

                await _context.SaveChangesAsync();
                return CreatedAtAction("GetProducto", new { id = producto.CodigoProd, empresaId = producto.EmpresaId }, new
                {
                    message = "✅ Producto/Servicio creado correctamente.",
                    codigoProd = producto.CodigoProd,
                    empresaId = producto.EmpresaId
                });
            }
            catch (Exception ex)
            {
                var detalle = ex.InnerException?.Message ?? ex.Message;
                return StatusCode(500, new { message = "Error al guardar en base de datos: " + detalle });
            }
        }

        // PUT: api/Productos/5
        [HttpPut("{id}")]
        public async Task<IActionResult> PutProducto(string id, Producto producto)
        {
            if (id != producto.CodigoProd) return BadRequest();

            // AISLAMIENTO POR EMPRESA: se valida sobre el producto existente.
            var existente = await _context.Productos.AsNoTracking().FirstOrDefaultAsync(p => p.CodigoProd == id);
            if (existente == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "AlmacenCompras");
            if (producto.EmpresaId != existente.EmpresaId)
                return BadRequest("No se puede cambiar la empresa del producto.");

            // 1. Limpiamos navegaciones para evitar Error 500
            producto.Categoria = null;
            producto.TasaIVA = null;
            producto.Proveedor = null;

            // 2. IMPORTANTE: Ignoramos la colección de UnidadesDeVenta aquí
            // para que este método solo actualice StockMinimo, IVA y Descripción.
            // Los precios los maneja el otro método.
            producto.UnidadesDeVenta = null; 

            _context.Entry(producto).State = EntityState.Modified;

            try
            {
                await _context.SaveChangesAsync();
                return Ok(new { message = "Datos maestros actualizados" });
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!ProductoExists(id)) return NotFound();
                else throw;
            }
        }

        private bool ProductoExists(string id)
        {
            return _context.Productos.Any(e => e.CodigoProd == id);
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteProducto(string id, [FromQuery] int? empresaId = null)
        {
            // 1. Buscar el producto con sus unidades
            var query = _context.Productos
                .Include(p => p.UnidadesDeVenta)
                .Where(p => p.CodigoProd == id);
            if (empresaId.HasValue && empresaId.Value > 0)
                query = query.Where(p => p.EmpresaId == empresaId.Value);

            var producto = await query.FirstOrDefaultAsync();

            if (producto == null) return NotFound(new { message = "El producto no existe." });
            await _access.ValidarAccesoYRolAsync(User, producto.EmpresaId, "AdminEmpresa", "AlmacenCompras");

            try
            {
                // 2. VALIDACIÓN DE SEGURIDAD: 
                // Verificamos si existen registros en Compras o Ventas (ajusta los nombres de tablas según tu contexto)
                // Usamos AnyAsync para que sea ultra rápido
                bool tieneVentas = await _context.VentasDetalle.AnyAsync(v => v.CodigoProd == id && v.Venta.EmpresaId == producto.EmpresaId);
                bool tieneCompras = await _context.ComprasDetalle.AnyAsync(c => c.CodigoProd == id && c.Compra.EmpresaId == producto.EmpresaId);
                // Si manejas una tabla de movimientos de inventario general (Kardex), revísala también:
                // bool tieneKardex = await _context.Kardex.AnyAsync(k => k.CodigoProd == id);

                if (tieneVentas || tieneCompras)
                {
                    return BadRequest(new { 
                        message = "🚫 SEGURIDAD: Este producto no puede eliminarse porque ya tiene historial de movimientos (ventas/compras). Considere desactivarlo o editarlo." 
                    });
                }

                // 3. Si pasó la validación, procedemos a borrar
                if (producto.UnidadesDeVenta.Any())
                {
                    _context.ProductosUnidad.RemoveRange(producto.UnidadesDeVenta);
                }

                _context.Productos.Remove(producto);
                await _context.SaveChangesAsync();

                return Ok(new { message = "🗑️ Producto eliminado correctamente." });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = "Error al intentar eliminar: " + ex.Message });
            }
        }

        [HttpGet("buscar-pos/{codigoBarras}")]
        public async Task<IActionResult> BuscarProductoPOS(
            string codigoBarras,
            [FromQuery] decimal tasaDelDia,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "FacturacionCaja", "AlmacenCompras");
            // 1. Buscamos la unidad que coincida con el código de barras
            // Incluimos el Producto maestro para tener la descripción y el StockActual
            var unidad = await _context.ProductosUnidad
                .Include(u => u.Producto)
                .FirstOrDefaultAsync(u => u.CodigoBarras == codigoBarras && u.Producto.EmpresaId == empresaId);

            if (unidad == null)
                return NotFound(new { message = "Producto no encontrado con ese código de barras." });

            var producto = unidad.Producto;

            // 2. Buscamos TODAS las presentaciones de ese mismo producto 
            // Para que el cajero pueda elegir (Caja, Detal, etc.)
            var todasLasUnidades = await _context.ProductosUnidad
                .Where(u => u.CodigoProd == producto.CodigoProd && u.Producto.EmpresaId == empresaId)
                .ToListAsync();

            // 3. Construimos la respuesta con los precios calculados en VES
            var respuesta = new
            {
                CodigoProd = producto.CodigoProd,
                Descripcion = producto.Descripcion,
                StockActual = producto.StockActual,
                TasaIVA = producto.IdTasaIVA == 2 ? 16.0m : 0m, // Ajustar según tu lógica de IVA
                PresentacionSugeridaId = unidad.IdProductoUnidad, // La que escaneó
                OpcionesUnidad = todasLasUnidades.Select(u => new
                {
                    u.IdProductoUnidad,
                    u.NombreUnidad,
                    u.CantidadEquivalente,
                    PrecioUSD = u.PrecioMonedaBase ?? 0m,
                    PrecioVES = Math.Round((u.PrecioMonedaBase ?? 0m) * tasaDelDia, 2)
                })
            };

            return Ok(respuesta);
        }

        [HttpPut("ActualizarPreciosMasivo")]
        public async Task<IActionResult> ActualizarPreciosMasivo(
            [FromBody] List<ActualizarPrecioDTO> preciosDto,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "AlmacenCompras");

            // 1. Validación de entrada
            if (preciosDto == null || !preciosDto.Any())
            {
                return BadRequest(new { message = "El servidor recibió una lista vacía o nula." });
            }

            // 2. Obtener tasa para sincronizar Bolívares (VES)
            var tasaObj = await _context.TasaDeCambio
                .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                    && (t.EmpresaId == empresaId || t.EmpresaId == null))
                .OrderByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.FechaVigencia)
                .FirstOrDefaultAsync();

            decimal valorTasa = tasaObj?.Tasa ?? 1.0m;

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                foreach (var item in preciosDto)
                {
                    var unidad = await _context.ProductosUnidad
                        .Include(u => u.Producto)
                        .FirstOrDefaultAsync(u => u.IdProductoUnidad == item.IdProductoUnidad
                            && u.Producto.EmpresaId == empresaId);

                    if (unidad != null)
                    {
                        // A. Actualización de Precios en Dólares (Moneda Base @ 4 decimales internos)
                        unidad.PrecioMonedaBase = Math.Round(item.Precio1, 4, MidpointRounding.AwayFromZero);
                        unidad.Precio2MonedaBase = Math.Round(item.Precio2, 4, MidpointRounding.AwayFromZero);
                        unidad.Precio3MonedaBase = Math.Round(item.Precio3, 4, MidpointRounding.AwayFromZero);

                        // B. Sincronización con Bolívares (Moneda Extranjera @ 2 decimales)
                        unidad.PrecioMonedaExt = Math.Round((unidad.PrecioMonedaBase ?? 0m) * valorTasa, 2);
                        unidad.Precio2MonedaExt = Math.Round((unidad.Precio2MonedaBase ?? 0m) * valorTasa, 2);
                        unidad.Precio3MonedaExt = Math.Round((unidad.Precio3MonedaBase ?? 0m) * valorTasa, 2);

                        // C. Sincronizar con el Costo del Producto Maestro (Importante para reportes de utilidad)
                        var maestro = unidad.Producto;
                        if (maestro != null)
                        {
                            unidad.CostoUnitarioMonedaBase = maestro.CostoUnitarioBase;
                            unidad.CostoUnitarioMonedaExt = Math.Round(maestro.CostoUnitarioBase * valorTasa, 4);
                        }

                        // Notificar a Entity Framework el cambio
                        _context.Entry(unidad).State = EntityState.Modified;
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new { message = $"Se actualizaron {preciosDto.Count} presentaciones exitosamente." });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                // Mantenemos el detalle del error por si falla algo en la base de datos (como un Trigger o un Constraint)
                string detalleError = ex.Message + (ex.InnerException != null ? " -> " + ex.InnerException.Message : "");
                return StatusCode(500, new { message = "Error al guardar precios", detail = detalleError });
            }
        }
        
        // GET: api/Productos/stock-critico
        [HttpGet("stock-critico")]
        public async Task<ActionResult> GetStockCritico([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
            // Buscamos productos donde el stock actual sea igual o menor al mínimo
            // Excluimos servicios si tienes (ej. productos que no manejan stock)
            var productosCriticos = await _context.Productos
                .Where(p => p.EmpresaId == empresaId && p.StockActual <= p.StockMinimo)
                .Select(p => new {
                    p.CodigoProd,
                    p.Descripcion,
                    p.StockActual,
                    p.StockMinimo,
                    Estado = p.StockActual <= 0 ? "Agotado" : "Bajo Stock",
                    Faltante = p.StockMinimo - p.StockActual
                })
                .OrderBy(p => p.StockActual)
                .ToListAsync();

            return Ok(productosCriticos);
        }

        [HttpGet("TasasIVA")] // La URL será /api/Productos/TasasIVA
        public async Task<ActionResult> GetTasasIVA()
        {
            var tasas = await _context.TasasIVA.ToListAsync();
            return Ok(tasas);
        }
        
        [HttpGet("buscar")]
        public async Task<IActionResult> Buscar(
            [FromQuery] string termino,
            [FromQuery] decimal tasaDelDia,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras", "FacturacionCaja");
            if (string.IsNullOrWhiteSpace(termino)) return BadRequest("El término de búsqueda está vacío.");

            try
            {
                // Unificamos la lógica: traemos la unidad, el producto maestro y la tasa de IVA
                var resultados = await _context.ProductosUnidad
                    .Include(u => u.Producto)
                        .ThenInclude(p => p.TasaIVA)
                    .Where(u => u.Producto.EmpresaId == empresaId &&
                                (u.Producto.Descripcion.Contains(termino) || 
                                u.NombreUnidad.Contains(termino) || 
                                u.CodigoBarras == termino ||
                                u.CodigoProd.Contains(termino)))
                    .Take(20)
                    .ToListAsync();

                if (!resultados.Any())
                    return NotFound(new { message = "No se encontraron productos." });

                var respuesta = resultados.Select(u => new
                {
                    idProductoUnidad = u.IdProductoUnidad,
                    codigoProd = u.CodigoProd,
                    // Descripción amigable: "Arroz 1kg (Bulto)"
                    descripcion = $"{u.Producto.Descripcion} ({u.NombreUnidad})",
                    unidad = u.NombreUnidad,
                    precioMonedaBase = u.PrecioMonedaBase ?? 0m,
                    // Calculamos precio en Bolívares al vuelo usando la tasa enviada desde el frontend
                    precioVES = Math.Round((u.PrecioMonedaBase ?? 0m) * tasaDelDia, 2),
                    stockActual = u.Producto.StockActual,
                    // Datos de IVA cruciales para el carrito
                    porcentajeIva = u.Producto.TasaIVA != null ? u.Producto.TasaIVA.Porcentaje : 0,
                    esExento = u.Producto.TasaIVA != null && u.Producto.TasaIVA.Porcentaje == 0,
                    codigoBarras = u.CodigoBarras ?? "S/C",
                    // Identificamos si es un producto pesado (Kilos=3, Gramos=4 según lógica previa)
                    esPeso = u.IdUnidad == 3 || u.IdUnidad == 4 
                });

                return Ok(respuesta);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { message = "Error en la búsqueda", detail = ex.Message });
            }
        }

        [HttpPost("unidades-legacy")]
        public async Task<ActionResult<UnidadMedida>> PostUnidad(
            UnidadMedida unidad,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa");
            _context.UnidadesMedida.Add(unidad);
            await _context.SaveChangesAsync();
            return Ok(unidad);
        }

        [HttpPut("ActualizarProductoCompleto")]
        public async Task<IActionResult> ActualizarProductoCompleto([FromBody] ActualizarProductoCompletoDto dto)
        {
            // 1. Evitar que el servidor explote si el DTO llega mal
            if (dto == null) return BadRequest(new { message = "Los datos enviados son inválidos o están incompletos." });
            if (dto.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "AlmacenCompras");

            try
            {
                var producto = await _context.Productos
                    .Include(p => p.UnidadesDeVenta)
                    .FirstOrDefaultAsync(p => p.CodigoProd == dto.CodigoProd && p.EmpresaId == dto.EmpresaId);

                if (producto == null) return NotFound(new { message = $"Producto {dto.CodigoProd} no encontrado." });

                // 2. Actualización de campos maestros
                producto.Descripcion = dto.Descripcion ?? producto.Descripcion;
                producto.IdCategoria = dto.IdCategoria;
                if (dto.IdTasaIVA > 0)
                    producto.IdTasaIVA = dto.IdTasaIVA;
                producto.TipoArt = dto.TipoArt ?? "Bien";
                producto.StockMinimo = dto.StockMinimo;
                producto.CodigoBarras = string.IsNullOrWhiteSpace(dto.CodigoBarras) ? null : dto.CodigoBarras.Trim();
                if (dto.CostoUnitarioBase.HasValue && dto.CostoUnitarioBase.Value >= 0m)
                    producto.CostoUnitarioBase = Math.Round(dto.CostoUnitarioBase.Value, 4);
                if (dto.ManejaImpuestoLicor.HasValue)
                    producto.ManejaImpuestoLicor = dto.ManejaImpuestoLicor;
                if (dto.ImpuestoLicorPorcentaje.HasValue)
                    producto.ImpuestoLicorPorcentaje = dto.ImpuestoLicorPorcentaje;
                producto.PermiteDesglose = dto.PermiteDesglose;

                var naturaleza = NormalizarNaturaleza(dto.NaturalezaItem ?? dto.TipoArt);
                if (naturaleza == null)
                    return BadRequest(new { message = "NaturalezaItem no válida." });

                if (!await _context.Categorias.AnyAsync(c =>
                        c.IdCategoria == dto.IdCategoria && c.EmpresaId == producto.EmpresaId))
                    return BadRequest(new { message = "La categoría no pertenece a la empresa activa." });
                producto.NaturalezaItem = naturaleza;
                producto.ControlaInventario = naturaleza == "PRODUCTO";
                producto.EsServicio = naturaleza != "PRODUCTO";
                producto.ConceptoOperacionalId = dto.ConceptoOperacionalId;
                if (dto.ConceptoOperacionalId.HasValue || naturaleza == "HONORARIO")
                {
                    var errorConceptoAct = await ValidarConceptoPorNaturalezaAsync(producto.EmpresaId, naturaleza, dto.ConceptoOperacionalId);
                    if (errorConceptoAct != null)
                        return BadRequest(new { message = errorConceptoAct });
                }
                producto.CostoServicioBase = dto.CostoServicioBase;
                producto.PorcentajeMargenDefecto = dto.PorcentajeMargenDefecto;

                if (!string.IsNullOrWhiteSpace(dto.CategoriaFiscalClinica)
                    && !ClasificacionFiscalClinicaHelper.EsCategoriaValida(dto.CategoriaFiscalClinica))
                {
                    return BadRequest(new { message = "CategoriaFiscalClinica no válida." });
                }

                var tasaPctAct = await _context.TasasIVA
                    .AsNoTracking()
                    .Where(t => t.IdTasaIVA == producto.IdTasaIVA)
                    .Select(t => t.Porcentaje)
                    .FirstOrDefaultAsync();
                var (catFiscalAct, esDescartableAct) = ClasificacionFiscalClinicaHelper.Resolver(
                    dto.CategoriaFiscalClinica ?? producto.CategoriaFiscalClinica,
                    dto.EsInsumoDescartable ?? producto.EsInsumoDescartable,
                    naturaleza,
                    tasaPctAct,
                    naturaleza != "PRODUCTO");
                producto.CategoriaFiscalClinica = catFiscalAct;
                producto.EsInsumoDescartable = esDescartableAct;
                producto.SujetoRetencionIslr = dto.SujetoRetencionIslr;

                var (errorLicAct, descCortaAct, capAct, uCapAct, gradosAct, origenAct) = NormalizarCamposComercialYLicores(dto);
                if (errorLicAct != null)
                    return BadRequest(new { message = errorLicAct });

                producto.DescripcionCorta = descCortaAct;
                producto.CapacidadLitros = capAct;
                producto.UnidadCapacidad = uCapAct;
                producto.GradosAlcohol = gradosAct;
                producto.OrigenEspecie = origenAct;

                _context.Entry(producto).State = EntityState.Modified;

                // 3. Tasa para precios
                var tasaActual = await ObtenerTasaVigenteAsync(producto.EmpresaId);

                // 4. Unidades (Agregar, actualizar y eliminar)
                var errorUnidad = SincronizarUnidadesProducto(producto, dto.Unidades, tasaActual, esCreacion: false);
                if (errorUnidad != null)
                    return BadRequest(new { message = errorUnidad });

                await _context.SaveChangesAsync();
                return Ok(new { message = "✅ Producto actualizado correctamente." });
            }
            catch (Exception ex)
            {
                var detalle = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
                return BadRequest(new { message = "Error interno: " + detalle });
            }
        }

        private static void AplicarClasificacionFiscalPorDefecto(Producto p)
        {
            var heredaDescartable = (p.Categoria?.EsInsumoDescartable ?? false)
                || string.Equals(p.Categoria?.ModoImpresionFiscal, "INTEGRADO_A_SERVICIO", StringComparison.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(p.CategoriaFiscalClinica))
            {
                if (heredaDescartable)
                    p.EsInsumoDescartable = true;
                return;
            }

            var pctIva = p.TasaIVA?.Porcentaje ?? 0m;
            var (cat, desc) = ClasificacionFiscalClinicaHelper.Resolver(
                p.CategoriaFiscalClinica,
                p.EsInsumoDescartable || heredaDescartable,
                p.NaturalezaItem,
                pctIva,
                p.EsServicio);
            p.CategoriaFiscalClinica = cat;
            p.EsInsumoDescartable = desc;
        }

        private async Task<string?> ValidarConceptoPorNaturalezaAsync(int empresaId, string naturaleza, int? conceptoOperacionalId)
        {
            if (!conceptoOperacionalId.HasValue || conceptoOperacionalId.Value <= 0)
            {
                return naturaleza == "HONORARIO"
                    ? "Los honorarios médicos (cuenta de terceros Art. 10 LIVA) deben vincularse a un concepto operacional de pasivo (2.1.1.1.08), no a una cuenta de ingresos propios."
                    : "ConceptoOperacionalId es obligatorio.";
            }

            var concepto = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == conceptoOperacionalId.Value && c.EmpresaId == empresaId);
            if (concepto == null)
                return "El concepto contable seleccionado no pertenece a la empresa activa.";

            var cta = (concepto.CuentaContable ?? string.Empty).Trim();
            var esCuentaPasivoTerceros = cta.StartsWith("2.1", StringComparison.OrdinalIgnoreCase)
                || cta.StartsWith("21", StringComparison.OrdinalIgnoreCase);

            if (naturaleza == "HONORARIO" && !esCuentaPasivoTerceros)
            {
                return "Los honorarios médicos (cuenta de terceros Art. 10 LIVA) deben vincularse a un concepto operacional de pasivo (2.1.1.1.08), no a una cuenta de ingresos propios.";
            }

            if (naturaleza != "HONORARIO" && esCuentaPasivoTerceros)
            {
                return "Solo los ítems con naturaleza 'Honorario Médico' pueden vincularse a una cuenta de pasivo por cuenta de terceros (2.1.*). Seleccione una cuenta de ingresos (4.1.*).";
            }

            return null;
        }

        private static string? NormalizarNaturaleza(string? raw)
        {
            var naturaleza = (raw ?? "PRODUCTO").Trim().ToUpperInvariant();
            if (naturaleza == "BIEN") naturaleza = "PRODUCTO";
            return new[] { "PRODUCTO", "SERVICIO", "HONORARIO", "HOSPEDAJE", "COMIDA" }.Contains(naturaleza)
                ? naturaleza
                : null;
        }

        private async Task<decimal> ObtenerTasaVigenteAsync(int empresaId)
        {
            return await _context.TasaDeCambio
                .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                    && (t.EmpresaId == empresaId || t.EmpresaId == null))
                .OrderByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.FechaVigencia)
                .Select(t => (decimal?)t.Tasa)
                .FirstOrDefaultAsync() ?? 1.0m;
        }

        private string? SincronizarUnidadesProducto(
            Producto producto,
            List<UnidadPrecioDto>? unidadesDto,
            decimal tasaActual,
            bool esCreacion)
        {
            if (unidadesDto == null) return null;

            if (!esCreacion)
            {
                var idsDto = unidadesDto.Select(u => u.IdProductoUnidad).ToList();
                var unidadesAEliminar = producto.UnidadesDeVenta
                    .Where(u => !idsDto.Contains(u.IdProductoUnidad))
                    .ToList();
                if (unidadesAEliminar.Any())
                    _context.ProductosUnidad.RemoveRange(unidadesAEliminar);
            }

            foreach (var uDto in unidadesDto)
            {
                if (uDto.IdUnidad <= 0)
                    return $"Error: La unidad '{uDto.NombreUnidad}' no tiene un tipo de unidad (IdUnidad) válido seleccionado.";

                var p1 = Math.Round(uDto.Precio1, 4, MidpointRounding.AwayFromZero);
                var p2 = uDto.Precio2.HasValue ? Math.Round(uDto.Precio2.Value, 4, MidpointRounding.AwayFromZero) : (decimal?)null;
                var p3 = uDto.Precio3.HasValue ? Math.Round(uDto.Precio3.Value, 4, MidpointRounding.AwayFromZero) : (decimal?)null;
                var costoExt = Math.Round(producto.CostoUnitarioBase * tasaActual, 4);
                var codigoBarrasUnidad = string.IsNullOrWhiteSpace(uDto.CodigoBarras) ? null : uDto.CodigoBarras.Trim();

                var unidad = !esCreacion && uDto.IdProductoUnidad > 0
                    ? producto.UnidadesDeVenta.FirstOrDefault(u => u.IdProductoUnidad == uDto.IdProductoUnidad)
                    : null;

                if (unidad != null)
                {
                    unidad.PrecioMonedaBase = p1;
                    unidad.Precio2MonedaBase = p2;
                    unidad.Precio3MonedaBase = p3;
                    unidad.PrecioMonedaExt = Math.Round(p1 * tasaActual, 2);
                    unidad.Precio2MonedaExt = Math.Round((p2 ?? 0m) * tasaActual, 2);
                    unidad.Precio3MonedaExt = Math.Round((p3 ?? 0m) * tasaActual, 2);
                    unidad.CostoUnitarioMonedaBase = producto.CostoUnitarioBase;
                    unidad.CostoUnitarioMonedaExt = costoExt;
                    unidad.IdUnidad = uDto.IdUnidad;
                    unidad.NombreUnidad = uDto.NombreUnidad;
                    unidad.CodigoBarras = codigoBarrasUnidad;
                    unidad.CantidadEquivalente = uDto.CantidadEquivalente;
                    _context.Entry(unidad).State = EntityState.Modified;
                }
                else
                {
                    var nuevaUnidad = new ProductosUnidad
                    {
                        CodigoProd = producto.CodigoProd,
                        Producto = producto,
                        IdUnidad = uDto.IdUnidad,
                        NombreUnidad = uDto.NombreUnidad,
                        CantidadEquivalente = uDto.CantidadEquivalente > 0 ? uDto.CantidadEquivalente : 1m,
                        CodigoBarras = codigoBarrasUnidad,
                        CostoUnitarioMonedaBase = producto.CostoUnitarioBase,
                        CostoUnitarioMonedaExt = costoExt,
                        PrecioMonedaBase = p1,
                        Precio2MonedaBase = p2,
                        Precio3MonedaBase = p3,
                        PrecioMonedaExt = Math.Round(p1 * tasaActual, 2),
                        Precio2MonedaExt = Math.Round((p2 ?? 0m) * tasaActual, 2),
                        Precio3MonedaExt = Math.Round((p3 ?? 0m) * tasaActual, 2)
                    };
                    _context.ProductosUnidad.Add(nuevaUnidad);
                }
            }

            return null;
        }

        [HttpPost("importar-csv")]
        public async Task<IActionResult> ImportarCsv(
            [FromQuery] int empresaId,
            [FromQuery] bool dryRun = true,
            [FromQuery] string modo = "UPSERT",
            [FromQuery] bool autoCrearCategorias = true,
            [FromQuery] bool autoCrearUnidades = true,
            [FromQuery] int? conceptoVentaDefectoId = null,
            [FromQuery] string? prefijoCodigo = null,
            [FromQuery] bool preciosIncluyenIva = false)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "AlmacenCompras");

            string csvTexto = string.Empty;
            if (Request != null && Request.HasFormContentType)
            {
                var form = await Request.ReadFormAsync();
                var file = form.Files.FirstOrDefault();
                if (file != null && file.Length > 0)
                {
                    using var sr = new System.IO.StreamReader(file.OpenReadStream());
                    csvTexto = await sr.ReadToEndAsync();
                }
                else if (form.TryGetValue("csvTexto", out var txtForm))
                {
                    csvTexto = txtForm.ToString();
                }

                if (form.TryGetValue("dryRun", out var dr) && bool.TryParse(dr, out var bDr)) dryRun = bDr;
                if (form.TryGetValue("modo", out var md) && !string.IsNullOrWhiteSpace(md)) modo = md.ToString();
                if (form.TryGetValue("autoCrearCategorias", out var ac) && bool.TryParse(ac, out var bAc)) autoCrearCategorias = bAc;
                if (form.TryGetValue("autoCrearUnidades", out var au) && bool.TryParse(au, out var bAu)) autoCrearUnidades = bAu;
                if (form.TryGetValue("conceptoVentaDefectoId", out var cv) && int.TryParse(cv, out var iCv)) conceptoVentaDefectoId = iCv;
                if (form.TryGetValue("prefijoCodigo", out var pf)) prefijoCodigo = pf.ToString();
                if (form.TryGetValue("preciosIncluyenIva", out var pi) && bool.TryParse(pi, out var bPi)) preciosIncluyenIva = bPi;
            }
            else if (Request != null && (Request.HasJsonContentType() || (Request.ContentLength ?? 0) > 0))
            {
                try
                {
                    var bodyDto = await Request.ReadFromJsonAsync<ImportarProductosCsvBodyDto>();
                    if (bodyDto != null)
                    {
                        csvTexto = bodyDto.CsvTexto ?? string.Empty;
                        if (bodyDto.EmpresaId > 0) empresaId = bodyDto.EmpresaId;
                        if (bodyDto.DryRun.HasValue) dryRun = bodyDto.DryRun.Value;
                        if (!string.IsNullOrWhiteSpace(bodyDto.Modo)) modo = bodyDto.Modo!;
                        if (bodyDto.AutoCrearCategorias.HasValue) autoCrearCategorias = bodyDto.AutoCrearCategorias.Value;
                        if (bodyDto.AutoCrearUnidades.HasValue) autoCrearUnidades = bodyDto.AutoCrearUnidades.Value;
                        if (bodyDto.ConceptoVentaDefectoId.HasValue) conceptoVentaDefectoId = bodyDto.ConceptoVentaDefectoId;
                        if (bodyDto.PrefijoCodigo != null) prefijoCodigo = bodyDto.PrefijoCodigo;
                        if (bodyDto.PreciosIncluyenIva.HasValue) preciosIncluyenIva = bodyDto.PreciosIncluyenIva.Value;
                    }
                }
                catch
                {
                    return BadRequest(new { message = "Cuerpo JSON inválido en importar-csv." });
                }
            }

            var resultado = await ProductoImportacionService.ProcesarAsync(_context, new ImportarProductosCsvOpciones
            {
                EmpresaId = empresaId,
                CsvTexto = csvTexto,
                DryRun = dryRun,
                Modo = modo,
                AutoCrearCategorias = autoCrearCategorias,
                AutoCrearUnidades = autoCrearUnidades,
                ConceptoVentaDefectoId = conceptoVentaDefectoId,
                PrefijoCodigo = prefijoCodigo,
                PreciosIncluyenIva = preciosIncluyenIva
            });

            if (!dryRun && !resultado.Valido)
                return BadRequest(resultado);

            return Ok(resultado);
        }

        private static (string? Error, string? DescripcionCorta, decimal? CapacidadLitros, string? UnidadCapacidad, decimal? GradosAlcohol, string? OrigenEspecie)
            NormalizarCamposComercialYLicores(ActualizarProductoCompletoDto dto)
        {
            string? descCorta = string.IsNullOrWhiteSpace(dto.DescripcionCorta) ? null : dto.DescripcionCorta.Trim();
            if (descCorta != null && descCorta.Length > 36)
                return ("DescripcionCorta no puede exceder 36 caracteres.", null, null, null, null, null);

            if (dto.CapacidadLitros.HasValue && dto.CapacidadLitros.Value < 0m)
                return ("CapacidadLitros no puede ser negativa.", null, null, null, null, null);
            decimal? cap = dto.CapacidadLitros.HasValue ? Math.Round(dto.CapacidadLitros.Value, 4) : null;

            string? uCap = string.IsNullOrWhiteSpace(dto.UnidadCapacidad) ? null : dto.UnidadCapacidad.Trim().ToUpperInvariant();
            if (uCap != null && uCap.Length > 10) uCap = uCap[..10];

            if (dto.GradosAlcohol.HasValue && (dto.GradosAlcohol.Value < 0m || dto.GradosAlcohol.Value > 100m))
                return ("GradosAlcohol debe estar entre 0 y 100.", null, null, null, null, null);
            decimal? grados = dto.GradosAlcohol.HasValue ? Math.Round(dto.GradosAlcohol.Value, 2) : null;

            string? origen = null;
            if (!string.IsNullOrWhiteSpace(dto.OrigenEspecie))
            {
                origen = dto.OrigenEspecie.Trim().ToUpperInvariant();
                if (origen is not ("NACIONAL" or "IMPORTADO"))
                    return ("OrigenEspecie debe ser NACIONAL o IMPORTADO.", null, null, null, null, null);
            }

            return (null, descCorta, cap, uCap, grados, origen);
        }

        // DTO Ampliado para coincidir con el frontend
        public class ActualizarProductoCompletoDto
        {
            public string CodigoProd { get; set; }
            public string Descripcion { get; set; }
            public string TipoArt { get; set; }
            public int IdCategoria { get; set; }
            public int IdTasaIVA { get; set; }
            public int? CodigoProv { get; set; }
            public decimal? CostoUnitarioBase { get; set; }
            public decimal StockMinimo { get; set; }
            public string CodigoBarras { get; set; }
            public bool? ManejaImpuestoLicor { get; set; }
            public decimal? ImpuestoLicorPorcentaje { get; set; }
            public bool PermiteDesglose { get; set; }
            public List<UnidadPrecioDto> Unidades { get; set; }

            public int EmpresaId { get; set; }
            public string NaturalezaItem { get; set; }
            public int? ConceptoOperacionalId { get; set; }
            public decimal CostoServicioBase { get; set; }
            public decimal PorcentajeMargenDefecto { get; set; }
            public string? CategoriaFiscalClinica { get; set; }
            public bool? EsInsumoDescartable { get; set; }
            public bool? SujetoRetencionIslr { get; set; }
            public string? DescripcionCorta { get; set; }
            public decimal? CapacidadLitros { get; set; }
            public string? UnidadCapacidad { get; set; }
            public decimal? GradosAlcohol { get; set; }
            public string? OrigenEspecie { get; set; }
        }

        public class ImportarProductosCsvBodyDto
        {
            public int EmpresaId { get; set; }
            public string? CsvTexto { get; set; }
            public bool? DryRun { get; set; }
            public string? Modo { get; set; }
            public bool? AutoCrearCategorias { get; set; }
            public bool? AutoCrearUnidades { get; set; }
            public int? ConceptoVentaDefectoId { get; set; }
            public string? PrefijoCodigo { get; set; }
            public bool? PreciosIncluyenIva { get; set; }
        }

        public class UnidadPrecioDto
        {
            public int IdProductoUnidad { get; set; }
            public int IdUnidad { get; set; } 
            public string NombreUnidad { get; set; }
            public decimal CantidadEquivalente { get; set; }
            public decimal Precio1 { get; set; }
            public decimal? Precio2 { get; set; }
            public decimal? Precio3 { get; set; }
            public string CodigoBarras { get; set; }
        }
        
        
    }
    public class ActualizarPrecioDTO
    {
        public int IdProductoUnidad { get; set; } // DEBE ser int
        public decimal Precio1 { get; set; }      // DEBE ser decimal
        public decimal Precio2 { get; set; }      // DEBE ser decimal
        public decimal Precio3 { get; set; }      // DEBE ser decimal
    }
}