import { esClienteEventualDoc } from './identificacionFiscal.js';

export const num = (v) => {
  const n = Number(v);
  return Number.isFinite(n) ? n : 0;
};

export const round2 = (v) => Math.round(num(v) * 100) / 100;
export const round4 = (v) => Math.round(num(v) * 10000) / 10000;

const fechaVenStr = (val) => {
  const d = val ? new Date(val) : new Date();
  if (Number.isNaN(d.getTime())) return '';
  return d.toLocaleDateString('en-CA', { timeZone: 'America/Caracas' });
};

export const esFechaAnteriorAVen = (fechaOrigen) => {
  if (!fechaOrigen) return false;
  return fechaVenStr(fechaOrigen) !== fechaVenStr(Date.now());
};
export const fmt2 = (v) => num(v).toFixed(2);
export const fmtBs = (v) =>
  new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(num(v));

export const METODOS_CATALOGO_MAESTRO = [
  { codigo: 'EFECTIVO_USD', label: 'Efectivo USD ($)', moneda: 'USD', activo: true, orden: 1, requiereBanco: false, requiereRef: false },
  { codigo: 'EFECTIVO_VES', label: 'Efectivo Bs.', moneda: 'VES', activo: true, orden: 2, requiereBanco: false, requiereRef: false },
  { codigo: 'TRANSFERENCIA', label: 'Transferencia Bancaria (Bs.)', moneda: 'VES', activo: true, orden: 3, requiereBanco: true, requiereRef: true },
  { codigo: 'PAGO_MOVIL', label: 'Pago Móvil (Bs.)', moneda: 'VES', activo: true, orden: 4, requiereBanco: true, requiereRef: true },
  { codigo: 'PUNTO_VENTA', label: 'Punto de Venta (Bs.)', moneda: 'VES', activo: true, orden: 5, requiereBanco: true, requiereRef: false },
  { codigo: 'ZELLE', label: 'Zelle (USD $)', moneda: 'USD', activo: true, orden: 6, requiereBanco: true, requiereRef: true },
  { codigo: 'BIOPAGO', label: 'Biopago BDV (Bs.)', moneda: 'VES', activo: false, orden: 7, requiereBanco: true, requiereRef: false },
  { codigo: 'TARJETA_DEBITO', label: 'Tarjeta de Débito (Bs.)', moneda: 'VES', activo: false, orden: 8, requiereBanco: true, requiereRef: false },
  { codigo: 'TARJETA_CREDITO', label: 'Tarjeta de Crédito (Bs.)', moneda: 'VES', activo: false, orden: 9, requiereBanco: true, requiereRef: false }
];

export const METODOS_LISTA = METODOS_CATALOGO_MAESTRO.filter((m) => m.activo);

export const infoMetodo = (cod, metodosEmpresa = null) => {
  const k = String(cod || '').trim().toUpperCase();
  const listaCustom = Array.isArray(metodosEmpresa) && metodosEmpresa.length > 0 ? metodosEmpresa : null;
  if (listaCustom) {
    const mCustom = listaCustom.find((m) => String(m.codigo || '').toUpperCase() === k);
    if (mCustom) return mCustom;
  }
  return METODOS_CATALOGO_MAESTRO.find((m) => m.codigo === k) || METODOS_CATALOGO_MAESTRO[0];
};

export const esMetodoUSD = (cod) => {
  const k = String(cod || '').trim().toUpperCase();
  if (k === 'EFECTIVO_USD' || k === 'ZELLE') return true;
  return infoMetodo(k).moneda === 'USD';
};

export const obtenerMetodosPagoEmpresa = (empresaActiva) => {
  let lista = METODOS_CATALOGO_MAESTRO.map((m) => ({ ...m }));
  const raw = empresaActiva?.metodosPagoConfigJson;
  if (raw && String(raw).trim()) {
    try {
      const parsed = typeof raw === 'string' ? JSON.parse(raw) : raw;
      if (Array.isArray(parsed) && parsed.length > 0) {
        const porCodigo = new Map();
        parsed.forEach((item, idx) => {
          const cod = String(item?.codigo || '').trim().toUpperCase();
          if (!cod) return;
          const base = METODOS_CATALOGO_MAESTRO.find((m) => m.codigo === cod);
          const monedaSegura = cod === 'EFECTIVO_USD' || cod === 'ZELLE' ? 'USD' : 'VES';
          porCodigo.set(cod, {
            codigo: cod,
            label: String(item?.label || base?.label || cod).trim(),
            moneda: monedaSegura,
            activo: item?.activo !== false,
            orden: Number.isFinite(Number(item?.orden)) ? Number(item.orden) : (idx + 1),
            requiereBanco: base?.requiereBanco ?? Boolean(item?.requiereBanco),
            requiereRef: base?.requiereRef ?? Boolean(item?.requiereRef)
          });
        });
        if (porCodigo.size > 0) {
          lista = Array.from(porCodigo.values());
        }
      }
    } catch { /* fallback a catálogo por defecto */ }
  }

  let activos = lista.filter((m) => m.activo).sort((a, b) => (a.orden ?? 99) - (b.orden ?? 99));
  if (activos.length === 0) {
    activos = METODOS_LISTA.map((m) => ({ ...m }));
  }

  const defRaw = String(empresaActiva?.metodoPagoDefecto || '').trim().toUpperCase();
  const defEncontrado = activos.find((m) => m.codigo === defRaw);
  const metodoDefecto = defEncontrado ? defEncontrado.codigo : activos[0].codigo;

  const ordenados = [
    ...activos.filter((m) => m.codigo === metodoDefecto),
    ...activos.filter((m) => m.codigo !== metodoDefecto)
  ];

  return { metodosActivos: ordenados, metodoDefecto };
};

