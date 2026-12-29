import jsPDF from 'jspdf';
import autoTable from 'jspdf-autotable';
import { fmt2, fmtBs, formatearMetodoPagoDocumento, infoMetodo, num } from './posCore';

export { formatearMetodoPagoDocumento };

const extraer = (v) => (Array.isArray(v) ? v : (v?.$values || []));

const escHtml = (s) =>
  String(s ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

const fmtFechaHora = (v) => {
  if (!v) return '—';
  const d = new Date(v);
  if (Number.isNaN(d.getTime())) return String(v);
  return d.toLocaleString('es-VE', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit'
  });
};

const imprimirHtmlEnIframe = (html) => {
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
    return;
  }
  doc.open();
  doc.write(html);
  doc.close();

  const limpiar = () => setTimeout(() => iframe.remove(), 1400);
  try {
    iframe.contentWindow?.focus();
    iframe.contentWindow?.print();
  } finally {
    limpiar();
  }
};

const etiquetaMetodo = (codigo, metodosActivos) =>
  infoMetodo(codigo, metodosActivos)?.label || String(codigo || 'Pago');

const obtenerMetaReporte = (data, opciones = {}) => {
  const nivel = String(opciones.nivel || data?.nivel || 'RESUMEN').toUpperCase();
  const razon = String(data?.empresaNombre || opciones.empresa?.razonSocial || opciones.empresa?.nombre || 'EMPRESA');
  const rif = String(data?.empresaRif || opciones.empresa?.rif || '');
  const esReimpresion = Boolean(data?.cajaSesionId);
  const titulo = esReimpresion ? 'REIMPRESIÓN DE CIERRE DE CAJA' : 'REPORTE GENERAL DE CAJA';
  const usuariosArr = extraer(data?.usuariosIncluidos);
  const usuariosTxt = data?.usuarioFiltro
    ? data.usuarioFiltro
    : (usuariosArr.length > 0 ? usuariosArr.join(', ') : 'Todos');
  const rangoTxt = esReimpresion
    ? `Sesión #${data.cajaSesionId} (${fmtFechaHora(data.fechaDesde)} → ${data.fechaHasta ? fmtFechaHora(data.fechaHasta) : 'Turno Abierto'})`
    : `${fmtFechaHora(data?.fechaDesde)} → ${fmtFechaHora(data?.fechaHasta)}`;

  const res = data?.resumenFacturado || {};
  const metodos = extraer(data?.metodosPago);
  const productos = extraer(data?.productosVendidos);
  const docsTodos = extraer(data?.documentos);
  const incluirAnulados = opciones.incluirAnulados !== false;
  const documentos = incluirAnulados ? docsTodos : docsTodos.filter((d) => !d.isAnulada);
  const arqueo = opciones.incluirArqueo ? data?.arqueo : null;

  return {
    nivel,
    razon,
    rif,
    esReimpresion,
    titulo,
    usuariosTxt,
    rangoTxt,
    fechaImpresion: new Date().toLocaleString('es-VE'),
    res,
    metodos,
    productos,
    documentos,
    arqueo,
    agruparPorCategoria: Boolean(opciones.agruparPorCategoria),
    incluirFirmas: opciones.incluirFirmas !== false,
    incluirAnulados,
    metodosActivos: opciones.metodosActivos || null
  };
};

