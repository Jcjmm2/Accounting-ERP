using Tyted.API.Data;
using Tyted.API.Models;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Helpers;
using Tyted.API.Models.DTOs;

namespace Tyted.API.Services
{
    public class VentaService
    {
        private readonly TytedContext _context;
        private readonly CorrelativoService _correlativoService; // Agregado
        private readonly MotorAsientosAutomaticos _motor;
        private readonly BancosService? _bancos;

        public VentaService(
            TytedContext context,
            CorrelativoService correlativoService,
            MotorAsientosAutomaticos motor,
            BancosService? bancos = null)
        {
            _context = context;
            _correlativoService = correlativoService;
            _motor = motor;
            _bancos = bancos;
        }

        public async Task<Venta> RegistrarVentaAsync(Venta venta, int usuarioId = 1)
        {
            venta.NumeroFactura = await _correlativoService.GenerarSiguienteNumeroVenta(venta.EmpresaId, "POS");
            if (venta.FechaVenta == default)
                venta.FechaVenta = DateHelper.GetVenezuelaTime();
            venta.TipoMoneda = "USD";

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (venta.ClienteId <= 0)
                    throw new InvalidOperationException("El cliente fiscal seleccionado no es válido para esta empresa.");

                var clienteVenta = await _context.Clientes
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == venta.ClienteId && c.EmpresaId == venta.EmpresaId);
                if (clienteVenta == null)
                    throw new InvalidOperationException("El cliente fiscal seleccionado no es válido para esta empresa.");

                if (venta.Detalles == null || !venta.Detalles.Any())
                    throw new InvalidOperationException("No hay artículos en la venta.");

                var empresa = await _context.Empresa
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == venta.EmpresaId);
                var esEmpresaClinica = string.Equals(empresa?.TipoPerfil?.Trim(), "ERP_CLINICA", StringComparison.OrdinalIgnoreCase);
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
                        if (producto.StockActual < cantidadRealARestar)
                            throw new InvalidOperationException($"Stock insuficiente para {producto.Descripcion}. Disponible: {producto.StockActual} (Requerido: {cantidadRealARestar})");

                        producto.StockActual -= cantidadRealARestar;

                        // Descuento FEFO si el medicamento tiene lotes registrados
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

                        _context.InventarioMovimientos.Add(new InventarioMovimiento
                        {
                            EmpresaId = venta.EmpresaId,
                            CodigoProd = codigoABuscar,
                            Tipo = "SALIDA",
                            Concepto = $"Venta POS - Factura {venta.NumeroFactura}",
                            Cantidad = cantidadRealARestar,
                            CostoUnitarioUSD = producto.CostoUnitarioBase,
                            Fecha = DateHelper.GetVenezuelaTime(),
                            ProductoLoteId = lotePrincipalId,
                            NumeroLote = lotePrincipalNum
                        });
                    }

                    // 7. CÁLCULOS FINANCIEROS DE LA LÍNEA (Basados en la cantidad facturada, no la real)
                    // Nota: El precio ya viene por la unidad seleccionada (Bulto, Gramo, etc.)
                    detalle.PrecioUnitarioMonedaExt = Math.Round(detalle.PrecioUnitarioMonedaBase * venta.TasaDeCambio, 2, MidpointRounding.AwayFromZero);
                    detalle.SubtotalLineaMonedaBase = detalle.Cantidad * detalle.PrecioUnitarioMonedaBase;
                    detalle.SubtotalLineaMonedaExt = Math.Round(detalle.PrecioUnitarioMonedaExt * detalle.Cantidad, 2, MidpointRounding.AwayFromZero);

                    decimal factorIva = detalle.TasaIVA > 0 ? 0.16m : 0m;
                    detalle.IvaLineaMonedaExt = Math.Round(detalle.SubtotalLineaMonedaExt * factorIva, 2, MidpointRounding.AwayFromZero);
                    detalle.TotalLineaMonedaExt = detalle.SubtotalLineaMonedaExt + detalle.IvaLineaMonedaExt;
                    detalle.TotalLineaMonedaBase = Math.Round(detalle.SubtotalLineaMonedaBase * (1 + factorIva), 4, MidpointRounding.AwayFromZero);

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

                // --- TOTALES DE CABECERA ---
                venta.SubtotalMonedaBase = Math.Round(venta.Detalles.Sum(d => d.SubtotalLineaMonedaBase), 2, MidpointRounding.AwayFromZero);
                venta.TotalMonedaBase = Math.Round(venta.Detalles.Sum(d => d.TotalLineaMonedaBase), 2, MidpointRounding.AwayFromZero);
                venta.IvaMonedaBase = Math.Max(0m, Math.Round(venta.TotalMonedaBase - venta.SubtotalMonedaBase, 2, MidpointRounding.AwayFromZero));

                var baseGravadaBs = Math.Round(
                    venta.Detalles.Where(d => d.TasaIVA > 0).Sum(d => d.SubtotalLineaMonedaExt),
                    2, MidpointRounding.AwayFromZero);
                venta.SubtotalMonedaExt = Math.Round(
                    venta.Detalles.Sum(d => d.SubtotalLineaMonedaExt), 2, MidpointRounding.AwayFromZero);
                venta.IvaMonedaExt = Math.Round(baseGravadaBs * 0.16m, 2, MidpointRounding.AwayFromZero);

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
                
