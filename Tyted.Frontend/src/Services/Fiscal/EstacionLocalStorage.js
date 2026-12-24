// Persistencia local por PC para distinguir Estaciones de Caja Fiscal vs Modo Oficina.

const KEY_PREFIX = 'tyted_estacion_local_empresa_';

export const ESTACION_OFICINA_DEFECTO = {
  modoPc: 'OFICINA', // 'OFICINA' | 'CAJA_FISCAL'
  estacionId: null,
  codigoEstacion: '',
  nombreCaja: '',
  urlAgente: 'http://localhost:5180',
  apiKey: '',
  puertoCom: '',
  serialMaquina: '',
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
      modoPc: parsed.modoPc === 'CAJA_FISCAL' ? 'CAJA_FISCAL' : 'OFICINA'
    };
  } catch {
    return { ...ESTACION_OFICINA_DEFECTO };
  }
};

export const guardarEstacionLocal = (empresaId, datos) => {
  const id = Number(empresaId || 0);
  if (!id) return { ...ESTACION_OFICINA_DEFECTO };
  const next = {
    ...ESTACION_OFICINA_DEFECTO,
    ...datos,
    modoPc: datos?.modoPc === 'CAJA_FISCAL' ? 'CAJA_FISCAL' : 'OFICINA',
    fechaVinculacionUtc: datos?.fechaVinculacionUtc || new Date().toISOString()
  };
  try {
    localStorage.setItem(`${KEY_PREFIX}${id}`, JSON.stringify(next));
  } catch { /* ignore quota */ }
  return next;
};

export const desvincularEstacionLocal = (empresaId) => {
  const id = Number(empresaId || 0);
  const oficina = { ...ESTACION_OFICINA_DEFECTO };
  if (!id) return oficina;
  try {
    localStorage.setItem(`${KEY_PREFIX}${id}`, JSON.stringify(oficina));
  } catch { /* ignore quota */ }
  return oficina;
};

export const esModoCajaFiscalLocal = (empresaId) =>
  obtenerEstacionLocal(empresaId).modoPc === 'CAJA_FISCAL';