export function imprimirReporteCaja80mm(data, opciones = {}) {
  const m = obtenerMetaReporte(data, opciones);
  const r = m.res;

  const metodosHtml = m.metodos.length === 0
    ? '<div style="color:#444;">Sin cobros registrados.</div>'
    : m.metodos.map((mp) => {
        const nom = escHtml(etiquetaMetodo(mp.codigo, m.metodosActivos));
        const valOrig = mp.moneda === 'USD'
          ? `$${fmt2(mp.montoOriginal)}`
          : `Bs. ${fmtBs(mp.montoOriginal)}`;
        return `
          <div style="display:flex;justify-content:space-between;gap:4px;">
            <span>${nom} (${mp.cantidadOperaciones})</span>
            <span style="white-space:nowrap;"><b>${valOrig}</b></span>
          </div>
          <div style="text-align:right;font-size:9px;color:#333;margin-bottom:2px;">
            ${mp.moneda === 'USD' ? `Eq. Bs. ${fmtBs(mp.montoBs)}` : `Eq. $${fmt2(mp.montoUSD)}`}
          </div>
        `;
      }).join('');

  let productosHtml = '';
  if (m.nivel === 'PRODUCTOS' || m.nivel === 'COMPLETO') {
    productosHtml = `
      <div class="sep"></div>
      <div style="font-weight:bold;margin-bottom:3px;">PRODUCTOS VENDIDOS (${m.productos.length})</div>
      ${m.productos.length === 0
        ? '<div>Sin ítems vendidos.</div>'
        : m.productos.map((p) => `
            <div style="margin-bottom:2px;">
              <div>${num(p.cantidadTotal)}x ${escHtml(String(p.descripcion || p.codigoProd).slice(0, 26))} (${escHtml(p.unidad)})</div>
              <div style="display:flex;justify-content:space-between;font-size:10px;color:#222;">
                <span>${escHtml(p.codigoProd)}</span>
                <span>Bs. ${fmtBs(p.totalBs)} ($${fmt2(p.totalUSD)})</span>
              </div>
            </div>
          `).join('')}
    `;
  }

  let docsHtml = '';
  if (m.nivel === 'DOCUMENTOS' || m.nivel === 'COMPLETO') {
    docsHtml = `
      <div class="sep"></div>
      <div style="font-weight:bold;margin-bottom:3px;">DOCUMENTOS (${m.documentos.length})</div>
      ${m.documentos.length === 0
        ? '<div>Sin documentos.</div>'
        : m.documentos.map((d) => {
            const mpInfo = formatearMetodoPagoDocumento(d, m.metodosActivos);
            const refCorta = mpInfo.referencias ? ` · Ref:${mpInfo.referencias.slice(0, 22)}` : '';
            return `
              <div style="margin-bottom:3px;${d.isAnulada ? 'text-decoration:line-through;color:#555;' : ''}">
                <div style="display:flex;justify-content:space-between;">
                  <span>${escHtml(d.tipoDocumento)} ${escHtml(d.numeroFactura)}${d.isAnulada ? ' [ANUL]' : ''}</span>
                  <span>Bs. ${fmtBs(d.totalBs)}</span>
                </div>
                <div style="font-size:9px;color:#333;word-break:break-word;">${escHtml(String(d.clienteNombre || '').slice(0, 24))} · ${escHtml(d.condicionPago)}</div>
                <div style="font-size:9px;color:#111;word-break:break-word;">${escHtml(mpInfo.texto)}${escHtml(refCorta)}</div>
              </div>
            `;
          }).join('')}
    `;
  }

  let arqueoHtml = '';
  if (m.arqueo) {
    arqueoHtml = `
      <div class="sep"></div>
      <div style="font-weight:bold;margin-bottom:2px;">ARQUEO DE SESIÓN #${m.arqueo.cajaSesionId}</div>
      <div>Fondo Inicial: $${fmt2(m.arqueo.montoInicialUSD)} / Bs. ${fmtBs(m.arqueo.montoInicialBs)}</div>
      ${m.arqueo.montoCierreEfectivoUSD != null ? `<div>Efectivo USD Declarado: $${fmt2(m.arqueo.montoCierreEfectivoUSD)} (Dif: $${fmt2(m.arqueo.diferenciaEfectivoUSD)})</div>` : ''}
      ${m.arqueo.observacionesCierre ? `<div>Obs: ${escHtml(m.arqueo.observacionesCierre)}</div>` : ''}
    `;
  }

  const firmasHtml = m.incluirFirmas ? `
    <div class="sep"></div>
    <div style="margin-top:18px;text-align:center;font-size:10px;">
      ___________________________<br/>
      Firma Cajero (${escHtml(m.usuariosTxt)})
    </div>
    <div style="margin-top:18px;text-align:center;font-size:10px;">
      ___________________________<br/>
      Firma Supervisor
    </div>
  ` : '';

  const html = `<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <title>${escHtml(m.titulo)}</title>
  <style>
    @page { size: 80mm auto; margin: 2mm; }
    * { box-sizing: border-box; }
    body {
      width: 76mm;
      margin: 0 auto;
      padding: 4px;
      font-family: 'Courier New', Courier, monospace;
      font-size: 11px;
      color: #000;
      background: #fff;
    }
    .center { text-align: center; }
    .banner {
      border-top: 1px dashed #000;
      border-bottom: 1px dashed #000;
      padding: 4px 2px;
      margin: 4px 0 6px 0;
      font-weight: bold;
      text-align: center;
    }
    .sep { border-top: 1px dashed #000; margin: 6px 0; }
  </style>
</head>
<body>
  <div class="center">
    <div style="font-weight:bold;font-size:12px;">${escHtml(m.razon)}</div>
    ${m.rif ? `<div>RIF: ${escHtml(m.rif)}</div>` : ''}
  </div>
  <div class="banner">${escHtml(m.titulo)}<br/><span style="font-size:9px;font-weight:normal;">Nivel: ${escHtml(m.nivel)}</span></div>
  <div style="font-size:10px;">
    <div><b>Usuario(s):</b> ${escHtml(m.usuariosTxt)}</div>
    <div><b>Período:</b> ${escHtml(m.rangoTxt)}</div>
    <div><b>Impreso:</b> ${escHtml(m.fechaImpresion)}</div>
  </div>
  <div class="sep"></div>
  <div style="font-weight:bold;margin-bottom:2px;">RESUMEN FACTURADO</div>
  <div style="display:flex;justify-content:space-between;"><span>Docs Válidos:</span><b>${r.cantidadValidas ?? 0}</b></div>
  <div style="display:flex;justify-content:space-between;"><span>Fiscales / No Fisc.:</span><span>${r.cantidadFiscales ?? 0} / ${r.cantidadNoFiscales ?? 0}</span></div>
  <div style="display:flex;justify-content:space-between;"><span>Anuladas / NC:</span><span>${r.cantidadAnuladas ?? 0} / ${r.cantidadNC ?? 0}</span></div>
  <div style="display:flex;justify-content:space-between;"><span>Base Imponible:</span><span>Bs. ${fmtBs(r.subtotalBs)}</span></div>
  <div style="display:flex;justify-content:space-between;"><span>IVA:</span><span>Bs. ${fmtBs(r.ivaBs)}</span></div>
  ${num(r.igtfBs) > 0 ? `<div style="display:flex;justify-content:space-between;"><span>IGTF (3%):</span><span>Bs. ${fmtBs(r.igtfBs)}</span></div>` : ''}
  <div style="display:flex;justify-content:space-between;font-weight:bold;font-size:12px;margin-top:2px;">
    <span>TOTAL FACTURADO:</span><span>Bs. ${fmtBs(r.totalFacturadoBs)}</span>
  </div>
  <div style="display:flex;justify-content:space-between;font-size:10px;">
    <span>Ref. Total USD:</span><span>$${fmt2(r.totalFacturadoUSD)}</span>
  </div>
  ${num(r.totalCreditoFinanciadoUSD) > 0 ? `<div style="display:flex;justify-content:space-between;"><span>Crédito/Cashea:</span><span>Bs. ${fmtBs(r.totalCreditoFinanciadoBs)} ($${fmt2(r.totalCreditoFinanciadoUSD)})</span></div>` : ''}
  ${num(r.totalAnticiposAplicadosUSD) > 0 ? `<div style="display:flex;justify-content:space-between;"><span>Anticipos Aplic.:</span><span>$${fmt2(r.totalAnticiposAplicadosUSD)}</span></div>` : ''}
  ${num(r.totalVueltoBs) > 0 ? `<div style="display:flex;justify-content:space-between;"><span>Vuelto Entregado:</span><span>Bs. ${fmtBs(r.totalVueltoBs)}</span></div>` : ''}
  <div class="sep"></div>
  <div style="font-weight:bold;margin-bottom:3px;">MÉTODOS DE PAGO (COBRADO NETO)</div>
  ${metodosHtml}
  ${productosHtml}
  ${docsHtml}
  ${arqueoHtml}
  ${firmasHtml}
</body>
</html>`;

  imprimirHtmlEnIframe(html);
}

