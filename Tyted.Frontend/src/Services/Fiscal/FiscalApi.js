import axios from 'axios';
import { mensajeErrorApi } from '../Contabilidad/ContabilidadApi';

// API del módulo FISCAL (Libros de IVA SENIAT): ventas y compras con sus
// filtros por periodo/empresa y la integración con los comprobantes contables.
const API_BASE_URL = (import.meta.env.VITE_API_URL || 'http://localhost:5077/api').replace(/\/$/, '');

const api = axios.create({
  baseURL: API_BASE_URL,
  headers: { 'Content-Type': 'application/json' }
});

// JWT (mismo patrón que ContabilidadApi)
api.interceptors.request.use((config) => {
  const token = localStorage.getItem('token') || sessionStorage.getItem('token');
  if (token) config.headers.Authorization = `Bearer ${token}`;
  return config;
}, (error) => Promise.reject(error));

api.interceptors.response.use(
  (response) => response,
  (error) => {
    const tieneToken = Boolean(localStorage.getItem('token') || sessionStorage.getItem('token'));
    if (error.response?.status === 401 && tieneToken) {
      localStorage.removeItem('token');
      localStorage.removeItem('usuario');
      localStorage.removeItem('rol');
      window.location.reload();
    }
    return Promise.reject(error);
  }
);

export { mensajeErrorApi };

// Extrae el nombre de archivo sugerido por el backend (Content-Disposition).
const nombreDesdeCabecera = (headers) => {
  const cabecera = headers?.['content-disposition'] || '';
  const coincidencia = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(cabecera);
  return coincidencia ? decodeURIComponent(coincidencia[1]) : null;
};

