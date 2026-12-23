import { jsPDF } from 'jspdf';
import autoTable from 'jspdf-autotable';
import * as XLSX from 'xlsx';

// ---------------------------------------------------------------------------
// REPORTES DE LOS LIBROS FISCALES (SENIAT)
// Motor de estructura del Libro de Ventas y del Libro de Compras con el
// formato oficial: segregación CONTRIBUYENTE / NO CONTRIBUYENTE, cabeceras
// multi-nivel fusionadas en Excel (!merges de SheetJS), columnas separadas
// de retención de IVA y exportación PDF "plana" ultra compacta (misma data).
// ---------------------------------------------------------------------------

export const fmtMoneda = (v) => Number(v ?? 0).toLocaleString('es-VE', {
  minimumFractionDigits: 2, maximumFractionDigits: 2
});

export const formatearFechaLibro = (fecha) => {
  if (!fecha) return '—';
  const partes = String(fecha).split(/[-T]/);
  if (partes.length >= 3) return `${partes[2].slice(0, 2)}/${partes[1]}/${partes[0]}`;
  const d = new Date(fecha);
  return isNaN(d.getTime()) ? fecha : d.toLocaleDateString('es-VE');
};

// Un índice de columna es de MONTO (alineación a la derecha en pantalla/PDF y
// conversión a número con formato #,##0.00 en Excel) si fue declarado en
// indicesMonto por cada libro.
export const esColumnaMonto = (estructura, idx) =>
  (estructura.indicesMonto || []).includes(idx);

// ¿El cliente es CONTRIBUYENTE para el Libro de Ventas? Se prefiere un flag
// explícito del backend (cliente.esContribuyente); si no existe, se deduce del
// RIF: J (jurídico) o G (gubernamental) = CONTRIBUYENTE; V/E/P = NO CONTRIBUYENTE.
const esContribuyenteCliente = (cliente) => {
  if (typeof cliente?.esContribuyente === 'boolean') return cliente.esContribuyente;
  const rif = String(cliente?.rif || '').toUpperCase().trim();
  return rif.startsWith('J') || rif.startsWith('G');
};