export function imprimirReporteCajaCarta(data, opciones = {}) {
  const m = obtenerMetaReporte(data, opciones);
  const r = m.res;

  const metodosRows = m.metodos.map((mp) => `
    <tr>
      <td>${escHtml(etiquetaMetodo(mp.codigo, m.metodosActivos))}</td>
      <td style="text-align:center;">${escHtml(mp.moneda)}</td>
      <td style="text-align:right;">${mp.cantidadOperaciones}</td>
      <td style="text-align:right;">${mp.moneda === 'USD' ? `$${fmt2(mp.montoOriginal)}` : `Bs. ${fmtBs(mp.montoOriginal)}`}</td>
      <td style="text-align:right;">Bs. ${fmtBs(mp.montoBs)}</td>
      <td style="text-align:right;">$${fmt2(mp.montoUSD)}</td>
    </tr>
  `).join('');

  let productosSection = '';
  if (m.nivel === 'PRODUCTOS' || m.nivel === 'COMPLETO') {
    let prodsBody = '';
    if (m.agruparPorCategoria) {
      const grupos = new Map();
      m.productos.forEach((p) => {
        const cat = p.categoria || 'GENERAL';
        if (!grupos.has(cat)) grupos.set(cat, []);
        grupos.get(cat).push(p);
      });
      grupos.forEach((lista, cat) => {
        prodsBody += `<tr style="background:#f1f5f9;font-weight:bold;"><td colspan="8">${escHtml(cat)} (${lista.length})</td></tr>`;
        lista.forEach((p) => {
          prodsBody += `
            <tr>
              <td>${escHtml(p.codigoProd)}</td>
              <td>${escHtml(p.descripcion)}</td>
              <td>${escHtml(p.unidad)}</td>
              <td style="text-align:right;">${num(p.cantidadTotal)}</td>
              <td style="text-align:right;">$${fmt2(p.precioPromedioUSD)}</td>
              <td style="text-align:right;">Bs. ${fmtBs(p.subtotalBs)}</td>
              <td style="text-align:right;">Bs. ${fmtBs(p.ivaBs)}</td>
              <td style="text-align:right;"><b>Bs. ${fmtBs(p.totalBs)}</b> <small>($${fmt2(p.totalUSD)})</small></td>
            </tr>
          `;
        });
      });
    } else {
      prodsBody = m.productos.map((p) => `
        <tr>
          <td>${escHtml(p.codigoProd)}</td>
          <td>${escHtml(p.descripcion)}</td>
          <td>${escHtml(p.unidad)}</td>
          <td style="text-align:right;">${num(p.cantidadTotal)}</td>
          <td style="text-align:right;">$${fmt2(p.precioPromedioUSD)}</td>
          <td style="text-align:right;">Bs. ${fmtBs(p.subtotalBs)}</td>
          <td style="text-align:right;">Bs. ${fmtBs(p.ivaBs)}</td>
          <td style="text-align:right;"><b>Bs. ${fmtBs(p.totalBs)}</b> <small>($${fmt2(p.totalUSD)})</small></td>
        </tr>
      `).join('');
    }
    productosSection = `
      <h3>Productos Vendidos (${m.productos.length})</h3>
      <table>
        <thead>
          <tr>
            <th>Código</th><th>Descripción</th><th>Unidad</th><th style="text-align:right;">Cant.</th>
            <th style="text-align:right;">P. Prom USD</th><th style="text-align:right;">Base Bs.</th>
            <th style="text-align:right;">IVA Bs.</th><th style="text-align:right;">Total Bs. / USD</th>
          </tr>
        </thead>
        <tbody>${prodsBody || '<tr><td colspan="8">Sin ítems vendidos.</td></tr>'}</tbody>
      </table>
    `;
  }

  let docsSection = '';
  if (m.nivel === 'DOCUMENTOS' || m.nivel === 'COMPLETO') {
    const docsRows = m.documentos.map((d) => {
      const mpInfo = formatearMetodoPagoDocumento(d, m.metodosActivos);
      const dets = extraer(d.detalles);
      const detsRow = (m.nivel === 'COMPLETO' && dets.length > 0)
        ? `<tr><td colspan="8" style="background:#f8fafc;font-size:9.5px;padding:4px 8px;color:#334155;">
            <b>Detalle:</b> ${dets.map((it) => `${num(it.cantidad)}x ${escHtml(it.descripcion)} (Bs. ${fmtBs(it.totalBs)})`).join(' | ')}
          </td></tr>`
        : '';
      return `
        <tr style="${d.isAnulada ? 'background:#fef2f2;color:#991b1b;' : ''}">
          <td style="white-space:nowrap;">${escHtml(fmtFechaHora(d.fechaVenta))}</td>
          <td style="white-space:nowrap;">${escHtml(d.tipoDocumento)} ${escHtml(d.numeroFactura)}${d.numeroControl ? `<br/><small>Ctrl: ${escHtml(d.numeroControl)}</small>` : ''}</td>
          <td>${d.esDocumentoFiscal ? 'Fiscal' : 'No Fiscal'}${d.isAnulada ? ' <b>(ANULADA)</b>' : ''}</td>
          <td style="word-break:break-word;">${escHtml(d.clienteNombre)}<br/><small>${escHtml(d.clienteRif)}</small></td>
          <td>${escHtml(d.usuario)}</td>
          <td style="white-space:nowrap;">${escHtml(d.condicionPago)}</td>
          <td style="font-size:9.5px;word-break:break-word;overflow-wrap:anywhere;max-width:170px;">
            ${escHtml(mpInfo.texto)}
            ${mpInfo.referencias ? `<br/><small style="color:#475569;">Ref: ${escHtml(mpInfo.referencias)}</small>` : ''}
          </td>
          <td style="text-align:right;white-space:nowrap;"><b>Bs. ${fmtBs(d.totalBs)}</b><br/><small>$${fmt2(d.totalUSD)}</small></td>
        </tr>
        ${detsRow}
      `;
    }).join('');

    docsSection = `
      <h3>Documentos Emitidos (${m.documentos.length})</h3>
      <table>
        <thead>
          <tr>
            <th>Fecha</th><th>N° Doc</th><th>Tipo</th><th>Cliente</th><th>Cajero</th><th>Condición</th><th>Método de Pago</th><th style="text-align:right;">Total</th>
          </tr>
        </thead>
        <tbody>${docsRows || '<tr><td colspan="8">Sin documentos en el rango.</td></tr>'}</tbody>
      </table>
    `;
  }

  let arqueoSection = '';
  if (m.arqueo) {
    const movs = extraer(m.arqueo.movimientosManuales);
    arqueoSection = `
      <h3>Arqueo de Caja (Sesión #${m.arqueo.cajaSesionId})</h3>
      <table>
        <tbody>
          <tr><td><b>Usuario:</b> ${escHtml(m.arqueo.usuario)}</td><td><b>Apertura:</b> ${escHtml(fmtFechaHora(m.arqueo.fechaApertura))}</td><td><b>Cierre:</b> ${m.arqueo.fechaCierre ? escHtml(fmtFechaHora(m.arqueo.fechaCierre)) : 'Abierta'}</td></tr>
          <tr><td><b>Fondo Inicial USD:</b> $${fmt2(m.arqueo.montoInicialUSD)}</td><td><b>Fondo Inicial Bs.:</b> Bs. ${fmtBs(m.arqueo.montoInicialBs)}</td><td><b>Efectivo USD Declarado:</b> ${m.arqueo.montoCierreEfectivoUSD != null ? `$${fmt2(m.arqueo.montoCierreEfectivoUSD)} (Dif: $${fmt2(m.arqueo.diferenciaEfectivoUSD)})` : '—'}</td></tr>
          ${m.arqueo.observacionesCierre ? `<tr><td colspan="3"><b>Observaciones:</b> ${escHtml(m.arqueo.observacionesCierre)}</td></tr>` : ''}
        </tbody>
      </table>
      ${movs.length > 0 ? `<p style="font-size:11px;margin-top:6px;"><b>Movimientos de Caja Chica:</b> ${movs.map((mv) => `${escHtml(mv.tipo)} ${escHtml(mv.concepto)} ($${fmt2(mv.montoUSD)} / Bs. ${fmtBs(mv.montoVES)})`).join(' · ')}</p>` : ''}
    `;
  }

  const html = `<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <title>${escHtml(m.titulo)}</title>
  <style>
    @page { size: letter portrait; margin: 10mm; }
    body { font-family: Arial, Helvetica, sans-serif; color: #0f172a; background: #fff; font-size: 11px; margin: 0; }
    h2 { margin: 0 0 2px 0; font-size: 15px; }
    h3 { margin: 14px 0 6px 0; font-size: 12px; border-bottom: 1px solid #cbd5e1; padding-bottom: 3px; }
    table { width: 100%; border-collapse: collapse; margin-top: 4px; font-size: 10.5px; }
    thead { display: table-header-group; }
    th, td { border: 1px solid #cbd5e1; padding: 4px 6px; vertical-align: top; }
    th { background: #e2e8f0; text-align: left; }
    .kpis { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px; margin: 10px 0; }
    .kpi { border: 1px solid #cbd5e1; border-radius: 6px; padding: 6px 8px; background: #f8fafc; }
    .firmas { display: grid; grid-template-columns: 1fr 1fr; gap: 40px; margin-top: 34px; text-align: center; }
  </style>
</head>
<body>
  <div style="display:flex;justify-content:space-between;align-items:flex-start;border-bottom:2px solid #0f172a;padding-bottom:8px;">
    <div>
      <h2>${escHtml(m.razon)} ${m.rif ? `· RIF: ${escHtml(m.rif)}` : ''}</h2>
      <div style="font-weight:bold;font-size:13px;color:#1e40af;">${escHtml(m.titulo)} (${escHtml(m.nivel)})</div>
      <div style="font-size:10.5px;color:#475569;">Usuario(s): <b>${escHtml(m.usuariosTxt)}</b> · Período: <b>${escHtml(m.rangoTxt)}</b></div>
    </div>
    <div style="text-align:right;font-size:10px;color:#475569;">
      Emitido: ${escHtml(m.fechaImpresion)}<br/>
      Fiscales: ${m.incluirFiscales ? 'Sí' : 'No'} · No Fiscales: ${m.incluirNoFiscales ? 'Sí' : 'No'}
    </div>
  </div>

  <div class="kpis">
    <div class="kpi"><small>Total Facturado</small><br/><b>Bs. ${fmtBs(r.totalFacturadoBs)}</b><br/><small>Ref. $${fmt2(r.totalFacturadoUSD)}</small></div>
    <div class="kpi"><small>Base / IVA / IGTF</small><br/><b>Bs. ${fmtBs(r.subtotalBs)}</b><br/><small>IVA Bs. ${fmtBs(r.ivaBs)} · IGTF Bs. ${fmtBs(r.igtfBs)}</small></div>
    <div class="kpi"><small>Crédito / Mixto / Anticipos</small><br/><b>$${fmt2(r.totalCreditoFinanciadoUSD)} Créd.</b><br/><small>Ant: $${fmt2(r.totalAnticiposAplicadosUSD)} · Vuelto Bs. ${fmtBs(r.totalVueltoBs)}</small></div>
    <div class="kpi"><small>Documentos</small><br/><b>${r.cantidadValidas ?? 0} Válidos</b><br/><small>Fisc: ${r.cantidadFiscales ?? 0} · NF: ${r.cantidadNoFiscales ?? 0} · Anul: ${r.cantidadAnuladas ?? 0}</small></div>
  </div>

  <h3>Desglose por Métodos de Pago (Neto Cobrado)</h3>
  <table>
    <thead>
      <tr><th>Método</th><th style="text-align:center;">Moneda</th><th style="text-align:right;">Ops</th><th style="text-align:right;">Monto Original</th><th style="text-align:right;">Total Bs.</th><th style="text-align:right;">Eq. USD</th></tr>
    </thead>
    <tbody>${metodosRows || '<tr><td colspan="6">Sin cobros registrados.</td></tr>'}</tbody>
  </table>

  ${productosSection}
  ${docsSection}
  ${arqueoSection}

  ${m.incluirFirmas ? `
    <div class="firmas">
      <div>______________________________<br/>Firma Cajero (${escHtml(m.usuariosTxt)})</div>
      <div>______________________________<br/>Firma Supervisor / Gerencia</div>
    </div>
  ` : ''}
</body>
</html>`;

  imprimirHtmlEnIframe(html);
}

