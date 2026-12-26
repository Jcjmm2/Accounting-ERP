// Utilidades compartidas de Identificación Fiscal (SENIAT Módulo 11)
// y normalización canónica de textos maestros (MAYÚSCULAS preservando Ñ).

export const PREFIJOS_FISCALES = ['V', 'E', 'J', 'G', 'P', 'C'];
export const PREFIJOS_SOLO_RIF = ['J', 'G', 'C', 'P'];
const PESOS_MOD_11 = [4, 3, 2, 7, 6, 5, 4, 3, 2];
const MAPA_PREFIJOS_MOD_11 = { V: 1, E: 2, J: 3, P: 4, G: 5, C: 3 };

/**
 * Trim, colapsa múltiples espacios internos a uno solo y convierte a MAYÚSCULAS
 * preservando la letra Ñ y acentos propios del español.
 */
export const normalizarMayusculas = (texto) => {
  if (texto == null) return '';
  return String(texto).trim().replace(/\s+/g, ' ').toUpperCase();
};

export const limpiarDocumento = (valor) =>
  String(valor ?? '').replace(/[\s.-]/g, '').toUpperCase();

export const esClienteEventualDoc = (rif, nombre) => {
  const r = limpiarDocumento(rif);
  const n = normalizarMayusculas(nombre);
  return r === 'V000000000' || n.includes('EVENTUAL') || n.includes('CONSUMIDOR FINAL');
};

/**
 * Calcula el dígito verificador oficial SENIAT (Módulo 11) para prefijo + 1..8 dígitos.
 */
export const calcularDvRif = (prefijo, cuerpoNumerico) => {
  const pref = String(prefijo || '').trim().toUpperCase();
  const prefVal = MAPA_PREFIJOS_MOD_11[pref];
  if (prefVal === undefined) return null;

  const digitos = String(cuerpoNumerico ?? '').replace(/\D/g, '');
  if (!digitos || digitos.length > 8) return null;

  const cuerpo8 = digitos.padStart(8, '0');
  let suma = prefVal * PESOS_MOD_11[0];
  for (let i = 0; i < 8; i++) {
    suma += Number(cuerpo8[i]) * PESOS_MOD_11[i + 1];
  }
  const resto = suma % 11;
  const dv = 11 - resto;
  return dv >= 10 ? 0 : dv;
};

/**
 * Formatea visualmente un RIF o Cédula canónica para tablas, formularios y PDF.
 * - RIF 10 chars (V162222003 / J299318337) -> V-16222200-3 / J-29931833-7
 * - CI (V16222200) -> V-16.222.200
 */
export const formatearDocumentoVisual = (valorCanonico, tipoIdentificacion = null) => {
  const raw = String(valorCanonico ?? '').trim();
  if (!raw) return '';
  const limpio = limpiarDocumento(raw);
  const tipo = tipoIdentificacion ? String(tipoIdentificacion).trim().toUpperCase() : null;

  if (tipo !== 'CI' && /^[VEJGPC]\d{9}$/.test(limpio)) {
    return `${limpio[0]}-${limpio.slice(1, 9)}-${limpio[9]}`;
  }
  if (/^[VE]\d{6,8}$/.test(limpio)) {
    const num = Number(limpio.slice(1));
    const miles = Number.isFinite(num)
      ? new Intl.NumberFormat('es-VE').format(num)
      : limpio.slice(1);
    return `${limpio[0]}-${miles}`;
  }
  return raw.toUpperCase();
};

/**
 * Descompone un texto pegado o almacenado (ej. "J-29931833-7", "V057002669", "V-16.222.200")
 * en { tipoIdentificacion, prefijo, numero, dv }.
 */
export const descomponerDocumento = (valor, tipoFallback = 'RIF', permitirSoloCedula = false) => {
  const raw = String(valor ?? '').trim().toUpperCase();
  if (!raw) {
    return {
      tipoIdentificacion: permitirSoloCedula && tipoFallback === 'CI' ? 'CI' : 'RIF',
      prefijo: 'V',
      numero: '',
      dv: ''
    };
  }

  // Formato con guion explícito antes del DV: J-29931833-7 o V-5700266-9
  const mGuion = raw.match(/^([VEJGPC])[\s.-]*([\d.]{1,10})\s*-\s*(\d)$/);
  if (mGuion) {
    const prefijo = mGuion[1];
    const numero = mGuion[2].replace(/\D/g, '').slice(0, 8);
    const dv = mGuion[3];
    return { tipoIdentificacion: 'RIF', prefijo, numero, dv };
  }

  const limpio = limpiarDocumento(raw);
  const prefijo = PREFIJOS_FISCALES.includes(limpio[0]) ? limpio[0] : 'V';
  const digitos = (PREFIJOS_FISCALES.includes(limpio[0]) ? limpio.slice(1) : limpio).replace(/\D/g, '');

  if (PREFIJOS_SOLO_RIF.includes(prefijo)) {
    if (digitos.length === 9) {
      return { tipoIdentificacion: 'RIF', prefijo, numero: digitos.slice(0, 8), dv: digitos[8] };
    }
    return { tipoIdentificacion: 'RIF', prefijo, numero: digitos.slice(0, 8), dv: '' };
  }

  if (digitos.length === 9) {
    return { tipoIdentificacion: 'RIF', prefijo, numero: digitos.slice(0, 8), dv: digitos[8] };
  }

  if (permitirSoloCedula && tipoFallback === 'CI') {
    return { tipoIdentificacion: 'CI', prefijo, numero: digitos.slice(0, 8), dv: '' };
  }

  return {
    tipoIdentificacion: permitirSoloCedula && tipoFallback === 'CI' ? 'CI' : 'RIF',
    prefijo,
    numero: digitos.slice(0, 8),
    dv: ''
  };
};

