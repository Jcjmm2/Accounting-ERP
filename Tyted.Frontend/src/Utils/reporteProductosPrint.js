import { jsPDF } from 'jspdf';
import autoTable from 'jspdf-autotable';
import { num, round2, calcularPvpLinea } from './posCore.js';

export const DEFAULT_CONFIG_REPORTE_PRODUCTOS = {
  alcance: 'FILTRADOS',              // 'FILTRADOS' | 'TODOS' | 'SELECCIONADOS'
  categoriaFiltroId: '',
  soloConStock: false,
  alcancePresentaciones: 'PRINCIPAL', // 'PRINCIPAL' | 'TODAS'
  mostrarConIva: true,
  incluirCostos: false,
  incluirMargen: false,
  incluirCodigoBarras: true,
  incluirIvaCol: true,
  incluirStock: true,
  incluirP1: true,
  incluirP2: true,
  incluirP3: true,
  incluirBs: true,
  modoBs: 'SOLO_P1',                  // 'SOLO_P1' | 'TODAS_LISTAS'
  agruparPorCategoria: true,
  ordenarPor: 'CATEGORIA_DESC',       // 'CATEGORIA_DESC' | 'CODIGO' | 'DESCRIPCION'
  orientacion: 'LANDSCAPE'            // 'LANDSCAPE' | 'PORTRAIT'
};

const round4 = (v) => Math.round((Number(v) || 0) * 10000) / 10000;
const extraerLista = (v) => (Array.isArray(v) ? v : (v?.$values || []));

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

export function normalizarConfigReporte(configRaw = {}, puedeEditar = true) {
  const merged = { ...DEFAULT_CONFIG_REPORTE_PRODUCTOS, ...(configRaw || {}) };
  if (!puedeEditar) {
    merged.incluirCostos = false;
    merged.incluirMargen = false;
  }
  return { ...merged, puedeEditar: Boolean(puedeEditar) };
}