export function descargarPdfReporteCaja(data, opciones = {}) {
  const m = obtenerMetaReporte(data, opciones);
  const r = m.res;
  const doc = new jsPDF({ orientation: 'portrait', unit: 'mm', format: 'letter' });

  doc.setFont('helvetica', 'bold');
  doc.setFontSize(11);
  doc.text(`${m.razon}${m.rif ? ` · RIF: ${m.rif}` : ''}`, 10, 10);
  doc.setFontSize(12);
  doc.setTextColor(30, 64, 175);
  doc.text(`${m.titulo} (${m.nivel})`, 10, 16);
  doc.setFont('helvetica', 'normal');
  doc.setFontSize(8.5);
  doc.setTextColor(71, 85, 105);
  doc.text(`Usuario(s): ${m.usuariosTxt} · Período: ${m.rangoTxt}`, 10, 21);
  doc.text(`Impreso: ${m.fechaImpresion}`, 10, 25.5);

  autoTable(doc, {
    startY: 29,
    margin: { left: 10, right: 10 },
    head: [['Docs Válidos', 'Anulados / NC', 'Base Bs.', 'IVA Bs.', 'IGTF Bs.', 'Total Bs.', 'Total USD', 'Crédito USD']],
    body: [[
      String(r.cantidadValidas ?? 0),
      `${r.cantidadAnuladas ?? 0} / ${r.cantidadNC ?? 0}`,
      fmtBs(r.subtotalBs),
      fmtBs(r.ivaBs),
      fmtBs(r.igtfBs),
      fmtBs(r.totalFacturadoBs),
      `$${fmt2(r.totalFacturadoUSD)}`,
      `$${fmt2(r.totalCreditoFinanciadoUSD)}`
    ]],
    styles: { fontSize: 8, cellPadding: 1.8 },
    headStyles: { fillColor: [226, 232, 240], textColor: [15, 23, 42] }
  });

  autoTable(doc, {
    startY: doc.lastAutoTable.finalY + 5,
    margin: { left: 10, right: 10 },
    head: [['Método de Pago', 'Moneda', 'Ops', 'Monto Original', 'Total Bs.', 'Eq. USD']],
    body: m.metodos.length > 0
      ? m.metodos.map((mp) => [
          etiquetaMetodo(mp.codigo, m.metodosActivos),
          mp.moneda,
          String(mp.cantidadOperaciones),
          mp.moneda === 'USD' ? `$${fmt2(mp.montoOriginal)}` : `Bs. ${fmtBs(mp.montoOriginal)}`,
          `Bs. ${fmtBs(mp.montoBs)}`,
          `$${fmt2(mp.montoUSD)}`
        ])
      : [['Sin cobros registrados', '', '', '', '', '']],
    styles: { fontSize: 8, cellPadding: 1.6 },
    headStyles: { fillColor: [226, 232, 240], textColor: [15, 23, 42] }
  });

  if (m.nivel === 'PRODUCTOS' || m.nivel === 'COMPLETO') {
    autoTable(doc, {
      startY: doc.lastAutoTable.finalY + 5,
      margin: { left: 10, right: 10 },
      head: [['Código', 'Producto', 'Categoría', 'Unidad', 'Cant.', 'Base Bs.', 'IVA Bs.', 'Total Bs.', 'USD']],
      body: m.productos.length > 0
        ? m.productos.map((p) => [
            p.codigoProd,
            p.descripcion,
            p.categoria,
            p.unidad,
            String(num(p.cantidadTotal)),
            fmtBs(p.subtotalBs),
            fmtBs(p.ivaBs),
            fmtBs(p.totalBs),
            `$${fmt2(p.totalUSD)}`
          ])
        : [['—', 'Sin ítems vendidos', '', '', '', '', '', '', '']],
      styles: { fontSize: 7.5, cellPadding: 1.4 },
      headStyles: { fillColor: [226, 232, 240], textColor: [15, 23, 42] }
    });
  }

  if (m.nivel === 'DOCUMENTOS' || m.nivel === 'COMPLETO') {
    autoTable(doc, {
      startY: doc.lastAutoTable.finalY + 5,
      margin: { left: 10, right: 10 },
      head: [['Fecha', 'Documento', 'Tipo', 'Cliente', 'Cajero', 'Condición', 'Método de Pago', 'Total Bs.', 'USD']],
      body: m.documentos.length > 0
        ? m.documentos.map((d) => {
            const mpInfo = formatearMetodoPagoDocumento(d, m.metodosActivos);
            const metodoCelda = mpInfo.referencias
              ? `${mpInfo.texto}\nRef: ${mpInfo.referencias}`
              : mpInfo.texto;
            return [
              fmtFechaHora(d.fechaVenta),
              `${d.tipoDocumento} ${d.numeroFactura}${d.isAnulada ? ' (ANUL)' : ''}`,
              d.esDocumentoFiscal ? 'Fiscal' : 'No Fiscal',
              `${d.clienteNombre} (${d.clienteRif})`,
              d.usuario,
              d.condicionPago,
              metodoCelda,
              fmtBs(d.totalBs),
              `$${fmt2(d.totalUSD)}`
            ];
          })
        : [['—', 'Sin documentos', '', '', '', '', '', '', '']],
      styles: { fontSize: 7, cellPadding: 1.3, overflow: 'linebreak' },
      headStyles: { fillColor: [226, 232, 240], textColor: [15, 23, 42] },
      columnStyles: {
        0: { cellWidth: 20 },
        1: { cellWidth: 21 },
        2: { cellWidth: 15 },
        3: { cellWidth: 33 },
        4: { cellWidth: 17 },
        5: { cellWidth: 16 },
        6: { cellWidth: 37 },
        7: { cellWidth: 21, halign: 'right' },
        8: { cellWidth: 15, halign: 'right' }
      }
    });
  }

  if (m.arqueo) {
    autoTable(doc, {
      startY: doc.lastAutoTable.finalY + 5,
      margin: { left: 10, right: 10 },
      head: [['Sesión', 'Cajero', 'Apertura', 'Cierre', 'Fondo USD', 'Fondo Bs.', 'Declarado USD', 'Dif. USD']],
      body: [[
        `#${m.arqueo.cajaSesionId}`,
        m.arqueo.usuario,
        fmtFechaHora(m.arqueo.fechaApertura),
        m.arqueo.fechaCierre ? fmtFechaHora(m.arqueo.fechaCierre) : 'Abierta',
        `$${fmt2(m.arqueo.montoInicialUSD)}`,
        fmtBs(m.arqueo.montoInicialBs),
        m.arqueo.montoCierreEfectivoUSD != null ? `$${fmt2(m.arqueo.montoCierreEfectivoUSD)}` : '—',
        m.arqueo.montoCierreEfectivoUSD != null ? `$${fmt2(m.arqueo.diferenciaEfectivoUSD)}` : '—'
      ]],
      styles: { fontSize: 7.5, cellPadding: 1.5 },
      headStyles: { fillColor: [226, 232, 240], textColor: [15, 23, 42] }
    });
  }

  const userSlug = String(m.usuariosTxt || 'todos').replace(/[^a-zA-Z0-9_-]/g, '_').slice(0, 24);
  const fechaSlug = new Date().toISOString().slice(0, 10).replace(/-/g, '');
  doc.save(`cierre_caja_${userSlug}_${fechaSlug}.pdf`);
}

