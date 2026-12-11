import { useState, useEffect } from 'react';
import { fiscalApi, mensajeErrorApi } from '../../Services/Fiscal/FiscalApi';
import { controlFiscal, grid12, labelFiscal } from '../../components/Fiscal/fiscalFormStyles';
import { fechaHoy, fechaAjustadaAlPeriodo } from './periodoDocHelper';

const round2 = (n) => Math.round((Number(n) || 0) * 100) / 100;
const fmt = (v) => Number(v ?? 0).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const diaIso = (f) => (f ? String(f).slice(0, 10) : '');

export default function ModalRetencionIvaRecibida({
  empresaId,
  periodoActivo,
  clientes,
  ventaInicial = null,
  onClose,
  onGuardado,
  guiaCuentasBase
}) {
  const fechaDefault = fechaAjustadaAlPeriodo(periodoActivo, fechaHoy());
  const [clienteId, setClienteId] = useState(() => (ventaInicial?.clienteId ? String(ventaInicial.clienteId) : ''));
  const [numeroComprobante, setNumeroComprobante] = useState('');
  const [fechaComprobante, setFechaComprobante] = useState(fechaDefault);
  const [fechaRecepcion, setFechaRecepcion] = useState(fechaDefault);
  const [porcentajeRetencion, setPorcentajeRetencion] = useState(75);
  const [contrapartida, setContrapartida] = useState('CXC_CLIENTES');
  const [observacion, setObservacion] = useState('');
  const [contabilizarAuto, setContabilizarAuto] = useState(true);
  const [guardando, setGuardando] = useState(false);

  const [facturasCliente, setFacturasCliente] = useState([]);
  const [cargandoFacturas, setCargandoFacturas] = useState(false);
  const [facturaSelectId, setFacturaSelectId] = useState('');

  const [detalles, setDetalles] = useState(() => {
    if (!ventaInicial) return [];
    const ivaBs = Number(ventaInicial.ivaMonedaExt ?? 0);
    return [{
      ventaId: ventaInicial.ventaId,
      numeroFacturaAfectada: ventaInicial.numeroFactura || '',
      fechaFacturaAfectada: diaIso(ventaInicial.fechaVenta) || fechaDefault,
      baseImponibleBs: round2(ventaInicial.subtotalMonedaExt ?? 0),
      ivaFacturaBs: round2(ivaBs),
      ivaRetenidoBs: round2(ivaBs * 0.75)
    }];
  });

  useEffect(() => {
    let cancelado = false;
    const cargarFacturas = async () => {
      if (!empresaId || !clienteId) {
        setFacturasCliente([]);
        return;
      }
      setCargandoFacturas(true);
      try {
        const data = await fiscalApi.getFacturasClienteRetencion({ empresaId, clienteId: Number(clienteId) });
        if (!cancelado) setFacturasCliente(Array.isArray(data) ? data : (data?.$values || []));
      } catch (e) {
        console.warn('Error cargando facturas del cliente:', e);
        if (!cancelado) setFacturasCliente([]);
      } finally {
        if (!cancelado) setCargandoFacturas(false);
      }
    };
    cargarFacturas();
    return () => { cancelado = true; };
  }, [empresaId, clienteId]);

  const recalcularPorcentaje = (nuevoPct) => {
    setPorcentajeRetencion(nuevoPct);
    setDetalles((prev) => prev.map((d) => (
      Number(d.ivaFacturaBs) > 0
        ? { ...d, ivaRetenidoBs: round2(Number(d.ivaFacturaBs) * (nuevoPct / 100)) }
        : d
    )));
  };

  const agregarFacturaDeLista = () => {
    const f = facturasCliente.find((x) => String(x.ventaId) === String(facturaSelectId));
    if (!f) return;
    if (detalles.some((d) => Number(d.ventaId) === Number(f.ventaId))) {
      alert('⚠️ Esa factura ya fue agregada al comprobante.');
      return;
    }
    const baseIva = Number(f.ivaDisponibleBs ?? f.ivaMonedaExt ?? 0);
    setDetalles((prev) => [
      ...prev,
      {
        ventaId: f.ventaId,
        numeroFacturaAfectada: f.numeroFactura || '',
        fechaFacturaAfectada: diaIso(f.fechaVenta) || fechaDefault,
        baseImponibleBs: round2(f.subtotalMonedaExt ?? 0),
        ivaFacturaBs: round2(f.ivaMonedaExt ?? 0),
        ivaRetenidoBs: round2(baseIva * (porcentajeRetencion / 100))
      }
    ]);
    setFacturaSelectId('');
  };

  const agregarReferenciaHistorica = () => {
    setDetalles((prev) => [
      ...prev,
      {
        ventaId: null,
        numeroFacturaAfectada: '',
        fechaFacturaAfectada: fechaComprobante || fechaDefault,
        baseImponibleBs: 0,
        ivaFacturaBs: 0,
        ivaRetenidoBs: 0
      }
    ]);
  };

  const actualizarDetalle = (idx, campo, valor) => {
    setDetalles((prev) => prev.map((d, i) => {
      if (i !== idx) return d;
      const next = { ...d, [campo]: valor };
      if (campo === 'ivaFacturaBs' && Number(valor) > 0) {
        next.ivaRetenidoBs = round2(Number(valor) * (porcentajeRetencion / 100));
      }
      return next;
    }));
  };

  const totalRetenido = detalles.reduce((s, d) => s + Number(d.ivaRetenidoBs || 0), 0);

  const guardar = async (e) => {
    e.preventDefault();
    if (!clienteId) {
      alert('⚠️ Seleccione el cliente (agente de retención).');
      return;
    }
    const comp = numeroComprobante.trim();
    if (!/^\d{14}$/.test(comp)) {
      alert('⚠️ El N° de Comprobante debe tener exactamente 14 dígitos (formato AAAAMMSSSSSSSS).');
      return;
    }
    if (!fechaComprobante || !fechaRecepcion) {
      alert('⚠️ Indique la fecha del comprobante y la fecha de recepción.');
      return;
    }
    if (detalles.length === 0) {
      alert('⚠️ Agregue al menos una factura afectada.');
      return;
    }
    for (const d of detalles) {
      if (!String(d.numeroFacturaAfectada || '').trim()) {
        alert('⚠️ Toda línea debe indicar el N° de Factura Afectada.');
        return;
      }
      if (!d.fechaFacturaAfectada) {
        alert(`⚠️ Indique la fecha de emisión de la factura ${d.numeroFacturaAfectada}.`);
        return;
      }
      if (!(Number(d.ivaRetenidoBs) > 0)) {
        alert(`⚠️ El IVA retenido para la factura ${d.numeroFacturaAfectada} debe ser mayor que cero.`);
        return;
      }
    }

    setGuardando(true);
    try {
      const resp = await fiscalApi.crearRetencionIvaRecibida({
        empresaId,
        clienteId: Number(clienteId),
        numeroComprobante: comp,
        tipoTransaccion: '01',
        fechaComprobante: `${fechaComprobante}T12:00:00`,
        fechaRecepcion: `${fechaRecepcion}T12:00:00`,
        porcentajeRetencion: Number(porcentajeRetencion),
        cuentaContrapartidaClave: contrapartida,
        observacion: observacion.trim() || null,
        contabilizarAuto,
        detalles: detalles.map((d) => ({
          ventaId: d.ventaId ? Number(d.ventaId) : null,
          numeroFacturaAfectada: String(d.numeroFacturaAfectada).trim(),
          fechaFacturaAfectada: `${d.fechaFacturaAfectada}T12:00:00`,
          baseImponibleBs: round2(d.baseImponibleBs),
          ivaFacturaBs: round2(d.ivaFacturaBs),
          ivaRetenidoBs: round2(d.ivaRetenidoBs)
        }))
      });

      const asiento = resp?.asiento;
      if (contabilizarAuto && asiento && !asiento.generada) {
        const extra = typeof guiaCuentasBase === 'function' ? guiaCuentasBase(asiento.advertencia) : '';
        alert(`✅ Retención ${comp} registrada, pero el asiento contable no se generó:\n${asiento.advertencia || asiento.mensaje || ''}${extra}`);
      } else if (asiento?.generada) {
        alert(`✅ Retención ${comp} registrada y contabilizada (Comprobante ${asiento.numeroComprobante}).`);
      } else {
        alert(`✅ Retención ${comp} registrada en el Libro de Ventas.`);
      }
      await onGuardado?.();
      onClose?.();
    } catch (error) {
      console.error('Error registrando retención recibida:', error);
      alert(`❌ No se pudo registrar la retención:\n${mensajeErrorApi(error)}`);
    } finally {
      setGuardando(false);
    }
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.72)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1100, padding: '16px', overflowY: 'auto' }}>
      <div style={{ background: '#1e293b', border: '1px solid #38bdf8', borderRadius: '12px', padding: '22px', width: '100%', maxWidth: '860px', maxHeight: '92vh', overflowY: 'auto', color: '#e2e8f0' }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px' }}>
          <div>
            <h3 style={{ margin: 0, color: '#38bdf8', fontSize: '1.1rem' }}>
              🧾 Retención de IVA Recibida de Cliente (Tipo 01 · SENIAT)
            </h3>
            <small style={{ color: '#94a3b8' }}>
              Se asentará en el Libro de Ventas según su <b>Fecha de Recepción</b> (soporta facturas del período o anteriores).
            </small>
          </div>
          <button type="button" onClick={onClose} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 10px', cursor: 'pointer' }}>✕</button>
        </div>

        <form onSubmit={guardar}>
          <div className="fiscal-grid" style={{ ...grid12, marginBottom: '12px' }}>
            <div className="fiscal-span-5">
              <label style={labelFiscal}>Cliente (Agente de Retención) *</label>
              <select
                value={clienteId}
                onChange={(e) => {
                  setClienteId(e.target.value);
                  if (!ventaInicial) setDetalles([]);
                }}
                disabled={Boolean(ventaInicial)}
                style={controlFiscal}
              >
                <option value="">— Seleccione cliente —</option>
                {(clientes || []).map((c) => (
                  <option key={c.id} value={c.id}>{c.nombre} ({c.rif || 'S/RIF'})</option>
                ))}
              </select>
            </div>
            <div className="fiscal-span-3">
              <label style={labelFiscal}>N° Comprobante (14 díg.) *</label>
              <input
                type="text"
                value={numeroComprobante}
                onChange={(e) => setNumeroComprobante(e.target.value.replace(/\D/g, '').slice(0, 14))}
                placeholder="20261200000001"
                maxLength={14}
                style={{ ...controlFiscal, fontFamily: 'monospace' }}
              />
            </div>
            <div className="fiscal-span-2">
              <label style={labelFiscal}>Fecha Comprobante *</label>
              <input type="date" value={fechaComprobante} onChange={(e) => setFechaComprobante(e.target.value)} style={controlFiscal} />
            </div>
            <div className="fiscal-span-2">
              <label style={labelFiscal}>Fecha Recepción *</label>
              <input type="date" value={fechaRecepcion} onChange={(e) => setFechaRecepcion(e.target.value)} style={controlFiscal} />
            </div>
          </div>

          <div className="fiscal-grid" style={{ ...grid12, marginBottom: '14px' }}>
            <div className="fiscal-span-2">
              <label style={labelFiscal}>% Retención</label>
              <select value={porcentajeRetencion} onChange={(e) => recalcularPorcentaje(Number(e.target.value))} style={controlFiscal}>
                <option value={75}>75%</option>
                <option value={100}>100%</option>
              </select>
            </div>
            <div className="fiscal-span-4">
              <label style={labelFiscal}>Contrapartida Contable (Haber)</label>
              <select value={contrapartida} onChange={(e) => setContrapartida(e.target.value)} style={controlFiscal}>
                <option value="CXC_CLIENTES">CXC_CLIENTES — Cuentas por Cobrar Clientes</option>
                <option value="CAJA_PRINCIPAL">CAJA_PRINCIPAL — Caja (reintegro / contado)</option>
              </select>
            </div>
            <div className="fiscal-span-6">
              <label style={labelFiscal}>Observación (opcional)</label>
              <input type="text" value={observacion} onChange={(e) => setObservacion(e.target.value)} placeholder="Ej: Retención entregada por aseguradora / período anterior" style={controlFiscal} />
            </div>
          </div>

          {/* Selector para añadir facturas del cliente (actuales o períodos anteriores) */}
          <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '8px', padding: '12px', marginBottom: '12px' }}>
            <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', alignItems: 'center', marginBottom: '10px' }}>
              <select
                value={facturaSelectId}
                onChange={(e) => setFacturaSelectId(e.target.value)}
                disabled={!clienteId || cargandoFacturas}
                style={{ ...controlFiscal, flex: 1, minWidth: '260px' }}
              >
                <option value="">
                  {cargandoFacturas ? '⏳ Cargando facturas del cliente…' : '— Seleccione factura emitida (incluye períodos anteriores) —'}
                </option>
                {facturasCliente.map((f) => (
                  <option key={f.ventaId} value={f.ventaId}>
                    Fact. {f.numeroFactura || `#${f.ventaId}`} · {diaIso(f.fechaVenta)} · IVA: {fmt(f.ivaMonedaExt)} Bs. (Disp: {fmt(f.ivaDisponibleBs)} Bs.)
                  </option>
                ))}
              </select>
              <button
                type="button"
                onClick={agregarFacturaDeLista}
                disabled={!facturaSelectId}
                style={{ background: '#0284c7', color: '#fff', border: 'none', borderRadius: '6px', padding: '8px 12px', cursor: facturaSelectId ? 'pointer' : 'not-allowed', fontWeight: 'bold' }}
              >
                ➕ Agregar factura
              </button>
              <button
                type="button"
                onClick={agregarReferenciaHistorica}
                disabled={!clienteId}
                title="Agregar una factura emitida en otro mes que aún no esté cargada en Ventas"
                style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '6px', padding: '8px 12px', cursor: clienteId ? 'pointer' : 'not-allowed', fontWeight: 'bold' }}
              >
                📜 + Factura histórica
              </button>
            </div>

            {detalles.length === 0 ? (
              <div style={{ textAlign: 'center', padding: '14px', color: '#94a3b8', fontSize: '0.82rem' }}>
                Agregue una o varias facturas afectadas por este comprobante.
              </div>
            ) : (
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem' }}>
                <thead>
                  <tr style={{ background: '#1e293b', color: '#93c5fd', textAlign: 'left' }}>
                    <th style={{ padding: '6px' }}>N° Fact. Afectada *</th>
                    <th style={{ padding: '6px' }}>Fecha Factura *</th>
                    <th style={{ padding: '6px', textAlign: 'right' }}>Base Imp. (Bs.)</th>
                    <th style={{ padding: '6px', textAlign: 'right' }}>IVA Fact. (Bs.)</th>
                    <th style={{ padding: '6px', textAlign: 'right' }}>IVA Retenido (Bs.) *</th>
                    <th style={{ padding: '6px', textAlign: 'center' }}>Quitar</th>
                  </tr>
                </thead>
                <tbody>
                  {detalles.map((d, idx) => (
                    <tr key={`${d.ventaId || 'hist'}-${idx}`} style={{ borderTop: '1px solid #334155' }}>
                      <td style={{ padding: '6px' }}>
                        <input
                          type="text"
                          value={d.numeroFacturaAfectada}
                          onChange={(e) => actualizarDetalle(idx, 'numeroFacturaAfectada', e.target.value)}
                          readOnly={Boolean(d.ventaId)}
                          placeholder="00000123"
                          style={{ ...controlFiscal, padding: '4px 6px', fontFamily: 'monospace' }}
                        />
                      </td>
                      <td style={{ padding: '6px' }}>
                        <input
                          type="date"
                          value={d.fechaFacturaAfectada}
                          onChange={(e) => actualizarDetalle(idx, 'fechaFacturaAfectada', e.target.value)}
                          readOnly={Boolean(d.ventaId)}
                          style={{ ...controlFiscal, padding: '4px 6px' }}
                        />
                      </td>
                      <td style={{ padding: '6px', textAlign: 'right' }}>
                        <input
                          type="number"
                          step="0.01"
                          value={d.baseImponibleBs}
                          onChange={(e) => actualizarDetalle(idx, 'baseImponibleBs', e.target.value)}
                          readOnly={Boolean(d.ventaId)}
                          style={{ ...controlFiscal, padding: '4px 6px', textAlign: 'right', width: '105px' }}
                        />
                      </td>
                      <td style={{ padding: '6px', textAlign: 'right' }}>
                        <input
                          type="number"
                          step="0.01"
                          value={d.ivaFacturaBs}
                          onChange={(e) => actualizarDetalle(idx, 'ivaFacturaBs', e.target.value)}
                          readOnly={Boolean(d.ventaId)}
                          style={{ ...controlFiscal, padding: '4px 6px', textAlign: 'right', width: '105px' }}
                        />
                      </td>
                      <td style={{ padding: '6px', textAlign: 'right' }}>
                        <input
                          type="number"
                          step="0.01"
                          min="0.01"
                          value={d.ivaRetenidoBs}
                          onChange={(e) => actualizarDetalle(idx, 'ivaRetenidoBs', e.target.value)}
                          style={{ ...controlFiscal, padding: '4px 6px', textAlign: 'right', width: '115px', borderColor: '#38bdf8', fontWeight: 'bold' }}
                        />
                      </td>
                      <td style={{ padding: '6px', textAlign: 'center' }}>
                        <button
                          type="button"
                          onClick={() => setDetalles((prev) => prev.filter((_, i) => i !== idx))}
                          style={{ background: '#7f1d1d', color: '#fecaca', border: 'none', borderRadius: '4px', padding: '4px 8px', cursor: 'pointer' }}
                        >
                          ✕
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>

          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px' }}>
            <label style={{ display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer', fontSize: '0.84rem' }}>
              <input
                type="checkbox"
                checked={contabilizarAuto}
                onChange={(e) => setContabilizarAuto(e.target.checked)}
              />
              <span>🧾 Contabilizar automáticamente (Debe <b>IVA_RETENIDO_CLIENTES</b> | Haber <b>{contrapartida}</b>)</span>
            </label>
            <div style={{ fontSize: '0.95rem', fontWeight: 'bold', color: '#38bdf8' }}>
              Total Retenido: Bs. {fmt(totalRetenido)}
            </div>
          </div>

          <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end', marginTop: '16px' }}>
            <button type="button" onClick={onClose} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold' }}>
              Cancelar
            </button>
            <button type="submit" disabled={guardando} style={{ background: '#0284c7', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 18px', cursor: guardando ? 'wait' : 'pointer', fontWeight: 'bold', opacity: guardando ? 0.6 : 1 }}>
              {guardando ? '⏳ Guardando…' : '💾 Guardar Retención IVA'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
