using Tyted.API.Data;
using Tyted.API.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Tyted.API.Helpers;
using Tyted.API.Models.DTOs;
using Tyted.API.Services.ImprentaDigital;

namespace Tyted.API.Services
{
    public class VentaService
    {
        private readonly TytedContext _context;
        private readonly CorrelativoService _correlativoService; // Agregado
        private readonly MotorAsientosAutomaticos _motor;
        private readonly BancosService? _bancos;
        private readonly ImprentaDigitalService? _imprentaService;
        private readonly IConfiguration? _config;

        public VentaService(
            TytedContext context,
            CorrelativoService correlativoService,
            MotorAsientosAutomaticos motor,
            BancosService? bancos = null,
            ImprentaDigitalService? imprentaService = null,
            IConfiguration? config = null)
        {
            _context = context;
            _correlativoService = correlativoService;
            _motor = motor;
            _bancos = bancos;
            _imprentaService = imprentaService;
            _config = config;
        }

        public Task<Cliente> ObtenerOAsegurarClienteEventualAsync(int empresaId, CancellationToken ct = default)
            => ClienteEventualHelper.ObtenerOAsegurarClienteEventualAsync(_context, empresaId, ct);

        public async Task<Venta> RegistrarVentaAsync(Venta venta, int usuarioId = 1)
        {
            if (venta.FechaVenta == default)
                venta.FechaVenta = DateHelper.GetVenezuelaTime();
            venta.TipoMoneda = "USD";

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (venta.Detalles == null || !venta.Detalles.Any())
                    throw new InvalidOperationException("No hay artículos en la venta.");

                var empresa = await _context.Empresa
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == venta.EmpresaId);
                var esEmpresaClinica = string.Equals(empresa?.TipoPerfil?.Trim(), "ERP_CLINICA", StringComparison.OrdinalIgnoreCase);
                var esEmpresaComercial = string.Equals(empresa?.TipoPerfil?.Trim(), "ERP_COMERCIAL", StringComparison.OrdinalIgnoreCase);
                var permitirSinStock = (empresa?.PermitirFacturarSinStock ?? false) && esEmpresaComercial;

                string? supervisorTokenVerificado = null;
                var tokenPrecioValido = esEmpresaComercial && venta.ValidarPreciosPos
                    && AutorizacionPrecioPosHelper.ValidarToken(venta.AutorizacionPrecioToken, venta.EmpresaId, out supervisorTokenVerificado, _config);

                var formatoInicial = !string.IsNullOrWhiteSpace(venta.FormatoEmision)
                    ? venta.FormatoEmision.Trim().ToUpperInvariant()
                    : (!string.IsNullOrWhiteSpace(empresa?.FormatoEmision) ? empresa.FormatoEmision.Trim().ToUpperInvariant() : "FORMA_LIBRE");
                var contieneTercerosInicial = venta.ContieneTerceros || venta.Detalles.Any(d => d.EsCuentaDeTerceros);
                if (contieneTercerosInicial && formatoInicial == "MAQUINA_FISCAL")
                    formatoInicial = "FORMA_LIBRE";

                Cliente? clienteVenta;
                if (venta.ClienteId <= 0)
                {
                    if (string.Equals(formatoInicial, "DIGITAL", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("En Facturación Digital no se permite emitir a 'CLIENTE EVENTUAL (V-00000000-0)'. Seleccione o registre un cliente con Cédula o RIF real.");
                    if (venta.EsCredito || venta.EsVentaMixta || venta.EsVentaCashea)
                        throw new InvalidOperationException("No se permiten ventas a crédito, mixtas o Cashea para el CLIENTE EVENTUAL. Seleccione un cliente registrado.");

                    clienteVenta = await ObtenerOAsegurarClienteEventualAsync(venta.EmpresaId);
                    venta.ClienteId = clienteVenta.Id;
                }
                else
                {
                    clienteVenta = await _context.Clientes
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.Id == venta.ClienteId && c.EmpresaId == venta.EmpresaId);
                    if (clienteVenta == null)
                        throw new InvalidOperationException("El cliente fiscal seleccionado no es válido para esta empresa.");

                    if ((venta.EsCredito || venta.EsVentaMixta || venta.EsVentaCashea)
                        && IdentificacionFiscalHelper.EsClienteEventual(clienteVenta.Rif, clienteVenta.Nombre))
                    {
                        throw new InvalidOperationException("No se permiten ventas a crédito, mixtas o Cashea para el CLIENTE EVENTUAL. Seleccione un cliente registrado.");
                    }
                }

                if (formatoInicial == "TICKET_NO_FISCAL")
                {
                    venta.FormatoEmision = "TICKET_NO_FISCAL";
                    venta.EsDocumentoFiscal = false;
                    venta.NumeroFactura = await _correlativoService.GenerarSiguienteNumeroNoFiscal(venta.EmpresaId);
                    venta.NumeroControl = null;
                    venta.SerialMaquinaFiscal = null;
                    venta.NumeroReporteZ = null;
                    venta.EstadoFiscal = "NO_FISCAL";
                    venta.EstadoTimbradoDigital = "NO_APLICA";
                }
                else if (formatoInicial == "MAQUINA_FISCAL")
                {
                    venta.EsDocumentoFiscal = true;
                    venta.EstadoFiscal = "EMITIDA";
                    var serialMaq = !string.IsNullOrWhiteSpace(venta.SerialMaquinaFiscal)
                        ? venta.SerialMaquinaFiscal.Trim().ToUpperInvariant()
                        : empresa?.SerialMaquinaFiscal?.Trim().ToUpperInvariant();

                    var numFiscal = !string.IsNullOrWhiteSpace(venta.NumeroFacturaFiscal)
                        ? venta.NumeroFacturaFiscal.Trim()
                        : (!string.IsNullOrWhiteSpace(venta.NumeroFactura) ? venta.NumeroFactura.Trim() : null);

                    venta.NumeroFactura = !string.IsNullOrWhiteSpace(numFiscal)
                        ? numFiscal
                        : await _correlativoService.GenerarSiguienteNumeroVenta(venta.EmpresaId, "POS");
                    venta.SerialMaquinaFiscal = serialMaq;
                    venta.NumeroControl = null;

                    if (!string.IsNullOrWhiteSpace(serialMaq))
                    {
                        var dupMaq = await _context.Ventas
                            .AsNoTracking()
                            .AnyAsync(v => v.EmpresaId == venta.EmpresaId
                                && v.SerialMaquinaFiscal == serialMaq
                                && (v.TipoDocumento == "FAC" || string.IsNullOrEmpty(v.TipoDocumento))
                                && v.NumeroFactura == venta.NumeroFactura);
                        if (dupMaq)
                            throw new InvalidOperationException($"La factura fiscal #{venta.NumeroFactura} del serial {serialMaq} ya fue registrada en esta empresa.");
                    }
                }
                else
                {
                    venta.EsDocumentoFiscal = true;
                    venta.EstadoFiscal = "EMITIDA";
                    venta.NumeroFactura = await _correlativoService.GenerarSiguienteNumeroVenta(venta.EmpresaId, "POS");
                }

                // --- RE-FACTURACIÓN VINCULADA A NC CON DEVOLUCIÓN A CAJA + POLÍTICA DE TASA ---
                venta.UsaTasaHistoricaOrigen = venta.UsaTasaHistoricaOrigen || venta.UsarTasaHistoricaOrigen;
                Venta? ncReemplazoOrigen = null;
                if (venta.NotaCreditoReemplazoId.HasValue && venta.NotaCreditoReemplazoId.Value > 0)
                {
                    ncReemplazoOrigen = await _context.Ventas
                        .AsNoTracking()
                        .Include(n => n.FacturaOrigen)
                        .FirstOrDefaultAsync(n => n.VentaId == venta.NotaCreditoReemplazoId.Value && n.EmpresaId == venta.EmpresaId);
                    if (ncReemplazoOrigen == null
                        || !string.Equals(ncReemplazoOrigen.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)
                        || ncReemplazoOrigen.IsAnulada
                        || !string.Equals(ncReemplazoOrigen.DestinoExcedenteNC, "DEVOLUCION_CAJA_CONTADO", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("La Nota de Crédito de reemplazo no es válida o no generó devolución a caja.");
                    }

                    var yaConsumida = await _context.Ventas
                        .AsNoTracking()
                        .AnyAsync(v => v.EmpresaId == venta.EmpresaId
                            && !v.IsAnulada
                            && v.NotaCreditoReemplazoId == ncReemplazoOrigen.VentaId);
                    if (yaConsumida)
                        throw new InvalidOperationException($"La Nota de Crédito #{ncReemplazoOrigen.NumeroFactura} ya fue consumida por otra re-facturación.");

                    if (venta.UsaTasaHistoricaOrigen)
                    {
                        var fechaHoyVen = (venta.FechaVenta == default ? FechaVenezuelaHelper.AhoraVenezuela() : venta.FechaVenta).Date;
                        var fechaOrigVen = (ncReemplazoOrigen.FacturaOrigen?.FechaVenta ?? ncReemplazoOrigen.FechaVenta).Date;
                        if (fechaHoyVen != fechaOrigVen && string.IsNullOrWhiteSpace(venta.SupervisorAutorizadorTasa))
                        {
                            if (string.IsNullOrWhiteSpace(venta.ClaveSupervisor))
                                throw new InvalidOperationException("Se requiere autorización de supervisor (AdminEmpresa o AdministradorSistema) para aplicar la tasa histórica de un documento de fecha anterior.");

                            var idsSupEmp = await _context.UsuariosEmpresas.AsNoTracking()
                                .Where(ue => ue.EmpresaId == venta.EmpresaId && ue.Activo
                                    && (ue.RolEnEmpresa == "AdminEmpresa" || ue.RolEnEmpresa == "Administrador" || ue.RolEnEmpresa == "AdministradorSistema"))
                                .Select(ue => ue.UsuarioId)
                                .ToListAsync();
                            var cands = await _context.Usuarios.AsNoTracking()
                                .Where(u => u.Activo
                                    && (string.IsNullOrWhiteSpace(venta.UsernameSupervisor) || u.Username == venta.UsernameSupervisor.Trim())
                                    && (u.Rol == "AdministradorSistema" || idsSupEmp.Contains(u.Id)))
                                .ToListAsync();
                            var autorizador = cands.FirstOrDefault(u =>
                                !string.IsNullOrEmpty(u.PasswordHash) && BCrypt.Net.BCrypt.Verify(venta.ClaveSupervisor, u.PasswordHash))
                                ?? throw new InvalidOperationException("Credenciales de supervisor inválidas para autorizar la tasa histórica.");
                            venta.SupervisorAutorizadorTasa = autorizador.Username;
                        }

                        venta.TasaDeCambio = ncReemplazoOrigen.TasaDeCambio > 0m ? ncReemplazoOrigen.TasaDeCambio : venta.TasaDeCambio;
                        venta.TasaDia = venta.TasaDeCambio;
                    }
                }
                else
                {
                    venta.UsaTasaHistoricaOrigen = false;
                    venta.SupervisorAutorizadorTasa = null;
                }

                var tasasIvaPorcentaje = await _context.TasasIVA
                    .AsNoTracking()
                    .ToDictionaryAsync(t => t.IdTasaIVA, t => t.Porcentaje);
                var categoriasMap = await _context.Categorias
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == venta.EmpresaId)
                    .ToDictionaryAsync(c => c.IdCategoria);

                foreach (var detalle in venta.Detalles)
                {
                    // 1. Limpieza y búsqueda del producto
                    string codigoABuscar = detalle.CodigoProd?.ToString() ?? string.Empty;
                    var producto = await _context.Productos
                        .FirstOrDefaultAsync(p => p.CodigoProd == codigoABuscar && p.EmpresaId == venta.EmpresaId);

                    if (producto == null)
                        throw new InvalidOperationException($"Producto {codigoABuscar} no existe.");

                    // 2. Búsqueda de la unidad y obtención del factor de equivalencia
                    int idUnidadBuscada = Convert.ToInt32(detalle.IdProductoUnidad);
                    var unidad = await _context.ProductosUnidad
                        .FirstOrDefaultAsync(u => u.IdProductoUnidad == idUnidadBuscada
                            && u.CodigoProd == codigoABuscar);

                    if (unidad == null)
                        throw new InvalidOperationException($"Unidad de medida no encontrada para el producto {codigoABuscar}.");

                    // Asignamos el nombre de la unidad al detalle para la factura

                    // Concepto de ingreso del producto (Fase 2): servicio medico o insumo.
                    if (!detalle.ConceptoOperacionalId.HasValue)
                        detalle.ConceptoOperacionalId = producto.ConceptoOperacionalId;
                    detalle.NombreUnidad = unidad.NombreUnidad;

                    // 3. Cálculo de cantidad real basada en la equivalencia
                    // Ejemplo: Si vende 1 Bulto y la equivalencia es 20, cantidadReal = 20
                    decimal factor = unidad.CantidadEquivalente;
                    decimal cantidadRealARestar = detalle.Cantidad * factor;

                    // Las líneas no inventariables no descuentan stock ni generan kardex.
                    if (producto.ControlaInventario)
                    {
                        if (!permitirSinStock && producto.StockActual < cantidadRealARestar)
                            throw new InvalidOperationException($"Stock insuficiente para {producto.Descripcion}. Disponible: {producto.StockActual} (Requerido: {cantidadRealARestar})");

                        producto.StockActual -= cantidadRealARestar;

                        // Descuento FEFO si tiene lotes registrados. Con PermitirFacturarSinStock activo,
                        // consume los lotes disponibles sin lanzar error si no alcanzan y registra el resto sin lote.
                        int? lotePrincipalId = null;
                        string? lotePrincipalNum = null;
                        var lotes = await _context.ProductoLotes
                            .Where(l => l.EmpresaId == venta.EmpresaId
                                && l.CodigoProd == codigoABuscar
                                && l.Activo
                                && l.StockDisponible > 0)
                            .OrderBy(l => l.FechaVencimiento ?? DateTime.MaxValue)
                            .ThenBy(l => l.FechaIngreso)
                            .ToListAsync();

                        if (lotes.Count > 0)
                        {
                            decimal porDescontar = cantidadRealARestar;
                            foreach (var lote in lotes)
                            {
                                if (porDescontar <= 0m) break;
                                var tomar = Math.Min(lote.StockDisponible, porDescontar);
                                lote.StockDisponible -= tomar;
                                porDescontar -= tomar;
                                if (!lotePrincipalId.HasValue)
                                {
                                    lotePrincipalId = lote.Id;
                                    lotePrincipalNum = lote.NumeroLote;
                                }
                            }
                            detalle.ProductoLoteId = lotePrincipalId;
                            detalle.NumeroLote = lotePrincipalNum;
                        }

                        var costoUnitarioSalida = producto.CostoUnitarioBase > 0m ? producto.CostoUnitarioBase : 0m;
                        if (detalle.CostoUnitarioMonedaBase <= 0m)
                            detalle.CostoUnitarioMonedaBase = costoUnitarioSalida;

                        _context.InventarioMovimientos.Add(new InventarioMovimiento
                        {
                            EmpresaId = venta.EmpresaId,
                            CodigoProd = codigoABuscar,
                            Tipo = "SALIDA",
                            Concepto = $"Venta POS - {(venta.EsDocumentoFiscal ? "Factura" : "Ticket No Fiscal")} {venta.NumeroFactura}",
                            Cantidad = cantidadRealARestar,
                            CostoUnitarioUSD = costoUnitarioSalida,
                            Fecha = DateHelper.GetVenezuelaTime(),
                            ProductoLoteId = lotePrincipalId,
                            NumeroLote = lotePrincipalNum
                        });
                    }

                    // 7. CÁLCULOS FINANCIEROS DE LA LÍNEA (Basados en la cantidad facturada y alícuota real 0/8/16/31%)
                    var pctIvaFicha = tasasIvaPorcentaje.TryGetValue(producto.IdTasaIVA, out var pctProd) ? pctProd : 0m;
                    var pctIvaReal = esEmpresaComercial
                        ? pctIvaFicha
                        : (detalle.TasaIVA > 0m ? detalle.TasaIVA : pctIvaFicha);
                    detalle.TasaIVA = pctIvaReal;

                    detalle.PrecioUnitarioMonedaBase = Math.Round(detalle.PrecioUnitarioMonedaBase, 4, MidpointRounding.AwayFromZero);

                    if (esEmpresaComercial && venta.ValidarPreciosPos)
                    {
                        var (nivelValidado, autorizadorValidado) = ValidarPrecioYAutorizacionComercial(
                            producto.Descripcion,
                            unidad,
                            detalle.PrecioUnitarioMonedaBase,
                            detalle.NivelPrecio,
                            venta.UsuarioEsSupervisorPos,
                            venta.Usuario,
                            tokenPrecioValido,
                            supervisorTokenVerificado);
                        detalle.NivelPrecio = nivelValidado;
                        detalle.AutorizadoPorPrecio = autorizadorValidado;
                    }

                    detalle.PrecioUnitarioMonedaExt = Math.Round(detalle.PrecioUnitarioMonedaBase * venta.TasaDeCambio, 2, MidpointRounding.AwayFromZero);
                    detalle.SubtotalLineaMonedaBase = detalle.Cantidad * detalle.PrecioUnitarioMonedaBase;
                    detalle.SubtotalLineaMonedaExt = Math.Round(detalle.PrecioUnitarioMonedaExt * detalle.Cantidad, 2, MidpointRounding.AwayFromZero);

                    decimal factorIva = pctIvaReal > 0m ? pctIvaReal / 100m : 0m;
                    detalle.IvaLineaMonedaExt = Math.Round(detalle.SubtotalLineaMonedaExt * factorIva, 2, MidpointRounding.AwayFromZero);
                    detalle.TotalLineaMonedaExt = detalle.SubtotalLineaMonedaExt + detalle.IvaLineaMonedaExt;
                    detalle.TotalLineaMonedaBase = Math.Round(detalle.SubtotalLineaMonedaBase * (1m + factorIva), 4, MidpointRounding.AwayFromZero);

                    detalle.NaturalezaItem = producto.NaturalezaItem;
                    var snapIn = detalle.DescripcionSnapshot?.Trim();
                    detalle.DescripcionSnapshot = (!string.IsNullOrWhiteSpace(snapIn)
                            && !string.Equals(snapIn, codigoABuscar, StringComparison.OrdinalIgnoreCase))
                        ? snapIn
                        : producto.Descripcion;
                    var pctIvaDet = detalle.TasaIVA > 0m
                        ? detalle.TasaIVA
                        : (tasasIvaPorcentaje.TryGetValue(producto.IdTasaIVA, out var pctCat) ? pctCat : 0m);
                    var esTercerosDet = detalle.EsCuentaDeTerceros
                        || string.Equals(producto.NaturalezaItem, "HONORARIO", StringComparison.OrdinalIgnoreCase);
                    detalle.EsCuentaDeTerceros = esTercerosDet;
                    categoriasMap.TryGetValue(producto.IdCategoria, out var catProdDet);
                    var heredaDescartableCat = (catProdDet?.EsInsumoDescartable ?? false)
                        || string.Equals(catProdDet?.ModoImpresionFiscal, "INTEGRADO_A_SERVICIO", StringComparison.OrdinalIgnoreCase);
                    var (catFiscalDet, esDescDet) = esTercerosDet
                        ? ("HONORARIOS_TERCEROS", false)
                        : ClasificacionFiscalClinicaHelper.Resolver(
                            detalle.CategoriaFiscalClinica ?? producto.CategoriaFiscalClinica,
                            detalle.EsInsumoDescartable || producto.EsInsumoDescartable || heredaDescartableCat,
                            producto.NaturalezaItem,
                            pctIvaDet,
                            producto.EsServicio);
                    detalle.CategoriaFiscalClinica = catFiscalDet;
                    detalle.EsInsumoDescartable = esDescDet;

                    detalle.CostoUnitarioMonedaBase = detalle.NaturalezaItem == "COMIDA"
                        ? detalle.CostoUnitarioMonedaBase
                        : producto.CostoUnitarioBase;

                    if (detalle.NaturalezaItem == "COMIDA" && detalle.CostoUnitarioMonedaBase == 0m)
                        detalle.CostoUnitarioMonedaBase = producto.CostoServicioBase;

                    if (!(esEmpresaComercial && venta.ValidarPreciosPos))
                    {
                        detalle.AutorizadoPorPrecio = string.IsNullOrWhiteSpace(detalle.AutorizadoPorPrecio)
                            ? null
                            : detalle.AutorizadoPorPrecio.Trim();
                        detalle.NivelPrecio = EstadisticasService.ResolverNivelPrecio(
                            detalle.NivelPrecio,
                            detalle.PrecioUnitarioMonedaBase,
                            unidad);
                    }
                }

                // Candado de Accesoriedad Fiscal (Art. 18 num. 3 y Art. 19 num. 5 LIVA):
                // Insumos médico-quirúrgicos descartables exentos (E) solo proceden si son
                // accesorios a un servicio asistencial real o un honorario médico vinculados
                // a un Paciente + Historia Clínica.
                if (esEmpresaClinica)
                {
                    var tieneDescartablesExentos = venta.Detalles.Any(d => d.EsInsumoDescartable && d.TasaIVA <= 0m);
                    if (tieneDescartablesExentos)
                    {
                        var tienePacienteEHistoria = venta.PacienteId.HasValue
                            && venta.PacienteId.Value > 0
                            && !string.IsNullOrWhiteSpace(venta.CedulaHistoria);
                        var tieneServicioAsistencialOHonorario = venta.Detalles.Any(d =>
                            d.EsCuentaDeTerceros
                            || d.CategoriaFiscalClinica == "HONORARIOS_TERCEROS"
                            || d.CategoriaFiscalClinica == "IMG_LAB"
                            || d.CategoriaFiscalClinica == "HOSPEDAJE"
                            || (d.CategoriaFiscalClinica == "ATENCION_CLINICA" && !d.EsInsumoDescartable));

                        if (!tienePacienteEHistoria || !tieneServicioAsistencialOHonorario)
                        {
                            throw new InvalidOperationException(
                                "Los insumos descartables solo pueden facturarse exentos (E) cuando son accesorios a un servicio clínico u honorario vinculado a Historia Clínica. Para venta directa por mostrador deben gravarse al 16% (GRAVADOS_OTROS).");
                        }
                    }
                }

                // --- TOTALES DE CABECERA (Multi-alícuota real 0/8/16/31%) ---
                venta.SubtotalMonedaBase = Math.Round(venta.Detalles.Sum(d => d.SubtotalLineaMonedaBase), 2, MidpointRounding.AwayFromZero);
                venta.TotalMonedaBase = Math.Round(venta.Detalles.Sum(d => d.TotalLineaMonedaBase), 2, MidpointRounding.AwayFromZero);
                venta.IvaMonedaBase = Math.Max(0m, Math.Round(venta.TotalMonedaBase - venta.SubtotalMonedaBase, 2, MidpointRounding.AwayFromZero));

                venta.SubtotalMonedaExt = Math.Round(
                    venta.Detalles.Sum(d => d.SubtotalLineaMonedaExt), 2, MidpointRounding.AwayFromZero);
                venta.IvaMonedaExt = Math.Round(
                    venta.Detalles
                        .Where(d => d.TasaIVA > 0m)
                        .GroupBy(d => Math.Round(d.TasaIVA, 2))
                        .Sum(g => Math.Round(g.Sum(d => d.SubtotalLineaMonedaExt) * (g.Key / 100m), 2, MidpointRounding.AwayFromZero)),
                    2, MidpointRounding.AwayFromZero);

                var ajusteIva = venta.IvaMonedaExt - venta.Detalles.Sum(d => d.IvaLineaMonedaExt);
                var ultimaLineaGravada = venta.Detalles.LastOrDefault(d => d.TasaIVA > 0);
                if (ultimaLineaGravada != null && ajusteIva != 0m)
                {
                    ultimaLineaGravada.IvaLineaMonedaExt = Math.Round(
                        ultimaLineaGravada.IvaLineaMonedaExt + ajusteIva, 2, MidpointRounding.AwayFromZero);
                    ultimaLineaGravada.TotalLineaMonedaExt = Math.Round(
                        ultimaLineaGravada.SubtotalLineaMonedaExt + ultimaLineaGravada.IvaLineaMonedaExt,
                        2, MidpointRounding.AwayFromZero);
                }

                venta.TotalMonedaExt = Math.Round(
                    venta.SubtotalMonedaExt + venta.IvaMonedaExt, 2, MidpointRounding.AwayFromZero);
                venta.TotalUSD = venta.TotalMonedaBase; // Evita el NULL en SQL
                venta.TotalVES = venta.TotalMonedaExt;
                venta.TasaDia = venta.TasaDeCambio;

                // Formato de emisión: si viene vacío, hereda el de la empresa.
                if (string.IsNullOrWhiteSpace(venta.FormatoEmision))
                    venta.FormatoEmision = !string.IsNullOrWhiteSpace(empresa?.FormatoEmision) ? empresa.FormatoEmision.Trim().ToUpperInvariant() : "FORMA_LIBRE";
                else
                    venta.FormatoEmision = venta.FormatoEmision.Trim().ToUpperInvariant();

                // Facturación por Cuenta de Terceros (Art. 10 LIVA / Art. 4 Reglamento):
                // prohíbe máquina fiscal; permite tanto FORMA_LIBRE como DIGITAL (Imprenta Digital).
                venta.ContieneTerceros = venta.ContieneTerceros || venta.Detalles.Any(d => d.EsCuentaDeTerceros);
                if (venta.ContieneTerceros && string.Equals(venta.FormatoEmision, "MAQUINA_FISCAL", StringComparison.OrdinalIgnoreCase))
                    venta.FormatoEmision = "FORMA_LIBRE";

                if (string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase))
                {
                    if (Helpers.IdentificacionFiscalHelper.EsClienteEventual(clienteVenta.Rif, clienteVenta.Nombre))
                        throw new InvalidOperationException("En Facturación Digital no se permite emitir a 'CLIENTE EVENTUAL (V-00000000-0)'. Seleccione o registre un cliente con Cédula o RIF real.");
                    if (string.IsNullOrWhiteSpace(clienteVenta.Rif))
                        throw new InvalidOperationException("El cliente debe tener Cédula o RIF válido para emitir Factura Digital.");
                    if (string.IsNullOrWhiteSpace(clienteVenta.Direccion))
                        throw new InvalidOperationException("La dirección fiscal del cliente es obligatoria (máx. 255 caracteres) para emitir Factura Digital.");
                    if (string.IsNullOrWhiteSpace(clienteVenta.Telefono) && string.IsNullOrWhiteSpace(clienteVenta.Email))
                        throw new InvalidOperationException("Debe indicar al menos el Teléfono o Correo Electrónico del cliente para emitir Factura Digital.");

                    var cfgDigital = await _context.ConfiguracionesImprentaDigital
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.EmpresaId == venta.EmpresaId);
                    if (cfgDigital == null || !cfgDigital.Activa)
                        throw new InvalidOperationException("La empresa tiene configurado el formato DIGITAL, pero la Imprenta Digital no está configurada o activa en Configuración de Empresa.");
                    if (cfgDigital.NotificarCorreoAuto && string.IsNullOrWhiteSpace(clienteVenta.Email))
                        throw new InvalidOperationException("La notificación automática por correo está activada en Imprenta Digital; ingrese el correo electrónico del cliente.");

                    venta.Serie = cfgDigital.Serie;
                    venta.EstadoTimbradoDigital = "PENDIENTE";
                }
                else
                {
                    venta.EstadoTimbradoDigital = "NO_APLICA";
                }
                // Aplicaciones de anticipos previos (pre-facturación)
                var anticiposAAplicar = new List<(AnticipoPaciente Anticipo, decimal Usd, decimal Ves)>();
                decimal totalAnticiposUsd = 0m;
                decimal totalAnticiposVes = 0m;

                if (venta.Pagos != null && venta.Pagos.Count > 0)
                {
                    var pagosReales = venta.Pagos
                        .Where(p => !string.Equals(p.MetodoPago?.Trim(), "APLICACION_ANTICIPO", StringComparison.OrdinalIgnoreCase)
                            && (p.MontoMonedaBase > 0m || p.MontoMonedaExt > 0m))
                        .ToList();
                    venta.Pagos.Clear();
                    foreach (var p in pagosReales)
                        venta.Pagos.Add(p);
                }