export function construirFilasReporteProductos(productos = [], configRaw = {}) {
  const puedeEditar = configRaw?.puedeEditar !== false;
  const cfg = normalizarConfigReporte(configRaw, puedeEditar);
  const tasa = Math.max(0, num(cfg.tasaCambio ?? cfg.tasa ?? 0));
  const filas = [];

  (productos || []).forEach((p) => {
    if (!p?.codigoProd) return;
    if (cfg.categoriaFiltroId && String(p.idCategoria) !== String(cfg.categoriaFiltroId)) return;

    const stockAct = num(p.stockActual);
    if (cfg.soloConStock && stockAct <= 0) return;

    const catNombre = String(p.categoria?.nombre || p.categoria?.nombreCategoria || 'SIN CATEGORÍA').trim() || 'SIN CATEGORÍA';
    const pctIva = num(p.tasaIVA?.porcentaje ?? p.porcentajeIva ?? 0);
    const unidadesRaw = extraerLista(p.unidadesDeVenta);
    const unidades = unidadesRaw.length > 0
      ? (cfg.alcancePresentaciones === 'TODAS' ? unidadesRaw : [unidadesRaw[0]])
      : [{
          idProductoUnidad: 0,
          nombreUnidad: 'UNIDAD',
          cantidadEquivalente: 1,
          codigoBarras: p.codigoBarras || '',
          precioMonedaBase: 0,
          precio2MonedaBase: 0,
          precio3MonedaBase: 0
        }];

    unidades.forEach((u) => {
      const equiv = num(u.cantidadEquivalente) > 0 ? num(u.cantidadEquivalente) : 1;
      const unidadLabel = equiv > 1
        ? `${u.nombreUnidad || 'UNIDAD'} (x${equiv})`
        : (u.nombreUnidad || 'UNIDAD');

      const costoUnitProd = num(p.costoUnitarioBase ?? 0);
      const costoBaseUsdRaw = round4(costoUnitProd * equiv);
      const costoBsRaw = round2(costoBaseUsdRaw * tasa);

      const p1Base = round2(u.precioMonedaBase ?? u.precio1 ?? 0);
      const p2Base = round2(u.precio2MonedaBase ?? u.precio2 ?? 0);
      const p3Base = round2(u.precio3MonedaBase ?? u.precio3 ?? 0);

      const calcPrecio = (base) => {
        if (cfg.mostrarConIva) {
          const pvp = calcularPvpLinea(base, pctIva, tasa);
          return { usd: pvp.pvpUsd, bs: pvp.pvpBs };
        }
        return { usd: round2(base), bs: round2(round2(base) * tasa) };
      };

      const m1 = calcPrecio(p1Base);
      const m2 = calcPrecio(p2Base);
      const m3 = calcPrecio(p3Base);

      const margenRaw = (costoBaseUsdRaw > 0 && p1Base > 0)
        ? round2(((p1Base - costoBaseUsdRaw) / costoBaseUsdRaw) * 100)
        : null;
      const esBajoCostoRaw = costoBaseUsdRaw > 0 && p1Base > 0 && p1Base < costoBaseUsdRaw;
      const esSinPrecio = p1Base <= 0;

      const codBarras = String(u.codigoBarras || u.CodigoBarras || p.codigoBarras || '').trim() || '—';

      filas.push({
        codigoProd: String(p.codigoProd),
        codigoBarras: codBarras,
        descripcion: String(p.descripcion || p.codigoProd),
        categoria: catNombre,
        unidad: unidadLabel,
        porcentajeIva: pctIva,
        stockActual: stockAct,
        costoBaseUsd: puedeEditar ? costoBaseUsdRaw : null,
        costoBs: puedeEditar ? costoBsRaw : null,
        p1Base,
        p2Base,
        p3Base,
        p1Usd: m1.usd,
        p1Bs: m1.bs,
        p2Usd: m2.usd,
        p2Bs: m2.bs,
        p3Usd: m3.usd,
        p3Bs: m3.bs,
        margenP1Pct: puedeEditar ? margenRaw : null,
        esBajoCosto: puedeEditar ? esBajoCostoRaw : false,
        esSinPrecio
      });
    });
  });

  filas.sort((a, b) => {
    if (cfg.ordenarPor === 'CODIGO') {
      const c = a.codigoProd.localeCompare(b.codigoProd, 'es', { numeric: true });
      return c !== 0 ? c : a.unidad.localeCompare(b.unidad, 'es');
    }
    if (cfg.ordenarPor === 'DESCRIPCION') {
      const d = a.descripcion.localeCompare(b.descripcion, 'es');
      return d !== 0 ? d : a.unidad.localeCompare(b.unidad, 'es');
    }
    const catCmp = a.categoria.localeCompare(b.categoria, 'es');
    if (catCmp !== 0) return catCmp;
    const descCmp = a.descripcion.localeCompare(b.descripcion, 'es');
    return descCmp !== 0 ? descCmp : a.unidad.localeCompare(b.unidad, 'es');
  });

  return filas;
}

export function resumirFilasReporte(filas = [], configRaw = {}) {
  const cfg = normalizarConfigReporte(configRaw, configRaw?.puedeEditar !== false);
  const categoriasUnicas = new Set(filas.map((f) => f.categoria));
  return {
    totalFilas: filas.length,
    totalCategorias: categoriasUnicas.size,
    totalSinPrecio: filas.filter((f) => f.esSinPrecio).length,
    totalBajoCosto: cfg.puedeEditar ? filas.filter((f) => f.esBajoCosto).length : 0
  };
}

