import { jsPDF } from 'jspdf';
import autoTable from 'jspdf-autotable';
import { imprimirHtmlEnIframe } from './impresionClinica';

const num = (v) => {
  const n = Number(v);
  return Number.isFinite(n) ? n : 0;
};

const fmtBs = (v) => num(v).toLocaleString('es-VE', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2
});

const fmtFecha = (f) => {
  if (!f) return '—';
  const str = String(f);
  if (/^\d{4}-\d{2}-\d{2}/.test(str)) {
    const [y, m, d] = str.slice(0, 10).split('-');
    return `${d}/${m}/${y}`;
  }
  const dt = new Date(f);
  return Number.isNaN(dt.getTime()) ? str : dt.toLocaleDateString('es-VE');
};

const esc = (s) => String(s ?? '')
  .replace(/&/g, '&amp;')
  .replace(/</g, '&lt;')
  .replace(/>/g, '&gt;')
  .replace(/"/g, '&quot;');

function extraerDatosComprobante(retencion, empresa = {}, doc = null) {
  const totalBs = num(retencion?.montoFacturaBs ?? doc?.totalMonedaExt);
  const baseBs = num(retencion?.baseImponibleBs ?? doc?.subtotalMonedaExt ?? doc?.montoMonedaExt);
  const ivaBs = num(retencion?.ivaCalculadoBs ?? doc?.ivaMonedaExt);
  const retenidoBs = num(retencion?.montoRetenidoBs ?? retencion?.montoRetenido);
  const sinCreditoBs = Math.max(0, Number((totalBs - baseBs - ivaBs).toFixed(2)));
  const alicuota = baseBs > 0 && ivaBs > 0
    ? Number(((ivaBs / baseBs) * 100).toFixed(2))
    : 16;
  const pctRet = num(retencion?.porcentajeRetencion || 75);
  const numComp = String(retencion?.numeroComprobante || '');
  const periodoTxt = /^\d{6}/.test(numComp)
    ? `${numComp.slice(0, 4)} / ${numComp.slice(4, 6)}`
    : fmtFecha(retencion?.fechaRetencion);

  return {
    numeroComprobante: numComp || 'S/N',
    fechaEmision: fmtFecha(retencion?.fechaRetencion),
    periodoFiscal: periodoTxt,
    agenteNombre: String(empresa?.razonSocial || empresa?.nombre || 'AGENTE DE RETENCIÓN').toUpperCase(),
    agenteRif: String(empresa?.rif || '—').toUpperCase(),
    agenteDireccion: empresa?.direccion || '—',
    proveedorNombre: String(retencion?.proveedorNombre || doc?.proveedor?.razonsocial || 'PROVEEDOR').toUpperCase(),
    proveedorRif: String(retencion?.proveedorRif || doc?.proveedor?.rif || '—').toUpperCase(),
    proveedorDireccion: doc?.proveedor?.direccion || '—',
    fechaDocumento: fmtFecha(doc?.fechaCompra || doc?.fecha || retencion?.fechaRetencion),
    numeroFactura: retencion?.numeroFactura || doc?.numeroFactura || 'S/N',
    numeroControl: retencion?.numeroControl || doc?.numeroControl || 'S/N',
    tipoTransaccion: doc?.tipoTransaccion || '01',
    totalBs,
    sinCreditoBs,
    baseBs,
    alicuota,
    ivaBs,
    pctRet,
    retenidoBs
  };
}

export function descargarComprobanteRetencionIvaPdf(retencion, empresa = {}, doc = null) {
  if (!retencion) return;
  const d = extraerDatosComprobante(retencion, empresa, doc);
  const pdf = new jsPDF({ orientation: 'landscape', unit: 'mm', format: 'letter' });

  pdf.setFont('helvetica', 'bold');
  pdf.setFontSize(12);
  pdf.text('COMPROBANTE DE RETENCIÓN DEL IMPUESTO AL VALOR AGREGADO', 14, 15);
  pdf.setFont('helvetica', 'normal');
  pdf.setFontSize(8.5);
  pdf.text('Ley IVA – Art. 11 · Providencia Administrativa N° SNAT/2025/000054', 14, 20);

  // Cajas superiores derechas
  pdf.setFont('helvetica', 'bold');
  pdf.setFontSize(8.5);
  pdf.rect(190, 10, 75, 16);
  pdf.text(`N° COMPROBANTE: ${d.numeroComprobante}`, 193, 15);
  pdf.text(`FECHA EMISIÓN: ${d.fechaEmision}`, 193, 20);
  pdf.text(`PERÍODO FISCAL: ${d.periodoFiscal}`, 193, 24.5);

  // Agente & Sujeto
  pdf.rect(14, 29, 122, 24);
  pdf.setFont('helvetica', 'bold');
  pdf.text('NOMBRE O RAZÓN SOCIAL DEL AGENTE DE RETENCIÓN', 17, 34);
  pdf.setFont('helvetica', 'normal');
  pdf.text(d.agenteNombre.slice(0, 58), 17, 39);
  pdf.text(`RIF: ${d.agenteRif}`, 17, 44);
  pdf.text(`Dirección: ${String(d.agenteDireccion).slice(0, 62)}`, 17, 49);

  pdf.rect(142, 29, 123, 24);
  pdf.setFont('helvetica', 'bold');
  pdf.text('NOMBRE O RAZÓN SOCIAL DEL SUJETO RETENIDO', 145, 34);
  pdf.setFont('helvetica', 'normal');
  pdf.text(d.proveedorNombre.slice(0, 58), 145, 39);
  pdf.text(`RIF: ${d.proveedorRif}`, 145, 44);
  pdf.text(`Dirección: ${String(d.proveedorDireccion).slice(0, 62)}`, 145, 49);

  autoTable(pdf, {
    startY: 59,
    head: [[
      'Op.', 'Fecha Fact.', 'N° Factura', 'N° Control', 'Trans.',
      'Total Compras c/IVA', 'Sin Derecho Créd.', 'Base Imponible',
      '% Alíc.', 'Impuesto IVA', '% Ret.', 'IVA Retenido (Bs.)'
    ]],
    body: [[
      '1', d.fechaDocumento, d.numeroFactura, d.numeroControl, d.tipoTransaccion,
      fmtBs(d.totalBs), fmtBs(d.sinCreditoBs), fmtBs(d.baseBs),
      `${d.alicuota}%`, fmtBs(d.ivaBs), `${d.pctRet}%`, fmtBs(d.retenidoBs)
    ]],
    foot: [[
      '', '', '', '', 'TOTALES (Bs.)',
      fmtBs(d.totalBs), fmtBs(d.sinCreditoBs), fmtBs(d.baseBs),
      '', fmtBs(d.ivaBs), '', fmtBs(d.retenidoBs)
    ]],
    styles: { fontSize: 8, cellPadding: 2.5 },
    headStyles: { fillColor: [30, 41, 59], halign: 'center' },
    footStyles: { fillColor: [241, 245, 249], textColor: [15, 23, 42], fontStyle: 'bold' },
    columnStyles: {
      0: { halign: 'center' },
      5: { halign: 'right' },
      6: { halign: 'right' },
      7: { halign: 'right' },
      8: { halign: 'center' },
      9: { halign: 'right' },
      10: { halign: 'center' },
      11: { halign: 'right', fontStyle: 'bold' }
    }
  });

  const finalY = (pdf.lastAutoTable?.finalY || 95) + 22;
  pdf.line(35, finalY, 115, finalY);
  pdf.line(165, finalY, 245, finalY);
  pdf.setFontSize(8.5);
  pdf.text('FIRMA Y SELLO AGENTE DE RETENCIÓN', 45, finalY + 5);
  pdf.text('RECIBIDO POR SUJETO RETENIDO', 178, finalY + 5);

  pdf.save(`Comprobante_RetIVA_${d.numeroComprobante}.pdf`);
}

export function imprimirComprobanteRetencionIva(retencion, empresa = {}, doc = null) {
  if (!retencion) return;
  const d = extraerDatosComprobante(retencion, empresa, doc);
  const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><title>Comprobante Retención IVA ${esc(d.numeroComprobante)}</title>
  <style>
    @page { size: letter landscape; margin: 12mm; }
    body { font-family: Arial, sans-serif; font-size: 11px; color: #0f172a; margin: 0; }
    .top { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; margin-bottom: 12px; }
    .box { border: 1px solid #334155; padding: 8px 10px; border-radius: 4px; }
    .grid2 { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; margin-bottom: 14px; }
    table { width: 100%; border-collapse: collapse; margin-bottom: 34px; }
    th, td { border: 1px solid #475569; padding: 6px; font-size: 10.5px; }
    th { background: #1e293b; color: #fff; }
    .num { text-align: right; }
    .ctr { text-align: center; }
    .firmas { display: grid; grid-template-columns: 1fr 1fr; gap: 60px; margin-top: 40px; text-align: center; }
    .linea { border-top: 1px solid #0f172a; padding-top: 6px; font-weight: bold; font-size: 10px; }
  </style></head><body>
    <div class="top">
      <div>
        <h2 style="margin:0 0 4px 0;font-size:15px;">COMPROBANTE DE RETENCIÓN DEL IMPUESTO AL VALOR AGREGADO</h2>
        <div style="font-size:10px;color:#475569;">Ley IVA – Art. 11 · Providencia Administrativa N° SNAT/2025/000054</div>
      </div>
      <div class="box" style="min-width:240px;">
        <div><b>N° COMPROBANTE:</b> ${esc(d.numeroComprobante)}</div>
        <div><b>FECHA DE EMISIÓN:</b> ${esc(d.fechaEmision)}</div>
        <div><b>PERÍODO FISCAL:</b> ${esc(d.periodoFiscal)}</div>
      </div>
    </div>
    <div class="grid2">
      <div class="box">
        <div style="font-weight:bold;font-size:10px;color:#475569;margin-bottom:4px;">AGENTE DE RETENCIÓN</div>
        <div><b>${esc(d.agenteNombre)}</b></div>
        <div>RIF: ${esc(d.agenteRif)}</div>
        <div>Dirección: ${esc(d.agenteDireccion)}</div>
      </div>
      <div class="box">
        <div style="font-weight:bold;font-size:10px;color:#475569;margin-bottom:4px;">SUJETO RETENIDO (PROVEEDOR)</div>
        <div><b>${esc(d.proveedorNombre)}</b></div>
        <div>RIF: ${esc(d.proveedorRif)}</div>
        <div>Dirección: ${esc(d.proveedorDireccion)}</div>
      </div>
    </div>
    <table>
      <thead>
        <tr>
          <th>Op.</th><th>Fecha Doc.</th><th>N° Factura</th><th>N° Control</th><th>Tipo</th>
          <th class="num">Total c/IVA</th><th class="num">Sin Créd.</th><th class="num">Base Imp.</th>
          <th class="ctr">% Alíc.</th><th class="num">IVA Fact.</th><th class="ctr">% Ret.</th><th class="num">IVA Retenido (Bs.)</th>
        </tr>
      </thead>
      <tbody>
        <tr>
          <td class="ctr">1</td>
          <td class="ctr">${esc(d.fechaDocumento)}</td>
          <td>${esc(d.numeroFactura)}</td>
          <td>${esc(d.numeroControl)}</td>
          <td class="ctr">${esc(d.tipoTransaccion)}</td>
          <td class="num">${fmtBs(d.totalBs)}</td>
          <td class="num">${fmtBs(d.sinCreditoBs)}</td>
          <td class="num">${fmtBs(d.baseBs)}</td>
          <td class="ctr">${d.alicuota}%</td>
          <td class="num">${fmtBs(d.ivaBs)}</td>
          <td class="ctr">${d.pctRet}%</td>
          <td class="num"><b>${fmtBs(d.retenidoBs)}</b></td>
        </tr>
      </tbody>
    </table>
    <div class="firmas">
      <div><div class="linea">FIRMA Y SELLO AGENTE DE RETENCIÓN</div></div>
      <div><div class="linea">RECIBIDO POR SUJETO RETENIDO</div></div>
    </div>
  </body></html>`;
  imprimirHtmlEnIframe(html);
}
