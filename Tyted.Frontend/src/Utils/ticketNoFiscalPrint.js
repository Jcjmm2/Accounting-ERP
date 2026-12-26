// Comprobante térmico 80 mm para ventas en modo TICKET_NO_FISCAL (Control Interno).
// Nunca imprime la palabra "FACTURA" ni subtítulos tributarios SENIAT.

const num = (v) => {
  const n = Number(v);
  return Number.isFinite(n) ? n : 0;
};

const fmt2 = (v) => num(v).toFixed(2);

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
  if (k === 'TRANSFERENCIA') return 'Transferencia';
  if (k === 'PAGO_MOVIL') return 'Pago Móvil';
  if (k === 'PUNTO_VENTA') return 'Punto de Venta';
  if (k === 'ZELLE') return 'Zelle ($)';
  if (k === 'CREDITO') return 'Crédito';
  return m || 'Pago';
};

export function construirLineasNoFiscalHka80({ venta, empresa, cliente, items = [], pagos = [], vueltoBs = 0 }) {
  const razon = String(empresa?.razonSocial || empresa?.nombre || 'COMERCIO').slice(0, 36);
  const numDoc = String(venta?.numeroFactura || 'NF-00000001');
  const tasa = num(venta?.tasaDeCambio) || 1;
  const totalBs = num(venta?.totalAPagarMonedaExt || venta?.totalMonedaExt);
  const totalUsd = num(venta?.totalAPagarMonedaBase || venta?.totalMonedaBase);
  const cliNom = String(cliente?.nombre || venta?.cliente?.nombre || 'CLIENTE EVENTUAL').slice(0, 28);

  const lineas = [
    'DOCUMENTO NO FISCAL - CONTROL INTERNO',
    razon,
    `COMPROBANTE: ${numDoc}`,
    `FECHA: ${new Date(venta?.fechaVenta || Date.now()).toLocaleString('es-VE')}`,
    `CLIENTE: ${cliNom}`,
    '------------------------------------'
  ];

  extraerLista(items).forEach((it) => {
    const desc = String(it.descripcionCorta || it.descripcionSnapshot || it.descripcion || it.codigoProd || 'ITEM').slice(0, 24);
    const cant = num(it.cantidad);
    const totLineaBs = num(it.totalLineaMonedaExt) || num(it.subtotalLineaMonedaExt) || (num(it.precioUnitarioMonedaBase) * cant * tasa);
    lineas.push(`${cant}x ${desc}`);
    lineas.push(`   Bs. ${fmtBs(totLineaBs)}`);
  });

  lineas.push('------------------------------------');
  lineas.push(`TOTAL BS.: ${fmtBs(totalBs)}`);
  lineas.push(`REF. USD (BCV ${tasa.toFixed(4)}): $${fmt2(totalUsd)}`);

  extraerLista(pagos).forEach((p) => {
    const mBs = num(p.montoMonedaExt) || (num(p.montoMonedaBase) * tasa);
    lineas.push(`${etiquetaMetodo(p.metodoPago)}: Bs ${fmtBs(mBs)}`);
  });

  if (num(vueltoBs) > 0.01) {
    lineas.push(`VUELTO BS.: ${fmtBs(vueltoBs)}`);
  }

  lineas.push('NO VALIDO PARA CREDITO FISCAL SENIAT');
  return lineas;
}