export const calcularPrecioDesdeCosto = (
  costoUnitarioBase,
  equivalencia = 1,
  porcentaje,
  metodo = 'SOBRE_COSTO'
) => {
  if (porcentaje === null || porcentaje === undefined || porcentaje === '') return null;
  const costo = num(costoUnitarioBase);
  const eq = num(equivalencia) > 0 ? num(equivalencia) : 1;
  const pct = num(porcentaje);
  if (costo <= 0 || !Number.isFinite(pct) || pct < 0) return null;
  const metodoNorm = String(metodo || 'SOBRE_COSTO').trim().toUpperCase();
  if (metodoNorm === 'MARGEN_VENTA') {
    if (pct >= 100) return null;
    return round2((costo * eq) / (1 - pct / 100));
  }
  return round2(costo * eq * (1 + pct / 100));
};

export const nuevoUid = () => Date.now().toString(36) + '-' + Math.random().toString(36).slice(2, 8);

export const crearFilaPago = (metodoPago = 'EFECTIVO_USD', monto = '') => ({
  uid: nuevoUid(),
  metodoPago,
  monto,
  cuentaBancariaId: '',
  referencia: ''
});

export const incrementarControl = (controlBase, offset = 1) => {
  const limpio = String(controlBase || '').trim();
  const match = limpio.match(/^(.*?)(\d+)$/);
  if (!match) return limpio ? `${limpio}-${offset + 1}` : '';
  const [, prefijo, digitos] = match;
  const siguiente = String(Number(digitos) + offset).padStart(digitos.length, '0');
  return `${prefijo}${siguiente}`;
};

export const CATALOGO_UNECE_COMUN = [
  { codigo: 'NIU', etiqueta: 'NIU — Unidad (Bienes)' },
  { codigo: 'ZZ', etiqueta: 'ZZ — Servicio / Mutuamente definido' },
  { codigo: 'KGM', etiqueta: 'KGM — Kilogramo' },
  { codigo: 'GRM', etiqueta: 'GRM — Gramo' },
  { codigo: 'LTR', etiqueta: 'LTR — Litro' },
  { codigo: 'MLT', etiqueta: 'MLT — Mililitro' },
  { codigo: 'BX', etiqueta: 'BX — Caja' },
  { codigo: 'PK', etiqueta: 'PK — Paquete / Bulto' },
  { codigo: 'MTR', etiqueta: 'MTR — Metro' },
  { codigo: 'E48', etiqueta: 'E48 — Unidad de Servicio' }
];

/**
 * Calcula totales por lote respetando multi-alícuota real (0%, 8%, 16%, 31%),
 * agrupando bases por alícuota para evitar errores de redondeo vs backend.
 */
/**
 * Calcula totales por lote y detalle línea a línea respetando multi-alícuota real
 * (0%, 8%, 16%, 31%), agrupando bases por alícuota (regla SENIAT) y cuadrando
 * el ajuste de centavos sobre la última línea gravada para que
 * Sum(Total Línea) == Total a Pagar (0,00 diferencia) e idéntico a VentaService.cs.
 */
