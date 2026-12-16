// Utilidades compartidas de impresión para Factura Fiscal Resumida (PA SNAT/2011/0071)
// y Anexo No Fiscal Vinculado (Opción A — ERP Clínica).

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const round2 = (v) => Math.round(num(v) * 100) / 100;
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(num(v));
export const fmtTasa4 = (v) => new Intl.NumberFormat('de-DE', { minimumFractionDigits: 4, maximumFractionDigits: 4 }).format(num(v));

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

/**
 * Construye líneas resumidas exactas en cliente cuando aún no existe SnapshotFiscalJson,
 * garantizando cuadre al céntimo: MontoBs = SUM(hijas.subtotalBs).
 */
export const agruparLineasResumenClinico = (items = [], categoriaDeFn, tasaVal = 1, numeroFactura = '') => {
  const tasaSegura = num(tasaVal) > 0 ? num(tasaVal) : 1;
  const enriquecidos = items.map((l) => {
    const cantidad = num(l.cantidad);
    const precioUsd = num(l.precioMonedaBase ?? l.precioUnitarioMonedaBase);
    const ivaPct = num(l.porcentajeIva ?? l.tasaIVA ?? 0);
    const catFiscal = resolverCategoriaFiscalItem(l, categoriaDeFn);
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
      : (ivaPct > 0 ? round2(subtotalBs * 0.16) : 0);

    return {
      raw: l,
      catFiscal,
      esGravado: ivaPct > 0,
      esTerceros: catFiscal === 'HONORARIOS_TERCEROS' || Boolean(l.esCuentaDeTerceros),
      cantidad,
      precioUsd,
      precioUnitarioBs,
      subtotalUsd,
      subtotalBs,
      ivaBs,
      ivaPct,
      codigoProd: l.codigoProd || '',
      descripcion: l.descripcionSnapshot || l.descripcion || l.codigoProd || 'Ítem',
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
    const key = `${item.catFiscal}|${item.esGravado ? 'G' : 'E'}|${item.esTerceros ? 'T' : 'P'}`;
    if (!gruposMap.has(key)) gruposMap.set(key, []);
    gruposMap.get(key).push(item);
  }

  const gruposOrdenados = Array.from(gruposMap.values()).sort((a, b) => {
    const oa = ordenCat[a[0].catFiscal] || 99;
    const ob = ordenCat[b[0].catFiscal] || 99;
    if (oa !== ob) return oa - ob;
    return Number(a[0].esGravado) - Number(b[0].esGravado);
  });

  const lineas = [];
  for (const grp of gruposOrdenados) {
    const { catFiscal, esGravado } = grp[0];
    const esExento = !esGravado;
    const tasaIva = esGravado ? 16 : 0;

    if (catFiscal === 'IMG_LAB') {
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
    } else if (catFiscal === 'ATENCION_CLINICA' || catFiscal === 'MEDICAMENTOS') {
      const subUsd = round2(grp.reduce((s, x) => s + x.subtotalUsd, 0));
      const montoBs = round2(grp.reduce((s, x) => s + x.subtotalBs, 0));
      const ivaBs = round2(grp.reduce((s, x) => s + x.ivaBs, 0));
      const textoLegal = catFiscal === 'ATENCION_CLINICA'
        ? `Servicio de Enfermería y Atención Clínica Integral (Incluye insumos médico-quirúrgicos inherentes al procedimiento, según Anexo No Fiscal N° ${numeroFactura || ''})`
        : `Suministro de Medicamentos en Atención Clínica (Según Anexo No Fiscal N° ${numeroFactura || ''})`;

      lineas.push({
        seccion: 'GASTOS CLÍNICOS',
        categoriaFiscalClinica: catFiscal,
        descripcion: textoLegal,
        cantidad: 1,
        precioUnitarioUSD: subUsd,
        subtotalUSD: subUsd,
        precioUnitarioBs: montoBs,
        montoBs,
        ivaBs,
        tasaIVA: tasaIva,
        esExento,
        esCuentaDeTerceros: false
      });
    } else if (catFiscal === 'HONORARIOS_TERCEROS') {
      // PROHIBIDO AGRUPAR honorarios médicos (Art. 10 LIVA)
      for (const x of grp) {
        lineas.push({
          seccion: 'HONORARIOS PROFESIONALES',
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
          esCuentaDeTerceros: true,
          medicoId: x.medicoId,
          medicoNombre: x.medicoNombre,
          medicoRif: x.medicoRif,
          medicoEspecialidad: x.medicoEspecialidad
        });
      }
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

  const limpiarFrame = () => {
    if (iframe.parentNode) iframe.parentNode.removeChild(iframe);
  };

  frameDoc.open();
  frameDoc.write(html);
  frameDoc.close();
  frameWin.onafterprint = limpiarFrame;

  setTimeout(() => {
    frameWin.focus();
    frameWin.print();
  }, 150);
};

const construirLeyendaPagos = (pagosLote = [], aplicacionesLote = [], financiadoLoteUSD = 0, numeroOrdenCasheaLote = null, cab = {}, tasaVal = 1, cuentasBancarias = []) => {
  const partes = [];
  for (const p of pagosLote) {
    const esUsd = esMetodoUsd(p.metodoPago);
    const bancoObj = p.bancoNombre
      ? { banco: p.bancoNombre }
      : (p.cuentaBancariaId ? cuentasBancarias.find((b) => Number(b.id) === Number(p.cuentaBancariaId)) : null);
    const detalleBancoRef = [bancoObj?.banco, p.referencia ? `Ref. ${p.referencia}` : null].filter(Boolean).join(' · ');
    const etiqueta = METODOS_LABEL[p.metodoPago] || p.metodoPago;
    const montoFmt = esUsd ? `$${fmt2(p.montoMonedaBase)}` : `${fmtBs(p.montoMonedaExt)} Bs.`;
    partes.push(`${esc(etiqueta)}${detalleBancoRef ? ` (${esc(detalleBancoRef)})` : ''}: ${montoFmt}`);
  }
  for (const a of aplicacionesLote) {
    partes.push(`Anticipo ANT-${a.anticipoPacienteId}: $${fmt2(a.montoUSD)}`);
  }
  if (num(financiadoLoteUSD) > 0.004) {
    const finBs = fmtBs(num(financiadoLoteUSD) * tasaVal);
    if (cab.esCashea) {
      partes.push(`Financiado Cashea (${esc(numeroOrdenCasheaLote || cab.numeroOrdenCashea || 'Orden')}): $${fmt2(financiadoLoteUSD)} (${finBs} Bs.)`);
    } else {
      partes.push(`Saldo CxC (${esc(cab.financiadorTipo || 'PACIENTE')}): $${fmt2(financiadoLoteUSD)} (${finBs} Bs.)`);
    }
  }
  return partes.length > 0
    ? `<div class="leyenda-pagos"><b>Pagos / Liquidación:</b> ${partes.join(' | ')}</div>`
    : '';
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
    const fechaEmision = new Date(venta.fechaVenta || Date.now()).toLocaleDateString('es-VE');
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
      lineasImprimir = rawLineas.map((x) => ({
        seccion: x.Seccion ?? x.seccion ?? 'GASTOS CLÍNICOS',
        categoriaFiscalClinica: x.CategoriaFiscalClinica ?? x.categoriaFiscalClinica ?? 'ATENCION_CLINICA',
        descripcion: x.Descripcion ?? x.descripcion ?? '',
        cantidad: num(x.Cantidad ?? x.cantidad ?? 1),
        precioUnitarioBs: num(x.PrecioUnitarioBs ?? x.precioUnitarioBs ?? 0),
        subtotalUSD: num(x.SubtotalUSD ?? x.subtotalUSD ?? 0),
        montoBs: num(x.MontoBs ?? x.montoBs ?? 0),
        esExento: Boolean(x.EsExento ?? x.esExento ?? true),
        esCuentaDeTerceros: Boolean(x.EsCuentaDeTerceros ?? x.esCuentaDeTerceros ?? false),
        medicoNombre: x.MedicoNombre ?? x.medicoNombre ?? null,
        medicoRif: x.MedicoRif ?? x.medicoRif ?? null,
        medicoEspecialidad: x.MedicoEspecialidad ?? x.medicoEspecialidad ?? null
      }));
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
          descripcion: l.descripcionSnapshot || l.descripcion || l.codigoProd || 'Ítem',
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

    const cuerpoSecciones = SECCIONES_ORDEN.map((sec) => {
      const itemsSec = lineasImprimir.filter((l) => l.seccion === sec.key);
      if (!itemsSec.length) return '';

      let subSecBs = 0;
      const filas = itemsSec.map((l) => {
        subSecBs = round2(subSecBs + num(l.montoBs));
        const marcaExento = l.esExento ? ' (E)' : '';
        const infoMedico = (sec.key === 'HONORARIOS PROFESIONALES' && l.medicoNombre)
          ? `<span class="medico-tag">${esc(l.medicoNombre)}${l.medicoRif ? ' · RIF: ' + esc(l.medicoRif) : ''}${l.medicoEspecialidad ? ' · ' + esc(l.medicoEspecialidad) : ''}</span>`
          : '';
        // OMITIR UNIDADES EN LA FACTURA FISCAL: nunca imprimir (${unidad}) junto a la descripción
        return `
          <tr>
            <td>${esc(l.descripcion)}${infoMedico}</td>
            <td class="num">${fmtBs(l.precioUnitarioBs)} Bs.</td>
            <td class="cen">${l.cantidad}</td>
            <td class="num referencia-usd">USD $ ${fmt2(l.subtotalUSD)}</td>
            <td class="num monto-bs">${fmtBs(l.montoBs)} Bs.${marcaExento}</td>
          </tr>`;
      }).join('');

      return `
        <tr class="sec-titulo"><td colspan="5">${sec.titulo}</td></tr>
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

    const leyendaPagosHtml = construirLeyendaPagos(pagosLote, aplicacionesLote, financiadoLoteUSD, numeroOrdenCasheaLote, cab, tasaVal, cuentasBancarias);
    const marcaAnulado = venta.isAnulada
      ? `<div class="watermark-anulado">ANULADO${venta.observacionAnulacion ? `<div class="watermark-sub">${esc(venta.observacionAnulacion)}</div>` : ''}</div>`
      : '';

    return `
      <div class="hoja-factura ${!esUltimaHoja ? 'salto-pagina' : ''}">
        ${marcaAnulado}
        <div class="zona-preimpresa-superior">
          <div class="ref-control">Ref. Control: ${esc(controlAsignado || venta.numeroControl || 'DIGITAL')}</div>
        </div>

        <div class="cabecera-fiscal">
          <div class="fila-superior">
            <span><b>Factura N°:</b> ${esc(venta.numeroFactura || '')}</span>
            <span><b>Forma de pago:</b> ${formaPagoTxt}</span>
            <span><b>Fecha:</b> ${fechaEmision}</span>
          </div>
          <div><b>Cliente:</b> ${esc(cab.cliente?.nombre || 'CLIENTE EVENTUAL')} &nbsp;|&nbsp; <b>RIF:</b> ${esc(cab.cliente?.rif || 'N/A')}</div>
          <div><b>Dirección:</b> ${esc(cab.cliente?.direccion || 'Ciudad Bolívar')}${cab.cliente?.telefono ? ' &nbsp;|&nbsp; <b>Tel.:</b> ' + esc(cab.cliente.telefono) : ''}</div>
          <div class="datos-paciente">
            <span><b>Paciente:</b> ${esc(cab.paciente || '-')}</span> &nbsp;|&nbsp;
            <span><b>Cédula / HC:</b> ${esc(cab.cedulaHistoria || '-')}</span> &nbsp;|&nbsp;
            <span><b>Médico Tratante:</b> ${esc(cab.medicoTratanteNombre || '-')}</span>
            ${cab.cartaAval ? ` &nbsp;|&nbsp; <b>Clave / Carta Aval:</b> ${esc(cab.cartaAval)}` : ''}
          </div>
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
              <th>Total USD</th>
              <th>Total Bs.</th>
            </tr>
            <tr>
              <td>${fmtBs(exentoBs)} Bs.</td>
              <td>${fmtBs(subTotalBs)} Bs.</td>
              <td>${fmtBs(baseImpBs)} Bs.</td>
              <td>16,0</td>
              <td>${fmtBs(ivaBs)} Bs.</td>
              <td><b>$ ${fmt2(totalUsd)}</b></td>
              <td><b>${fmtBs(totalBs)} Bs.</b></td>
            </tr>
          </table>

          <div class="clausulas">
            <div>Total facturado en USD ${fmt2(totalUsd)} calculado a tasa oficial BCV de ${fmtTasa4(tasaVal)} Bs./USD según G.O. N° 41.520.</div>
            <div>De conformidad con el Art. 10 de la LIVA y Art. 4 de su Reglamento, los honorarios médicos son facturados por cuenta de terceros y no forman parte de los ingresos de la clínica.</div>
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
  const fechaEmision = new Date(doc.fechaVenta || Date.now()).toLocaleDateString('es-VE');
  const detalles = Array.isArray(doc.detalles) ? doc.detalles : [];

  const detallesEnriquecidos = detalles.map((d) => {
    const catFiscal = resolverCategoriaFiscalItem(d);
    const cant = num(d.cantidad);
    const pUsd = num(d.precioUnitarioMonedaBase ?? d.precioMonedaBase);
    const pBs = d.precioUnitarioMonedaExt != null ? num(d.precioUnitarioMonedaExt) : round2(pUsd * tasaVal);
    const subUsd = d.subtotalLineaMonedaBase != null ? num(d.subtotalLineaMonedaBase) : round2(pUsd * cant);
    const subBs = d.subtotalLineaMonedaExt != null ? num(d.subtotalLineaMonedaExt) : round2(pBs * cant);
    return {
      ...d,
      catFiscal,
      cantidad: cant,
      unidad: d.nombreUnidad || d.unidad || 'UNIDAD',
      descripcion: d.descripcionSnapshot || d.descripcion || d.codigoProd || 'Ítem',
      precioUnitarioBs: pBs,
      subtotalUSD: subUsd,
      montoBs: subBs,
      esExento: num(d.tasaIVA ?? d.porcentajeIva ?? 0) <= 0
    };
  });

  const seccionesEspejo = [
    { key: 'IMG_LAB', titulo: 'Estudios de Imagenología / Laboratorio' },
    { key: 'ATENCION_CLINICA', titulo: 'Enfermería, Atención Clínica e Insumos Médico-Quirúrgicos Inherentes' },
    { key: 'MEDICAMENTOS', titulo: 'Medicamentos Suministrados en Atención Clínica' },
    { key: 'HOSPEDAJE', titulo: 'Hospitalización' },
    { key: 'COMIDA', titulo: 'Alimentación y Dietas' },
    { key: 'GRAVADOS_OTROS', titulo: 'Otros Bienes y Servicios Gravados' }
  ];

  let subtotalPropioBs = 0;
  let subtotalPropioUsd = 0;

  const cuerpoEspejoHtml = seccionesEspejo.map((sec) => {
    const items = detallesEnriquecidos.filter((d) => d.catFiscal === sec.key);
    if (!items.length) return '';

    let secBs = 0;
    let secUsd = 0;
    const rows = items.map((d) => {
      secBs = round2(secBs + d.montoBs);
      secUsd = round2(secUsd + d.subtotalUSD);
      return `
        <tr>
          <td>${esc(d.descripcion)}</td>
          <td class="cen">${esc(d.unidad)}</td>
          <td class="cen">${d.cantidad}</td>
          <td class="num">${fmtBs(d.precioUnitarioBs)} Bs.</td>
          <td class="num ref-usd">$ ${fmt2(d.subtotalUSD)}</td>
          <td class="num">${fmtBs(d.montoBs)} Bs.${d.esExento ? ' (E)' : ''}</td>
        </tr>`;
    }).join('');

    subtotalPropioBs = round2(subtotalPropioBs + secBs);
    subtotalPropioUsd = round2(subtotalPropioUsd + secUsd);

    return `
      <tr class="sec-titulo"><td colspan="6">${sec.titulo}</td></tr>
      ${rows}
      <tr class="sec-total">
        <td colspan="4" class="num">Subtotal ${sec.titulo}:</td>
        <td class="num ref-usd">$ ${fmt2(secUsd)}</td>
        <td class="num">${fmtBs(secBs)} Bs.</td>
      </tr>`;
  }).join('');

  const honorarios = detallesEnriquecidos.filter((d) => d.catFiscal === 'HONORARIOS_TERCEROS');
  let subtotalHonBs = 0;
  let subtotalHonUsd = 0;
  const honorariosRows = honorarios.map((h) => {
    subtotalHonBs = round2(subtotalHonBs + h.montoBs);
    subtotalHonUsd = round2(subtotalHonUsd + h.subtotalUSD);
    return `
      <tr>
        <td>
          ${esc(h.descripcion)}
          ${h.medicoNombre ? `<span class="medico-sub">${esc(h.medicoNombre)}${h.medicoRif ? ' · RIF: ' + esc(h.medicoRif) : ''}${h.medicoEspecialidad ? ' · ' + esc(h.medicoEspecialidad) : ''}</span>` : ''}
        </td>
        <td class="cen">${esc(h.unidad)}</td>
        <td class="cen">${h.cantidad}</td>
        <td class="num">${fmtBs(h.precioUnitarioBs)} Bs.</td>
        <td class="num ref-usd">$ ${fmt2(h.subtotalUSD)}</td>
        <td class="num">${fmtBs(h.montoBs)} Bs.</td>
      </tr>`;
  }).join('');

  const totalConciliadoBs = round2(subtotalPropioBs + subtotalHonBs);
  const totalConciliadoUsd = round2(subtotalPropioUsd + subtotalHonUsd);

  const marcaAnulado = doc.isAnulada
    ? `<div class="watermark-anulado">ANULADO${doc.observacionAnulacion ? `<div class="watermark-sub">${esc(doc.observacionAnulacion)}</div>` : ''}</div>`
    : '';

  return `
    <!doctype html>
    <html>
      <head>
        <meta charset="utf-8" />
        <title>Anexo No Fiscal — Soporte N° ${esc(doc.numeroFactura || '')}</title>
        <style>
          @page { size: letter; margin: 12mm; }
          body { font-family: Arial, "Helvetica Neue", Helvetica, sans-serif; font-size: 9.5px; line-height: 1.35; color: #111; margin: 0; }
          .pagina-anexo { position: relative; }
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
              <span><b>Anexo a Documento Fiscal Soporte N°:</b> ${esc(doc.numeroFactura || '')}</span>
              <span><b>N° Control Preimpreso:</b> ${esc(doc.numeroControl || 'DIGITAL')}</span>
              <span><b>Fecha:</b> ${fechaEmision}</span>
            </div>
            <div>
              <b>Paciente:</b> ${esc(doc.paciente || '-')} &nbsp;|&nbsp;
              <b>Cédula / HC:</b> ${esc(doc.cedulaHistoria || '-')} &nbsp;|&nbsp;
              <b>Médico Tratante:</b> ${esc(doc.medicoTratanteNombre || '-')}
            </div>
            <div>
              <b>Cliente / Responsable:</b> ${esc(doc.cliente?.nombre || 'CLIENTE EVENTUAL')} (${esc(doc.cliente?.rif || 'N/A')}) &nbsp;|&nbsp;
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
            <div class="titulo-conc">Referencia de Conciliación con Documento Fiscal Soporte (Honorarios por Cuenta de Terceros)</div>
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
                  <td class="num ref-usd">$ ${fmt2(subtotalHonUsd)}</td>
                  <td class="num">${fmtBs(subtotalHonBs)} Bs.</td>
                </tr>
              </tbody>
            </table>
          </div>` : ''}

          <div class="resumen-conc">
            <span>Total Base Conciliada Ref. USD: $ ${fmt2(totalConciliadoUsd)}</span>
            <span>Total Base Conciliada Bs.: ${fmtBs(totalConciliadoBs)} Bs.</span>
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

export const obtenerYImprimirDocumentoClinico = async ({ API_URL, headers, empresaId, ventaId, tipo = 'factura' }) => {
  const res = await fetch(`${API_URL}/Ventas/${ventaId}/documento-clinico?empresaId=${empresaId}`, {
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
    emisionResumida: Boolean(doc.emisionResumidaClinica)
  };
  const lote = {
    items: doc.detalles || [],
    totalBase: doc.totalMonedaBase,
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