// ---------------------------------------------------------------------------
// LIBRO DE VENTAS (facturas + resúmenes de máquina fiscal / cierre Z)
// 23 columnas del formato SENIAT: base e IVA segregadas por tipo de sujeto y
// los resúmenes Z reportados con N° Z y rango de facturas (Desde / Hasta).
// ---------------------------------------------------------------------------
export const estructuraLibroVentas = ({ empresa, periodo, totales, documentos, retencionesRecibidas = [] }) => {
  // Columnas planas para la vista web y el PDF (24 columnas SENIAT).
  const columnas = [
    'Nº Ope', 'Fecha', 'Nº R.I.F.', 'Razón Social', 'N° Fact.',
    'N° Control', 'N° Z', 'Desde', 'Hasta', 'N° N/D', 'N° N/C',
    'Tipo', 'Afectada', 'Comp. Ret.', 'Fecha Comp.', 'Total Venta', 'Ventas Exentas',
    'Base (Contr)', '%', 'IVA (Contr)', 'Base (No Contr)', '%', 'IVA (No Contr)', 'IVA Ret'
  ];

  // Índices de columnas con montos (derecha / formato numérico en Excel).
  const indicesMonto = [15, 16, 17, 19, 20, 22, 23];

  // Cabeceras de 2 niveles exclusivas de la exportación Excel (SENIAT).
  const excelHeaders = [
    [
      'Nº Ope.', 'Fecha', 'Nº R.I.F.', 'Nombre o Razón Social', 'N° Factura',
      'N° Control', 'N° Z', 'Fact. Desde', 'Fact. Hasta', 'N° Nota Débito', 'N° Nota Crédito',
      'Tipo Trans.', 'Fact. Afectada', 'N° Comp. Ret.', 'Fecha Comp. Ret.', 'Total Venta', 'Ventas Exentas',
      'CONTRIBUYENTE', '', '', 'NO CONTRIBUYENTE', '', '', 'IVA Retenido'
    ],
    [
      '', '', '', '', '', '', '', '', '', '', '', '', '', '', '', '', '',
      'Base Imponible', '%', 'Impuesto IVA', 'Base Imponible', '%', 'Impuesto IVA', ''
    ]
  ];

  // Fusiones de celdas (SheetJS): verticales en 0-16 y 23; grupos horizontales
  // CONTRIBUYENTE (17-19) y NO CONTRIBUYENTE (20-22).
  const excelMerges = [];
  for (let i = 0; i <= 16; i += 1) excelMerges.push({ s: { r: 0, c: i }, e: { r: 1, c: i } });
  excelMerges.push({ s: { r: 0, c: 17 }, e: { r: 0, c: 19 } });
  excelMerges.push({ s: { r: 0, c: 20 }, e: { r: 0, c: 22 } });
  excelMerges.push({ s: { r: 0, c: 23 }, e: { r: 1, c: 23 } });
  let op = 1;
  let sumTotal = 0, sumExento = 0, sumBaseC = 0, sumIvaC = 0, sumBaseNC = 0, sumIvaNC = 0;
  let sumRet = 0, sumRetActual = 0, sumRetAnterior = 0;
  // Honorarios por cuenta de terceros (Esquema A): monto que NO es ingreso propio.
  let sumTerceros = 0;
  // Forma 30 por alícuota: 16% → casilla 3 (general), 31% → casilla 4 (general
  // más adicional) y 8% → casilla 5 (reducida); se llena desde los detalles de
  // cada documento (líneas de la factura / detalle persistido del cierre Z).
  let sumBaseGrav16 = 0, sumIvaGrav16 = 0, sumBaseGrav31 = 0, sumIvaGrav31 = 0, sumBaseGrav8 = 0, sumIvaGrav8 = 0;

  const esFechaPeriodoAnterior = (fechaFactura) => {
    if (!fechaFactura || !periodo?.fechaInicio) return false;
    const fFac = new Date(fechaFactura);
    const fPer = new Date(periodo.fechaInicio);
    if (isNaN(fFac.getTime()) || isNaN(fPer.getTime())) return false;
    return fFac.getFullYear() < fPer.getFullYear()
      || (fFac.getFullYear() === fPer.getFullYear() && fFac.getMonth() < fPer.getMonth());
  };

  // Aplanado de retenciones vigentes: 1 fila independiente por cada factura afectada
  const filasRetencionRaw = [];
  (retencionesRecibidas || []).forEach((ret) => {
    if (String(ret?.estado || 'Vigente').toLowerCase() === 'anulada') return;
    const detalles = ret?.detalles?.$values || ret?.detalles || [];
    detalles.forEach((det) => {
      filasRetencionRaw.push({
        esRetencion: true,
        esResumen: false,
        dato: {
          retencion: ret,
          detalle: det,
          fecha: ret.fechaRecepcion || ret.fechaComprobante,
          numeroComprobante: ret.numeroComprobante || '',
          numeroFacturaAfectada: det.numeroFacturaAfectada || ''
        }
      });
    });
  });

  const diaOrden = (iso) => String(iso || '').slice(0, 10);
  const documentosOrdenados = [...(documentos || []), ...filasRetencionRaw].sort((a, b) => {
    const fA = diaOrden(a.dato.fechaVenta || a.dato.fecha);
    const fB = diaOrden(b.dato.fechaVenta || b.dato.fecha);
    if (fA !== fB) return fA.localeCompare(fB);

    const prioA = a.esRetencion ? 1 : 0;
    const prioB = b.esRetencion ? 1 : 0;
    if (prioA !== prioB) return prioA - prioB;

    if (a.esRetencion && b.esRetencion) {
      const kA = `${a.dato.numeroComprobante}\u0000${a.dato.numeroFacturaAfectada}`;
      const kB = `${b.dato.numeroComprobante}\u0000${b.dato.numeroFacturaAfectada}`;
      return kA.localeCompare(kB, 'es', { numeric: true, sensitivity: 'base' });
    }

    const numeroDocumento = ({ dato }) => {
      const control = dato.numeroControl || dato.numeroControlMaquina || '';
      const factura = dato.numeroFactura || dato.numeroZ || '';
      return `${control}\u0000${factura}`;
    };
    return numeroDocumento(a).localeCompare(numeroDocumento(b), 'es', { numeric: true, sensitivity: 'base' });
  });

  const filas = documentosOrdenados.map(({ esResumen, esRetencion, dato: doc }) => {
    // --- FILA DE RETENCIÓN DE IVA RECIBIDA (movimiento independiente por factura afectada) ---
    if (esRetencion) {
      const ret = doc.retencion || {};
      const det = doc.detalle || {};
      const cliente = ret.cliente || {};
      const rif = String(cliente.rif || '').toUpperCase() || 'S/RIF';
      const retenido = Number(det.ivaRetenidoBs ?? 0);
      const fechaFac = det.venta?.fechaVenta || det.fechaFacturaAfectada;
      if (esFechaPeriodoAnterior(fechaFac)) sumRetAnterior += retenido;
      else sumRetActual += retenido;
      sumRet += retenido;

      return [
        op++,
        formatearFechaLibro(ret.fechaRecepcion || ret.fechaComprobante),
        rif,
        cliente.nombre || '—',
        '', '', '', '', '', '', '',
        ret.tipoTransaccion || '01',
        det.numeroFacturaAfectada || '—',
        ret.numeroComprobante || '—',
        formatearFechaLibro(ret.fechaComprobante),
        fmtMoneda(0), fmtMoneda(0),
        fmtMoneda(0), '', fmtMoneda(0),
        fmtMoneda(0), '', fmtMoneda(0),
        fmtMoneda(retenido)
      ];
    }

    // --- RESUMEN DE VENTAS DE LA MÁQUINA FISCAL (cierre Z) ---
    if (esResumen) {
      // Por diseño se reporta en la sección NO CONTRIBUYENTE y usa las
      // columnas N° Z / Fact. Desde / Fact. Hasta del formato SENIAT.
      const total = Number(doc.total || 0);
      const exento = Number(doc.exento || 0);
      const base = Number(doc.baseGravada || 0);
      const iva = Number(doc.iva || 0);
      // Desglose POR ALÍCUOTA persistido del cierre Z (8%, 16%, 31%): una
      // sola tasa se muestra tal cual; varias, «Varias»; los resúmenes
      // antiguos sin detalle conservan el 16% histórico.
      const lineasZ = doc?.detalles?.$values || doc?.detalles || [];
      const tasasZ = [...new Set(lineasZ.map((l) => Number(l.tasaIVA)).filter((t) => t > 0))]
        .sort((a, b) => a - b);
      const etiquetaTasa = tasasZ.length === 0
        ? '16%'
        : (tasasZ.length === 1 ? `${tasasZ[0]}%` : `${tasasZ.join('/')}%`);
      // Forma 30: 8% → casilla 5 (reducida), 31% → casilla 4 (adicional) y
      // los resúmenes sin detalle → casilla 3 (general 16%).
      if (lineasZ.length > 0) {
        lineasZ.forEach((l) => {
          const b = Number(l.baseBs ?? 0);
          const i = Number(l.ivaBs ?? 0);
          const t = Number(l.tasaIVA ?? 16);
          if (t === 8) { sumBaseGrav8 += b; sumIvaGrav8 += i; }
          else if (t === 31) { sumBaseGrav31 += b; sumIvaGrav31 += i; }
          else { sumBaseGrav16 += b; sumIvaGrav16 += i; }
        });
      } else {
        sumBaseGrav16 += base; sumIvaGrav16 += iva;
      }
      sumTotal += total;
      sumExento += exento;
      sumBaseNC += base;
      sumIvaNC += iva;

      return [
        op++, formatearFechaLibro(doc.fecha), 'S/RIF', 'Resumen Diario de Ventas',
        '', doc.numeroControlMaquina || '—', doc.numeroZ || '—',
        doc.facturaDesde || '—', doc.facturaHasta || '—',
        '', '', doc.tipoTransaccion || '01', '', '', '',
        fmtMoneda(total), fmtMoneda(exento),
        fmtMoneda(0), etiquetaTasa, fmtMoneda(0),
        fmtMoneda(base), etiquetaTasa, fmtMoneda(iva),
        fmtMoneda(0)
      ];
    }

    // --- FACTURA FISCAL / NOTA DE CRÉDITO / NOTA DE DÉBITO ---
    // INMUTABILIDAD FISCAL: se leen los montos congelados en Bolívares
    // (*MonedaExt) que envía el backend; NC multiplica por -1 sus montos.
    const cliente = doc.cliente || {};
    const tipoComercial = String(doc.tipoDocumento || 'FAC').trim().toUpperCase();
    const esNcDoc = tipoComercial === 'NC';
    const esNdDoc = tipoComercial === 'ND';
    const signoDoc = (!doc.isAnulada && esNcDoc) ? -1 : 1;
    const lineas = doc?.detalles?.$values || doc?.detalles || [];
    // Honorarios por cuenta de terceros (Esquema A, Art. 10 LIVA / Art. 4 del
    // Reglamento): se excluyen de los ingresos propios (exento/base/IVA) y se
    // reportan en el bloque separado "Ventas por Cuenta de Terceros".
    const lineasPropias = lineas.filter((l) => !l?.esCuentaDeTerceros);
    const lineasTerceros = lineas.filter((l) => l?.esCuentaDeTerceros);
    const baseTerceros = doc.isAnulada
      ? 0
      : signoDoc * lineasTerceros.reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0);
    const hayTerceros = lineasPropias.length !== lineas.length;
    const baseAbs = doc.isAnulada ? 0 : (hayTerceros
      ? lineasPropias.reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0)
      : (Number(doc?.subtotalMonedaExt ?? 0) || lineasPropias.reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0)));
    const iva = doc.isAnulada ? 0 : signoDoc * Number(doc?.ivaMonedaExt ?? 0);
    const total = doc.isAnulada ? 0 : signoDoc * (Number(doc?.totalMonedaExt ?? 0) || baseAbs + Number(doc?.ivaMonedaExt ?? 0));
    const exentoAbs = doc.isAnulada ? 0 : lineasPropias
      .filter((l) => Number(l.tasaIVA ?? 0) === 0)
      .reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0);
    const exento = signoDoc * exentoAbs;
    const baseGravada = signoDoc * Math.max(baseAbs - exentoAbs, 0);
    sumTerceros += baseTerceros;

    // Alícuota(s) de la fila para la columna «%»: la tasa real de las líneas
    // (una sola) o «Varias» si la factura mezcla tasas; sin líneas, 16%.
    const tasasFila = [...new Set(lineasPropias.map((l) => Number(l.tasaIVA)).filter((t) => t > 0))]
      .sort((a, b) => a - b);
    const etiquetaTasaF = tasasFila.length === 0
      ? (Math.abs(baseGravada) > 0 ? '16%' : '')
      : (tasasFila.length === 1 ? `${tasasFila[0]}%` : `${tasasFila.join('/')}%`);

    // Forma 30 por alícuota desde las líneas congeladas de la factura: 8% →
    // casilla 5 (reducida), 31% → casilla 4 (adicional) y el resto → 3 (16%).
    if (!doc.isAnulada && lineasPropias.length > 0) {
      lineasPropias.forEach((l) => {
        const b = signoDoc * Number(l.subtotalLineaMonedaExt ?? 0);
        const i = signoDoc * Number(l.ivaLineaMonedaExt ?? 0);
        const t = Number(l.tasaIVA ?? 16);
        if (t === 8) { sumBaseGrav8 += b; sumIvaGrav8 += i; }
        else if (t === 31) { sumBaseGrav31 += b; sumIvaGrav31 += i; }
        else if (t > 0) { sumBaseGrav16 += b; sumIvaGrav16 += i; }
      });
    } else if (!doc.isAnulada) {
      // Sin desglose de líneas propias: la base gravada se atribuye a la general 16%.
      sumBaseGrav16 += baseGravada; sumIvaGrav16 += iva;
    }

    // Segregación: CONTRIBUYENTE (J/G) vs NO CONTRIBUYENTE (V/E/P o sin RIF).
    let baseC = 0, ivaC = 0, baseNC = 0, ivaNC = 0;
    if (esContribuyenteCliente(cliente)) {
      baseC = baseGravada;
      ivaC = iva;
      sumBaseC += baseC;
      sumIvaC += ivaC;
    } else {
      baseNC = baseGravada;
      ivaNC = iva;
      sumBaseNC += baseNC;
      sumIvaNC += ivaNC;
    }
    sumTotal += total;
    sumExento += exento;

    const rif = String(cliente.rif || '').toUpperCase();
    const numDocMostrar = doc.numeroFactura || (doc.isAnulada ? 'S/N' : '—');
    const tipoTransMostrar = doc.isAnulada ? '03' : ((esNcDoc || esNdDoc) ? '02' : (doc.tipoTransaccion || '01'));
    const factAfectadaMostrar = (esNcDoc || esNdDoc) ? (doc.facturaOrigenNumero || doc.numeroFacturaAfectada || '—') : '';
    return [
      op++, formatearFechaLibro(doc.fechaVenta), rif || 'S/RIF',
      `${cliente.nombre || '—'}${doc.isAnulada ? ' (ANULADA)' : ''}`,
      (esNcDoc || esNdDoc) ? '' : numDocMostrar,
      doc.numeroControl || '—',
      '', '', '',
      esNdDoc ? numDocMostrar : '',
      esNcDoc ? numDocMostrar : '',
      tipoTransMostrar,
      factAfectadaMostrar,
      '', '',
      fmtMoneda(total), fmtMoneda(exento),
      fmtMoneda(baseC), etiquetaTasaF, fmtMoneda(ivaC),
      fmtMoneda(baseNC), etiquetaTasaF, fmtMoneda(ivaNC),
      fmtMoneda(0)
    ];
  });

  const anuladas = Number(totales?.anuladas || 0);
  const filaTotales = [
    '', '', '',
    `TOTALES (${op - 1} op${anuladas > 0 ? ` · ${anuladas} anuladas` : ''})`,
    '', '', '', '', '', '', '', '', '', '', '',
    fmtMoneda(sumTotal), fmtMoneda(sumExento),
    fmtMoneda(sumBaseC), '', fmtMoneda(sumIvaC),
    fmtMoneda(sumBaseNC), '', fmtMoneda(sumIvaNC),
    fmtMoneda(sumRet)
  ];

  // --- RESUMEN DE FORMA 30: DÉBITOS FISCALES (se inyecta al final del libro) ---
  // Por alícuota real: general 16% (casilla 3), general más adicional 31%
  // (casilla 4) y reducida 8% (casilla 5); el total de gravadas reemplaza al
  // antiguo lump de la casilla 3.
  const base16Total = sumBaseGrav16;
  const iva16Total = sumIvaGrav16;
  const base31Total = sumBaseGrav31;
  const iva31Total = sumIvaGrav31;
  const base8Total = sumBaseGrav8;
  const iva8Total = sumIvaGrav8;
  const totalGravadas = base16Total + base31Total + base8Total;
  const totalIvaGravadas = iva16Total + iva31Total + iva8Total;
  const totalBaseDeterminacion = sumExento + totalGravadas;

  const resumenExcel = [
    [], [], // Espacios en blanco
    ['', 'DÉBITOS FISCALES', '', '', '', 'BASE IMPONIBLE', '', 'DÉBITO FISCAL'],
    ['', '1', 'Ventas Internas no Gravadas', '', '', sumExento, '', ''],
    ['', '2', 'Ventas de Exportación', '', '', 0, '', ''],
    ['', '3', 'Ventas Internas Gravadas por Alícuota General 16%', '', '', base16Total, '', iva16Total],
    ['', '4', 'Ventas Internas Gravadas por Alícuota General más Adicional', '', '', base31Total, '', iva31Total],
    ['', '5', 'Ventas Internas Gravadas por Alícuota Reducida', '', '', base8Total, '', iva8Total],
    ['', '6', 'Total Ventas y Débitos Fiscal para efectos de Determinación', '', '', totalBaseDeterminacion, '', totalIvaGravadas],
    ['', '7', 'Ajustes a los Débitos Fiscales de períodos anteriores', '', '', '', '', 0],
    ['', '8', 'Certificados de Débitos Fiscales Exonerados', '', '', '', '', 0],
    ['', '9', 'Total Débitos Fiscales', '', '', totalBaseDeterminacion, '', totalIvaGravadas],
    [],
    ['', '', 'Ventas por Cuenta de Terceros (Art. 4 Reglamento LIVA)', '', '', sumTerceros, '', ''],
    ['', '', 'Menos: IVA Retenido por Terceros (del período actual)', '', '', '', '', sumRetActual],
    ['', '', 'Menos: IVA Retenido por Terceros (de períodos anteriores recibidos en este período)', '', '', '', '', sumRetAnterior],
    ['', '', 'Total Retenciones de IVA del Período', '', '', '', '', sumRet]
  ];

  // Fusiones del resumen: títulos en la fila 2 y descripciones (c2-c4) por ítem.
  const resumenMerges = [
    { s: { r: 2, c: 1 }, e: { r: 2, c: 4 } },
    { s: { r: 2, c: 5 }, e: { r: 2, c: 6 } }
  ];
  for (let r = 3; r <= 11; r += 1) resumenMerges.push({ s: { r, c: 2 }, e: { r, c: 4 } });
  for (let r = 13; r <= 16; r += 1) resumenMerges.push({ s: { r, c: 2 }, e: { r, c: 4 } });

  const resumenPdf = {
    head: [['', 'DÉBITOS FISCALES', 'BASE IMPONIBLE', 'DÉBITO FISCAL']],
    body: [
      ['1', 'Ventas Internas no Gravadas', fmtMoneda(sumExento), ''],
      ['2', 'Ventas de Exportación', fmtMoneda(0), ''],
      ['3', 'Ventas Internas Gravadas por Alícuota General 16%', fmtMoneda(base16Total), fmtMoneda(iva16Total)],
      ['4', 'Ventas Internas Gravadas por Alícuota General más Adicional', fmtMoneda(base31Total), fmtMoneda(iva31Total)],
      ['5', 'Ventas Internas Gravadas por Alícuota Reducida', fmtMoneda(base8Total), fmtMoneda(iva8Total)],
      ['6', 'Total Ventas y Débitos Fiscal para efectos de Determinación', fmtMoneda(totalBaseDeterminacion), fmtMoneda(totalIvaGravadas)],
      ['7', 'Ajustes a los Débitos Fiscales de períodos anteriores', '', fmtMoneda(0)],
      ['8', 'Certificados de Débitos Fiscales Exonerados', '', fmtMoneda(0)],
      ['9', 'Total Débitos Fiscales', fmtMoneda(totalBaseDeterminacion), fmtMoneda(totalIvaGravadas)],
      ['', 'Ventas por Cuenta de Terceros (Art. 4 Reglamento LIVA)', fmtMoneda(sumTerceros), ''],
      ['', 'Menos: IVA Retenido por Terceros (del período actual)', '', fmtMoneda(sumRetActual)],
      ['', 'Menos: IVA Retenido por Terceros (de períodos anteriores recibidos)', '', fmtMoneda(sumRetAnterior)],
      ['', 'Total Retenciones de IVA del Período', '', fmtMoneda(sumRet)]
    ]
  };

  return {
    titulo: 'Libro de Ventas IVA (SENIAT)',
    empresa, periodo,
    columnas, indicesMonto,
    excelHeaders, excelMerges,
    filas, totales: filaTotales,
    resumenExcel, resumenMerges, resumenPdf
  };
};
// ---------------------------------------------------------------------------
// DESGLOSE DE UN GASTO FISCAL (base/IVA congelados en Bs.). Usa los totales
// por alícuota persistidos o los detalles; para gastos históricos sin desglose
// conserva la inferencia de una sola tasa.
// ---------------------------------------------------------------------------
export const desgloseGasto = (g) => {
  const base = Number(g?.montoMonedaExt || g?.monto || 0);
  const detalles = g?.detalles?.$values || g?.detalles || [];
  const tieneDesglose = ['exento', 'base8', 'iva8', 'base16', 'iva16', 'base31', 'iva31']
    .some((campo) => Number(g?.[campo] || 0) !== 0);
  let exento = 0, base8 = 0, iva8 = 0, base16 = 0, iva16 = 0, base31 = 0, iva31 = 0;
  if (tieneDesglose) {
    exento = Number(g.exento || 0);
    base8 = Number(g.base8 || 0);
    iva8 = Number(g.iva8 || 0);
    base16 = Number(g.base16 || 0);
    iva16 = Number(g.iva16 || 0);
    base31 = Number(g.base31 || 0);
    iva31 = Number(g.iva31 || 0);
  } else if (detalles.length > 0) {
    const basePorTasa = (tasa) => detalles.filter((linea) => Number(linea.tasaIVA) === tasa)
      .reduce((suma, linea) => suma + Number(linea.montoBase ?? linea.subtotalLineaMonedaExt ?? 0), 0);
    const ivaPorTasa = (tasa) => detalles.filter((linea) => Number(linea.tasaIVA) === tasa)
      .reduce((suma, linea) => suma + Number(linea.montoIva ?? linea.ivaLineaMonedaExt ?? 0), 0);
    exento = basePorTasa(0);
    base8 = basePorTasa(8);
    iva8 = ivaPorTasa(8);
    base16 = basePorTasa(16);
    iva16 = ivaPorTasa(16);
    base31 = basePorTasa(31);
    iva31 = ivaPorTasa(31);
  } else {
    const ivaHistorico = Number(g?.ivaMonedaExt ?? g?.iva ?? 0);
    let alicuota = 0;
    if (ivaHistorico > 0) {
      if (Math.abs(ivaHistorico - Number((base * 0.08).toFixed(2))) < 0.011) alicuota = 8;
      else if (Math.abs(ivaHistorico - Number((base * 0.31).toFixed(2))) < 0.011) alicuota = 31;
      else alicuota = 16;
    }
    if (alicuota === 8) { base8 = base; iva8 = ivaHistorico; }
    else if (alicuota === 31) { base31 = base; iva31 = ivaHistorico; }
    else if (alicuota === 16) { base16 = base; iva16 = ivaHistorico; }
    else exento = base;
  }
  const iva = Number(g?.iva ?? g?.ivaMonedaExt ?? (iva8 + iva16 + iva31));
  const baseDesglosada = exento + base8 + base16 + base31;
  const baseTotal = baseDesglosada || base;
  const total = Number(g?.total || g?.totalMonedaExt || (baseTotal + iva));
  let alicuota = 0;
  const tasas = [base8 > 0 && 8, base16 > 0 && 16, base31 > 0 && 31].filter(Boolean);
  if (tasas.length === 1) alicuota = tasas[0];
  else if (tasas.length > 1) alicuota = 'Varias';
  return {
    base: baseTotal,
    iva,
    total,
    alicuota,
    exento,
    base8,
    iva8,
    base16,
    iva16,
    base31,
    iva31
  };
};

