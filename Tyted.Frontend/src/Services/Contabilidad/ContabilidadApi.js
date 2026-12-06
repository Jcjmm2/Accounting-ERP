import axios from 'axios';

// Obtiene la URL del backend desde .env o usa la dirección local por defecto del proyecto ASP.NET.
// Los .env en este proyecto definen `VITE_API_URL` incluyendo el sufijo `/api`,
// por eso normalizamos y sólo añadimos la parte `/contabilidad`.
const API_BASE_URL = (import.meta.env.VITE_API_URL || 'http://localhost:5077/api').replace(/\/$/, '');

// Instancia de Axios configurada
const api = axios.create({
  baseURL: `${API_BASE_URL}/contabilidad`,
  headers: {
    'Content-Type': 'application/json',
  },
});

// Interceptor para inyectar automáticamente el Token JWT si el usuario inició sesión
api.interceptors.request.use((config) => {
  const token = localStorage.getItem('token') || sessionStorage.getItem('token');
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
}, (error) => Promise.reject(error));

// Si el token caducó (o no es válido) devolvemos al usuario al Login en lugar de
// dejar la pantalla "muda" con listados vacíos y sin empresa seleccionada.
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

// Extrae un mensaje legible de un error de Axios
export const mensajeErrorApi = (error) => {
  // Sin respuesta del servidor (backend apagado, proxy de Vite caído o red caída):
  // axios no expone status ni body, sólo el mensaje "Network Error"; se explica
  // en vez de mostrar el texto crudo.
  if (!error?.response) {
    return `Sin respuesta de la API (${error?.message || 'error de red'}). Verifique que el backend esté encendido e inténtelo de nuevo.`;
  }

  const status = error.response.status;
  const data = error.response.data;
  const contentType = String(error.response.headers?.['content-type'] || '').toLowerCase();
  const dataTexto = typeof data === 'string' ? data.trimStart() : '';
  const respuestaHtml = contentType.includes('text/html')
    || /^<(?:!doctype\s+html|html)\b/i.test(dataTexto);
  const delBackend = typeof data === 'string' ? data : (data?.message || data?.title);

  if (status === 401) return 'Sesión expirada o no válida. Cierre sesión y vuelva a entrar.';
  if (status === 403) return 'No tiene permisos para esta operación (rol requerido: Administrador/Analista).';
  if ([502, 503, 504].includes(status)) {
    return `La API no está disponible temporalmente (HTTP ${status}). Verifique el servicio backend e inténtelo de nuevo.`;
  }
  if (respuestaHtml) {
    return `El servidor devolvió una página web en lugar de una respuesta de la API (HTTP ${status}). Verifique la URL y disponibilidad del backend.`;
  }
  if (delBackend) return delBackend;

  // Auto-validación de ASP.NET ([ApiController]): los errores de DataAnnotations
  // llegan en el mapa "errors" (no en "message"); se vuelcan para diagnosticar.
  if (data?.errors && typeof data.errors === 'object') {
    const detalle = Object.entries(data.errors)
      .map(([campo, mensajes]) => `${campo}: ${[].concat(mensajes).join(', ')}`)
      .join(' | ');
    if (detalle) return `El backend rechazó la petición → ${detalle}`;
  }

  return `Error HTTP ${status} de la API.`;
};

