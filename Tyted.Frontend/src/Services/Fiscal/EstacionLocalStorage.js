// Persistencia local por PC para distinguir Estaciones de Caja Fiscal vs Modo Oficina
// y preferencia local del tamaño de papel no fiscal (heredar de empresa, 80 mm o Carta).

const KEY_PREFIX = 'tyted_estacion_local_empresa_';

const normalizarPapelLocal = (valor) => {
  const up = String(valor || 'HEREDAR').trim().toUpperCase();
  if (up === '80MM' || up === 'CARTA') return up;
  return 'HEREDAR';
};

export const ESTACION_OFICINA_DEFECTO = {
  modoPc: 'OFICINA', // 'OFICINA' | 'CAJA_FISCAL'
  estacionId: null,
  codigoEstacion: '',
  nombreCaja: '',
  urlAgente: 'http://localhost:5180',
  apiKey: '',
  puertoCom: '',
  serialMaquina: '',
  formatoPapelNoFiscal: 'HEREDAR', // 'HEREDAR' | '80MM' | 'CARTA'
  fechaVinculacionUtc: null
};

export const obtenerEstacionLocal = (empresaId) => {
  const id = Number(empresaId || 0);
  if (!id) return { ...ESTACION_OFICINA_DEFECTO };
  try {
    const raw = localStorage.getItem(`${KEY_PREFIX}${id}`);
    if (!raw) return { ...ESTACION_OFICINA_DEFECTO };
    const parsed = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object') return { ...ESTACION_OFICINA_DEFECTO };
    return {
      ...ESTACION_OFICINA_DEFECTO,
      ...parsed,
      modoPc: parsed.modoPc === 'CAJA_FISCAL' ? 'CAJA_FISCAL' : 'OFICINA',
      formatoPapelNoFiscal: normalizarPapelLocal(parsed.formatoPapelNoFiscal)
    };
  } catch {
    return { ...ESTACION_OFICINA_DEFECTO };
  }
};

export const guardarEstacionLocal = (empresaId, datos) => {
  const id = Number(empresaId || 0);
  if (!id) return { ...ESTACION_OFICINA_DEFECTO };
  const previa = obtenerEstacionLocal(id);
  const next = {
    ...ESTACION_OFICINA_DEFECTO,
    ...previa,
    ...datos,
    modoPc: datos?.modoPc === 'CAJA_FISCAL' ? 'CAJA_FISCAL' : (datos?.modoPc ? 'OFICINA' : previa.modoPc),
    formatoPapelNoFiscal: normalizarPapelLocal(datos?.formatoPapelNoFiscal ?? previa.formatoPapelNoFiscal),
    fechaVinculacionUtc: datos?.fechaVinculacionUtc || new Date().toISOString()
  };
  try {
    localStorage.setItem(`${KEY_PREFIX}${id}`, JSON.stringify(next));
  } catch { /* ignore quota */ }
  return next;
};

export const desvincularEstacionLocal = (empresaId) => {
  const id = Number(empresaId || 0);
  const actual = obtenerEstacionLocal(id);
  const oficina = {
    ...ESTACION_OFICINA_DEFECTO,
    formatoPapelNoFiscal: actual.formatoPapelNoFiscal
  };
  if (!id) return oficina;
  try {
    localStorage.setItem(`${KEY_PREFIX}${id}`, JSON.stringify(oficina));
  } catch { /* ignore quota */ }
  return oficina;
};

export const esModoCajaFiscalLocal = (empresaId) =>
  obtenerEstacionLocal(empresaId).modoPc === 'CAJA_FISCAL';

/**
 * Resuelve si esta PC debe emitir documentos no fiscales en 'CARTA' o '80MM':
 * prioridad a la preferencia local de la estación si no es 'HEREDAR';
 * en caso contrario usa empresa.formatoPapelNoFiscal (por defecto '80MM').
 */
export const resolverFormatoPapelNoFiscal = (empresa, estacionLocal) => {
  const local = normalizarPapelLocal(estacionLocal?.formatoPapelNoFiscal);
  if (local === 'CARTA' || local === '80MM') return local;
  return String(empresa?.formatoPapelNoFiscal || '80MM').trim().toUpperCase() === 'CARTA' ? 'CARTA' : '80MM';
};