// ---------------------------------------------------------------------------
// LIBRO DE COMPRAS Y GASTOS (facturas + gastos del período + retención de IVA)
// 22 columnas del formato SENIAT: el libro es una obligación de la LEY DEL IVA
// y NO se mezcla con impuestos de otras leyes — las retenciones de ISLR (Ley
// de Impuesto Sobre la Renta, Decreto 1.808) se reportan en su propia relación
// (modal «📑 Retenciones ISLR»). Ambos orígenes (facturas + gastos) se
// fusionan en UNA sola lista ordenada por fecha, y el resumen de Créditos
// Fiscales (Forma 30) incluye el IVA de facturas Y gastos.
// ---------------------------------------------------------------------------
export const estructuraLibroCompras = ({ empresa, periodo, totales, compras, gastos = [], retencionPorCompra, retencionPorGasto }) => {
  const columnas = [
    'N° Op', 'Fecha Doc.', 'Nº R.I.F.', 'Proveedor', 'Tipo', 'Comp Ret', 'Fecha Ret',
    'N° Factura', 'N° Control', 'N° N/D', 'N° N/C', 'Trans.', 'Afectada',
    'Total Compra', 'Exentas', 'Base 16%', '%', 'IVA 16%', 'Base 8%', '%', 'IVA 8%', 'IVA Ret.'
  ];
  const indicesMonto = [13, 14, 15, 17, 18, 20, 21];

  // Cabeceras de 2 niveles exclusivas de la exportación Excel (SENIAT).
  const excelHeaders = [
    [
      'N° Op', 'Fecha Documento', 'Nº R.I.F.', 'Proveedor o Razón Social', 'Tipo Prov.',
      'N° de Comprobante', 'Fecha Aplic. Ret.', 'N° Factura', 'N° Control', 'N° Nota Débito', 'N° Nota Crédito',
      'Tipo Transacción', 'Doc. Afectado', 'Total Compras', 'Compras Exentas',
      'Base Imponible', '', 'Impuesto IVA', 'Base Imponible', '', 'Impuesto IVA', 'IVA Retenido'
    ],
    [
      '', '', '', '', '', '', '', '', '', '', '', '', '', '', '',
      '16%', '', '16%', '8%', '', '8%', ''
    ]
  ];

  // Fusiones de celdas (SheetJS): verticales en 0-14, 17 y 20-21 (IVA
  // Retenido); las bases imponibles agrupan su columna de alícuota
  // (15-16 y 18-19).
  const excelMerges = [];
  for (let i = 0; i <= 14; i += 1) excelMerges.push({ s: { r: 0, c: i }, e: { r: 1, c: i } });
  excelMerges.push({ s: { r: 0, c: 15 }, e: { r: 0, c: 16 } });
  excelMerges.push({ s: { r: 0, c: 17 }, e: { r: 1, c: 17 } });
  excelMerges.push({ s: { r: 0, c: 18 }, e: { r: 0, c: 19 } });
  excelMerges.push({ s: { r: 0, c: 20 }, e: { r: 1, c: 20 } });
  excelMerges.push({ s: { r: 0, c: 21 }, e: { r: 1, c: 21 } });

  let sumTotal = 0, sumExento = 0, sumB16 = 0, sumI16 = 0, sumB31 = 0, sumI31 = 0, sumB8 = 0, sumI8 = 0, sumRet = 0;

  // Filas de AMBOS orígenes (facturas + gastos): se fusionan en un único
  // libro y se ordenan cronológicamente antes de numerar (N° Op correlativo).
  const filasRaw = [];

  compras.forEach((c) => {
    // INMUTABILIDAD FISCAL: montos congelados en Bolívares (*MonedaExt) del
    // backend; sin conversiones en JavaScript.
    const lineas = c?.detalles?.$values || c?.detalles || [];
    const base = Number(c?.subtotalMonedaExt ?? 0)
      || lineas.reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0);
    const iva = Number(c?.ivaMonedaExt ?? 0);
    const total = Number(c?.totalMonedaExt ?? 0) || base + iva;
    const porTasa = (tasa) => lineas
      .filter((l) => Number(l.tasaIVA ?? 0) === tasa)
      .reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0);
    // IVA por alícuota calculado línea a línea: cuadra exactamente con el
    // crédito fiscal registrado en la factura (sin descuadres por redondeo).
    const ivaPorTasa = (tasa) => lineas
      .filter((l) => Number(l.tasaIVA ?? 0) === tasa)
      .reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0) * (tasa / 100), 0);

    let exento = porTasa(0);
    let base16 = porTasa(16);
    let iva16 = ivaPorTasa(16);
    let base31 = porTasa(31);
    let iva31 = ivaPorTasa(31);
    let base8 = porTasa(8);
    let iva8 = ivaPorTasa(8);

    // Sin desglose de líneas se aproxima: si hay IVA se atribuye a la
    // alícuota general (16%); si no, toda la base se considera exenta.
    if (lineas.length === 0) {
      if (iva > 0) { base16 = base; iva16 = iva; } else { exento = base; }
    }

    const proveedor = c.proveedor || {};
    const retencion = typeof retencionPorCompra?.get === 'function'
      ? retencionPorCompra.get(Number(c.id))
      : null;
    // Monto retenido YA en Bolívares (Bs.) congelado por el backend.
    const montoRet = retencion ? Number(retencion.montoRetenidoBs ?? retencion.montoRetenido ?? 0) : 0;

    sumTotal += total;
    sumExento += exento;
    sumB16 += base16; sumI16 += iva16;
    sumB31 += base31; sumI31 += iva31;
    sumB8 += base8; sumI8 += iva8;
    sumRet += montoRet;

    filasRaw.push({
      fecha: c.fechaCompra,
      celdas: [
        formatearFechaLibro(c.fechaCompra), proveedor.rif || 'S/RIF',
        `${proveedor.razonsocial || '—'}${c.isAnulada ? ' (ANULADA)' : ''}`,
        '01',
        retencion ? retencion.numeroComprobante : '',
        retencion?.fechaRetencion ? formatearFechaLibro(retencion.fechaRetencion) : '',
        c.numeroFactura || '—', c.numeroControl || '—', '', '',
        c.tipoTransaccion || '01-REG', '',
        fmtMoneda(total), fmtMoneda(exento),
        fmtMoneda(base16 + base31), base31 > 0 ? (base16 > 0 ? '16% / 31%' : '31%') : '16%', fmtMoneda(iva16 + iva31),
        fmtMoneda(base8), '8%', fmtMoneda(iva8),
        fmtMoneda(montoRet)
      ]
    });
  });

  gastos.forEach((g) => {
    // GASTO dentro del Libro de Compras: sus alícuotas aportan al crédito
    // fiscal del período (su cuenta contable se usa en el asiento, no en el
    // libro de la ley del IVA).
    const d = desgloseGasto(g);
    const retencion = typeof retencionPorGasto?.get === 'function'
      ? retencionPorGasto.get(Number(g.id))
      : null;
    const montoRet = retencion ? Number(retencion.montoRetenidoBs ?? retencion.montoRetenido ?? 0) : 0;

    sumTotal += d.total;
    sumExento += d.exento;
    sumB16 += d.base16; sumI16 += d.iva16;
    sumB31 += d.base31; sumI31 += d.iva31;
    sumB8 += d.base8; sumI8 += d.iva8;
    sumRet += montoRet;

    filasRaw.push({
      fecha: g.fecha,
      celdas: [
        formatearFechaLibro(g.fecha),
        g.proveedor?.rif || 'S/RIF',
        `${g.proveedor?.razonsocial || '— CAJA —'}${g.isAnulada ? ' (ANULADA)' : ''}`,
        '01',
        retencion ? retencion.numeroComprobante : '',
        retencion?.fechaRetencion ? formatearFechaLibro(retencion.fechaRetencion) : '',
        // Datos fiscales del documento soporte del gasto (obligatorios desde
        // el alta; fallback al concepto/S— para gastos antiguos sin captura).
        g.numeroFactura || g.concepto || 'GASTO',
        g.numeroControl || '—', '', '',
        g.tipoTransaccion || '01-REG', '',
        fmtMoneda(d.total), fmtMoneda(d.exento),
        fmtMoneda(d.base16 + d.base31), d.base31 > 0 ? (d.base16 > 0 ? '16% / 31%' : '31%') : '16%', fmtMoneda(d.iva16 + d.iva31),
        fmtMoneda(d.base8), '8%', fmtMoneda(d.iva8),
        fmtMoneda(montoRet)
      ]
    });
  });

  // Orden cronológico del libro combinado y numeración correlativa.
  filasRaw.sort((a, b) => new Date(a.fecha) - new Date(b.fecha));
  const filas = filasRaw.map((f, i) => [i + 1, ...f.celdas]);

  const anuladas = Number(totales?.anuladas || 0);
  const filaTotales = [
    '', '', '',
    `TOTALES (${filasRaw.length} op${anuladas > 0 ? ` · ${anuladas} anuladas` : ''})`,
    '', '', '', '', '', '', '', '', '',
    fmtMoneda(sumTotal), fmtMoneda(sumExento),
    fmtMoneda(sumB16 + sumB31), '', fmtMoneda(sumI16 + sumI31),
    fmtMoneda(sumB8), '', fmtMoneda(sumI8),
    fmtMoneda(sumRet)
  ];

  // --- RESUMEN DE FORMA 30: CRÉDITOS FISCALES (se inyecta al final del libro) ---
  // Ahora incluye el IVA de las facturas Y de los gastos del período (mismo
  // crédito fiscal deducible: casillas 14/16 y 10 del formulario 30).
  const totalBaseCreditos = sumExento + sumB16 + sumB31 + sumB8;
  const totalIvaCreditos = sumI16 + sumI31 + sumI8;

  const resumenExcel = [
    [], [], // Espacios en blanco
    ['', 'CRÉDITOS FISCALES', '', '', '', 'BASE IMPONIBLE', '', 'CRÉDITO FISCAL'],
    ['', '10', 'Compras no Gravadas y/o sin Derecho a Crédito Fiscal', '', '', sumExento, '', ''],
    ['', '11', 'Importación Gravadas por Alícuota General', '', '', 0, '', 0],
    ['', '12', 'Importaciones Gravadas por Alícuota General más Adicional', '', '', 0, '', 0],
    ['', '13', 'Importaciones Gravadas por Alícuota Reducida', '', '', 0, '', 0],
    ['', '14', 'Compras Internas Gravadas por Alícuota General 16%', '', '', sumB16, '', sumI16],
    ['', '15', 'Compras Internas Gravadas por Alícuota General más Adicional', '', '', sumB31, '', sumI31],
    ['', '16', 'Compras Internas Gravadas por Alícuota Reducida 8%', '', '', sumB8, '', sumI8],
    ['', '17', 'Total Compras y Créditos Fiscales del Período', '', '', totalBaseCreditos, '', totalIvaCreditos],
    ['', '18', 'Créditos Fiscales Totalmente Deducibles', '', '', '', '', totalIvaCreditos],
    ['', '19', 'Créditos Fiscales producto de la Aplicación del porcentaje de prorrata', '', '', '', '', 0],
    ['', '20', 'Total créditos fiscales deducibles', '', '', '', '', totalIvaCreditos],
    ['', '21', 'Excedente Créditos Fiscales del mes Anterior', '', '', '', '', 0],
    ['', '22', 'Reintegro Solicitado (sólo Exportadores)', '', '', '', '', 0],
    ['', '23', 'Reintegro Solicitado (entes exonerados)', '', '', '', '', 0],
    ['', '24', 'Ajustes a los Créditos Fiscales de períodos anteriores', '', '', '', '', 0],
    ['', '25', 'Certificados de Débitos Fiscales Exonerados', '', '', '', '', 0],
    ['', '26', 'Total Créditos Fiscales', '', '', '', '', totalIvaCreditos]
  ];

  // Fusiones del resumen: títulos en la fila 2 y descripciones (c2-c4) por ítem.
  const resumenMerges = [
    { s: { r: 2, c: 1 }, e: { r: 2, c: 4 } },
    { s: { r: 2, c: 5 }, e: { r: 2, c: 6 } }
  ];
  for (let r = 3; r <= 19; r += 1) resumenMerges.push({ s: { r, c: 2 }, e: { r, c: 4 } });

  const resumenPdf = {
    head: [['', 'CRÉDITOS FISCALES', 'BASE IMPONIBLE', 'CRÉDITO FISCAL']],
    body: [
      ['10', 'Compras no Gravadas y/o sin Derecho a Crédito Fiscal', fmtMoneda(sumExento), ''],
      ['11', 'Importación Gravadas por Alícuota General', fmtMoneda(0), fmtMoneda(0)],
      ['12', 'Importaciones Gravadas por Alícuota General más Adicional', fmtMoneda(0), fmtMoneda(0)],
      ['13', 'Importaciones Gravadas por Alícuota Reducida', fmtMoneda(0), fmtMoneda(0)],
      ['14', 'Compras Internas Gravadas por Alícuota General 16%', fmtMoneda(sumB16), fmtMoneda(sumI16)],
      ['15', 'Compras Internas Gravadas por Alícuota General más Adicional', fmtMoneda(sumB31), fmtMoneda(sumI31)],
      ['16', 'Compras Internas Gravadas por Alícuota Reducida 8%', fmtMoneda(sumB8), fmtMoneda(sumI8)],
      ['17', 'Total Compras y Créditos Fiscales del Período', fmtMoneda(totalBaseCreditos), fmtMoneda(totalIvaCreditos)],
      ['18', 'Créditos Fiscales Totalmente Deducibles', '', fmtMoneda(totalIvaCreditos)],
      ['19', 'Créditos Fiscales producto de la Aplicación del porcentaje de prorrata', '', fmtMoneda(0)],
      ['20', 'Total créditos fiscales deducibles', '', fmtMoneda(totalIvaCreditos)],
      ['21', 'Excedente Créditos Fiscales del mes Anterior', '', fmtMoneda(0)],
      ['22', 'Reintegro Solicitado (sólo Exportadores)', '', fmtMoneda(0)],
      ['23', 'Reintegro Solicitado (entes exonerados)', '', fmtMoneda(0)],
      ['24', 'Ajustes a los Créditos Fiscales de períodos anteriores', '', fmtMoneda(0)],
      ['25', 'Certificados de Débitos Fiscales Exonerados', '', fmtMoneda(0)],
      ['26', 'Total Créditos Fiscales', '', fmtMoneda(totalIvaCreditos)]
    ]
  };

  return {
    titulo: 'Libro de Compras y Gastos IVA (SENIAT)',
    empresa, periodo,
    columnas, indicesMonto,
    excelHeaders, excelMerges,
    filas, totales: filaTotales,
    resumenExcel, resumenMerges, resumenPdf
  };
};
// ---------------------------------------------------------------------------
// LIBRO DE GASTOS FISCALES (pestaña Compras y Gastos)
// ---------------------------------------------------------------------------
export const estructuraLibroGastos = ({ empresa, periodo, gastos }) => {
  const columnas = ['Fecha', 'Concepto', 'Categoría', 'Proveedor', 'Base (Bs.)', 'IVA (Bs.)', 'Total (Bs.)', 'Comprobante'];
  const indicesMonto = [4, 5, 6];

  let totalBase = 0;
  let totalIva = 0;
  const filas = gastos.map((g) => {
    // Montos congelados en Bolívares (Bs.); fallback al monto histórico (tasa 1).
    const base = Number(g.montoMonedaExt ?? g.monto ?? 0);
    const iva = Number(g.ivaMonedaExt ?? 0);
    totalBase += base;
    totalIva += iva;
    return [
      formatearFechaLibro(g.fecha),
      g.concepto || '—',
      g.categoria || '—',
      g.proveedor?.razonsocial || '—',
      fmtMoneda(base),
      iva > 0 ? fmtMoneda(iva) : 'EXENTO',
      fmtMoneda(base + iva),
      g.asientoContableId ? `Asiento #${g.asientoContableId}` : 'Sin comprobante'
    ];
  });

  return {
    titulo: 'Libro de Gastos Fiscales',
    empresa, periodo,
    columnas, indicesMonto,
    filas,
    totales: ['', `TOTALES (${gastos.length} gastos)`, '', '', fmtMoneda(totalBase), fmtMoneda(totalIva), fmtMoneda(totalBase + totalIva), '']
  };
};