export const calcularTotalesLote = (items, categoriaDeFn, tasaVal) => {
  const tasa = num(tasaVal);
  let subExentoExact = 0;
  let baseGravExact = 0;
  let subtotalExentoBs = 0;
  let baseGravadaBs = 0;
  const gruposBaseUsd = new Map();
  const gruposBaseBs = new Map();

  const lineas = [];
  let idxUltimaGravada = -1;

  for (let i = 0; i < items.length; i += 1) {
    const l = items[i];
    const cant = num(l.cantidad);
    const precioBase4 = round4(l.precioMonedaBase);
    const pct = round2(num(l.porcentajeIva));
    const factorIva = pct > 0 ? pct / 100 : 0;

    const subUsdExact = precioBase4 * cant;
    const totUsdExact4 = round4(subUsdExact * (1 + factorIva));
    const subUsd2 = round2(subUsdExact);
    const ivaUsd2 = pct > 0 ? round2(subUsd2 * factorIva) : 0;

    const pUnitBs = round2(precioBase4 * tasa);
    const subBs = round2(pUnitBs * cant);
    const ivaBs = pct > 0 ? round2(subBs * factorIva) : 0;

    if (pct <= 0) {
      subExentoExact += subUsdExact;
      subtotalExentoBs = round2(subtotalExentoBs + subBs);
    } else {
      idxUltimaGravada = i;
      baseGravExact += subUsdExact;
      baseGravadaBs = round2(baseGravadaBs + subBs);
      gruposBaseUsd.set(pct, (gruposBaseUsd.get(pct) || 0) + subUsdExact);
      gruposBaseBs.set(pct, round2((gruposBaseBs.get(pct) || 0) + subBs));
    }

    lineas.push({
      uid: l.uid ?? i,
      precioBase4,
      pUnitBs,
      subUsdExact,
      totUsdExact4,
      subUsd: subUsd2,
      ivaUsd: ivaUsd2,
      totalLineaUsd: round2(subUsd2 + ivaUsd2),
      subBs,
      ivaBs,
      totalLineaBs: round2(subBs + ivaBs)
    });
  }

  const subExento = round2(subExentoExact);
  const baseGrav = round2(baseGravExact);
  const subBase = round2(subExento + baseGrav);

  let ivaB = 0;
  for (const [pct, baseUsd] of gruposBaseUsd.entries()) {
    ivaB = round2(ivaB + round2(baseUsd * (pct / 100)));
  }

  let ivaExt = 0;
  for (const [pct, baseBs] of gruposBaseBs.entries()) {
    ivaExt = round2(ivaExt + round2(baseBs * (pct / 100)));
  }

  const totBase = round2(subBase + ivaB);
  const subtotalExt = round2(subtotalExentoBs + baseGravadaBs);
  const totExt = round2(subtotalExt + ivaExt);

  // Reconciliación línea a línea contra los totales agrupados SENIAT (idéntica a VentaService.cs)
  if (idxUltimaGravada >= 0) {
    const sumIvaBsLineas = round2(lineas.reduce((s, ln) => s + ln.ivaBs, 0));
    const ajusteIvaBs = round2(ivaExt - sumIvaBsLineas);
    if (Math.abs(ajusteIvaBs) > 0.0001) {
      const target = lineas[idxUltimaGravada];
      target.ivaBs = round2(target.ivaBs + ajusteIvaBs);
      target.totalLineaBs = round2(target.subBs + target.ivaBs);
    }

    const sumTotUsdLineas = round2(lineas.reduce((s, ln) => s + ln.totalLineaUsd, 0));
    const ajusteTotUsd = round2(totBase - sumTotUsdLineas);
    if (Math.abs(ajusteTotUsd) > 0.0001) {
      const target = lineas[idxUltimaGravada];
      target.ivaUsd = round2(target.ivaUsd + ajusteTotUsd);
      target.totalLineaUsd = round2(target.subUsd + target.ivaUsd);
    }
  }

  return {
    items,
    lineas,
    contieneTerceros: typeof categoriaDeFn === 'function' ? items.some((l) => categoriaDeFn(l) === 'honorario') : false,
    subtotalExento: subExento,
    baseGravada: baseGrav,
    subtotalBase: subBase,
    ivaBase: ivaB,
    totalBase: totBase,
    subtotalExentoExt: subtotalExentoBs,
    baseGravadaExt: baseGravadaBs,
    subtotalExt,
    ivaExt,
    totalExt: totExt
  };
};

/**
 * Valida requisitos obligatorios de Comprador para Facturación Digital (TFHKA v2.3).
 */
export const validarClienteParaEmisionDigital = (cliente, configDigital = null) => {
  if (!cliente) return 'Debe seleccionar o registrar un cliente fiscal válido para emitir Factura Digital.';
  if (esClienteEventualDoc(cliente.rif, cliente.nombre)) {
    return 'En Facturación Digital no está permitido facturar a "CLIENTE EVENTUAL (V-00000000-0)". Registre o seleccione un cliente con Cédula o RIF real.';
  }
  if (!String(cliente.rif || '').trim()) {
    return 'El cliente debe poseer Cédula o RIF válido para emitir Factura Digital.';
  }
  if (!String(cliente.direccion || '').trim()) {
    return 'La dirección fiscal del cliente es obligatoria (máx. 255 caracteres) para emitir Factura Digital.';
  }
  const tel = String(cliente.telefono || '').trim();
  const email = String(cliente.email || '').trim();
  if (!tel && !email) {
    return 'Indique al menos el Teléfono o Correo Electrónico del cliente para emitir Factura Digital.';
  }
  if (configDigital?.notificarCorreoAuto && !email) {
    return 'La empresa tiene activo el envío automático de correo digital; el correo electrónico del cliente es obligatorio.';
  }
  return null;
};

/**
 * Reparte anticipos y pagos de caja/banco hacia un monto objetivo USD (y opcionalmente Bs exacto)
 * sin descuadres de céntimos al convertir pagos recibidos en Bolívares.
 */
