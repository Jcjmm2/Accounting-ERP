import { useContext } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fmt, TIPOS_TRANSACCION } from './libroComprasHelpers';
import SelectorPeriodoDoc from './SelectorPeriodoDoc';
import SelectorTasaYRetencionFiscal from './SelectorTasaYRetencionFiscal';
import { diaIso } from './periodoDocHelper';
import AlertaDuplicadoFiscal from './AlertaDuplicadoFiscal';
import { normalizarDocTexto } from './useVerificacionDuplicadoFiscal';
import {
  barraPieFormulario,
  botonIconoInline,
  controlFiscal,
  grid12,
  labelFiscal
} from '../../components/Fiscal/fiscalFormStyles';

// ---------------------------------------------------------------------------
// FORMULARIO DE ALTA DE FACTURA DE COMPRA FISCAL: documento declarativo con
// líneas de producto, captura en BOLÍVARES, SIN efectos en inventario.
// Presentacional: el estado y la guarda viven en useAltaCompraFiscal (prop
// `alta`); el catálogo de proveedores lo aporta la página. La fecha de emisión
// puede ser anterior al periodo de imputación, pero no posterior a su cierre.
// ---------------------------------------------------------------------------
export default function FormularioCompraFiscal({ alta, proveedores, tasa, onNuevoProveedor, onCancelar }) {
  const { periodos, empresaActiva } = useContext(ConfigContext);
  const {
    formCompra, setFormCompra, lineasCompra,
    buscadorProd, resultadosProd, buscarProdFiscal,
    agregarLineaCompra, modificarLineaCompra, quitarLineaCompra,
    totalesFormCompra, contabilizarAuto, setContabilizarAuto,
    guardandoCompra, guardarCompraFiscal,
    cambiarFechaCompra, cambiarPeriodoCompra, avisoPeriodo,
    avisoEmision, esEmisionAnterior, duplicado, tasaHook
  } = alta;

  const manejarBlurFiscal = (campo, valor) => {
    const normalizado = normalizarDocTexto(valor);
    setFormCompra((prev) => ({ ...prev, [campo]: normalizado }));
    duplicado?.verificarDuplicado({ [campo]: normalizado });
  };

  return (
    <>
      <div className="fiscal-grid" style={{ ...grid12, marginBottom: '12px' }}>
        <div className="fiscal-span-2">
          <label style={labelFiscal}>Fecha Emisión (Factura)</label>
          <input
            type="date"
            value={formCompra.fecha}
            max={diaIso(alta.periodoDocCompra?.fechaFin)}
            onChange={(e) => cambiarFechaCompra(e.target.value)}
            style={controlFiscal}
          />
        </div>
        <div className="fiscal-span-5">
          <SelectorPeriodoDoc
            label="Período Imputación (Libro / F.30)"
            periodos={periodos}
            periodoId={formCompra.periodoId}
            onChange={cambiarPeriodoCompra}
          />
        </div>
        <div className="fiscal-span-5">
          <label style={labelFiscal}>Proveedor</label>
          <div style={{ display: 'flex', gap: '6px' }}>
            <select
              value={formCompra.codigoProv}
              onChange={(e) => {
                const val = e.target.value;
                const prov = proveedores.find((p) => String(p.codigoProv) === String(val));
                const esEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');
                const dias = Number.isFinite(Number(prov?.diasCredito)) ? Number(prov.diasCredito) : 15;
                const fBase = /^\d{4}-\d{2}-\d{2}/.test(String(formCompra.fecha || ''))
                  ? new Date(`${String(formCompra.fecha).slice(0, 10)}T12:00:00`)
                  : new Date();
                fBase.setDate(fBase.getDate() + dias);
                const pctProv = (prov?.porcentajeRetencionIvaHabitual !== null && prov?.porcentajeRetencionIvaHabitual !== undefined)
                  ? Number(prov.porcentajeRetencionIvaHabitual)
                  : (Number(empresaActiva?.tasaRetencionIvaDefecto) || 75);
                setFormCompra((prev) => ({
                  ...prev,
                  codigoProv: val,
                  fechaVencimiento: fBase.toISOString().slice(0, 10),
                  porcentajeRetencionIva: esEspecial ? (val ? pctProv : (Number(empresaActiva?.tasaRetencionIvaDefecto) || 75)) : 0
                }));
              }}
              style={{ ...controlFiscal, width: 0, flex: 1, minWidth: 0 }}
            >
              <option value="">Seleccione…</option>
              {proveedores.map((p) => (
                <option key={p.codigoProv} value={p.codigoProv}>{p.razonsocial} ({p.rif || 'S/RIF'})</option>
              ))}
            </select>
            <button
              type="button"
              onClick={onNuevoProveedor}
              title="Alta rápida de proveedor (nuevo RIF) sin salir del libro fiscal"
              style={{ ...botonIconoInline, background: '#16a34a', color: '#fff' }}
            >
              ➕
            </button>
          </div>
        </div>
      </div>
      {proveedores.length === 0 && (
        <div style={{ color: '#fbbf24', fontSize: '0.75rem', marginBottom: '12px' }}>
          No hay proveedores en esta empresa. Use ➕ para dar de alta un RIF nuevo.
        </div>
      )}

      <div className="fiscal-grid" style={{ ...grid12, marginBottom: '14px' }}>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>N° Factura *</label>
          <input
            type="text"
            value={formCompra.numeroFactura}
            onChange={(e) => setFormCompra({ ...formCompra, numeroFactura: e.target.value })}
            onBlur={(e) => manejarBlurFiscal('numeroFactura', e.target.value)}
            placeholder="F-0001"
            style={{
              ...controlFiscal,
              borderColor: duplicado?.estadoDuplicado?.existeExacto ? '#ef4444' : undefined
            }}
          />
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>N° Control {formCompra.tipoTransaccion === '01' ? '*' : '(opcional 02/03)'}</label>
          <input
            type="text"
            value={formCompra.numeroControl}
            onChange={(e) => setFormCompra({ ...formCompra, numeroControl: e.target.value })}
            onBlur={(e) => manejarBlurFiscal('numeroControl', e.target.value)}
            placeholder="00-00000000 (o S/N)"
            style={controlFiscal}
          />
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>Tipo (SENIAT)</label>
          <select value={formCompra.tipoTransaccion} onChange={(e) => setFormCompra({ ...formCompra, tipoTransaccion: e.target.value })} style={controlFiscal}>
            {TIPOS_TRANSACCION.map((t) => <option key={t.valor} value={t.valor}>{t.etiqueta}</option>)}
          </select>
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal} title="La factura de compra fiscal se registra en bolívares">Moneda fiscal</label>
          <input type="text" value="Bs. (VES)" readOnly title="La factura de compra fiscal se registra en bolívares" style={{ ...controlFiscal, color: '#94a3b8' }} />
        </div>
      </div>

      <SelectorTasaYRetencionFiscal
        fechaEmision={formCompra.fecha}
        tasaHook={tasaHook}
        porcentajeRetencionIva={formCompra.porcentajeRetencionIva}
        onChangePorcentajeRetencionIva={(val) => setFormCompra((prev) => ({ ...prev, porcentajeRetencionIva: val }))}
        ivaTotalBs={totalesFormCompra.iva}
        esCredito={Boolean(formCompra.esCredito)}
        onChangeEsCredito={(val) => setFormCompra((prev) => ({ ...prev, esCredito: Boolean(val) }))}
        fechaVencimiento={formCompra.fechaVencimiento || ''}
        onChangeFechaVencimiento={(val) => setFormCompra((prev) => ({ ...prev, fechaVencimiento: val }))}
      />

      <AlertaDuplicadoFiscal
        verificando={duplicado?.verificandoDuplicado}
        estadoDuplicado={duplicado?.estadoDuplicado}
        confirmarMaquinaDistinta={duplicado?.confirmarMaquinaDistinta}
        onToggleConfirmarMaquinaDistinta={duplicado?.setConfirmarMaquinaDistinta}
      />

      {/* Aviso: factura emitida en fecha anterior al periodo de imputación */}
      {esEmisionAnterior && (
        <div style={{ background: '#172554', border: '1px solid #3b82f6', color: '#93c5fd', padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '14px' }}>
          ℹ️ {avisoEmision}
        </div>
      )}

      {/* Aviso: el documento se imputa a un periodo distinto del contexto */}
      {avisoPeriodo && (
        <div style={{ background: '#3a2f05', border: '1px solid #f59e0b', color: '#fcd34d', padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '14px' }}>
          ⚠️ {avisoPeriodo}
        </div>
      )}

      <div style={{ position: 'relative', marginBottom: '10px' }}>
        <input
          type="text"
          value={buscadorProd}
          onChange={(e) => buscarProdFiscal(e.target.value)}
          placeholder="🔍 Buscar producto para agregar una línea…"
          style={controlFiscal}
        />
        {resultadosProd.length > 0 && (
          <div style={{ position: 'absolute', left: 0, right: 0, top: '100%', zIndex: 30, background: '#0f172a', border: '1px solid #334155', borderRadius: '8px', maxHeight: '220px', overflowY: 'auto' }}>
            {resultadosProd.map((p) => (
              <div key={`${p.idProductoUnidad}-${p.codigoProd}`} onClick={() => agregarLineaCompra(p)} style={{ padding: '8px 12px', cursor: 'pointer', display: 'flex', justifyContent: 'space-between', borderBottom: '1px solid #1f2937' }}>
                <span style={{ fontSize: '0.8rem' }}>{p.descripcion} <b style={{ color: '#94a3b8' }}>({p.unidad})</b></span>
                <b style={{ color: '#34d399' }}>Bs. {(Number(p.costoUSD || p.costoUnitarioMonedaBase || p.precioUSD || 0) * (Number(tasa) || 1)).toFixed(2)} · IVA {p.porcentajeIva || 0}%</b>
              </div>
            ))}
          </div>
        )}
      </div>

      {lineasCompra.length > 0 && (
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem', marginBottom: '12px' }}>
          <thead>
            <tr style={{ color: '#86efac', textAlign: 'left' }}>
              <th style={{ padding: '6px' }}>Producto</th>
              <th style={{ padding: '6px' }}>Cant.</th>
              <th style={{ padding: '6px' }}>Costo (Bs.)</th>
              <th style={{ padding: '6px' }}>IVA %</th>
              <th style={{ padding: '6px', textAlign: 'right' }}>IVA (Bs.)</th>
              <th style={{ padding: '6px', textAlign: 'right' }}>Subtotal (Bs.)</th>
              <th style={{ padding: '6px' }}></th>
            </tr>
          </thead>
          <tbody>
            {lineasCompra.map((l, idx) => (
              <tr key={`${l.idProductoUnidad}-${idx}`} style={{ borderTop: '1px solid #1f2937' }}>
                <td style={{ padding: '6px' }}>{l.descripcion} <span style={{ color: '#64748b' }}>({l.unidad})</span></td>
                <td style={{ padding: '6px' }}>
                  <input type="number" min="0.001" step="0.001" value={l.cantidad} onChange={(e) => modificarLineaCompra(idx, 'cantidad', e.target.value)} style={{ ...controlFiscal, width: '80px' }} />
                </td>
                <td style={{ padding: '6px' }}>
                  <input type="number" min="0" step="0.01" value={l.costo} onChange={(e) => modificarLineaCompra(idx, 'costo', e.target.value)} style={{ ...controlFiscal, width: '90px' }} />
                </td>
                <td style={{ padding: '6px' }}>
                  <select value={l.tasaIVA} onChange={(e) => modificarLineaCompra(idx, 'tasaIVA', Number(e.target.value))} style={controlFiscal}>
                    <option value={0}>0%</option>
                    <option value={8}>8%</option>
                    <option value={16}>16%</option>
                  </select>
                </td>
                <td style={{ padding: '6px', textAlign: 'right' }}>
                  {Number(l.tasaIVA) === 0
                    ? <span style={{ background: '#334155', color: '#cbd5e1', borderRadius: '6px', padding: '1px 6px', fontSize: '0.7rem', fontWeight: 'bold' }}>EXENTO</span>
                    : fmt(Number(l.costo) * Number(l.cantidad) * (Number(l.tasaIVA) / 100))}
                </td>
                <td style={{ padding: '6px', textAlign: 'right' }}>{fmt(Number(l.costo) * Number(l.cantidad))}</td>
                <td style={{ padding: '6px', textAlign: 'center' }}>
                  <button onClick={() => quitarLineaCompra(idx)} title="Quitar línea" style={{ background: '#7f1d1d', color: '#fff', border: 'none', borderRadius: '5px', padding: '3px 8px', cursor: 'pointer' }}>🗑️</button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <div style={{ borderTop: '1px solid #334155', paddingTop: '12px', marginTop: '14px', fontSize: '0.85rem', lineHeight: '1.7' }}>
        <div>
          <b style={{ color: '#94a3b8' }}>Exento:</b> Bs. {fmt(totalesFormCompra.exento)}
          {' · '}<b style={{ color: '#a78bfa' }}>Base 8%:</b> Bs. {fmt(totalesFormCompra.base8)}
          {' + '}<b style={{ color: '#a78bfa' }}>IVA 8%:</b> Bs. {fmt(totalesFormCompra.iva8)}
          {' · '}<b style={{ color: '#34d399' }}>Base 16%:</b> Bs. {fmt(totalesFormCompra.base16)}
          {' + '}<b style={{ color: '#34d399' }}>IVA 16%:</b> Bs. {fmt(totalesFormCompra.iva16)}
        </div>
        <div>
          <b>Base:</b> Bs. {fmt(totalesFormCompra.subtotal)} · <b>IVA:</b> Bs. {fmt(totalesFormCompra.iva)} ·{' '}
          <b style={{ color: '#34d399', fontSize: '1.05rem' }}>Total: Bs. {fmt(totalesFormCompra.total)}</b>
        </div>
      </div>

      <div style={{ ...barraPieFormulario, marginTop: '10px', paddingTop: '12px' }}>
        <label style={{ fontSize: '0.82rem', color: '#cbd5e1', display: 'flex', gap: '6px', alignItems: 'center', cursor: 'pointer' }}>
          <input type="checkbox" checked={contabilizarAuto} onChange={(e) => setContabilizarAuto(e.target.checked)} />
          🧾 Contabilizar automáticamente
        </label>
        <div style={{ display: 'flex', gap: '10px', alignItems: 'center', flexWrap: 'wrap', justifyContent: 'flex-end' }}>
          <button onClick={onCancelar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold' }}>Cancelar</button>
          <button
            onClick={guardarCompraFiscal}
            disabled={guardandoCompra || duplicado?.bloqueadoPorDuplicado}
            style={{
              background: '#16a34a',
              color: '#fff',
              border: 'none',
              borderRadius: '8px',
              padding: '9px 18px',
              cursor: guardandoCompra ? 'wait' : (duplicado?.bloqueadoPorDuplicado ? 'not-allowed' : 'pointer'),
              fontWeight: 'bold',
              opacity: (guardandoCompra || duplicado?.bloqueadoPorDuplicado) ? 0.55 : 1
            }}
          >
            {guardandoCompra ? '⏳ Guardando…' : '💾 Guardar factura'}
          </button>
        </div>
      </div>
    </>
  );
}