// Convierte los montos con formato es-VE ("1.234,56") a número nativo para el
// Excel; devuelve null si la celda no es un monto.
const parseMonto = (texto) => {
  if (typeof texto !== 'string') return null;
  const limpio = texto.trim();
  if (!/^-?[\d.,]+$/.test(limpio)) return null;
  const normalizado = limpio.replace(/\./g, '').replace(',', '.');
  const numero = Number(normalizado);
  return isNaN(numero) ? null : numero;
};

// ---------------------------------------------------------------------------
// EXPORTACIÓN A PDF (AutoTable renderiza la tabla plana ultra compacta; el
// formato "legal" (oficio) apaisado maximiza el espacio para 22/23 columnas)
// ---------------------------------------------------------------------------
export const exportarLibroPdf = (estructura) => {
  if (!estructura) return;
  const { empresa, periodo } = estructura;

  const pdf = new jsPDF({ orientation: 'landscape', unit: 'pt', format: 'legal' });

  const dibujarMembrete = () => {
    pdf.setFontSize(10);
    pdf.setFont('helvetica', 'bold');
    pdf.text(`${empresa?.razonSocial || empresa?.nombre || 'EMPRESA'.toUpperCase()}`.toUpperCase(), 40, 36);
    pdf.text(`RIF ${empresa?.rif || 'J-000000000'}`, 40, 48);
    pdf.text(`${estructura.titulo} del ${formatearFechaLibro(periodo?.fechaInicio)} al ${formatearFechaLibro(periodo?.fechaFin)}`, 40, 60);
    pdf.setFont('helvetica', 'normal');
    pdf.text('Expresado en Bs. (moneda fiscal)', 40, 72);
  };

  // Alineación: columnas de monto a la derecha, resto a la izquierda.
  const columnStyles = {};
  estructura.columnas.forEach((_, idx) => {
    columnStyles[idx] = { halign: esColumnaMonto(estructura, idx) ? 'right' : 'left' };
  });

  const head = [estructura.columnas.map((col, idx) => ({
    content: col,
    styles: { halign: columnStyles[idx].halign }
  }))];
  const totales = estructura.totales.map((celda) => ({ content: celda, styles: { fontStyle: 'bold' } }));

  autoTable(pdf, {
    startY: 95,
    head,
    body: [...estructura.filas, totales],
    columnStyles,
    theme: 'plain',
    // Ancho explícito: evita el chequeo de auto-ajuste de AutoTable (ruido de
    // consola con columnas muy largas); las celdas largas se parten en líneas.
    tableWidth: '100%',
    // Ultra compactación para que las 23 columnas quepan en la hoja.
    styles: { fontSize: 6, cellPadding: 2, textColor: [0, 0, 0] },
    headStyles: { fontStyle: 'bold', borderBottom: '1px solid #000' },
    footStyles: { fontStyle: 'bold', borderTop: '1px solid #000' },
    margin: { top: 95, bottom: 50, left: 20, right: 20 },
    willDrawPage: () => dibujarMembrete()
  });

  // --- TABLA RESUMEN (Forma 30) al final del libro en PDF ---
  if (estructura.resumenPdf) {
    autoTable(pdf, {
      // Separación de 30px desde el final de la tabla principal (si no cabe,
      // AutoTable salta de página y el membrete se repite vía willDrawPage).
      startY: pdf.lastAutoTable.finalY + 30,
      head: estructura.resumenPdf.head,
      body: estructura.resumenPdf.body,
      theme: 'plain',
      tableWidth: 470, // 30 + 260 + 90 + 90: ancho fijo sin auto-chequeo
      styles: { fontSize: 7, cellPadding: 3, textColor: [0, 0, 0] },
      headStyles: { fontStyle: 'bold', borderBottom: '1px solid #000' },
      columnStyles: {
        0: { cellWidth: 30, fontStyle: 'bold' },
        1: { cellWidth: 260 },
        2: { halign: 'right', cellWidth: 90 },
        3: { halign: 'right', cellWidth: 90 }
      },
      margin: { top: 95, bottom: 50, left: 40, right: 40 },
      willDrawPage: () => dibujarMembrete()
    });
  }

  // Numeración al pie de cada hoja: "Página X de Y".
  const totalPaginas = pdf.internal.getNumberOfPages();
  const altoPagina = pdf.internal.pageSize.getHeight();
  for (let pagina = 1; pagina <= totalPaginas; pagina += 1) {
    pdf.setPage(pagina);
    pdf.setFontSize(8);
    pdf.setFont('helvetica', 'normal');
    pdf.text(`Página ${pagina} de ${totalPaginas}`, 40, altoPagina - 25);
  }

  const nombre = `${estructura.titulo.replace(/[\s()]+/g, '')}_${periodo?.nombre || 'Periodo'}.pdf`;
  pdf.save(nombre);
};
// ---------------------------------------------------------------------------
// EXPORTACIÓN A XLS (SheetJS) con cabeceras complejas fusionadas (SENIAT):
// membrete + cabeceras multi-nivel (!merges) + datos; los montos se escriben
// como NÚMEROS con formato "#,##0.00" (la edición comunitaria no serializa
// estilos de celda, por eso se usa el formato numérico nativo).
// ---------------------------------------------------------------------------
export const exportarLibroXls = (estructura) => {
  if (!estructura) return;
  const { empresa, periodo } = estructura;

  // Las estructuras con cabeceras SENIAT traen excelHeaders (2 filas); las
  // simples (Libro de Gastos) usan la fila única de columnas planas.
  const headerRows = estructura.excelHeaders || [estructura.columnas];

  const datosExcel = [
    [`${(empresa?.razonSocial || empresa?.nombre || 'EMPRESA').toUpperCase()}`],
    [`RIF ${empresa?.rif || 'J-000000000'}`],
    [`${estructura.titulo} del ${formatearFechaLibro(periodo?.fechaInicio)} al ${formatearFechaLibro(periodo?.fechaFin)}`],
    ['Expresado en Bs. (moneda fiscal)'],
    [], // fila en blanco de separación
    ...headerRows,
    ...estructura.filas,
    estructura.totales
  ];

  // El resumen Forma 30 se inyecta al final de la tabla principal; la fila de
  // inicio sirve además para desplazar sus fusiones de celdas.
  const filaInicioResumen = datosExcel.length;
  if (estructura.resumenExcel) datosExcel.push(...estructura.resumenExcel);

  const worksheet = XLSX.utils.aoa_to_sheet(datosExcel);

  // Fusiones: cabeceras SENIAT (+5 por el membrete) + fusiones del resumen
  // (desplazadas a la fila donde comienza el resumen dentro de la hoja).
  const merges = estructura.excelMerges
    ? estructura.excelMerges.map((m) => ({
      s: { r: m.s.r + 5, c: m.s.c },
      e: { r: m.e.r + 5, c: m.e.c }
    }))
    : [];
  if (estructura.resumenExcel && estructura.resumenMerges) {
    estructura.resumenMerges.forEach((m) => {
      merges.push({
        s: { r: m.s.r + filaInicioResumen, c: m.s.c },
        e: { r: m.e.r + filaInicioResumen, c: m.e.c }
      });
    });
  }
  if (merges.length > 0) worksheet['!merges'] = merges;

  // Conversión y formato de las celdas numéricas contables: en la tabla
  // principal los montos vienen como texto es-VE y se parsean; en el resumen
  // ya vienen como números nativos y sólo se les aplica el formato #,##0.00.
  const indicesMonto = estructura.indicesMonto || [];
  const primeraFilaDatos = 5 + headerRows.length;
  const range = XLSX.utils.decode_range(worksheet['!ref'] || 'A1');

  for (let R = 0; R <= range.e.r; R += 1) {
    for (let C = 0; C <= range.e.c; C += 1) {
      const cellAddress = XLSX.utils.encode_cell({ r: R, c: C });
      const celda = worksheet[cellAddress];
      if (!celda) continue;

      if (R >= primeraFilaDatos && R < filaInicioResumen && typeof celda.v === 'string') {
        if (indicesMonto.includes(C)) {
          const monto = parseMonto(celda.v);
          if (monto === null) continue;
          celda.t = 'n';
          celda.v = monto;
          celda.z = '#,##0.00';
        }
      } else if (typeof celda.v === 'number') {
        celda.t = 'n';
        celda.z = '#,##0.00';
      }
    }
  }

  const workbook = XLSX.utils.book_new();
  const nombreHoja = 'Libro Fiscal';
  XLSX.utils.book_append_sheet(workbook, worksheet, nombreHoja);

  // Repetición automática del membrete y las cabeceras al imprimir.
  worksheet['!margins'] = { left: 0.4, right: 0.4, top: 0.55, bottom: 0.5, header: 0.3, footer: 0.3 };
  workbook.Workbook = {
    Names: [
      { Name: '_xlnm.Print_Titles', Sheet: 0, Ref: `'${nombreHoja}'!$1:$${5 + headerRows.length}` }
    ]
  };

  const nombre = `${estructura.titulo.replace(/[\s()]+/g, '')}_${periodo?.nombre || 'Periodo'}.xlsx`;
  XLSX.writeFile(workbook, nombre);
};