export const crearAsignadorPagosLote = (pagosActivos, anticiposAplicados, tasaVal) => {
  const tasa = num(tasaVal);
  const bolsaAnticipos = (anticiposAplicados || [])
    .filter((a) => num(a.montoUSD) > 0)
    .map((a) => ({
      anticipoPacienteId: a.anticipoPacienteId,
      disponibleUsd: round2(a.montoUSD),
      disponibleVes: round2(a.montoVES),
      tasaDeCambio: a.tasaDeCambio || tasa
    }));

  const bolsaPagos = (pagosActivos || []).map((p) => {
    const esDolar = esMetodoUSD(p.metodoPago);
    const val = round2(num(p.monto));
    const disponibleUsd = esDolar ? val : (tasa > 0 ? round2(val / tasa) : 0);
    const disponibleBs = esDolar ? round2(val * tasa) : val;
    return {
      metodoPago: p.metodoPago,
      esDolar,
      disponibleUsd,
      disponibleBs,
      cuentaBancariaId: p.cuentaBancariaId ? Number(p.cuentaBancariaId) : null,
      referencia: String(p.referencia || '').trim() || null
    };
  });

  return (montoObjetivoUsd, montoObjetivoBs = null) => {
    const usarObjetivoBs = montoObjetivoBs !== null && montoObjetivoBs !== undefined && Number.isFinite(Number(montoObjetivoBs));
    let restanteUsd = round2(montoObjetivoUsd);
    let restanteBs = usarObjetivoBs ? round2(Number(montoObjetivoBs)) : round2(restanteUsd * tasa);

    const apps = [];
    for (const a of bolsaAnticipos) {
      if (restanteUsd <= 0.004 && (!usarObjetivoBs || restanteBs <= 0.01)) break;
      if (a.disponibleUsd <= 0.004) continue;
      const tomarUsd = round2(Math.min(restanteUsd, a.disponibleUsd));
      const tomarVes = Math.abs(tomarUsd - a.disponibleUsd) <= 0.005
        ? a.disponibleVes
        : round2(a.disponibleVes * (tomarUsd / a.disponibleUsd));
      a.disponibleUsd = round2(a.disponibleUsd - tomarUsd);
      a.disponibleVes = round2(Math.max(0, a.disponibleVes - tomarVes));
      restanteUsd = round2(Math.max(0, restanteUsd - tomarUsd));
      restanteBs = round2(Math.max(0, restanteBs - tomarVes));
      apps.push({
        anticipoPacienteId: a.anticipoPacienteId,
        montoUSD: tomarUsd,
        montoVES: tomarVes
      });
    }

    const asignados = [];
    for (const b of bolsaPagos) {
      if (usarObjetivoBs) {
        if (restanteBs <= 0.01 && restanteUsd <= 0.004) break;
      } else if (restanteUsd <= 0.004) {
        break;
      }

      if (b.esDolar) {
        if (b.disponibleUsd <= 0.004) continue;
        const tomarUsd = round2(Math.min(restanteUsd > 0 ? restanteUsd : b.disponibleUsd, b.disponibleUsd));
        const tomarBs = round2(tomarUsd * tasa);
        b.disponibleUsd = round2(Math.max(0, b.disponibleUsd - tomarUsd));
        b.disponibleBs = round2(Math.max(0, b.disponibleBs - tomarBs));
        restanteUsd = round2(Math.max(0, restanteUsd - tomarUsd));
        restanteBs = round2(Math.max(0, restanteBs - tomarBs));
        asignados.push({
          metodoPago: b.metodoPago,
          montoMonedaBase: tomarUsd,
          montoMonedaExt: tomarBs,
          tasaDeCambio: 1,
          cuentaBancariaId: b.cuentaBancariaId,
          referencia: b.referencia
        });
      } else if (usarObjetivoBs) {
        if (b.disponibleBs <= 0.01) continue;
        const tomarBs = round2(Math.min(restanteBs, b.disponibleBs));
        const cubreTodoRestanteBs = Math.abs(tomarBs - restanteBs) <= 0.01;
        const tomarUsd = cubreTodoRestanteBs && restanteUsd > 0
          ? restanteUsd
          : round2(Math.min(restanteUsd > 0 ? restanteUsd : b.disponibleUsd, tasa > 0 ? tomarBs / tasa : 0));
        b.disponibleBs = round2(Math.max(0, b.disponibleBs - tomarBs));
        b.disponibleUsd = round2(Math.max(0, b.disponibleUsd - tomarUsd));
        restanteBs = round2(Math.max(0, restanteBs - tomarBs));
        restanteUsd = round2(Math.max(0, restanteUsd - tomarUsd));
        asignados.push({
          metodoPago: b.metodoPago,
          montoMonedaBase: tomarUsd,
          montoMonedaExt: tomarBs,
          tasaDeCambio: tasa,
          cuentaBancariaId: b.cuentaBancariaId,
          referencia: b.referencia
        });
      } else {
        if (b.disponibleUsd <= 0.004) continue;
        const tomarUsd = round2(Math.min(restanteUsd, b.disponibleUsd));
        const cubreTodoPagoBs = Math.abs(tomarUsd - b.disponibleUsd) <= 0.005 && b.disponibleBs > 0;
        const tomarBs = cubreTodoPagoBs ? b.disponibleBs : round2(tomarUsd * tasa);
        b.disponibleUsd = round2(Math.max(0, b.disponibleUsd - tomarUsd));
        b.disponibleBs = round2(Math.max(0, b.disponibleBs - tomarBs));
        restanteUsd = round2(Math.max(0, restanteUsd - tomarUsd));
        restanteBs = round2(Math.max(0, restanteBs - tomarBs));
        asignados.push({
          metodoPago: b.metodoPago,
          montoMonedaBase: tomarUsd,
          montoMonedaExt: tomarBs,
          tasaDeCambio: tasa,
          cuentaBancariaId: b.cuentaBancariaId,
          referencia: b.referencia
        });
      }
    }
    return { apps, asignados };
  };
};

