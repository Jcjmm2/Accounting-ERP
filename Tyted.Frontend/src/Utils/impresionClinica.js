// Utilidades compartidas de impresión para Factura Fiscal Resumida (PA SNAT/2011/0071)
// y Anexo No Fiscal Vinculado (Opción A — ERP Clínica).
import { formatearDocumentoVisual } from './identificacionFiscal.js';
import { abrirPdfDigitalOficial } from './posCore.js';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const round2 = (v) => Math.round(num(v) * 100) / 100;
const fmtUsdEs = (v) => new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(num(v));
const fmtBs = (v) => new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(num(v));
export const fmtTasa4 = (v) => new Intl.NumberFormat('de-DE', { minimumFractionDigits: 4, maximumFractionDigits: 4 }).format(num(v));

const fmtFecha8 = (val) => {
  const d = val ? new Date(val) : new Date();
  if (Number.isNaN(d.getTime())) return '';
  const dd = String(d.getDate()).padStart(2, '0');
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const yyyy = String(d.getFullYear()).padStart(4, '0');
  return `${dd}/${mm}/${yyyy}`;
};

const AJUSTE_LABELS = {
  ANULACION_TOTAL: 'Anulación Total',
  ANULACION_PARCIAL: 'Anulación Parcial',
  DESCUENTO: 'Descuento Posterior',
  CARGO_ADICIONAL: 'Cargo Adicional',
  REVERSO_NC: 'Reverso de Nota de Crédito',
  DIFERENCIAL_CAMBIARIO: 'Diferencial Cambiario'
};
const formatearTipoAjuste = (cod) => AJUSTE_LABELS[String(cod || '').trim().toUpperCase()] || String(cod || '');

const METODOS_LABEL = {
  EFECTIVO_USD: 'Efectivo USD',
  EFECTIVO_VES: 'Efectivo Bs.',
  TRANSFERENCIA: 'Transferencia Bancaria',
  PAGO_MOVIL: 'Pago Móvil',
  PUNTO_VENTA: 'Punto de Venta',
  ZELLE: 'Zelle'
};

const esMetodoUsd = (cod) => cod === 'EFECTIVO_USD' || cod === 'ZELLE';

