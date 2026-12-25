import JsBarcode from 'jsbarcode';
import { jsPDF } from 'jspdf';

export const FORMATO_ETIQUETA_OPCIONES = {
  CARTA_HABLADORES_2X4: {
    key: 'CARTA_HABLADORES_2X4',
    label: 'Carta — Habladores 2×4 (8/hoja · ideal 2–3 precios)',
    cols: 2,
    rows: 4,
    pageWidthMm: 215.9,
    pageHeightMm: 279.4,
    marginMm: 7,
    gapMm: 3,
    termica: false,
    compacta: false
  },
  CARTA_HABLADORES_2X5: {
    key: 'CARTA_HABLADORES_2X5',
    label: 'Carta — Habladores 2×5 (10/hoja)',
    cols: 2,
    rows: 5,
    pageWidthMm: 215.9,
    pageHeightMm: 279.4,
    marginMm: 7,
    gapMm: 3,
    termica: false,
    compacta: false
  },
  CARTA_ETIQUETAS_3X8: {
    key: 'CARTA_ETIQUETAS_3X8',
    label: 'Carta — Etiquetas 3×8 (24/hoja · ideal 1 precio)',
    cols: 3,
    rows: 8,
    pageWidthMm: 215.9,
    pageHeightMm: 279.4,
    marginMm: 6,
    gapMm: 2.5,
    termica: false,
    compacta: true
  },
  CARTA_ETIQUETAS_3X10: {
    key: 'CARTA_ETIQUETAS_3X10',
    label: 'Carta — Etiquetas 3×10 (30/hoja · adhesivas)',
    cols: 3,
    rows: 10,
    pageWidthMm: 215.9,
    pageHeightMm: 279.4,
    marginMm: 6,
    gapMm: 2,
    termica: false,
    compacta: true
  },
  TERMICA_50X25: {
    key: 'TERMICA_50X25',
    label: 'Etiquetadora Térmica 50×25 mm (usa Desc. Corta)',
    cols: 1,
    rows: 1,
    pageWidthMm: 50,
    pageHeightMm: 25,
    marginMm: 1.5,
    gapMm: 0,
    termica: true,
    compacta: true
  },
  TERMICA_80MM: {
    key: 'TERMICA_80MM',
    label: 'Rollo Térmico 80 mm continuo (hablador de caja)',
    cols: 1,
    rows: 1,
    pageWidthMm: 80,
    pageHeightMm: 0,
    marginMm: 2,
    gapMm: 3,
    termica: true,
    compacta: false
  }
};

export const DEFAULT_CONFIG_ETIQUETAS = {
  modoPrecio: 'VARIOS_PRECIOS', // 'UN_PRECIO' | 'VARIOS_PRECIOS'
  precioUnico: 'P1',            // 'P1' | 'P2' | 'P3'
  listasActivas: { P1: true, P2: true, P3: false },
  aliasListas: { P1: 'Detal', P2: 'Lista 2', P3: 'Mayor' },
  mostrarPreciosEnCero: false,
  incluirIva: true,             // true = Precio Final c/IVA | false = Base sin IVA
  moneda: 'BS_Y_USD',           // 'BS_Y_USD' | 'SOLO_BS' | 'SOLO_USD'
  presentaciones: 'PRINCIPAL',  // 'PRINCIPAL' | 'TODAS'
  formato: 'CARTA_HABLADORES_2X4',
  mostrarEmpresa: true,
  mostrarCodigoBarras: true,
  mostrarTasaYFecha: true,
  omitirSinPrecio: true
};

const round2 = (v) => Math.round((Number(v) || 0) * 100) / 100;

export const fmtVe = (v, dec = 2) =>
  Number(v ?? 0).toLocaleString('es-VE', {
    minimumFractionDigits: dec,
    maximumFractionDigits: dec
  });

