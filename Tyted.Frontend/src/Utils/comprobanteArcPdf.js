import { jsPDF } from 'jspdf';
import autoTable from 'jspdf-autotable';

const fmt = (v) =>
  Number(v ?? 0).toLocaleString('es-VE', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2
  });

const fmtFecha = (iso) => {
  if (!iso) return '—';
  const partes = String(iso).split(/[-T]/);
  if (partes.length >= 3) return `${partes[2].slice(0, 2)}/${partes[1]}/${partes[0]}`;
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? String(iso) : d.toLocaleDateString('es-VE');
};

/**
 * Genera el Comprobante Anual de Retenciones de ISLR (AR-C — Art. 24 Decreto N° 1.808)
 * consolidando los pagos/abonos mensuales y comprobantes emitidos para un RIF.
 */
export const generarComprobanteArcPdf = (detalleArc) => {
  if (!detalleArc) return;

  const {
    anio,
    agenteRetencion = {},
    beneficiario = {},
    meses = [],
    totalesAnuales = {},
    comprobantes = []
  } = detalleArc;

  const pdf = new jsPDF({ orientation: 'portrait', unit: 'pt', format: 'letter' });
  const ancho = pdf.internal.pageSize.getWidth();
  const margen = 36;
  const anchoUtil = ancho - margen * 2;

  // Membrete oficial
  pdf.setFont('helvetica', 'bold');
  pdf.setFontSize(11);
  pdf.text(
    'COMPROBANTE ANUAL DE RETENCIONES DE IMPUESTO SOBRE LA RENTA (AR-C)',
    ancho / 2,
    34,
    { align: 'center' }
  );
  pdf.setFont('helvetica', 'normal');
  pdf.setFontSize(8.5);
  pdf.text(
    'Artículo 24 del Reglamento Parcial de la Ley de ISLR en materia de Retenciones (Decreto N° 1.808)',
    ancho / 2,
    47,
    { align: 'center' }
  );
  pdf.setFont('helvetica', 'bold');
  pdf.setFontSize(9.5);
  pdf.text(`EJERCICIO FISCAL: 01/01/${anio} al 31/12/${anio}`, ancho / 2, 61, { align: 'center' });

  // Cuadro Agente de Retención vs Beneficiario
  const yCajas = 72;
  const mitad = (anchoUtil - 10) / 2;
  pdf.setDrawColor(120);
  pdf.rect(margen, yCajas, mitad, 64);
  pdf.rect(margen + mitad + 10, yCajas, mitad, 64);

  pdf.setFontSize(8);
  pdf.setFont('helvetica', 'bold');
  pdf.text('AGENTE DE RETENCIÓN', margen + 6, yCajas + 13);
  pdf.setFont('helvetica', 'normal');
  pdf.text(String(agenteRetencion.razonSocial || '—').toUpperCase().slice(0, 44), margen + 6, yCajas + 26);
  pdf.text(`RIF: ${agenteRetencion.rif || '—'}`, margen + 6, yCajas + 38);
  pdf.text(`Dir.: ${String(agenteRetencion.direccion || '—').slice(0, 46)}`, margen + 6, yCajas + 50);

  const xBen = margen + mitad + 16;
  pdf.setFont('helvetica', 'bold');
  pdf.text('BENEFICIARIO / SUJETO RETENIDO', xBen, yCajas + 13);
  pdf.setFont('helvetica', 'normal');
  pdf.text(String(beneficiario.nombreRazonSocial || '—').toUpperCase().slice(0, 44), xBen, yCajas + 26);
  pdf.text(
    `RIF: ${beneficiario.rif || '—'} (${beneficiario.tipoPersona || 'PJD'})`,
    xBen,
    yCajas + 38
  );
  const origTxt = Array.isArray(beneficiario.origenes) ? beneficiario.origenes.join(' / ') : '';
  pdf.text(
    `Origen: ${origTxt || '—'} · Dir.: ${String(beneficiario.direccion || '—').slice(0, 26)}`,
    xBen,
    yCajas + 50
  );

  // Tabla mensual 1..12 + Totales
  const filasMeses = meses.map((m) => [
    m.nombreMes,
    fmt(m.montoPagadoAbonadoBs),
    m.porcentajePromedioODetalle || '0%',
    fmt(m.sustraendoBs),
    fmt(m.impuestoRetenidoBs),
    fmt(m.acumuladoPagadoBs),
    fmt(m.acumuladoRetenidoBs)
  ]);

  filasMeses.push([
    'TOTALES DEL EJERCICIO',
    fmt(totalesAnuales.totalPagadoAbonadoBs),
    '—',
    fmt(totalesAnuales.totalSustraendoBs),
    fmt(totalesAnuales.totalImpuestoRetenidoBs),
    fmt(totalesAnuales.totalPagadoAbonadoBs),
    fmt(totalesAnuales.totalImpuestoRetenidoBs)
  ]);

  autoTable(pdf, {
    startY: 148,
    margin: { left: margen, right: margen },
    head: [[
      'Mes',
      'Pagado / Abonado (Bs.)',
      '% Ret.',
      'Sustraendo (Bs.)',
      'ISLR Retenido (Bs.)',
      'Acum. Pagado (Bs.)',
      'Acum. Retenido (Bs.)'
    ]],
    body: filasMeses,
    theme: 'grid',
    styles: { fontSize: 7.6, cellPadding: 3 },
    headStyles: { fillColor: [30, 58, 138], textColor: [255, 255, 255], fontStyle: 'bold', halign: 'center' },
    columnStyles: {
      0: { halign: 'left', fontStyle: 'bold' },
      1: { halign: 'right' },
      2: { halign: 'center' },
      3: { halign: 'right' },
      4: { halign: 'right', fontStyle: 'bold' },
      5: { halign: 'right' },
      6: { halign: 'right', fontStyle: 'bold' }
    },
    didParseCell: (data) => {
      if (data.row.index === filasMeses.length - 1 && data.section === 'body') {
        data.cell.styles.fillColor = [226, 232, 240];
        data.cell.styles.fontStyle = 'bold';
      }
    }
  });

  // Relación de comprobantes incluidos
  const yDetalle = (pdf.lastAutoTable?.finalY || 420) + 14;
  pdf.setFont('helvetica', 'bold');
  pdf.setFontSize(8.5);
  pdf.text(
    `RELACIÓN DE COMPROBANTES INCLUIDOS (${comprobantes.length})`,
    margen,
    yDetalle
  );

  autoTable(pdf, {
    startY: yDetalle + 5,
    margin: { left: margen, right: margen },
    head: [['Comprobante', 'Fecha', 'Origen', 'Doc. / Control', 'Cód.', 'Base (Bs.)', '%', 'Retenido (Bs.)']],
    body: comprobantes.map((c) => [
      c.numeroComprobante,
      fmtFecha(c.fecha),
      c.origen,
      `${c.documento || '—'} / ${c.numeroControl || 'NA'}`,
      c.codigoConcepto || '—',
      fmt(c.baseBs),
      `${c.porcentaje}%`,
      fmt(c.retenidoBs)
    ]),
    theme: 'grid',
    styles: { fontSize: 7, cellPadding: 2.5 },
    headStyles: { fillColor: [51, 65, 85], textColor: [255, 255, 255], fontStyle: 'bold', halign: 'center' },
    columnStyles: {
      4: { halign: 'center' },
      5: { halign: 'right' },
      6: { halign: 'center' },
      7: { halign: 'right', fontStyle: 'bold' }
    }
  });

  // Firmas y sello
  const altoPagina = pdf.internal.pageSize.getHeight();
  let yFirmas = (pdf.lastAutoTable?.finalY || 600) + 46;
  if (yFirmas > altoPagina - 65) {
    pdf.addPage();
    yFirmas = 70;
  }

  pdf.setFont('helvetica', 'bold');
  pdf.setFontSize(8.5);
  pdf.text('________________________________________', margen + 95, yFirmas, { align: 'center' });
  pdf.text('FIRMA Y SELLO DEL AGENTE DE RETENCIÓN', margen + 95, yFirmas + 13, { align: 'center' });

  pdf.text('________________________________________', ancho - margen - 95, yFirmas, { align: 'center' });
  pdf.text('RECIBIDO CONFORME (BENEFICIARIO)', ancho - margen - 95, yFirmas + 13, { align: 'center' });

  pdf.setFont('helvetica', 'normal');
  pdf.setFontSize(6.8);
  pdf.text(
    'Documento emitido conforme al Art. 24 del Reglamento Parcial de la Ley de ISLR (Decreto N° 1.808). Montos expresados en Bolívares (Bs.).',
    margen,
    altoPagina - 24
  );

  const rifLimpio = String(beneficiario.rif || 'RIF').replace(/[^A-Z0-9]/gi, '');
  const rifAg = String(agenteRetencion.rif || 'AGENTE').replace(/[^A-Z0-9]/gi, '');
  pdf.save(`ARC_ISLR_${rifAg}_${rifLimpio}_${anio}.pdf`);
};