const esc = (s) => String(s ?? '')
  .replace(/&/g, '&amp;')
  .replace(/</g, '&lt;')
  .replace(/>/g, '&gt;')
  .replace(/"/g, '&quot;');

const normalizarCmp = (s) => String(s ?? '')
  .normalize('NFD')
  .replace(/[\u0300-\u036f]/g, '')
  .trim()
  .toLowerCase();

const descripcionRealDe = (item) => {
  const cod = String(item?.codigoProd || '').trim();
  const cand1 = String(item?.descripcion || '').trim();
  const cand2 = String(item?.descripcionSnapshot || '').trim();
  if (cand1 && cand1.toUpperCase() !== cod.toUpperCase()) return cand1;
  if (cand2 && cand2.toUpperCase() !== cod.toUpperCase()) return cand2;
  return cand1 || cand2 || cod || 'Ítem';
};

const formatearSubtituloMedico = (descripcionConcepto, medicoNombre, medicoRif, medicoEspecialidad) => {
  if (!medicoNombre) return '';
  const esp = String(medicoEspecialidad || '').trim();
  const mostrarEsp = Boolean(esp) && normalizarCmp(esp) !== normalizarCmp(descripcionConcepto);
  const rifFmt = medicoRif ? formatearDocumentoVisual(medicoRif, 'RIF') : '';
  return `${esc(medicoNombre)}${rifFmt ? ' · RIF: ' + esc(rifFmt) : ''}${mostrarEsp ? ' · ' + esc(esp) : ''}`;
};

const SECCIONES_ORDEN = [
  { key: 'GASTOS CLÍNICOS', titulo: 'GASTOS CLÍNICOS', cats: ['IMG_LAB', 'ATENCION_CLINICA', 'MEDICAMENTOS', 'GRAVADOS_OTROS'] },
  { key: 'HOSPITALIZACIÓN', titulo: 'HOSPITALIZACIÓN', cats: ['HOSPEDAJE'] },
  { key: 'ALIMENTACIÓN Y DIETAS', titulo: 'ALIMENTACIÓN Y DIETAS', cats: ['COMIDA'] },
  { key: 'HONORARIOS PROFESIONALES', titulo: 'HONORARIOS PROFESIONALES (Factura por Cuenta de Terceros Art. 10 L.I.V.A.)', cats: ['HONORARIOS_TERCEROS'] }
];

export const resolverCategoriaFiscalItem = (item, categoriaDeFn) => {
  const iva = num(item.porcentajeIva ?? item.tasaIVA ?? 0);
  const explicit = String(item.categoriaFiscalClinica || '').trim().toUpperCase();
  const validas = ['IMG_LAB', 'ATENCION_CLINICA', 'MEDICAMENTOS', 'HOSPEDAJE', 'COMIDA', 'HONORARIOS_TERCEROS', 'GRAVADOS_OTROS'];
  const catLegacy = categoriaDeFn ? categoriaDeFn(item) : String(item.naturalezaItem || '').toLowerCase();

  if (item.esCuentaDeTerceros || catLegacy === 'honorario' || explicit === 'HONORARIOS_TERCEROS') {
    return 'HONORARIOS_TERCEROS';
  }
  if (validas.includes(explicit)) {
    if (iva > 0 && explicit !== 'COMIDA' && explicit !== 'GRAVADOS_OTROS') return 'GRAVADOS_OTROS';
    return explicit;
  }
  if (catLegacy === 'hospedaje') return 'HOSPEDAJE';
  if (catLegacy === 'comida') return 'COMIDA';
  if (iva > 0) return 'GRAVADOS_OTROS';
  return 'ATENCION_CLINICA';
};

const resolverEfectivoEnLista = (items = [], categoriaDeFn) => {
  const catPorId = new Map();
  for (const x of items) {
    const cid = Number(x.categoriaId ?? x.idCategoria ?? 0);
    if (cid > 0 && !catPorId.has(cid)) {
      catPorId.set(cid, {
        id: cid,
        nombre: x.categoriaNombre || null,
        modo: x.modoImpresionFiscal || 'AGRUPADO_CATEGORIA',
        etiqueta: x.etiquetaFiscalResumen || null,
        padreId: x.categoriaPadreFiscalId ? Number(x.categoriaPadreFiscalId) : null
      });
    }
  }

  let resueltos = items.map((l) => {
    const catBase = resolverCategoriaFiscalItem(l, categoriaDeFn);
    const ivaPct = num(l.porcentajeIva ?? l.tasaIVA ?? 0);
    const esGravado = ivaPct > 0;
    const esTerceros = catBase === 'HONORARIOS_TERCEROS' || Boolean(l.esCuentaDeTerceros);
    const cid = Number(l.categoriaId ?? l.idCategoria ?? 0);
    const modoRaw = String(l.modoImpresionFiscal || '').trim().toUpperCase();
    const tieneModoIntegrado = cid > 0
      ? modoRaw === 'INTEGRADO_A_SERVICIO'
      : Boolean(l.esInsumoDescartable);
    const esIntegradoExento = !esTerceros && !esGravado && tieneModoIntegrado;
    const padreId = Number(l.categoriaPadreFiscalId || 0);

    let effCatId = cid;
    let effCatNombre = l.categoriaNombre || null;
    let effModo = esTerceros ? 'DETALLADO' : (modoRaw || 'AGRUPADO_CATEGORIA');
    let effEtiqueta = l.etiquetaFiscalResumen || null;
    let catFiscal = catBase;

    if (esIntegradoExento) {
      if (padreId > 0 && catPorId.has(padreId)) {
        const p = catPorId.get(padreId);
        effCatId = p.id;
        effCatNombre = p.nombre;
        effModo = String(p.modo || 'AGRUPADO_CATEGORIA').toUpperCase();
        effEtiqueta = p.etiqueta;
        catFiscal = 'ATENCION_CLINICA';
      } else if (padreId > 0) {
        effCatId = padreId;
        effCatNombre = l.categoriaPadreNombre || null;
        effEtiqueta = l.categoriaPadreEtiqueta || null;
        effModo = 'AGRUPADO_CATEGORIA';
        catFiscal = 'ATENCION_CLINICA';
      } else {
        effCatId = 0;
        effCatNombre = null;
        effEtiqueta = null;
        effModo = 'AGRUPADO_CATEGORIA';
        catFiscal = 'ATENCION_CLINICA';
      }
    }

    if (effModo === 'INTEGRADO_A_SERVICIO') effModo = 'AGRUPADO_CATEGORIA';

    const effKey = esTerceros
      ? `HON:${l.uid || l.idDetalle || l.codigoProd || Math.random()}`
      : (effCatId > 0 ? `CAT:${effCatId}` : `FIS:${catFiscal}`);

    return {
      raw: l,
      catFiscal,
      effCatId,
      effCatNombre,
      effModo,
      effEtiqueta,
      effKey,
      esGravado,
      esTerceros,
      ivaPct
    };
  });

  const catAtencionPresente = resueltos.find((x) => !x.esTerceros && !x.esGravado && x.catFiscal === 'ATENCION_CLINICA' && x.effKey.startsWith('CAT:'));
  if (catAtencionPresente) {
    resueltos = resueltos.map((x) => (
      x.effKey === 'FIS:ATENCION_CLINICA' && !x.esGravado
        ? {
          ...x,
          catFiscal: 'ATENCION_CLINICA',
          effCatId: catAtencionPresente.effCatId,
          effCatNombre: catAtencionPresente.effCatNombre,
          effModo: catAtencionPresente.effModo,
          effEtiqueta: catAtencionPresente.effEtiqueta,
          effKey: catAtencionPresente.effKey
        }
        : x
    ));
  }

  return resueltos;
};

/**
 * Construye líneas resumidas exactas en cliente cuando aún no existe SnapshotFiscalJson,
 * garantizando cuadre al céntimo: MontoBs = SUM(hijas.subtotalBs).
 */
export const agruparLineasResumenClinico = (items = [], categoriaDeFn, tasaVal = 1, numeroFactura = '') => {
  const tasaSegura = num(tasaVal) > 0 ? num(tasaVal) : 1;
  const resueltos = resolverEfectivoEnLista(items, categoriaDeFn);
  const enriquecidos = resueltos.map((r) => {
    const l = r.raw;
    const cantidad = num(l.cantidad);
    const precioUsd = num(l.precioMonedaBase ?? l.precioUnitarioMonedaBase);
    const precioUnitarioBs = l.precioUnitarioMonedaExt != null
      ? num(l.precioUnitarioMonedaExt)
      : round2(precioUsd * tasaSegura);
    const subtotalBs = l.subtotalLineaMonedaExt != null
      ? num(l.subtotalLineaMonedaExt)
      : round2(precioUnitarioBs * cantidad);
    const subtotalUsd = l.subtotalLineaMonedaBase != null
      ? num(l.subtotalLineaMonedaBase)
      : round2(precioUsd * cantidad);
    const ivaBs = l.ivaLineaMonedaExt != null
      ? num(l.ivaLineaMonedaExt)
      : (r.ivaPct > 0 ? round2(subtotalBs * 0.16) : 0);

    return {
      ...r,
      cantidad,
      precioUsd,
      precioUnitarioBs,
      subtotalUsd,
      subtotalBs,
      ivaBs,
      codigoProd: l.codigoProd || '',
      descripcion: descripcionRealDe(l),
      medicoId: l.medicoId || null,
      medicoNombre: l.medicoNombre || null,
      medicoRif: l.medicoRif || null,
      medicoEspecialidad: l.medicoEspecialidad || null
    };
  });

  const ordenCat = {
    IMG_LAB: 1,
    ATENCION_CLINICA: 2,
    MEDICAMENTOS: 3,
    GRAVADOS_OTROS: 4,
    HOSPEDAJE: 5,
    COMIDA: 6,
    HONORARIOS_TERCEROS: 7
  };

  const gruposMap = new Map();
  for (const item of enriquecidos) {
    const key = `${item.effKey}|${item.esGravado ? 'G' : 'E'}|${item.esTerceros ? 'T' : 'P'}`;
    if (!gruposMap.has(key)) gruposMap.set(key, []);
    gruposMap.get(key).push(item);
  }

  const gruposOrdenados = Array.from(gruposMap.values()).sort((a, b) => {
    const oa = ordenCat[a[0].catFiscal] || 99;
    const ob = ordenCat[b[0].catFiscal] || 99;
    if (oa !== ob) return oa - ob;
    if (a[0].esGravado !== b[0].esGravado) return Number(a[0].esGravado) - Number(b[0].esGravado);
    return (a[0].effCatId || 0) - (b[0].effCatId || 0);
  });

  const lineas = [];
  for (const grp of gruposOrdenados) {
    const primero = grp[0];
    const { catFiscal, esGravado, effModo, effEtiqueta, effCatNombre } = primero;
    const esExento = !esGravado;
    const tasaIva = esGravado ? 16 : 0;

    if (primero.esTerceros || catFiscal === 'HONORARIOS_TERCEROS') {
      for (const x of grp) {
        lineas.push({
          seccion: 'HONORARIOS PROFESIONALES',
          categoriaFiscalClinica: 'HONORARIOS_TERCEROS',
          codigoProd: x.codigoProd,
          descripcion: x.descripcion,
          cantidad: x.cantidad,
          precioUnitarioUSD: x.precioUsd,
          subtotalUSD: x.subtotalUsd,
          precioUnitarioBs: x.precioUnitarioBs,
          montoBs: x.subtotalBs,
          ivaBs: x.ivaBs,
          tasaIVA: x.ivaPct,
          esExento: !x.esGravado,
          esCuentaDeTerceros: true,
          medicoId: x.medicoId,
          medicoNombre: x.medicoNombre,
          medicoRif: x.medicoRif,
          medicoEspecialidad: x.medicoEspecialidad
        });
      }
    } else if (catFiscal === 'IMG_LAB' && (effModo === 'DETALLADO' || !String(effEtiqueta || '').trim())) {
      const porEstudio = new Map();
      for (const x of grp) {
        const k = `${x.codigoProd || x.descripcion}`;
        if (!porEstudio.has(k)) porEstudio.set(k, []);
        porEstudio.get(k).push(x);
      }
      for (const est of porEstudio.values()) {
        const cant = est.reduce((s, x) => s + x.cantidad, 0);
        const subUsd = round2(est.reduce((s, x) => s + x.subtotalUsd, 0));
        const montoBs = round2(est.reduce((s, x) => s + x.subtotalBs, 0));
        const ivaBs = round2(est.reduce((s, x) => s + x.ivaBs, 0));
        lineas.push({
          seccion: 'GASTOS CLÍNICOS',
          categoriaFiscalClinica: catFiscal,
          codigoProd: est[0].codigoProd,
          descripcion: est[0].descripcion,
          cantidad: cant,
          precioUnitarioUSD: cant > 0 ? round2(subUsd / cant) : subUsd,
          subtotalUSD: subUsd,
          precioUnitarioBs: cant > 0 ? round2(montoBs / cant) : montoBs,
          montoBs,
          ivaBs,
          tasaIVA: tasaIva,
          esExento,
          esCuentaDeTerceros: false
        });
      }
    } else if (effModo === 'AGRUPADO_CATEGORIA'
      && (catFiscal === 'IMG_LAB' || catFiscal === 'ATENCION_CLINICA' || catFiscal === 'MEDICAMENTOS' || Boolean(String(effEtiqueta || '').trim()))) {
      const cantGrupo = catFiscal === 'IMG_LAB'
        ? grp.reduce((s, x) => s + x.cantidad, 0)
        : 1;
      const subUsd = round2(grp.reduce((s, x) => s + x.subtotalUsd, 0));
      const montoBs = round2(grp.reduce((s, x) => s + x.subtotalBs, 0));
      const ivaBs = round2(grp.reduce((s, x) => s + x.ivaBs, 0));
      const etiquetaBase = String(effEtiqueta || '').trim()
        || String(effCatNombre || '').trim()
        || (catFiscal === 'ATENCION_CLINICA'
          ? 'Servicio de Enfermería y Atención Clínica Integral (Incluye insumos médico-quirúrgicos inherentes)'
          : (catFiscal === 'MEDICAMENTOS'
            ? 'Suministro de Medicamentos en Atención Clínica'
            : (catFiscal === 'IMG_LAB' ? 'Estudios de Imagenología / Laboratorio' : 'Servicios Clínicos')));
      const textoLegal = /seg[uú]n anexo/i.test(etiquetaBase)
        ? etiquetaBase
        : `${etiquetaBase} (Según Anexo No Fiscal N° ${numeroFactura || ''})`;

      const secNombre = catFiscal === 'HOSPEDAJE'
        ? 'HOSPITALIZACIÓN'
        : (catFiscal === 'COMIDA' ? 'ALIMENTACIÓN Y DIETAS' : 'GASTOS CLÍNICOS');

      lineas.push({
        seccion: secNombre,
        categoriaFiscalClinica: catFiscal,
        descripcion: textoLegal,
        cantidad: cantGrupo,
        precioUnitarioUSD: cantGrupo > 0 ? round2(subUsd / cantGrupo) : subUsd,
        subtotalUSD: subUsd,
        precioUnitarioBs: cantGrupo > 0 ? round2(montoBs / cantGrupo) : montoBs,
        montoBs,
        ivaBs,
        tasaIVA: tasaIva,
        esExento,
        esCuentaDeTerceros: false
      });
    } else {
      const secNombre = catFiscal === 'HOSPEDAJE'
        ? 'HOSPITALIZACIÓN'
        : (catFiscal === 'COMIDA' ? 'ALIMENTACIÓN Y DIETAS' : 'GASTOS CLÍNICOS');
      for (const x of grp) {
        lineas.push({
          seccion: secNombre,
          categoriaFiscalClinica: catFiscal,
          codigoProd: x.codigoProd,
          descripcion: x.descripcion,
          cantidad: x.cantidad,
          precioUnitarioUSD: x.precioUsd,
          subtotalUSD: x.subtotalUsd,
          precioUnitarioBs: x.precioUnitarioBs,
          montoBs: x.subtotalBs,
          ivaBs: x.ivaBs,
          tasaIVA: x.ivaPct,
          esExento: !x.esGravado,
          esCuentaDeTerceros: x.esTerceros
        });
      }
    }
  }

  return lineas;
};

export const imprimirHtmlEnIframe = (html) => {
  const idFrame = 'tyted-print-frame';
  const framePrevio = document.getElementById(idFrame);
  if (framePrevio) framePrevio.remove();

  const iframe = document.createElement('iframe');
  iframe.id = idFrame;
  iframe.style.position = 'fixed';
  iframe.style.right = '0';
  iframe.style.bottom = '0';
  iframe.style.width = '0';
  iframe.style.height = '0';
  iframe.style.border = '0';
  iframe.style.visibility = 'hidden';
  document.body.appendChild(iframe);

  const frameWin = iframe.contentWindow;
  const frameDoc = frameWin?.document;
  if (!frameWin || !frameDoc) {
    iframe.remove();
    alert('No se pudo inicializar el motor de impresión en el navegador.');
    return;
  }

  let impreso = false;
  const limpiarFrame = () => {
    setTimeout(() => {
      if (iframe.parentNode) iframe.parentNode.removeChild(iframe);
    }, 300);
  };
  const lanzarImpresion = () => {
    if (impreso) return;
    impreso = true;
    try {
      frameWin.focus();
      frameWin.print();
    } catch (e) {
      console.error('Error al abrir el diálogo de impresión:', e);
    }
  };

  frameDoc.open();
  frameDoc.write(html);
  frameDoc.close();
  frameWin.onafterprint = limpiarFrame;
  iframe.onload = () => setTimeout(lanzarImpresion, 200);
  setTimeout(lanzarImpresion, 220);
};

const construirLeyendaPagos = (
  formaPagoTxt,
  pagosLote = [],
  aplicacionesLote = [],
  financiadoLoteUSD = 0,
  numeroOrdenCasheaLote = null,
  cab = {},
  tasaVal = 1,
  cuentasBancarias = [],
  totalBsFactura = 0,
  totalUsdFactura = 0
) => {
  const partes = [];
  let sumaInicialBs = 0;

  for (const p of pagosLote) {
    const esUsd = esMetodoUsd(p.metodoPago);
    const bancoObj = p.bancoNombre
      ? { banco: p.bancoNombre }
      : (p.cuentaBancariaId ? cuentasBancarias.find((b) => Number(b.id) === Number(p.cuentaBancariaId)) : null);
    const detalleBancoRef = [bancoObj?.banco, p.referencia ? `Ref. ${p.referencia}` : null].filter(Boolean).join(' · ');
    const etiqueta = METODOS_LABEL[p.metodoPago] || p.metodoPago;
    const pagoBs = num(p.montoMonedaExt) > 0 ? round2(p.montoMonedaExt) : round2(num(p.montoMonedaBase) * tasaVal);
    sumaInicialBs = round2(sumaInicialBs + pagoBs);
    const montoFmt = esUsd ? `Ref. $ ${fmtUsdEs(p.montoMonedaBase)}` : `${fmtBs(pagoBs)} Bs.`;
    partes.push(`${esc(etiqueta)}${detalleBancoRef ? ` (${esc(detalleBancoRef)})` : ''}: ${montoFmt}`);
  }
  for (const a of aplicacionesLote) {
    const antBs = num(a.montoVES) > 0 ? round2(a.montoVES) : round2(num(a.montoUSD) * tasaVal);
    sumaInicialBs = round2(sumaInicialBs + antBs);
    partes.push(`Anticipo ANT-${a.anticipoPacienteId}: ${fmtBs(antBs)} Bs. (Ref. $ ${fmtUsdEs(a.montoUSD)})`);
  }

  const es100Financiado = pagosLote.length === 0 && aplicacionesLote.length === 0 && (cab.esCredito || cab.esCashea || num(financiadoLoteUSD) > 0.004);
  if (num(financiadoLoteUSD) > 0.004 || es100Financiado) {
    const finUsd = num(financiadoLoteUSD) > 0.004 ? num(financiadoLoteUSD) : num(totalUsdFactura);
    const finBsNum = es100Financiado
      ? round2(totalBsFactura)
      : round2(Math.max(0, round2(totalBsFactura) - sumaInicialBs));
    const finBs = fmtBs(finBsNum);
    if (cab.esCashea) {
      partes.push(`Financiado Cashea (${esc(numeroOrdenCasheaLote || cab.numeroOrdenCashea || 'Orden')}): ${finBs} Bs. (Ref. $ ${fmtUsdEs(finUsd)})`);
    } else {
      partes.push(`Saldo CxC (${esc(cab.financiadorTipo || 'PACIENTE')}): ${finBs} Bs. (Ref. $ ${fmtUsdEs(finUsd)})`);
    }
  }

  return `<div class="leyenda-pagos"><b>Forma de pago:</b> ${formaPagoTxt}${partes.length > 0 ? ` | ${partes.join(' | ')}` : ''}</div>`;
};

export const generarHtmlFacturaFiscalClinica = (listaEmitidas, cab, cuentasBancarias = [], categoriaDeFn = null) => {
  const htmlHojas = listaEmitidas.map((entry, idx) => {
    const {
      venta = {},
      lote,
      controlAsignado,
      pagosLote = [],
      aplicacionesLote = [],
      financiadoLoteUSD = 0,
      numeroOrdenCasheaLote = null
    } = entry;

    const esUltimaHoja = idx === listaEmitidas.length - 1;
    const tasaVal = num(venta.tasaDeCambio ?? cab.tasaDeCambio ?? 1);
    const fechaEmision = fmtFecha8(venta.fechaVenta || Date.now());
    const modoFormato = String(venta.formatoEmision ?? cab.formatoEmision ?? '').trim().toUpperCase();
    const controlTexto = String(controlAsignado || venta.numeroControl || '').trim();
    const esFormaLibreFisica = modoFormato
      ? modoFormato === 'FORMA_LIBRE'
      : Boolean(controlTexto && controlTexto.toUpperCase() !== 'DIGITAL');
    const sinInicialEnLote = cab.esCashea && pagosLote.length === 0 && aplicacionesLote.length === 0;
    const formaPagoTxt = cab.esCredito
      ? 'Crédito (15 días)'
      : cab.esCashea
        ? `${sinInicialEnLote ? 'Cashea (Sin inicial)' : 'Cashea'} · Orden ${esc(numeroOrdenCasheaLote || venta.numeroOrdenCashea || 'S/N')}`
        : cab.esMixto
          ? `Mixto (${esc(cab.financiadorTipo || 'PACIENTE')})`
          : 'Contado';

    let snapshot = null;
    if (venta.snapshotFiscalJson) {
      try { snapshot = JSON.parse(venta.snapshotFiscalJson); } catch { snapshot = null; }
    }

    let lineasImprimir = [];
    if (snapshot?.Lineas || snapshot?.lineas) {
      const rawLineas = snapshot.Lineas || snapshot.lineas || [];
      const detallePorCod = new Map();
      for (const det of (lote?.items || [])) {
        const ck = String(det.codigoProd || '').trim().toUpperCase();
        if (ck && !detallePorCod.has(ck)) detallePorCod.set(ck, det);
      }
      lineasImprimir = rawLineas.map((x) => {
        const codSnap = String(x.CodigoProd ?? x.codigoProd ?? '').trim();
        let descSnap = String(x.Descripcion ?? x.descripcion ?? '').trim();
        if ((!descSnap || (codSnap && descSnap.toUpperCase() === codSnap.toUpperCase())) && codSnap && detallePorCod.has(codSnap.toUpperCase())) {
          descSnap = descripcionRealDe(detallePorCod.get(codSnap.toUpperCase()));
        }
        return {
          seccion: x.Seccion ?? x.seccion ?? 'GASTOS CLÍNICOS',
          categoriaFiscalClinica: x.CategoriaFiscalClinica ?? x.categoriaFiscalClinica ?? 'ATENCION_CLINICA',
          codigoProd: codSnap,
          descripcion: descSnap || codSnap || 'Ítem',
          cantidad: num(x.Cantidad ?? x.cantidad ?? 1),
          precioUnitarioBs: num(x.PrecioUnitarioBs ?? x.precioUnitarioBs ?? 0),
          subtotalUSD: num(x.SubtotalUSD ?? x.subtotalUSD ?? 0),
          montoBs: num(x.MontoBs ?? x.montoBs ?? 0),
          esExento: Boolean(x.EsExento ?? x.esExento ?? true),
          esCuentaDeTerceros: Boolean(x.EsCuentaDeTerceros ?? x.esCuentaDeTerceros ?? false),
          medicoNombre: x.MedicoNombre ?? x.medicoNombre ?? null,
          medicoRif: x.MedicoRif ?? x.medicoRif ?? null,
          medicoEspecialidad: x.MedicoEspecialidad ?? x.medicoEspecialidad ?? null
        };
      });
    } else if (cab.emisionResumida !== false && (venta.emisionResumidaClinica || cab.emisionResumida)) {
      lineasImprimir = agruparLineasResumenClinico(lote.items, categoriaDeFn, tasaVal, venta.numeroFactura || '');
    } else {
      lineasImprimir = (lote.items || []).map((l) => {
        const cant = num(l.cantidad);
        const precioUsd = num(l.precioMonedaBase ?? l.precioUnitarioMonedaBase);
        const subUsd = l.subtotalLineaMonedaBase != null ? num(l.subtotalLineaMonedaBase) : round2(precioUsd * cant);
        const pUnitBs = l.precioUnitarioMonedaExt != null ? num(l.precioUnitarioMonedaExt) : round2(precioUsd * tasaVal);
        const subBs = l.subtotalLineaMonedaExt != null ? num(l.subtotalLineaMonedaExt) : round2(pUnitBs * cant);
        const cat = resolverCategoriaFiscalItem(l, categoriaDeFn);
        const secNombre = cat === 'HONORARIOS_TERCEROS'
          ? 'HONORARIOS PROFESIONALES'
          : (cat === 'HOSPEDAJE' ? 'HOSPITALIZACIÓN' : (cat === 'COMIDA' ? 'ALIMENTACIÓN Y DIETAS' : 'GASTOS CLÍNICOS'));
        return {
          seccion: secNombre,
          categoriaFiscalClinica: cat,
          descripcion: descripcionRealDe(l),
          cantidad: cant,
          precioUnitarioBs: pUnitBs,
          subtotalUSD: subUsd,
          montoBs: subBs,
          esExento: num(l.porcentajeIva ?? l.tasaIVA ?? 0) <= 0,
          esCuentaDeTerceros: cat === 'HONORARIOS_TERCEROS' || Boolean(l.esCuentaDeTerceros),
          medicoNombre: l.medicoNombre || null,
          medicoRif: l.medicoRif || null,
          medicoEspecialidad: l.medicoEspecialidad || null
        };
      });
    }

    const esNotaCredito = String(venta.tipoDocumento || '').toUpperCase() === 'NC';
    const esNotaDebito = String(venta.tipoDocumento || '').toUpperCase() === 'ND';
    const esNota = esNotaCredito || esNotaDebito;
    const esDifCambiario = Boolean(venta.esDiferencialCambiario) || String(venta.tipoAjuste || '').toUpperCase() === 'DIFERENCIAL_CAMBIARIO';
    const tituloDocFiscal = esNotaCredito ? 'NOTA DE CRÉDITO' : (esNotaDebito ? 'NOTA DE DÉBITO' : 'FACTURA FISCAL');
    const etiquetaNumeroDoc = esNotaCredito ? 'NOTA DE CRÉDITO N°:' : (esNotaDebito ? 'NOTA DE DÉBITO N°:' : 'Factura N°:');
    const tituloHonorariosSec = esNota
      ? 'HONORARIOS PROFESIONALES (Ajuste por Cuenta de Terceros Art. 10 L.I.V.A.)'
      : 'HONORARIOS PROFESIONALES (Factura por Cuenta de Terceros Art. 10 L.I.V.A.)';

    const cuerpoSecciones = SECCIONES_ORDEN.map((sec) => {
      const itemsSec = lineasImprimir.filter((l) => l.seccion === sec.key);
      if (!itemsSec.length) return '';

      let subSecBs = 0;
      const filas = itemsSec.map((l) => {
        subSecBs = round2(subSecBs + num(l.montoBs));
        const marcaExento = l.esExento ? ' (E)' : '';
        const medLine = sec.key === 'HONORARIOS PROFESIONALES'
          ? formatearSubtituloMedico(l.descripcion, l.medicoNombre, l.medicoRif, l.medicoEspecialidad)
          : '';
        const infoMedico = medLine ? `<span class="medico-tag">${medLine}</span>` : '';
        // OMITIR UNIDADES EN LA FACTURA FISCAL: nunca imprimir (${unidad}) junto a la descripción
        return `
          <tr>
            <td>${esc(l.descripcion)}${infoMedico}</td>
            <td class="num">${fmtBs(l.precioUnitarioBs)} Bs.</td>
            <td class="cen">${l.cantidad}</td>
            <td class="num referencia-usd">$ ${fmtUsdEs(l.subtotalUSD)}</td>
            <td class="num monto-bs">${fmtBs(l.montoBs)} Bs.${marcaExento}</td>
          </tr>`;
      }).join('');

      const tituloSecMostrar = sec.key === 'HONORARIOS PROFESIONALES' ? tituloHonorariosSec : sec.titulo;

      return `
        <tr class="sec-titulo"><td colspan="5">${tituloSecMostrar}</td></tr>
        ${filas}
        <tr class="sec-total">
          <td colspan="4" class="num">TOTAL ${sec.key}:</td>
          <td class="num">${fmtBs(subSecBs)} Bs.</td>
        </tr>`;
    }).join('');

    const exentoBs = snapshot
      ? num(snapshot.SubtotalExentoBs ?? snapshot.subtotalExentoBs ?? 0)
      : round2(lineasImprimir.filter((x) => x.esExento).reduce((s, x) => s + num(x.montoBs), 0));
    const baseImpBs = snapshot
      ? num(snapshot.BaseGravadaBs ?? snapshot.baseGravadaBs ?? 0)
      : round2(lineasImprimir.filter((x) => !x.esExento).reduce((s, x) => s + num(x.montoBs), 0));
    const subTotalBs = snapshot
      ? num(snapshot.SubtotalBs ?? snapshot.subtotalBs ?? round2(exentoBs + baseImpBs))
      : round2(exentoBs + baseImpBs);
    const ivaBs = snapshot
      ? num(snapshot.IvaBs ?? snapshot.ivaBs ?? round2(baseImpBs * 0.16))
      : num(lote?.ivaExt ?? round2(baseImpBs * 0.16));
    const totalUsd = snapshot
      ? num(snapshot.TotalUSD ?? snapshot.totalUSD ?? lote?.totalBase ?? 0)
      : num(venta.totalMonedaBase ?? lote?.totalBase ?? 0);
    const totalBs = snapshot
      ? num(snapshot.TotalBs ?? snapshot.totalBs ?? round2(subTotalBs + ivaBs))
      : num(venta.totalMonedaExt ?? round2(subTotalBs + ivaBs));

    const baseIgtfBs = num(venta.baseIgtfMonedaExt ?? lote?.baseIgtfBs ?? 0);
    const montoIgtfBs = num(venta.montoIgtfMonedaExt ?? lote?.montoIgtfBs ?? 0);
    const baseIgtfUsd = num(venta.baseIgtfMonedaBase ?? lote?.baseIgtfUSD ?? 0);
    const montoIgtfUsd = num(venta.montoIgtfMonedaBase ?? lote?.montoIgtfUSD ?? 0);
    const totalAPagarBs = num(venta.totalAPagarMonedaExt) > 0
      ? num(venta.totalAPagarMonedaExt)
      : round2(totalBs + montoIgtfBs);
    const totalAPagarUsd = num(venta.totalAPagarMonedaBase) > 0
      ? num(venta.totalAPagarMonedaBase)
      : round2(totalUsd + montoIgtfUsd);
    const tieneIgtf = !esNota && montoIgtfBs > 0.005;

    const leyendaPagosHtml = esNota
      ? ''
      : construirLeyendaPagos(
        formaPagoTxt,
        pagosLote,
        aplicacionesLote,
        financiadoLoteUSD,
        numeroOrdenCasheaLote,
        cab,
        tasaVal,
        cuentasBancarias,
        tieneIgtf ? totalAPagarBs : totalBs,
        tieneIgtf ? totalAPagarUsd : totalUsd
      );
    const facAfectada = venta.facturaAfectada || cab.facturaAfectada || null;
    const tipoAjusteTexto = formatearTipoAjuste(venta.tipoAjuste);
    const bloqueTrazabilidadHtml = esNota && facAfectada
      ? `<div class="bloque-nota-afectada">
          <div>
            <b>DOCUMENTO AFECTADO (Art. 23 SNAT/2011/0071):</b>
            Factura N° <b>${esc(facAfectada.numeroFactura || '')}</b> &nbsp;|&nbsp;
            N° Control: <b>${esc(facAfectada.numeroControl || 'DIGITAL')}</b> &nbsp;|&nbsp;
            Fecha Emisión: <b>${fmtFecha8(facAfectada.fechaVenta)}</b> &nbsp;|&nbsp;
            Monto Original: <b>${fmtBs(facAfectada.totalMonedaExt)} Bs. (Ref. $ ${fmtUsdEs(facAfectada.totalMonedaBase)})</b>
          </div>
          <div>
            <b>Tipo Ajuste:</b> ${esc(tipoAjusteTexto)}${venta.notaRevertidaNumero ? ` (Revierte NC N° ${esc(venta.notaRevertidaNumero)})` : ''}
            &nbsp;|&nbsp; <b>Motivo:</b> ${esc(venta.motivoAjuste || 'Ajuste fiscal')}
          </div>
        </div>`
      : '';
    const marcaAnulado = venta.isAnulada
      ? `<div class="watermark-anulado">ANULADO${venta.observacionAnulacion ? `<div class="watermark-sub">${esc(venta.observacionAnulacion)}</div>` : ''}</div>`
      : '';

    const tieneTercerosEnHoja = Boolean(
      lote?.contieneTerceros
      || venta.contieneTerceros
      || lineasImprimir.some((x) => x.esCuentaDeTerceros || x.categoriaFiscalClinica === 'HONORARIOS_TERCEROS')
    );
    const rifClienteFmt = cab.cliente?.rif
      ? formatearDocumentoVisual(cab.cliente.rif, cab.cliente.tipoIdentificacion)
      : 'N/A';

    const verboOperacion = esNotaCredito ? 'acreditado' : (esNotaDebito ? 'debitado' : 'facturado');
    const clausulaMoneda = esDifCambiario
      ? `Ajuste cambiario en moneda de curso legal por ${fmtBs(totalBs)} Bs. (Ref. $ 0,00) calculado conforme a variación de tasa oficial BCV a ${fmtTasa4(tasaVal)} Bs./USD, según el Art. 25 de la LIVA, Art. 51 de su Reglamento General, Art. 13 numeral 14 de la Providencia Administrativa N° SNAT/2011/0071 y Convenio Cambiario N° 1.`
      : `Total ${verboOperacion} en moneda de curso legal de ${fmtBs(totalBs)} Bs. (equivalente referencial de $ ${fmtUsdEs(totalUsd)}) calculado a la tasa oficial BCV de ${fmtTasa4(tasaVal)} Bs./USD, conforme al Art. 25 de la LIVA, Art. 51 de su Reglamento General, Art. 13 numeral 14 de la Providencia Administrativa N° SNAT/2011/0071 y Convenio Cambiario N° 1.`;
    const clausulaTerceros = esNota
      ? 'De conformidad con el Art. 10 de la LIVA y Art. 4 de su Reglamento, los honorarios médicos son facturados/ajustados por cuenta de terceros y no forman parte de los ingresos de la clínica.'
      : 'De conformidad con el Art. 10 de la LIVA y Art. 4 de su Reglamento, los honorarios médicos son facturados por cuenta de terceros y no forman parte de los ingresos de la clínica.';

    return `
      <div class="hoja-factura ${!esUltimaHoja ? 'salto-pagina' : ''}">
        ${marcaAnulado}
        <div class="zona-preimpresa-superior">
          ${esFormaLibreFisica ? '' : `<div class="ref-control">N° Control: ${esc(controlTexto || 'DIGITAL')}</div>`}
        </div>

        <div class="cabecera-fiscal">
          <div class="fila-superior">
            <span>${esNota ? `<b style="font-size:12px;letter-spacing:.4px">${tituloDocFiscal} N°:</b> ${esc(venta.numeroFactura || '')}` : `<b>${etiquetaNumeroDoc}</b> ${esc(venta.numeroFactura || '')}`}</span>
            <span><b>Fecha:</b> ${fechaEmision}</span>
          </div>
          ${bloqueTrazabilidadHtml}
          <div><b>Cliente:</b> ${esc(cab.cliente?.nombre || 'CLIENTE EVENTUAL')} &nbsp;|&nbsp; <b>RIF:</b> ${esc(rifClienteFmt)}</div>
          <div><b>Dirección:</b> ${esc(cab.cliente?.direccion || 'Ciudad Bolívar')}${cab.cliente?.telefono ? ' &nbsp;|&nbsp; <b>Tel.:</b> ' + esc(cab.cliente.telefono) : ''}</div>
          ${(cab.paciente || cab.cedulaHistoria || cab.medicoTratanteNombre || cab.cartaAval) ? `<div class="datos-paciente">
            <span><b>Paciente:</b> ${esc(cab.paciente || '-')}</span> &nbsp;|&nbsp;
            <span><b>Cédula / HC:</b> ${esc(cab.cedulaHistoria || '-')}</span> &nbsp;|&nbsp;
            <span><b>Médico Tratante:</b> ${esc(cab.medicoTratanteNombre || '-')}</span>
            ${cab.cartaAval ? ` &nbsp;|&nbsp; <b>Clave / Carta Aval:</b> ${esc(cab.cartaAval)}` : ''}
          </div>` : ''}
        </div>

        <div class="cuerpo-items">
          <table class="tabla-items">
            <thead>
              <tr>
                <th style="text-align:left">Descripción</th>
                <th class="num" style="width:105px">Precio un. Bs.</th>
                <th class="cen" style="width:46px">Cant.</th>
                <th class="num" style="width:88px">Ref. USD</th>
                <th class="num" style="width:112px">Monto Bs.</th>
              </tr>
            </thead>
            <tbody>${cuerpoSecciones}</tbody>
          </table>
        </div>

        <div class="pie-fiscal">
          <table class="cuadro-totales">
            <tr>
              <th>Total Exento Bs.</th>
              <th>SubTotal Bs.</th>
              <th>Base Imp. Bs.</th>
              <th>% IVA</th>
              <th>IVA Bs.</th>
              <th>Ref. Total USD</th>
              <th>Total Bs.</th>
            </tr>
            <tr>
              <td>${fmtBs(exentoBs)} Bs.</td>
              <td>${fmtBs(subTotalBs)} Bs.</td>
              <td>${fmtBs(baseImpBs)} Bs.</td>
              <td>16,0</td>
              <td>${fmtBs(ivaBs)} Bs.</td>
              <td><b>$ ${fmtUsdEs(esDifCambiario ? 0 : totalUsd)}</b></td>
              <td><b>${fmtBs(totalBs)} Bs.</b></td>
            </tr>
          </table>
          ${tieneIgtf ? `<table class="cuadro-totales" style="margin-top:3px">
            <tr>
              <th>Base Imponible IGTF (3%)</th>
              <th>IGTF (3%)</th>
              <th>Ref. Total a Pagar USD</th>
              <th>TOTAL A PAGAR</th>
            </tr>
            <tr>
              <td>${fmtBs(baseIgtfBs)} Bs. (Ref. $ ${fmtUsdEs(baseIgtfUsd)})</td>
              <td>${fmtBs(montoIgtfBs)} Bs. (Ref. $ ${fmtUsdEs(montoIgtfUsd)})</td>
              <td><b>$ ${fmtUsdEs(totalAPagarUsd)}</b></td>
              <td><b>${fmtBs(totalAPagarBs)} Bs.</b></td>
            </tr>
          </table>` : ''}

          <div class="clausulas">
            <div>${clausulaMoneda}</div>
            ${tieneIgtf ? '<div>Pago sujeto al IGTF (3%) según Providencia SNAT/2022/000013, G.O.N 42.339.</div>' : ''}
            ${tieneTercerosEnHoja ? `<div>${clausulaTerceros}</div>` : ''}
            ${leyendaPagosHtml}
          </div>
        </div>
      </div>`;
  }).join('');

  return `
    <!doctype html>
    <html>
      <head>
        <meta charset="utf-8" />
        <title>Factura Fiscal Clínica</title>
        <style>
          @page { size: letter; margin: 0; }
          body { font-family: Arial, "Helvetica Neue", Helvetica, sans-serif; font-size: 10px; line-height: 1.4; color: #111; margin: 0; }
          .hoja-factura { position: relative; height: 279mm; padding: 8mm 12mm 24mm; box-sizing: border-box; display: flex; flex-direction: column; justify-content: flex-start; overflow: hidden; }
          .salto-pagina { page-break-after: always; }
          .watermark-anulado { position: absolute; top: 44%; left: 50%; transform: translate(-50%, -50%) rotate(-32deg); font-size: 72px; font-weight: bold; color: rgba(220, 38, 38, 0.22); border: 6px solid rgba(220, 38, 38, 0.22); padding: 10px 26px; letter-spacing: 6px; text-align: center; pointer-events: none; z-index: 50; }
          .watermark-sub { font-size: 14px; letter-spacing: 0.5px; margin-top: 4px; }
          .zona-preimpresa-superior { height: 35mm; position: relative; }
          .ref-control { position: absolute; right: 0; bottom: 2mm; font-size: 9.5px; color: #444; }
          .cabecera-fiscal { border: 1px solid #000; padding: 6px 9px; font-size: 10.5px; line-height: 1.45; }
          .fila-superior { display: flex; justify-content: space-between; gap: 12px; border-bottom: 1px solid #999; padding-bottom: 5px; margin-bottom: 4px; font-size: 11px; }
          .bloque-nota-afectada { border: 1px solid #333; background: #f8fafc; padding: 4px 6px; margin-bottom: 4px; font-size: 9px; line-height: 1.35; }
          .datos-paciente { border-top: 1px dashed #888; margin-top: 4px; padding-top: 4px; }
          .cuerpo-items { margin-top: 7px; overflow: hidden; }
          table { width: 100%; border-collapse: collapse; }
          th { border-top: 1px solid #000; border-bottom: 1px solid #000; padding: 5px 5px; font-size: 9.5px; line-height: 1.3; }
          td { padding: 2px 4px; vertical-align: top; line-height: 1.25; }
          .tabla-items td { font-size: 9px; }
          .num { text-align: right; font-variant-numeric: tabular-nums; }
          .cen { text-align: center; }
          .sec-titulo td { font-size: 9.5px; font-weight: bold; letter-spacing: .15px; padding-top: 8px; padding-bottom: 4px; border-bottom: 1px solid #ccc; }
          .sec-total td { font-size: 9.5px; font-weight: bold; border-top: 1px solid #888; padding-top: 4px; padding-bottom: 5px; }
          .medico-tag { display: block; margin-top: 1px; font-size: 8px; font-weight: bold; }
          .monto-bs, .referencia-usd { white-space: nowrap; }
          .referencia-usd { color: #555; font-size: 8px; }
          .pie-fiscal { margin-top: 8px; }
          .cuadro-totales th, .cuadro-totales td { border: 1px solid #000; padding: 4px 5px; text-align: right; }
          .cuadro-totales th { background: #f3f4f6; text-align: center; font-size: 8.5px; }
          .cuadro-totales td { font-size: 9.5px; font-variant-numeric: tabular-nums; white-space: nowrap; }
          .clausulas { margin-top: 7px; font-size: 8.5px; line-height: 1.4; }
          .clausulas div + div { margin-top: 2px; }
          .leyenda-pagos { margin-top: 4px; padding-top: 3px; border-top: 1px dotted #999; font-size: 7.5px; line-height: 1.25; color: #333; }
          @media print {
            html, body { width: 216mm; height: 279mm; margin: 0; }
            .hoja-factura { page-break-inside: avoid; }
            .salto-pagina { page-break-after: always; }
          }
        </style>
      </head>
      <body>${htmlHojas}</body>
    </html>`;
};

export const generarHtmlAnexoNoFiscal = (doc) => {
  const tasaVal = num(doc.tasaDeCambio ?? 1);
  const fechaEmision = fmtFecha8(doc.fechaVenta || Date.now());
  const detalles = Array.isArray(doc.detalles) ? doc.detalles : [];
  const resueltos = resolverEfectivoEnLista(detalles);

  const detallesEnriquecidos = resueltos.map((r) => {
    const d = r.raw;
    const cant = num(d.cantidad);
    const pUsd = num(d.precioUnitarioMonedaBase ?? d.precioMonedaBase);
    const pBs = d.precioUnitarioMonedaExt != null ? num(d.precioUnitarioMonedaExt) : round2(pUsd * tasaVal);
    const subUsd = d.subtotalLineaMonedaBase != null ? num(d.subtotalLineaMonedaBase) : round2(pUsd * cant);
    const subBs = d.subtotalLineaMonedaExt != null ? num(d.subtotalLineaMonedaExt) : round2(pBs * cant);
    const codigoProd = String(d.codigoProd || '').trim();
    return {
      ...d,
      ...r,
      codigoProd,
      cantidad: cant,
      unidad: d.nombreUnidad || d.unidad || 'UNIDAD',
      descripcion: descripcionRealDe(d),
      precioUnitarioBs: pBs,
      subtotalUSD: subUsd,
      montoBs: subBs,
      esExento: !r.esGravado
    };
  });

  const titulosPorCat = {
    IMG_LAB: 'Estudios de Imagenología / Laboratorio',
    ATENCION_CLINICA: 'Enfermería, Atención Clínica e Insumos Médico-Quirúrgicos Inherentes',
    MEDICAMENTOS: 'Medicamentos Suministrados en Atención Clínica',
    HOSPEDAJE: 'Hospitalización',
    COMIDA: 'Alimentación y Dietas',
    GRAVADOS_OTROS: 'Otros Bienes y Servicios Gravados'
  };
  const ordenCatAnexo = { IMG_LAB: 1, ATENCION_CLINICA: 2, MEDICAMENTOS: 3, GRAVADOS_OTROS: 4, HOSPEDAJE: 5, COMIDA: 6 };

  const gruposPropiosMap = new Map();
  for (const item of detallesEnriquecidos.filter((d) => !d.esTerceros && d.catFiscal !== 'HONORARIOS_TERCEROS')) {
    const key = `${item.effKey}|${item.esGravado ? 'G' : 'E'}`;
    if (!gruposPropiosMap.has(key)) gruposPropiosMap.set(key, []);
    gruposPropiosMap.get(key).push(item);
  }
  const gruposPropios = Array.from(gruposPropiosMap.values()).sort((a, b) => {
    const oa = ordenCatAnexo[a[0].catFiscal] || 99;
    const ob = ordenCatAnexo[b[0].catFiscal] || 99;
    if (oa !== ob) return oa - ob;
    return Number(a[0].esGravado) - Number(b[0].esGravado);
  });

  let subtotalPropioBs = 0;
  let subtotalPropioUsd = 0;

  const cuerpoEspejoHtml = gruposPropios.map((items) => {
    const ref = items[0];
    const tituloSub = String(ref.effEtiqueta || '').trim()
      || String(ref.effCatNombre || '').trim()
      || titulosPorCat[ref.catFiscal]
      || 'Servicios Clínicos';

    let secBs = 0;
    let secUsd = 0;
    const rows = items.map((d) => {
      secBs = round2(secBs + d.montoBs);
      secUsd = round2(secUsd + d.subtotalUSD);
      const etiquetaItem = d.codigoProd ? `[${d.codigoProd}] ${d.descripcion}` : d.descripcion;
      return `
        <tr>
          <td>${esc(etiquetaItem)}</td>
          <td class="cen">${esc(d.unidad)}</td>
          <td class="cen">${d.cantidad}</td>
          <td class="num">${fmtBs(d.precioUnitarioBs)} Bs.</td>
          <td class="num ref-usd">$ ${fmtUsdEs(d.subtotalUSD)}</td>
          <td class="num">${fmtBs(d.montoBs)} Bs.${d.esExento ? ' (E)' : ''}</td>
        </tr>`;
    }).join('');

    subtotalPropioBs = round2(subtotalPropioBs + secBs);
    subtotalPropioUsd = round2(subtotalPropioUsd + secUsd);

    return `
      <tr class="sec-titulo"><td colspan="6">${esc(tituloSub)}</td></tr>
      ${rows}
      <tr class="sec-total">
        <td colspan="4" class="num">Subtotal ${esc(tituloSub)}:</td>
        <td class="num ref-usd">$ ${fmtUsdEs(secUsd)}</td>
        <td class="num">${fmtBs(secBs)} Bs.</td>
      </tr>`;
  }).join('');

  const honorarios = detallesEnriquecidos.filter((d) => d.esTerceros || d.catFiscal === 'HONORARIOS_TERCEROS');
  let subtotalHonBs = 0;
  let subtotalHonUsd = 0;
  const honorariosRows = honorarios.map((h) => {
    subtotalHonBs = round2(subtotalHonBs + h.montoBs);
    subtotalHonUsd = round2(subtotalHonUsd + h.subtotalUSD);
    const etiquetaHon = h.codigoProd ? `[${h.codigoProd}] ${h.descripcion}` : h.descripcion;
    const medSub = formatearSubtituloMedico(h.descripcion, h.medicoNombre, h.medicoRif, h.medicoEspecialidad);
    return `
      <tr>
        <td>
          ${esc(etiquetaHon)}
          ${medSub ? `<span class="medico-sub">${medSub}</span>` : ''}
        </td>
        <td class="cen">${esc(h.unidad)}</td>
        <td class="cen">${h.cantidad}</td>
        <td class="num">${fmtBs(h.precioUnitarioBs)} Bs.</td>
        <td class="num ref-usd">$ ${fmtUsdEs(h.subtotalUSD)}</td>
        <td class="num">${fmtBs(h.montoBs)} Bs.${h.esExento ? ' (E)' : ''}</td>
      </tr>`;
  }).join('');

  const totalConciliadoBs = round2(subtotalPropioBs + subtotalHonBs);
  const totalConciliadoUsd = round2(subtotalPropioUsd + subtotalHonUsd);

  const marcaAnulado = doc.isAnulada
    ? `<div class="watermark-anulado">ANULADO${doc.observacionAnulacion ? `<div class="watermark-sub">${esc(doc.observacionAnulacion)}</div>` : ''}</div>`
    : '';

  const esDocNc = String(doc.tipoDocumento || '').toUpperCase() === 'NC';
  const esDocNd = String(doc.tipoDocumento || '').toUpperCase() === 'ND';
  const etiquetaAnexoDoc = esDocNc ? 'Nota de Crédito N°' : (esDocNd ? 'Nota de Débito N°' : 'Factura Fiscal N°');

  return `
    <!doctype html>
    <html>
      <head>
        <meta charset="utf-8" />
        <title>Anexo No Fiscal — ${esc(etiquetaAnexoDoc)} ${esc(doc.numeroFactura || '')}</title>
        <style>
          @page { size: letter; margin: 0; }
          body { font-family: Arial, "Helvetica Neue", Helvetica, sans-serif; font-size: 9.5px; line-height: 1.35; color: #111; margin: 0; }
          .pagina-anexo { position: relative; padding: 12mm 14mm; box-sizing: border-box; }
          .watermark-anulado { position: fixed; top: 45%; left: 50%; transform: translate(-50%, -50%) rotate(-32deg); font-size: 76px; font-weight: bold; color: rgba(220, 38, 38, 0.22); border: 6px solid rgba(220, 38, 38, 0.22); padding: 10px 28px; letter-spacing: 6px; text-align: center; pointer-events: none; z-index: 99; }
          .watermark-sub { font-size: 14px; letter-spacing: 0.5px; margin-top: 4px; }
          .banner-nofiscal { border: 2px solid #111; background: #f8fafc; padding: 8px 12px; text-align: center; margin-bottom: 8px; }
          .banner-nofiscal .titulo-principal { font-size: 12px; font-weight: bold; letter-spacing: 0.5px; color: #b91c1c; }
          .banner-nofiscal .subtitulo { font-size: 10.5px; font-weight: bold; margin-top: 2px; color: #111; }
          .bloque-vinculo { border: 1px solid #334155; padding: 7px 10px; margin-bottom: 10px; font-size: 9.5px; line-height: 1.45; background: #fff; }
          .bloque-vinculo .fila-vinculo { display: flex; justify-content: space-between; gap: 10px; flex-wrap: wrap; border-bottom: 1px dashed #94a3b8; padding-bottom: 4px; margin-bottom: 4px; }
          table { width: 100%; border-collapse: collapse; margin-bottom: 10px; }
          th { background: #e2e8f0; border-top: 1px solid #111; border-bottom: 1px solid #111; padding: 5px; font-size: 9px; text-align: left; }
          td { padding: 3px 5px; border-bottom: 1px solid #e5e7eb; vertical-align: top; }
          .num { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
          .cen { text-align: center; }
          .ref-usd { color: #475569; font-size: 8.5px; }
          .sec-titulo td { background: #f1f5f9; font-weight: bold; font-size: 9.5px; padding-top: 7px; padding-bottom: 4px; border-top: 1px solid #94a3b8; border-bottom: 1px solid #94a3b8; }
          .sec-total td { font-weight: bold; border-top: 1px solid #64748b; border-bottom: 1.5px solid #111; background: #fafafa; }
          .bloque-conciliacion { border: 1px solid #475569; padding: 7px 10px; margin-top: 8px; }
          .bloque-conciliacion .titulo-conc { font-weight: bold; font-size: 9.5px; margin-bottom: 5px; color: #1e293b; text-transform: uppercase; }
          .medico-sub { display: block; font-size: 8px; color: #334155; font-weight: bold; }
          .resumen-conc { display: flex; justify-content: flex-end; gap: 20px; font-size: 10px; font-weight: bold; padding-top: 5px; border-top: 1px solid #111; }
          .pie-firmas { margin-top: 22px; display: grid; grid-template-columns: 1fr 1fr; gap: 36px; text-align: center; font-size: 9px; }
          .linea-firma { border-top: 1px solid #111; padding-top: 4px; margin-top: 24px; font-weight: bold; }
          .aviso-archivo { margin-top: 12px; font-size: 8px; color: #475569; text-align: center; border-top: 1px dotted #94a3b8; padding-top: 5px; }
        </style>
      </head>
      <body>
        <div class="pagina-anexo">
          ${marcaAnulado}
          <div class="banner-nofiscal">
            <div class="titulo-principal">DOCUMENTO NO FISCAL — SIN VALOR TRIBUTARIO</div>
            <div class="subtitulo">Relación Detallada de Servicios, Medicamentos e Insumos Consumidos en Atención Clínica</div>
          </div>

          <div class="bloque-vinculo">
            <div class="fila-vinculo">
              <span><b>Anexo a ${esc(etiquetaAnexoDoc)}:</b> ${esc(doc.numeroFactura || '')}</span>
              <span><b>N° Control Preimpreso:</b> ${esc(doc.numeroControl || 'DIGITAL')}</span>
              <span><b>Fecha:</b> ${fechaEmision}</span>
            </div>
            ${doc.facturaAfectada ? `<div><b>Factura Afectada N°:</b> ${esc(doc.facturaAfectada.numeroFactura)} &nbsp;|&nbsp; <b>Control Origen:</b> ${esc(doc.facturaAfectada.numeroControl || 'DIGITAL')} &nbsp;|&nbsp; <b>Motivo:</b> ${esc(doc.motivoAjuste || '')}</div>` : ''}
            <div>
              <b>Paciente:</b> ${esc(doc.paciente || '-')} &nbsp;|&nbsp;
              <b>Cédula / HC:</b> ${esc(doc.cedulaHistoria || '-')} &nbsp;|&nbsp;
              <b>Médico Tratante:</b> ${esc(doc.medicoTratanteNombre || '-')}
            </div>
            <div>
              <b>Cliente / Responsable:</b> ${esc(doc.cliente?.nombre || 'CLIENTE EVENTUAL')} (${esc(doc.cliente?.rif ? formatearDocumentoVisual(doc.cliente.rif, doc.cliente.tipoIdentificacion) : 'N/A')}) &nbsp;|&nbsp;
              <b>Tasa BCV:</b> ${fmtTasa4(tasaVal)} Bs./USD
            </div>
          </div>

          ${cuerpoEspejoHtml ? `
          <table>
            <thead>
              <tr>
                <th>Descripción Detallada</th>
                <th class="cen" style="width:76px">Unidad</th>
                <th class="cen" style="width:45px">Cant.</th>
                <th class="num" style="width:92px">Precio un. Bs.</th>
                <th class="num" style="width:74px">Ref. USD</th>
                <th class="num" style="width:98px">Monto Bs.</th>
              </tr>
            </thead>
            <tbody>${cuerpoEspejoHtml}</tbody>
          </table>` : ''}

          ${honorarios.length > 0 ? `
          <div class="bloque-conciliacion">
            <div class="titulo-conc">REFERENCIA DE CONCILIACIÓN CON FACTURA FISCAL (HONORARIOS POR CUENTA DE TERCEROS)</div>
            <table>
              <thead>
                <tr>
                  <th>Concepto / Médico Beneficiario</th>
                  <th class="cen" style="width:76px">Unidad</th>
                  <th class="cen" style="width:45px">Cant.</th>
                  <th class="num" style="width:92px">Precio un. Bs.</th>
                  <th class="num" style="width:74px">Ref. USD</th>
                  <th class="num" style="width:98px">Monto Bs.</th>
                </tr>
              </thead>
              <tbody>
                ${honorariosRows}
                <tr class="sec-total">
                  <td colspan="4" class="num">Subtotal Honorarios por Cuenta de Terceros:</td>
                  <td class="num ref-usd">$ ${fmtUsdEs(subtotalHonUsd)}</td>
                  <td class="num">${fmtBs(subtotalHonBs)} Bs.</td>
                </tr>
              </tbody>
            </table>
          </div>` : ''}

          <div class="resumen-conc">
            <span>Total Base Conciliada Bs.: ${fmtBs(totalConciliadoBs)} Bs.</span>
            <span>Ref. Total Conciliada USD: $ ${fmtUsdEs(totalConciliadoUsd)}</span>
          </div>

          <div class="pie-firmas">
            <div><div class="linea-firma">Validado por Paciente / Representante</div></div>
            <div><div class="linea-firma">Caja / Facturación Clínica</div></div>
          </div>

          <div class="aviso-archivo">
            Documento de control administrativo y auditoría clínica. Archivar conjuntamente con la orden médica y el soporte de historia clínica. No sustituye documento fiscal alguno.
          </div>
        </div>
      </body>
    </html>`;
};

export const imprimirFacturaClinica = (listaEmitidas, cab, cuentasBancarias = [], categoriaDeFn = null) => {
  const html = generarHtmlFacturaFiscalClinica(listaEmitidas, cab, cuentasBancarias, categoriaDeFn);
  imprimirHtmlEnIframe(html);
};

export const imprimirAnexoNoFiscal = (documento) => {
  const html = generarHtmlAnexoNoFiscal(documento);
  imprimirHtmlEnIframe(html);
};

export const obtenerYImprimirDocumentoClinico = async ({ API_URL, headers, empresaId, ventaId, tipo = 'factura', forzarResumen = false }) => {
  if (!ventaId) {
    alert('No se encontró el ID de la factura para imprimir.');
    return null;
  }
  const res = await fetch(`${API_URL}/Ventas/${ventaId}/documento-clinico?empresaId=${empresaId}&forzarResumen=${forzarResumen ? 'true' : 'false'}`, {
    headers: typeof headers === 'function' ? headers() : headers
  });
  if (!res.ok) {
    const txt = await res.text();
    throw new Error(txt || `Error HTTP ${res.status} al cargar el documento clínico.`);
  }
  const doc = await res.json();
  if (tipo === 'anexo') {
    imprimirAnexoNoFiscal(doc);
    return doc;
  }

  if (String(doc.formatoEmision || '').toUpperCase() === 'DIGITAL') {
    if (String(doc.estadoTimbradoDigital || '').toUpperCase() !== 'TIMBRADO') {
      throw new Error(
        `Este documento digital está en estado ${doc.estadoTimbradoDigital || 'PENDIENTE'}${doc.mensajeTimbradoDigital ? `: ${doc.mensajeTimbradoDigital}` : '. Use "Reintentar Timbrado" para obtener el PDF oficial.'}`
      );
    }
    await abrirPdfDigitalOficial({ API_URL, headers, empresaId, ventaId });
    return doc;
  }

  const cab = {
    cliente: doc.cliente,
    paciente: doc.paciente,
    cedulaHistoria: doc.cedulaHistoria,
    medicoTratanteNombre: doc.medicoTratanteNombre,
    cartaAval: doc.numeroCartaAval,
    tasaDeCambio: doc.tasaDeCambio,
    esCredito: doc.esCredito,
    esMixto: doc.esVentaMixta,
    esCashea: doc.esVentaCashea,
    financiadorTipo: doc.financiadorTipo,
    numeroOrdenCashea: doc.numeroOrdenCashea,
    formatoEmision: doc.formatoEmision || null,
    emisionResumida: Boolean(doc.emisionResumidaClinica),
    facturaAfectada: doc.facturaAfectada || null
  };
  const lote = {
    items: doc.detalles || [],
    totalBase: doc.totalMonedaBase,
    totalExt: doc.totalMonedaExt,
    ivaExt: doc.ivaMonedaExt
  };
  imprimirFacturaClinica([{
    venta: doc,
    lote,
    controlAsignado: doc.numeroControl,
    pagosLote: doc.pagos || [],
    aplicacionesLote: doc.aplicacionesAnticipo || [],
    financiadoLoteUSD: doc.esCredito ? doc.totalMonedaBase : doc.montoFinanciadoCasheaUSD,
    numeroOrdenCasheaLote: doc.numeroOrdenCashea
  }], cab, []);
  return doc;
};
