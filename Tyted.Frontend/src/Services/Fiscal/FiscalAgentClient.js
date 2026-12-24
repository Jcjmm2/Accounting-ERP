// Cliente dedicado hacia el agente local Tyted.FiscalAgent (http://localhost:5180)
// para controlar impresoras fiscales FISCAT HKA80 Ve2.05 desde el navegador POS.

const DEFAULT_URL = 'http://localhost:5180';

const normalizarBaseUrl = (url) =>
  String(url || DEFAULT_URL).trim().replace(/\/+$/, '') || DEFAULT_URL;

async function requestFiscal(path, { method = 'GET', body = null, urlAgente, apiKey, timeoutMs = 25000 } = {}) {
  const baseUrl = normalizarBaseUrl(urlAgente);
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);

  const headers = { 'Content-Type': 'application/json' };
  if (apiKey && String(apiKey).trim()) {
    headers['X-Fiscal-Key'] = String(apiKey).trim();
  }

  try {
    const res = await fetch(`${baseUrl}${path}`, {
      method,
      headers,
      body: body != null ? JSON.stringify(body) : undefined,
      signal: controller.signal
    });
    const data = await res.json().catch(() => ({}));
    if (!res.ok) {
      const err = new Error(data?.message || `Agente fiscal respondió HTTP ${res.status}.`);
      err.status = res.status;
      err.data = data;
      throw err;
    }
    return data;
  } catch (err) {
    if (err?.name === 'AbortError') {
      throw new Error('Timeout esperando respuesta de Tyted.FiscalAgent (¿impresora encendida o puerto COM ocupado?).');
    }
    throw err;
  } finally {
    clearTimeout(timer);
  }
}

export const FiscalAgentClient = {
  obtenerEstado: (cfg = {}) =>
    requestFiscal('/api/fiscal/estado', { method: 'GET', timeoutMs: 7000, ...cfg }),

  obtenerSubtotal: (cfg = {}) =>
    requestFiscal('/api/fiscal/subtotal', { method: 'GET', timeoutMs: 7000, ...cfg }),

  imprimirFactura: (payload, cfg = {}) =>
    requestFiscal('/api/fiscal/factura', { method: 'POST', body: payload, timeoutMs: 45000, ...cfg }),

  imprimirNotaCredito: (payload, cfg = {}) =>
    requestFiscal('/api/fiscal/nota-credito', { method: 'POST', body: payload, timeoutMs: 45000, ...cfg }),

  imprimirNotaDebito: (payload, cfg = {}) =>
    requestFiscal('/api/fiscal/nota-debito', { method: 'POST', body: payload, timeoutMs: 45000, ...cfg }),

  emitirReporteX: (cfg = {}) =>
    requestFiscal('/api/fiscal/reporte-x', { method: 'POST', timeoutMs: 35000, ...cfg }),

  emitirReporteZ: (confirmarCierreZ = true, cfg = {}) =>
    requestFiscal('/api/fiscal/reporte-z', { method: 'POST', body: { confirmarCierreZ: Boolean(confirmarCierreZ) }, timeoutMs: 45000, ...cfg }),

  imprimirNoFiscal: (lineas, cfg = {}) =>
    requestFiscal('/api/fiscal/documento-no-fiscal', { method: 'POST', body: { lineas }, timeoutMs: 25000, ...cfg }),

  anularAbierto: (cfg = {}) =>
    requestFiscal('/api/fiscal/anular-abierto', { method: 'POST', timeoutMs: 15000, ...cfg }),

  listarPuertos: (cfg = {}) =>
    requestFiscal('/api/fiscal/puertos', { method: 'GET', timeoutMs: 7000, ...cfg }),

  autodetectarCom: (aplicarSiEncuentra = true, cfg = {}) =>
    requestFiscal('/api/fiscal/autodetectar-com', {
      method: 'POST',
      body: { aplicarSiEncuentra: Boolean(aplicarSiEncuentra) },
      timeoutMs: 25000,
      ...cfg
    }),

  actualizarConfiguracion: (payload, cfg = {}) =>
    requestFiscal('/api/fiscal/configuracion', {
      method: 'POST',
      body: payload,
      timeoutMs: 10000,
      ...cfg
    })
};

export const cfgAgenteDesdeEmpresa = (empresaActiva, estacionLocal = null) => ({
  urlAgente: (estacionLocal?.modoPc === 'CAJA_FISCAL' && estacionLocal?.urlAgente)
    ? estacionLocal.urlAgente
    : (empresaActiva?.urlAgenteFiscal || DEFAULT_URL),
  apiKey: (estacionLocal?.modoPc === 'CAJA_FISCAL' && estacionLocal?.apiKey !== undefined && estacionLocal?.apiKey !== '')
    ? estacionLocal.apiKey
    : (empresaActiva?.apiKeyAgenteFiscal || '')
});

export default FiscalAgentClient;
