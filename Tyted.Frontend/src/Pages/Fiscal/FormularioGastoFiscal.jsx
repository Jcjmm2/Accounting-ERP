import { useContext } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fmt, TIPOS_TRANSACCION } from './libroComprasHelpers';
import SelectorPeriodoDoc from './SelectorPeriodoDoc';
import { diaIso } from './periodoDocHelper';
import {
  barraPieFormulario,
  botonIconoInline,
  controlFiscal,
  grid12,
  labelFiscal
} from '../../components/Fiscal/fiscalFormStyles';

// ---------------------------------------------------------------------------
// FORMULARIO DE ALTA DE GASTO FISCAL: concepto contable + alícuota en Bs.,
// datos fiscales del documento soporte (Libro de Compras SENIAT) y bloque de
// sujeción ISLR (modo híbrido; la emisión siempre es explícita por documento).
// Presentacional: el estado vive en useAltaGasto (prop `alta`). La fecha de
// emisión puede ser anterior al periodo de imputación, pero no posterior a su cierre.
// ---------------------------------------------------------------------------
export default function FormularioGastoFiscal({ alta, proveedores, onNuevoProveedor, onCancelar }) {
  const { periodos } = useContext(ConfigContext);
  const {
    formGasto, setFormGasto, conceptosGasto,
    islrEnGasto, setIslrEnGasto,
    alicuotaGasto, baseGastoBs, ivaGastoBs,
    contabilizarGastoAuto, setContabilizarGastoAuto,
    guardandoGasto, guardarGasto,
    cambiarFechaGasto, cambiarPeriodoGasto, avisoPeriodo,
    avisoEmision, esEmisionAnterior
  } = alta;

  return (
    <>
      <div className="fiscal-grid" style={{ ...grid12, marginBottom: '12px' }}>
        <div className="fiscal-span-2">
          <label style={labelFiscal}>Fecha Emisión (Documento)</label>
          <input
            type="date"
            value={formGasto.fecha}
            max={diaIso(alta.periodoDocGasto?.fechaFin)}
            onChange={(e) => cambiarFechaGasto(e.target.value)}
            style={controlFiscal}
          />
        </div>
        <div className="fiscal-span-4">
          <SelectorPeriodoDoc
            label="Período Imputación (Libro / F.30)"
            periodos={periodos}
            periodoId={formGasto.periodoId}
            onChange={cambiarPeriodoGasto}
          />
        </div>
        <div className="fiscal-span-6">
          <label style={labelFiscal}>Proveedor {alicuotaGasto > 0 ? '*' : '(opcional)'}</label>
          <div style={{ display: 'flex', gap: '6px' }}>
            <select value={formGasto.codigoProv} onChange={(e) => setFormGasto({ ...formGasto, codigoProv: e.target.value })} style={{ ...controlFiscal, width: 0, flex: 1, minWidth: 0 }}>
              <option value="">— Caja —</option>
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
      {(proveedores.length === 0 || alicuotaGasto > 0) && (
        <div style={{ color: '#fbbf24', fontSize: '0.75rem', marginBottom: '12px' }}>
          {proveedores.length === 0 && <div>No hay proveedores en esta empresa. Use ➕ para dar de alta un RIF nuevo.</div>}
          {alicuotaGasto > 0 && <div>Obligatorio: gasto gravado ⇒ crédito fiscal con RIF.</div>}
        </div>
      )}

      <div className="fiscal-grid" style={{ ...grid12, marginBottom: '12px' }}>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>N° Factura/Documento *</label>
          <input type="text" value={formGasto.numeroFactura} onChange={(e) => setFormGasto({ ...formGasto, numeroFactura: e.target.value })} placeholder="F-0001 / Boleta" style={controlFiscal} />
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>N° Control *</label>
          <input type="text" value={formGasto.numeroControl} onChange={(e) => setFormGasto({ ...formGasto, numeroControl: e.target.value })} placeholder="00-00000000 (o S/N)" style={controlFiscal} />
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>Tipo (SENIAT)</label>
          <select value={formGasto.tipoTransaccion} onChange={(e) => setFormGasto({ ...formGasto, tipoTransaccion: e.target.value })} style={controlFiscal}>
            {TIPOS_TRANSACCION.map((t) => <option key={t.valor} value={t.valor}>{t.etiqueta}</option>)}
          </select>
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>Categoría de Gasto (contable)</label>
          <select
            value={formGasto.conceptoId}
            onChange={(e) => {
              const concepto = conceptosGasto.find((x) => Number(x.id) === Number(e.target.value));
              setFormGasto({ ...formGasto, conceptoId: e.target.value });
              // Modo híbrido ISLR: si el concepto está marcado «sujeta
              // a ISLR» se premarca la casilla (siempre desmarcable: la
              // emisión es explícita por documento).
              setIslrEnGasto(Boolean(concepto?.aplicaRetencionIslr));
            }}
            style={controlFiscal}
          >
            <option value="">Seleccione un concepto…</option>
            {conceptosGasto.map((c) => (
              <option key={c.id} value={c.id}>
                {c.nombreConcepto} (Cta: {c.cuentaContable}{c.aplicaRetencionIslr ? ' · 📑 ISLR' : ''})
              </option>
            ))}
          </select>
        </div>
      </div>

      {/* Aviso: documento emitido en fecha anterior al periodo de imputación */}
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

      <div className="fiscal-grid" style={{ ...grid12, marginBottom: '14px' }}>
        <div className="fiscal-span-6">
          <label style={labelFiscal}>Concepto</label>
          <input type="text" value={formGasto.concepto} onChange={(e) => setFormGasto({ ...formGasto, concepto: e.target.value })} placeholder="Ej: Pago de servicios públicos" style={controlFiscal} />
        </div>
        <div className="fiscal-span-2">
          <label style={labelFiscal}>Monto base (Bs.) — sin IVA</label>
          <input type="number" min="0.01" step="0.01" value={formGasto.monto} onChange={(e) => setFormGasto({ ...formGasto, monto: e.target.value })} placeholder="0.00" style={controlFiscal} />
        </div>
        <div className="fiscal-span-2">
          <label style={labelFiscal}>Alícuota IVA</label>
          <select value={formGasto.alicuota} onChange={(e) => setFormGasto({ ...formGasto, alicuota: e.target.value })} style={controlFiscal}>
            <option value="0">0% — EXENTO</option>
            <option value="8">8% — reducida</option>
            <option value="16">16% — general</option>
          </select>
        </div>
        <div className="fiscal-span-2">
          <label style={labelFiscal}>IVA (Bs.) — calculado</label>
          <input
            type="text"
            readOnly
            value={alicuotaGasto === 0 ? 'EXENTO' : fmt(ivaGastoBs)}
            style={{ ...controlFiscal, background: '#111827', color: alicuotaGasto === 0 ? '#94a3b8' : '#93c5fd', cursor: 'not-allowed' }}
          />
        </div>
      </div>

      {/* --- SUJECIÓN A ISLR (MODO HÍBRIDO): el concepto GASTO puede
          marcarlo; la emisión sigue siendo SIEMPRE explícita
          (casilla desmarcable y confirmación en el modal). --- */}
      {(() => {
        const conceptoSel = conceptosGasto.find((x) => Number(x.id) === Number(formGasto.conceptoId));
        if (!conceptoSel?.aplicaRetencionIslr) return null;
        return (
          <div style={{ background: '#0c2947', border: '1px solid #2563eb', borderRadius: '8px', padding: '10px 14px', marginBottom: '14px', display: 'flex', alignItems: 'center', gap: '12px', flexWrap: 'wrap' }}>
            <label style={{ fontSize: '0.82rem', color: '#93c5fd', display: 'flex', gap: '6px', alignItems: 'center', cursor: 'pointer', fontWeight: 'bold' }}>
              <input type="checkbox" checked={islrEnGasto} onChange={(e) => setIslrEnGasto(e.target.checked)} />
              📑 Emitir retención ISLR al finalizar
            </label>
            <span style={{ fontSize: '0.75rem', color: '#94a3b8' }}>
              El concepto «{conceptoSel.nombreConcepto}» está marcado como sujeto a ISLR
              {Number(conceptoSel.conceptoIslrSugeridoId) > 0 ? ' (concepto ISLR sugerido preseleccionado)' : ''}.
              La emisión es explícita por documento: se confirma en el modal y el monto se congela en Bs. con correlativo SENIAT.
            </span>
          </div>
        );
      })()}

      <div style={barraPieFormulario}>
        <div style={{ fontSize: '0.85rem' }}>
          <b style={{ color: '#94a3b8' }}>Base:</b> Bs. {fmt(baseGastoBs)} ·{' '}
          <b style={{ color: '#fbbf24' }}>IVA:</b> Bs. {fmt(ivaGastoBs)} ·{' '}
          <b style={{ color: '#34d399', fontSize: '1.05rem' }}>Total: Bs. {fmt(baseGastoBs + ivaGastoBs)}</b>
        </div>
        <div style={{ display: 'flex', gap: '10px', alignItems: 'center', flexWrap: 'wrap', justifyContent: 'flex-end' }}>
          <label style={{ fontSize: '0.8rem', color: '#cbd5e1', display: 'flex', gap: '6px', alignItems: 'center' }}>
            <input type="checkbox" checked={contabilizarGastoAuto} onChange={(e) => setContabilizarGastoAuto(e.target.checked)} />
            🧾 Contabilizar automáticamente
          </label>
          <button onClick={onCancelar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold' }}>Cancelar</button>
          <button onClick={guardarGasto} disabled={guardandoGasto} style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 18px', cursor: guardandoGasto ? 'wait' : 'pointer', fontWeight: 'bold', opacity: guardandoGasto ? 0.6 : 1 }}>
            {guardandoGasto ? '⏳ Guardando…' : '💾 Guardar gasto'}
          </button>
        </div>
      </div>
    </>
  );
}