// Facturación por Cuenta de Terceros (Esquema A, Art. 10 LIVA / Art. 4
                // Reglamento): si la venta trae honorarios por cuenta de terceros se
                // marca el documento y se fuerza Forma Libre (prohibida máquina fiscal).
                venta.ContieneTerceros = venta.ContieneTerceros || venta.Detalles.Any(d => d.EsCuentaDeTerceros);
                if (venta.ContieneTerceros)
                    venta.FormatoEmision = "FORMA_LIBRE";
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
                    var pagadoTramoA = Math.Round(pagadoCajaDirecto + venta.TotalAplicadoAnticiposUSD, 2);

                    if (venta.MontoInicialCasheaUSD <= 0m)
                    {
                        venta.MontoInicialCasheaUSD = pagadoTramoA > 0m ? pagadoTramoA : 0m;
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
                    var saldoMixtoUsd = Math.Round(venta.TotalMonedaBase - pagadoCajaDirecto - venta.TotalAplicadoAnticiposUSD, 2);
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
                    var esClienteEventual = string.Equals(clienteVenta.Rif?.Trim(), "V-00000000-0", StringComparison.OrdinalIgnoreCase)
                        || (clienteVenta.Nombre?.Contains("EVENTUAL", StringComparison.OrdinalIgnoreCase) == true);
                    if (esClienteEventual)
                    {
                        throw new InvalidOperationException("No se permiten ventas a crédito o mixtas con saldo CxC para el CLIENTE EVENTUAL. Seleccione un cliente registrado.");
                    }

                    var pagadoDirecto = venta.Pagos?.Sum(p => p.MontoMonedaBase) ?? 0m;
                    var saldoFinanciado = Math.Max(0m, Math.Round(venta.TotalMonedaBase - pagadoDirecto - venta.TotalAplicadoAnticiposUSD, 2));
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
            return await _context.Ventas
                .Include(v => v.Cliente)
                .Include(v => v.Detalles)
                .OrderByDescending(v => v.FechaVenta)
                .ToListAsync();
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
            var ventaIds = lista.Select(v => v.VentaId).ToList();
            if (ventaIds.Count > 0)
            {
                var saldosPorVenta = await _context.CuentasPorCobrar
                    .AsNoTracking()
                    .Where(c => c.VentaId.HasValue && ventaIds.Contains(c.VentaId.Value) && c.Estado != "Anulada")
                    .GroupBy(c => c.VentaId!.Value)
                    .Select(g => new { VentaId = g.Key, Saldo = g.Sum(x => x.SaldoPendienteUSD) })
                    .ToDictionaryAsync(x => x.VentaId, x => x.Saldo);

                foreach (var v in lista)
                {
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

        public async Task<bool> AnularVentaAsync(int IdVenta, int usuarioId = 1)
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                // 1. Buscamos la venta con sus detalles y unidades de medida
                var venta = await _context.Ventas
                    .Include(v => v.Detalles)
                    .FirstOrDefaultAsync(v => v.VentaId == IdVenta);

                if (venta == null) throw new Exception("La venta no existe.");
                if (venta.IsAnulada) throw new Exception("Esta venta ya fue anulada previamente.");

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
                var ordenCashea = await _context.OrdenesCashea
                    .FirstOrDefaultAsync(o => o.VentaId == IdVenta && o.EmpresaId == venta.EmpresaId && o.Estado != "CANCELADA");
                if (ordenCashea != null)
                {
                    if (ordenCashea.Estado == "LIQUIDADA")
                        throw new InvalidOperationException("No se puede anular la factura porque su orden Cashea ya fue liquidada en lote.");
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
                var movsCaja = await _context.MovimientosCaja
                    .Where(m => m.EmpresaId == venta.EmpresaId
                        && m.OrigenModulo == "VENTA"
                        && m.OrigenId == IdVenta
                        && m.EstadoLiquidacion != "ANULADO")
                    .ToListAsync();
                if (movsCaja.Any(m => m.EstadoLiquidacion == "LIQUIDADO_BANCO"))
                    throw new InvalidOperationException("No se puede anular la factura porque sus cobros de caja ya fueron liquidados/depositados en banco.");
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
                venta.IsAnulada = true;
        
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

        private ReporteCajaDTO CalcularReporteCaja(List<Venta> ventas, DateTime fecha)
        {
            var ventasContado = ventas.Where(v => !v.EsCredito).ToList();
            var ventasCredito = ventas.Where(v => v.EsCredito || v.EsVentaMixta || v.EsVentaCashea).ToList();

            return new ReporteCajaDTO
            {
                Fecha = fecha,
                CantidadVentas = ventas.Count,
                TotalVendidoUSD = ventas.Sum(v => v.TotalMonedaBase),
                TotalVendidoVES = ventas.Sum(v => v.TotalMonedaExt),

                TotalCreditoUSD = Math.Round(
                    ventas.Where(v => v.EsCredito).Sum(v => v.TotalMonedaBase)
                    + ventas.Where(v => v.EsVentaCashea).Sum(v => v.MontoFinanciadoCasheaUSD)
                    + ventas.Where(v => v.EsVentaMixta && !v.EsVentaCashea && !v.EsCredito)
                        .Sum(v => Math.Max(0m, v.TotalMonedaBase - v.MontoInicialPagadoUSD - v.TotalAplicadoAnticiposUSD)), 2),
                TotalCreditoVES = Math.Round(
                    ventas.Where(v => v.EsCredito).Sum(v => v.TotalMonedaExt)
                    + ventas.Where(v => v.EsVentaCashea).Sum(v => v.MontoFinanciadoCasheaUSD * v.TasaDeCambio)
                    + ventas.Where(v => v.EsVentaMixta && !v.EsVentaCashea && !v.EsCredito)
                        .Sum(v => Math.Max(0m, v.TotalMonedaExt - Math.Round(v.MontoInicialPagadoUSD * v.TasaDeCambio, 2) - v.TotalAplicadoAnticiposVES)), 2),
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
                IngresosPropiosUSD = ventas.SelectMany(v => v.Detalles)
                    .Where(d => !d.EsCuentaDeTerceros)
                    .Sum(d => d.TotalLineaMonedaBase),
                HonorariosTercerosUSD = ventas.SelectMany(v => v.Detalles)
                    .Where(d => d.EsCuentaDeTerceros)
                    .Sum(d => d.TotalLineaMonedaBase),
                IngresosPropiosVES = ventas.SelectMany(v => v.Detalles)
                    .Where(d => !d.EsCuentaDeTerceros)
                    .Sum(d => d.TotalLineaMonedaExt),
                HonorariosTercerosVES = ventas.SelectMany(v => v.Detalles)
                    .Where(d => d.EsCuentaDeTerceros)
                    .Sum(d => d.TotalLineaMonedaExt)
            };
        }
        
    }
}