export function construirColumnasReporte(configRaw = {}) {
  const cfg = normalizarConfigReporte(configRaw, configRaw?.puedeEditar !== false);
  const sufMod = cfg.mostrarConIva ? 'c/IVA' : 'Base';
  const cols = [{ key: 'codigoProd', label: 'Código', align: 'left' }];
  if (cfg.incluirCodigoBarras) cols.push({ key: 'codigoBarras', label: 'Cód. Barras', align: 'left' });
  cols.push({ key: 'descripcion', label: 'Descripción', align: 'left' });
  if (!cfg.agruparPorCategoria) cols.push({ key: 'categoria', label: 'Categoría', align: 'left' });
  cols.push({ key: 'unidad', label: 'Presentación', align: 'left' });
  if (cfg.incluirIvaCol) cols.push({ key: 'porcentajeIva', label: 'IVA %', align: 'right' });
  if (cfg.incluirStock) cols.push({ key: 'stockActual', label: 'Stock', align: 'right' });
  if (cfg.incluirCostos && cfg.puedeEditar) cols.push({ key: 'costoBaseUsd', label: 'Costo $', align: 'right' });
  if (cfg.incluirP1) {
    cols.push({ key: 'p1Usd', label: `P1 $ (${sufMod})`, align: 'right' });
    if (cfg.incluirBs) cols.push({ key: 'p1Bs', label: `P1 Bs.`, align: 'right' });
  }
  if (cfg.incluirP2) {
    cols.push({ key: 'p2Usd', label: `P2 $ (${sufMod})`, align: 'right' });
    if (cfg.incluirBs && cfg.modoBs === 'TODAS_LISTAS') cols.push({ key: 'p2Bs', label: 'P2 Bs.', align: 'right' });
  }
  if (cfg.incluirP3) {
    cols.push({ key: 'p3Usd', label: `P3 $ (${sufMod})`, align: 'right' });
    if (cfg.incluirBs && cfg.modoBs === 'TODAS_LISTAS') cols.push({ key: 'p3Bs', label: 'P3 Bs.', align: 'right' });
  }
  if (cfg.incluirMargen && cfg.puedeEditar) cols.push({ key: 'margenP1Pct', label: 'Margen %', align: 'right' });
  return cols;
}

const formatearCeldaVisual = (fila, key) => {
  if (key === 'porcentajeIva') return `${Number(fila.porcentajeIva || 0)}%`;
  if (key === 'stockActual') return fmtVe(fila.stockActual, Number.isInteger(fila.stockActual) ? 0 : 2);
  if (key === 'costoBaseUsd') return fila.costoBaseUsd != null ? `$ ${fmtVe(fila.costoBaseUsd, 4)}` : '—';
  if (key === 'p1Usd' || key === 'p2Usd' || key === 'p3Usd') return `$ ${fmtVe(fila[key], 2)}`;
  if (key === 'p1Bs' || key === 'p2Bs' || key === 'p3Bs') return `${fmtVe(fila[key], 2)}`;
  if (key === 'margenP1Pct') return fila.margenP1Pct != null ? `${fmtVe(fila.margenP1Pct, 2)}%` : '—';
  return String(fila[key] ?? '—');
};

function describirFiltrosActivos(cfg, tasa) {
  const partes = [];
  partes.push(cfg.alcance === 'TODOS' ? 'Todo el catálogo' : (cfg.alcance === 'SELECCIONADOS' ? 'Solo seleccionados' : 'Catálogo filtrado'));
  partes.push(cfg.alcancePresentaciones === 'TODAS' ? 'Todas las presentaciones' : 'Presentación principal');
  if (cfg.soloConStock) partes.push('Solo stock > 0');
  partes.push(`Tasa BCV: ${fmtVe(tasa, 4)} Bs./$`);
  return partes.join(' · ');
}

