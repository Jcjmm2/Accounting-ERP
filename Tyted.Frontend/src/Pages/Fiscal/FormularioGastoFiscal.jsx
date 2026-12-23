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
// FORMULARIO DE ALTA DE GASTO FISCAL: concepto contable + alícuota en Bs.,
// datos fiscales del documento soporte (Libro de Compras SENIAT) y bloque de
// sujeción ISLR (modo híbrido; la emisión siempre es explícita por documento).
// Presentacional: el estado vive en useAltaGasto (prop `alta`). La fecha de
// emisión puede ser anterior al periodo de imputación, pero no posterior a su cierre.
// ---------------------------------------------------------------------------
export default function FormularioGastoFiscal({ alta, proveedores, onNuevoProveedor, onCancelar }) {
  const { periodos, empresaActiva } = useContext(ConfigContext);
  const {
    formGasto, setFormGasto, conceptosGasto,
    islrEnGasto, setIslrEnGasto,
    lineasGastoCalc, totalesGasto,
    agregarLineaGasto, modificarLineaGasto, quitarLineaGasto,
    contabilizarGastoAuto, setContabilizarGastoAuto,
    guardandoGasto, guardarGasto,
    cambiarFechaGasto, cambiarPeriodoGasto, avisoPeriodo,
    avisoEmision, esEmisionAnterior, duplicado, tasaHook
  } = alta;

  const manejarBlurFiscal = (campo, valor) => {
    const normalizado = normalizarDocTexto(valor);
    setFormGasto((prev) => ({ ...prev, [campo]: normalizado }));
    duplicado?.verificarDuplicado({ [campo]: normalizado });
  };
  const hayLineaGravada = lineasGastoCalc.some((linea) => linea.tasaIVA > 0 && linea.baseBs > 0);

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
        <div className="fiscal-span-5">
          <SelectorPeriodoDoc
            label="Período Imputación (Libro / F.30)"
            periodos={periodos}
            periodoId={formGasto.periodoId}
            onChange={cambiarPeriodoGasto}
          />
        </div>
        <div className="fiscal-span-5">
          <label style={labelFiscal}>Proveedor {hayLineaGravada ? '*' : '(opcional)'}</label>
          <div style={{ display: 'flex', gap: '6px' }}>
            <select
              value={formGasto.codigoProv}
              onChange={(e) => {
                const val = e.target.value;
                const prov = proveedores.find((p) => String(p.codigoProv) === String(val));
                const conceptoGastoSel = conceptosGasto.find((x) => Number(x.id) === Number(formGasto.conceptoId));
                const esEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');
                const dias = Number.isFinite(Number(prov?.diasCredito)) ? Number(prov.diasCredito) : 15;
                const fBase = /^\d{4}-\d{2}-\d{2}/.test(String(formGasto.fecha || ''))
                  ? new Date(`${String(formGasto.fecha).slice(0, 10)}T12:00:00`)
                  : new Date();
                fBase.setDate(fBase.getDate() + dias);
                const pctProv = (prov?.porcentajeRetencionIvaHabitual !== null && prov?.porcentajeRetencionIvaHabitual !== undefined)
                  ? Number(prov.porcentajeRetencionIvaHabitual)
                  : (Number(empresaActiva?.tasaRetencionIvaDefecto) || 75);
                const concIslrAuto = conceptoGastoSel?.conceptoIslrSugeridoId || prov?.conceptoIslrSugeridoId || '';
                setFormGasto((prev) => ({
                  ...prev,
                  codigoProv: val,
                  fechaVencimiento: fBase.toISOString().slice(0, 10),
                  porcentajeRetencionIva: esEspecial ? (val ? pctProv : (Number(empresaActiva?.tasaRetencionIvaDefecto) || 75)) : 0,
                  conceptoIslrId: prov?.esExentoIslr ? '' : (concIslrAuto ? String(concIslrAuto) : prev.conceptoIslrId)
                }));
                if (prov?.esExentoIslr) {
                  setIslrEnGasto(false);
                } else if (conceptoGastoSel?.aplicaRetencionIslr || prov?.conceptoIslrSugeridoId) {
                  setIslrEnGasto(true);
                }
              }}
              style={{ ...controlFiscal, width: 0, flex: 1, minWidth: 0 }}
            >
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
      {(proveedores.length === 0 || hayLineaGravada) && (
        <div style={{ color: '#fbbf24', fontSize: '0.75rem', marginBottom: '12px' }}>
          {proveedores.length === 0 && <div>No hay proveedores en esta empresa. Use ➕ para dar de alta un RIF nuevo.</div>}
          {hayLineaGravada && <div>Obligatorio: gasto gravado ⇒ crédito fiscal con RIF.</div>}
        </div>
      )}

      <div className="fiscal-grid" style={{ ...grid12, marginBottom: '12px' }}>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>N° Factura/Documento *</label>
          <input
            type="text"
            value={formGasto.numeroFactura}
            onChange={(e) => setFormGasto({ ...formGasto, numeroFactura: e.target.value })}
            onBlur={(e) => manejarBlurFiscal('numeroFactura', e.target.value)}
            placeholder="F-0001 / Boleta"
            style={{
              ...controlFiscal,
              borderColor: duplicado?.estadoDuplicado?.existeExacto ? '#ef4444' : undefined
            }}
          />
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>N° Control *</label>
          <input
            type="text"
            value={formGasto.numeroControl}
            onChange={(e) => setFormGasto({ ...formGasto, numeroControl: e.target.value })}
            onBlur={(e) => manejarBlurFiscal('numeroControl', e.target.value)}
            placeholder="00-00000000 (o S/N)"
            style={controlFiscal}
          />
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>Tipo (SENIAT)</label>
          <select value={formGasto.tipoTransaccion} onChange={(e) => setFormGasto({ ...formGasto, tipoTransaccion: e.target.value })} style={controlFiscal}>
            {TIPOS_TRANSACCION.map((t) => <option key={t.valor} value={t.valor}>{t.etiqueta}</option>)}
          </select>
        </div>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>Categoría de Gasto (contable) *</label>
          <select
            value={formGasto.conceptoId}
            onChange={(e) => {
              const concepto = conceptosGasto.find((x) => Number(x.id) === Number(e.target.value));
              const provSel = proveedores.find((p) => String(p.codigoProv) === String(formGasto.codigoProv));
              const concSugerido = concepto?.conceptoIslrSugeridoId || provSel?.conceptoIslrSugeridoId || '';
              setFormGasto((prev) => ({
                ...prev,
                conceptoId: e.target.value,
                conceptoIslrId: provSel?.esExentoIslr ? '' : (concSugerido ? String(concSugerido) : prev.conceptoIslrId)
              }));
              // Modo híbrido ISLR: prioriza concepto gasto y luego perfil proveedor; omite si es exento
              setIslrEnGasto(!provSel?.esExentoIslr && Boolean(concepto?.aplicaRetencionIslr || provSel?.conceptoIslrSugeridoId));
            }}
            style={controlFiscal}
          >
            <option value="">Seleccione un concepto…</option>
            {conceptosGasto.map((c) => (
              <option key={c.id} value={c.id}>
                {c.nombreMostrar || c.nombreConcepto} (Cta: {c.cuentaContable}{c.aplicaRetencionIslr ? ' · 📑 ISLR' : ''})
              </option>
            ))}
          </select>
        </div>
      </div>

      <SelectorTasaYRetencionFiscal
        fechaEmision={formGasto.fecha}
        tasaHook={tasaHook}
        porcentajeRetencionIva={formGasto.porcentajeRetencionIva}
        onChangePorcentajeRetencionIva={(val) => setFormGasto((prev) => ({ ...prev, porcentajeRetencionIva: val }))}
        ivaTotalBs={totalesGasto.iva}
        esCredito={Boolean(formGasto.esCredito)}
        onChangeEsCredito={(val) => setFormGasto((prev) => ({ ...prev, esCredito: Boolean(val) }))}
        fechaVencimiento={formGasto.fechaVencimiento || ''}
        onChangeFechaVencimiento={(val) => setFormGasto((prev) => ({ ...prev, fechaVencimiento: val }))}
      />

      {/* Aviso: factura emitida en fecha anterior al periodo de imputación */}
      <AlertaDuplicadoFiscal
        verificando={duplicado?.verificandoDuplicado}
        estadoDuplicado={duplicado?.estadoDuplicado}
        confirmarMaquinaDistinta={duplicado?.confirmarMaquinaDistinta}
        onToggleConfirmarMaquinaDistinta={duplicado?.setConfirmarMaquinaDistinta}
      />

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

      <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '14px', marginBottom: '14px' }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '10px', marginBottom: '12px', flexWrap: 'wrap' }}>
          <strong style={{ color: '#e2e8f0', fontSize: '0.9rem' }}>Líneas del gasto</strong>
          <button type="button" onClick={agregarLineaGasto} style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold' }}>
            + Agregar línea
          </button>
        </div>
        {lineasGastoCalc.map((linea, idx) => (
          <div key={linea.id} className="fiscal-grid" style={{ ...grid12, marginBottom: idx === lineasGastoCalc.length - 1 ? 0 : '10px' }}>
            <div className="fiscal-span-5">
              <label style={labelFiscal}>Concepto / Descripción de la línea</label>
              <input type="text" value={linea.descripcion} onChange={(e) => modificarLineaGasto(idx, 'descripcion', e.target.value)} placeholder="Ej: Servicio de electricidad" style={controlFiscal} />
            </div>
            <div className="fiscal-span-2">
              <label style={labelFiscal}>Monto base (Bs.) *</label>
              <input type="number" min="0" step="0.01" value={linea.monto} onChange={(e) => modificarLineaGasto(idx, 'monto', e.target.value)} placeholder="0.00" style={controlFiscal} />
            </div>
            <div className="fiscal-span-2">
              <label style={labelFiscal}>Alícuota IVA</label>
              <select value={linea.tasaIVA} onChange={(e) => modificarLineaGasto(idx, 'tasaIVA', e.target.value)} style={controlFiscal}>
                <option value="0">0% — EXENTO</option>
                <option value="8">8% — reducida</option>
                <option value="16">16% — general</option>
                <option value="31">31% — adicional</option>
              </select>
            </div>
            <div className="fiscal-span-2">
              <label style={labelFiscal}>IVA (Bs.) — calculado</label>
              <input type="text" readOnly value={linea.tasaIVA === 0 ? 'EXENTO' : fmt(linea.ivaBs)} style={{ ...controlFiscal, background: '#111827', color: linea.tasaIVA === 0 ? '#94a3b8' : '#93c5fd', cursor: 'not-allowed' }} />
            </div>
            <div className="fiscal-span-1">
              <label style={labelFiscal}>Quitar</label>
              <button type="button" title="Quitar línea" aria-label="Quitar línea" disabled={formGasto.lineasGasto.length <= 1} onClick={() => quitarLineaGasto(idx)} style={{ ...controlFiscal, background: '#7f1d1d', color: '#fff', cursor: formGasto.lineasGasto.length <= 1 ? 'not-allowed' : 'pointer', opacity: formGasto.lineasGasto.length <= 1 ? 0.5 : 1, padding: 0 }}>
                🗑️
              </button>
            </div>
          </div>
        ))}
      </div>

      {/* --- SUJECIÓN A ISLR (MODO HÍBRIDO): el concepto GASTO puede
          marcarlo; la emisión sigue siendo SIEMPRE explícita
          (casilla desmarcable y confirmación en el modal). --- */}
      {(() => {
        const conceptoSel = conceptosGasto.find((x) => Number(x.id) === Number(formGasto.conceptoId));
        const provSel = proveedores.find((p) => String(p.codigoProv) === String(formGasto.codigoProv));
        if (provSel?.esExentoIslr) {
          return (
            <div style={{ background: '#451a03', border: '1px solid #f59e0b', color: '#fde68a', borderRadius: '8px', padding: '8px 12px', marginBottom: '14px', fontSize: '0.8rem' }}>
              🛡️ <b>{provSel.razonsocial}</b> está marcado como <b>Exento de ISLR</b> (no aplica retención).
            </div>
          );
        }
        if (!conceptoSel?.aplicaRetencionIslr && !provSel?.conceptoIslrSugeridoId) return null;
        return (
          <div style={{ background: '#0c2947', border: '1px solid #2563eb', borderRadius: '8px', padding: '10px 14px', marginBottom: '14px', display: 'flex', alignItems: 'center', gap: '12px', flexWrap: 'wrap' }}>
            <label style={{ fontSize: '0.82rem', color: '#93c5fd', display: 'flex', gap: '6px', alignItems: 'center', cursor: 'pointer', fontWeight: 'bold' }}>
              <input type="checkbox" checked={islrEnGasto} onChange={(e) => setIslrEnGasto(e.target.checked)} />
              📑 Emitir retención ISLR al guardar / finalizar
            </label>
            <span style={{ fontSize: '0.75rem', color: '#94a3b8' }}>
              Sugerencia desde {conceptoSel?.aplicaRetencionIslr ? `concepto «${conceptoSel.nombreMostrar || conceptoSel.nombreConcepto}»` : `proveedor «${provSel?.razonsocial}»`}
              {' '}(se verificará con el Motor Fiscal único según {empresaActiva?.momentoRetencionIslrDefecto || 'ABONO_EN_CUENTA'}).
            </span>
          </div>
        );
      })()}

      <div style={{ borderTop: '1px solid #334155', paddingTop: '12px', marginTop: '14px', display: 'flex', gap: '8px 16px', flexWrap: 'wrap', fontSize: '0.82rem', alignItems: 'center' }}>
        <span><b style={{ color: '#94a3b8' }}>Exento:</b> Bs. {fmt(totalesGasto.exento)}</span>
        <span><b style={{ color: '#94a3b8' }}>Base 8% + IVA 8%:</b> Bs. {fmt(totalesGasto.base8)} + {fmt(totalesGasto.iva8)}</span>
        <span><b style={{ color: '#94a3b8' }}>Base 16% + IVA 16%:</b> Bs. {fmt(totalesGasto.base16)} + {fmt(totalesGasto.iva16)}</span>
        <span><b style={{ color: '#94a3b8' }}>Base 31% + IVA 31%:</b> Bs. {fmt(totalesGasto.base31)} + {fmt(totalesGasto.iva31)}</span>
        <span><b style={{ color: '#94a3b8' }}>Base total:</b> Bs. {fmt(totalesGasto.base)}</span>
        <span><b style={{ color: '#fbbf24' }}>IVA total:</b> Bs. {fmt(totalesGasto.iva)}</span>
        <b style={{ color: '#34d399', fontSize: '1.02rem' }}>Total Bs.: {fmt(totalesGasto.total)}</b>
      </div>

      <div style={{ ...barraPieFormulario, marginTop: '10px', paddingTop: '12px' }}>
        <label style={{ fontSize: '0.82rem', color: '#cbd5e1', display: 'flex', gap: '6px', alignItems: 'center', cursor: 'pointer' }}>
          <input type="checkbox" checked={contabilizarGastoAuto} onChange={(e) => setContabilizarGastoAuto(e.target.checked)} />
          🧾 Contabilizar automáticamente
        </label>
        <div style={{ display: 'flex', gap: '10px', alignItems: 'center', flexWrap: 'wrap', justifyContent: 'flex-end' }}>
          <button onClick={onCancelar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold' }}>Cancelar</button>
          <button
            onClick={guardarGasto}
            disabled={guardandoGasto || duplicado?.bloqueadoPorDuplicado}
            style={{
              background: '#16a34a',
              color: '#fff',
              border: 'none',
              borderRadius: '8px',
              padding: '9px 18px',
              cursor: guardandoGasto ? 'wait' : (duplicado?.bloqueadoPorDuplicado ? 'not-allowed' : 'pointer'),
              fontWeight: 'bold',
              opacity: (guardandoGasto || duplicado?.bloqueadoPorDuplicado) ? 0.55 : 1
            }}
          >
            {guardandoGasto ? '⏳ Guardando…' : '💾 Guardar gasto'}
          </button>
        </div>
      </div>
    </>
  );
}