export const fiscalApi = {
  // Libro de Ventas: filtra por el rango del periodo contable activo y la empresa
  getVentas: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const params = {};
    if (fechaInicio) params.fechaInicio = fechaInicio;
    if (fechaFin) params.fechaFin = fechaFin;
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/Ventas', { params });
    return response.data;
  },

  // Libro de Ventas unificado SENIAT (Ventas + Resúmenes Z + Retenciones IVA recibidas)
  getLibroVentas: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const response = await api.get('/Ventas/libro-ventas', {
      params: { fechaInicio, fechaFin, empresaId }
    });
    return response.data;
  },

  // Retenciones de IVA recibidas de clientes (Libro de Ventas SENIAT)
  getRetencionesIvaRecibidas: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const params = { empresaId };
    if (fechaInicio) params.fechaInicio = fechaInicio;
    if (fechaFin) params.fechaFin = fechaFin;
    const response = await api.get('/RetencionesIvaRecibidas', { params });
    return response.data;
  },

  getFacturasClienteRetencion: async ({ empresaId, clienteId }) => {
    const response = await api.get('/RetencionesIvaRecibidas/facturas-cliente', {
      params: { empresaId, clienteId }
    });
    return response.data;
  },

  crearRetencionIvaRecibida: async (payload) => {
    const response = await api.post('/RetencionesIvaRecibidas', payload);
    return response.data;
  },

  contabilizarRetencionIvaRecibida: async (id, cuentaContrapartidaClave = null) => {
    const response = await api.post(`/RetencionesIvaRecibidas/${id}/contabilizar`, {
      cuentaContrapartidaClave
    });
    return response.data;
  },

  anularRetencionIvaRecibida: async (id, motivo = '') => {
    const response = await api.put(`/RetencionesIvaRecibidas/${id}/anular`, { motivo });
    return response.data;
  },

  sincronizarRetencionDigital: async (retencionId, empresaId) => {
    const response = await api.post(`/ImprentaDigital/aplicar-retencion/${retencionId}`, null, {
      params: { empresaId }
    });
    return response.data;
  },

  // Libro de Compras: mismos filtros que el de ventas
  getCompras: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const params = {};
    if (fechaInicio) params.fechaInicio = fechaInicio;
    if (fechaFin) params.fechaFin = fechaFin;
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/Compras', { params });
    return response.data;
  },

  // Campos fiscales del documento: tipo de transacción SENIAT (01/02/03) y N° Control
  verificarDuplicadoCompraGasto: async ({
    empresaId,
    codigoProv,
    numeroFactura,
    numeroControl,
    tipoTransaccion,
    excluirId,
    excluirOrigen
  } = {}) => {
    const params = { empresaId };
    if (codigoProv) params.codigoProv = codigoProv;
    if (numeroFactura) params.numeroFactura = numeroFactura;
    if (numeroControl) params.numeroControl = numeroControl;
    if (tipoTransaccion) params.tipoTransaccion = tipoTransaccion;
    if (excluirId) params.excluirId = excluirId;
    if (excluirOrigen) params.excluirOrigen = excluirOrigen;
    const response = await api.get('/Compras/verificar-duplicado', { params });
    return response.data;
  },

  actualizarFiscalVenta: async (id, datos) => {
    const response = await api.put(`/Ventas/${id}/fiscal`, datos);
    return response.data;
  },

  actualizarFiscalCompra: async (id, datos) => {
    const response = await api.put(`/Compras/${id}/fiscal`, datos);
    return response.data;
  },

  // Actualiza un GASTO fiscal (metadatos + montos si aún no tiene asiento ni
  // retención): endpoint PUT /api/fiscal/gastos/{id} que aplica la protección
  // contable (bloquea montos/proveedor cuando el gasto ya fue contabilizado).
  actualizarGastoFiscal: async (id, datos) => {
    const response = await api.put(`/fiscal/gastos/${id}`, datos);
    return response.data;
  },

  // Integración administrativo-contable (BE-F4): genera el comprobante de diario
  // de la operación vía motor de asientos automáticos (idempotente).
  contabilizarVenta: async (id) => {
    const response = await api.post(`/Ventas/${id}/contabilizar`);
    return response.data;
  },

  contabilizarCompra: async (id) => {
    const response = await api.post(`/Compras/${id}/contabilizar`);
    return response.data;
  },

  // -----------------------------------------------------------------------
  // F2: RETENCIONES DE IVA EMITIDAS (correlativo SENIAT AAAAMM + 8 dígitos)
  // -----------------------------------------------------------------------
  getRetencionesIva: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const params = {};
    if (fechaInicio) params.fechaInicio = fechaInicio;
    if (fechaFin) params.fechaFin = fechaFin;
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/retenciones-iva', { params });
    return response.data;
  },

  // porcentaje: 75 o 100 (sobre el IVA de la factura o gasto).
  emitirRetencionIva: async ({
    compraId = null,
    gastoId = null,
    empresaId,
    porcentaje,
    contabilizarCausacion = false,
    actualizarCxp = true
  }) => {
    const response = await api.post('/retenciones-iva', {
      compraId, gastoId, empresaId, porcentaje, contabilizarCausacion, actualizarCxp
    });
    return response.data;
  },

  // Contabiliza la retención de IVA de una factura de CONTADO (Debe Caja |
  // Haber IVA Retenido por Entregar). En compras a CRÉDITO el asiento se
  // genera al registrar el pago. Idempotente.
  contabilizarRetencionIva: async (id) => {
    const response = await api.post(`/retenciones-iva/${id}/contabilizar`);
    return response.data;
  },

  // Registra el PAGO de una factura de compra a CRÉDITO y genera su
  // comprobante (Debe Proveedores | Haber Caja + IVA Retenido por Entregar;
  // contabiliza antes la retención ISLR si falta). Idempotente.
  registrarPagoCompra: async (id, fecha) => {
    const response = await api.post(`/Compras/${id}/registrar-pago`, { fecha });
    return response.data;
  },

  // -------------------------------------------------------------------------
  // RETENCIONES DE ISLR EMITIDAS (Decreto 1.808)
  // -------------------------------------------------------------------------
  getRetencionesIslr: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const params = {};
    if (fechaInicio) params.fechaInicio = fechaInicio;
    if (fechaFin) params.fechaFin = fechaFin;
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/retenciones-islr', { params });
    return response.data;
  },

  // Emite la retención de ISLR sobre una compra o un gasto fiscal (origen
  // exclusivo). El concepto aporta el % y el sustraendo; el backend congela
  // el monto en Bs. (inmutabilidad fiscal).
  simularRetencionIslr: async (solicitud) => {
    const response = await api.post('/retenciones-islr/simular', solicitud);
    return response.data;
  },

  emitirRetencionIslr: async ({ compraId, gastoId, empresaId, conceptoOperacionalId, baseImponibleBs, porcentajeRetencion, tasaDeCambio, fechaOperacion = null }) => {
    const response = await api.post('/retenciones-islr', {
      compraId, gastoId, empresaId, conceptoOperacionalId, baseImponibleBs, porcentajeRetencion, tasaDeCambio, fechaOperacion
    });
    return response.data;
  },

  // Contabiliza la retención ISLR emitida (Debe Proveedores / Haber ISLR
  // retenido por pagar) con el motor de asientos automáticos. Idempotente.
  contabilizarRetencionIslr: async (id) => {
    const response = await api.post(`/retenciones-islr/${id}/contabilizar`);
    return response.data;
  },

  // Anula una retención ISLR emitida (motivo auditado). Si estaba contabilizada
  // el backend genera además el comprobante de REVERSO contable.
  anularRetencionIslr: async (id, motivo) => {
    const response = await api.put(`/retenciones-islr/${id}/anular`, { motivo });
    return response.data;
  },

  // Semilla del catálogo ISLR (Decreto 1.808) para una empresa. Idempotente.
  seedCatalogoIslr: async (empresaId) => {
    const response = await api.post(`/conceptos-operacionales/seed-islr?empresaId=${empresaId}`);
    return response.data;
  },

  importarCsvIslr: async (empresaId, csvTexto) => {
    const response = await api.post(`/conceptos-operacionales/islr/importar-csv?empresaId=${empresaId}`, { csvTexto });
    return response.data;
  },

  // UNIDAD TRIBUTARIA VIGENTE (política de estado: se decreta por Gaceta
  // Oficial). Configuración GLOBAL con tabla histórica; al cambiarla el backend
  // recalcula el sustraendo de los conceptos ISLR (las retenciones emitidas no cambian).
  getUtVigente: async (fecha = null) => {
    const params = fecha ? { fecha } : {};
    const response = await api.get('/conceptos-operacionales/ut-vigente', { params });
    return response.data;
  },

  getUtHistorial: async () => {
    const response = await api.get('/conceptos-operacionales/ut-historial');
    return response.data;
  },

  setUtVigente: async (valor, gaceta, fechaVigenciaDesde = null) => {
    const response = await api.put('/conceptos-operacionales/ut-vigente', { valor, gaceta, fechaVigenciaDesde });
    return response.data;
  },

  // -------------------------------------------------------------------------
  // ALTA DE DOCUMENTOS DESDE EL MÓDULO FISCAL (Origen='Fiscal'): SIN caja,
  // SIN stock y SIN kardex — no afectan el POS ni la gestión de inventario.
  // -------------------------------------------------------------------------
  crearVentaFiscal: async (venta) => {
    const response = await api.post('/Ventas/fiscal', venta);
    return response.data;
  },

  crearCompraFiscal: async (compra) => {
    const response = await api.post('/Compras/fiscal', compra);
    return response.data;
  },

  // -------------------------------------------------------------------------
  // GASTOS DEL MÓDULO FISCAL (entidad propia, sin inventario)
  // -------------------------------------------------------------------------
  getGastos: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const params = {};
    if (fechaInicio) params.fechaInicio = fechaInicio;
    if (fechaFin) params.fechaFin = fechaFin;
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/gastos', { params });
    return response.data;
  },

  crearGasto: async (gasto) => {
    const response = await api.post('/gastos', gasto);
    return response.data;
  },

  anularCompra: async (id) => {
    const response = await api.post(`/Compras/anular/${id}`);
    return response.data;
  },

  anularGasto: async (id, motivo = null) => {
    const response = await api.post(`/gastos/anular/${id}`, null, {
      params: motivo ? { motivo } : {}
    });
    return response.data;
  },

  contabilizarGasto: async (id) => {
    const response = await api.post(`/gastos/${id}/contabilizar`);
    return response.data;
  },

  // -------------------------------------------------------------------------
  // CONCEPTOS DE OPERACIÓN (por empresa): puente entre los formularios del
  // módulo fiscal y el plan de cuentas. tipo: 'GASTO' | 'VENTA' | 'COMPRA'
  // -------------------------------------------------------------------------
  getConceptos: async ({ empresaId, tipo } = {}) => {
    const params = {};
    if (empresaId) params.empresaId = empresaId;
    if (tipo) params.tipo = tipo;
    const response = await api.get('/conceptos-operacionales', { params });
    return response.data;
  },

  // Alta de concepto (requiere rol Administrador/Sistema en el backend).
  crearConcepto: async (concepto) => {
    const response = await api.post('/conceptos-operacionales', concepto);
    return response.data;
  },

  // Edición de concepto (nombre, cuenta contable y tipo de operación).
  actualizarConcepto: async (id, concepto) => {
    const response = await api.put(`/conceptos-operacionales/${id}`, concepto);
    return response.data;
  },

  // Baja de concepto: el backend la bloquea si el concepto ya está en uso.
  eliminarConcepto: async (id) => {
    const response = await api.delete(`/conceptos-operacionales/${id}`);
    return response.data;
  },

  sincronizarConceptosPlanCuentas: async (empresaId) => {
    const response = await api.post(`/conceptos-operacionales/sincronizar-plan-cuentas?empresaId=${empresaId}`);
    return response.data;
  },

  // -------------------------------------------------------------------------
  // RESÚMENES DE VENTAS DE LA MÁQUINA FISCAL (cierre Z, Libro de Ventas SENIAT):
  // N° control de la máquina + N° Z + rango de facturas; 1 asiento por resumen.
  // -------------------------------------------------------------------------
  getResumenesVentas: async ({ fechaInicio, fechaFin, empresaId } = {}) => {
    const params = {};
    if (fechaInicio) params.fechaInicio = fechaInicio;
    if (fechaFin) params.fechaFin = fechaFin;
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/resumenes-ventas-fiscal', { params });
    return response.data;
  },

  crearResumenVenta: async (resumen) => {
    const response = await api.post('/resumenes-ventas-fiscal', resumen);
    return response.data;
  },

  actualizarResumenVenta: async (id, datos) => {
    const response = await api.put(`/resumenes-ventas-fiscal/${id}/fiscal`, datos);
    return response.data;
  },

  contabilizarResumenVenta: async (id) => {
    const response = await api.post(`/resumenes-ventas-fiscal/${id}/contabilizar`);
    return response.data;
  },

  // -------------------------------------------------------------------------
  // MAESTRO DE MÁQUINAS FISCALES (autocompletado de cierre Z + captura en lote)
  // -------------------------------------------------------------------------
  getMaquinasFiscales: (empresaId, soloActivas = false) =>
    api.get('/maquinas-fiscales', { params: { empresaId, soloActivas } }).then((r) => r.data),

  crearMaquinaFiscal: (payload) =>
    api.post('/maquinas-fiscales', payload).then((r) => r.data),

  actualizarMaquinaFiscal: (id, payload) =>
    api.put(`/maquinas-fiscales/${id}`, payload).then((r) => r.data),

  // -------------------------------------------------------------------------
  // MAESTROS para los formularios de alta fiscal (clientes, proveedores,
  // búsqueda de productos con precios e IVA del día)
  // -------------------------------------------------------------------------
  getClientes: async (empresaId) => {
    const params = {};
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/Clientes', { params });
    return response.data;
  },

  getProveedores: async (empresaId) => {
    const params = {};
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/Proveedores', { params });
    return response.data;
  },

  // Alta rápida de terceros desde los libros fiscales (maestros aislados por
  // empresaId): un contador puede registrar un RIF nuevo sin salir del libro.
  crearCliente: async (cliente) => {
    const response = await api.post('/Clientes', cliente);
    return response.data;
  },

  crearProveedor: async (proveedor) => {
    const response = await api.post('/Proveedores', proveedor);
    return response.data;
  },

  buscarProductos: async (termino, tasaDelDia = 1) => {
    const response = await api.get('/Productos/buscar', { params: { termino, tasaDelDia } });
    return response.data;
  },

  // -------------------------------------------------------------------------
  // DECLARACIONES SENIAT: TXT IVA quincenal + XML ISLR mensual + Pre-validador
  // + Cierre/Reapertura + Comprobante Anual AR-C
  // -------------------------------------------------------------------------
  descargarTxtIva: async ({ empresaId, anio, mes, quincena }) => {
    const response = await api.get('/declaraciones/iva-txt', {
      params: { empresaId, anio, mes, quincena },
      responseType: 'blob'
    });
    return { blob: response.data, nombre: nombreDesdeCabecera(response.headers) };
  },

  validarXmlIslr: async ({ empresaId, periodo, anio, mes }) => {
    const response = await api.get('/declaraciones/islr/validar-xml', {
      params: { empresaId, periodo, anio, mes }
    });
    return response.data;
  },

  descargarXmlIslr: async ({ empresaId, anio, mes, periodo }) => {
    const response = await api.get('/declaraciones/islr/xml', {
      params: { empresaId, anio, mes, periodo },
      responseType: 'blob'
    });
    return { blob: response.data, nombre: nombreDesdeCabecera(response.headers) };
  },

  cerrarPeriodoIslr: async ({ empresaId, periodo, anio, mes, fechaDeclaracion, numeroPlanillaPago, confirmarSinMovimiento = false }) => {
    const response = await api.post('/declaraciones/islr/cerrar-periodo', {
      empresaId, periodo, anio, mes, fechaDeclaracion, numeroPlanillaPago, confirmarSinMovimiento
    });
    return response.data;
  },

  reabrirPeriodoIslr: async ({ empresaId, periodo, anio, mes, motivo }) => {
    const response = await api.post('/declaraciones/islr/reabrir-periodo', {
      empresaId, periodo, anio, mes, motivo
    });
    return response.data;
  },

  getBeneficiariosArc: async ({ empresaId, anio }) => {
    const response = await api.get('/declaraciones/islr/arc/beneficiarios', {
      params: { empresaId, anio }
    });
    return response.data;
  },

  getDetalleArc: async ({ empresaId, anio, rif }) => {
    const response = await api.get('/declaraciones/islr/arc/detalle', {
      params: { empresaId, anio, rif }
    });
    return response.data;
  }
};