                if (venta.AplicacionesAnticipo != null && venta.AplicacionesAnticipo.Count > 0)
                {
                    foreach (var app in venta.AplicacionesAnticipo)
                    {
                        if (app.AnticipoPacienteId <= 0 || app.MontoUSD <= 0.005m)
                            continue;

                        var ant = await _context.AnticiposPacientes
                            .FirstOrDefaultAsync(a => a.Id == app.AnticipoPacienteId && a.EmpresaId == venta.EmpresaId);
                        if (ant == null)
                            throw new InvalidOperationException($"El anticipo #{app.AnticipoPacienteId} no existe en esta empresa.");
                        if (ant.Estado == "ANULADO" || ant.Estado == "DEVUELTO" || ant.Estado == "APLICADO_TOTAL" || ant.SaldoDisponibleUSD <= 0.005m)
                            throw new InvalidOperationException($"El anticipo #{ant.Id} no tiene saldo disponible.");

                        var usarUsd = Math.Round(app.MontoUSD, 2, MidpointRounding.AwayFromZero);
                        if (usarUsd > ant.SaldoDisponibleUSD + 0.01m)
                            throw new InvalidOperationException($"El monto a aplicar ({usarUsd:0.00} USD) supera el saldo disponible del anticipo #{ant.Id} ({ant.SaldoDisponibleUSD:0.00} USD).");
                        if (usarUsd > ant.SaldoDisponibleUSD)
                            usarUsd = ant.SaldoDisponibleUSD;

                        decimal usarVes;
                        if (app.MontoVES > 0m)
                        {
                            usarVes = Math.Min(ant.SaldoDisponibleVES, Math.Round(app.MontoVES, 2, MidpointRounding.AwayFromZero));
                        }
                        else if (Math.Abs(usarUsd - ant.SaldoDisponibleUSD) <= 0.005m)
                        {
                            usarVes = ant.SaldoDisponibleVES;
                        }
                        else
                        {
                            usarVes = ant.SaldoDisponibleUSD > 0m
                                ? Math.Min(ant.SaldoDisponibleVES, Math.Round(ant.SaldoDisponibleVES * (usarUsd / ant.SaldoDisponibleUSD), 2, MidpointRounding.AwayFromZero))
                                : Math.Round(usarUsd * (ant.TasaDeCambio > 0m ? ant.TasaDeCambio : venta.TasaDeCambio), 2, MidpointRounding.AwayFromZero);
                        }

                        ant.SaldoDisponibleUSD = Math.Max(0m, Math.Round(ant.SaldoDisponibleUSD - usarUsd, 2, MidpointRounding.AwayFromZero));
                        ant.SaldoDisponibleVES = Math.Max(0m, Math.Round(ant.SaldoDisponibleVES - usarVes, 2, MidpointRounding.AwayFromZero));
                        ant.Estado = ant.SaldoDisponibleUSD <= 0.005m ? "APLICADO_TOTAL" : "APLICADO_PARCIAL";

                        totalAnticiposUsd += usarUsd;
                        totalAnticiposVes += usarVes;
                        anticiposAAplicar.Add((ant, usarUsd, usarVes));
                    }

                    if (totalAnticiposUsd > venta.TotalMonedaBase + 0.02m)
                        throw new InvalidOperationException($"El total aplicado de anticipos ({totalAnticiposUsd:0.00} USD) supera el total de la factura ({venta.TotalMonedaBase:0.00} USD).");
                }

                venta.TotalAplicadoAnticiposUSD = Math.Round(totalAnticiposUsd, 2, MidpointRounding.AwayFromZero);
                venta.TotalAplicadoAnticiposVES = Math.Round(totalAnticiposVes, 2, MidpointRounding.AwayFromZero);

                // --- MOTOR IGTF 3 % (solo documentos fiscales de Sujetos Pasivos Especiales) ---
                if (!venta.EsDocumentoFiscal || string.Equals(venta.FormatoEmision, "TICKET_NO_FISCAL", StringComparison.OrdinalIgnoreCase))
                {
                    venta.EsDocumentoFiscal = false;
                    venta.EstadoFiscal = "NO_FISCAL";
                    venta.AplicaIgtf = false;
                    venta.BaseIgtfMonedaBase = 0m;
                    venta.BaseIgtfMonedaExt = 0m;
                    venta.PorcentajeIgtf = 0m;
                    venta.MontoIgtfMonedaBase = 0m;
                    venta.MontoIgtfMonedaExt = 0m;
                    venta.TotalAPagarMonedaBase = venta.TotalMonedaBase;
                    venta.TotalAPagarMonedaExt = venta.TotalMonedaExt;
                }
                else
                {
                    var calcIgtf = IgtfHelper.Calcular(
                        empresa?.TipoContribuyente,
                        venta.ExonerarIgtf,
                        venta.TotalMonedaBase,
                        venta.TotalMonedaExt,
                        venta.TasaDeCambio,
                        venta.Pagos,
                        venta.TotalAplicadoAnticiposUSD);
                    venta.AplicaIgtf = calcIgtf.AplicaIgtf;
                    venta.BaseIgtfMonedaBase = calcIgtf.BaseIgtfMonedaBase;
                    venta.BaseIgtfMonedaExt = calcIgtf.BaseIgtfMonedaExt;
                    venta.PorcentajeIgtf = calcIgtf.PorcentajeIgtf;
                    venta.MontoIgtfMonedaBase = calcIgtf.MontoIgtfMonedaBase;
                    venta.MontoIgtfMonedaExt = calcIgtf.MontoIgtfMonedaExt;
                    venta.TotalAPagarMonedaBase = calcIgtf.TotalAPagarMonedaBase;
                    venta.TotalAPagarMonedaExt = calcIgtf.TotalAPagarMonedaExt;
                }

                decimal difCompPorAplicarCaja = 0m;
                if (ncReemplazoOrigen != null && !venta.UsaTasaHistoricaOrigen && ncReemplazoOrigen.TasaDeCambio > 0m
                    && Math.Abs(venta.TasaDeCambio - ncReemplazoOrigen.TasaDeCambio) > 0.0001m)
                {
                    var ncDivisasUsd = await _context.MovimientosCaja
                        .AsNoTracking()
                        .Where(m => m.EmpresaId == venta.EmpresaId
                            && m.OrigenModulo == "VENTA"
                            && m.OrigenId == ncReemplazoOrigen.VentaId
                            && m.Tipo == "EGRESO"
                            && m.EstadoLiquidacion != "ANULADO"
                            && (m.MetodoPago == "EFECTIVO_USD" || m.MetodoPago == "ZELLE"))
                        .SumAsync(m => (decimal?)m.MontoUSD) ?? 0m;

                    var ventaDivisasUsd = Math.Round((venta.Pagos ?? Array.Empty<VentaPago>())
                        .Where(p => IgtfHelper.EsMetodoGravadoIgtf(p.MetodoPago))
                        .Sum(p => p.MontoMonedaBase > 0m ? p.MontoMonedaBase : Math.Round(p.MontoMonedaExt / venta.TasaDeCambio, 2)), 2);

                    var montoCompUsd = Math.Min(Math.Round(ncDivisasUsd, 2), ventaDivisasUsd);
                    if (montoCompUsd > 0.005m)
                    {
                        var montoBsHoy = Math.Round(montoCompUsd * venta.TasaDeCambio, 2, MidpointRounding.AwayFromZero);
                        var montoBsOrig = Math.Round(montoCompUsd * ncReemplazoOrigen.TasaDeCambio, 2, MidpointRounding.AwayFromZero);
                        venta.DiferencialCambiarioCompensacionBs = Math.Round(montoBsHoy - montoBsOrig, 2, MidpointRounding.AwayFromZero);
                        difCompPorAplicarCaja = venta.DiferencialCambiarioCompensacionBs;
                    }
                }

                // Validación Cashea (Pago Mixto: Tramo A en Caja + Tramo B Subrogado a Cashea)
                PlanCashea? planCashea = null;
                CasheaConfigEmpresa? configCashea = null;
                var esCashea = venta.EsVentaCashea
                    || string.Equals(venta.FinanciadorTipo?.Trim(), "CASHEA", StringComparison.OrdinalIgnoreCase);

                if (esCashea)
                {
                    venta.EsCredito = false;
                    venta.EsVentaCashea = true;
                    venta.EsVentaMixta = true;
                    venta.FinanciadorTipo = "CASHEA";
                    venta.FechaVencimiento ??= venta.FechaVenta.AddDays(15);

                    configCashea = await _context.CasheaConfigsEmpresa
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.EmpresaId == venta.EmpresaId && c.Activa);

                    if (venta.PlanCasheaId.HasValue && venta.PlanCasheaId.Value > 0)
                    {
                        planCashea = await _context.PlanesCashea
                            .AsNoTracking()
                            .FirstOrDefaultAsync(p => p.Id == venta.PlanCasheaId.Value && p.EmpresaId == venta.EmpresaId && p.Activo);
                    }
                    else
                    {
                        planCashea = await _context.PlanesCashea
                            .AsNoTracking()
                            .Where(p => p.EmpresaId == venta.EmpresaId && p.Activo)
                            .OrderBy(p => p.Id)
                            .FirstOrDefaultAsync();
                    }

                    // Si la empresa aún no tiene planes Cashea creados, crea automáticamente el plan base activo
                    if (planCashea == null)
                    {
                        var planBase = new PlanCashea
                        {
                            EmpresaId = venta.EmpresaId,
                            Nombre = "Plan Base Cashea",
                            PorcentajeInicial = 40m,
                            PorcentajeFinanciado = 60m,
                            PorcentajeComisionTec = 4m,
                            AplicaIvaComision = true,
                            PorcentajeDescuentoFactoring = 4m,
                            PorcentajeAsumeClinica = 100m,
                            PorcentajeAsumeMedico = 0m,
                            ModoProrrateo = "FIJO",
                            FechaVigenciaDesde = new DateTime(2026, 1, 1),
                            Activo = true
                        };
                        _context.PlanesCashea.Add(planBase);
                        await _context.SaveChangesAsync();
                        planCashea = planBase;
                    }
                    venta.PlanCasheaId ??= planCashea.Id;

                    var pagadoCajaDirecto = Math.Round(venta.Pagos?.Sum(p => p.MontoMonedaBase) ?? 0m, 2);
                    var pagadoCajaNetoFactura = Math.Max(0m, Math.Round(pagadoCajaDirecto - venta.MontoIgtfMonedaBase, 2, MidpointRounding.AwayFromZero));
                    var pagadoTramoA = Math.Round(pagadoCajaNetoFactura + venta.TotalAplicadoAnticiposUSD, 2);

                    if (venta.MontoInicialCasheaUSD <= 0m)
                    {
                        venta.MontoInicialCasheaUSD = pagadoTramoA > 0m ? pagadoTramoA : 0m;
                    }
                    else if (venta.AplicaIgtf && venta.MontoIgtfMonedaBase > 0m && venta.MontoInicialCasheaUSD > pagadoTramoA + 0.01m)
                    {
                        venta.MontoInicialCasheaUSD = pagadoTramoA;
                    }
                    if (venta.MontoFinanciadoCasheaUSD <= 0m)
                        venta.MontoFinanciadoCasheaUSD = Math.Round(venta.TotalMonedaBase - venta.MontoInicialCasheaUSD, 2);

                    if (venta.MontoInicialCasheaUSD < 0m || venta.MontoFinanciadoCasheaUSD <= 0m)
                        throw new InvalidOperationException("En ventas con Cashea el Tramo B (saldo financiado) debe ser mayor a cero.");

                    var sumaTramos = Math.Round(venta.MontoInicialCasheaUSD + venta.MontoFinanciadoCasheaUSD, 2);
                    if (Math.Abs(sumaTramos - venta.TotalMonedaBase) > 0.02m)
                        throw new InvalidOperationException($"Los tramos Cashea ({sumaTramos:0.00}) deben sumar el total de la factura ({venta.TotalMonedaBase:0.00} USD).");