const escHtml = (s) =>
  String(s ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

export const extraerLista = (v) => (Array.isArray(v) ? v : (v?.$values || []));

export function calcularPreciosEtiqueta(producto, unidad, configRaw, tasaCambioRaw) {
  const cfg = { ...DEFAULT_CONFIG_ETIQUETAS, ...(configRaw || {}) };
  const tasa = Math.max(0, Number(tasaCambioRaw) || 0);
  const pctIva = Number(producto?.tasaIVA?.porcentaje ?? producto?.porcentajeIva ?? 0);
  const factorIva = cfg.incluirIva && pctIva > 0 ? (1 + pctIva / 100) : 1;
  const etiquetaFiscal = pctIva > 0 ? (cfg.incluirIva ? 'IVA incl.' : `+ IVA ${pctIva}%`) : 'Exento';

  const bases = {
    P1: round2(unidad?.precioMonedaBase ?? unidad?.precio1 ?? 0),
    P2: round2(unidad?.precio2MonedaBase ?? unidad?.precio2 ?? 0),
    P3: round2(unidad?.precio3MonedaBase ?? unidad?.precio3 ?? 0)
  };
  const alias = {
    P1: String(cfg.aliasListas?.P1 || 'Detal').trim() || 'P1',
    P2: String(cfg.aliasListas?.P2 || 'Lista 2').trim() || 'P2',
    P3: String(cfg.aliasListas?.P3 || 'Mayor').trim() || 'P3'
  };

  const keysObjetivo = cfg.modoPrecio === 'UN_PRECIO'
    ? [cfg.precioUnico || 'P1']
    : ['P1', 'P2', 'P3'].filter((k) => Boolean(cfg.listasActivas?.[k]));

  const precios = [];
  keysObjetivo.forEach((k) => {
    const usdBase = bases[k] ?? 0;
    if (usdBase <= 0 && !cfg.mostrarPreciosEnCero) return;
    const usdMostrar = round2(usdBase * factorIva);
    const bsMostrar = round2(usdMostrar * tasa);
    precios.push({
      key: k,
      alias: alias[k],
      usdBase,
      usdMostrar,
      bsMostrar
    });
  });

  const tieneAlgunPrecioPositivo = precios.some((p) => p.usdBase > 0);
  return { precios, etiquetaFiscal, pctIva, tieneAlgunPrecioPositivo };
}

export function expandirItemsEtiquetas(itemsConfigurados = [], configRaw = {}, tasaCambioRaw = 0) {
  const cfg = { ...DEFAULT_CONFIG_ETIQUETAS, ...(configRaw || {}) };
  const fmtInfo = FORMATO_ETIQUETA_OPCIONES[cfg.formato] || FORMATO_ETIQUETA_OPCIONES.CARTA_HABLADORES_2X4;
  const etiquetas = [];

  (itemsConfigurados || []).forEach((entrada) => {
    const producto = entrada?.producto || entrada;
    if (!producto?.codigoProd) return;

    const unidadesRaw = extraerLista(producto.unidadesDeVenta);
    const unidades = unidadesRaw.length > 0
      ? (cfg.presentaciones === 'TODAS' ? unidadesRaw : [unidadesRaw[0]])
      : [{
          idProductoUnidad: 0,
          nombreUnidad: 'UNIDAD',
          cantidadEquivalente: 1,
          codigoBarras: producto.codigoBarras || '',
          precioMonedaBase: 0,
          precio2MonedaBase: 0,
          precio3MonedaBase: 0
        }];

    const copias = Math.max(1, Math.min(500, Math.round(Number(entrada?.copias) || 1)));

    unidades.forEach((u) => {
      const calc = calcularPreciosEtiqueta(producto, u, cfg, tasaCambioRaw);
      if (cfg.omitirSinPrecio && !calc.tieneAlgunPrecioPositivo) return;
      if (calc.precios.length === 0) return;

      const valorBarras = String(u.codigoBarras || u.CodigoBarras || producto.codigoBarras || producto.codigoProd || '').trim();
      const tituloPrincipal = fmtInfo.key === 'TERMICA_50X25'
        ? (String(producto.descripcionCorta || '').trim() || producto.descripcion || producto.codigoProd)
        : (producto.descripcion || producto.codigoProd);

      const baseEtiqueta = {
        codigoProd: producto.codigoProd,
        tituloPrincipal,
        descripcion: producto.descripcion || producto.codigoProd,
        descripcionCorta: String(producto.descripcionCorta || '').trim() || null,
        categoriaNombre: producto.categoria?.nombre || '',
        nombreUnidad: u.nombreUnidad || 'UNIDAD',
        cantidadEquivalente: Number(u.cantidadEquivalente || 1),
        valorBarras,
        precios: calc.precios,
        etiquetaFiscal: calc.etiquetaFiscal,
        pctIva: calc.pctIva
      };

      for (let c = 0; c < copias; c += 1) {
        etiquetas.push(baseEtiqueta);
      }
    });
  });

  return etiquetas;
}

export function generarSvgCodigoBarras(valor, { height = 24, fontSize = 9, width = 1.25 } = {}) {
  const texto = String(valor || '').trim();
  if (!texto) return '';
  try {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    JsBarcode(svg, texto, {
      format: 'CODE128',
      displayValue: true,
      height,
      width,
      fontSize,
      margin: 1,
      background: '#ffffff',
      lineColor: '#000000'
    });
    svg.style.maxWidth = '100%';
    svg.style.height = 'auto';
    return svg.outerHTML;
  } catch {
    return `<div style="font-family:monospace;font-size:${fontSize}px;letter-spacing:1px;border-top:1px dotted #94a3b8;padding-top:2px;text-align:center;">${escHtml(texto)}</div>`;
  }
}

function generarPngCodigoBarras(valor, { height = 34, fontSize = 11, width = 1.6 } = {}) {
  const texto = String(valor || '').trim();
  if (!texto) return null;
  try {
    const canvas = document.createElement('canvas');
    JsBarcode(canvas, texto, {
      format: 'CODE128',
      displayValue: true,
      height,
      width,
      fontSize,
      margin: 2,
      background: '#ffffff',
      lineColor: '#000000'
    });
    return {
      dataUrl: canvas.toDataURL('image/png'),
      pxW: canvas.width || 180,
      pxH: canvas.height || 48
    };
  } catch {
    return null;
  }
}

export function formatearTextoMoneda(p, moneda) {
  if (moneda === 'SOLO_REF') return { principal: `Ref. $ ${fmtVe(p.usdMostrar)}`, secundario: '' };
  if (moneda === 'SOLO_USD') return { principal: `$ ${fmtVe(p.usdMostrar)}`, secundario: '' };
  if (moneda === 'SOLO_BS') return { principal: `Bs. ${fmtVe(p.bsMostrar)}`, secundario: '' };
  return { principal: `Bs. ${fmtVe(p.bsMostrar)}`, secundario: `Ref. $ ${fmtVe(p.usdMostrar)}` };
}

export function construirPieEtiqueta(etiquetaFiscal, cfg, tasa, fechaCorta) {
  const partes = [etiquetaFiscal];
  if (cfg.moneda === 'SOLO_REF') {
    partes.push('Moneda de Referencia');
    if (cfg.mostrarTasaYFecha) partes.push(fechaCorta);
    return partes.join(' · ');
  }
  if (cfg.mostrarTasaYFecha) {
    partes.push(`BCV ${fmtVe(tasa, 2)}`);
    partes.push(fechaCorta);
  }
  return partes.join(' · ');
}

function renderizarTarjetaHtml(et, cfg, fmtInfo, { razonEmpresa, tasa, fechaCorta }) {
  const esMulti = et.precios.length > 1;
  const esMini = fmtInfo.key === 'TERMICA_50X25';
  const esMedia = fmtInfo.cols === 3;

  const tituloFont = esMini ? '9px' : (esMedia ? '10px' : '12px');
  const subInfo = `${et.codigoProd} · ${et.nombreUnidad}${Number(et.cantidadEquivalente) > 1 ? ` x${et.cantidadEquivalente}` : ''}`;

  let bloquePreciosHtml = '';
  if (!esMulti) {
    const p = et.precios[0];
    const m = formatearTextoMoneda(p, cfg.moneda);
    const bigFont = esMini ? '13px' : (esMedia ? '15px' : '22px');
    const secFont = esMini ? '8.5px' : (esMedia ? '9.5px' : '12px');
    bloquePreciosHtml = `
      <div style="text-align:center;margin:${esMini ? '2px 0' : '4px 0'};">
        ${cfg.modoPrecio === 'VARIOS_PRECIOS' ? `<div style="font-size:${esMini ? '7.5px' : '9px'};color:#475569;text-transform:uppercase;font-weight:bold;">${escHtml(p.alias)}</div>` : ''}
        <div style="font-size:${bigFont};font-weight:900;color:#000;line-height:1.1;">${escHtml(m.principal)}</div>
        ${m.secundario ? `<div style="font-size:${secFont};font-weight:700;color:#1e293b;margin-top:1px;">${escHtml(m.secundario)}</div>` : ''}
      </div>
    `;
  } else {
    const rowFont = esMini ? '8px' : (esMedia ? '9px' : '11.5px');
    const filas = et.precios.map((p) => {
      const m = formatearTextoMoneda(p, cfg.moneda);
      return `
        <tr>
          <td style="font-weight:bold;color:#1e293b;padding:1.5px 2px;font-size:${rowFont};white-space:nowrap;">${escHtml(p.alias)}</td>
          <td style="text-align:right;font-weight:900;color:#000;padding:1.5px 2px;font-size:${rowFont};white-space:nowrap;">${escHtml(m.principal)}</td>
          ${m.secundario ? `<td style="text-align:right;color:#334155;padding:1.5px 0 1.5px 4px;font-size:${esMini ? '7.5px' : '9.5px'};white-space:nowrap;">${escHtml(m.secundario)}</td>` : ''}
        </tr>
      `;
    }).join('');
    bloquePreciosHtml = `<table style="width:100%;border-collapse:collapse;margin:3px 0;"><tbody>${filas}</tbody></table>`;
  }

  const barcodeHtml = cfg.mostrarCodigoBarras && et.valorBarras
    ? `<div style="text-align:center;margin-top:${esMini ? '1px' : '4px'};line-height:1;">
        ${generarSvgCodigoBarras(et.valorBarras, {
          height: esMini ? 15 : (esMedia ? 18 : 26),
          fontSize: esMini ? 7 : (esMedia ? 8 : 9),
          width: esMini ? 1.0 : 1.25
        })}
      </div>`
    : '';

  const pieTexto = construirPieEtiqueta(et.etiquetaFiscal, cfg, tasa, fechaCorta);

  return `
    <div class="label-card">
      <div>
        ${cfg.mostrarEmpresa && razonEmpresa && !esMini ? `<div style="font-size:8px;font-weight:bold;color:#475569;text-transform:uppercase;letter-spacing:.3px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${escHtml(razonEmpresa)}</div>` : ''}
        <div style="font-size:${tituloFont};font-weight:800;color:#000;line-height:1.15;max-height:${esMini ? '20px' : '32px'};overflow:hidden;">${escHtml(et.tituloPrincipal)}</div>
        <div style="font-size:${esMini ? '7px' : '8px'};color:#475569;margin-top:1px;">${escHtml(subInfo)}</div>
      </div>
      ${bloquePreciosHtml}
      <div>
        ${barcodeHtml}
        <div style="display:flex;justify-content:space-between;font-size:${esMini ? '6.5px' : '7.5px'};color:#475569;border-top:1px dotted #cbd5e1;padding-top:2px;margin-top:2px;">
          <span>${escHtml(pieTexto)}</span>
        </div>
      </div>
    </div>
  `;
}

export function imprimirEtiquetasProductos(itemsConfigurados, configRaw, { empresa, tasaCambio } = {}) {
  const cfg = { ...DEFAULT_CONFIG_ETIQUETAS, ...(configRaw || {}) };
  const fmtInfo = FORMATO_ETIQUETA_OPCIONES[cfg.formato] || FORMATO_ETIQUETA_OPCIONES.CARTA_HABLADORES_2X4;
  const tasa = Number(tasaCambio) || 0;
  const etiquetas = expandirItemsEtiquetas(itemsConfigurados, cfg, tasa);

  if (etiquetas.length === 0) {
    throw new Error('No hay etiquetas válidas para imprimir con las opciones seleccionadas.');
  }

  const razonEmpresa = String(empresa?.razonSocial || empresa?.nombre || '').slice(0, 42);
  const fechaCorta = new Date().toLocaleDateString('es-VE');

  let contenidoHtml = '';
  let pageCss = '';

  if (fmtInfo.key === 'TERMICA_50X25') {
    pageCss = `@page { size: 50mm 25mm; margin: 1.2mm; }`;
    contenidoHtml = etiquetas.map((et, idx) => `
      <div style="width:47.6mm;height:22.6mm;display:flex;flex-direction:column;justify-content:space-between;${idx < etiquetas.length - 1 ? 'page-break-after:always;' : ''}">
        ${renderizarTarjetaHtml(et, cfg, fmtInfo, { razonEmpresa, tasa, fechaCorta })}
      </div>
    `).join('');
  } else if (fmtInfo.key === 'TERMICA_80MM') {
    pageCss = `@page { size: 80mm auto; margin: 2mm; }`;
    contenidoHtml = `
      <div style="width:76mm;margin:0 auto;display:flex;flex-direction:column;gap:4mm;">
        ${etiquetas.map((et) => `
          <div style="border:1px solid #000;padding:3mm;border-radius:2px;">
            ${renderizarTarjetaHtml(et, cfg, fmtInfo, { razonEmpresa, tasa, fechaCorta })}
          </div>
        `).join('')}
      </div>
    `;
  } else {
    const porHoja = fmtInfo.cols * fmtInfo.rows;
    const anchoUtilMm = fmtInfo.pageWidthMm - (fmtInfo.marginMm * 2);
    const altoUtilMm = fmtInfo.pageHeightMm - (fmtInfo.marginMm * 2);
    const cardHeightMm = ((altoUtilMm - ((fmtInfo.rows - 1) * fmtInfo.gapMm)) / fmtInfo.rows).toFixed(2);
    pageCss = `@page { size: letter; margin: ${fmtInfo.marginMm}mm; }`;

    const paginas = [];
    for (let i = 0; i < etiquetas.length; i += porHoja) {
      paginas.push(etiquetas.slice(i, i + porHoja));
    }

    contenidoHtml = paginas.map((grupo, idxPag) => `
      <div class="sheet-grid" style="
        width:${anchoUtilMm}mm;
        display:grid;
        grid-template-columns:repeat(${fmtInfo.cols}, 1fr);
        gap:${fmtInfo.gapMm}mm;
        ${idxPag < paginas.length - 1 ? 'page-break-after:always;' : ''}
      ">
        ${grupo.map((et) => `
          <div class="cell-wrap" style="height:${cardHeightMm}mm;">
            ${renderizarTarjetaHtml(et, cfg, fmtInfo, { razonEmpresa, tasa, fechaCorta })}
          </div>
        `).join('')}
      </div>
    `).join('');
  }

  const html = `<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <title>Etiquetas de Productos (${etiquetas.length})</title>
  <style>
    ${pageCss}
    * { box-sizing: border-box; }
    body {
      margin: 0;
      padding: 0;
      font-family: 'Segoe UI', Arial, sans-serif;
      color: #000;
      background: #fff;
    }
    .cell-wrap .label-card {
      width: 100%;
      height: 100%;
      border: 1px dashed #64748b;
      border-radius: 4px;
      padding: ${fmtInfo.cols === 3 ? '2mm 2.5mm' : '3mm 3.5mm'};
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      overflow: hidden;
    }
    .label-card {
      width: 100%;
      height: 100%;
      display: flex;
      flex-direction: column;
      justify-content: space-between;
    }
  </style>
</head>
<body>${contenidoHtml}</body>
</html>`;

  const iframe = document.createElement('iframe');
  iframe.style.position = 'fixed';
  iframe.style.right = '0';
  iframe.style.bottom = '0';
  iframe.style.width = '0';
  iframe.style.height = '0';
  iframe.style.border = '0';
  document.body.appendChild(iframe);

  const doc = iframe.contentDocument || iframe.contentWindow?.document;
  if (!doc) {
    iframe.remove();
    return 0;
  }
  doc.open();
  doc.write(html);
  doc.close();

  const limpiar = () => setTimeout(() => iframe.remove(), 1200);
  try {
    iframe.contentWindow?.focus();
    iframe.contentWindow?.print();
  } finally {
    limpiar();
  }
  return etiquetas.length;
}

export function descargarPdfEtiquetasProductos(itemsConfigurados, configRaw, { empresa, tasaCambio } = {}) {
  const cfg = { ...DEFAULT_CONFIG_ETIQUETAS, ...(configRaw || {}) };
  const fmtInfo = FORMATO_ETIQUETA_OPCIONES[cfg.formato] || FORMATO_ETIQUETA_OPCIONES.CARTA_HABLADORES_2X4;
  const tasa = Number(tasaCambio) || 0;
  const etiquetas = expandirItemsEtiquetas(itemsConfigurados, cfg, tasa);

  if (etiquetas.length === 0) {
    throw new Error('No hay etiquetas válidas para exportar con las opciones seleccionadas.');
  }

  const esTermica50 = fmtInfo.key === 'TERMICA_50X25';
  const esRoll80 = fmtInfo.key === 'TERMICA_80MM';
  const pageW = esTermica50 ? 50 : (esRoll80 ? 80 : fmtInfo.pageWidthMm);
  const pageH = esTermica50 ? 25 : (esRoll80 ? 48 : fmtInfo.pageHeightMm);

  const doc = new jsPDF({
    orientation: pageW > pageH ? 'landscape' : 'portrait',
    unit: 'mm',
    format: [pageW, pageH]
  });

  const razonEmpresa = String(empresa?.razonSocial || empresa?.nombre || '').slice(0, 40);
  const fechaCorta = new Date().toLocaleDateString('es-VE');
  const cols = fmtInfo.cols;
  const rows = fmtInfo.rows;
  const porHoja = cols * rows;
  const m = fmtInfo.marginMm;
  const g = fmtInfo.gapMm;
  const cardW = (pageW - (m * 2) - ((cols - 1) * g)) / cols;
  const cardH = (pageH - (m * 2) - ((rows - 1) * g)) / rows;

  etiquetas.forEach((et, idx) => {
    const posEnPagina = esTermica50 || esRoll80 ? 0 : (idx % porHoja);
    if (idx > 0 && posEnPagina === 0) {
      doc.addPage([pageW, pageH], pageW > pageH ? 'landscape' : 'portrait');
    }

    const col = esTermica50 || esRoll80 ? 0 : (posEnPagina % cols);
    const row = esTermica50 || esRoll80 ? 0 : Math.floor(posEnPagina / cols);
    const x = m + (col * (cardW + g));
    const y = m + (row * (cardH + g));

    if (!esTermica50) {
      doc.setDrawColor(130);
      doc.setLineDashPattern([1, 1], 0);
      doc.rect(x, y, cardW, cardH);
      doc.setLineDashPattern([], 0);
    }

    const pad = esTermica50 ? 1.5 : 2.5;
    let curY = y + pad + 2.5;

    if (cfg.mostrarEmpresa && razonEmpresa && !esTermica50) {
      doc.setFont('helvetica', 'bold');
      doc.setFontSize(6.5);
      doc.setTextColor(90);
      doc.text(razonEmpresa, x + pad, curY, { maxWidth: cardW - (pad * 2) });
      curY += 3;
    }

    doc.setFont('helvetica', 'bold');
    doc.setTextColor(0);
    doc.setFontSize(esTermica50 ? 7 : (cols === 3 ? 7.5 : 9));
    const linesDesc = doc.splitTextToSize(et.tituloPrincipal, cardW - (pad * 2)).slice(0, 2);
    doc.text(linesDesc, x + pad, curY);
    curY += (linesDesc.length * (esTermica50 ? 2.6 : 3.4));

    doc.setFont('helvetica', 'normal');
    doc.setFontSize(esTermica50 ? 5.5 : 6.5);
    doc.setTextColor(80);
    doc.text(`${et.codigoProd} · ${et.nombreUnidad}`, x + pad, curY);
    curY += esTermica50 ? 2.5 : 3.5;

    doc.setTextColor(0);
    if (et.precios.length === 1) {
      const p = et.precios[0];
      const mt = formatearTextoMoneda(p, cfg.moneda);
      doc.setFont('helvetica', 'bold');
      doc.setFontSize(esTermica50 ? 10 : (cols === 3 ? 11.5 : 15));
      doc.text(mt.principal, x + (cardW / 2), curY + 2, { align: 'center' });
      curY += esTermica50 ? 4.2 : 5.5;
      if (mt.secundario) {
        doc.setFontSize(esTermica50 ? 6.5 : 8);
        doc.text(mt.secundario, x + (cardW / 2), curY + 1, { align: 'center' });
        curY += 3.5;
      }
    } else {
      const fontP = esTermica50 ? 6 : (cols === 3 ? 6.8 : 8.5);
      et.precios.forEach((p) => {
        const mt = formatearTextoMoneda(p, cfg.moneda);
        doc.setFont('helvetica', 'bold');
        doc.setFontSize(fontP);
        doc.text(p.alias, x + pad, curY + 1);
        const txtRight = mt.secundario ? `${mt.principal} (${mt.secundario})` : mt.principal;
        doc.text(txtRight, x + cardW - pad, curY + 1, { align: 'right' });
        curY += esTermica50 ? 2.8 : 4;
      });
    }

    const pieY = y + cardH - (esTermica50 ? 1.2 : 2);
    if (cfg.mostrarCodigoBarras && et.valorBarras) {
      const bc = generarPngCodigoBarras(et.valorBarras, {
        height: esTermica50 ? 16 : 26,
        fontSize: 9,
        width: 1.4
      });
      if (bc) {
        const bcMaxH = esTermica50 ? 5.5 : (cols === 3 ? 7 : 9);
        const ratio = bc.pxW / Math.max(1, bc.pxH);
        const drawW = Math.min(cardW - (pad * 2), bcMaxH * ratio);
        const drawX = x + ((cardW - drawW) / 2);
        const drawY = Math.max(curY, pieY - bcMaxH - 2.6);
        doc.addImage(bc.dataUrl, 'PNG', drawX, drawY, drawW, bcMaxH);
      } else {
        doc.setFont('courier', 'normal');
        doc.setFontSize(6.5);
        doc.text(et.valorBarras, x + (cardW / 2), pieY - 3, { align: 'center' });
      }
    }

    doc.setFont('helvetica', 'normal');
    doc.setFontSize(esTermica50 ? 5 : 6);
    doc.setTextColor(90);
    const pie = construirPieEtiqueta(et.etiquetaFiscal, cfg, tasa, fechaCorta);
    doc.text(pie, x + pad, pieY);
  });

  doc.save(`etiquetas_precios_${Date.now()}.pdf`);
  return etiquetas.length;
}