export function imprimirReporteProductos(filas = [], configRaw = {}, { empresa } = {}) {
  const cfg = normalizarConfigReporte(configRaw, configRaw?.puedeEditar !== false);
  if (!filas.length) throw new Error('No hay productos para imprimir con los filtros elegidos.');

  const tasa = Math.max(0, num(cfg.tasaCambio ?? cfg.tasa ?? 0));
  const cols = construirColumnasReporte(cfg);
  const resumen = resumirFilasReporte(filas, cfg);
  const esGerencial = cfg.incluirCostos && cfg.puedeEditar;
  const titulo = esGerencial ? 'REPORTE DE PRODUCTOS, COSTOS Y PRECIOS' : 'LISTA DE PRECIOS DE PRODUCTOS';
  const modalidad = cfg.mostrarConIva ? 'PRECIOS FINALES (IVA INCLUIDO)' : 'BASE IMPONIBLE (SIN IVA)';
  const razon = String(empresa?.razonSocial || empresa?.nombre || 'EMPRESA');
  const rif = String(empresa?.rif || '');
  const fechaHora = new Date().toLocaleString('es-VE');
  const filtrosTxt = describirFiltrosActivos(cfg, tasa);
  const landscape = cfg.orientacion !== 'PORTRAIT';

  let cuerpoHtml = '';
  if (cfg.agruparPorCategoria) {
    const grupos = new Map();
    filas.forEach((f) => {
      if (!grupos.has(f.categoria)) grupos.set(f.categoria, []);
      grupos.get(f.categoria).push(f);
    });
    grupos.forEach((listaCat, catNom) => {
      cuerpoHtml += `
        <tr class="cat-row">
          <td colspan="${cols.length}">
            <b>${escHtml(catNom)}</b> <span style="font-weight:normal;color:#475569;">(${listaCat.length} ítem(s))</span>
          </td>
        </tr>
      `;
      listaCat.forEach((f) => {
        const cls = esGerencial && f.esBajoCosto ? 'row-bajo' : (esGerencial && f.esSinPrecio ? 'row-cero' : '');
        cuerpoHtml += `<tr class="${cls}">${cols.map((c) => `<td style="text-align:${c.align};">${escHtml(formatearCeldaVisual(f, c.key))}</td>`).join('')}</tr>`;
      });
    });
  } else {
    cuerpoHtml = filas.map((f) => {
      const cls = esGerencial && f.esBajoCosto ? 'row-bajo' : (esGerencial && f.esSinPrecio ? 'row-cero' : '');
      return `<tr class="${cls}">${cols.map((c) => `<td style="text-align:${c.align};">${escHtml(formatearCeldaVisual(f, c.key))}</td>`).join('')}</tr>`;
    }).join('');
  }

  const html = `<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <title>${escHtml(titulo)}</title>
  <style>
    @page { size: letter ${landscape ? 'landscape' : 'portrait'}; margin: 10mm; }
    * { box-sizing: border-box; }
    body { font-family: 'Segoe UI', Arial, sans-serif; font-size: 9.5px; color: #0f172a; margin: 0; padding: 0; background: #fff; }
    .hdr { border-bottom: 2px solid #0f172a; padding-bottom: 6px; margin-bottom: 8px; display: flex; justify-content: space-between; align-items: flex-end; gap: 12px; }
    .hdr h1 { margin: 2px 0; font-size: 13px; }
    .meta { font-size: 8.5px; color: #334155; }
    table { width: 100%; border-collapse: collapse; }
    thead { display: table-header-group; }
    tr { page-break-inside: avoid; }
    th { background: #e2e8f0; color: #0f172a; border: 1px solid #94a3b8; padding: 4px 5px; font-size: 8.5px; white-space: nowrap; }
    td { border: 1px solid #cbd5e1; padding: 3.5px 5px; font-size: 8.5px; vertical-align: middle; }
    .cat-row td { background: #f1f5f9; border-top: 1.5px solid #64748b; padding: 4px 6px; font-size: 9px; }
    .row-bajo td { background: #fee2e2; color: #991b1b; }
    .row-cero td { background: #fef3c7; color: #92400e; }
    .footer-resumen { margin-top: 10px; border-top: 1.5px solid #0f172a; padding-top: 6px; font-size: 9px; display: flex; justify-content: space-between; flex-wrap: wrap; gap: 8px; }
  </style>
</head>
<body>
  <div class="hdr">
    <div>
      <div style="font-weight:bold;font-size:10.5px;">${escHtml(razon)}${rif ? ` · RIF: ${escHtml(rif)}` : ''}</div>
      <h1>${escHtml(titulo)}</h1>
      <div class="meta">${escHtml(modalidad)} · ${escHtml(filtrosTxt)}</div>
    </div>
    <div class="meta" style="text-align:right;">
      <div><b>Emitido:</b> ${escHtml(fechaHora)}</div>
      <div><b>Ítems:</b> ${resumen.totalFilas} · <b>Categorías:</b> ${resumen.totalCategorias}</div>
    </div>
  </div>
  <table>
    <thead>
      <tr>${cols.map((c) => `<th style="text-align:${c.align};">${escHtml(c.label)}</th>`).join('')}</tr>
    </thead>
    <tbody>${cuerpoHtml}</tbody>
  </table>
  <div class="footer-resumen">
    <span><b>Total ítems/presentaciones:</b> ${resumen.totalFilas} · <b>Categorías:</b> ${resumen.totalCategorias}</span>
    ${esGerencial ? `<span><b>Bajo costo (P1 &lt; Costo):</b> ${resumen.totalBajoCosto} · <b>Sin precio ($0,00):</b> ${resumen.totalSinPrecio}</span>` : ''}
  </div>
</body>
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
  return filas.length;
}

export function descargarPdfReporteProductos(filas = [], configRaw = {}, { empresa, empresaId } = {}) {
  const cfg = normalizarConfigReporte(configRaw, configRaw?.puedeEditar !== false);
  if (!filas.length) throw new Error('No hay productos para exportar con los filtros elegidos.');

  const tasa = Math.max(0, num(cfg.tasaCambio ?? cfg.tasa ?? 0));
  const cols = construirColumnasReporte(cfg);
  const resumen = resumirFilasReporte(filas, cfg);
  const esGerencial = cfg.incluirCostos && cfg.puedeEditar;
  const landscape = cfg.orientacion !== 'PORTRAIT';
  const doc = new jsPDF({
    orientation: landscape ? 'landscape' : 'portrait',
    unit: 'mm',
    format: 'letter'
  });

  const razon = String(empresa?.razonSocial || empresa?.nombre || 'EMPRESA');
  const rif = String(empresa?.rif || '');
  const titulo = esGerencial ? 'REPORTE DE PRODUCTOS, COSTOS Y PRECIOS' : 'LISTA DE PRECIOS DE PRODUCTOS';
  const modalidad = cfg.mostrarConIva ? 'PRECIOS FINALES (IVA INCLUIDO)' : 'BASE IMPONIBLE (SIN IVA)';
  const fechaHora = new Date().toLocaleString('es-VE');
  const filtrosTxt = describirFiltrosActivos(cfg, tasa);

  const body = [];
  const metaFilas = [];

  if (cfg.agruparPorCategoria) {
    const grupos = new Map();
    filas.forEach((f) => {
      if (!grupos.has(f.categoria)) grupos.set(f.categoria, []);
      grupos.get(f.categoria).push(f);
    });
    grupos.forEach((listaCat, catNom) => {
      metaFilas.push({ tipo: 'CAT' });
      body.push([{
        content: `${catNom} (${listaCat.length} ítem(s))`,
        colSpan: cols.length,
        styles: { fillColor: [241, 245, 249], textColor: [15, 23, 42], fontStyle: 'bold' }
      }]);
      listaCat.forEach((f) => {
        metaFilas.push({ tipo: 'ITEM', esBajoCosto: f.esBajoCosto, esSinPrecio: f.esSinPrecio });
        body.push(cols.map((c) => formatearCeldaVisual(f, c.key)));
      });
    });
  } else {
    filas.forEach((f) => {
      metaFilas.push({ tipo: 'ITEM', esBajoCosto: f.esBajoCosto, esSinPrecio: f.esSinPrecio });
      body.push(cols.map((c) => formatearCeldaVisual(f, c.key)));
    });
  }

  const columnStyles = {};
  cols.forEach((c, idx) => {
    columnStyles[idx] = { halign: c.align === 'right' ? 'right' : 'left' };
  });

  autoTable(doc, {
    head: [cols.map((c) => c.label)],
    body,
    startY: 25,
    margin: { top: 25, right: 10, bottom: 14, left: 10 },
    showHead: 'everyPage',
    styles: { fontSize: cols.length > 9 ? 7 : 8, cellPadding: 1.6, textColor: [15, 23, 42] },
    headStyles: { fillColor: [226, 232, 240], textColor: [15, 23, 42], fontStyle: 'bold' },
    columnStyles,
    didParseCell: (data) => {
      if (data.section !== 'body') return;
      const meta = metaFilas[data.row.index];
      if (!meta || meta.tipo !== 'ITEM' || !esGerencial) return;
      if (meta.esBajoCosto) {
        data.cell.styles.fillColor = [254, 226, 226];
        data.cell.styles.textColor = [153, 27, 27];
      } else if (meta.esSinPrecio) {
        data.cell.styles.fillColor = [254, 243, 199];
        data.cell.styles.textColor = [146, 64, 14];
      }
    },
    didDrawPage: () => {
      doc.setFont('helvetica', 'bold');
      doc.setFontSize(9.5);
      doc.setTextColor(15, 23, 42);
      doc.text(`${razon}${rif ? ` · RIF: ${rif}` : ''}`, 10, 9);
      doc.setFontSize(11);
      doc.text(titulo, 10, 14.5);
      doc.setFont('helvetica', 'normal');
      doc.setFontSize(7.5);
      doc.setTextColor(71, 85, 105);
      doc.text(`${modalidad} · ${filtrosTxt}`, 10, 19.5);
      const pageW = doc.internal.pageSize.getWidth();
      doc.text(`Emitido: ${fechaHora}`, pageW - 10, 9, { align: 'right' });
      doc.text(`Ítems: ${resumen.totalFilas} · Categorías: ${resumen.totalCategorias}`, pageW - 10, 14.5, { align: 'right' });
    }
  });

  const totalPags = doc.getNumberOfPages();
  const pageH = doc.internal.pageSize.getHeight();
  const pageW = doc.internal.pageSize.getWidth();
  for (let i = 1; i <= totalPags; i += 1) {
    doc.setPage(i);
    doc.setFont('helvetica', 'normal');
    doc.setFontSize(7.5);
    doc.setTextColor(71, 85, 105);
    const pieIzq = esGerencial
      ? `Total ítems: ${resumen.totalFilas} · Categorías: ${resumen.totalCategorias} · Bajo costo: ${resumen.totalBajoCosto} · Sin precio ($0): ${resumen.totalSinPrecio}`
      : `Total ítems: ${resumen.totalFilas} · Categorías: ${resumen.totalCategorias}`;
    doc.text(pieIzq, 10, pageH - 6);
    doc.text(`Página ${i} de ${totalPags}`, pageW - 10, pageH - 6, { align: 'right' });
  }

  const hoyIso = new Date().toISOString().slice(0, 10).replace(/-/g, '');
  doc.save(`reporte_productos_precios_${empresaId || 0}_${hoyIso}.pdf`);
  return filas.length;
}

const escaparCsv = (val) => {
  const s = String(val ?? '');
  if (s.includes(';') || s.includes('"') || s.includes('\n') || s.includes('\r')) {
    return `"${s.replace(/"/g, '""')}"`;
  }
  return s;
};