const escaparCsv = (val) => {
  const s = String(val ?? '');
  if (s.includes(';') || s.includes('"') || s.includes('\n') || s.includes('\r')) {
    return `"${s.replace(/"/g, '""')}"`;
  }
  return s;
};

export function exportarCsvReporteCaja(data, opciones = {}) {
  const m = obtenerMetaReporte(data, opciones);
  const r = m.res;
  const filas = [
    ['REPORTE', m.titulo, 'NIVEL', m.nivel],
    ['EMPRESA', m.razon, 'RIF', m.rif],
    ['USUARIOS', m.usuariosTxt, 'PERIODO', m.rangoTxt],
    [],
    ['RESUMEN FACTURADO'],
    ['Validas', 'Fiscales', 'NoFiscales', 'Anuladas', 'NC', 'SubtotalBs', 'IvaBs', 'IgtfBs', 'TotalBs', 'TotalUSD', 'CreditoUSD', 'AnticiposUSD', 'VueltoBs'],
    [
      r.cantidadValidas ?? 0,
      r.cantidadFiscales ?? 0,
      r.cantidadNoFiscales ?? 0,
      r.cantidadAnuladas ?? 0,
      r.cantidadNC ?? 0,
      num(r.subtotalBs).toFixed(2),
      num(r.ivaBs).toFixed(2),
      num(r.igtfBs).toFixed(2),
      num(r.totalFacturadoBs).toFixed(2),
      num(r.totalFacturadoUSD).toFixed(2),
      num(r.totalCreditoFinanciadoUSD).toFixed(2),
      num(r.totalAnticiposAplicadosUSD).toFixed(2),
      num(r.totalVueltoBs).toFixed(2)
    ],
    [],
    ['METODOS DE PAGO'],
    ['Codigo', 'Metodo', 'Moneda', 'Operaciones', 'MontoOriginal', 'MontoBs', 'MontoUSD'],
    ...m.metodos.map((mp) => [
      mp.codigo,
      etiquetaMetodo(mp.codigo, m.metodosActivos),
      mp.moneda,
      mp.cantidadOperaciones,
      num(mp.montoOriginal).toFixed(2),
      num(mp.montoBs).toFixed(2),
      num(mp.montoUSD).toFixed(2)
    ])
  ];

  if (m.nivel === 'PRODUCTOS' || m.nivel === 'COMPLETO') {
    filas.push([], ['PRODUCTOS VENDIDOS'], ['Codigo', 'Descripcion', 'Categoria', 'Unidad', 'Cantidad', 'PrecioPromUSD', 'SubtotalBs', 'IvaBs', 'TotalBs', 'TotalUSD']);
    m.productos.forEach((p) => {
      filas.push([
        p.codigoProd,
        p.descripcion,
        p.categoria,
        p.unidad,
        num(p.cantidadTotal).toFixed(2),
        num(p.precioPromedioUSD).toFixed(2),
        num(p.subtotalBs).toFixed(2),
        num(p.ivaBs).toFixed(2),
        num(p.totalBs).toFixed(2),
        num(p.totalUSD).toFixed(2)
      ]);
    });
  }

  if (m.nivel === 'DOCUMENTOS' || m.nivel === 'COMPLETO') {
    filas.push([], ['DOCUMENTOS'], ['Fecha', 'Tipo', 'Numero', 'Control', 'Fiscal', 'Anulada', 'Usuario', 'Cliente', 'RIF', 'Condicion', 'MetodoPago', 'Referencias', 'TotalBs', 'TotalUSD']);
    m.documentos.forEach((d) => {
      const mpInfo = formatearMetodoPagoDocumento(d, m.metodosActivos);
      filas.push([
        fmtFechaHora(d.fechaVenta),
        d.tipoDocumento,
        d.numeroFactura,
        d.numeroControl || '',
        d.esDocumentoFiscal ? 'SI' : 'NO',
        d.isAnulada ? 'SI' : 'NO',
        d.usuario,
        d.clienteNombre,
        d.clienteRif,
        d.condicionPago,
        mpInfo.texto,
        mpInfo.referencias,
        num(d.totalBs).toFixed(2),
        num(d.totalUSD).toFixed(2)
      ]);
    });
  }

  const csv = '\uFEFF' + filas.map((row) => row.map(escaparCsv).join(';')).join('\r\n');
  const blob = new Blob([csv], { type: 'text/csv;charset=utf-8;' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  const userSlug = String(m.usuariosTxt || 'todos').replace(/[^a-zA-Z0-9_-]/g, '_').slice(0, 24);
  const fechaSlug = new Date().toISOString().slice(0, 10).replace(/-/g, '');
  a.href = url;
  a.download = `cierre_caja_${userSlug}_${fechaSlug}.csv`;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
}