export const badgeEstadoDigital = (estado) => {
  const est = String(estado || '').trim().toUpperCase();
  if (est === 'TIMBRADO') return { texto: 'TIMBRADO', bg: '#065f46', color: '#a7f3d0' };
  if (est === 'RECHAZADO' || est === 'ANULADO_DIGITAL') return { texto: est, bg: '#7f1d1d', color: '#fecaca' };
  if (est === 'ERROR_RED') return { texto: 'ERROR_RED', bg: '#92400e', color: '#fde68a' };
  if (est === 'PENDIENTE') return { texto: 'PENDIENTE', bg: '#1e3a8a', color: '#bfdbfe' };
  return { texto: est || 'NO_APLICA', bg: '#334155', color: '#cbd5e1' };
};

export const esContribuyenteEspecial = (tipoContribuyente) =>
  String(tipoContribuyente || '').toLowerCase().includes('especial');

export const esMetodoGravadoIgtf = (metodoPago) => {
  const m = String(metodoPago || '').trim().toUpperCase();
  return m === 'EFECTIVO_USD' || m === 'ZELLE';
};

export const LEYENDA_LEGAL_IGTF = 'Pago sujeto al IGTF (3%) según Providencia SNAT/2022/000013, G.O.N 42.339.';

export const calcularIgtf = ({
  tipoContribuyente,
  exonerarIgtf = false,
  totalConIvaUSD = 0,
  totalConIvaBs = 0,
  tasa = 1,
  pagos = [],
  anticiposUSD = 0
}) => {
  const totUsd = round2(Math.max(0, num(totalConIvaUSD)));
  const totBs = round2(Math.max(0, num(totalConIvaBs)));
  const tasaVal = num(tasa) > 0 ? num(tasa) : 1;

  let pagosDivisasUSD = 0;
  let pagosBsUSD = 0;
  for (const p of (pagos || [])) {
    const m = num(p.monto ?? p.montoMonedaBase);
    if (m <= 0) continue;
    const eqUsd = p.montoMonedaBase != null && p.monto == null
      ? round2(num(p.montoMonedaBase))
      : (esMetodoUSD(p.metodoPago) ? round2(m) : round2(m / tasaVal));
    if (eqUsd <= 0) continue;
    if (esMetodoGravadoIgtf(p.metodoPago)) pagosDivisasUSD = round2(pagosDivisasUSD + eqUsd);
    else pagosBsUSD = round2(pagosBsUSD + eqUsd);
  }

  if (!esContribuyenteEspecial(tipoContribuyente) || exonerarIgtf || totUsd <= 0 || pagosDivisasUSD <= 0) {
    return {
      aplicaIgtf: false,
      baseIgtfUSD: 0,
      baseIgtfBs: 0,
      porcentajeIgtf: 0,
      montoIgtfUSD: 0,
      montoIgtfBs: 0,
      totalAPagarUSD: totUsd,
      totalAPagarBs: totBs,
      pagosDivisasUSD
    };
  }

  const antUsd = round2(Math.max(0, num(anticiposUSD)));
  const totalRecibidoUSD = round2(pagosDivisasUSD + pagosBsUSD + antUsd);
  const baseDirecta = Math.min(pagosDivisasUSD, totUsd);
  let baseIgtfUSD;
  if (Math.abs(totalRecibidoUSD - (totUsd + round2(baseDirecta * 0.03))) <= 0.01) {
    baseIgtfUSD = baseDirecta;
  } else {
    const remanente = Math.max(0, totUsd - pagosBsUSD - antUsd);
    if (remanente > 0 && pagosDivisasUSD > remanente && Math.abs(totalRecibidoUSD - (totUsd + round2(remanente * 0.03))) <= 0.01) {
      baseIgtfUSD = remanente;
    } else {
      baseIgtfUSD = baseDirecta;
    }
  }

  baseIgtfUSD = round2(baseIgtfUSD);
  if (baseIgtfUSD <= 0) {
    return {
      aplicaIgtf: false,
      baseIgtfUSD: 0,
      baseIgtfBs: 0,
      porcentajeIgtf: 0,
      montoIgtfUSD: 0,
      montoIgtfBs: 0,
      totalAPagarUSD: totUsd,
      totalAPagarBs: totBs,
      pagosDivisasUSD
    };
  }

  const montoIgtfUSD = round2(baseIgtfUSD * 0.03);
  const baseIgtfBs = round2(baseIgtfUSD * tasaVal);
  const montoIgtfBs = round2(baseIgtfBs * 0.03);
  return {
    aplicaIgtf: montoIgtfUSD > 0 || montoIgtfBs > 0,
    baseIgtfUSD,
    baseIgtfBs,
    porcentajeIgtf: 3.0,
    montoIgtfUSD,
    montoIgtfBs,
    totalAPagarUSD: round2(totUsd + montoIgtfUSD),
    totalAPagarBs: round2(totBs + montoIgtfBs),
    pagosDivisasUSD
  };
};