                    if (pagadoTramoA + 0.01m < venta.MontoInicialCasheaUSD)
                        throw new InvalidOperationException($"El pago en caja/anticipos ({pagadoTramoA:0.00} USD) es menor a la cuota inicial Cashea ({venta.MontoInicialCasheaUSD:0.00} USD).");
                    venta.MontoInicialPagadoUSD = pagadoCajaDirecto;
                    if (venta.MontoInicialCasheaUSD <= 0m && pagadoCajaDirecto <= 0m)
                        venta.CuentaCajaId = null;
                }
                else if (venta.EsVentaMixta)
                {
                    venta.EsCredito = false;
                    venta.FechaVencimiento ??= venta.FechaVenta.AddDays(15);
                    var pagadoCajaDirecto = Math.Round(venta.Pagos?.Sum(p => p.MontoMonedaBase) ?? 0m, 2);
                    var pagadoCajaNeto = Math.Max(0m, Math.Round(pagadoCajaDirecto - venta.MontoIgtfMonedaBase, 2, MidpointRounding.AwayFromZero));
                    var saldoMixtoUsd = Math.Round(venta.TotalMonedaBase - pagadoCajaNeto - venta.TotalAplicadoAnticiposUSD, 2);
                    if (saldoMixtoUsd <= 0.01m)
                        throw new InvalidOperationException("En una venta mixta debe quedar un saldo financiado mayor a cero para enviar a CxC.");
                    venta.MontoInicialPagadoUSD = pagadoCajaDirecto;
                    if (string.IsNullOrWhiteSpace(venta.FinanciadorTipo))
                        venta.FinanciadorTipo = "PACIENTE";
                }

                // Si la venta pertenece a una sesión de caja y no trae CuentaCajaId explícita,
                // hereda la cuenta de caja de la sesión (solo si hubo cobro directo en caja).
                var tienePagosCajaDirectos = venta.Pagos != null && venta.Pagos.Any(p => p.MontoMonedaBase > 0m || p.MontoMonedaExt > 0m);
                if (venta.CajaSesionId.HasValue && !venta.CuentaCajaId.HasValue && !venta.EsCredito && tienePagosCajaDirectos)
                {
                    var ctaSesion = await _context.CajaSesiones
                        .AsNoTracking()
                        .Where(s => s.Id == venta.CajaSesionId.Value)
                        .Select(s => s.CuentaContableId)
                        .FirstOrDefaultAsync();
                    if (ctaSesion.HasValue)
                        venta.CuentaCajaId = ctaSesion.Value;
                }

                if (esEmpresaClinica && venta.EmisionResumidaClinica)
                {
                    var snapshot = await ConstruirSnapshotFiscalClinicoAsync(venta, categoriasMap: categoriasMap);
                    venta.SnapshotFiscalJson = System.Text.Json.JsonSerializer.Serialize(snapshot);
                }

                _context.Ventas.Add(venta);
                await ContabilizarVentaEnTransaccionAsync(venta, usuarioId);

                // Cobros de contado:
                // - Con sesión de caja activa: cada VentaPago genera un MovimientoCaja trazable
                //   (PENDIENTE_CIERRE) para agruparse por método de pago al cierre de turno y pasar
                //   a MovimientoBancario consolidado (lote POS, Pago Móvil, Zelle o depósito efectivo).
                // - Sin sesión de caja: solo registra directo en banco si trae CuentaBancariaId explícita.
                if (!venta.EsCredito && venta.Pagos != null && venta.Pagos.Any())
                {
                    var tasaEfec = venta.TasaDeCambio > 0 ? venta.TasaDeCambio : 1m;
                    if (venta.CajaSesionId.HasValue)
                    {
                        foreach (var pago in venta.Pagos)
                        {
                            var metodoNorm = string.IsNullOrWhiteSpace(pago.MetodoPago)
                                ? "EFECTIVO_USD"
                                : pago.MetodoPago.Trim().ToUpperInvariant();
                            var esMonedaUsd = metodoNorm.Contains("USD")
                                || metodoNorm.Contains("ZELLE")
                                || metodoNorm.Contains("METAL");
                            var montoUsd = pago.MontoMonedaBase > 0m
                                ? pago.MontoMonedaBase
                                : Math.Round(pago.MontoMonedaExt / tasaEfec, 2);
                            var montoVes = pago.MontoMonedaExt > 0m
                                && !(esMonedaUsd && tasaEfec > 1.01m && Math.Abs(pago.MontoMonedaExt - montoUsd) <= 0.01m)
                                ? pago.MontoMonedaExt
                                : Math.Round(montoUsd * tasaEfec, 2);
                            if (difCompPorAplicarCaja != 0m && IgtfHelper.EsMetodoGravadoIgtf(metodoNorm))
                            {
                                var ajustado = Math.Round(montoVes - difCompPorAplicarCaja, 2, MidpointRounding.AwayFromZero);
                                if (ajustado >= 0m)
                                {
                                    montoVes = ajustado;
                                    difCompPorAplicarCaja = 0m;
                                }
                            }
                            if (montoUsd <= 0m && montoVes <= 0m) continue;

                            _context.MovimientosCaja.Add(new MovimientoCaja
                            {
                                EmpresaId = venta.EmpresaId,
                                CajaSesionId = venta.CajaSesionId,
                                Tipo = "INGRESO",
                                MetodoPago = metodoNorm,
                                Moneda = esMonedaUsd ? "USD" : "VES",
                                MontoUSD = Math.Round(montoUsd, 2),
                                MontoVES = Math.Round(montoVes, 2),
                                Referencia = string.IsNullOrWhiteSpace(pago.Referencia) ? null : pago.Referencia.Trim(),
                                OrigenModulo = "VENTA",
                                OrigenId = venta.VentaId,
                                CuentaContableCajaId = venta.CuentaCajaId,
                                CuentaBancariaSugeridaId = pago.CuentaBancariaId,
                                EstadoLiquidacion = "PENDIENTE_CIERRE",
                                Concepto = $"Cobro Fact. #{venta.NumeroFactura} ({pago.MetodoPago})",
                                Fecha = venta.FechaVenta,
                                Usuario = venta.Usuario
                            });
                        }
                        await _context.SaveChangesAsync();
                    }
                    else if (_bancos != null)
                    {
                        foreach (var pago in venta.Pagos)
                        {
                            if (pago.CuentaBancariaId.HasValue)
                            {
                                var montoBsPago = pago.MontoMonedaExt > 0m
                                    ? pago.MontoMonedaExt
                                    : Math.Round(pago.MontoMonedaBase * tasaEfec, 2);
                                if (montoBsPago <= 0m) continue;
                                await _bancos.RegistrarMovimientoAutomaticoAsync(
                                    venta.EmpresaId,
                                    pago.CuentaBancariaId,
                                    null,
                                    venta.AsientoContableId,
                                    venta.FechaVenta,
                                    "INGRESO",
                                    "COBRO_VENTA",
                                    pago.Referencia ?? venta.NumeroFactura,
                                    $"Cobro Fact. #{venta.NumeroFactura} ({pago.MetodoPago})",
                                    "VENTA",
                                    venta.VentaId,
                                    montoBsPago,
                                    tasaEfec,
                                    null,
                                    saveChanges: false);
                            }
                        }
                        await _context.SaveChangesAsync();
                    }
                }
                // ============================================================
                // NUEVA MEJORA: VINCULACIÓN Y CIERRE DE PEDIDO
                // ============================================================
                if (venta.PedidoId.HasValue && venta.PedidoId > 0)
                {
                    var pedido = await _context.Pedidos
                        .FirstOrDefaultAsync(p => p.Id == venta.PedidoId.Value && p.EmpresaId == venta.EmpresaId);
                    if (pedido != null
                        && !string.Equals(pedido.Estado, "Anulado", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(pedido.Estado, "Facturado", StringComparison.OrdinalIgnoreCase))
                    {
                        pedido.Estado = "Facturado"; // Cambiamos el estado para que desaparezca del POS
                        _context.Pedidos.Update(pedido);
                        await _context.SaveChangesAsync();
                    }
                }

                // 5. LÓGICA DE CUENTAS POR COBRAR (CXC — Crédito Total o Mixto no-Cashea)
                if (venta.EsCredito || (venta.EsVentaMixta && !venta.EsVentaCashea))
                {
                    var esClienteEventual = Helpers.IdentificacionFiscalHelper.EsClienteEventual(clienteVenta.Rif, clienteVenta.Nombre);
                    if (esClienteEventual)
                    {
                        throw new InvalidOperationException("No se permiten ventas a crédito o mixtas con saldo CxC para el CLIENTE EVENTUAL. Seleccione un cliente registrado.");
                    }

                    var pagadoDirecto = venta.Pagos?.Sum(p => p.MontoMonedaBase) ?? 0m;
                    var pagadoNetoDirecto = Math.Max(0m, Math.Round(pagadoDirecto - venta.MontoIgtfMonedaBase, 2, MidpointRounding.AwayFromZero));
                    var saldoFinanciado = Math.Max(0m, Math.Round(venta.TotalMonedaBase - pagadoNetoDirecto - venta.TotalAplicadoAnticiposUSD, 2));
                    var tasaCxc = venta.TasaDeCambio > 0m ? venta.TasaDeCambio : 1m;
                    var tipoCarteraMixta = (venta.EsVentaMixta && !string.IsNullOrWhiteSpace(venta.FinanciadorTipo))
                        ? venta.FinanciadorTipo.Trim().ToUpperInvariant()
                        : "PACIENTE";

                    var cxc = new CuentaPorCobrar
                    {
                        VentaId = venta.VentaId,
                        EmpresaId = venta.EmpresaId,
                        ClienteDeudorId = venta.ClienteId,
                        TipoCartera = tipoCarteraMixta,
                        TasaOrigenBCV = venta.TasaDeCambio,
                        TasaUltimaRevaluacionBCV = venta.TasaDeCambio,
                        SaldoRevaluadoBs = Math.Round(saldoFinanciado * tasaCxc, 2),
                        MontoTotalUSD = venta.EsVentaMixta ? saldoFinanciado : venta.TotalMonedaBase,
                        SaldoPendienteUSD = saldoFinanciado,
                        FechaEmision = venta.FechaVenta,
                        FechaVencimiento = venta.FechaVencimiento ?? DateHelper.GetVenezuelaTime().AddDays(15),
                        Estado = "Pendiente"
                    };
                    _context.CuentasPorCobrar.Add(cxc);
                    await _context.SaveChangesAsync();
                }

                // 5B. SUBROGACIÓN DE CARTERA CASHEA (Tramo B financiado indexado a T0)
                if (venta.EsVentaCashea)
                {
                    var tasaT0 = venta.TasaDeCambio > 0m ? venta.TasaDeCambio : 1m;
                    var propiosUsd = Math.Round(venta.Detalles.Where(d => !d.EsCuentaDeTerceros).Sum(d => d.TotalLineaMonedaBase), 2);
                    var tercerosUsd = Math.Round(venta.Detalles.Where(d => d.EsCuentaDeTerceros).Sum(d => d.TotalLineaMonedaBase), 2);

                    var cxcCashea = new CuentaPorCobrar
                    {
                        EmpresaId = venta.EmpresaId,
                        VentaId = venta.VentaId,
                        TipoCartera = "CASHEA",
                        ClienteDeudorId = venta.ClienteId,
                        TasaOrigenBCV = tasaT0,
                        TasaUltimaRevaluacionBCV = tasaT0,
                        SaldoRevaluadoBs = Math.Round(venta.MontoFinanciadoCasheaUSD * tasaT0, 2),
                        MontoTotalUSD = venta.MontoFinanciadoCasheaUSD,
                        SaldoPendienteUSD = venta.MontoFinanciadoCasheaUSD,
                        FechaEmision = venta.FechaVenta,
                        FechaVencimiento = venta.FechaVencimiento ?? venta.FechaVenta.AddDays(15),
                        Estado = "Pendiente"
                    };
                    _context.CuentasPorCobrar.Add(cxcCashea);
                    await _context.SaveChangesAsync();

                    var numOrden = string.IsNullOrWhiteSpace(venta.NumeroOrdenCashea)
                        ? $"CSH-{venta.NumeroFactura}"
                        : venta.NumeroOrdenCashea.Trim();

                    var orden = new OrdenCashea
                    {
                        EmpresaId = venta.EmpresaId,
                        VentaId = venta.VentaId,
                        CuentaPorCobrarId = cxcCashea.Id,
                        PlanCasheaId = planCashea?.Id ?? venta.PlanCasheaId,
                        NumeroOrdenCashea = numOrden,
                        NumeroFactura = venta.NumeroFactura,
                        FechaEmision = venta.FechaVenta,
                        TasaEmisionBCV = tasaT0,
                        MontoFacturaUSD = venta.TotalMonedaBase,
                        MontoInicialUSD = venta.MontoInicialCasheaUSD,
                        MontoFinanciadoUSD = venta.MontoFinanciadoCasheaUSD,
                        MontoPendienteUSD = venta.MontoFinanciadoCasheaUSD,
                        MontoPropiosUSD = propiosUsd,
                        MontoTercerosUSD = tercerosUsd,
                        PorcentajeAsumeClinica = planCashea?.PorcentajeAsumeClinica ?? 100m,
                        PorcentajeAsumeMedico = planCashea?.PorcentajeAsumeMedico ?? 0m,
                        Estado = "PENDIENTE_LIQUIDAR",
                        TasaUltimaRevaluacionBCV = tasaT0,
                        FechaUltimaRevaluacion = venta.FechaVenta
                    };
                    _context.OrdenesCashea.Add(orden);
                    await _context.SaveChangesAsync();

                    cxcCashea.OrdenCasheaId = orden.Id;
                    await _context.SaveChangesAsync();
                }

                await transaction.CommitAsync();

                if (_imprentaService != null && string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase))
                {
                    var log = await _imprentaService.TimbrarVentaRecienCreadaAsync(venta.VentaId, venta.EmpresaId);
                    venta.EstadoTimbradoDigital = log.EstadoTimbrado;
                    venta.NumeroControl = log.NumeroControlAsignado ?? venta.NumeroControl;
                    venta.FechaAsignacionControl = log.FechaAsignacionControl;
                    venta.HoraAsignacionControl = log.HoraAsignacionControl;
                    venta.TransaccionIdDigital = log.TransaccionId;
                    venta.MensajeTimbradoDigital = log.MensajeRespuesta;
                    venta.EstadoCorreoDigital = log.EstadoCorreo;
                }

                return venta;
            }
            catch (InvalidOperationException)
            {
                await transaction.RollbackAsync();
                throw;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                throw new Exception($"Error crítico al registrar la venta: {ex.Message}", ex);
            }
        }

        public async Task<SnapshotFiscalClinicoDto> ConstruirSnapshotFiscalClinicoAsync(
            Venta venta,
            IDictionary<string, Producto>? productosMap = null,
            IDictionary<int, Categoria>? categoriasMap = null,
            IDictionary<int, Medico>? medicosMap = null)
        {
            if (medicosMap == null)
            {
                var medicoIds = venta.Detalles
                    .Where(d => d.MedicoId.HasValue && d.MedicoId.Value > 0)
                    .Select(d => d.MedicoId!.Value)
                    .Distinct()
                    .ToList();

                medicosMap = medicoIds.Count > 0
                    ? await _context.Medicos
                        .AsNoTracking()
                        .Where(m => m.EmpresaId == venta.EmpresaId && medicoIds.Contains(m.Id))
                        .ToDictionaryAsync(m => m.Id)
                    : new Dictionary<int, Medico>();
            }

            if (categoriasMap == null)
            {
                categoriasMap = await _context.Categorias
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == venta.EmpresaId)
                    .ToDictionaryAsync(c => c.IdCategoria);
            }

            if (productosMap == null)
            {
                var codigosProd = venta.Detalles
                    .Where(d => !string.IsNullOrWhiteSpace(d.CodigoProd))
                    .Select(d => d.CodigoProd.Trim())
                    .Distinct()
                    .ToList();

                var listaProds = codigosProd.Count > 0
                    ? await _context.Productos
                        .AsNoTracking()
                        .Include(p => p.Categoria)
                        .Where(p => p.EmpresaId == venta.EmpresaId && codigosProd.Contains(p.CodigoProd))
                        .ToListAsync()
                    : new List<Producto>();

                productosMap = listaProds
                    .GroupBy(p => p.CodigoProd.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            }

            var itemsResueltos = venta.Detalles.Select(d =>
            {
                var codigo = (d.CodigoProd ?? string.Empty).Trim();
                Producto? prod = !string.IsNullOrWhiteSpace(codigo) && productosMap.TryGetValue(codigo, out var pFound) ? pFound : null;
                Categoria? catProd = null;
                if (prod?.Categoria != null)
                    catProd = prod.Categoria;
                else if (prod != null && categoriasMap.TryGetValue(prod.IdCategoria, out var catFound))
                    catProd = catFound;

                var esTerceros = d.EsCuentaDeTerceros
                    || string.Equals(d.NaturalezaItem, "HONORARIO", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(prod?.NaturalezaItem, "HONORARIO", StringComparison.OrdinalIgnoreCase);

                var heredaDesc = (catProd?.EsInsumoDescartable ?? false)
                    || string.Equals(catProd?.ModoImpresionFiscal, "INTEGRADO_A_SERVICIO", StringComparison.OrdinalIgnoreCase);

                var (catFiscalBase, esDesc) = esTerceros
                    ? ("HONORARIOS_TERCEROS", false)
                    : ClasificacionFiscalClinicaHelper.Resolver(
                        d.CategoriaFiscalClinica ?? prod?.CategoriaFiscalClinica,
                        d.EsInsumoDescartable || (prod?.EsInsumoDescartable ?? false) || heredaDesc,
                        d.NaturalezaItem ?? prod?.NaturalezaItem,
                        d.TasaIVA,
                        esTerceros || !string.Equals(d.NaturalezaItem ?? prod?.NaturalezaItem, "PRODUCTO", StringComparison.OrdinalIgnoreCase));

                Categoria? catEfectiva = catProd;
                Categoria? catPadre = null;
                var tieneModoIntegrado = catProd != null
                    ? string.Equals(catProd.ModoImpresionFiscal, "INTEGRADO_A_SERVICIO", StringComparison.OrdinalIgnoreCase)
                    : esDesc;
                var esIntegradoExento = !esTerceros && d.TasaIVA <= 0m && tieneModoIntegrado;

                if (esIntegradoExento && catProd?.CategoriaPadreFiscalId.HasValue == true
                    && categoriasMap.TryGetValue(catProd.CategoriaPadreFiscalId.Value, out var cpFound))
                {
                    catPadre = cpFound;
                    catEfectiva = catPadre;
                }

                var catFiscalEfectiva = (catEfectiva != catProd && catEfectiva != null)
                    ? "ATENCION_CLINICA"
                    : catFiscalBase;

                var modoEfectivo = esTerceros
                    ? "DETALLADO"
                    : (string.IsNullOrWhiteSpace(catEfectiva?.ModoImpresionFiscal)
                        ? "AGRUPADO_CATEGORIA"
                        : catEfectiva!.ModoImpresionFiscal.Trim().ToUpperInvariant());

                if (modoEfectivo == "INTEGRADO_A_SERVICIO")
                    modoEfectivo = "AGRUPADO_CATEGORIA";

                var snapTrim = (d.DescripcionSnapshot ?? string.Empty).Trim();
                var fiscalTrim = (d.DescripcionFiscal ?? string.Empty).Trim();
                var prodDescTrim = (prod?.Descripcion ?? string.Empty).Trim();
                string descReal;
                if (!string.IsNullOrWhiteSpace(snapTrim) && !string.Equals(snapTrim, codigo, StringComparison.OrdinalIgnoreCase))
                    descReal = snapTrim;
                else if (!string.IsNullOrWhiteSpace(prodDescTrim))
                    descReal = prodDescTrim;
                else if (!string.IsNullOrWhiteSpace(fiscalTrim) && !string.Equals(fiscalTrim, codigo, StringComparison.OrdinalIgnoreCase))
                    descReal = fiscalTrim;
                else
                    descReal = !string.IsNullOrWhiteSpace(codigo) ? codigo : "Ítem";

                string effKey;
                if (esTerceros)
                {
                    effKey = $"HON:{d.IdDetalle}:{codigo}";
                }
                else if (esIntegradoExento)
                {
                    effKey = (catEfectiva != catProd && catEfectiva != null)
                        ? $"CAT:{catEfectiva.IdCategoria}"
                        : "FIS:ATENCION_CLINICA";
                }
                else if (catEfectiva != null)
                {
                    effKey = $"CAT:{catEfectiva.IdCategoria}";
                }
                else
                {
                    effKey = $"FIS:{catFiscalEfectiva}";
                }

                return new
                {
                    Detalle = d,
                    Prod = prod,
                    CatEfectiva = catEfectiva,
                    CatPadre = catPadre,
                    CatFiscal = catFiscalEfectiva,
                    Modo = modoEfectivo,
                    Etiqueta = catEfectiva?.EtiquetaFiscalResumen,
                    EsTerceros = esTerceros,
                    EsGravado = d.TasaIVA > 0m,
                    DescReal = descReal,
                    EffKey = effKey
                };
            }).ToList();

            // Si un descartable exento no tenía CategoriaPadreFiscalId configurada ("FIS:ATENCION_CLINICA"),
            // lo absorbemos en la categoría de Servicios Clínicos / ATENCION_CLINICA presente en la venta.
            var catAtencionPresente = itemsResueltos
                .FirstOrDefault(x => !x.EsTerceros && !x.EsGravado && x.CatFiscal == "ATENCION_CLINICA" && x.EffKey.StartsWith("CAT:"));
            if (catAtencionPresente != null)
            {
                itemsResueltos = itemsResueltos.Select(x =>
                    x.EffKey == "FIS:ATENCION_CLINICA" && !x.EsGravado
                        ? new
                        {
                            x.Detalle,
                            x.Prod,
                            catAtencionPresente.CatEfectiva,
                            catAtencionPresente.CatPadre,
                            CatFiscal = "ATENCION_CLINICA",
                            catAtencionPresente.Modo,
                            catAtencionPresente.Etiqueta,
                            x.EsTerceros,
                            x.EsGravado,
                            x.DescReal,
                            catAtencionPresente.EffKey
                        }
                        : x).ToList();
            }

            var ordenCategoria = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["IMG_LAB"] = 1,
                ["ATENCION_CLINICA"] = 2,
                ["MEDICAMENTOS"] = 3,
                ["GRAVADOS_OTROS"] = 4,
                ["HOSPEDAJE"] = 5,
                ["COMIDA"] = 6,
                ["HONORARIOS_TERCEROS"] = 7
            };

            var grupos = itemsResueltos
                .GroupBy(x => (x.EffKey, x.EsGravado, x.EsTerceros))
                .OrderBy(g => ordenCategoria.TryGetValue(g.First().CatFiscal, out var ord) ? ord : 99)
                .ThenBy(g => g.Key.EsGravado)
                .ThenBy(g => g.First().CatEfectiva?.IdCategoria ?? 0);

            var lineas = new List<LineaSnapshotFiscalDto>();
            foreach (var grp in grupos)
            {
                var primero = grp.First();
                var cat = primero.CatFiscal.ToUpperInvariant();
                var esGravado = grp.Key.EsGravado;
                var esExento = !esGravado;
                var tasaIva = esGravado ? 16m : 0m;
                var catObj = primero.CatEfectiva;

                if (primero.EsTerceros || cat == "HONORARIOS_TERCEROS")
                {
                    // PROHIBIDO AGRUPAR honorarios médicos (Art. 10 LIVA)
                    foreach (var item in grp)
                    {
                        var d = item.Detalle;
                        Medico? med = d.MedicoId.HasValue && medicosMap.TryGetValue(d.MedicoId.Value, out var m) ? m : null;
                        var subUsd = Math.Round(d.SubtotalLineaMonedaBase, 2, MidpointRounding.AwayFromZero);
                        var montoBs = Math.Round(d.SubtotalLineaMonedaExt, 2, MidpointRounding.AwayFromZero);
                        lineas.Add(new LineaSnapshotFiscalDto
                        {
                            Seccion = "HONORARIOS PROFESIONALES",
                            CategoriaFiscalClinica = "HONORARIOS_TERCEROS",
                            CategoriaId = catObj?.IdCategoria,
                            CategoriaNombre = catObj?.Nombre,
                            ModoImpresionFiscal = "DETALLADO",
                            CodigoProd = d.CodigoProd,
                            Descripcion = item.DescReal,
                            Cantidad = d.Cantidad,
                            PrecioUnitarioUSD = d.PrecioUnitarioMonedaBase,
                            SubtotalUSD = subUsd,
                            PrecioUnitarioBs = d.PrecioUnitarioMonedaExt,
                            MontoBs = montoBs,
                            IvaBs = Math.Round(d.IvaLineaMonedaExt, 2, MidpointRounding.AwayFromZero),
                            TasaIVA = d.TasaIVA,
                            EsExento = d.TasaIVA <= 0m,
                            EsCuentaDeTerceros = true,
                            MedicoId = d.MedicoId,
                            MedicoNombre = d.MedicoNombre ?? med?.NombreCompleto,
                            MedicoRif = d.MedicoRif ?? med?.Rif,
                            MedicoEspecialidad = med?.Especialidad
                        });
                    }
                }
                else if (cat == "IMG_LAB" && (primero.Modo == "DETALLADO" || string.IsNullOrWhiteSpace(primero.Etiqueta)))
                {
                    // IMG_LAB consolidado por estudio (ej. Cant. 5 RX)
                    foreach (var estudioGrp in grp.GroupBy(x => (Codigo: x.Detalle.CodigoProd ?? x.DescReal, Desc: x.DescReal)))
                    {
                        var cant = estudioGrp.Sum(x => x.Detalle.Cantidad);
                        var subUsd = Math.Round(estudioGrp.Sum(x => x.Detalle.SubtotalLineaMonedaBase), 2, MidpointRounding.AwayFromZero);
                        var montoBs = Math.Round(estudioGrp.Sum(x => x.Detalle.SubtotalLineaMonedaExt), 2, MidpointRounding.AwayFromZero);
                        var ivaBs = Math.Round(estudioGrp.Sum(x => x.Detalle.IvaLineaMonedaExt), 2, MidpointRounding.AwayFromZero);
                        lineas.Add(new LineaSnapshotFiscalDto
                        {
                            Seccion = "GASTOS CLÍNICOS",
                            CategoriaFiscalClinica = cat,
                            CategoriaId = catObj?.IdCategoria,
                            CategoriaNombre = catObj?.Nombre,
                            ModoImpresionFiscal = primero.Modo,
                            EtiquetaFiscalResumen = primero.Etiqueta,
                            CategoriaPadreFiscalId = catObj?.CategoriaPadreFiscalId,
                            CodigoProd = estudioGrp.Key.Codigo,
                            Descripcion = estudioGrp.Key.Desc,
                            Cantidad = cant,
                            PrecioUnitarioUSD = cant > 0m ? Math.Round(subUsd / cant, 2, MidpointRounding.AwayFromZero) : subUsd,
                            SubtotalUSD = subUsd,
                            PrecioUnitarioBs = cant > 0m ? Math.Round(montoBs / cant, 2, MidpointRounding.AwayFromZero) : montoBs,
                            MontoBs = montoBs,
                            IvaBs = ivaBs,
                            TasaIVA = tasaIva,
                            EsExento = esExento,
                            EsCuentaDeTerceros = false
                        });
                    }
                }
                else if (primero.Modo == "AGRUPADO_CATEGORIA"
                    && (cat == "IMG_LAB" || cat == "ATENCION_CLINICA" || cat == "MEDICAMENTOS" || !string.IsNullOrWhiteSpace(primero.Etiqueta)))
                {
                    var cantGrupo = cat == "IMG_LAB"
                        ? grp.Sum(x => x.Detalle.Cantidad)
                        : 1m;
                    var subUsd = Math.Round(grp.Sum(x => x.Detalle.SubtotalLineaMonedaBase), 2, MidpointRounding.AwayFromZero);
                    var montoBs = Math.Round(grp.Sum(x => x.Detalle.SubtotalLineaMonedaExt), 2, MidpointRounding.AwayFromZero);
                    var ivaBs = Math.Round(grp.Sum(x => x.Detalle.IvaLineaMonedaExt), 2, MidpointRounding.AwayFromZero);

                    // Prioridad estricta de etiqueta:
                    // 1) EtiquetaFiscalResumen de la categoría efectiva (o padre)
                    // 2) Nombre real de la categoría en inventario (catObj.Nombre)
                    // 3) Solo si ambos son vacíos/nulos, el texto genérico por CategoriaFiscalClinica
                    var etiquetaBase = !string.IsNullOrWhiteSpace(primero.Etiqueta)
                        ? primero.Etiqueta!.Trim()
                        : (!string.IsNullOrWhiteSpace(catObj?.Nombre)
                            ? catObj!.Nombre.Trim()
                            : (cat == "ATENCION_CLINICA"
                                ? "Servicio de Enfermería y Atención Clínica Integral (Incluye insumos médico-quirúrgicos inherentes)"
                                : (cat == "MEDICAMENTOS"
                                    ? "Suministro de Medicamentos en Atención Clínica"
                                    : (cat == "IMG_LAB"
                                        ? "Estudios de Imagenología / Laboratorio"
                                        : "Servicios Clínicos"))));

                    var textoLegal = etiquetaBase.Contains("Según Anexo", StringComparison.OrdinalIgnoreCase)
                        ? etiquetaBase
                        : $"{etiquetaBase} (Según Anexo No Fiscal N° {venta.NumeroFactura})";

                    var secNombre = cat == "HOSPEDAJE"
                        ? "HOSPITALIZACIÓN"
                        : (cat == "COMIDA" ? "ALIMENTACIÓN Y DIETAS" : "GASTOS CLÍNICOS");

                    lineas.Add(new LineaSnapshotFiscalDto
                    {
                        Seccion = secNombre,
                        CategoriaFiscalClinica = cat,
                        CategoriaId = catObj?.IdCategoria,
                        CategoriaNombre = catObj?.Nombre,
                        ModoImpresionFiscal = primero.Modo,
                        EtiquetaFiscalResumen = primero.Etiqueta,
                        CategoriaPadreFiscalId = catObj?.CategoriaPadreFiscalId,
                        CategoriaPadreNombre = primero.CatPadre?.Nombre,
                        CategoriaPadreEtiqueta = primero.CatPadre?.EtiquetaFiscalResumen,
                        Descripcion = textoLegal,
                        Cantidad = cantGrupo,
                        PrecioUnitarioUSD = cantGrupo > 0m ? Math.Round(subUsd / cantGrupo, 2, MidpointRounding.AwayFromZero) : subUsd,
                        SubtotalUSD = subUsd,
                        PrecioUnitarioBs = cantGrupo > 0m ? Math.Round(montoBs / cantGrupo, 2, MidpointRounding.AwayFromZero) : montoBs,
                        MontoBs = montoBs,
                        IvaBs = ivaBs,
                        TasaIVA = tasaIva,
                        EsExento = esExento,
                        EsCuentaDeTerceros = false
                    });
                }
                else
                {
                    var secNombre = cat == "HOSPEDAJE"
                        ? "HOSPITALIZACIÓN"
                        : (cat == "COMIDA" ? "ALIMENTACIÓN Y DIETAS" : "GASTOS CLÍNICOS");
                    foreach (var item in grp)
                    {
                        var d = item.Detalle;
                        var subUsd = Math.Round(d.SubtotalLineaMonedaBase, 2, MidpointRounding.AwayFromZero);
                        var montoBs = Math.Round(d.SubtotalLineaMonedaExt, 2, MidpointRounding.AwayFromZero);
                        lineas.Add(new LineaSnapshotFiscalDto
                        {
                            Seccion = secNombre,
                            CategoriaFiscalClinica = cat,
                            CategoriaId = catObj?.IdCategoria,
                            CategoriaNombre = catObj?.Nombre,
                            ModoImpresionFiscal = primero.Modo,
                            EtiquetaFiscalResumen = primero.Etiqueta,
                            CategoriaPadreFiscalId = catObj?.CategoriaPadreFiscalId,
                            CodigoProd = d.CodigoProd,
                            Descripcion = item.DescReal,
                            Cantidad = d.Cantidad,
                            PrecioUnitarioUSD = d.PrecioUnitarioMonedaBase,
                            SubtotalUSD = subUsd,
                            PrecioUnitarioBs = d.PrecioUnitarioMonedaExt,
                            MontoBs = montoBs,
                            IvaBs = Math.Round(d.IvaLineaMonedaExt, 2, MidpointRounding.AwayFromZero),
                            TasaIVA = d.TasaIVA,
                            EsExento = d.TasaIVA <= 0m,
                            EsCuentaDeTerceros = item.EsTerceros
                        });
                    }
                }
            }

            var exentoBs = Math.Round(venta.Detalles.Where(d => d.TasaIVA <= 0m).Sum(d => d.SubtotalLineaMonedaExt), 2, MidpointRounding.AwayFromZero);
            var gravadoBs = Math.Round(venta.Detalles.Where(d => d.TasaIVA > 0m).Sum(d => d.SubtotalLineaMonedaExt), 2, MidpointRounding.AwayFromZero);

            return new SnapshotFiscalClinicoDto
            {
                NumeroFactura = venta.NumeroFactura,
                TasaDeCambio = venta.TasaDeCambio,
                SubtotalExentoBs = exentoBs,
                BaseGravadaBs = gravadoBs,
                SubtotalBs = venta.SubtotalMonedaExt,
                IvaBs = venta.IvaMonedaExt,
                TotalBs = venta.TotalMonedaExt,
                SubtotalUSD = venta.SubtotalMonedaBase,
                IvaUSD = venta.IvaMonedaBase,
                TotalUSD = venta.TotalMonedaBase,
                Lineas = lineas
            };
        }

        public async Task<IEnumerable<Venta>> ObtenerTodasAsync()
        {
            var lista = await _context.Ventas
                .Include(v => v.Cliente)
                .Include(v => v.Detalles)
                .Include(v => v.FacturaOrigen)
                .Include(v => v.NotaRevertida)
                .OrderByDescending(v => v.FechaVenta)
                .ToListAsync();
            PoblarReferenciasNotas(lista);
            return lista;
        }

        private static void PoblarReferenciasNotas(IEnumerable<Venta> lista)
        {
            foreach (var v in lista)
            {
                v.FacturaOrigenNumero = v.FacturaOrigen?.NumeroFactura;
                v.NotaRevertidaNumero = v.NotaRevertida?.NumeroFactura;
                if (string.IsNullOrWhiteSpace(v.TipoDocumento))
                    v.TipoDocumento = "FAC";
                if (string.IsNullOrWhiteSpace(v.EstadoFiscal))
                    v.EstadoFiscal = v.IsAnulada ? "ANULADA_FISICA" : "EMITIDA";
            }
        }

        /// <summary>
        /// Listado filtrado para el Libro de Ventas fiscal (SENIAT): rango de
        /// fechas del periodo contable activo, empresa (multiempresa) y/o
        /// origen del documento ("POS" | "Fiscal"). Filtros opcionales/combinables.
        /// </summary>
        public async Task<IEnumerable<Venta>> ObtenerFiltradasAsync(DateTime? fechaInicio = null, DateTime? fechaFin = null, int? empresaId = null, string? origen = null)
        {
            var query = _context.Ventas
                .Include(v => v.Cliente)
                .Include(v => v.Detalles)
                .Include(v => v.Pagos)
                .Include(v => v.FacturaOrigen)
                .Include(v => v.NotaRevertida)
                .AsQueryable();

            if (empresaId.HasValue)
                query = query.Where(v => v.EmpresaId == empresaId.Value);

            if (!string.IsNullOrWhiteSpace(origen))
                query = query.Where(v => v.Origen == origen);

            if (fechaInicio.HasValue)
                query = query.Where(v => v.FechaVenta >= fechaInicio.Value);

            // fechaFin inclusiva por día: cubre documentos con hora dentro del último día
            if (fechaFin.HasValue)
                query = query.Where(v => v.FechaVenta < fechaFin.Value.Date.AddDays(1));

            var lista = await query.OrderByDescending(v => v.FechaVenta).ToListAsync();
            PoblarReferenciasNotas(lista);
            var ventaIds = lista.Select(v => v.VentaId).ToList();
            if (ventaIds.Count > 0)
            {
                var logsDigitales = (await _context.DocumentosDigitalesLogs
                    .AsNoTracking()
                    .Where(l => ventaIds.Contains(l.VentaId))
                    .OrderByDescending(l => l.Id)
                    .ToListAsync())
                    .GroupBy(l => l.VentaId)
                    .ToDictionary(g => g.Key, g => g.First());

                var saldosPorVenta = await _context.CuentasPorCobrar
                    .AsNoTracking()
                    .Where(c => c.VentaId.HasValue && ventaIds.Contains(c.VentaId.Value) && c.Estado != "Anulada")
                    .GroupBy(c => c.VentaId!.Value)
                    .Select(g => new { VentaId = g.Key, Saldo = g.Sum(x => x.SaldoPendienteUSD) })
                    .ToDictionaryAsync(x => x.VentaId, x => x.Saldo);

                foreach (var v in lista)
                {
                    if (logsDigitales.TryGetValue(v.VentaId, out var logDig))
                    {
                        v.MensajeTimbradoDigital = logDig.MensajeRespuesta;
                        v.EstadoCorreoDigital = logDig.EstadoCorreo;
                    }
                    if (v.IsAnulada)
                    {
                        v.EstadoCobro = "Anulada";
                        continue;
                    }
                    if (saldosPorVenta.TryGetValue(v.VentaId, out var saldo))
                    {
                        v.SaldoPendienteCxCUSD = Math.Round(saldo, 2);
                        v.EstadoCobro = saldo > 0.005m ? "Pendiente" : "Pagada";
                    }
                    else
                    {
                        v.SaldoPendienteCxCUSD = v.EsCredito ? v.TotalMonedaBase : 0m;
                        v.EstadoCobro = v.EsCredito ? "Pendiente" : "Contado";
                    }
                }
            }
            return lista;
        }

        /// <summary>
        /// Alta de venta desde el módulo FISCAL: documento declarativo con
        /// Origen='Fiscal' SIN sesión de caja, SIN descuento de stock y SIN
        /// kardex (no afecta el POS ni la gestión de inventario). Los totales
        /// SIEMPRE se recalculan en servidor desde las líneas (integridad
        /// fiscal) y no se registran pagos (no participa en el arqueo de caja).
        /// Moneda de captura: VES (Bs., prioridad fiscal — verdad congelada en
        /// *MonedaExt) o USD (moneda base, derivada/conversiones con la tasa).
        /// </summary>
        public Task<Venta> CrearVentaFiscalAsync(Venta venta, int usuarioId = 1)
        {
            if (venta == null)
                throw new InvalidOperationException("El cuerpo de la petición no es una venta válida.");

            return CrearVentaFiscalAsync(new CrearVentaFiscalDto
            {
                EmpresaId = venta.EmpresaId,
                ClienteId = venta.ClienteId,
                FechaVenta = venta.FechaVenta,
                TipoMoneda = venta.TipoMoneda,
                TasaDeCambio = venta.TasaDeCambio,
                NumeroFactura = venta.NumeroFactura,
                NumeroControl = venta.NumeroControl,
                TipoTransaccion = venta.TipoTransaccion,
                EsCredito = venta.EsCredito,
                FechaVencimiento = venta.FechaVencimiento,
                PedidoId = venta.PedidoId,
                MetodoPago = venta.MetodoPago,
                Paciente = venta.Paciente,
                PacienteId = venta.PacienteId,
                CedulaHistoria = venta.CedulaHistoria,
                MedicoTratanteId = venta.MedicoTratanteId,
                NumeroCartaAval = venta.NumeroCartaAval,
                CuentaCajaId = venta.CuentaCajaId,
                ContieneTerceros = venta.ContieneTerceros,
                FormatoEmision = venta.FormatoEmision,
                Usuario = venta.Usuario,
                Detalles = venta.Detalles,
                ObservacionAnulacion = venta.ObservacionAnulacion
            }, usuarioId);
        }

        public async Task<Venta> CrearVentaFiscalAsync(CrearVentaFiscalDto solicitud, int usuarioId = 1)
        {
            if (solicitud == null)
                throw new InvalidOperationException("El cuerpo de la petición no es una venta válida.");

            var venta = new Venta
            {
                EmpresaId = solicitud.EmpresaId,
                ClienteId = solicitud.ClienteId,
                FechaVenta = solicitud.FechaVenta,
                TipoMoneda = solicitud.TipoMoneda,
                TasaDeCambio = solicitud.TasaDeCambio,
                NumeroFactura = solicitud.NumeroFactura ?? string.Empty,
                NumeroControl = solicitud.NumeroControl,
                TipoTransaccion = solicitud.TipoTransaccion,
                EsCredito = solicitud.EsCredito,
                FechaVencimiento = solicitud.FechaVencimiento,
                PedidoId = solicitud.PedidoId,
                MetodoPago = solicitud.MetodoPago,
                Paciente = solicitud.Paciente,
                PacienteId = solicitud.PacienteId,
                CedulaHistoria = solicitud.CedulaHistoria,
                MedicoTratanteId = solicitud.MedicoTratanteId,
                NumeroCartaAval = solicitud.NumeroCartaAval,
                CuentaCajaId = solicitud.CuentaCajaId,
                ContieneTerceros = solicitud.ContieneTerceros,
                FormatoEmision = solicitud.FormatoEmision,
                Usuario = solicitud.Usuario,
                Detalles = solicitud.Detalles?.ToList() ?? new List<VentaDetalle>()
            };

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                venta.Origen = "Fiscal";
                // Respeta la moneda de captura enviada por el formulario fiscal
                // (VES = Bs. con prioridad fiscal | USD); sólo defaultea a USD
                // para clientes legados que no envían el campo.
                if (string.IsNullOrWhiteSpace(venta.TipoMoneda)) venta.TipoMoneda = "USD";
                if (venta.FechaVenta == default) venta.FechaVenta = DateHelper.GetVenezuelaTime();
                if (string.IsNullOrWhiteSpace(venta.Usuario)) venta.Usuario = "FISCAL";

                // Integridad contable: la venta fiscal sólo puede nacer dentro
                // de un periodo ABIERTO de la empresa (el periodo al que
                // afecta lo define la FECHA del documento; regla «fecha ∈
                // periodo», igual que los Libros/Reportes por rango de fechas).
                await _context.ValidarPeriodoAbiertoParaDocumentoAsync(venta.EmpresaId, venta.FechaVenta, "la venta fiscal");

                if (solicitud.EsFormaLibreAnulada)
                {
                    var cliente = venta.ClienteId <= 0
                        ? null
                        : await _context.Clientes
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.Id == venta.ClienteId && c.EmpresaId == venta.EmpresaId);
                    if (cliente == null || string.IsNullOrWhiteSpace(cliente.Rif)
                        || string.Equals(cliente.Rif.Trim(), "N/A", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Debe seleccionar un cliente válido perteneciente a esta empresa.");

                    var numeroControl = venta.NumeroControl?.Trim();
                    if (string.IsNullOrWhiteSpace(numeroControl))
                        throw new InvalidOperationException("El N° de Control es obligatorio para registrar una Forma Libre anulada.");

                    if (await _context.Ventas.AsNoTracking().AnyAsync(v =>
                        v.EmpresaId == venta.EmpresaId && v.NumeroControl != null
                        && v.NumeroControl.Trim() == numeroControl))
                    {
                        throw new InvalidOperationException($"El N° de control {numeroControl} ya fue utilizado en esta empresa.");
                    }

                    var numeroFactura = solicitud.NumeroFactura?.Trim();
                    if (string.IsNullOrWhiteSpace(numeroFactura)
                        || string.Equals(numeroFactura, "S/N", StringComparison.OrdinalIgnoreCase))
                    {
                        numeroFactura = "S/N";
                    }
                    else if (await _context.Ventas.AsNoTracking().AnyAsync(v =>
                        v.EmpresaId == venta.EmpresaId
                        && !v.IsAnulada
                        && v.NumeroFactura.Trim().ToUpper() == numeroFactura.ToUpper()))
                    {
                        throw new InvalidOperationException($"El N° de factura {numeroFactura} ya fue utilizado en esta empresa.");
                    }

                    venta.NumeroControl = numeroControl;
                    venta.NumeroFactura = numeroFactura;
                    venta.TipoTransaccion = "03";
                    venta.IsAnulada = true;
                    venta.ObservacionAnulacion = string.IsNullOrWhiteSpace(solicitud.ObservacionAnulacion)
                        ? null
                        : solicitud.ObservacionAnulacion.Trim();
                    venta.TipoMoneda = string.IsNullOrWhiteSpace(venta.TipoMoneda) ? "USD" : venta.TipoMoneda;
                    venta.TasaDeCambio = 0m;
                    venta.TasaDia = 0m;
                    venta.SubtotalMonedaBase = 0m;
                    venta.IvaMonedaBase = 0m;
                    venta.TotalMonedaBase = 0m;
                    venta.SubtotalMonedaExt = 0m;
                    venta.IvaMonedaExt = 0m;
                    venta.TotalMonedaExt = 0m;
                    venta.TotalUSD = 0m;
                    venta.TotalVES = 0m;
                    venta.EsCredito = false;
                    venta.FechaVencimiento = null;
                    venta.PedidoId = null;
                    venta.CajaSesionId = null;
                    venta.Pagos.Clear();
                    venta.Detalles.Clear();
                    venta.FormatoEmision = "FORMA_LIBRE";

                _context.Ventas.Add(venta);
                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                    return venta;
                }

                if (venta.ClienteId <= 0) venta.ClienteId = 1;
                if (venta.Detalles == null || !venta.Detalles.Any())
                    throw new Exception("La venta fiscal no tiene líneas detalladas.");

                var numeroFacturaManual = solicitud.NumeroFactura?.Trim();
                if (!string.IsNullOrWhiteSpace(numeroFacturaManual))
                {
                    if (string.Equals(numeroFacturaManual, "S/N", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Las facturas activas (01/02) no pueden registrarse con N° de factura 'S/N'.");

                    var facturaDuplicada = await _context.Ventas.AsNoTracking().AnyAsync(v =>
                        v.EmpresaId == venta.EmpresaId
                        && !v.IsAnulada
                        && v.NumeroFactura != null
                        && v.NumeroFactura.Trim().ToUpper() == numeroFacturaManual.ToUpper());
                    if (facturaDuplicada)
                        throw new InvalidOperationException($"El N° de factura {numeroFacturaManual} ya fue utilizado en una venta activa de esta empresa.");

                    venta.NumeroFactura = numeroFacturaManual;
                }
                else
                {
                    venta.NumeroFactura = await _correlativoService.GenerarSiguienteNumeroVenta(venta.EmpresaId, "Fiscal");
                }
                venta.IsAnulada = false;
                venta.ObservacionAnulacion = null;

                var tasa = venta.TasaDeCambio > 0 ? venta.TasaDeCambio : 1m;

                // CAPTURA EN BOLÍVARES (fiscal en Bs.): el formulario fiscal
                // envía los precios en PrecioUnitarioMonedaExt con TipoMoneda VES.
                // Los Bs. son la VERDAD FISCAL exacta (se congelan tal cual en los
                // campos *MonedaExt); los campos *MonedaBase (USD) se derivan con
                // la tasa para el asiento contable (convención de moneda base del
                // libro). Con TipoMoneda USD se mantiene el flujo clásico: los
                // precios llegan en *MonedaBase y los Bs. se derivan con la tasa.
                var enBolivares = venta.TipoMoneda == "VES" || venta.TipoMoneda == "BS";
                if (enBolivares && tasa <= 1m)
                    throw new Exception("La venta fiscal en Bolívares requiere una tasa de cambio Bs./USD válida (mayor que 1).");

                decimal subtotal = 0m, ivaTotal = 0m;          // moneda base (USD)
                decimal subtotalBs = 0m, ivaTotalBs = 0m;      // Bolívares (Bs.)

                foreach (var detalle in venta.Detalles)
                {
                    if (detalle.Cantidad <= 0)
                        throw new Exception("Cantidad inválida en las líneas de la venta fiscal.");

                    if (detalle.ConceptoOperacionalId.HasValue)
                    {
                        // Línea por CONCEPTO DE INGRESO (declarativa, sin
                        // inventario): valida el concepto (tipo VENTA y de la
                        // misma empresa); su CuentaContable genera el Haber del
                        // asiento contable.
                        var concepto = await _context.ConceptosOperacionales
                            .FirstOrDefaultAsync(c => c.Id == detalle.ConceptoOperacionalId.Value
                                && c.EmpresaId == venta.EmpresaId
                                && c.TipoOperacion == "VENTA")
                            ?? throw new Exception(
                                $"Concepto de ingreso {detalle.ConceptoOperacionalId} inválido para la empresa {venta.EmpresaId}.");
                        detalle.NombreUnidad ??= "SERVICIO";
                    }
                    else
                    {
                        // Línea por PRODUCTO (flujo anterior con maestro de productos)
                        if (string.IsNullOrWhiteSpace(detalle.CodigoProd))
                            throw new Exception("La línea no tiene producto ni concepto de ingreso.");
                        var producto = await _context.Productos
                            .FirstOrDefaultAsync(p => p.CodigoProd == detalle.CodigoProd && p.EmpresaId == venta.EmpresaId)
                            ?? throw new Exception($"Producto {detalle.CodigoProd} no existe en la empresa.");
                        var unidad = await _context.ProductosUnidad
                            .FirstOrDefaultAsync(u => u.IdProductoUnidad == detalle.IdProductoUnidad
                                && u.CodigoProd == detalle.CodigoProd)
                            ?? throw new Exception($"Unidad no encontrada para {detalle.CodigoProd} en esta empresa.");
                        detalle.NombreUnidad = unidad.NombreUnidad;
                    }

                    if (enBolivares)
                    {
                        // VERDAD FISCAL EN Bs.: el precio digitado en el
                        // formulario viaja en PrecioUnitarioMonedaExt y se
                        // congela tal cual (sin derivaciones intermedias).
                        var precioBs = detalle.PrecioUnitarioMonedaExt;
                        if (precioBs <= 0)
                            throw new Exception("Precio unitario (Bs.) inválido en las líneas de la venta fiscal.");

                        var lineaBs = Math.Round(precioBs * detalle.Cantidad, 2);
                        var ivaLineaBs = Math.Round(lineaBs * (detalle.TasaIVA / 100m), 2);

                        detalle.PrecioUnitarioMonedaExt = precioBs;
                        detalle.SubtotalLineaMonedaExt = lineaBs;
                        detalle.IvaLineaMonedaExt = ivaLineaBs;
                        detalle.TotalLineaMonedaExt = lineaBs + ivaLineaBs;

                        // Derivación USD (libro contable) con la tasa del día.
                        var linea = Math.Round(lineaBs / tasa, 2);
                        var ivaLinea = Math.Round(ivaLineaBs / tasa, 2);
                        detalle.PrecioUnitarioMonedaBase = Math.Round(precioBs / tasa, 4);
                        detalle.SubtotalLineaMonedaBase = linea;
                        detalle.TotalLineaMonedaBase = linea + ivaLinea;

                        subtotalBs += lineaBs;
                        ivaTotalBs += ivaLineaBs;
                        subtotal += linea;
                        ivaTotal += ivaLinea;
                    }
                    else
                    {
                        // Captura en USD (moneda base): los Bs. se derivan con
                        // la tasa (flujo clásico anterior a la captura en Bs.).
                        var linea = Math.Round(detalle.PrecioUnitarioMonedaBase * detalle.Cantidad, 2);
                        var ivaLinea = Math.Round(linea * (detalle.TasaIVA / 100m), 2);
                        detalle.SubtotalLineaMonedaBase = linea;
                        detalle.TotalLineaMonedaBase = linea + ivaLinea;
                        detalle.SubtotalLineaMonedaExt = linea * tasa;
                        detalle.IvaLineaMonedaExt = ivaLinea * tasa;
                        detalle.TotalLineaMonedaExt = (linea + ivaLinea) * tasa;

                        subtotal += linea;
                        ivaTotal += ivaLinea;
                    }
                }

                venta.SubtotalMonedaBase = subtotal;
                venta.IvaMonedaBase = ivaTotal;
                venta.TotalMonedaBase = subtotal + ivaTotal;
                if (enBolivares)
                {
                    // Verdad fiscal: Bs. exactos los que digitó el usuario.
                    venta.SubtotalMonedaExt = subtotalBs;
                    venta.IvaMonedaExt = ivaTotalBs;
                    venta.TotalMonedaExt = subtotalBs + ivaTotalBs;
                }
                else
                {
                    venta.SubtotalMonedaExt = subtotal * tasa;
                    venta.IvaMonedaExt = ivaTotal * tasa;
                    venta.TotalMonedaExt = (subtotal + ivaTotal) * tasa;
                }
                venta.TasaDeCambio = tasa;
                venta.TasaDia = tasa;
                venta.TotalUSD = venta.TotalMonedaBase;
                venta.TotalVES = venta.TotalMonedaExt;
                venta.TotalAPagarMonedaBase = Math.Round(venta.TotalMonedaBase, 2, MidpointRounding.AwayFromZero);
                venta.TotalAPagarMonedaExt = Math.Round(venta.TotalMonedaExt, 2, MidpointRounding.AwayFromZero);

                // Validación Cashea (Pago Mixto: Tramo A en Caja + Tramo B Subrogado a Cashea)
                PlanCashea? planCashea = null;
                CasheaConfigEmpresa? configCashea = null;
                if (venta.EsVentaCashea)
                {
                    venta.EsCredito = false;
                    configCashea = await _context.CasheaConfigsEmpresa
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.EmpresaId == venta.EmpresaId && c.Activa);

                    if (venta.PlanCasheaId.HasValue && venta.PlanCasheaId.Value > 0)
                    {
                        planCashea = await _context.PlanesCashea
                            .AsNoTracking()
                            .FirstOrDefaultAsync(p => p.Id == venta.PlanCasheaId.Value && p.EmpresaId == venta.EmpresaId && p.Activo);
                    }
                    else
                    {
                        planCashea = await _context.PlanesCashea
                            .AsNoTracking()
                            .Where(p => p.EmpresaId == venta.EmpresaId && p.Activo)
                            .OrderBy(p => p.Id)
                            .FirstOrDefaultAsync();
                    }

                    var pagadoTramoA = Math.Round(venta.Pagos?.Sum(p => p.MontoMonedaBase) ?? 0m, 2);
                    if (venta.MontoInicialCasheaUSD <= 0m)
                        venta.MontoInicialCasheaUSD = pagadoTramoA > 0m ? pagadoTramoA : 0m;
                    if (venta.MontoFinanciadoCasheaUSD <= 0m)
                        venta.MontoFinanciadoCasheaUSD = Math.Round(venta.TotalMonedaBase - venta.MontoInicialCasheaUSD, 2);

                    if (venta.MontoInicialCasheaUSD < 0m || venta.MontoFinanciadoCasheaUSD <= 0m)
                        throw new InvalidOperationException("En ventas con Cashea el Tramo B (saldo financiado) debe ser mayor a cero.");

                    var sumaTramos = Math.Round(venta.MontoInicialCasheaUSD + venta.MontoFinanciadoCasheaUSD, 2);
                    if (Math.Abs(sumaTramos - venta.TotalMonedaBase) > 0.02m)
                        throw new InvalidOperationException($"Los tramos Cashea ({sumaTramos:0.00}) deben sumar el total de la factura ({venta.TotalMonedaBase:0.00} USD).");

                    if (pagadoTramoA + 0.01m < venta.MontoInicialCasheaUSD)
                        throw new InvalidOperationException($"El pago en caja ({pagadoTramoA:0.00} USD) es menor a la cuota inicial Cashea ({venta.MontoInicialCasheaUSD:0.00} USD).");
                    venta.MontoInicialPagadoUSD = pagadoTramoA;
                    if (venta.MontoInicialCasheaUSD <= 0m && pagadoTramoA <= 0m)
                        venta.CuentaCajaId = null;
                }

                // Si la venta pertenece a una sesión de caja y no trae CuentaCajaId explícita,
                // hereda la cuenta de caja de la sesión (solo si hubo cobro directo en caja).
                var tienePagosFiscalesCaja = venta.Pagos != null && venta.Pagos.Any(p => p.MontoMonedaBase > 0m || p.MontoMonedaExt > 0m);
                if (venta.CajaSesionId.HasValue && !venta.CuentaCajaId.HasValue && !venta.EsCredito && tienePagosFiscalesCaja)
                {
                    var ctaSesion = await _context.CajaSesiones
                        .AsNoTracking()
                        .Where(s => s.Id == venta.CajaSesionId.Value)
                        .Select(s => s.CuentaContableId)
                        .FirstOrDefaultAsync();
                    if (ctaSesion.HasValue)
                        venta.CuentaCajaId = ctaSesion.Value;
                }

                _context.Ventas.Add(venta);
                await ContabilizarVentaEnTransaccionAsync(venta, usuarioId);

                // Cobros de contado:
                // - Con sesión de caja activa: cada VentaPago genera un MovimientoCaja trazable
                //   (PENDIENTE_CIERRE) para agruparse por método de pago al cierre de turno y pasar
                //   a MovimientoBancario consolidado (lote POS, Pago Móvil, Zelle o depósito efectivo).
                // - Sin sesión de caja: solo registra directo en banco si trae CuentaBancariaId explícita.
                if (!venta.EsCredito && venta.Pagos != null && venta.Pagos.Any())
                {
                    var tasaEfec = venta.TasaDeCambio > 0 ? venta.TasaDeCambio : 1m;
                    if (venta.CajaSesionId.HasValue)
                    {
                        foreach (var pago in venta.Pagos)
                        {
                            var metodoNorm = string.IsNullOrWhiteSpace(pago.MetodoPago)
                                ? "EFECTIVO_USD"
                                : pago.MetodoPago.Trim().ToUpperInvariant();
                            var esMonedaUsd = metodoNorm.Contains("USD")
                                || metodoNorm.Contains("ZELLE")
                                || metodoNorm.Contains("METAL");
                            var montoUsd = pago.MontoMonedaBase > 0m
                                ? pago.MontoMonedaBase
                                : Math.Round(pago.MontoMonedaExt / tasaEfec, 2);
                            var montoVes = pago.MontoMonedaExt > 0m
                                && !(esMonedaUsd && tasaEfec > 1.01m && Math.Abs(pago.MontoMonedaExt - montoUsd) <= 0.01m)
                                ? pago.MontoMonedaExt
                                : Math.Round(montoUsd * tasaEfec, 2);
                            if (montoUsd <= 0m && montoVes <= 0m) continue;

                            _context.MovimientosCaja.Add(new MovimientoCaja
                            {
                                EmpresaId = venta.EmpresaId,
                                CajaSesionId = venta.CajaSesionId,
                                Tipo = "INGRESO",
                                MetodoPago = metodoNorm,
                                Moneda = esMonedaUsd ? "USD" : "VES",
                                MontoUSD = Math.Round(montoUsd, 2),
                                MontoVES = Math.Round(montoVes, 2),
                                Referencia = string.IsNullOrWhiteSpace(pago.Referencia) ? null : pago.Referencia.Trim(),
                                OrigenModulo = "VENTA",
                                OrigenId = venta.VentaId,
                                CuentaContableCajaId = venta.CuentaCajaId,
                                CuentaBancariaSugeridaId = pago.CuentaBancariaId,
                                EstadoLiquidacion = "PENDIENTE_CIERRE",
                                Concepto = $"Cobro Fact. #{venta.NumeroFactura} ({pago.MetodoPago})",
                                Fecha = venta.FechaVenta,
                                Usuario = venta.Usuario
                            });
                        }
                        await _context.SaveChangesAsync();
                    }
                    else if (_bancos != null)
                    {
                        foreach (var pago in venta.Pagos)
                        {
                            if (pago.CuentaBancariaId.HasValue)
                            {
                                var montoBsPago = pago.MontoMonedaExt > 0m
                                    ? pago.MontoMonedaExt
                                    : Math.Round(pago.MontoMonedaBase * tasaEfec, 2);
                                if (montoBsPago <= 0m) continue;
                                await _bancos.RegistrarMovimientoAutomaticoAsync(
                                    venta.EmpresaId,
                                    pago.CuentaBancariaId,
                                    null,
                                    venta.AsientoContableId,
                                    venta.FechaVenta,
                                    "INGRESO",
                                    "COBRO_VENTA",
                                    pago.Referencia ?? venta.NumeroFactura,
                                    $"Cobro Fact. #{venta.NumeroFactura} ({pago.MetodoPago})",
                                    "VENTA",
                                    venta.VentaId,
                                    montoBsPago,
                                    tasaEfec,
                                    null,
                                    saveChanges: false);
                            }
                        }
                        await _context.SaveChangesAsync();
                    }
                }
                await transaction.CommitAsync();

                if (_imprentaService != null && string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase))
                {
                    var log = await _imprentaService.TimbrarVentaRecienCreadaAsync(venta.VentaId, venta.EmpresaId);
                    venta.EstadoTimbradoDigital = log.EstadoTimbrado;
                    venta.NumeroControl = log.NumeroControlAsignado ?? venta.NumeroControl;
                    venta.FechaAsignacionControl = log.FechaAsignacionControl;
                    venta.HoraAsignacionControl = log.HoraAsignacionControl;
                    venta.TransaccionIdDigital = log.TransaccionId;
                    venta.MensajeTimbradoDigital = log.MensajeRespuesta;
                    venta.EstadoCorreoDigital = log.EstadoCorreo;
                }

                return venta;
            }
            catch (InvalidOperationException)
            {
                // Reglas de negocio tipadas (p. ej. «fecha ∈ periodo ABIERTO»):
                // se propagan sin envolver para que el controller responda 400
                // con el mensaje claro.
                await transaction.RollbackAsync();
                throw;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                throw new Exception($"Error al registrar la venta fiscal: {ex.Message}", ex);
            }
        }

        private async Task ContabilizarVentaEnTransaccionAsync(Venta venta, int usuarioId)
        {
            var resultado = await _motor.GenerarAsientoVentaAsync(venta, usuarioId);
            if (!resultado.Generada)
            {
                var detalle = resultado.Advertencia ?? resultado.Mensaje;
                throw new InvalidOperationException(
                    $"La factura no se registró porque no se pudo generar su asiento contable automáticamente. {detalle}");
            }
        }

        public async Task<SaldoAjusteFacturaDto> ObtenerSaldosAjusteFacturaAsync(
            int facturaId,
            int empresaId,
            string? usuarioActual = null)
        {
            var factura = await _context.Ventas
                .AsNoTracking()
                .Include(v => v.Cliente)
                .Include(v => v.Pagos)
                .Include(v => v.Detalles)
                    .ThenInclude(d => d.Producto)
                .FirstOrDefaultAsync(v => v.VentaId == facturaId && v.EmpresaId == empresaId);

            if (factura == null)
                throw new InvalidOperationException("La factura origen no existe en esta empresa.");

            var tipoDoc = (factura.TipoDocumento ?? "FAC").Trim().ToUpperInvariant();
            if (tipoDoc != "FAC")
                throw new InvalidOperationException("Solo se pueden consultar saldos de ajuste sobre una Factura (FAC).");

            var estadoFiscal = string.IsNullOrWhiteSpace(factura.EstadoFiscal)
                ? (factura.IsAnulada ? "ANULADA_FISICA" : "EMITIDA")
                : factura.EstadoFiscal.Trim().ToUpperInvariant();

            var notasPrevias = await _context.Ventas
                .AsNoTracking()
                .Include(n => n.Detalles)
                .Where(n => n.EmpresaId == empresaId
                    && n.FacturaOrigenId == facturaId
                    && !n.IsAnulada
                    && (n.TipoDocumento == "NC" || n.TipoDocumento == "ND"))
                .OrderBy(n => n.FechaVenta)
                .ThenBy(n => n.VentaId)
                .ToListAsync();

            var idsNcRevertidas = notasPrevias
                .Where(n => n.TipoDocumento == "ND" && n.NotaRevertidaId.HasValue)
                .Select(n => n.NotaRevertidaId!.Value)
                .ToHashSet();

            var notasNcActivas = notasPrevias.Where(n => n.TipoDocumento == "NC").ToList();
            var notasNdReverso = notasPrevias.Where(n => n.TipoDocumento == "ND" && n.TipoAjuste == "REVERSO_NC").ToList();

            var detalleIds = factura.Detalles.Select(d => d.IdDetalle).ToList();
            var liquidadosSet = (detalleIds.Count > 0
                ? await _context.LiquidacionesMedicosDetalles
                    .AsNoTracking()
                    .Include(ld => ld.LiquidacionMedico)
                    .Where(ld => detalleIds.Contains(ld.VentaDetalleId)
                        && ld.LiquidacionMedico != null
                        && ld.LiquidacionMedico.Estado != "Anulada")
                    .Select(ld => ld.VentaDetalleId)
                    .ToListAsync()
                : new List<int>()).ToHashSet();
            var tieneHonLiq = liquidadosSet.Count > 0;

            var detallesDto = new List<SaldoAjusteDetalleDto>();
            decimal totalAcreditadoNetoUsd = 0m;
            decimal totalAcreditadoNetoBs = 0m;

            foreach (var d in factura.Detalles.OrderBy(x => x.IdDetalle))
            {
                // Las NC de tipo DESCUENTO reducen monto sin consumir unidades físicas facturadas.
                var linNc = notasNcActivas
                    .SelectMany(n => n.Detalles.Select(nd => new { Nota = n, Det = nd }))
                    .Where(x => x.Det.DetalleOrigenId == d.IdDetalle)
                    .ToList();

                var linNdRev = notasNdReverso
                    .SelectMany(n => n.Detalles.Select(nd => new { Nota = n, Det = nd }))
                    .Where(x => x.Det.DetalleOrigenId == d.IdDetalle)
                    .ToList();

                var cantAcred = Math.Round(linNc
                    .Where(x => !string.Equals(x.Nota.TipoAjuste, "DESCUENTO", StringComparison.OrdinalIgnoreCase))
                    .Sum(x => x.Det.Cantidad), 4);
                var cantRev = Math.Round(linNdRev
                    .Where(x => !string.Equals(x.Nota.TipoAjuste, "DESCUENTO", StringComparison.OrdinalIgnoreCase))
                    .Sum(x => x.Det.Cantidad), 4);
                var cantDisp = Math.Max(0m, Math.Round(d.Cantidad - cantAcred + cantRev, 4));

                var subAcredUsd = Math.Round(linNc.Sum(x => x.Det.SubtotalLineaMonedaBase), 4);
                var subRevUsd = Math.Round(linNdRev.Sum(x => x.Det.SubtotalLineaMonedaBase), 4);
                var subDispUsd = Math.Max(0m, Math.Round(d.SubtotalLineaMonedaBase - subAcredUsd + subRevUsd, 2));

                var totAcredUsd = Math.Round(linNc.Sum(x => x.Det.TotalLineaMonedaBase), 4);
                var totRevUsd = Math.Round(linNdRev.Sum(x => x.Det.TotalLineaMonedaBase), 4);
                var totDispUsd = Math.Max(0m, Math.Round(d.TotalLineaMonedaBase - totAcredUsd + totRevUsd, 2));

                var subAcredBs = Math.Round(linNc.Sum(x => x.Det.SubtotalLineaMonedaExt), 4);
                var subRevBs = Math.Round(linNdRev.Sum(x => x.Det.SubtotalLineaMonedaExt), 4);
                var subDispBs = Math.Max(0m, Math.Round(d.SubtotalLineaMonedaExt - subAcredBs + subRevBs, 2));

                var totAcredBs = Math.Round(linNc.Sum(x => x.Det.TotalLineaMonedaExt), 4);
                var totRevBs = Math.Round(linNdRev.Sum(x => x.Det.TotalLineaMonedaExt), 4);
                var totDispBs = Math.Max(0m, Math.Round(d.TotalLineaMonedaExt - totAcredBs + totRevBs, 2));

                totalAcreditadoNetoUsd += Math.Max(0m, totAcredUsd - totRevUsd);
                totalAcreditadoNetoBs += Math.Max(0m, totAcredBs - totRevBs);

                var descReal = !string.IsNullOrWhiteSpace(d.DescripcionSnapshot)
                    && !string.Equals(d.DescripcionSnapshot.Trim(), (d.CodigoProd ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                    ? d.DescripcionSnapshot.Trim()
                    : (!string.IsNullOrWhiteSpace(d.Producto?.Descripcion)
                        ? d.Producto.Descripcion
                        : (!string.IsNullOrWhiteSpace(d.DescripcionFiscal) ? d.DescripcionFiscal : (d.CodigoProd ?? "Ítem")));

                detallesDto.Add(new SaldoAjusteDetalleDto
                {
                    IdDetalle = d.IdDetalle,
                    CodigoProd = d.CodigoProd,
                    IdProductoUnidad = d.IdProductoUnidad,
                    Descripcion = descReal,
                    NombreUnidad = d.NombreUnidad,
                    CantidadFacturada = d.Cantidad,
                    CantidadAcreditadaNC = cantAcred,
                    CantidadRevertidaND = cantRev,
                    CantidadDisponible = cantDisp,
                    PrecioUnitarioUSD = d.PrecioUnitarioMonedaBase,
                    PrecioUnitarioBs = d.PrecioUnitarioMonedaExt,
                    TasaIVA = d.TasaIVA,
                    SubtotalFacturadoUSD = d.SubtotalLineaMonedaBase,
                    SubtotalAcreditadoNCUSD = subAcredUsd,
                    SubtotalRevertidoNDUSD = subRevUsd,
                    SubtotalDisponibleUSD = subDispUsd,
                    TotalFacturadoUSD = d.TotalLineaMonedaBase,
                    TotalDisponibleUSD = totDispUsd,
                    SubtotalFacturadoBs = d.SubtotalLineaMonedaExt,
                    SubtotalDisponibleBs = subDispBs,
                    TotalDisponibleBs = totDispBs,
                    EsCuentaDeTerceros = d.EsCuentaDeTerceros,
                    MedicoId = d.MedicoId,
                    MedicoNombre = d.MedicoNombre,
                    MedicoRif = d.MedicoRif,
                    NaturalezaItem = d.NaturalezaItem,
                    CategoriaFiscalClinica = d.CategoriaFiscalClinica,
                    EsInsumoDescartable = d.EsInsumoDescartable,
                    ControlaInventario = d.Producto?.ControlaInventario ?? false,
                    EstaLiquidadoMedico = liquidadosSet.Contains(d.IdDetalle)
                });
            }

            var lotesCerradosIds = await _context.LotesLiquidacionCashea
                .AsNoTracking()
                .Where(l => l.EmpresaId == empresaId && l.Estado != "BORRADOR")
                .Select(l => l.Id)
                .ToListAsync();

            var tieneLoteCasheaCerrado = await _context.OrdenesCashea
                .AsNoTracking()
                .AnyAsync(o => o.EmpresaId == empresaId
                    && o.VentaId == facturaId
                    && (o.Estado == "LIQUIDADA"
                        || (o.LoteLiquidacionCasheaId.HasValue && lotesCerradosIds.Contains(o.LoteLiquidacionCasheaId.Value))));

            var saldoCxcUsd = await _context.CuentasPorCobrar
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.VentaId == facturaId && c.Estado != "Anulada")
                .SumAsync(c => (decimal?)c.SaldoPendienteUSD) ?? 0m;

            var clavesSistema = new[] { "ANTICIPOS_PACIENTES", "REEMBOLSOS_POR_PAGAR", "DEVOLUCIONES_DESCUENTOS_VENTAS", "DEVOLUCION_CONTADO_CAJA" };
            var conceptosSis = await _context.ConceptosOperacionales
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.TipoOperacion == "SISTEMA" && clavesSistema.Contains(c.NombreConcepto))
                .ToListAsync();
            var cajaAbierta = await _context.CajaSesiones
                .AsNoTracking()
                .AnyAsync(s => s.IsAbierta
                    && s.EmpresaId == empresaId
                    && (string.IsNullOrWhiteSpace(usuarioActual) || s.Usuario == usuarioActual));

            var metodosOriginales = new List<MetodoPagoOriginalDto>();
            if (factura.Pagos != null && factura.Pagos.Count > 0)
            {
                foreach (var p in factura.Pagos)
                {
                    var mNorm = string.IsNullOrWhiteSpace(p.MetodoPago) ? "EFECTIVO_USD" : p.MetodoPago.Trim().ToUpperInvariant();
                    var esUsd = IgtfHelper.EsMetodoGravadoIgtf(mNorm);
                    metodosOriginales.Add(new MetodoPagoOriginalDto
                    {
                        MetodoPago = mNorm,
                        Moneda = esUsd ? "USD" : "VES",
                        MontoUSD = Math.Round(p.MontoMonedaBase, 2),
                        MontoVES = Math.Round(p.MontoMonedaExt, 2),
                        CuentaBancariaId = p.CuentaBancariaId,
                        Referencia = p.Referencia
                    });
                }
            }
            else if (!factura.EsCredito)
            {
                var mDef = !string.IsNullOrWhiteSpace(factura.MetodoPago)
                    ? factura.MetodoPago.Trim().ToUpperInvariant()
                    : "EFECTIVO_USD";
                var esUsd = IgtfHelper.EsMetodoGravadoIgtf(mDef) || !mDef.Contains("VES");
                metodosOriginales.Add(new MetodoPagoOriginalDto
                {
                    MetodoPago = mDef,
                    Moneda = esUsd ? "USD" : "VES",
                    MontoUSD = Math.Round(factura.TotalMonedaBase, 2),
                    MontoVES = Math.Round(factura.TotalMonedaExt, 2)
                });
            }
            var cuentasEmpresa = await _context.CuentasContables
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId)
                .ToListAsync();
            var cuentasPorId = cuentasEmpresa.ToDictionary(c => c.Id);
            var cuentasPorCod = cuentasEmpresa
                .GroupBy(c => (c.CodigoCuenta ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var cuentasSistemaExcedente = clavesSistema.Select(clave =>
            {
                var con = conceptosSis.FirstOrDefault(x => string.Equals(x.NombreConcepto, clave, StringComparison.OrdinalIgnoreCase));
                CuentaContable? cta = null;
                if (con != null)
                {
                    if (con.CuentaContableId.HasValue)
                        cuentasPorId.TryGetValue(con.CuentaContableId.Value, out cta);
                    if (cta == null && !string.IsNullOrWhiteSpace(con.CuentaContable))
                        cuentasPorCod.TryGetValue(con.CuentaContable.Trim(), out cta);
                }
                return new CuentaSistemaExcedenteDto
                {
                    ClaveSistema = clave,
                    CuentaContableId = cta?.Id ?? con?.CuentaContableId,
                    CodigoCuenta = cta?.CodigoCuenta ?? con?.CuentaContable,
                    NombreCuenta = cta?.NombreCuenta,
                    Valida = cta != null && cta.Activa && cta.EsMovimiento
                };
            }).ToList();

            return new SaldoAjusteFacturaDto
            {
                VentaId = factura.VentaId,
                EmpresaId = factura.EmpresaId,
                TipoDocumento = tipoDoc,
                EstadoFiscal = estadoFiscal,
                NumeroFactura = factura.NumeroFactura,
                NumeroControl = factura.NumeroControl,
                FechaVenta = factura.FechaVenta,
                TasaDeCambio = factura.TasaDeCambio,
                EmisionResumidaClinica = factura.EmisionResumidaClinica,
                ContieneTerceros = factura.ContieneTerceros,
                FormatoEmision = factura.FormatoEmision,
                SubtotalMonedaBase = factura.SubtotalMonedaBase,
                IvaMonedaBase = factura.IvaMonedaBase,
                TotalMonedaBase = factura.TotalMonedaBase,
                SubtotalMonedaExt = factura.SubtotalMonedaExt,
                IvaMonedaExt = factura.IvaMonedaExt,
                TotalMonedaExt = factura.TotalMonedaExt,
                SaldoDisponibleUSD = Math.Max(0m, Math.Round(factura.TotalMonedaBase - totalAcreditadoNetoUsd, 2)),
                SaldoDisponibleBs = Math.Max(0m, Math.Round(factura.TotalMonedaExt - totalAcreditadoNetoBs, 2)),
                ClienteId = factura.ClienteId,
                ClienteNombre = factura.Cliente?.Nombre ?? string.Empty,
                ClienteRif = factura.Cliente?.Rif,
                ClienteTipoIdentificacion = factura.Cliente?.TipoIdentificacion,
                ClienteDireccion = factura.Cliente?.Direccion,
                Paciente = factura.Paciente,
                CedulaHistoria = factura.CedulaHistoria,
                EsCredito = factura.EsCredito,
                EsVentaMixta = factura.EsVentaMixta,
                EsVentaCashea = factura.EsVentaCashea,
                SaldoPendienteCxCUSD = Math.Round(saldoCxcUsd, 2),
                TieneHonorariosLiquidados = tieneHonLiq,
                TieneLoteCasheaCerrado = tieneLoteCasheaCerrado,
                CajaAbierta = cajaAbierta,
                MetodosPagoOriginales = metodosOriginales,
                CuentasSistemaExcedente = cuentasSistemaExcedente,
                Detalles = detallesDto,
                NotasPrevias = notasPrevias.Select(n => new NotaAjusteResumenDto
                {
                    VentaId = n.VentaId,
                    TipoDocumento = n.TipoDocumento,
                    TipoAjuste = n.TipoAjuste,
                    NumeroFactura = n.NumeroFactura,
                    NumeroControl = n.NumeroControl,
                    FechaVenta = n.FechaVenta,
                    TotalMonedaBase = n.TotalMonedaBase,
                    TotalMonedaExt = n.TotalMonedaExt,
                    MotivoAjuste = n.MotivoAjuste,
                    DestinoExcedenteNC = n.DestinoExcedenteNC,
                    FueRevertida = n.TipoDocumento == "NC" && idsNcRevertidas.Contains(n.VentaId)
                }).ToList()
            };
        }

        public async Task<Venta> EmitirNotaAjusteAsync(
            CrearNotaAjusteVentaDto dto,
            int usuarioId,
            string usuarioNombre,
            string? usuarioSupervisor = null)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.FacturaOrigenId <= 0)
                throw new InvalidOperationException("EmpresaId y FacturaOrigenId son obligatorios.");

            var tipoDoc = (dto.TipoDocumento ?? string.Empty).Trim().ToUpperInvariant();
            if (tipoDoc != "NC" && tipoDoc != "ND")
                throw new InvalidOperationException("TipoDocumento debe ser 'NC' o 'ND'.");

            var tipoAjuste = (dto.TipoAjuste ?? string.Empty).Trim().ToUpperInvariant();
            var ajustesNc = new[] { "ANULACION_TOTAL", "ANULACION_PARCIAL", "DESCUENTO" };
            var ajustesNd = new[] { "CARGO_ADICIONAL", "REVERSO_NC", "DIFERENCIAL_CAMBIARIO" };

            if (tipoDoc == "NC" && !ajustesNc.Contains(tipoAjuste))
                throw new InvalidOperationException("Una Nota de Crédito solo admite TipoAjuste ANULACION_TOTAL, ANULACION_PARCIAL o DESCUENTO.");
            if (tipoDoc == "ND" && !ajustesNd.Contains(tipoAjuste))
                throw new InvalidOperationException("Una Nota de Débito nunca anula facturas; solo admite CARGO_ADICIONAL, REVERSO_NC o DIFERENCIAL_CAMBIARIO.");

            if (string.IsNullOrWhiteSpace(dto.MotivoAjuste))
                throw new InvalidOperationException("El motivo fiscal de la Nota de Crédito/Débito es obligatorio.");

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var facturaOrigen = await _context.Ventas
                    .Include(v => v.Cliente)
                    .Include(v => v.Pagos)
                    .Include(v => v.Detalles)
                    .FirstOrDefaultAsync(v => v.VentaId == dto.FacturaOrigenId && v.EmpresaId == dto.EmpresaId);

                if (facturaOrigen == null)
                    throw new InvalidOperationException("La factura origen no existe en esta empresa.");

                if (!facturaOrigen.EsDocumentoFiscal
                    || string.Equals(facturaOrigen.FormatoEmision, "TICKET_NO_FISCAL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(facturaOrigen.EstadoFiscal, "NO_FISCAL", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Los tickets no fiscales se anulan directamente; no requieren Nota de Crédito o Débito fiscal SENIAT.");

                if (!string.Equals(facturaOrigen.TipoDocumento ?? "FAC", "FAC", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("No se puede emitir una NC/ND sobre otra Nota; seleccione la factura original.");

                var estadoOrigen = string.IsNullOrWhiteSpace(facturaOrigen.EstadoFiscal)
                    ? (facturaOrigen.IsAnulada ? "ANULADA_FISICA" : "EMITIDA")
                    : facturaOrigen.EstadoFiscal.Trim().ToUpperInvariant();

                if (facturaOrigen.IsAnulada || estadoOrigen == "ANULADA_FISICA")
                    throw new InvalidOperationException("La factura origen fue anulada físicamente y no admite Notas de Crédito ni de Débito.");

                if (estadoOrigen == "ANULADA_NC")
                {
                    if (tipoDoc == "NC")
                        throw new InvalidOperationException("La factura ya fue anulada al 100% por una Nota de Crédito previa. Solo se permite una Nota de Débito de reverso si la NC fue emitida por error.");
                    if (tipoAjuste != "REVERSO_NC")
                        throw new InvalidOperationException("Sobre una factura en estado ANULADA_NC únicamente se permite emitir una ND con TipoAjuste = REVERSO_NC.");
                }
                else if (estadoOrigen != "EMITIDA")
                {
                    throw new InvalidOperationException($"Estado fiscal inválido en factura origen ({estadoOrigen}).");
                }

                var formatoNota = string.IsNullOrWhiteSpace(dto.FormatoEmision)
                    ? facturaOrigen.FormatoEmision
                    : dto.FormatoEmision.Trim().ToUpperInvariant();
                var esMaquinaFiscalNota = string.Equals(formatoNota, "MAQUINA_FISCAL", StringComparison.OrdinalIgnoreCase);

                // Validar unicidad de NumeroControl dentro de la empresa (comparte talonario Forma Libre; omitido en MAQUINA_FISCAL)
                string? numeroControlNorm = null;
                if (!esMaquinaFiscalNota && !string.IsNullOrWhiteSpace(dto.NumeroControl))
                {
                    numeroControlNorm = dto.NumeroControl.Trim();
                    var controlDuplicado = await _context.Ventas
                        .AsNoTracking()
                        .AnyAsync(v => v.EmpresaId == dto.EmpresaId
                            && v.NumeroControl != null
                            && v.NumeroControl.Trim() == numeroControlNorm);
                    if (controlDuplicado)
                        throw new InvalidOperationException($"El N° de Control '{numeroControlNorm}' ya fue utilizado en otro documento fiscal de esta empresa.");
                }

                var saldos = await ObtenerSaldosAjusteFacturaAsync(facturaOrigen.VentaId, dto.EmpresaId, usuarioNombre);
                var saldosPorDetalle = saldos.Detalles.ToDictionary(d => d.IdDetalle);
                var detallesOrigenMap = facturaOrigen.Detalles.ToDictionary(d => d.IdDetalle);

                // Tasa BCV: NC y ND Reverso bloquean obligatoriamente la tasa de la factura origen;
                // ND CARGO_ADICIONAL permite usar la tasa histórica (default true) o la tasa del día.
                bool usaTasaHistorica;
                decimal tasaAplicada;
                if (tipoDoc == "NC" || tipoAjuste == "REVERSO_NC")
                {
                    usaTasaHistorica = true;
                    tasaAplicada = facturaOrigen.TasaDeCambio > 0m ? facturaOrigen.TasaDeCambio : 1m;
                }
                else if (tipoAjuste == "DIFERENCIAL_CAMBIARIO")
                {
                    usaTasaHistorica = false;
                    tasaAplicada = dto.TasaPagoDiferencial.HasValue && dto.TasaPagoDiferencial.Value > 0m
                        ? dto.TasaPagoDiferencial.Value
                        : (dto.TasaDeCambio.HasValue && dto.TasaDeCambio.Value > 0m ? dto.TasaDeCambio.Value : facturaOrigen.TasaDeCambio);
                }
                else
                {
                    usaTasaHistorica = dto.UsarTasaHistoricaOrigen ?? true;
                    if (usaTasaHistorica)
                    {
                        tasaAplicada = facturaOrigen.TasaDeCambio > 0m ? facturaOrigen.TasaDeCambio : 1m;
                    }
                    else
                    {
                        tasaAplicada = dto.TasaDeCambio.HasValue && dto.TasaDeCambio.Value > 0m
                            ? dto.TasaDeCambio.Value
                            : await _context.TasaDeCambio.AsNoTracking()
                                .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES" && (t.EmpresaId == dto.EmpresaId || t.EmpresaId == null))
                                .OrderByDescending(t => t.EmpresaId == dto.EmpresaId)
                                .ThenByDescending(t => t.FechaVigencia)
                                .Select(t => t.Tasa)
                                .FirstOrDefaultAsync();
                        if (tasaAplicada <= 0m)
                            tasaAplicada = facturaOrigen.TasaDeCambio > 0m ? facturaOrigen.TasaDeCambio : 1m;
                    }
                }
                if (tasaAplicada <= 0m) tasaAplicada = 1m;

                Venta? notaRevertida = null;
                if (tipoDoc == "ND" && tipoAjuste == "REVERSO_NC")
                {
                    if (!dto.NotaRevertidaId.HasValue || dto.NotaRevertidaId.Value <= 0)
                        throw new InvalidOperationException("Para emitir una ND por reverso de NC debe indicar NotaRevertidaId.");

                    notaRevertida = await _context.Ventas
                        .Include(n => n.Detalles)
                        .FirstOrDefaultAsync(n => n.VentaId == dto.NotaRevertidaId.Value
                            && n.EmpresaId == dto.EmpresaId
                            && n.FacturaOrigenId == facturaOrigen.VentaId
                            && n.TipoDocumento == "NC"
                            && !n.IsAnulada);

                    if (notaRevertida == null)
                        throw new InvalidOperationException("La Nota de Crédito indicada para revertir no existe o no corresponde a esta factura.");

                    var yaRevertida = await _context.Ventas
                        .AsNoTracking()
                        .AnyAsync(n => n.EmpresaId == dto.EmpresaId
                            && n.NotaRevertidaId == notaRevertida.VentaId
                            && n.TipoDocumento == "ND"
                            && !n.IsAnulada);
                    if (yaRevertida)
                        throw new InvalidOperationException($"La Nota de Crédito #{notaRevertida.NumeroFactura} ya fue revertida previamente.");

                    tasaAplicada = notaRevertida.TasaDeCambio > 0m ? notaRevertida.TasaDeCambio : tasaAplicada;
                }

                var nuevasLineas = new List<VentaDetalle>();

                if (tipoDoc == "NC" && tipoAjuste == "ANULACION_TOTAL")
                {
                    if (saldos.SaldoDisponibleUSD <= 0.005m)
                        throw new InvalidOperationException("La factura no tiene saldo disponible para acreditar.");

                    foreach (var sDet in saldos.Detalles)
                    {
                        var orig = detallesOrigenMap[sDet.IdDetalle];
                        var sinNcPrevias = sDet.CantidadAcreditadaNC == 0m && sDet.SubtotalAcreditadoNCUSD == 0m;
                        if (!sinNcPrevias && sDet.SubtotalDisponibleUSD <= 0.005m && sDet.CantidadDisponible <= 0.0001m)
                            continue;

                        var cant = sinNcPrevias
                            ? orig.Cantidad
                            : (sDet.CantidadDisponible > 0m ? sDet.CantidadDisponible : 1m);
                        var subUsd = sinNcPrevias ? orig.SubtotalLineaMonedaBase : sDet.SubtotalDisponibleUSD;
                        var totUsd = sinNcPrevias ? orig.TotalLineaMonedaBase : sDet.TotalDisponibleUSD;
                        var subBs = sinNcPrevias ? orig.SubtotalLineaMonedaExt : sDet.SubtotalDisponibleBs;
                        var totBs = sinNcPrevias ? orig.TotalLineaMonedaExt : sDet.TotalDisponibleBs;
                        var ivaBs = Math.Max(0m, Math.Round(totBs - subBs, 2));
                        var pUnitUsd = cant > 0m ? Math.Round(subUsd / cant, 4) : subUsd;
                        var pUnitBs = cant > 0m ? Math.Round(subBs / cant, 4) : subBs;

                        nuevasLineas.Add(CrearDetalleHeredado(orig, cant, pUnitUsd, subUsd, totUsd, pUnitBs, subBs, ivaBs, totBs));
                    }
                }
                else if (tipoDoc == "NC" && (tipoAjuste == "ANULACION_PARCIAL" || tipoAjuste == "DESCUENTO"))
                {
                    if (dto.Lineas == null || dto.Lineas.Count == 0)
                        throw new InvalidOperationException("Debe especificar al menos un renglón de la factura para acreditar.");

                    foreach (var lin in dto.Lineas)
                    {
                        if (!lin.DetalleOrigenId.HasValue || !saldosPorDetalle.TryGetValue(lin.DetalleOrigenId.Value, out var sDet))
                            throw new InvalidOperationException("Cada renglón de NC debe referenciar una línea válida de la factura origen.");

                        var orig = detallesOrigenMap[sDet.IdDetalle];
                        decimal cant, pUnitUsd, subUsd, ivaUsd, totUsd, pUnitBs, subBs, ivaBs, totBs;

                        if (tipoAjuste == "ANULACION_PARCIAL")
                        {
                            cant = Math.Round(lin.Cantidad, 4);
                            if (cant <= 0m)
                                throw new InvalidOperationException($"La cantidad a acreditar para '{sDet.Descripcion}' debe ser mayor que cero.");
                            if (cant > sDet.CantidadDisponible + 0.0001m)
                                throw new InvalidOperationException($"Control anti-sobregiro: intenta acreditar {cant:N2} unidades de '{sDet.Descripcion}', pero solo quedan {sDet.CantidadDisponible:N2} disponibles.");

                            var pOrig = orig.Cantidad > 0m
                                ? Math.Round(orig.SubtotalLineaMonedaBase / orig.Cantidad, 4)
                                : orig.PrecioUnitarioMonedaBase;
                            pUnitUsd = pOrig;
                            subUsd = Math.Round(cant * pUnitUsd, 2);
                            if (subUsd > sDet.SubtotalDisponibleUSD + 0.01m)
                                throw new InvalidOperationException($"Control anti-sobregiro: el subtotal a acreditar (${subUsd:N2}) en '{sDet.Descripcion}' supera el saldo disponible (${sDet.SubtotalDisponibleUSD:N2}).");
                            subUsd = Math.Min(subUsd, sDet.SubtotalDisponibleUSD);
                            ivaUsd = orig.TasaIVA > 0m ? Math.Round(subUsd * (orig.TasaIVA / 100m), 2) : 0m;
                            totUsd = Math.Round(subUsd + ivaUsd, 2);

                            subBs = Math.Min(sDet.SubtotalDisponibleBs, Math.Round(subUsd * tasaAplicada, 2));
                            ivaBs = orig.TasaIVA > 0m ? Math.Round(subBs * (orig.TasaIVA / 100m), 2) : 0m;
                            totBs = Math.Round(subBs + ivaBs, 2);
                            pUnitBs = cant > 0m ? Math.Round(subBs / cant, 4) : subBs;
                        }
                        else // DESCUENTO
                        {
                            decimal montoDescUsd = 0m;
                            if (lin.PorcentajeDescuento.HasValue && lin.PorcentajeDescuento.Value > 0m)
                            {
                                if (lin.PorcentajeDescuento.Value > 100m)
                                    throw new InvalidOperationException("El porcentaje de descuento no puede superar 100%.");
                                montoDescUsd = Math.Round(sDet.SubtotalDisponibleUSD * (lin.PorcentajeDescuento.Value / 100m), 2);
                            }
                            else if (lin.MontoAjusteUSD.HasValue)
                            {
                                montoDescUsd = Math.Round(lin.MontoAjusteUSD.Value, 2);
                            }

                            if (montoDescUsd <= 0m)
                                throw new InvalidOperationException($"Indique un monto o % de descuento válido para '{sDet.Descripcion}'.");
                            if (montoDescUsd > sDet.SubtotalDisponibleUSD + 0.01m)
                                throw new InvalidOperationException($"Control anti-sobregiro: el descuento (${montoDescUsd:N2}) en '{sDet.Descripcion}' supera el saldo disponible (${sDet.SubtotalDisponibleUSD:N2}).");

                            cant = 1m;
                            subUsd = Math.Min(montoDescUsd, sDet.SubtotalDisponibleUSD);
                            pUnitUsd = subUsd;
                            ivaUsd = orig.TasaIVA > 0m ? Math.Round(subUsd * (orig.TasaIVA / 100m), 2) : 0m;
                            totUsd = Math.Round(subUsd + ivaUsd, 2);

                            subBs = Math.Min(sDet.SubtotalDisponibleBs, Math.Round(subUsd * tasaAplicada, 2));
                            ivaBs = orig.TasaIVA > 0m ? Math.Round(subBs * (orig.TasaIVA / 100m), 2) : 0m;
                            totBs = Math.Round(subBs + ivaBs, 2);
                            pUnitBs = subBs;
                        }

                        var detHeredado = CrearDetalleHeredado(orig, cant, pUnitUsd, subUsd, totUsd, pUnitBs, subBs, ivaBs, totBs);
                        if (tipoAjuste == "DESCUENTO")
                        {
                            detHeredado.DescripcionSnapshot = $"Descuento sobre: {sDet.Descripcion}";
                            detHeredado.ReingresaInventario = false;
                        }
                        else
                        {
                            detHeredado.ReingresaInventario = lin.ReingresaInventario ?? true;
                        }
                        nuevasLineas.Add(detHeredado);
                    }
                }
                else if (tipoDoc == "ND" && tipoAjuste == "REVERSO_NC" && notaRevertida != null)
                {
                    foreach (var dNc in notaRevertida.Detalles.OrderBy(x => x.IdDetalle))
                    {
                        var orig = dNc.DetalleOrigenId.HasValue && detallesOrigenMap.TryGetValue(dNc.DetalleOrigenId.Value, out var o)
                            ? o
                            : dNc;
                        var ivaBs = Math.Round(dNc.IvaLineaMonedaExt, 2);
                        var detRev = CrearDetalleHeredado(
                            orig,
                            dNc.Cantidad,
                            dNc.PrecioUnitarioMonedaBase,
                            dNc.SubtotalLineaMonedaBase,
                            dNc.TotalLineaMonedaBase,
                            dNc.PrecioUnitarioMonedaExt,
                            dNc.SubtotalLineaMonedaExt,
                            ivaBs,
                            dNc.TotalLineaMonedaExt);
                        detRev.DetalleOrigenId = dNc.DetalleOrigenId ?? orig.IdDetalle;
                        detRev.ReingresaInventario = dNc.ReingresaInventario;
                        detRev.DescripcionSnapshot = $"Reverso NC #{notaRevertida.NumeroFactura}: {dNc.DescripcionSnapshot ?? orig.DescripcionSnapshot}";
                        nuevasLineas.Add(detRev);
                    }
                }
                else if (tipoDoc == "ND" && tipoAjuste == "CARGO_ADICIONAL")
                {
                    if (dto.Lineas == null || dto.Lineas.Count == 0)
                        throw new InvalidOperationException("Debe agregar al menos un renglón para la Nota de Débito.");

                    foreach (var lin in dto.Lineas)
                    {
                        var cant = Math.Round(lin.Cantidad, 4);
                        if (cant <= 0m)
                            throw new InvalidOperationException("La cantidad del cargo en ND debe ser mayor que cero.");

                        if (lin.DetalleOrigenId.HasValue && detallesOrigenMap.TryGetValue(lin.DetalleOrigenId.Value, out var orig))
                        {
                            var pUnitUsd = Math.Round(lin.PrecioUnitarioUSD ?? orig.PrecioUnitarioMonedaBase, 4);
                            if (pUnitUsd <= 0m)
                                throw new InvalidOperationException("El precio o diferencia del renglón en ND debe ser mayor que cero.");
                            var subUsd = Math.Round(cant * pUnitUsd, 2);
                            var ivaUsd = orig.TasaIVA > 0m ? Math.Round(subUsd * (orig.TasaIVA / 100m), 2) : 0m;
                            var totUsd = Math.Round(subUsd + ivaUsd, 2);
                            var subBs = Math.Round(subUsd * tasaAplicada, 2);
                            var ivaBs = orig.TasaIVA > 0m ? Math.Round(subBs * (orig.TasaIVA / 100m), 2) : 0m;
                            var totBs = Math.Round(subBs + ivaBs, 2);
                            var pUnitBs = Math.Round(pUnitUsd * tasaAplicada, 4);

                            var detCargo = CrearDetalleHeredado(orig, cant, pUnitUsd, subUsd, totUsd, pUnitBs, subBs, ivaBs, totBs);
                            if (!string.IsNullOrWhiteSpace(lin.Descripcion))
                                detCargo.DescripcionSnapshot = lin.Descripcion.Trim();
                            nuevasLineas.Add(detCargo);
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(lin.CodigoProd) || !lin.IdProductoUnidad.HasValue)
                                throw new InvalidOperationException("Los ítems nuevos en ND requieren CodigoProd e IdProductoUnidad válidos.");

                            var prod = await _context.Productos
                                .FirstOrDefaultAsync(p => p.CodigoProd == lin.CodigoProd.Trim() && p.EmpresaId == dto.EmpresaId);
                            if (prod == null)
                                throw new InvalidOperationException($"Producto {lin.CodigoProd} no existe.");

                            var uni = await _context.ProductosUnidad
                                .FirstOrDefaultAsync(u => u.IdProductoUnidad == lin.IdProductoUnidad.Value && u.CodigoProd == prod.CodigoProd);
                            if (uni == null)
                                throw new InvalidOperationException($"Unidad de medida inválida para {prod.CodigoProd}.");

                            var tasaIva = await _context.TasasIVA
                                .AsNoTracking()
                                .Where(t => t.IdTasaIVA == prod.IdTasaIVA)
                                .Select(t => t.Porcentaje)
                                .FirstOrDefaultAsync();

                            var pUnitUsd = Math.Round(lin.PrecioUnitarioUSD ?? uni.PrecioMonedaBase ?? 0m, 4);
                            if (pUnitUsd <= 0m)
                                throw new InvalidOperationException($"El precio para '{prod.Descripcion}' debe ser mayor que cero.");

                            var subUsd = Math.Round(cant * pUnitUsd, 2);
                            var ivaUsd = tasaIva > 0m ? Math.Round(subUsd * (tasaIva / 100m), 2) : 0m;
                            var totUsd = Math.Round(subUsd + ivaUsd, 2);
                            var subBs = Math.Round(subUsd * tasaAplicada, 2);
                            var ivaBs = tasaIva > 0m ? Math.Round(subBs * (tasaIva / 100m), 2) : 0m;
                            var totBs = Math.Round(subBs + ivaBs, 2);
                            var pUnitBs = Math.Round(pUnitUsd * tasaAplicada, 4);

                            var esTerceros = string.Equals(prod.NaturalezaItem, "HONORARIO", StringComparison.OrdinalIgnoreCase);
                            Medico? med = null;
                            if (esTerceros)
                            {
                                if (!lin.MedicoId.HasValue || lin.MedicoId.Value <= 0)
                                    throw new InvalidOperationException($"El renglón de honorario '{prod.Descripcion}' requiere seleccionar Médico.");
                                med = await _context.Medicos.AsNoTracking()
                                    .FirstOrDefaultAsync(m => m.Id == lin.MedicoId.Value && m.EmpresaId == dto.EmpresaId);
                                if (med == null)
                                    throw new InvalidOperationException("Médico no encontrado en esta empresa.");
                            }

                            var (catDef, descDef) = esTerceros
                                ? ("HONORARIOS_TERCEROS", false)
                                : ClasificacionFiscalClinicaHelper.Resolver(
                                    prod.CategoriaFiscalClinica,
                                    prod.EsInsumoDescartable,
                                    prod.NaturalezaItem,
                                    tasaIva,
                                    prod.EsServicio);

                            nuevasLineas.Add(new VentaDetalle
                            {
                                CodigoProd = prod.CodigoProd,
                                IdProductoUnidad = uni.IdProductoUnidad,
                                NombreUnidad = uni.NombreUnidad,
                                ConceptoOperacionalId = lin.ConceptoOperacionalId ?? prod.ConceptoOperacionalId,
                                DescripcionSnapshot = !string.IsNullOrWhiteSpace(lin.Descripcion) ? lin.Descripcion.Trim() : prod.Descripcion,
                                Cantidad = cant,
                                TasaIVA = tasaIva,
                                PrecioUnitarioMonedaBase = pUnitUsd,
                                SubtotalLineaMonedaBase = subUsd,
                                TotalLineaMonedaBase = totUsd,
                                PrecioUnitarioMonedaExt = pUnitBs,
                                SubtotalLineaMonedaExt = subBs,
                                IvaLineaMonedaExt = ivaBs,
                                TotalLineaMonedaExt = totBs,
                                EsCuentaDeTerceros = esTerceros,
                                MedicoId = med?.Id,
                                MedicoNombre = med?.NombreCompleto,
                                MedicoRif = med?.Rif,
                                PorcentajeComisionClinica = med?.PorcentajeComisionClinica ?? 0m,
                                NaturalezaItem = prod.NaturalezaItem,
                                CostoUnitarioMonedaBase = (uni.CostoUnitarioMonedaBase ?? 0m) > 0m ? uni.CostoUnitarioMonedaBase!.Value : prod.CostoUnitarioBase,
                                CategoriaFiscalClinica = catDef,
                                EsInsumoDescartable = descDef
                            });
                        }
                    }
                }
                else if (tipoDoc == "ND" && tipoAjuste == "DIFERENCIAL_CAMBIARIO")
                {
                    var tasaOrigen = facturaOrigen.TasaDeCambio > 0m ? facturaOrigen.TasaDeCambio : 1m;
                    var usdBaseDif = dto.UsdBaseDiferencial.HasValue && dto.UsdBaseDiferencial.Value > 0m
                        ? Math.Round(dto.UsdBaseDiferencial.Value, 2)
                        : (saldos.SaldoDisponibleUSD > 0.005m ? saldos.SaldoDisponibleUSD : facturaOrigen.TotalMonedaBase);

                    decimal totalDeltaBs;
                    if (dto.MontoDiferencialBs.HasValue && dto.MontoDiferencialBs.Value > 0m)
                    {
                        totalDeltaBs = Math.Round(dto.MontoDiferencialBs.Value, 2);
                        if (!(dto.TasaPagoDiferencial.HasValue && dto.TasaPagoDiferencial.Value > tasaOrigen) && usdBaseDif > 0m)
                            tasaAplicada = Math.Round(tasaOrigen + (totalDeltaBs / usdBaseDif), 4);
                    }
                    else
                    {
                        if (tasaAplicada <= tasaOrigen + 0.0001m)
                            throw new InvalidOperationException($"Para emitir una ND por Diferencial Cambiario, la tasa de pago ({tasaAplicada:N4}) debe ser mayor que la tasa de emisión ({tasaOrigen:N4}) o debe indicar MontoDiferencialBs > 0.");
                        totalDeltaBs = Math.Round(usdBaseDif * (tasaAplicada - tasaOrigen), 2);
                    }

                    if (totalDeltaBs <= 0m)
                        throw new InvalidOperationException("El monto diferencial en Bolívares debe ser mayor que cero.");

                    var totalOrigenUsd = facturaOrigen.Detalles.Sum(d => d.TotalLineaMonedaBase);
                    if (totalOrigenUsd <= 0m) totalOrigenUsd = facturaOrigen.TotalMonedaBase > 0m ? facturaOrigen.TotalMonedaBase : 1m;

                    var detalleExentoUsd = facturaOrigen.Detalles.Where(d => !d.EsCuentaDeTerceros && d.TasaIVA <= 0m).Sum(d => d.TotalLineaMonedaBase);
                    var detalleGravadoUsd = facturaOrigen.Detalles.Where(d => !d.EsCuentaDeTerceros && d.TasaIVA > 0m).Sum(d => d.TotalLineaMonedaBase);
                    var detallesTerceros = facturaOrigen.Detalles.Where(d => d.EsCuentaDeTerceros).ToList();
                    var detalleTercerosUsd = detallesTerceros.Sum(d => d.TotalLineaMonedaBase);

                    var pctExento = Math.Round((detalleExentoUsd / totalOrigenUsd) * 100m, 2);
                    var pctGravado = Math.Round((detalleGravadoUsd / totalOrigenUsd) * 100m, 2);
                    var pctTerceros = Math.Round((detalleTercerosUsd / totalOrigenUsd) * 100m, 2);

                    var bsExento = Math.Round(totalDeltaBs * (detalleExentoUsd / totalOrigenUsd), 2);
                    var bsTercerosTotal = detallesTerceros.Count > 0 ? Math.Round(totalDeltaBs * (detalleTercerosUsd / totalOrigenUsd), 2) : 0m;
                    var bsGravadoTotal = Math.Max(0m, Math.Round(totalDeltaBs - bsExento - bsTercerosTotal, 2));
                    if (detalleGravadoUsd <= 0m)
                    {
                        bsExento = Math.Max(0m, Math.Round(totalDeltaBs - bsTercerosTotal, 2));
                        bsGravadoTotal = 0m;
                    }

                    var catItemRef = facturaOrigen.Detalles.FirstOrDefault(d => !d.EsCuentaDeTerceros) ?? facturaOrigen.Detalles.First();
                    var unidadRefId = catItemRef.IdProductoUnidad;
                    var unidadRefNom = catItemRef.NombreUnidad ?? "UNIDAD";
                    var textoBaseDif = $"Ajuste cambiario por diferencial BCV s/Fact #{facturaOrigen.NumeroFactura} (USD {usdBaseDif:N2}; Tasa emisión {tasaOrigen:N4} vs. Tasa pago {tasaAplicada:N4})";

                    if (bsExento > 0m)
                    {
                        var sufijo = pctExento > 0m ? $" · Porción Exenta ({pctExento:N2}%)" : "";
                        nuevasLineas.Add(new VentaDetalle
                        {
                            CodigoProd = catItemRef.CodigoProd,
                            IdProductoUnidad = unidadRefId,
                            NombreUnidad = unidadRefNom,
                            ConceptoOperacionalId = catItemRef.ConceptoOperacionalId,
                            DescripcionSnapshot = textoBaseDif + sufijo,
                            Cantidad = 1m,
                            TasaIVA = 0m,
                            PrecioUnitarioMonedaBase = 0m,
                            SubtotalLineaMonedaBase = 0m,
                            TotalLineaMonedaBase = 0m,
                            PrecioUnitarioMonedaExt = bsExento,
                            SubtotalLineaMonedaExt = bsExento,
                            IvaLineaMonedaExt = 0m,
                            TotalLineaMonedaExt = bsExento,
                            EsCuentaDeTerceros = false,
                            NaturalezaItem = "SERVICIO",
                            CategoriaFiscalClinica = "ATENCION_CLINICA",
                            EsInsumoDescartable = false
                        });
                    }

                    if (bsGravadoTotal > 0m)
                    {
                        var baseGravBs = Math.Round(bsGravadoTotal / 1.16m, 2);
                        var ivaGravBs = Math.Max(0m, Math.Round(bsGravadoTotal - baseGravBs, 2));
                        var detGravRef = facturaOrigen.Detalles.FirstOrDefault(d => !d.EsCuentaDeTerceros && d.TasaIVA > 0m) ?? catItemRef;
                        nuevasLineas.Add(new VentaDetalle
                        {
                            CodigoProd = detGravRef.CodigoProd,
                            IdProductoUnidad = detGravRef.IdProductoUnidad,
                            NombreUnidad = detGravRef.NombreUnidad ?? "UNIDAD",
                            ConceptoOperacionalId = detGravRef.ConceptoOperacionalId,
                            DescripcionSnapshot = $"{textoBaseDif} · Porción Gravada 16% ({pctGravado:N2}%)",
                            Cantidad = 1m,
                            TasaIVA = 16m,
                            PrecioUnitarioMonedaBase = 0m,
                            SubtotalLineaMonedaBase = 0m,
                            TotalLineaMonedaBase = 0m,
                            PrecioUnitarioMonedaExt = baseGravBs,
                            SubtotalLineaMonedaExt = baseGravBs,
                            IvaLineaMonedaExt = ivaGravBs,
                            TotalLineaMonedaExt = bsGravadoTotal,
                            EsCuentaDeTerceros = false,
                            NaturalezaItem = "SERVICIO",
                            CategoriaFiscalClinica = "GRAVADOS_OTROS",
                            EsInsumoDescartable = false
                        });
                    }

                    if (bsTercerosTotal > 0m && detallesTerceros.Count > 0)
                    {
                        var sumTercUsd = detallesTerceros.Sum(d => d.TotalLineaMonedaBase);
                        var asignadoBs = 0m;
                        for (int i = 0; i < detallesTerceros.Count; i++)
                        {
                            var dt = detallesTerceros[i];
                            var parteBs = (i == detallesTerceros.Count - 1)
                                ? Math.Max(0m, Math.Round(bsTercerosTotal - asignadoBs, 2))
                                : (sumTercUsd > 0m ? Math.Round(bsTercerosTotal * (dt.TotalLineaMonedaBase / sumTercUsd), 2) : 0m);
                            asignadoBs = Math.Round(asignadoBs + parteBs, 2);
                            if (parteBs <= 0m) continue;

                            nuevasLineas.Add(new VentaDetalle
                            {
                                DetalleOrigenId = dt.IdDetalle,
                                CodigoProd = dt.CodigoProd,
                                IdProductoUnidad = dt.IdProductoUnidad,
                                NombreUnidad = dt.NombreUnidad ?? "UNIDAD",
                                ConceptoOperacionalId = dt.ConceptoOperacionalId,
                                DescripcionSnapshot = $"{textoBaseDif} · Honorarios Terceros Art. 10 LIVA ({pctTerceros:N2}%)",
                                Cantidad = 1m,
                                TasaIVA = 0m,
                                PrecioUnitarioMonedaBase = 0m,
                                SubtotalLineaMonedaBase = 0m,
                                TotalLineaMonedaBase = 0m,
                                PrecioUnitarioMonedaExt = parteBs,
                                SubtotalLineaMonedaExt = parteBs,
                                IvaLineaMonedaExt = 0m,
                                TotalLineaMonedaExt = parteBs,
                                EsCuentaDeTerceros = true,
                                MedicoId = dt.MedicoId,
                                MedicoNombre = dt.MedicoNombre,
                                MedicoRif = dt.MedicoRif,
                                PorcentajeComisionClinica = dt.PorcentajeComisionClinica,
                                NaturalezaItem = "HONORARIO",
                                CategoriaFiscalClinica = "HONORARIOS_TERCEROS",
                                EsInsumoDescartable = false
                            });
                        }
                    }
                }

                if (nuevasLineas.Count == 0)
                    throw new InvalidOperationException("No se generaron renglones válidos para el documento de ajuste.");

                var esDiferencialCambiario = tipoDoc == "ND" && tipoAjuste == "DIFERENCIAL_CAMBIARIO";
                var subtotalUsd = esDiferencialCambiario ? 0m : Math.Round(nuevasLineas.Sum(l => l.SubtotalLineaMonedaBase), 2);
                var totalUsd = esDiferencialCambiario ? 0m : Math.Round(nuevasLineas.Sum(l => l.TotalLineaMonedaBase), 2);
                var ivaUsdTotal = esDiferencialCambiario ? 0m : Math.Round(totalUsd - subtotalUsd, 2);

                var subtotalBs = Math.Round(nuevasLineas.Sum(l => l.SubtotalLineaMonedaExt), 2);
                var ivaBsTotal = Math.Round(nuevasLineas.Sum(l => l.IvaLineaMonedaExt), 2);
                var totalBs = Math.Round(nuevasLineas.Sum(l => l.TotalLineaMonedaExt), 2);

                // Validar que la NC total no exceda el total disponible de la factura
                if (tipoDoc == "NC" && totalUsd > saldos.SaldoDisponibleUSD + 0.02m)
                    throw new InvalidOperationException($"Control anti-sobregiro: el monto de la Nota de Crédito (${totalUsd:N2}) supera el saldo disponible de la factura (${saldos.SaldoDisponibleUSD:N2}).");

                var formatoNotaFinal = string.IsNullOrWhiteSpace(dto.FormatoEmision)
                    ? facturaOrigen.FormatoEmision
                    : dto.FormatoEmision.Trim().ToUpperInvariant();
                var esMaqFinal = string.Equals(formatoNotaFinal, "MAQUINA_FISCAL", StringComparison.OrdinalIgnoreCase);

                string numeroNotaFinal;
                string? serialMaqNota = null;
                if (esMaqFinal)
                {
                    serialMaqNota = !string.IsNullOrWhiteSpace(dto.SerialMaquinaFiscal)
                        ? dto.SerialMaquinaFiscal.Trim().ToUpperInvariant()
                        : facturaOrigen.SerialMaquinaFiscal;
                    numeroNotaFinal = !string.IsNullOrWhiteSpace(dto.NumeroFacturaFiscal)
                        ? dto.NumeroFacturaFiscal.Trim()
                        : await _correlativoService.GenerarSiguienteNumeroDocumento(dto.EmpresaId, tipoDoc, facturaOrigen.Origen);
                    numeroControlNorm = null;

                    if (!string.IsNullOrWhiteSpace(serialMaqNota))
                    {
                        var dupNota = await _context.Ventas.AsNoTracking().AnyAsync(v =>
                            v.EmpresaId == dto.EmpresaId
                            && v.SerialMaquinaFiscal == serialMaqNota
                            && v.TipoDocumento == tipoDoc
                            && v.NumeroFactura == numeroNotaFinal);
                        if (dupNota)
                            throw new InvalidOperationException($"El documento {tipoDoc} #{numeroNotaFinal} del serial {serialMaqNota} ya existe en esta empresa.");
                    }
                }
                else
                {
                    numeroNotaFinal = await _correlativoService.GenerarSiguienteNumeroDocumento(
                        dto.EmpresaId,
                        tipoDoc,
                        facturaOrigen.Origen);
                }

                var fechaEmision = DateHelper.GetVenezuelaTime();
                var emisionResumidaMirror = tipoDoc == "NC"
                    && tipoAjuste == "ANULACION_TOTAL"
                    && facturaOrigen.EmisionResumidaClinica;

                string? serieNota = facturaOrigen.Serie;
                if (string.Equals(formatoNota, "DIGITAL", StringComparison.OrdinalIgnoreCase))
                {
                    var cliOrig = facturaOrigen.Cliente;
                    if (cliOrig == null || Helpers.IdentificacionFiscalHelper.EsClienteEventual(cliOrig.Rif, cliOrig.Nombre))
                        throw new InvalidOperationException("No se permite emitir NC/ND digital sobre CLIENTE EVENTUAL.");
                    if (string.IsNullOrWhiteSpace(cliOrig.Direccion))
                        throw new InvalidOperationException("El cliente debe tener dirección fiscal (máx. 255 caracteres) para emitir NC/ND digital.");
                    if (string.IsNullOrWhiteSpace(cliOrig.Telefono) && string.IsNullOrWhiteSpace(cliOrig.Email))
                        throw new InvalidOperationException("El cliente debe tener teléfono o correo para emitir NC/ND digital.");

                    var cfgDigitalNota = await _context.ConfiguracionesImprentaDigital
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId);
                    if (cfgDigitalNota == null || !cfgDigitalNota.Activa)
                        throw new InvalidOperationException("La Imprenta Digital no está configurada o activa para emitir esta NC/ND digital.");
                    if (cfgDigitalNota.NotificarCorreoAuto && string.IsNullOrWhiteSpace(cliOrig.Email))
                        throw new InvalidOperationException("La notificación automática por correo está activada en Imprenta Digital; el cliente requiere correo electrónico.");
                    serieNota = cfgDigitalNota.Serie;
                }

                var nota = new Venta
                {
                    EmpresaId = dto.EmpresaId,
                    FechaVenta = fechaEmision,
                    TipoMoneda = "USD",
                    TasaDeCambio = tasaAplicada,
                    TasaDia = tasaAplicada,
                    UsaTasaHistoricaOrigen = usaTasaHistorica,
                    SubtotalMonedaBase = subtotalUsd,
                    IvaMonedaBase = ivaUsdTotal,
                    TotalMonedaBase = totalUsd,
                    SubtotalMonedaExt = subtotalBs,
                    IvaMonedaExt = ivaBsTotal,
                    TotalMonedaExt = totalBs,
                    TotalAPagarMonedaBase = Math.Round(totalUsd, 2, MidpointRounding.AwayFromZero),
                    TotalAPagarMonedaExt = Math.Round(totalBs, 2, MidpointRounding.AwayFromZero),
                    TotalUSD = totalUsd,
                    TotalVES = totalBs,
                    IsAnulada = false,
                    TipoDocumento = tipoDoc,
                    FacturaOrigenId = facturaOrigen.VentaId,
                    NotaRevertidaId = notaRevertida?.VentaId,
                    TipoAjuste = tipoAjuste,
                    MotivoAjuste = dto.MotivoAjuste.Trim(),
                    EsDiferencialCambiario = esDiferencialCambiario,
                    EstadoFiscal = "EMITIDA",
                    TipoTransaccion = "02", // Complemento / Ajuste SENIAT (nunca 03)
                    NumeroFactura = numeroNotaFinal,
                    NumeroControl = numeroControlNorm,
                    SerialMaquinaFiscal = serialMaqNota,
                    NumeroReporteZ = string.IsNullOrWhiteSpace(dto.NumeroReporteZ) ? null : dto.NumeroReporteZ.Trim(),
                    Origen = facturaOrigen.Origen,
                    FormatoEmision = formatoNota,
                    EstadoTimbradoDigital = string.Equals(formatoNota, "DIGITAL", StringComparison.OrdinalIgnoreCase) ? "PENDIENTE" : "NO_APLICA",
                    Serie = serieNota,
                    EmisionResumidaClinica = emisionResumidaMirror,
                    ClienteId = facturaOrigen.ClienteId,
                    PacienteId = facturaOrigen.PacienteId,
                    Paciente = facturaOrigen.Paciente,
                    CedulaHistoria = facturaOrigen.CedulaHistoria,
                    MedicoTratanteId = facturaOrigen.MedicoTratanteId,
                    NumeroCartaAval = facturaOrigen.NumeroCartaAval,
                    ContieneTerceros = nuevasLineas.Any(l => l.EsCuentaDeTerceros),
                    CajaSesionId = dto.CajaSesionId,
                    Usuario = string.IsNullOrWhiteSpace(usuarioNombre) ? dto.Usuario : usuarioNombre,
                    Detalles = nuevasLineas
                };

                if (emisionResumidaMirror)
                {
                    var cods = nuevasLineas.Where(l => !string.IsNullOrWhiteSpace(l.CodigoProd)).Select(l => l.CodigoProd!.Trim()).Distinct().ToList();
                    var prodsMap = cods.Count > 0
                        ? (await _context.Productos.AsNoTracking().Include(p => p.Categoria)
                            .Where(p => p.EmpresaId == dto.EmpresaId && cods.Contains(p.CodigoProd)).ToListAsync())
                            .GroupBy(p => p.CodigoProd.Trim(), StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, Producto>(StringComparer.OrdinalIgnoreCase);
                    var catsMap = await _context.Categorias.AsNoTracking()
                        .Where(c => c.EmpresaId == dto.EmpresaId).ToDictionaryAsync(c => c.IdCategoria);
                    var medIds = nuevasLineas.Where(l => l.MedicoId.HasValue).Select(l => l.MedicoId!.Value).Distinct().ToList();
                    var medsMap = medIds.Count > 0
                        ? await _context.Medicos.AsNoTracking().Where(m => m.EmpresaId == dto.EmpresaId && medIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id)
                        : new Dictionary<int, Medico>();

                    var snap = await ConstruirSnapshotFiscalClinicoAsync(nota, prodsMap, catsMap, medsMap);
                    nota.SnapshotFiscalJson = System.Text.Json.JsonSerializer.Serialize(snap);
                }

                if (tipoDoc == "NC"
                    && string.Equals(dto.DestinoExcedenteNC?.Trim(), "DEVOLUCION_CAJA_CONTADO", StringComparison.OrdinalIgnoreCase))
                {
                    var usuarioCajaPre = string.IsNullOrWhiteSpace(usuarioNombre) ? dto.Usuario : usuarioNombre;
                    var sesionPre = dto.CajaSesionId.HasValue && dto.CajaSesionId.Value > 0
                        ? await _context.CajaSesiones.AsNoTracking().FirstOrDefaultAsync(s => s.Id == dto.CajaSesionId.Value && s.EmpresaId == dto.EmpresaId && s.IsAbierta)
                        : await _context.CajaSesiones.AsNoTracking()
                            .OrderByDescending(s => s.FechaApertura)
                            .FirstOrDefaultAsync(s => s.IsAbierta && s.EmpresaId == dto.EmpresaId
                                && (string.IsNullOrWhiteSpace(usuarioCajaPre) || s.Usuario == usuarioCajaPre));
                    if (sesionPre == null)
                        throw new InvalidOperationException("No existe un turno de caja abierto para este usuario. Abra el turno en Control de Caja antes de emitir una NC con devolución a caja.");
                }

                _context.Ventas.Add(nota);

                // Actualizar estado fiscal de la factura origen
                if (tipoDoc == "NC" && (tipoAjuste == "ANULACION_TOTAL" || Math.Abs(saldos.SaldoDisponibleUSD - totalUsd) <= 0.02m))
                {
                    facturaOrigen.EstadoFiscal = "ANULADA_NC";
                }
                else if (tipoDoc == "ND" && tipoAjuste == "REVERSO_NC" && estadoOrigen == "ANULADA_NC")
                {
                    facturaOrigen.EstadoFiscal = "EMITIDA";
                }

                await _context.SaveChangesAsync();

                // --- FASE 2A: INVENTARIO Y LOTES FEFO (excluye Origen == "Fiscal", DESCUENTO y DIFERENCIAL_CAMBIARIO) ---
                if (!esDiferencialCambiario && !string.Equals(nota.Origen, "Fiscal", StringComparison.OrdinalIgnoreCase))
                {
                    if (tipoDoc == "NC" && tipoAjuste != "DESCUENTO")
                    {
                        foreach (var det in nota.Detalles.Where(d => d.ReingresaInventario && !string.IsNullOrWhiteSpace(d.CodigoProd)))
                        {
                            var prod = await _context.Productos
                                .FirstOrDefaultAsync(p => p.CodigoProd == det.CodigoProd && p.EmpresaId == dto.EmpresaId);
                            if (prod == null || !prod.ControlaInventario) continue;

                            var uni = det.IdProductoUnidad.HasValue
                                ? await _context.ProductosUnidad.AsNoTracking()
                                    .FirstOrDefaultAsync(u => u.IdProductoUnidad == det.IdProductoUnidad.Value && u.CodigoProd == prod.CodigoProd)
                                : null;
                            var cantDevolver = Math.Round(det.Cantidad * (uni?.CantidadEquivalente ?? 1m), 4);
                            if (cantDevolver <= 0m) continue;

                            prod.StockActual += cantDevolver;
                            if (det.ProductoLoteId.HasValue)
                            {
                                var lote = await _context.ProductoLotes
                                    .FirstOrDefaultAsync(l => l.Id == det.ProductoLoteId.Value && l.EmpresaId == dto.EmpresaId);
                                if (lote != null)
                                {
                                    lote.StockDisponible += cantDevolver;
                                    lote.Activo = true;
                                }
                            }

                            _context.InventarioMovimientos.Add(new InventarioMovimiento
                            {
                                EmpresaId = dto.EmpresaId,
                                CodigoProd = prod.CodigoProd,
                                Tipo = "ENTRADA",
                                Concepto = $"NC #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura}",
                                Cantidad = cantDevolver,
                                CostoUnitarioUSD = det.CostoUnitarioMonedaBase > 0m ? det.CostoUnitarioMonedaBase : prod.CostoUnitarioBase,
                                Fecha = nota.FechaVenta,
                                ProductoLoteId = det.ProductoLoteId,
                                NumeroLote = det.NumeroLote
                            });
                        }
                    }
                    else if (tipoDoc == "ND")
                    {
                        foreach (var det in nota.Detalles.Where(d => !string.IsNullOrWhiteSpace(d.CodigoProd)))
                        {
                            if (tipoAjuste == "REVERSO_NC" && !det.ReingresaInventario) continue;

                            var prod = await _context.Productos
                                .FirstOrDefaultAsync(p => p.CodigoProd == det.CodigoProd && p.EmpresaId == dto.EmpresaId);
                            if (prod == null || !prod.ControlaInventario) continue;

                            var uni = det.IdProductoUnidad.HasValue
                                ? await _context.ProductosUnidad.AsNoTracking()
                                    .FirstOrDefaultAsync(u => u.IdProductoUnidad == det.IdProductoUnidad.Value && u.CodigoProd == prod.CodigoProd)
                                : null;
                            var cantDescontar = Math.Round(det.Cantidad * (uni?.CantidadEquivalente ?? 1m), 4);
                            if (cantDescontar <= 0m) continue;

                            if (prod.StockActual < cantDescontar)
                                throw new InvalidOperationException($"Stock insuficiente para {prod.Descripcion} al emitir ND (Disponible: {prod.StockActual:N2}, Requerido: {cantDescontar:N2}).");

                            prod.StockActual -= cantDescontar;
                            int? loteUsadoId = det.ProductoLoteId;
                            string? loteUsadoNum = det.NumeroLote;

                            if (det.ProductoLoteId.HasValue)
                            {
                                var lote = await _context.ProductoLotes
                                    .FirstOrDefaultAsync(l => l.Id == det.ProductoLoteId.Value && l.EmpresaId == dto.EmpresaId);
                                if (lote != null && lote.StockDisponible >= cantDescontar)
                                {
                                    lote.StockDisponible -= cantDescontar;
                                    loteUsadoNum = lote.NumeroLote;
                                }
                            }
                            else
                            {
                                var lotes = await _context.ProductoLotes
                                    .Where(l => l.EmpresaId == dto.EmpresaId && l.CodigoProd == prod.CodigoProd && l.Activo && l.StockDisponible > 0m)
                                    .OrderBy(l => l.FechaVencimiento ?? DateTime.MaxValue)
                                    .ThenBy(l => l.FechaIngreso)
                                    .ToListAsync();
                                if (lotes.Count > 0)
                                {
                                    var porDesc = cantDescontar;
                                    foreach (var l in lotes)
                                    {
                                        if (porDesc <= 0m) break;
                                        var tomar = Math.Min(l.StockDisponible, porDesc);
                                        l.StockDisponible -= tomar;
                                        porDesc -= tomar;
                                        if (!loteUsadoId.HasValue)
                                        {
                                            loteUsadoId = l.Id;
                                            loteUsadoNum = l.NumeroLote;
                                        }
                                    }
                                    det.ProductoLoteId = loteUsadoId;
                                    det.NumeroLote = loteUsadoNum;
                                }
                            }

                            _context.InventarioMovimientos.Add(new InventarioMovimiento
                            {
                                EmpresaId = dto.EmpresaId,
                                CodigoProd = prod.CodigoProd,
                                Tipo = "SALIDA",
                                Concepto = $"ND #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura}",
                                Cantidad = cantDescontar,
                                CostoUnitarioUSD = det.CostoUnitarioMonedaBase > 0m ? det.CostoUnitarioMonedaBase : prod.CostoUnitarioBase,
                                Fecha = nota.FechaVenta,
                                ProductoLoteId = loteUsadoId,
                                NumeroLote = loteUsadoNum
                            });
                        }
                    }
                }

                // --- FASE 2B: CXC, ANTICIPOS (CONTADO), REEMBOLSOS, DEVOLUCIÓN A CAJA Y BLINDAJE CASHEA ---
                decimal rebajaCxcPacUsd = 0m, rebajaCxcCasheaUsd = 0m, anticipoUsd = 0m, reembolsoUsd = 0m, devolucionCajaUsd = 0m;
                decimal devolucionCajaBs = 0m;

                if (tipoDoc == "NC")
                {
                    var cxcsAbiertas = await _context.CuentasPorCobrar
                        .Where(c => c.EmpresaId == dto.EmpresaId
                            && c.VentaId == facturaOrigen.VentaId
                            && c.Estado != "Anulada"
                            && c.SaldoPendienteUSD > 0.005m)
                        .OrderBy(c => c.TipoCartera == "CASHEA" ? 1 : 0)
                        .ThenBy(c => c.Id)
                        .ToListAsync();

                    var ordenCashea = await _context.OrdenesCashea
                        .FirstOrDefaultAsync(o => o.EmpresaId == dto.EmpresaId
                            && o.VentaId == facturaOrigen.VentaId
                            && o.Estado != "CANCELADA");

                    if (saldos.TieneLoteCasheaCerrado && string.IsNullOrWhiteSpace(usuarioSupervisor))
                        throw new InvalidOperationException("Esta factura pertenece a un Lote Cashea cerrado/liquidado. Se requiere autorización de supervisor para canalizar el ajuste como saldo a favor/reembolso al paciente.");

                    var porAplicarUsd = totalUsd;
                    foreach (var cxc in cxcsAbiertas)
                    {
                        if (porAplicarUsd <= 0.005m) break;
                        var esCashea = string.Equals(cxc.TipoCartera, "CASHEA", StringComparison.OrdinalIgnoreCase);
                        if (esCashea && saldos.TieneLoteCasheaCerrado)
                            continue; // Blindaje: nunca rebajar CxC Cashea de lote cerrado

                        var rebaja = Math.Min(porAplicarUsd, cxc.SaldoPendienteUSD);
                        cxc.SaldoPendienteUSD = Math.Max(0m, Math.Round(cxc.SaldoPendienteUSD - rebaja, 2));
                        var tasaRefCxc = (cxc.TasaUltimaRevaluacionBCV ?? 0m) > 0m
                            ? cxc.TasaUltimaRevaluacionBCV!.Value
                            : (cxc.TasaOrigenBCV > 0m ? cxc.TasaOrigenBCV : tasaAplicada);
                        cxc.SaldoRevaluadoBs = Math.Round(cxc.SaldoPendienteUSD * tasaRefCxc, 2);
                        if (cxc.SaldoPendienteUSD <= 0.005m)
                            cxc.Estado = tipoAjuste == "ANULACION_TOTAL" ? "Anulada" : "Pagada";

                        if (esCashea)
                        {
                            rebajaCxcCasheaUsd = Math.Round(rebajaCxcCasheaUsd + rebaja, 2);
                            if (ordenCashea != null && !saldos.TieneLoteCasheaCerrado)
                            {
                                ordenCashea.MontoPendienteUSD = Math.Max(0m, Math.Round(ordenCashea.MontoPendienteUSD - rebaja, 2));
                                if (ordenCashea.MontoPendienteUSD <= 0.005m)
                                    ordenCashea.Estado = tipoAjuste == "ANULACION_TOTAL" ? "CANCELADA" : "AJUSTADA";
                            }
                        }
                        else
                        {
                            rebajaCxcPacUsd = Math.Round(rebajaCxcPacUsd + rebaja, 2);
                        }
                        porAplicarUsd = Math.Round(porAplicarUsd - rebaja, 2);
                    }

                    nota.RebajaCxcUSD = Math.Round(rebajaCxcPacUsd + rebajaCxcCasheaUsd, 2);

                    if (porAplicarUsd > 0.005m)
                    {
                        var destino = string.IsNullOrWhiteSpace(dto.DestinoExcedenteNC)
                            ? "ANTICIPO"
                            : dto.DestinoExcedenteNC.Trim().ToUpperInvariant();
                        var claveRequerida = destino switch
                        {
                            "REEMBOLSO" => "REEMBOLSOS_POR_PAGAR",
                            "DEVOLUCION_CAJA_CONTADO" => "DEVOLUCION_CONTADO_CAJA",
                            _ => "ANTICIPOS_PACIENTES"
                        };

                        CajaSesion? sesionAbiertaDev = null;
                        if (destino == "DEVOLUCION_CAJA_CONTADO")
                        {
                            var usuarioCaja = string.IsNullOrWhiteSpace(usuarioNombre) ? dto.Usuario : usuarioNombre;
                            sesionAbiertaDev = dto.CajaSesionId.HasValue && dto.CajaSesionId.Value > 0
                                ? await _context.CajaSesiones.AsNoTracking().FirstOrDefaultAsync(s => s.Id == dto.CajaSesionId.Value && s.EmpresaId == dto.EmpresaId && s.IsAbierta)
                                : await _context.CajaSesiones.AsNoTracking()
                                    .OrderByDescending(s => s.FechaApertura)
                                    .FirstOrDefaultAsync(s => s.IsAbierta && s.EmpresaId == dto.EmpresaId
                                        && (string.IsNullOrWhiteSpace(usuarioCaja) || s.Usuario == usuarioCaja));
                            if (sesionAbiertaDev == null)
                                throw new InvalidOperationException("No existe un turno de caja abierto para este usuario. Abra el turno en Control de Caja antes de emitir una NC con devolución a caja.");
                        }

                        CuentaContable? ctaResueltaExcedente;
                        if (dto.CuentaContableExcedenteId.HasValue && dto.CuentaContableExcedenteId.Value > 0)
                        {
                            ctaResueltaExcedente = await _context.CuentasContables
                                .AsNoTracking()
                                .FirstOrDefaultAsync(c => c.Id == dto.CuentaContableExcedenteId.Value && c.EmpresaId == dto.EmpresaId);
                            if (ctaResueltaExcedente == null || !ctaResueltaExcedente.Activa || !ctaResueltaExcedente.EsMovimiento)
                                throw new InvalidOperationException("La cuenta contable seleccionada para el excedente no existe en esta empresa, está inactiva o no es de movimiento.");
                        }
                        else
                        {
                            var conSis = await _context.ConceptosOperacionales
                                .AsNoTracking()
                                .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId
                                    && c.TipoOperacion == "SISTEMA"
                                    && c.NombreConcepto == claveRequerida);
                            ctaResueltaExcedente = null;
                            if (conSis != null)
                            {
                                if (conSis.CuentaContableId.HasValue)
                                    ctaResueltaExcedente = await _context.CuentasContables.AsNoTracking()
                                        .FirstOrDefaultAsync(c => c.Id == conSis.CuentaContableId.Value && c.EmpresaId == dto.EmpresaId);
                                if (ctaResueltaExcedente == null && !string.IsNullOrWhiteSpace(conSis.CuentaContable))
                                    ctaResueltaExcedente = await _context.CuentasContables.AsNoTracking()
                                        .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId && c.CodigoCuenta == conSis.CuentaContable.Trim());
                            }
                            if (ctaResueltaExcedente == null || !ctaResueltaExcedente.Activa || !ctaResueltaExcedente.EsMovimiento)
                                throw new InvalidOperationException($"Configure una cuenta contable válida (activa y de movimiento) para '{claveRequerida}' en Conceptos → ⚙️ SISTEMA, o seleccione una cuenta desde el Plan de Cuentas.");
                        }

                        if (destino == "REEMBOLSO")
                        {
                            reembolsoUsd = porAplicarUsd;
                            nota.DestinoExcedenteNC = "REEMBOLSO";
                            nota.MontoReembolsoUSD = reembolsoUsd;
                        }
                        else if (destino == "DEVOLUCION_CAJA_CONTADO")
                        {
                            devolucionCajaUsd = Math.Round(porAplicarUsd, 2, MidpointRounding.AwayFromZero);
                            devolucionCajaBs = Math.Round(devolucionCajaUsd * tasaAplicada, 2, MidpointRounding.AwayFromZero);
                            if (Math.Abs(devolucionCajaUsd - facturaOrigen.TotalMonedaBase) <= 0.01m
                                && Math.Abs(devolucionCajaBs - facturaOrigen.TotalMonedaExt) <= 0.05m)
                            {
                                devolucionCajaBs = Math.Round(facturaOrigen.TotalMonedaExt, 2, MidpointRounding.AwayFromZero);
                            }

                            var pagoOrigMirror = !string.IsNullOrWhiteSpace(dto.MetodoPagoDevolucion)
                                ? facturaOrigen.Pagos.FirstOrDefault(p => string.Equals(p.MetodoPago, dto.MetodoPagoDevolucion.Trim(), StringComparison.OrdinalIgnoreCase))
                                : facturaOrigen.Pagos.FirstOrDefault();

                            var metodoEspejo = !string.IsNullOrWhiteSpace(dto.MetodoPagoDevolucion)
                                ? dto.MetodoPagoDevolucion.Trim().ToUpperInvariant()
                                : (pagoOrigMirror?.MetodoPago?.Trim().ToUpperInvariant()
                                    ?? (!string.IsNullOrWhiteSpace(facturaOrigen.MetodoPago) ? facturaOrigen.MetodoPago.Trim().ToUpperInvariant() : "EFECTIVO_USD"));
                            var esMonUsd = metodoEspejo.Contains("USD") || metodoEspejo.Contains("ZELLE") || metodoEspejo.Contains("METAL");

                            nota.DestinoExcedenteNC = "DEVOLUCION_CAJA_CONTADO";
                            nota.CajaSesionId = sesionAbiertaDev!.Id;

                            _context.MovimientosCaja.Add(new MovimientoCaja
                            {
                                EmpresaId = dto.EmpresaId,
                                CajaSesionId = sesionAbiertaDev.Id,
                                Tipo = "EGRESO",
                                MetodoPago = metodoEspejo,
                                Moneda = esMonUsd ? "USD" : "VES",
                                MontoUSD = devolucionCajaUsd,
                                MontoVES = devolucionCajaBs,
                                Referencia = $"NC-{nota.NumeroFactura}",
                                OrigenModulo = "VENTA",
                                OrigenId = nota.VentaId,
                                CuentaContableCajaId = ctaResueltaExcedente.Id,
                                CuentaBancariaSugeridaId = pagoOrigMirror?.CuentaBancariaId,
                                EstadoLiquidacion = "PENDIENTE_CIERRE",
                                Concepto = $"Devolución a Caja por NC #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura}",
                                Fecha = nota.FechaVenta,
                                Usuario = nota.Usuario
                            });
                        }
                        else
                        {
                            anticipoUsd = porAplicarUsd;
                            var anticipoBs = Math.Round(anticipoUsd * tasaAplicada, 2);
                            var anticipo = new AnticipoPaciente
                            {
                                EmpresaId = dto.EmpresaId,
                                Fecha = nota.FechaVenta,
                                PacienteId = facturaOrigen.PacienteId ?? facturaOrigen.ClienteId,
                                Usuario = nota.Usuario,
                                Departamento = "FACTURACION_NC",
                                MetodoPago = "NOTA_CREDITO",
                                Referencia = $"NC-{nota.NumeroFactura}",
                                MontoUSD = anticipoUsd,
                                MontoVES = anticipoBs,
                                TasaDeCambio = tasaAplicada,
                                SaldoDisponibleUSD = anticipoUsd,
                                SaldoDisponibleVES = anticipoBs,
                                Estado = "DISPONIBLE",
                                Observacion = $"Saldo a favor por NC #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura}"
                            };
                            _context.AnticiposPacientes.Add(anticipo);
                            await _context.SaveChangesAsync();

                            nota.DestinoExcedenteNC = "ANTICIPO";
                            nota.AnticipoGeneradoId = anticipo.Id;
                            nota.MontoAnticipoGeneradoUSD = anticipoUsd;
                        }
                    }
                }
                else // ND
                {
                    if (tipoAjuste == "REVERSO_NC" && notaRevertida != null && notaRevertida.AnticipoGeneradoId.HasValue)
                    {
                        var antPrev = await _context.AnticiposPacientes
                            .FirstOrDefaultAsync(a => a.Id == notaRevertida.AnticipoGeneradoId.Value && a.EmpresaId == dto.EmpresaId);
                        if (antPrev != null && antPrev.Estado != "ANULADO" && antPrev.SaldoDisponibleUSD > 0.005m)
                        {
                            var descontarAnt = Math.Min(antPrev.SaldoDisponibleUSD, notaRevertida.MontoAnticipoGeneradoUSD);
                            antPrev.SaldoDisponibleUSD = Math.Max(0m, Math.Round(antPrev.SaldoDisponibleUSD - descontarAnt, 2));
                            antPrev.SaldoDisponibleVES = Math.Max(0m, Math.Round(antPrev.SaldoDisponibleUSD * antPrev.TasaDeCambio, 2));
                            if (antPrev.SaldoDisponibleUSD <= 0.005m) antPrev.Estado = "ANULADO";
                        }
                    }

                    var cxcPac = await _context.CuentasPorCobrar
                        .Where(c => c.EmpresaId == dto.EmpresaId
                            && c.VentaId == facturaOrigen.VentaId
                            && c.TipoCartera != "CASHEA"
                            && c.Estado != "Anulada")
                        .OrderBy(c => c.Id)
                        .FirstOrDefaultAsync();

                    if (cxcPac != null)
                    {
                        if (esDiferencialCambiario)
                        {
                            // ND por diferencial cambiario puro en Bs.: NO infla la deuda nominal en USD.
                            cxcPac.TasaUltimaRevaluacionBCV = tasaAplicada;
                            var baseSaldoBs = cxcPac.SaldoRevaluadoBs ?? Math.Round(cxcPac.SaldoPendienteUSD * facturaOrigen.TasaDeCambio, 2);
                            cxcPac.SaldoRevaluadoBs = Math.Round(baseSaldoBs + totalBs, 2);
                        }
                        else
                        {
                            cxcPac.MontoTotalUSD = Math.Round(cxcPac.MontoTotalUSD + totalUsd, 2);
                            cxcPac.SaldoPendienteUSD = Math.Round(cxcPac.SaldoPendienteUSD + totalUsd, 2);
                            cxcPac.SaldoRevaluadoBs = Math.Round(cxcPac.SaldoPendienteUSD * tasaAplicada, 2);
                            cxcPac.Estado = "Pendiente";
                        }
                    }
                    else if (!esDiferencialCambiario)
                    {
                        _context.CuentasPorCobrar.Add(new CuentaPorCobrar
                        {
                            EmpresaId = dto.EmpresaId,
                            VentaId = facturaOrigen.VentaId,
                            TipoCartera = "PACIENTE",
                            ClienteDeudorId = facturaOrigen.ClienteId,
                            MontoTotalUSD = totalUsd,
                            SaldoPendienteUSD = totalUsd,
                            TasaOrigenBCV = tasaAplicada,
                            TasaUltimaRevaluacionBCV = tasaAplicada,
                            SaldoRevaluadoBs = totalBs,
                            FechaEmision = nota.FechaVenta,
                            FechaVencimiento = nota.FechaVenta.AddDays(15),
                            Estado = "Pendiente"
                        });
                    }
                }

                // --- FASE 2C: HONORARIOS MÉDICOS (AJUSTES PENDIENTES / LIQUIDADOS) ---
                var idsDetOrigen = nota.Detalles.Where(d => d.EsCuentaDeTerceros && d.DetalleOrigenId.HasValue)
                    .Select(d => d.DetalleOrigenId!.Value).Distinct().ToList();
                var liqPreviasMap = idsDetOrigen.Count > 0
                    ? (await _context.LiquidacionesMedicosDetalles.AsNoTracking()
                        .Include(ld => ld.LiquidacionMedico)
                        .Where(ld => idsDetOrigen.Contains(ld.VentaDetalleId)
                            && ld.LiquidacionMedico != null
                            && ld.LiquidacionMedico.Estado != "Anulada")
                        .ToListAsync())
                        .GroupBy(ld => ld.VentaDetalleId)
                        .ToDictionary(g => g.Key, g => g.First().LiquidacionMedicoId)
                    : new Dictionary<int, int>();

                if (tipoDoc == "NC")
                {
                    var ajustesPreviosDet = idsDetOrigen.Count > 0
                        ? await _context.AjustesHonorariosMedicos
                            .Where(a => a.EmpresaId == dto.EmpresaId
                                && !a.YaEstabaLiquidado
                                && a.DetalleFacturaOrigenId.HasValue
                                && idsDetOrigen.Contains(a.DetalleFacturaOrigenId.Value)
                                && a.Estado != "ANULADO")
                            .ToListAsync()
                        : new List<AjusteHonorarioMedico>();

                    foreach (var det in nota.Detalles.Where(d => d.EsCuentaDeTerceros && d.MedicoId.HasValue))
                    {
                        int liqIdPrev = 0;
                        var yaLiquidado = det.DetalleOrigenId.HasValue && liqPreviasMap.TryGetValue(det.DetalleOrigenId.Value, out liqIdPrev);
                        if (yaLiquidado && string.IsNullOrWhiteSpace(usuarioSupervisor))
                            throw new InvalidOperationException($"El honorario '{det.DescripcionSnapshot}' ya fue incluido en una liquidación cerrada. Se requiere autorización de supervisor para generar el débito al médico.");

                        var pctCom = det.PorcentajeComisionClinica;
                        var brutoUsd = Math.Round(det.SubtotalLineaMonedaBase, 2);
                        var brutoBs = Math.Round(det.SubtotalLineaMonedaExt, 2);
                        var netoUsd = Math.Round(brutoUsd * (1m - (pctCom / 100m)), 2);
                        var netoBs = Math.Round(brutoBs * (1m - (pctCom / 100m)), 2);

                        string estadoAjuste = "PENDIENTE";
                        string observacionAjuste;

                        if (yaLiquidado)
                        {
                            estadoAjuste = "PENDIENTE";
                            observacionAjuste = $"Débito por NC #{nota.NumeroFactura} (liquidación previa #{liqIdPrev} intacta)";
                        }
                        else
                        {
                            var detOrig = det.DetalleOrigenId.HasValue
                                ? facturaOrigen.Detalles.FirstOrDefault(x => x.IdDetalle == det.DetalleOrigenId.Value)
                                : null;
                            var facturadoUsd = detOrig != null
                                ? Math.Round(detOrig.SubtotalLineaMonedaBase > 0m ? detOrig.SubtotalLineaMonedaBase : detOrig.TotalLineaMonedaBase, 2)
                                : brutoUsd;
                            var prevsDet = det.DetalleOrigenId.HasValue
                                ? ajustesPreviosDet.Where(a => a.DetalleFacturaOrigenId == det.DetalleOrigenId.Value).ToList()
                                : new List<AjusteHonorarioMedico>();
                            var sumNcPrevUsd = prevsDet.Where(a => a.TipoAjuste == "DEBITO_NC").Sum(a => a.MontoBrutoUSD);
                            var sumNdReversoPrevUsd = prevsDet.Where(a => a.TipoAjuste == "CREDITO_ND").Sum(a => a.MontoBrutoUSD);
                            var netoRestanteUsd = Math.Round(facturadoUsd - sumNcPrevUsd - brutoUsd + sumNdReversoPrevUsd, 2);

                            if (tipoAjuste == "ANULACION_TOTAL" || netoRestanteUsd <= 0.005m)
                            {
                                estadoAjuste = "COMPENSADO_AUTO";
                                observacionAjuste = $"Compensado automáticamente por NC #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura} (honorario no liquidado)";
                                foreach (var prevParcial in prevsDet.Where(a => a.TipoAjuste == "DEBITO_NC" && (a.Estado == "APLICADO_EN_PENDIENTE" || a.Estado == "PENDIENTE")))
                                {
                                    prevParcial.Estado = "COMPENSADO_AUTO";
                                }
                            }
                            else
                            {
                                estadoAjuste = "APLICADO_EN_PENDIENTE";
                                observacionAjuste = $"Rebaja parcial por NC #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura} (netea pendiente)";
                            }
                        }

                        _context.AjustesHonorariosMedicos.Add(new AjusteHonorarioMedico
                        {
                            EmpresaId = dto.EmpresaId,
                            MedicoId = det.MedicoId!.Value,
                            FacturaOrigenId = facturaOrigen.VentaId,
                            NotaAjusteId = nota.VentaId,
                            DetalleNotaId = det.IdDetalle,
                            DetalleFacturaOrigenId = det.DetalleOrigenId,
                            TipoAjuste = "DEBITO_NC",
                            NumeroNota = nota.NumeroFactura,
                            NumeroFacturaOrigen = facturaOrigen.NumeroFactura,
                            DescripcionServicio = det.DescripcionSnapshot ?? det.CodigoProd ?? "Honorario",
                            YaEstabaLiquidado = yaLiquidado,
                            LiquidacionOrigenId = yaLiquidado ? liqIdPrev : null,
                            MontoBrutoUSD = brutoUsd,
                            MontoBrutoBs = brutoBs,
                            PorcentajeComisionClinica = pctCom,
                            NetoMedicoUSD = netoUsd,
                            NetoMedicoBs = netoBs,
                            Estado = estadoAjuste,
                            UsuarioAutorizador = usuarioSupervisor,
                            FechaRegistro = nota.FechaVenta,
                            Observacion = observacionAjuste
                        });
                    }
                }
                else if (tipoDoc == "ND" && tipoAjuste == "REVERSO_NC" && notaRevertida != null)
                {
                    var ajustesPreviosNc = await _context.AjustesHonorariosMedicos
                        .Where(a => a.EmpresaId == dto.EmpresaId && a.NotaAjusteId == notaRevertida.VentaId && a.TipoAjuste == "DEBITO_NC")
                        .ToListAsync();
                    foreach (var aj in ajustesPreviosNc)
                    {
                        if (aj.Estado == "PENDIENTE" || aj.Estado == "COMPENSADO_AUTO" || aj.Estado == "APLICADO_EN_PENDIENTE")
                        {
                            aj.Estado = "ANULADO";
                        }
                        else if (aj.Estado == "APLICADO")
                        {
                            _context.AjustesHonorariosMedicos.Add(new AjusteHonorarioMedico
                            {
                                EmpresaId = dto.EmpresaId,
                                MedicoId = aj.MedicoId,
                                FacturaOrigenId = facturaOrigen.VentaId,
                                NotaAjusteId = nota.VentaId,
                                DetalleFacturaOrigenId = aj.DetalleFacturaOrigenId,
                                TipoAjuste = "CREDITO_ND",
                                NumeroNota = nota.NumeroFactura,
                                NumeroFacturaOrigen = facturaOrigen.NumeroFactura,
                                DescripcionServicio = $"Reverso NC #{notaRevertida.NumeroFactura}: {aj.DescripcionServicio}",
                                YaEstabaLiquidado = false,
                                MontoBrutoUSD = aj.MontoBrutoUSD,
                                MontoBrutoBs = aj.MontoBrutoBs,
                                PorcentajeComisionClinica = aj.PorcentajeComisionClinica,
                                NetoMedicoUSD = aj.NetoMedicoUSD,
                                NetoMedicoBs = aj.NetoMedicoBs,
                                Estado = "PENDIENTE",
                                FechaRegistro = nota.FechaVenta,
                                Observacion = $"Restitución por ND #{nota.NumeroFactura}"
                            });
                        }
                    }
                }
                else if (esDiferencialCambiario)
                {
                    foreach (var det in nota.Detalles.Where(d => d.EsCuentaDeTerceros && d.MedicoId.HasValue))
                    {
                        var pctCom = det.PorcentajeComisionClinica;
                        var brutoBs = Math.Round(det.SubtotalLineaMonedaExt, 2);
                        var netoBs = Math.Round(brutoBs * (1m - (pctCom / 100m)), 2);

                        _context.AjustesHonorariosMedicos.Add(new AjusteHonorarioMedico
                        {
                            EmpresaId = dto.EmpresaId,
                            MedicoId = det.MedicoId!.Value,
                            FacturaOrigenId = facturaOrigen.VentaId,
                            NotaAjusteId = nota.VentaId,
                            DetalleNotaId = det.IdDetalle,
                            DetalleFacturaOrigenId = det.DetalleOrigenId,
                            TipoAjuste = "CREDITO_ND",
                            NumeroNota = nota.NumeroFactura,
                            NumeroFacturaOrigen = facturaOrigen.NumeroFactura,
                            DescripcionServicio = det.DescripcionSnapshot ?? det.CodigoProd ?? "Diferencial cambiario honorario",
                            YaEstabaLiquidado = false,
                            MontoBrutoUSD = 0m,
                            MontoBrutoBs = brutoBs,
                            PorcentajeComisionClinica = pctCom,
                            NetoMedicoUSD = 0m,
                            NetoMedicoBs = netoBs,
                            Estado = "PENDIENTE",
                            FechaRegistro = nota.FechaVenta,
                            Observacion = $"Diferencial cambiario Bs. por ND #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura}"
                        });
                    }
                }

                await _context.SaveChangesAsync();

                // --- FASE 2D: CONTABILIZACIÓN AUTOMÁTICA SEPARANDO PROPIOS VS. TERCEROS ---
                var resAsiento = await _motor.GenerarAsientoNotaAjusteAsync(
                    nota,
                    facturaOrigen,
                    Math.Round(rebajaCxcPacUsd * tasaAplicada, 2),
                    Math.Round(rebajaCxcCasheaUsd * tasaAplicada, 2),
                    Math.Round(anticipoUsd * tasaAplicada, 2),
                    Math.Round(reembolsoUsd * tasaAplicada, 2),
                    usuarioId,
                    dto.CuentaContableExcedenteId,
                    devolucionCajaBs);
                if (!resAsiento.Generada)
                {
                    var detErr = resAsiento.Advertencia ?? resAsiento.Mensaje;
                    throw new InvalidOperationException($"No se pudo generar el asiento contable de la nota de ajuste: {detErr}");
                }

                await transaction.CommitAsync();

                if (_imprentaService != null && string.Equals(nota.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase))
                {
                    var logNota = await _imprentaService.TimbrarVentaRecienCreadaAsync(nota.VentaId, nota.EmpresaId);
                    nota.EstadoTimbradoDigital = logNota.EstadoTimbrado;
                    nota.NumeroControl = logNota.NumeroControlAsignado ?? nota.NumeroControl;
                    nota.FechaAsignacionControl = logNota.FechaAsignacionControl;
                    nota.HoraAsignacionControl = logNota.HoraAsignacionControl;
                    nota.TransaccionIdDigital = logNota.TransaccionId;
                    nota.MensajeTimbradoDigital = logNota.MensajeRespuesta;
                    nota.EstadoCorreoDigital = logNota.EstadoCorreo;
                }

                nota.FacturaOrigenNumero = facturaOrigen.NumeroFactura;
                nota.NotaRevertidaNumero = notaRevertida?.NumeroFactura;
                return nota;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        private static VentaDetalle CrearDetalleHeredado(
            VentaDetalle orig,
            decimal cantidad,
            decimal pUnitUsd,
            decimal subUsd,
            decimal totUsd,
            decimal pUnitBs,
            decimal subBs,
            decimal ivaBs,
            decimal totBs) => new()
        {
            DetalleOrigenId = orig.IdDetalle,
            CodigoProd = orig.CodigoProd,
            IdProductoUnidad = orig.IdProductoUnidad,
            NombreUnidad = orig.NombreUnidad,
            ConceptoOperacionalId = orig.ConceptoOperacionalId,
            DescripcionFiscal = orig.DescripcionFiscal,
            DescripcionSnapshot = orig.DescripcionSnapshot,
            Cantidad = cantidad,
            TasaIVA = orig.TasaIVA,
            PrecioUnitarioMonedaBase = pUnitUsd,
            SubtotalLineaMonedaBase = subUsd,
            TotalLineaMonedaBase = totUsd,
            PrecioUnitarioMonedaExt = pUnitBs,
            SubtotalLineaMonedaExt = subBs,
            IvaLineaMonedaExt = ivaBs,
            TotalLineaMonedaExt = totBs,
            EsCuentaDeTerceros = orig.EsCuentaDeTerceros,
            MedicoId = orig.MedicoId,
            MedicoNombre = orig.MedicoNombre,
            MedicoRif = orig.MedicoRif,
            PorcentajeComisionClinica = orig.PorcentajeComisionClinica,
            NaturalezaItem = orig.NaturalezaItem,
            CostoUnitarioMonedaBase = orig.CostoUnitarioMonedaBase,
            PorcentajeMargenAplicado = orig.PorcentajeMargenAplicado,
            ProductoLoteId = orig.ProductoLoteId,
            NumeroLote = orig.NumeroLote,
            CategoriaFiscalClinica = orig.CategoriaFiscalClinica,
            EsInsumoDescartable = orig.EsInsumoDescartable
        };

        public async Task<bool> AnularVentaAsync(
            int IdVenta,
            int usuarioId = 1,
            bool confirmacionRetencionFisica = false,
            string? usuarioSupervisor = null,
            string? motivoAnulacion = null)
        {
            var venta = await _context.Ventas
                .Include(v => v.Detalles)
                .FirstOrDefaultAsync(v => v.VentaId == IdVenta);

            if (venta == null) throw new Exception("La venta no existe.");
            if (venta.IsAnulada) throw new Exception("Esta venta ya fue anulada previamente.");
            if (!string.Equals(venta.TipoDocumento ?? "FAC", "FAC", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("No se puede anular físicamente una Nota de Crédito o Débito; emita un documento de ajuste contrario si corresponde.");
            if (string.Equals(venta.EstadoFiscal, "ANULADA_NC", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Esta factura ya fue anulada mediante Nota de Crédito y no puede anularse físicamente.");
            var tieneNotas = await _context.Ventas.AsNoTracking()
                .AnyAsync(n => n.FacturaOrigenId == IdVenta && !n.IsAnulada);
            if (tieneNotas)
                throw new InvalidOperationException("La factura posee Notas de Crédito/Débito emitidas y no puede anularse físicamente.");

            // Impedir anulación si algún honorario médico ya fue liquidado activamente
            var detalleIds = venta.Detalles.Select(d => d.IdDetalle).ToList();
            if (detalleIds.Count > 0)
            {
                var tieneLiquidacionActiva = await _context.LiquidacionesMedicosDetalles
                    .Include(ld => ld.LiquidacionMedico)
                    .AnyAsync(ld => detalleIds.Contains(ld.VentaDetalleId)
                        && ld.LiquidacionMedico != null
                        && ld.LiquidacionMedico.Estado != "Anulada");
                if (tieneLiquidacionActiva)
                    throw new InvalidOperationException("No se puede anular la venta porque contiene honorarios médicos ya liquidados. Anule primero la liquidación.");
            }

            var ordenCashea = await _context.OrdenesCashea
                .FirstOrDefaultAsync(o => o.VentaId == IdVenta && o.EmpresaId == venta.EmpresaId && o.Estado != "CANCELADA");
            if (ordenCashea != null && ordenCashea.Estado == "LIQUIDADA")
                throw new InvalidOperationException("No se puede anular la factura porque su orden Cashea ya fue liquidada en lote.");

            var movsCaja = await _context.MovimientosCaja
                .Where(m => m.EmpresaId == venta.EmpresaId
                    && m.OrigenModulo == "VENTA"
                    && m.OrigenId == IdVenta
                    && m.EstadoLiquidacion != "ANULADO")
                .ToListAsync();
            if (movsCaja.Any(m => m.EstadoLiquidacion == "LIQUIDADO_BANCO"))
                throw new InvalidOperationException("No se puede anular la factura porque sus cobros de caja ya fueron liquidados/depositados en banco.");

            // Validación e integración en línea TFHKA /api/Anular antes de modificar saldos/asientos locales
            if (string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase) && _imprentaService != null)
            {
                var estaTimbrada = await _imprentaService.VerificarEstadoAntesDeAnularAsync(venta);
                if (estaTimbrada)
                {
                    if (string.IsNullOrWhiteSpace(motivoAnulacion))
                        throw new InvalidOperationException("Debe indicar el motivo de la anulación para transmitirlo a la Imprenta Digital (TFHKA).");

                    var resAnul = await _imprentaService.AnularDocumentoEnImprentaAsync(venta, motivoAnulacion.Trim());
                    if (!resAnul.Exitoso)
                    {
                        throw new InvalidOperationException(
                            $"La Imprenta Digital TFHKA rechazó la anulación directa (código {resAnul.CodigoRespuestaApi ?? "ERR"}): {resAnul.Mensaje}. Este documento digital ya no puede anularse directamente; debe emitir una Nota de Crédito (02).");
                    }
                }
                venta.EstadoTimbradoDigital = "ANULADO_DIGITAL";
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                // Las ventas de origen FISCAL nunca tocaron stock ni kardex:
                // su anulación tampoco revierte inventario (sólo cambia estado).
                if (venta.Origen != "Fiscal")
                {
                foreach (var detalle in venta.Detalles)
                {
                    // Buscamos el producto maestro
                    var producto = await _context.Productos
                        .FirstOrDefaultAsync(p => p.CodigoProd == detalle.CodigoProd && p.EmpresaId == venta.EmpresaId);

                    if (producto != null && producto.ControlaInventario)
                    {
                        // 2. RECUPERAR EQUIVALENCIA
                        // Buscamos la unidad específica que se usó en esa línea de venta
                        var unidad = await _context.ProductosUnidad
                            .FirstOrDefaultAsync(u => u.IdProductoUnidad == detalle.IdProductoUnidad
                                && u.CodigoProd == detalle.CodigoProd);

                        // Si no se encuentra la unidad por alguna razón, asumimos factor 1 (seguridad)
                        decimal equivalencia = unidad?.CantidadEquivalente ?? 1;
                        decimal cantidadADevolver = detalle.Cantidad * equivalencia;

                        // 3. REVERSIÓN DE STOCK (y lote FEFO si aplica)
                        producto.StockActual += cantidadADevolver;
                        if (detalle.ProductoLoteId.HasValue)
                        {
                            var lote = await _context.ProductoLotes.FirstOrDefaultAsync(l => l.Id == detalle.ProductoLoteId.Value);
                            if (lote != null)
                            {
                                lote.StockDisponible += cantidadADevolver;
                                lote.Activo = true;
                            }
                        }

                        // 4. REGISTRO EN KARDEX (Entrada por devolución)
                        var movimientoAnulacion = new InventarioMovimiento
                        {
                            EmpresaId = venta.EmpresaId,
                            CodigoProd = detalle.CodigoProd,
                            Tipo = "ENTRADA",
                            Concepto = $"Anulación Venta Fact #{venta.NumeroFactura}",
                            Cantidad = cantidadADevolver,
                            CostoUnitarioUSD = producto.CostoUnitarioBase,
                            Fecha = DateHelper.GetVenezuelaTime(),
                            ProductoLoteId = detalle.ProductoLoteId,
                            NumeroLote = detalle.NumeroLote
                        };
                        _context.InventarioMovimientos.Add(movimientoAnulacion);
                    }
                }
                } // fin Origen != "Fiscal" (sin reversión de inventario)

                // 5. BLINDAJE DE CUENTAS POR COBRAR (CxC) Y ÓRDENES CASHEA
                if (ordenCashea != null)
                {
                    ordenCashea.Estado = "CANCELADA";
                    ordenCashea.MontoPendienteUSD = 0m;
                }

                var cxcs = await _context.CuentasPorCobrar
                    .Where(c => c.VentaId == IdVenta && c.EmpresaId == venta.EmpresaId)
                    .ToListAsync();
                foreach (var cxc in cxcs)
                {
                    cxc.Estado = "Anulada";
                    cxc.SaldoPendienteUSD = 0;
                }

                // 6. ANULACIÓN DE MOVIMIENTOS DE CAJA Y BANCARIOS PENDIENTES
                foreach (var mc in movsCaja)
                    mc.EstadoLiquidacion = "ANULADO";

                var movsBancos = await _context.MovimientosBancarios
                    .Where(m => m.EmpresaId == venta.EmpresaId && m.OrigenModulo == "VENTA" && m.OrigenId == IdVenta && m.EstadoConciliacion == "PENDIENTE")
                    .ToListAsync();
                foreach (var mb in movsBancos)
                    mb.EstadoConciliacion = "ANULADO";

                // 6B. RESTAURAR ANTICIPOS APLICADOS A ESTA FACTURA
                var appsAnticipo = await _context.VentasAnticiposAplicados
                    .Include(va => va.AnticipoPaciente)
                    .Where(va => va.VentaId == IdVenta && va.EmpresaId == venta.EmpresaId)
                    .ToListAsync();
                foreach (var app in appsAnticipo)
                {
                    if (app.AnticipoPaciente != null && app.AnticipoPaciente.Estado != "ANULADO")
                    {
                        app.AnticipoPaciente.SaldoDisponibleUSD = Math.Min(
                            app.AnticipoPaciente.MontoUSD,
                            Math.Round(app.AnticipoPaciente.SaldoDisponibleUSD + app.MontoAplicadoUSD, 2, MidpointRounding.AwayFromZero));
                        app.AnticipoPaciente.SaldoDisponibleVES = Math.Min(
                            app.AnticipoPaciente.MontoVES,
                            Math.Round(app.AnticipoPaciente.SaldoDisponibleVES + app.MontoAplicadoVES, 2, MidpointRounding.AwayFromZero));
                        app.AnticipoPaciente.Estado = app.AnticipoPaciente.SaldoDisponibleUSD >= app.AnticipoPaciente.MontoUSD - 0.01m
                            ? "DISPONIBLE"
                            : "APLICADO_PARCIAL";
                    }
                    _context.VentasAnticiposAplicados.Remove(app);
                }

                // 7. REVERSIÓN CONTABLE AUTOMÁTICA (M3)
                if (venta.AsientoContableId.HasValue)
                {
                    await _motor.GenerarAsientoReversionVentaAsync(venta, usuarioId);
                }

                // 8. CAMBIO DE ESTADO Y PERSISTENCIA
                var esTicketNoFiscal = !venta.EsDocumentoFiscal
                    || string.Equals(venta.FormatoEmision, "TICKET_NO_FISCAL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(venta.EstadoFiscal, "NO_FISCAL", StringComparison.OrdinalIgnoreCase);

                venta.IsAnulada = true;
                venta.EstadoFiscal = esTicketNoFiscal ? "ANULADA_NO_FISCAL" : "ANULADA_FISICA";
                if (!esTicketNoFiscal)
                    venta.TipoTransaccion = "03";
                if (!esTicketNoFiscal && confirmacionRetencionFisica)
                    venta.ConfirmacionRetencionFisica = true;
                if (!string.IsNullOrWhiteSpace(usuarioSupervisor))
                    venta.UsuarioAnulacionFisica = usuarioSupervisor.Trim();
                if (!string.IsNullOrWhiteSpace(motivoAnulacion))
                    venta.ObservacionAnulacion = motivoAnulacion.Trim();
        
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
        
                return true;
            }
            catch (InvalidOperationException)
            {
                await transaction.RollbackAsync();
                throw;
            }
            catch (Exception ex)
            {
                // Si algo falla (ej. error de base de datos), no se devuelve stock ni se anula nada
                await transaction.RollbackAsync();
                throw new Exception($"Error crítico al anular: {ex.Message}");
            }
        }

        public async Task<ReporteCajaDTO> GetReporteDiarioAsync(DateTime? fechaParametro, string? usuario, int empresaId)
        {
            var hoyVenezuela = fechaParametro ?? DateHelper.GetVenezuelaTime();

            var querySesion = _context.CajaSesiones
                .AsNoTracking()
                .Where(s => s.IsAbierta && s.EmpresaId == empresaId);
            if (!string.IsNullOrWhiteSpace(usuario))
                querySesion = querySesion.Where(s => s.Usuario == usuario);

            var sesionActiva = await querySesion
                .OrderByDescending(s => s.FechaApertura)
                .FirstOrDefaultAsync();

            if (sesionActiva == null)
                return new ReporteCajaDTO { Fecha = hoyVenezuela };

            var queryVentas = _context.Ventas
                .AsNoTracking()
                .Include(v => v.Pagos)
                .Include(v => v.Detalles)
                .Where(v => v.CajaSesionId == sesionActiva.Id
                    && !v.IsAnulada
                    && (v.Origen == null || v.Origen != "Fiscal"));

            var ventas = await queryVentas.ToListAsync();

            return CalcularReporteCaja(ventas, hoyVenezuela);
        }

        /// <summary>
        /// Corte Z (diario): reporte del día calendario, independiente del turno.
        /// Separa ingresos propios vs. honorarios de terceros (Art. 10 LIVA) y
        /// expone los métodos de pago de la clínica (PUNTO_VENTA / ZELLE).
        /// </summary>
        public async Task<ReporteCajaDTO> GetReporteZAsync(DateTime? fechaParametro, int empresaId)
        {
            var dia = (fechaParametro ?? DateHelper.GetVenezuelaTime()).Date;
            var inicio = dia;
            var fin = dia.AddDays(1);

            var queryVentas = _context.Ventas
                .AsNoTracking()
                .Include(v => v.Pagos)
                .Include(v => v.Detalles)
                .Where(v => v.FechaVenta >= inicio && v.FechaVenta < fin && !v.IsAnulada && (v.Origen == null || v.Origen != "Fiscal"));

            queryVentas = queryVentas.Where(v => v.EmpresaId == empresaId);

            var ventas = await queryVentas.ToListAsync();

            return CalcularReporteCaja(ventas, dia);
        }

        private static decimal SignoDoc(Venta v)
            => string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;

        private ReporteCajaDTO CalcularReporteCaja(List<Venta> ventas, DateTime fecha)
        {
            var ventasContado = ventas.Where(v => !v.EsCredito).ToList();
            var ventasCredito = ventas.Where(v => v.EsCredito || v.EsVentaMixta || v.EsVentaCashea).ToList();

            return new ReporteCajaDTO
            {
                Fecha = fecha,
                CantidadVentas = ventas.Count(v => !string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)),
                TotalVendidoUSD = Math.Round(ventas.Sum(v => SignoDoc(v) * v.TotalMonedaBase), 2),
                TotalVendidoVES = Math.Round(ventas.Sum(v => SignoDoc(v) * v.TotalMonedaExt), 2),

                TotalCreditoUSD = Math.Round(
                    ventas.Where(v => v.EsCredito).Sum(v => SignoDoc(v) * v.TotalMonedaBase)
                    + ventas.Where(v => v.EsVentaCashea).Sum(v => SignoDoc(v) * v.MontoFinanciadoCasheaUSD)
                    + ventas.Where(v => v.EsVentaMixta && !v.EsVentaCashea && !v.EsCredito)
                        .Sum(v => SignoDoc(v) * Math.Max(0m, v.TotalMonedaBase - v.MontoInicialPagadoUSD - v.TotalAplicadoAnticiposUSD)), 2),
                TotalCreditoVES = Math.Round(
                    ventas.Where(v => v.EsCredito).Sum(v => SignoDoc(v) * v.TotalMonedaExt)
                    + ventas.Where(v => v.EsVentaCashea).Sum(v => SignoDoc(v) * v.MontoFinanciadoCasheaUSD * v.TasaDeCambio)
                    + ventas.Where(v => v.EsVentaMixta && !v.EsVentaCashea && !v.EsCredito)
                        .Sum(v => SignoDoc(v) * Math.Max(0m, v.TotalMonedaExt - Math.Round(v.MontoInicialPagadoUSD * v.TasaDeCambio, 2) - v.TotalAplicadoAnticiposVES)), 2),
                CantidadCredito = ventasCredito.Count,

                MontoEfectivoUSD = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("EFECTIVO_USD"))
                    .Sum(p => p.MontoMonedaBase),

                MontoEfectivoVES = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("EFECTIVO_VES"))
                    .Sum(p => p.MontoMonedaExt),

                MontoPagoMovil = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("PAGO_MOVIL"))
                    .Sum(p => p.MontoMonedaExt),

                MontoBDV = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("PUNTO_BDV"))
                    .Sum(p => p.MontoMonedaExt),

                MontoBancamiga = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("PUNTO_BANCAMIGA"))
                    .Sum(p => p.MontoMonedaExt),

                MontoMetal = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("METAL"))
                    .Sum(p => p.MontoMonedaBase),

                // Métodos de Facturación Clínica (el POS usa BDV/Bancamiga).
                // Zelle se captura y reconcilia en USD (MontoMonedaBase).
                MontoPuntoVenta = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("PUNTO_VENTA"))
                    .Sum(p => p.MontoMonedaExt),

                MontoZelle = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("ZELLE"))
                    .Sum(p => p.MontoMonedaBase),

                MontoZelleVES = ventasContado.SelectMany(v => v.Pagos)
                    .Where(p => p.MetodoPago.ToUpper().Contains("ZELLE"))
                    .Sum(p => p.MontoMonedaExt),

                // Separación Art. 10 LIVA (propios vs. honorarios de terceros).
                IngresosPropiosUSD = Math.Round(ventas.SelectMany(v => v.Detalles.Select(d => new { v, d }))
                    .Where(x => !x.d.EsCuentaDeTerceros)
                    .Sum(x => SignoDoc(x.v) * x.d.TotalLineaMonedaBase), 2),
                HonorariosTercerosUSD = Math.Round(ventas.SelectMany(v => v.Detalles.Select(d => new { v, d }))
                    .Where(x => x.d.EsCuentaDeTerceros)
                    .Sum(x => SignoDoc(x.v) * x.d.TotalLineaMonedaBase), 2),
                IngresosPropiosVES = Math.Round(ventas.SelectMany(v => v.Detalles.Select(d => new { v, d }))
                    .Where(x => !x.d.EsCuentaDeTerceros)
                    .Sum(x => SignoDoc(x.v) * x.d.TotalLineaMonedaExt), 2),
                HonorariosTercerosVES = Math.Round(ventas.SelectMany(v => v.Detalles.Select(d => new { v, d }))
                    .Where(x => x.d.EsCuentaDeTerceros)
                    .Sum(x => SignoDoc(x.v) * x.d.TotalLineaMonedaExt), 2)
            };
        }

        // =========================================================================
        // MODO MÁQUINA FISCAL: PRE-VALIDACIÓN 2 PASOS + ANULADA EN MÁQUINA
        // =========================================================================
        public async Task<PrevalidacionFiscalResultDto> PrevalidarVentaFiscalAsync(
            Venta venta,
            int usuarioId,
            string? usuarioNombre = null)
        {
            if (venta == null || venta.EmpresaId <= 0)
                throw new InvalidOperationException("EmpresaId es obligatorio para pre-validar la venta.");
            if (venta.Detalles == null || !venta.Detalles.Any())
                throw new InvalidOperationException("No hay artículos en la venta.");

            var empresa = await _context.Empresa
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == venta.EmpresaId)
                ?? throw new InvalidOperationException("Empresa no encontrada.");

            var formatoPreval = !string.IsNullOrWhiteSpace(venta.FormatoEmision)
                ? venta.FormatoEmision.Trim().ToUpperInvariant()
                : (!string.IsNullOrWhiteSpace(empresa.FormatoEmision) ? empresa.FormatoEmision.Trim().ToUpperInvariant() : "MAQUINA_FISCAL");

            Cliente cliente;
            if (venta.ClienteId <= 0)
            {
                if (string.Equals(formatoPreval, "DIGITAL", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("En Facturación Digital no se permite emitir a 'CLIENTE EVENTUAL (V-00000000-0)'. Seleccione o registre un cliente con Cédula o RIF real.");
                if (venta.EsCredito || venta.EsVentaMixta || venta.EsVentaCashea)
                    throw new InvalidOperationException("No se permiten ventas a crédito, mixtas o Cashea para el CLIENTE EVENTUAL. Seleccione un cliente registrado.");

                cliente = await ObtenerOAsegurarClienteEventualAsync(venta.EmpresaId);
                venta.ClienteId = cliente.Id;
            }
            else
            {
                cliente = await _context.Clientes
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == venta.ClienteId && c.EmpresaId == venta.EmpresaId)
                    ?? throw new InvalidOperationException("El cliente fiscal seleccionado no es válido para esta empresa.");

                if ((venta.EsCredito || venta.EsVentaMixta || venta.EsVentaCashea)
                    && IdentificacionFiscalHelper.EsClienteEventual(cliente.Rif, cliente.Nombre))
                {
                    throw new InvalidOperationException("No se permiten ventas a crédito, mixtas o Cashea para el CLIENTE EVENTUAL. Seleccione un cliente registrado.");
                }
            }

            if (string.IsNullOrWhiteSpace(cliente.Rif))
                throw new InvalidOperationException("El cliente seleccionado no posee RIF o Cédula válida.");

            var fechaRef = venta.FechaVenta == default ? DateHelper.GetVenezuelaTime() : venta.FechaVenta;
            await _context.ValidarPeriodoAbiertoParaDocumentoAsync(venta.EmpresaId, fechaRef, "pre-validar la venta");

            if (!venta.EsCredito)
            {
                var sesion = venta.CajaSesionId.HasValue && venta.CajaSesionId.Value > 0
                    ? await _context.CajaSesiones.AsNoTracking().FirstOrDefaultAsync(s => s.Id == venta.CajaSesionId.Value && s.EmpresaId == venta.EmpresaId && s.IsAbierta)
                    : await _context.CajaSesiones.AsNoTracking()
                        .OrderByDescending(s => s.FechaApertura)
                        .FirstOrDefaultAsync(s => s.IsAbierta && s.EmpresaId == venta.EmpresaId
                            && (string.IsNullOrWhiteSpace(usuarioNombre) || s.Usuario == usuarioNombre));
                if (sesion == null)
                    throw new InvalidOperationException("No hay un turno de caja abierto para emitir la factura en Máquina Fiscal.");
            }

            decimal tasaBcv = venta.TasaDeCambio > 0m
                ? venta.TasaDeCambio
                : (venta.TasaDia.GetValueOrDefault() > 0m ? venta.TasaDia.GetValueOrDefault() : 1m);
            var tasasIva = await _context.TasasIVA.AsNoTracking().ToDictionaryAsync(t => t.IdTasaIVA, t => t.Porcentaje);

            var itemsAgente = new List<PrevalidacionFiscalItemDto>();
            decimal subtotalBaseUsdExact = 0m;
            decimal subtotalBaseBs = 0m;
            var gruposIvaBs = new Dictionary<decimal, decimal>();

            var esComercialPreval = string.Equals(empresa.TipoPerfil?.Trim(), "ERP_COMERCIAL", StringComparison.OrdinalIgnoreCase);
            var permitirSinStock = empresa.PermitirFacturarSinStock && esComercialPreval;

            foreach (var d in venta.Detalles)
            {
                var codigo = d.CodigoProd?.Trim() ?? string.Empty;
                var prod = await _context.Productos.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.CodigoProd == codigo && p.EmpresaId == venta.EmpresaId)
                    ?? throw new InvalidOperationException($"Producto {codigo} no existe.");
                var uni = await _context.ProductosUnidad.AsNoTracking()
                    .FirstOrDefaultAsync(u => u.IdProductoUnidad == d.IdProductoUnidad && u.CodigoProd == codigo)
                    ?? throw new InvalidOperationException($"Unidad de medida inválida para {codigo}.");

                var cantReal = d.Cantidad * uni.CantidadEquivalente;
                if (!permitirSinStock && prod.ControlaInventario && prod.StockActual < cantReal)
                    throw new InvalidOperationException($"Stock insuficiente para {prod.Descripcion}. Disponible: {prod.StockActual} (Requerido: {cantReal}).");

                var pctIvaFicha = tasasIva.TryGetValue(prod.IdTasaIVA, out var pctProd) ? pctProd : 0m;
                var pctIva = esComercialPreval ? pctIvaFicha : (d.TasaIVA > 0m ? d.TasaIVA : pctIvaFicha);

                var pUnitUsd = Math.Round(d.PrecioUnitarioMonedaBase, 4, MidpointRounding.AwayFromZero);
                var pUnitSinIvaBs = Math.Round(pUnitUsd * tasaBcv, 2, MidpointRounding.AwayFromZero);
                var subLineaBs = Math.Round(pUnitSinIvaBs * d.Cantidad, 2, MidpointRounding.AwayFromZero);

                subtotalBaseUsdExact += pUnitUsd * d.Cantidad;
                subtotalBaseBs += subLineaBs;
                if (pctIva > 0m)
                {
                    var keyPct = Math.Round(pctIva, 2);
                    gruposIvaBs[keyPct] = (gruposIvaBs.TryGetValue(keyPct, out var acum) ? acum : 0m) + subLineaBs;
                }

                var desc = !string.IsNullOrWhiteSpace(prod.DescripcionCorta)
                    ? prod.DescripcionCorta.Trim()
                    : (!string.IsNullOrWhiteSpace(d.DescripcionSnapshot) ? d.DescripcionSnapshot.Trim() : prod.Descripcion);
                itemsAgente.Add(new PrevalidacionFiscalItemDto
                {
                    CodigoProd = codigo,
                    Descripcion = desc,
                    Cantidad = d.Cantidad,
                    PrecioUnitarioBs = pUnitSinIvaBs,
                    AlicuotaIva = pctIva,
                    PrecioIncluyeIva = false
                });
            }

            var subtotalBaseUsd = Math.Round(subtotalBaseUsdExact, 2, MidpointRounding.AwayFromZero);
            subtotalBaseBs = Math.Round(subtotalBaseBs, 2, MidpointRounding.AwayFromZero);
            decimal ivaBs = Math.Round(
                gruposIvaBs.Sum(g => Math.Round(g.Value * (g.Key / 100m), 2, MidpointRounding.AwayFromZero)),
                2, MidpointRounding.AwayFromZero);
            var totalConIvaBs = Math.Round(subtotalBaseBs + ivaBs, 2, MidpointRounding.AwayFromZero);
            var totalConIvaUsd = Math.Round(totalConIvaBs / (tasaBcv > 0m ? tasaBcv : 1m), 2, MidpointRounding.AwayFromZero);

            var calcIgtf = IgtfHelper.Calcular(
                empresa.TipoContribuyente,
                venta.ExonerarIgtf,
                totalConIvaUsd,
                totalConIvaBs,
                tasaBcv,
                venta.Pagos,
                venta.TotalAplicadoAnticiposUSD);

            var mapa = ResolverMapaMediosPagoEmpresa(empresa.MapaMediosPagoFiscalJson);
            var pagosAgente = new List<PrevalidacionFiscalPagoDto>();
            if (venta.EsCredito)
            {
                pagosAgente.Add(new PrevalidacionFiscalPagoDto
                {
                    MedioPago = "CREDITO",
                    CodigoFiscal = mapa.TryGetValue("CREDITO", out var codCred) ? codCred : "06",
                    MontoBs = totalConIvaBs,
                    MontoUsd = totalConIvaUsd
                });
            }
            else if (venta.Pagos != null && venta.Pagos.Count > 0)
            {
                foreach (var p in venta.Pagos)
                {
                    var key = (p.MetodoPago ?? "EFECTIVO_BS").Trim().ToUpperInvariant();
                    var codigoFiscal = mapa.TryGetValue(key, out var mapped) ? mapped : ResolverFallbackCodigoFiscal(key);
                    if ((key.Contains("USD") || key.Contains("ZELLE") || key.Contains("DIVISA")) && codigoFiscal == "07")
                        throw new InvalidOperationException("El código fiscal '07' (Divisas sin (*)) está bloqueado para divisas con IGTF; use '20'–'24'.");

                    var mUsd = p.MontoMonedaBase > 0m ? p.MontoMonedaBase : Math.Round(p.MontoMonedaExt / tasaBcv, 2, MidpointRounding.AwayFromZero);
                    var mBs = p.MontoMonedaExt > 0m ? p.MontoMonedaExt : Math.Round(mUsd * tasaBcv, 2, MidpointRounding.AwayFromZero);

                    pagosAgente.Add(new PrevalidacionFiscalPagoDto
                    {
                        MedioPago = key,
                        CodigoFiscal = codigoFiscal,
                        MontoBs = Math.Round(mBs, 2, MidpointRounding.AwayFromZero),
                        MontoUsd = Math.Round(mUsd, 2, MidpointRounding.AwayFromZero),
                        Referencia = p.Referencia
                    });
                }
            }
            else
            {
                pagosAgente.Add(new PrevalidacionFiscalPagoDto
                {
                    MedioPago = "EFECTIVO_BS",
                    CodigoFiscal = "01",
                    MontoBs = totalConIvaBs,
                    MontoUsd = totalConIvaUsd
                });
            }

            var rifEmpNorm = new string((empresa.RIF ?? string.Empty).Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
            var infoLineas = new List<string>
            {
                $"Tasa BCV: {tasaBcv:0.0000} Bs/$",
                $"Ref. Total USD: ${totalConIvaUsd:0.00}"
            };
            if (!string.IsNullOrWhiteSpace(cliente.Direccion))
                infoLineas.Add($"Dir: {cliente.Direccion}");
            if (!string.IsNullOrWhiteSpace(venta.NumeroOrdenCashea))
                infoLineas.Add($"Cashea: {venta.NumeroOrdenCashea}");

            return new PrevalidacionFiscalResultDto
            {
                Ok = true,
                PayloadAgente = new PrevalidacionPayloadAgenteDto
                {
                    RifEmpresaEsperado = rifEmpNorm,
                    ClienteRif = cliente.Rif,
                    ClienteNombre = cliente.Nombre,
                    LineasInformativas = infoLineas,
                    Items = itemsAgente,
                    Pagos = pagosAgente
                },
                Resumen = new PrevalidacionFiscalResumenDto
                {
                    SubtotalBaseBs = subtotalBaseBs,
                    IvaBs = ivaBs,
                    TotalConIvaBs = totalConIvaBs,
                    BaseIgtfBs = calcIgtf.BaseIgtfMonedaExt,
                    IgtfBs = calcIgtf.MontoIgtfMonedaExt,
                    TotalAPagarBs = calcIgtf.TotalAPagarMonedaExt,
                    TasaDeCambio = tasaBcv,
                    SerialMaquinaEsperado = empresa.SerialMaquinaFiscal ?? string.Empty,
                    UrlAgenteFiscal = string.IsNullOrWhiteSpace(empresa.UrlAgenteFiscal) ? "http://localhost:5180" : empresa.UrlAgenteFiscal
                }
            };
        }

        public async Task<Venta> RegistrarAnuladaMaquinaFiscalAsync(
            RegistrarAnuladaMaquinaFiscalDto dto,
            int usuarioId,
            string usuarioNombre)
        {
            if (dto == null || dto.EmpresaId <= 0)
                throw new InvalidOperationException("EmpresaId es obligatorio.");
            if (string.IsNullOrWhiteSpace(dto.NumeroFactura))
                throw new InvalidOperationException("NumeroFactura es obligatorio para registrar la factura anulada en máquina fiscal.");

            var empresa = await _context.Empresa.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == dto.EmpresaId)
                ?? throw new InvalidOperationException("Empresa no encontrada.");

            var serial = !string.IsNullOrWhiteSpace(dto.SerialMaquinaFiscal)
                ? dto.SerialMaquinaFiscal.Trim().ToUpperInvariant()
                : (empresa.SerialMaquinaFiscal?.Trim().ToUpperInvariant() ?? string.Empty);

            var numeroFac = dto.NumeroFactura.Trim();
            var fecha = dto.FechaVenta ?? DateHelper.GetVenezuelaTime();
            await _context.ValidarPeriodoAbiertoParaDocumentoAsync(dto.EmpresaId, fecha, "registrar factura anulada en máquina fiscal");

            var existe = await _context.Ventas.AsNoTracking().AnyAsync(v =>
                v.EmpresaId == dto.EmpresaId
                && v.SerialMaquinaFiscal == serial
                && (v.TipoDocumento == "FAC" || string.IsNullOrEmpty(v.TipoDocumento))
                && v.NumeroFactura == numeroFac);
            if (existe)
                throw new InvalidOperationException($"El ticket #{numeroFac} del serial {serial} ya está registrado en esta empresa.");

            int clienteId;
            if (dto.ClienteId.HasValue && dto.ClienteId.Value > 0 && await _context.Clientes.AnyAsync(c => c.Id == dto.ClienteId.Value && c.EmpresaId == dto.EmpresaId))
            {
                clienteId = dto.ClienteId.Value;
            }
            else
            {
                var cliEventual = await ObtenerOAsegurarClienteEventualAsync(dto.EmpresaId);
                clienteId = cliEventual.Id;
            }

            var ventaAnulada = new Venta
            {
                EmpresaId = dto.EmpresaId,
                ClienteId = clienteId,
                FechaVenta = fecha,
                NumeroFactura = numeroFac,
                NumeroControl = null,
                SerialMaquinaFiscal = string.IsNullOrWhiteSpace(serial) ? null : serial,
                NumeroReporteZ = string.IsNullOrWhiteSpace(dto.NumeroReporteZ) ? null : dto.NumeroReporteZ.Trim(),
                TipoDocumento = "FAC",
                TipoTransaccion = "03",
                IsAnulada = true,
                EstadoFiscal = "ANULADA_FISICA",
                ObservacionAnulacion = string.IsNullOrWhiteSpace(dto.Motivo) ? "Factura anulada físicamente en máquina fiscal." : dto.Motivo.Trim(),
                FormatoEmision = "MAQUINA_FISCAL",
                Origen = "POS",
                TipoMoneda = "USD",
                TasaDeCambio = 0m,
                TasaDia = 0m,
                SubtotalMonedaBase = 0m,
                IvaMonedaBase = 0m,
                TotalMonedaBase = 0m,
                SubtotalMonedaExt = 0m,
                IvaMonedaExt = 0m,
                TotalMonedaExt = 0m,
                TotalAPagarMonedaBase = 0m,
                TotalAPagarMonedaExt = 0m,
                TotalUSD = 0m,
                TotalVES = 0m,
                EsCredito = false,
                CajaSesionId = null,
                Usuario = string.IsNullOrWhiteSpace(usuarioNombre) ? "CAJA" : usuarioNombre
            };

            _context.Ventas.Add(ventaAnulada);
            await _context.SaveChangesAsync();
            return ventaAnulada;
        }

        private static Dictionary<string, string> ResolverMapaMediosPagoEmpresa(string? json)
        {
            var def = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EFECTIVO_BS"] = "01",
                ["EFECTIVO_VES"] = "01",
                ["CHEQUE"] = "02",
                ["TARJETA_DEBITO"] = "03",
                ["PUNTO_VENTA"] = "03",
                ["PUNTO_BDV"] = "03",
                ["PUNTO_BANCAMIGA"] = "03",
                ["TARJETA_CREDITO"] = "04",
                ["BIOPAGO"] = "05",
                ["CREDITO"] = "06",
                ["TRANSFERENCIA"] = "09",
                ["TRANSFERENCIA_VES"] = "09",
                ["TRANSFERENCIA_BS"] = "09",
                ["PAGO_MOVIL"] = "09",
                ["PAGO_MOVIL_VES"] = "09",
                ["PAGO_MOVIL_BS"] = "09",
                ["DESCUENTO"] = "10",
                ["CASHEA"] = "11",
                ["EFECTIVO_USD"] = "20",
                ["ZELLE"] = "21",
                ["DIVISA_3"] = "22",
                ["DIVISA_4"] = "23",
                ["DIVISA_5"] = "24"
            };

            if (string.IsNullOrWhiteSpace(json)) return def;
            try
            {
                var custom = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (custom != null)
                {
                    foreach (var kv in custom)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                            def[kv.Key.Trim().ToUpperInvariant()] = kv.Value.Trim().PadLeft(2, '0');
                    }
                }
            }
            catch { /* fallback al mapa estándar */ }
            return def;
        }

        private static string ResolverFallbackCodigoFiscal(string metodo)
        {
            if (metodo.Contains("EFECTIVO_USD") || metodo.Contains("METAL")) return "20";
            if (metodo.Contains("ZELLE")) return "21";
            if (metodo.Contains("CASHEA")) return "11";
            if (metodo.Contains("TRANSFER") || metodo.Contains("PAGO_MOVIL")) return "09";
            if (metodo.Contains("BIOPAGO")) return "05";
            if (metodo.Contains("CREDITO") && metodo.Contains("TARJETA")) return "04";
            if (metodo.Contains("PUNTO") || metodo.Contains("DEBITO")) return "03";
            if (metodo.Contains("CHEQUE")) return "02";
            return "01";
        }

        private static (string nivelValidado, string? autorizador) ValidarPrecioYAutorizacionComercial(
            string descripcionProducto,
            ProductosUnidad unidad,
            decimal precioEnviado,
            string? nivelSolicitado,
            bool usuarioEsSupervisorPos,
            string? usuarioActual,
            bool tokenValido,
            string? supervisorToken)
        {
            if (precioEnviado <= 0m)
                throw new InvalidOperationException($"El precio unitario de '{descripcionProducto}' debe ser mayor a 0.");

            var p1Raw = Math.Round(unidad.PrecioMonedaBase ?? 0m, 4, MidpointRounding.AwayFromZero);
            var p2 = Math.Round(unidad.Precio2MonedaBase ?? 0m, 4, MidpointRounding.AwayFromZero);
            var p3 = Math.Round(unidad.Precio3MonedaBase ?? 0m, 4, MidpointRounding.AwayFromZero);
            var p1Def = p1Raw > 0m ? p1Raw : (p2 > 0m ? p2 : p3);

            var nivRaw = (nivelSolicitado ?? string.Empty).Trim().ToUpperInvariant();
            if (Math.Abs(precioEnviado - p1Def) <= 0.005m && nivRaw != "MANUAL")
            {
                var nivOk = nivRaw switch
                {
                    "P2" or "2" when Math.Abs(p2 - p1Def) <= 0.005m => "P2",
                    "P3" or "3" when Math.Abs(p3 - p1Def) <= 0.005m => "P3",
                    _ => "P1"
                };
                return (nivOk, null);
            }

            if (!usuarioEsSupervisorPos && !tokenValido)
            {
                throw new InvalidOperationException(
                    $"Autorización requerida: el precio o tarifa aplicada a '{descripcionProducto}' (${precioEnviado:0.00##}) difiere de la tarifa estándar P1 (${p1Def:0.00##}).");
            }

            var autorizador = tokenValido && !string.IsNullOrWhiteSpace(supervisorToken)
                ? supervisorToken
                : (string.IsNullOrWhiteSpace(usuarioActual) ? "Supervisor" : usuarioActual.Trim());

            if ((nivRaw == "P2" || nivRaw == "2") && p2 > 0m && Math.Abs(precioEnviado - p2) <= 0.005m)
                return ("P2", autorizador);
            if ((nivRaw == "P3" || nivRaw == "3") && p3 > 0m && Math.Abs(precioEnviado - p3) <= 0.005m)
                return ("P3", autorizador);

            if (string.IsNullOrEmpty(nivRaw) && p2 > 0m && Math.Abs(precioEnviado - p2) <= 0.005m)
                return ("P2", autorizador);
            if (string.IsNullOrEmpty(nivRaw) && p3 > 0m && Math.Abs(precioEnviado - p3) <= 0.005m)
                return ("P3", autorizador);

            return ("MANUAL", autorizador);
        }
    }
}