export const validarDocumentoFiscal = ({
  tipoIdentificacion = 'RIF',
  prefijo = 'V',
  numero = '',
  dv = '',
  exigirRif = false,
  permitirClienteEventual = false
}) => {
  const pref = String(prefijo || 'V').trim().toUpperCase();
  const numDigits = String(numero ?? '').replace(/\D/g, '');
  const dvDigits = String(dv ?? '').replace(/\D/g, '');

  if (!PREFIJOS_FISCALES.includes(pref)) {
    return { valido: false, canonico: '', formateado: '', dvSugerido: null, tipoIdentificacion: 'RIF', error: 'Prefijo inválido.' };
  }

  const fuerzaRif = exigirRif || PREFIJOS_SOLO_RIF.includes(pref);
  const tipo = fuerzaRif ? 'RIF' : (String(tipoIdentificacion || 'RIF').toUpperCase() === 'CI' ? 'CI' : 'RIF');

  if (!numDigits) {
    return { valido: false, canonico: '', formateado: '', dvSugerido: null, tipoIdentificacion: tipo, error: 'Ingrese el número del documento.' };
  }

  if (permitirClienteEventual && pref === 'V' && numDigits.padStart(8, '0') === '00000000' && dvDigits === '0') {
    return {
      valido: true,
      canonico: 'V000000000',
      formateado: 'V-00000000-0',
      dvSugerido: 0,
      tipoIdentificacion: 'RIF',
      error: null
    };
  }

  if (tipo === 'CI') {
    if (!['V', 'E'].includes(pref)) {
      return {
        valido: false,
        canonico: '',
        formateado: '',
        dvSugerido: null,
        tipoIdentificacion: 'CI',
        error: 'Solo Cédula (CI) aplica únicamente para personas naturales V o E.'
      };
    }
    if (numDigits.length < 6 || numDigits.length > 8) {
      return {
        valido: false,
        canonico: '',
        formateado: '',
        dvSugerido: null,
        tipoIdentificacion: 'CI',
        error: 'La cédula debe tener entre 6 y 8 dígitos numéricos.'
      };
    }
    const canonico = `${pref}${numDigits}`;
    return {
      valido: true,
      canonico,
      formateado: formatearDocumentoVisual(canonico, 'CI'),
      dvSugerido: calcularDvRif(pref, numDigits),
      tipoIdentificacion: 'CI',
      error: null
    };
  }

  if (numDigits.length < 1 || numDigits.length > 8) {
    return {
      valido: false,
      canonico: '',
      formateado: '',
      dvSugerido: null,
      tipoIdentificacion: 'RIF',
      error: 'El cuerpo del RIF debe tener entre 1 y 8 dígitos.'
    };
  }

  const cuerpo8 = numDigits.padStart(8, '0');
  const dvSugerido = calcularDvRif(pref, cuerpo8);

  if (dvDigits.length !== 1) {
    return {
      valido: false,
      canonico: '',
      formateado: '',
      dvSugerido,
      tipoIdentificacion: 'RIF',
      error: `Complete el dígito verificador del RIF (según Módulo 11 corresponde: ${dvSugerido}).`
    };
  }

  if (Number(dvDigits) !== dvSugerido) {
    return {
      valido: false,
      canonico: '',
      formateado: '',
      dvSugerido,
      tipoIdentificacion: 'RIF',
      error: `Dígito verificador inválido para ${pref}-${cuerpo8}-${dvDigits}. Según Módulo 11 del SENIAT corresponde: ${dvSugerido} (${pref}-${cuerpo8}-${dvSugerido}).`
    };
  }

  const canonico = `${pref}${cuerpo8}${dvDigits}`;
  return {
    valido: true,
    canonico,
    formateado: `${pref}-${cuerpo8}-${dvDigits}`,
    dvSugerido,
    tipoIdentificacion: 'RIF',
    error: null
  };
};