const valorCsvCelda = (fila, key) => {
  if (key === 'porcentajeIva') return Number(fila.porcentajeIva || 0).toFixed(2);
  if (key === 'stockActual') return Number(fila.stockActual || 0).toFixed(2);
  if (key === 'costoBaseUsd') return fila.costoBaseUsd != null ? Number(fila.costoBaseUsd).toFixed(4) : '';
  if (key === 'p1Usd' || key === 'p2Usd' || key === 'p3Usd' || key === 'p1Bs' || key === 'p2Bs' || key === 'p3Bs') {
    return Number(fila[key] || 0).toFixed(2);
  }
  if (key === 'margenP1Pct') return fila.margenP1Pct != null ? Number(fila.margenP1Pct).toFixed(2) : '';
  return String(fila[key] ?? '');
};

export function exportarCsvReporteProductos(filas = [], configRaw = {}, { empresaId } = {}) {
  const cfg = normalizarConfigReporte(configRaw, configRaw?.puedeEditar !== false);
  if (!filas.length) throw new Error('No hay productos para exportar con los filtros elegidos.');

  const cols = construirColumnasReporte(cfg);
  const matriz = [
    cols.map((c) => c.label),
    ...filas.map((f) => cols.map((c) => valorCsvCelda(f, c.key)))
  ];
  const contenido = '\uFEFF' + matriz.map((r) => r.map(escaparCsv).join(';')).join('\r\n');
  const blob = new Blob([contenido], { type: 'text/csv;charset=utf-8;' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  const hoyIso = new Date().toISOString().slice(0, 10).replace(/-/g, '');
  a.href = url;
  a.download = `reporte_productos_precios_${empresaId || 0}_${hoyIso}.csv`;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
  return filas.length;
}
