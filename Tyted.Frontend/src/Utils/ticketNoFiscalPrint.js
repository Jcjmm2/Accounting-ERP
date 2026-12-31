// Utilidades de impresión y PDF para ventas en modo TICKET_NO_FISCAL (Control Interno)
// en formato térmico 80 mm y Nota de Entrega en hoja blanca tamaño Carta.
// Regla normativa: NUNCA imprime la palabra "FACTURA" ni referencias tributarias SENIAT.
import { jsPDF } from 'jspdf';
import autoTable from 'jspdf-autotable';

const num = (v) => {
  const n = Number(v);
  return Number.isFinite(n) ? n : 0;
};

const round2 = (v) => Math.round(num(v) * 100) / 100;
const fmt2 = (v) => num(v).toFixed(2);

const fmtCant = (v) => {
  const n = num(v);
  return Number.isInteger(n) ? String(n) : n.toFixed(2).replace(/\.?0+$/, '');
};

const fmtBs = (v) =>
  new Intl.NumberFormat('de-DE', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2
  }).format(num(v));

const escHtml = (s) =>
  String(s ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

const extraerLista = (v) => (Array.isArray(v) ? v : (v?.$values || []));

const etiquetaMetodo = (m) => {
  const k = String(m || '').toUpperCase();
  if (k === 'EFECTIVO_USD') return 'Efectivo USD ($)';
  if (k === 'EFECTIVO_VES' || k === 'EFECTIVO_BS') return 'Efectivo Bs.';
  if (k === 'TRANSFERENCIA' || k === 'TRANSFERENCIA_VES') return 'Transferencia';
  if (k === 'PAGO_MOVIL') return 'Pago Móvil';
  if (k === 'PUNTO_VENTA' || k === 'TARJETA_DEBITO') return 'Punto de Venta';
  if (k === 'TARJETA_CREDITO') return 'Tarjeta de Crédito';
  if (k === 'BIOPAGO') return 'Biopago';
  if (k === 'ZELLE') return 'Zelle ($)';
  if (k === 'CASHEA') return 'Cashea';
  if (k === 'CREDITO') return 'Crédito';
  return m || 'Pago';
};

const imprimirEnIframe = (html) => {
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

  const limpiar = () => setTimeout(() => iframe.remove(), 1200);
  try {
    iframe.contentWindow?.focus();
    iframe.contentWindow?.print();
  } finally {
    limpiar();
  }
};

export function normalizarDatosNoFiscal({ venta, empresa, cliente, items = [], pagos = [], vueltoBs = 0 }) {
  const listaItemsRaw = extraerLista(items.length > 0 ? items : venta?.detalles);
  const listaPagosRaw = extraerLista(pagos.length > 0 ? pagos : venta?.pagos);
  const tasa = num(venta?.tasaDeCambio) || 1;
  const totalBs = num(venta?.totalAPagarMonedaExt || venta?.totalMonedaExt);
  const totalUsd = num(venta?.totalAPagarMonedaBase || venta?.totalMonedaBase);
  const fechaObj = new Date(venta?.fechaVenta || Date.now());
  const fechaTxt = Number.isNaN(fechaObj.getTime()) ? '' : fechaObj.toLocaleString('es-VE');

  const razonSocial = String(empresa?.razonSocial || empresa?.nombre || 'COMERCIO');
  const rifEmpresa = String(empresa?.rif || empresa?.RIF || '').trim();
  const direccionEmpresa = String(empresa?.direccion || '').trim();
  const telefonoEmpresa = String(empresa?.telefono || '').trim();
  const emailEmpresa = String(empresa?.email || '').trim();

  const cliObj = cliente || venta?.cliente || {};
  const cliNombre = String(cliObj?.nombre || 'CLIENTE EVENTUAL').trim();
  const cliRifRaw = String(cliObj?.rif || 'V000000000').trim().toUpperCase();
  const cliRif = cliRifRaw === 'V000000000' ? 'V-00000000-0' : cliRifRaw;
  const cliDireccion = String(cliObj?.direccion || '').trim();
  const cliTelefono = String(cliObj?.telefono || '').trim();
  const numDoc = String(venta?.numeroFactura || 'NF-00000001');

  const filas = listaItemsRaw.map((it, idx) => {
    const codigo = String(it.codigoProd || it.producto?.codigoProd || '').trim();
    const descripcion = String(it.descripcionCorta || it.descripcionSnapshot || it.descripcion || codigo || 'ITEM').trim();
    const unidad = String(it.nombreUnidad || it.unidad || 'UND').trim();
    const cantidad = num(it.cantidad);
    const pUnitBs = num(it.precioUnitarioMonedaExt) || round2(num(it.precioUnitarioMonedaBase) * tasa);
    const subBs = num(it.subtotalLineaMonedaExt) || round2(pUnitBs * cantidad);
    const porcentajeIva = num(it.tasaIVA ?? it.porcentajeIva);
    const ivaBsLine = num(it.ivaLineaMonedaExt);
    const totBs = num(it.totalLineaMonedaExt) || round2(subBs + ivaBsLine);
    const pUnitUsd = num(it.precioUnitarioMonedaBase) || (tasa > 0 ? pUnitBs / tasa : 0);
    const subUsd = num(it.subtotalLineaMonedaBase) || round2(pUnitUsd * cantidad);
    const totUsd = num(it.totalLineaMonedaBase) || (tasa > 0 ? totBs / tasa : 0);
    return {
      idx: idx + 1,
      codigo,
      descripcion,
      unidad,
      cantidad,
      porcentajeIva,
      pUnitBs,
      subBs,
      ivaBs: ivaBsLine,
      totBs,
      pUnitUsd,
      subUsd,
      totUsd
    };
  });

  const subtotalBsCalc = round2(filas.reduce((s, f) => s + f.subBs, 0));
  const subtotalBs = venta?.subtotalMonedaExt != null ? num(venta.subtotalMonedaExt) : subtotalBsCalc;
  const ivaBs = venta?.ivaMonedaExt != null ? num(venta.ivaMonedaExt) : Math.max(0, round2(totalBs - subtotalBs));
  const subtotalUsdCalc = round2(filas.reduce((s, f) => s + f.subUsd, 0));
  const subtotalUsd = venta?.subtotalMonedaBase != null ? num(venta.subtotalMonedaBase) : subtotalUsdCalc;
  const ivaUsd = venta?.ivaMonedaBase != null ? num(venta.ivaMonedaBase) : Math.max(0, round2(totalUsd - subtotalUsd));

  const tasasGravadas = Array.from(new Set(filas.filter((f) => f.porcentajeIva > 0).map((f) => f.porcentajeIva)));
  const etiquetaIva = ivaBs <= 0.005
    ? 'IVA (Exento)'
    : (tasasGravadas.length === 1 ? `IVA ${tasasGravadas[0]}%` : 'IVA');

  const pagosNorm = listaPagosRaw.map((p) => {
    const montoBs = num(p.montoMonedaExt) || (num(p.montoMonedaBase) * tasa);
    const montoUsd = num(p.montoMonedaBase) || (tasa > 0 ? montoBs / tasa : 0);
    return {
      metodoLabel: etiquetaMetodo(p.metodoPago),
      referencia: String(p.referencia || '').trim(),
      montoBs,
      montoUsd
    };
  });

  return {
    numDoc,
    fechaTxt,
    tasa,
    subtotalBs,
    ivaBs,
    etiquetaIva,
    totalBs,
    subtotalUsd,
    ivaUsd,
    totalUsd,
    vueltoBs: num(vueltoBs),
    esCredito: Boolean(venta?.esCredito),
    esMixta: Boolean(venta?.esVentaMixta),
    usuarioCajero: String(venta?.usuario || venta?.cajero || '').trim(),
    observaciones: String(venta?.observaciones || '').trim(),
    empresa: {
      razonSocial,
      rif: rifEmpresa,
      direccion: direccionEmpresa,
      telefono: telefonoEmpresa,
      email: emailEmpresa
    },
    cliente: {
      nombre: cliNombre,
      rif: cliRif,
      direccion: cliDireccion,
      telefono: cliTelefono
    },
    items: filas,
    pagos: pagosNorm
  };
}

export function construirLineasNoFiscalHka80({ venta, empresa, cliente, items = [], pagos = [], vueltoBs = 0 }) {
  const d = normalizarDatosNoFiscal({ venta, empresa, cliente, items, pagos, vueltoBs });
  const lineas = [
    'DOCUMENTO NO FISCAL - CONTROL INTERNO',
    d.empresa.razonSocial.slice(0, 36),
    `COMPROBANTE: ${d.numDoc}`,
    `FECHA: ${d.fechaTxt}`,
    `CLIENTE: ${d.cliente.nombre.slice(0, 28)}`,
    '------------------------------------'
  ];

  d.items.forEach((it) => {
    lineas.push(`${fmtCant(it.cantidad)}x ${it.descripcion.slice(0, 24)}`);
    lineas.push(`   ${fmtBs(it.pUnitBs)} -> Bs. ${fmtBs(it.subBs)}`);
  });

  lineas.push('------------------------------------');
  lineas.push(`SUBTOTAL BS.: ${fmtBs(d.subtotalBs)}`);
  lineas.push(`${d.etiquetaIva.toUpperCase()} BS.: ${fmtBs(d.ivaBs)}`);
  lineas.push(`TOTAL A PAGAR BS.: ${fmtBs(d.totalBs)}`);
  lineas.push(`REF. USD (BCV ${d.tasa.toFixed(4)}): $${fmt2(d.totalUsd)}`);

  d.pagos.forEach((p) => {
    lineas.push(`${p.metodoLabel}: Bs ${fmtBs(p.montoBs)}`);
  });

  if (d.vueltoBs > 0.01) {
    lineas.push(`VUELTO BS.: ${fmtBs(d.vueltoBs)}`);
  }

  lineas.push('NO VALIDO PARA CREDITO FISCAL SENIAT');
  return lineas;
}

export function imprimirTicketNoFiscal80mm(params) {
  const d = normalizarDatosNoFiscal(params);

  const filasHtml = d.items.map((it) => `
    <tr>
      <td style="padding:2px 0;">
        <div style="font-weight:bold;">${escHtml(it.descripcion)}</div>
        <div style="font-size:10px;color:#333;">${fmtCant(it.cantidad)} x Bs. ${fmtBs(it.pUnitBs)} (s/IVA)</div>
      </td>
      <td style="text-align:right;vertical-align:top;padding:2px 0;white-space:nowrap;">Bs. ${fmtBs(it.subBs)}</td>
    </tr>
  `).join('');

  const pagosHtml = d.esCredito
    ? `<div><b>Condición:</b> Crédito / Por Cobrar</div>`
    : d.pagos.map((p) => `
      <div style="display:flex;justify-content:space-between;">
        <span>${escHtml(p.metodoLabel)}</span>
        <span>Bs. ${fmtBs(p.montoBs)} ($${fmt2(p.montoUsd)})</span>
      </div>
    `).join('');

  const html = `<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <title>Ticket No Fiscal ${escHtml(d.numDoc)}</title>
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
      font-size: 11px;
      text-align: center;
    }
    .sep { border-top: 1px dashed #000; margin: 6px 0; }
    table { width: 100%; border-collapse: collapse; font-size: 11px; }
  </style>
</head>
<body>
  <div class="banner">DOCUMENTO NO FISCAL — CONTROL INTERNO</div>
  <div class="center">
    <div style="font-weight:bold;font-size:12px;">${escHtml(d.empresa.razonSocial)}</div>
    ${d.empresa.rif ? `<div>ID: ${escHtml(d.empresa.rif)}</div>` : ''}
    ${d.empresa.direccion ? `<div style="font-size:10px;">${escHtml(d.empresa.direccion)}</div>` : ''}
  </div>
  <div class="sep"></div>
  <div><b>Comprobante N°:</b> ${escHtml(d.numDoc)}</div>
  <div><b>Fecha:</b> ${escHtml(d.fechaTxt)}</div>
  <div><b>Cliente:</b> ${escHtml(d.cliente.nombre)}</div>
  <div><b>C.I./ID:</b> ${escHtml(d.cliente.rif)}</div>
  <div class="sep"></div>
  <table>
    <tbody>${filasHtml}</tbody>
  </table>
  <div class="sep"></div>
  <div style="display:flex;justify-content:space-between;font-size:11px;">
    <span>SubTotal Bs.:</span>
    <span>Bs. ${fmtBs(d.subtotalBs)}</span>
  </div>
  <div style="display:flex;justify-content:space-between;font-size:11px;">
    <span>${escHtml(d.etiquetaIva)} Bs.:</span>
    <span>Bs. ${fmtBs(d.ivaBs)}</span>
  </div>
  <div style="display:flex;justify-content:space-between;font-size:13px;font-weight:bold;margin-top:2px;">
    <span>TOTAL A PAGAR:</span>
    <span>Bs. ${fmtBs(d.totalBs)}</span>
  </div>
  <div style="display:flex;justify-content:space-between;font-size:10px;">
    <span>Ref. USD (BCV ${d.tasa.toFixed(4)}):</span>
    <span>$ ${fmt2(d.totalUsd)}</span>
  </div>
  <div class="sep"></div>
  <div style="font-size:10px;">
    <b>Forma de Pago:</b>
    ${pagosHtml}
    ${d.vueltoBs > 0.01 ? `<div style="display:flex;justify-content:space-between;font-weight:bold;margin-top:2px;"><span>Vuelto:</span><span>Bs. ${fmtBs(d.vueltoBs)}</span></div>` : ''}
  </div>
  <div class="sep"></div>
  <div class="center" style="font-size:10px;">
    Comprobante interno sin validez fiscal.<br/>
    No válido como crédito fiscal ni sustituye documento oficial.
  </div>
</body>
</html>`;

  imprimirEnIframe(html);
}

/**
 * Imprime la Nota de Entrega de Control Interno en hoja blanca tamaño Carta (Letter).
 */
export function imprimirNotaEntregaCartaNoFiscal(params) {
  const d = normalizarDatosNoFiscal(params);
  const condicionTxt = d.esCredito ? 'Crédito / Por Cobrar' : (d.esMixta ? 'Mixta (Inicial + Saldo)' : 'Contado');

  const filasHtml = d.items.map((it) => `
    <tr>
      <td style="text-align:center;">${it.idx}</td>
      <td>${escHtml(it.codigo || '—')}</td>
      <td><b>${escHtml(it.descripcion)}</b></td>
      <td style="text-align:center;">${escHtml(it.unidad)}</td>
      <td style="text-align:right;">${fmtCant(it.cantidad)}</td>
      <td style="text-align:right;">${fmtBs(it.pUnitBs)}</td>
      <td style="text-align:right;"><b>${fmtBs(it.subBs)}</b></td>
    </tr>
  `).join('');

  const pagosHtml = d.esCredito
    ? `<tr><td colspan="4">Operación registrada a <b>Crédito / Cuenta por Cobrar</b> (Control Interno).</td></tr>`
    : (d.pagos.length === 0
      ? `<tr><td colspan="4">Sin registro de pago inmediato.</td></tr>`
      : d.pagos.map((p) => `
          <tr>
            <td>${escHtml(p.metodoLabel)}</td>
            <td>${escHtml(p.referencia || '—')}</td>
            <td style="text-align:right;">Bs. ${fmtBs(p.montoBs)}</td>
            <td style="text-align:right;">$ ${fmt2(p.montoUsd)}</td>
          </tr>
        `).join(''));

  const html = `<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <title>Nota de Entrega ${escHtml(d.numDoc)}</title>
  <style>
    @page { size: letter portrait; margin: 12mm; }
    * { box-sizing: border-box; }
    body {
      margin: 0;
      font-family: Arial, Helvetica, sans-serif;
      font-size: 11px;
      color: #111827;
      background: #fff;
      line-height: 1.38;
    }
    .top-banner {
      border: 1.5px solid #1e293b;
      background: #f8fafc;
      padding: 8px 12px;
      text-align: center;
      margin-bottom: 12px;
      border-radius: 4px;
    }
    .top-banner .titulo {
      font-size: 15px;
      font-weight: 700;
      letter-spacing: 0.6px;
      color: #0f172a;
    }
    .top-banner .sub {
      font-size: 9.5px;
      color: #475569;
      margin-top: 2px;
      font-weight: 600;
    }
    .grid-2 {
      display: grid;
      grid-template-columns: 1.25fr 1fr;
      gap: 10px;
      margin-bottom: 10px;
    }
    .box {
      border: 1px solid #cbd5e1;
      border-radius: 4px;
      padding: 8px 10px;
    }
    .box-title {
      font-size: 9.5px;
      text-transform: uppercase;
      letter-spacing: 0.5px;
      color: #475569;
      font-weight: 700;
      border-bottom: 1px solid #e2e8f0;
      padding-bottom: 3px;
      margin-bottom: 5px;
    }
    table.items {
      width: 100%;
      border-collapse: collapse;
      margin-top: 8px;
      font-size: 10.5px;
    }
    table.items th {
      background: #f1f5f9;
      color: #0f172a;
      border-top: 1px solid #94a3b8;
      border-bottom: 1px solid #94a3b8;
      padding: 6px 5px;
      text-align: left;
      font-weight: 700;
    }
    table.items td {
      border-bottom: 1px solid #e2e8f0;
      padding: 5px;
      vertical-align: top;
    }
    .bottom-grid {
      display: grid;
      grid-template-columns: 1.35fr 1fr;
      gap: 12px;
      margin-top: 12px;
      align-items: start;
    }
    table.pagos {
      width: 100%;
      border-collapse: collapse;
      font-size: 10px;
    }
    table.pagos th, table.pagos td {
      padding: 3.5px 4px;
      border-bottom: 1px solid #e2e8f0;
      text-align: left;
    }
    .totales-box {
      border: 1.5px solid #0f172a;
      border-radius: 4px;
      padding: 8px 10px;
      background: #f8fafc;
    }
    .tot-row {
      display: flex;
      justify-content: space-between;
      padding: 3px 0;
    }
    .tot-main {
      font-size: 14px;
      font-weight: 700;
      border-bottom: 1px solid #cbd5e1;
      padding-bottom: 5px;
      margin-bottom: 4px;
    }
    .firmas {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 36px;
      margin-top: 34px;
    }
    .firma-linea {
      border-top: 1px solid #334155;
      padding-top: 4px;
      text-align: center;
      font-size: 10px;
      color: #334155;
    }
    .footer-legal {
      margin-top: 16px;
      padding-top: 6px;
      border-top: 1px dashed #94a3b8;
      text-align: center;
      font-size: 9.5px;
      color: #475569;
    }
  </style>
</head>
<body>
  <div class="top-banner">
    <div class="titulo">NOTA DE ENTREGA — CONTROL INTERNO</div>
    <div class="sub">DOCUMENTO INTERNO SIN VALIDEZ FISCAL · NO SUSTITUYE DOCUMENTO TRIBUTARIO OFICIAL</div>
  </div>

  <div class="grid-2">
    <div class="box">
      <div class="box-title">Emisor</div>
      <div style="font-size:13px;font-weight:700;">${escHtml(d.empresa.razonSocial)}</div>
      ${d.empresa.rif ? `<div><b>ID:</b> ${escHtml(d.empresa.rif)}</div>` : ''}
      ${d.empresa.direccion ? `<div><b>Dirección:</b> ${escHtml(d.empresa.direccion)}</div>` : ''}
      ${d.empresa.telefono ? `<div><b>Teléfono:</b> ${escHtml(d.empresa.telefono)}</div>` : ''}
    </div>
    <div class="box">
      <div class="box-title">Datos del Comprobante Interno</div>
      <div><b>Nota de Entrega N°:</b> <span style="font-size:12.5px;font-weight:700;">${escHtml(d.numDoc)}</span></div>
      <div><b>Fecha de Emisión:</b> ${escHtml(d.fechaTxt)}</div>
      <div><b>Condición:</b> ${escHtml(condicionTxt)}</div>
      <div><b>Tasa Ref. BCV:</b> ${d.tasa.toFixed(4)} Bs./$</div>
      ${d.usuarioCajero ? `<div><b>Emitido por:</b> ${escHtml(d.usuarioCajero)}</div>` : ''}
    </div>
  </div>

  <div class="box">
    <div class="box-title">Destinatario / Cliente</div>
    <div style="display:flex;justify-content:space-between;flex-wrap:wrap;gap:8px;">
      <div><b>Nombre / Razón:</b> ${escHtml(d.cliente.nombre)}</div>
      <div><b>C.I. / ID:</b> ${escHtml(d.cliente.rif)}</div>
      ${d.cliente.telefono ? `<div><b>Tel.:</b> ${escHtml(d.cliente.telefono)}</div>` : ''}
    </div>
    ${d.cliente.direccion ? `<div style="margin-top:3px;"><b>Dirección:</b> ${escHtml(d.cliente.direccion)}</div>` : ''}
  </div>

  <table class="items">
    <thead>
      <tr>
        <th style="width:28px;text-align:center;">#</th>
        <th style="width:82px;">Código</th>
        <th>Descripción del Artículo / Servicio</th>
        <th style="width:65px;text-align:center;">Unidad</th>
        <th style="width:55px;text-align:right;">Cant.</th>
        <th style="width:92px;text-align:right;">P. Base s/IVA (Bs.)</th>
        <th style="width:102px;text-align:right;">Subtotal s/IVA (Bs.)</th>
      </tr>
    </thead>
    <tbody>
      ${filasHtml}
    </tbody>
  </table>

  <div class="bottom-grid">
    <div class="box">
      <div class="box-title">Detalle de Pagos (Control Interno)</div>
      <table class="pagos">
        <thead>
          <tr>
            <th>Forma de Pago</th>
            <th>Referencia</th>
            <th style="text-align:right;">Monto Bs.</th>
            <th style="text-align:right;">Ref. USD</th>
          </tr>
        </thead>
        <tbody>
          ${pagosHtml}
        </tbody>
      </table>
      ${d.vueltoBs > 0.01 ? `<div style="margin-top:6px;text-align:right;font-weight:700;">Vuelto entregado: Bs. ${fmtBs(d.vueltoBs)}</div>` : ''}
    </div>

    <div class="totales-box">
      <div class="tot-row" style="font-size:11px;color:#334155;">
        <span>SubTotal Bs.:</span>
        <span>Bs. ${fmtBs(d.subtotalBs)}</span>
      </div>
      <div class="tot-row" style="font-size:11px;color:#334155;">
        <span>${escHtml(d.etiquetaIva)}:</span>
        <span>Bs. ${fmtBs(d.ivaBs)}</span>
      </div>
      <div class="tot-row tot-main" style="border-top:1px solid #cbd5e1;margin-top:3px;padding-top:5px;">
        <span>TOTAL A PAGAR:</span>
        <span>Bs. ${fmtBs(d.totalBs)}</span>
      </div>
      <div class="tot-row" style="font-size:11px;color:#334155;">
        <span>Ref. Divisa (BCV ${d.tasa.toFixed(4)}):</span>
        <b>$ ${fmt2(d.totalUsd)}</b>
      </div>
      <div class="tot-row" style="font-size:10px;color:#64748b;">
        <span>Ítems entregados:</span>
        <span>${d.items.length} línea(s)</span>
      </div>
    </div>
  </div>

  <div class="firmas">
    <div class="firma-linea">
      <b>Entregado por</b><br/>
      Nombre / Firma y Sello
    </div>
    <div class="firma-linea">
      <b>Recibido Conforme</b><br/>
      Nombre, C.I. y Firma
    </div>
  </div>

  <div class="footer-legal">
    NOTA DE ENTREGA — CONTROL INTERNO. Documento interno de control de despacho e inventario sin validez fiscal.
    No válido como crédito fiscal ni sustituye documento oficial ante el SENIAT.
  </div>
</body>
</html>`;

  imprimirEnIframe(html);
}

/**
 * Genera y descarga el PDF oficial de Nota de Entrega — Control Interno en tamaño Carta.
 */
export function descargarPdfNotaEntregaCartaNoFiscal(params) {
  const d = normalizarDatosNoFiscal(params);
  const condicionTxt = d.esCredito ? 'Crédito / Por Cobrar' : (d.esMixta ? 'Mixta (Inicial + Saldo)' : 'Contado');

  const doc = new jsPDF({
    orientation: 'portrait',
    unit: 'mm',
    format: 'letter'
  });

  const margen = 12;
  const anchoUtil = 215.9 - margen * 2;
  let y = 12;

  // Encabezado principal
  doc.setDrawColor(30, 41, 59);
  doc.setFillColor(248, 250, 252);
  doc.roundedRect(margen, y, anchoUtil, 15, 1.5, 1.5, 'FD');
  doc.setFont('helvetica', 'bold');
  doc.setFontSize(13);
  doc.setTextColor(15, 23, 42);
  doc.text('NOTA DE ENTREGA — CONTROL INTERNO', 107.95, y + 6.5, { align: 'center' });
  doc.setFont('helvetica', 'normal');
  doc.setFontSize(8.5);
  doc.setTextColor(71, 85, 105);
  doc.text('DOCUMENTO INTERNO SIN VALIDEZ FISCAL · NO SUSTITUYE DOCUMENTO TRIBUTARIO OFICIAL', 107.95, y + 11.8, { align: 'center' });
  y += 19;

  // Bloques Emisor y Comprobante
  const anchoColIzq = anchoUtil * 0.56;
  const anchoColDer = anchoUtil - anchoColIzq - 4;
  const boxH = 26;

  doc.setDrawColor(203, 213, 225);
  doc.rect(margen, y, anchoColIzq, boxH);
  doc.rect(margen + anchoColIzq + 4, y, anchoColDer, boxH);

  doc.setFont('helvetica', 'bold');
  doc.setFontSize(8);
  doc.setTextColor(71, 85, 105);
  doc.text('EMISOR', margen + 3, y + 4.5);
  doc.text('COMPROBANTE INTERNO', margen + anchoColIzq + 7, y + 4.5);

  doc.setTextColor(17, 24, 39);
  doc.setFontSize(10);
  doc.text(d.empresa.razonSocial.slice(0, 46), margen + 3, y + 9.5);
  doc.setFont('helvetica', 'normal');
  doc.setFontSize(8.5);
  if (d.empresa.rif) doc.text(`ID: ${d.empresa.rif}`, margen + 3, y + 14);
  if (d.empresa.direccion) {
    const dirLines = doc.splitTextToSize(`Dir.: ${d.empresa.direccion}`, anchoColIzq - 6).slice(0, 2);
    doc.text(dirLines, margen + 3, y + 18.2);
  }

  const xDer = margen + anchoColIzq + 7;
  doc.setFont('helvetica', 'bold');
  doc.setFontSize(9.5);
  doc.text(`Nota N°: ${d.numDoc}`, xDer, y + 9.5);
  doc.setFont('helvetica', 'normal');
  doc.setFontSize(8.5);
  doc.text(`Fecha: ${d.fechaTxt}`, xDer, y + 14);
  doc.text(`Condición: ${condicionTxt}`, xDer, y + 18.5);
  doc.text(`Tasa Ref. BCV: ${d.tasa.toFixed(4)} Bs./$`, xDer, y + 23);
  y += boxH + 3;

  // Bloque Cliente
  const hCli = d.cliente.direccion ? 15 : 11;
  doc.rect(margen, y, anchoUtil, hCli);
  doc.setFont('helvetica', 'bold');
  doc.setFontSize(8.5);
  doc.text(`DESTINATARIO / CLIENTE: ${d.cliente.nombre.slice(0, 52)}`, margen + 3, y + 5);
  doc.setFont('helvetica', 'normal');
  doc.text(`C.I. / ID: ${d.cliente.rif}${d.cliente.telefono ? `   ·   Tel.: ${d.cliente.telefono}` : ''}`, margen + 3, y + 9.2);
  if (d.cliente.direccion) {
    doc.text(`Dirección: ${d.cliente.direccion.slice(0, 95)}`, margen + 3, y + 13.2);
  }
  y += hCli + 4;

  // Tabla de Ítems
  autoTable(doc, {
    startY: y,
    margin: { left: margen, right: margen },
    theme: 'grid',
    headStyles: { fillColor: [241, 245, 249], textColor: [15, 23, 42], fontStyle: 'bold', fontSize: 8.5, lineColor: [148, 163, 184] },
    bodyStyles: { fontSize: 8.5, textColor: [17, 24, 39], lineColor: [226, 232, 240] },
    head: [['#', 'Código', 'Descripción', 'Unidad', 'Cant.', 'P. Base s/IVA (Bs.)', 'Subtotal s/IVA (Bs.)']],
    body: d.items.map((it) => [
      String(it.idx),
      it.codigo || '—',
      it.descripcion,
      it.unidad,
      fmtCant(it.cantidad),
      fmtBs(it.pUnitBs),
      fmtBs(it.subBs)
    ]),
    columnStyles: {
      0: { halign: 'center', cellWidth: 9 },
      1: { cellWidth: 24 },
      2: { cellWidth: 'auto' },
      3: { halign: 'center', cellWidth: 18 },
      4: { halign: 'right', cellWidth: 15 },
      5: { halign: 'right', cellWidth: 28 },
      6: { halign: 'right', cellWidth: 30, fontStyle: 'bold' }
    }
  });

  y = (doc.lastAutoTable?.finalY || y + 30) + 5;
  if (y > 225) {
    doc.addPage();
    y = 14;
  }

  // Totales y Forma de Pago
  const pagosRows = d.esCredito
    ? [['Crédito / Cuenta por Cobrar', '—', `Bs. ${fmtBs(d.totalBs)}`, `$ ${fmt2(d.totalUsd)}`]]
    : (d.pagos.length > 0
      ? d.pagos.map((p) => [p.metodoLabel, p.referencia || '—', `Bs. ${fmtBs(p.montoBs)}`, `$ ${fmt2(p.montoUsd)}`])
      : [['Sin registro de pago inmediato', '—', '—', '—']]);

  autoTable(doc, {
    startY: y,
    margin: { left: margen, right: margen + 72 },
    theme: 'plain',
    headStyles: { fillColor: [248, 250, 252], textColor: [71, 85, 105], fontStyle: 'bold', fontSize: 8 },
    bodyStyles: { fontSize: 8, textColor: [17, 24, 39] },
    head: [['Forma de Pago', 'Referencia', 'Monto Bs.', 'Ref. USD']],
    body: pagosRows,
    columnStyles: {
      2: { halign: 'right' },
      3: { halign: 'right' }
    }
  });

  const yPagosFin = doc.lastAutoTable?.finalY || y + 14;

  // Caja de Total a la derecha
  const xTot = 215.9 - margen - 68;
  const hTot = d.vueltoBs > 0.01 ? 33 : 28;
  doc.setDrawColor(15, 23, 42);
  doc.setFillColor(248, 250, 252);
  doc.roundedRect(xTot, y, 68, hTot, 1.5, 1.5, 'FD');
  doc.setFont('helvetica', 'normal');
  doc.setFontSize(8.5);
  doc.setTextColor(51, 65, 85);
  doc.text('SubTotal Bs.:', xTot + 3, y + 5.5);
  doc.text(`Bs. ${fmtBs(d.subtotalBs)}`, xTot + 65, y + 5.5, { align: 'right' });
  doc.text(`${d.etiquetaIva}:`, xTot + 3, y + 10.5);
  doc.text(`Bs. ${fmtBs(d.ivaBs)}`, xTot + 65, y + 10.5, { align: 'right' });
  doc.setDrawColor(203, 213, 225);
  doc.line(xTot + 3, y + 12.5, xTot + 65, y + 12.5);
  doc.setFont('helvetica', 'bold');
  doc.setFontSize(10.5);
  doc.setTextColor(15, 23, 42);
  doc.text('TOTAL A PAGAR:', xTot + 3, y + 17.5);
  doc.text(`Bs. ${fmtBs(d.totalBs)}`, xTot + 65, y + 17.5, { align: 'right' });
  doc.setFont('helvetica', 'normal');
  doc.setFontSize(8.5);
  doc.setTextColor(51, 65, 85);
  doc.text(`Ref. USD (BCV ${d.tasa.toFixed(4)}):`, xTot + 3, y + 23);
  doc.setFont('helvetica', 'bold');
  doc.text(`$ ${fmt2(d.totalUsd)}`, xTot + 65, y + 23, { align: 'right' });
  if (d.vueltoBs > 0.01) {
    doc.setFont('helvetica', 'normal');
    doc.setFontSize(8.2);
    doc.text(`Vuelto: Bs. ${fmtBs(d.vueltoBs)}`, xTot + 65, y + 28.5, { align: 'right' });
  }

  const yFirmas = Math.max(yPagosFin, y + hTot + 2) + 18;
  doc.setDrawColor(71, 85, 105);
  doc.line(margen + 10, yFirmas, margen + 78, yFirmas);
  doc.line(215.9 - margen - 78, yFirmas, 215.9 - margen - 10, yFirmas);
  doc.setFont('helvetica', 'bold');
  doc.setFontSize(8.5);
  doc.setTextColor(51, 65, 85);
  doc.text('Entregado por (Firma y Sello)', margen + 44, yFirmas + 4.5, { align: 'center' });
  doc.text('Recibido Conforme (Nombre, C.I. y Firma)', 215.9 - margen - 44, yFirmas + 4.5, { align: 'center' });

  doc.setFont('helvetica', 'normal');
  doc.setFontSize(7.8);
  doc.setTextColor(100, 116, 139);
  doc.text(
    'NOTA DE ENTREGA — CONTROL INTERNO. Sin validez fiscal; no sustituye factura ni comprobante tributario oficial.',
    107.95,
    269,
    { align: 'center' }
  );

  const nombreArchivo = `Nota_Entrega_${String(d.numDoc || 'NF').replace(/[^A-Za-z0-9_-]/g, '_')}.pdf`;
  doc.save(nombreArchivo);
}