export const contabilidadApi = {
  // Nota: este endpoint está protegido con [Authorize], por lo que SIEMPRE
  // debe llevar el Bearer token (antes usaba axios "pelado" y devolvía 401).
  // La ruta correcta es /api/Empresa/contexto (antes se quitaba el "/api" y daba 404).
  getContexto: async () => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token');
    const response = await axios.get(
      `${API_BASE_URL}/Empresa/contexto`,
      { headers: token ? { Authorization: `Bearer ${token}` } : {} }
    );
    return response.data;
  },

  getCuentas: async (empresaId) => {
    let data;
    try {
      // Si se pasa empresaId, Axios genera automáticamente ?empresaId=X
      const config = empresaId ? { params: { empresaId } } : {};
      const response = await api.get('/cuentas', config);
      data = response.data;
    } catch (error) {
      if (error.response?.status === 404) {
        const config = empresaId ? { params: { empresaId } } : {};
        const fallbackResponse = await api.get('/plancuentas', config);
        data = fallbackResponse.data;
      } else {
        throw error;
      }
    }

    const lista = Array.isArray(data) ? data : (data?.$values || []);

    // AISLAMIENTO POR EMPRESA: aunque el endpoint ya reciba ?empresaId, se
    // refuerza aquí para que ningún selector mezcle cuentas de otras empresas.
    // Sin empresaId se devuelve todo; los flujos multiempresa deben consultar
    // cada empresa de forma explícita para respetar el acceso del usuario.
    if (!empresaId) return lista;
    const id = Number(empresaId);
    return lista.filter(c => Number(c?.empresaId ?? c?.EmpresaId ?? -1) === id);
  },

  crearCuenta: async (cuenta) => {
    try {
      const response = await api.post('/cuentas', cuenta);
      return response.data;
    } catch (error) {
      if (error.response?.status === 404) {
        const fallbackResponse = await api.post('/plancuentas', cuenta);
        return fallbackResponse.data;
      }
      throw error;
    }
  },

  // ACTUALIZACIÓN de cuenta: PUT /cuentas/{id}. En modo edición NUNCA se debe
  // reutilizar crearCuenta con el Id: un INSERT con Id explícito viola la
  // columna de identidad de SQL Server (error 544 -> HTTP 400).
  actualizarCuenta: async (id, cuenta) => {
    const response = await api.put(`/cuentas/${id}`, cuenta);
    return response.data;
  },

  // ---------------------------------------------------------------------------
  // GESTIÓN DE ASIENTOS (COMPROBANTES)
  // ---------------------------------------------------------------------------
  
  // Ahora permite recibir el periodoId y/o el empresaId para filtrar
  getAsientos: async (periodoId, empresaId, incluirSubperiodos = false) => {
    const params = { incluirSubperiodos };
    if (periodoId) params.periodoContableId = periodoId;
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/asientos', { params });
    return response.data;
  },

  crearAsiento: async (asiento) => {
    const response = await api.post('/asientos', asiento);
    return response.data;
  },

  // NUEVO: Función para actualizar un asiento (comprobante) existente
  actualizarAsiento: async (id, asiento) => {
    const response = await api.put(`/asientos/${id}`, asiento);
    return response.data;
  },

  // Restaura un comprobante del Motor Fiscal a su versión automática original
  // (deshace las ediciones manuales de cuentas/importes conservando el respaldo).
  restaurarAsientoOriginal: async (id) => {
    const response = await api.post(`/asientos/${id}/restaurar-original`);
    return response.data;
  },

  // Revierte exclusivamente una APERTURA DE BALANCE automática: elimina el
  // traslado y reabre su periodo de origen en la misma transacción.
  revertirTrasladoApertura: async (id, usuario = 'Sistema') => {
    const response = await api.post(`/asientos/${id}/revertir-traslado-apertura`, { usuario });
    return response.data;
  },

  // Elimina un asiento MANUAL (solo comprobantes propios, periodo abierto).
  // Requiere empresaId para validar el acceso a la empresa.
  eliminarAsiento: async (id, empresaId, usuario = 'Sistema') => {
    const response = await api.delete(`/asientos/${id}`, {
      params: { empresaId, usuario }
    });
    return response.data;
  },

  // Genera el asiento de cierre que traslada el resultado del periodo
  // (utilidad o pérdida) a la cuenta de patrimonio "Resultados del ejercicio".
  // Si el periodo ya tiene un cierre generado por el sistema, el backend
  // responde 400 salvo que se envíe regenerar=true (lo reemplaza).
  // cuentaResultadosId permite elegir la cuenta de patrimonio destino.
  generarCierreResultados: async ({ periodoId, empresaId, usuarioId = 1, usuario = 'Sistema', regenerar = false, cuentaResultadosId = null }) => {
    const response = await api.post('/asientos/cierre-resultados', {
      periodoId,
      empresaId,
      usuarioId,
      usuario,
      regenerar,
      cuentaResultadosId
    });
    return response.data;
  },

  // Regenera los comprobantes automáticos de ventas/compras/gastos del rango
  // en BOLÍVARES (moneda legal del libro contable). Sólo toca documentos cuyo
  // comprobante esté en periodo ABIERTO; los periodos cerrados no se modifican.
  regenerarComprobanteFiscal: async ({ empresaId, fechaInicio, fechaFin }) => {
    const response = await api.post('/asientos/regenerar-fiscal', {
      empresaId, fechaInicio, fechaFin
    });
    return response.data;
  },

  // ---------------------------------------------------------------------------
  // GESTIÓN DE PERIODOS
  // ---------------------------------------------------------------------------
  // Si se pasa empresaId, el backend devuelve sólo los ejercicios de esa
  // empresa (?empresaId=X).
  getPeriodos: async (empresaId) => {
    const config = empresaId ? { params: { empresaId } } : {};
    const response = await api.get('/periodos', config);
    return response.data;
  },

  crearPeriodo: async (periodo) => {
    const response = await api.post('/periodos', periodo);
    return response.data;
  },

  cerrarPeriodo: async (periodoId, usuario = 'Sistema', usuarioId = 1, trasladarSaldos = true) => {
    // El cierre genera el asiento «APERTURA DE BALANCE» con los saldos de
    // activo, pasivo y patrimonio en el periodo siguiente (trasladarSaldos) y
    // exige previamente el Cierre de Resultados del periodo.
    const response = await api.post(`/periodos/${periodoId}/cerrar`, { usuario, usuarioId, trasladarSaldos });
    return response.data;
  },

  abrirPeriodo: async (periodoId, usuario = 'Sistema') => {
    // El backend rechaza reabrir un periodo si ya existen asientos de
    // apertura de balance en periodos posteriores (traslados basados en su cierre).
    const response = await api.post(`/periodos/${periodoId}/abrir`, { usuario });
    return response.data;
  },

  // RECALCULAR CIERRE: reabre un periodo CERRADO para corrección eliminando
  // antes el asiento «APERTURA DE BALANCE» que su cierre generó en el periodo
  // siguiente (validando que ese periodo y los posteriores no tengan actividad
  // propia). Tras corregir, vuelva a ejecutar «Cerrar y Trasladar»: regenera
  // el Cierre de Resultados si hace falta y reemplaza el nuevo saldo inicial.
  reabrirParaCorreccion: async (periodoId, usuario = 'Sistema') => {
    const response = await api.post(`/periodos/${periodoId}/reabrir-para-correccion`, { usuario });
    return response.data;
  },

  // Elimina un periodo VACÍO (sin asientos en él ni en sus subperiodos); los
  // ejercicios anuales vacíos se eliminan en cascada con sus meses. Permite
  // corregir en la aplicación periodos antiguos erróneos (p. ej. un mal
  // periodo de apertura) sin intervención manual en la base de datos.
  eliminarPeriodo: async (periodoId, usuario = 'Sistema') => {
    const response = await api.delete(`/periodos/${periodoId}`, { params: { usuario } });
    return response.data;
  },

  verificarMovimientosPeriodo: async (periodoId) => {
    const response = await api.get(`/periodos/${periodoId}/tiene-movimientos`);
    return response.data;
  },

  modificarPeriodo: async (periodoId, periodoData) => {
    const response = await api.put(`/periodos/${periodoId}`, periodoData);
    return response.data;
  },

  // ---------------------------------------------------------------------------
  // REPORTES CONTABLES
  // ---------------------------------------------------------------------------
  getResumen: async () => {
    const response = await api.get('/reportescontables/resumen');
    return response.data;
  },

  // empresaId (opcional): el backend valida que el periodo pertenezca a esa
  // empresa y responde 400 si se intenta consultar un periodo ajeno.
  getBalanceComprobacion: async (periodoId, empresaId) => {
    const params = { periodoId };
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/reportescontables/balance-comprobacion', { params });
    return response.data;
  },

  // Asiento temporal (en memoria, NO persistido) que genera el backend al
  // consultar el Estado de Situación Financiera: traslada el resultado del
  // periodo a la cuenta 3.1.3.1.02 de la empresa para presentarlo como un
  // procedimiento contable en lugar de una resta en el cliente. Si la empresa
  // no tiene esa cuenta, el backend responde con cuentaResultadosEncontrada=false.
  getAsientoTemporalSituacion: async (periodoId, empresaId) => {
    const params = { periodoId };
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/reportescontables/asiento-temporal-situacion', { params });
    return response.data;
  },

  // empresaId (opcional): acota los movimientos a la empresa activa; si la
  // cuenta pertenece a otra empresa el backend responde sin movimientos.
  getLibroMayor: async (cuentaId, fechaInicio, fechaFin, empresaId) => {
    const params = { cuentaId, fechaInicio, fechaFin };
    if (empresaId) params.empresaId = empresaId;
    const response = await api.get('/reportescontables/libro-mayor', { params });
    return response.data;
  },

  getBalanceGeneral: async (periodoId) => {
    const response = await api.get('/reportescontables/balance-general', {
      params: { periodoId }
    });
    return response.data;
  },

  getEstadoResultados: async (periodoId) => {
    const response = await api.get('/reportescontables/estado-resultados', {
      params: { periodoId }
    });
    return response.data;
  },

  getFlujoEfectivo: async (periodoId) => {
    const response = await api.get('/reportescontables/flujo-efectivo', {
      params: { periodoId }
    });
    return response.data;
  },

  getCierrePeriodo: async (periodoId) => {
    const response = await api.get('/reportescontables/cierre-periodo', {
      params: { periodoId }
    });
    return response.data;
  }
};