export const abrirPdfDigitalOficial = async ({ API_URL, headers, empresaId, ventaId }) => {
  const hdrObj = typeof headers === 'function' ? headers() : (headers || {});
  const fetchHeaders = {};
  if (hdrObj.Authorization) fetchHeaders.Authorization = hdrObj.Authorization;

  const res = await fetch(`${API_URL}/Ventas/${ventaId}/pdf-digital?empresaId=${empresaId}`, {
    headers: fetchHeaders
  });
  if (!res.ok) {
    const txt = await res.text();
    let msg = txt;
    try { msg = JSON.parse(txt)?.message || txt; } catch { /* */ }
    throw new Error(msg || `No se pudo descargar el PDF oficial (HTTP ${res.status}).`);
  }
  const blob = await res.blob();
  const url = URL.createObjectURL(blob);
  const w = window.open(url, '_blank');
  if (!w) {
    const a = document.createElement('a');
    a.href = url;
    a.download = `FacturaDigital_${ventaId}.pdf`;
    document.body.appendChild(a);
    a.click();
    a.remove();
  }
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
};

export const reintentarTimbradoDigital = async ({ API_URL, headers, empresaId, ventaId }) => {
  const hdrs = typeof headers === 'function' ? headers() : headers;
  const res = await fetch(`${API_URL}/ImprentaDigital/reintentar/${ventaId}?empresaId=${empresaId}`, {
    method: 'POST',
    headers: hdrs
  });
  const data = await res.json().catch(() => ({}));
  if (res.status === 429) {
    return {
      ok: false,
      enDelay30s: true,
      segundosRestantes: data?.segundosRestantes ?? 30,
      message: data?.message || 'Debe esperar al menos 30 segundos antes de reintentar.'
    };
  }
  if (!res.ok) {
    return {
      ok: false,
      message: data?.message || `Error al reintentar timbrado (HTTP ${res.status}).`
    };
  }
  return { ok: true, ...data };
};