export function imprimirTicketNoFiscal80mm({
  venta,
  empresa,
  cliente,
  items = [],
  pagos = [],
  vueltoBs = 0
}) {
  const listaItems = extraerLista(items.length > 0 ? items : venta?.detalles);
  const listaPagos = extraerLista(pagos.length > 0 ? pagos : venta?.pagos);
  const tasa = num(venta?.tasaDeCambio) || 1;
  const totalBs = num(venta?.totalAPagarMonedaExt || venta?.totalMonedaExt);
  const totalUsd = num(venta?.totalAPagarMonedaBase || venta?.totalMonedaBase);
  const fechaTxt = new Date(venta?.fechaVenta || Date.now()).toLocaleString('es-VE');
  const razon = escHtml(empresa?.razonSocial || empresa?.nombre || 'COMERCIO');
  const rifEmp = escHtml(empresa?.rif || '');
  const dirEmp = escHtml(empresa?.direccion || '');
  const cliNombre = escHtml(cliente?.nombre || venta?.cliente?.nombre || 'CLIENTE EVENTUAL');
  const cliRifRaw = String(cliente?.rif || venta?.cliente?.rif || 'V000000000').trim().toUpperCase();
  const cliRif = escHtml(cliRifRaw === 'V000000000' ? 'V-00000000-0' : cliRifRaw);
  const numDoc = escHtml(venta?.numeroFactura || 'NF-00000001');

  const filasHtml = listaItems.map((it) => {
    const desc = escHtml(it.descripcionCorta || it.descripcionSnapshot || it.descripcion || it.codigoProd || 'ITEM');
    const cant = num(it.cantidad);
    const pUnitBs = num(it.precioUnitarioMonedaExt) || (num(it.precioUnitarioMonedaBase) * tasa);
    const totBs = num(it.totalLineaMonedaExt) || (num(it.subtotalLineaMonedaExt) + num(it.ivaLineaMonedaExt)) || (pUnitBs * cant);
    return `
      <tr>
        <td style="padding:2px 0;">
          <div style="font-weight:bold;">${desc}</div>
          <div style="font-size:10px;color:#333;">${cant} x Bs. ${fmtBs(pUnitBs)}</div>
        </td>
        <td style="text-align:right;vertical-align:top;padding:2px 0;white-space:nowrap;">Bs. ${fmtBs(totBs)}</td>
      </tr>
    `;
  }).join('');

  const pagosHtml = venta?.esCredito
    ? `<div><b>Condición:</b> Crédito / Por Cobrar</div>`
    : listaPagos.map((p) => {
        const mBs = num(p.montoMonedaExt) || (num(p.montoMonedaBase) * tasa);
        const mUsd = num(p.montoMonedaBase) || (tasa > 0 ? mBs / tasa : 0);
        return `<div style="display:flex;justify-content:space-between;">
          <span>${escHtml(etiquetaMetodo(p.metodoPago))}</span>
          <span>Bs. ${fmtBs(mBs)} ($${fmt2(mUsd)})</span>
        </div>`;
      }).join('');

  const html = `<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <title>Ticket No Fiscal ${numDoc}</title>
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
    <div style="font-weight:bold;font-size:12px;">${razon}</div>
    ${rifEmp ? `<div>ID: ${rifEmp}</div>` : ''}
    ${dirEmp ? `<div style="font-size:10px;">${dirEmp}</div>` : ''}
  </div>
  <div class="sep"></div>
  <div><b>Comprobante N°:</b> ${numDoc}</div>
  <div><b>Fecha:</b> ${escHtml(fechaTxt)}</div>
  <div><b>Cliente:</b> ${cliNombre}</div>
  <div><b>C.I./RIF:</b> ${cliRif}</div>
  <div class="sep"></div>
  <table>
    <tbody>${filasHtml}</tbody>
  </table>
  <div class="sep"></div>
  <div style="display:flex;justify-content:space-between;font-size:13px;font-weight:bold;">
    <span>TOTAL Bs.:</span>
    <span>Bs. ${fmtBs(totalBs)}</span>
  </div>
  <div style="display:flex;justify-content:space-between;font-size:10px;">
    <span>Ref. USD (BCV ${tasa.toFixed(4)}):</span>
    <span>$ ${fmt2(totalUsd)}</span>
  </div>
  <div class="sep"></div>
  <div style="font-size:10px;">
    <b>Forma de Pago:</b>
    ${pagosHtml}
    ${num(vueltoBs) > 0.01 ? `<div style="display:flex;justify-content:space-between;font-weight:bold;margin-top:2px;"><span>Vuelto:</span><span>Bs. ${fmtBs(vueltoBs)}</span></div>` : ''}
  </div>
  <div class="sep"></div>
  <div class="center" style="font-size:10px;">
    Comprobante interno sin validez fiscal.<br/>
    No válido como crédito fiscal ni sustituye documento oficial.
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
}