export const enviarCorreoDigital = async ({ API_URL, headers, empresaId, ventaId, correoDefecto = '' }) => {
  const entrada = window.prompt(
    'Ingrese correo(s) destinatario(s) separados por coma para enviar el documento digital:',
    correoDefecto || ''
  );
  if (entrada === null) return null;
  const correos = entrada.split(',').map((c) => c.trim()).filter(Boolean);
  const hdrs = typeof headers === 'function' ? headers() : headers;
  const res = await fetch(`${API_URL}/ImprentaDigital/enviar-correo/${ventaId}?empresaId=${empresaId}`, {
    method: 'POST',
    headers: hdrs,
    body: JSON.stringify({ correos })
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data?.message || `Error al enviar correo (HTTP ${res.status}).`);
  return data;
};

export const rastrearCorreoDigital = async ({ API_URL, headers, empresaId, ventaId }) => {
  const hdrs = typeof headers === 'function' ? headers() : headers;
  const res = await fetch(`${API_URL}/ImprentaDigital/rastreo-correo/${ventaId}?empresaId=${empresaId}`, {
    headers: hdrs
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data?.message || `Error consultando rastreo (HTTP ${res.status}).`);
  return data;
};

export const construirRefacturacionDesdeNC = ({
  nuevaNota,
  saldos,
  metodoPagoDevolucion,
  productos = [],
  clientes = [],
  tasaHoy = 1
}) => {
  const notaId = nuevaNota?.ventaId ?? nuevaNota?.id ?? null;
  const clienteIdTarget = saldos?.clienteId ?? nuevaNota?.clienteId;
  const clienteObj = clientes.find((c) => Number(c.id) === Number(clienteIdTarget)) || null;

  const rawDets = Array.isArray(nuevaNota?.detalles)
    ? nuevaNota.detalles
    : (nuevaNota?.detalles?.$values || []);
  const fuenteDets = rawDets.length > 0 ? rawDets : (saldos?.detalles || []);

  const lineasCarrito = fuenteDets
    .filter((d) => num(d.cantidad ?? d.cantidadFacturada) > 0)
    .map((d) => {
      const catProd = productos.find((p) =>
        (d.idProductoUnidad && Number(p.idProductoUnidad) === Number(d.idProductoUnidad))
        || (d.codigoProd && String(p.codigoProd).trim().toUpperCase() === String(d.codigoProd).trim().toUpperCase())
      ) || {};
      const cant = round2(num(d.cantidad ?? d.cantidadFacturada ?? 1));
      const pUsd = round2(num(d.precioUnitarioMonedaBase ?? d.precioUnitarioUSD ?? catProd.precioMonedaBase));
      return {
        uid: nuevoUid(),
        idProductoUnidad: d.idProductoUnidad ?? catProd.idProductoUnidad ?? null,
        codigoProd: d.codigoProd ?? catProd.codigoProd ?? '',
        descripcion: d.descripcionSnapshot ?? d.descripcion ?? catProd.descripcion ?? d.codigoProd ?? 'Ítem',
        unidad: d.nombreUnidad ?? catProd.unidad ?? 'UNIDAD',
        esServicio: Boolean(catProd.esServicio),
        conceptoOperacionalId: d.conceptoOperacionalId ?? catProd.conceptoOperacionalId ?? null,
        naturalezaItem: d.naturalezaItem ?? catProd.naturalezaItem ?? 'PRODUCTO',
        idCategoria: catProd.idCategoria ?? null,
        categoriaId: catProd.categoriaId ?? catProd.idCategoria ?? null,
        categoriaNombre: catProd.categoriaNombre ?? null,
        modoImpresionFiscal: catProd.modoImpresionFiscal ?? null,
        etiquetaFiscalResumen: catProd.etiquetaFiscalResumen ?? null,
        categoriaPadreFiscalId: catProd.categoriaPadreFiscalId ?? null,
        categoriaPadreNombre: catProd.categoriaPadreNombre ?? null,
        categoriaPadreEtiqueta: catProd.categoriaPadreEtiqueta ?? null,
        categoriaFiscalClinica: d.categoriaFiscalClinica ?? catProd.categoriaFiscalClinica ?? null,
        esInsumoDescartable: Boolean(d.esInsumoDescartable ?? catProd.esInsumoDescartable),
        costoServicioBase: num(catProd.costoServicioBase),
        porcentajeMargen: num(catProd.porcentajeMargen),
        precioMonedaBase: pUsd,
        precioTexto: pUsd > 0 ? String(pUsd) : '',
        porcentajeIva: num(d.tasaIVA ?? catProd.porcentajeIva),
        cantidad: cant,
        cantidadTexto: String(cant),
        medicoId: d.medicoId ?? '',
        medicoNombre: d.medicoNombre ?? '',
        medicoRif: d.medicoRif ?? '',
        porcentajeComisionClinica: num(d.porcentajeComisionClinica)
      };
    });

  const metodo = metodoPagoDevolucion || saldos?.metodosPagoOriginales?.[0]?.metodoPago || 'EFECTIVO_USD';
  const montoUSD = round2(num(nuevaNota?.totalMonedaBase ?? saldos?.totalMonedaBase));
  const montoVES = round2(num(nuevaNota?.totalMonedaExt ?? saldos?.totalMonedaExt));
  const tasaOrig = num(saldos?.tasaDeCambio ?? nuevaNota?.tasaDeCambio);
  const montoInicialPago = esMetodoUSD(metodo)
    ? montoUSD
    : round2(montoUSD * (num(tasaHoy) > 0 ? num(tasaHoy) : tasaOrig));

  return {
    notaCredito: {
      ventaId: notaId,
      numeroFactura: nuevaNota?.numeroFactura || '',
      montoUSD,
      montoVES,
      tasaOrigen: tasaOrig,
      fechaOrigen: saldos?.fechaVenta || nuevaNota?.fechaVenta || null,
      metodoPago: metodo
    },
    clienteObj,
    lineasCarrito,
    pagosIniciales: [crearFilaPago(metodo, montoInicialPago > 0 ? String(montoInicialPago) : '')]
  };
};

export const calcularPvpLinea = (precioBaseUsd, porcentajeIva, tasa) => {
  const pct = num(porcentajeIva);
  const baseUsd = round4(num(precioBaseUsd));
  const pvpUsd = pct > 0 ? round2(baseUsd * (1 + pct / 100)) : round2(baseUsd);
  const ivaUsd = round2(Math.max(0, pvpUsd - round2(baseUsd)));
  const baseBs = round2(baseUsd * num(tasa));
  const ivaBs = pct > 0 ? round2(baseBs * (pct / 100)) : 0;
  const pvpBs = round2(baseBs + ivaBs);
  return { baseUsd, ivaUsd, pvpUsd, baseBs, ivaBs, pvpBs, pct };
};

export const baseDesdePvpUsd = (pvpUsd, porcentajeIva) => {
  const pct = num(porcentajeIva);
  return pct > 0 ? round4(num(pvpUsd) / (1 + pct / 100)) : round4(num(pvpUsd));
};

const normalizarCodigoMetodoDoc = (cod) => {
  const k = String(cod || '').trim().toUpperCase();
  if (k === 'EFECTIVO_BS') return 'EFECTIVO_VES';
  if (k === 'TRANSFERENCIA_VES') return 'TRANSFERENCIA';
  if (k === 'PUNTO') return 'PUNTO_VENTA';
  return k;
};

const etiquetaMetodoDocumento = (cod, metodosActivos = null) => {
  const norm = normalizarCodigoMetodoDoc(cod);
  if (!norm) return 'Pago';
  const listaCustom = Array.isArray(metodosActivos) && metodosActivos.length > 0 ? metodosActivos : null;
  const existeEnEmpresa = listaCustom?.some((m) => String(m?.codigo || '').toUpperCase() === norm);
  const existeEnMaestro = METODOS_CATALOGO_MAESTRO.some((m) => m.codigo === norm);
  if (existeEnEmpresa || existeEnMaestro) {
    return infoMetodo(norm, metodosActivos)?.label || norm;
  }
  if (norm === 'CREDITO') return 'Crédito';
  if (norm === 'MIXTO') return 'Mixto';
  if (norm === 'CASHEA' || norm === 'CASHEA_MIXTO') return 'Cashea';
  if (norm === 'ANTICIPO') return 'Anticipo';
  if (norm === 'NOTA_CREDITO') return 'Nota de Crédito';
  return norm;
};

const montoPagoDocumentoStr = (p) => {
  const cod = normalizarCodigoMetodoDoc(p?.codigoMetodo || p?.metodoPago);
  const mon = String(p?.moneda || '').trim().toUpperCase() || (esMetodoUSD(cod) ? 'USD' : 'VES');
  const orig = num(p?.montoOriginal ?? p?.monto);
  if (mon === 'USD') {
    const val = orig > 0 ? orig : num(p?.montoUSD);
    return `$${fmtBs(val)}`;
  }
  const val = orig > 0 ? orig : num(p?.montoBs);
  return `Bs. ${fmtBs(val)}`;
};

/**
 * Formatea de manera legible el método o combinación de métodos de pago aplicados
 * en un documento del reporte de caja, junto con sus referencias bancarias.
 */
export const formatearMetodoPagoDocumento = (doc, metodosActivos = null) => {
  const pagos = Array.isArray(doc?.pagos) ? doc.pagos : (doc?.pagos?.$values || []);
  const anticiposUsd = round2(num(doc?.anticiposUSD));
  const condicion = String(doc?.condicionPago || 'CONTADO').trim().toUpperCase();
  const esCredito = Boolean(doc?.esCredito) || condicion === 'CREDITO';
  const esCashea = Boolean(doc?.esVentaCashea) || condicion === 'CASHEA';
  const esMixto = Boolean(doc?.esVentaMixta) || condicion === 'MIXTO';
  const tieneFinanciamiento = esCredito || esCashea || esMixto;
  const tieneAnticipo = anticiposUsd > 0.004;
  const codigoCabecera = normalizarCodigoMetodoDoc(doc?.metodoPago);
  const tipoDoc = String(doc?.tipoDocumento || 'FAC').trim().toUpperCase();

  const refsSet = [];
  const seen = new Set();
  for (const p of pagos) {
    const r = String(p?.referencia || '').trim();
    if (r && !seen.has(r.toUpperCase())) {
      seen.add(r.toUpperCase());
      refsSet.push(r);
    }
  }
  const referencias = refsSet.length > 0
    ? refsSet.join(', ')
    : String(doc?.referencias || '').trim();

  if (pagos.length === 1 && !tieneFinanciamiento && !tieneAnticipo) {
    const codUnico = pagos[0]?.codigoMetodo || pagos[0]?.metodoPago;
    return {
      texto: etiquetaMetodoDocumento(codUnico, metodosActivos),
      referencias
    };
  }

  if (pagos.length === 0) {
    let texto = 'Contado';
    if (esCashea) {
      texto = tieneAnticipo ? `Anticipo ($${fmtBs(anticiposUsd)}) + Cashea` : 'Cashea';
    } else if (esCredito) {
      texto = tieneAnticipo ? `Anticipo ($${fmtBs(anticiposUsd)}) + Crédito` : 'Crédito';
    } else if (tieneAnticipo) {
      texto = esMixto ? `Anticipo ($${fmtBs(anticiposUsd)}) + Crédito` : 'Anticipo';
    } else if (esMixto) {
      texto = codigoCabecera && codigoCabecera !== 'MIXTO'
        ? etiquetaMetodoDocumento(codigoCabecera, metodosActivos)
        : 'Mixto';
    } else if (tipoDoc === 'NC' && (!codigoCabecera || codigoCabecera === 'NOTA_CREDITO')) {
      texto = 'Nota de Crédito';
    } else if (codigoCabecera) {
      texto = etiquetaMetodoDocumento(codigoCabecera, metodosActivos);
    } else if (String(doc?.metodosPagoTexto || '').trim()) {
      texto = String(doc.metodosPagoTexto).trim();
    }
    return { texto, referencias };
  }

  const partes = [];
  if (tieneAnticipo) {
    partes.push(`Anticipo ($${fmtBs(anticiposUsd)})`);
  }
  for (const p of pagos) {
    const label = etiquetaMetodoDocumento(p?.codigoMetodo || p?.metodoPago, metodosActivos);
    partes.push(`${label} (${montoPagoDocumentoStr(p)})`);
  }
  if (esCashea) {
    partes.push('Cashea');
  } else if (esCredito || esMixto) {
    partes.push('Crédito');
  }

  return {
    texto: partes.join(' + '),
    referencias
  };
};
