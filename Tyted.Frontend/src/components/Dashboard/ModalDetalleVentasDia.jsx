import { useState, useEffect, useCallback } from 'react';

const num = (v) => {
  const n = Number(v);
  return Number.isFinite(n) ? n : 0;
};
const fmtUsd = (v) => `$${num(v).toFixed(2)}`;
const fmtBs = (v) => `${num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} Bs.`;
const fmtHora = (v) => {
  if (!v) return '—';
  const d = new Date(v);
  if (Number.isNaN(d.getTime())) return String(v);
  return d.toLocaleTimeString('es-VE', { hour: '2-digit', minute: '2-digit' });
};

const COLOR_NIVEL = {
  P1: { bg: '#dbeafe', text: '#1d4ed8', label: 'P1' },
  P2: { bg: '#d1fae5', text: '#047857', label: 'P2' },
  P3: { bg: '#fef3c7', text: '#b45309', label: 'P3' },
  MANUAL: { bg: '#fce7f3', text: '#be185d', label: 'Manual' }
};

export default function ModalDetalleVentasDia({
  abierto,
  onCerrar,
  empresaId,
  fecha,
  nivelInicial = null,
  esComercial = false,
  API_URL
}) {
  const [tab, setTab] = useState('CLIENTES'); // 'CLIENTES' | 'FACTURAS'
  const [nivelFiltro, setNivelFiltro] = useState(nivelInicial || '');
  const [clienteFiltroId, setClienteFiltroId] = useState(null);
  const [clienteFiltroNombre, setClienteFiltroNombre] = useState('');
  const [expandidas, setExpandidas] = useState({});
  const [datos, setDatos] = useState(null);
  const [cargando, setCargando] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    if (!abierto) return;
    setNivelFiltro(nivelInicial || '');
    setClienteFiltroId(null);
    setClienteFiltroNombre('');
    setTab('CLIENTES');
    setExpandidas({});
  }, [abierto, nivelInicial, fecha]);

  const cargar = useCallback(async () => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    if (!API_URL || !empresaId || !token) return;
    setCargando(true);
    setError('');
    try {
      const qs = new URLSearchParams({ empresaId: String(empresaId) });
      if (fecha) qs.set('fecha', fecha);
      if (nivelFiltro) qs.set('nivelPrecio', nivelFiltro);
      const res = await fetch(`${API_URL}/Dashboard/ventas-dia-detalle?${qs.toString()}`, {
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        }
      });
      if (!res.ok) {
        const body = await res.json().catch(() => null);
        throw new Error(body?.message || `Error HTTP ${res.status}`);
      }
      setDatos(await res.json());
    } catch (e) {
      setError(e?.message || 'No se pudo cargar el detalle de ventas.');
      setDatos(null);
    } finally {
      setCargando(false);
    }
  }, [API_URL, empresaId, fecha, nivelFiltro]);

  useEffect(() => {
    if (abierto) cargar();
  }, [abierto, cargar]);

  if (!abierto) return null;

  const clientes = Array.isArray(datos?.resumenPorCliente)
    ? datos.resumenPorCliente
    : (datos?.resumenPorCliente?.$values || []);
  const facturasTodas = Array.isArray(datos?.facturas)
    ? datos.facturas
    : (datos?.facturas?.$values || []);
  const facturas = clienteFiltroId != null
    ? facturasTodas.filter((f) => Number(f.clienteId) === Number(clienteFiltroId))
    : facturasTodas;

  const toggleExpandir = (ventaId) => {
    setExpandidas((prev) => ({ ...prev, [ventaId]: !prev[ventaId] }));
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(15,23,42,0.72)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1100, padding: '14px' }}>
      <div style={{ background: '#ffffff', color: '#0f172a', borderRadius: '14px', width: '980px', maxWidth: '96vw', maxHeight: '90vh', overflowY: 'auto', padding: '20px', boxShadow: '0 20px 50px rgba(0,0,0,0.3)' }}>
        {/* Cabecera */}
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: '10px', flexWrap: 'wrap', borderBottom: '1px solid #e2e8f0', paddingBottom: '12px', marginBottom: '14px' }}>
          <div>
            <h3 style={{ margin: 0, fontSize: '1.15rem', color: '#0f172a' }}>
              🧾 Desglose de Ventas del Día ({datos?.fechaConsultada || fecha || 'Hoy'})
            </h3>
            <div style={{ fontSize: '0.82rem', color: '#64748b', marginTop: '3px' }}>
              Total vendido: <b style={{ color: '#059669' }}>{fmtBs(datos?.totalBs)}</b> ({fmtUsd(datos?.totalUSD)}) ·{' '}
              <b>{datos?.cantidadFacturas ?? 0}</b> documento(s) · <b>{datos?.cantidadClientes ?? 0}</b> cliente(s)
            </div>
          </div>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }}>
            {esComercial && (
              <select
                value={nivelFiltro}
                onChange={(e) => { setNivelFiltro(e.target.value); setClienteFiltroId(null); }}
                style={{ padding: '6px 10px', borderRadius: '7px', border: '1px solid #cbd5e1', fontSize: '0.82rem', background: '#f8fafc' }}
              >
                <option value="">Todos los niveles de precio</option>
                <option value="P1">Solo Nivel P1 (Estándar)</option>
                <option value="P2">Solo Nivel P2 (Mayor/Aliado)</option>
                <option value="P3">Solo Nivel P3 (Especial)</option>
                <option value="MANUAL">Solo Precio Manual</option>
              </select>
            )}
            <button
              type="button"
              onClick={onCerrar}
              style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '7px', padding: '7px 14px', fontWeight: '600', cursor: 'pointer' }}
            >
              Cerrar
            </button>
          </div>
        </div>

        {/* Pestañas */}
        <div style={{ display: 'flex', gap: '8px', marginBottom: '14px', flexWrap: 'wrap', alignItems: 'center' }}>
          <button
            type="button"
            onClick={() => setTab('CLIENTES')}
            style={{
              background: tab === 'CLIENTES' ? '#2563eb' : '#f1f5f9',
              color: tab === 'CLIENTES' ? '#fff' : '#334155',
              border: '1px solid #cbd5e1',
              borderRadius: '8px',
              padding: '7px 14px',
              fontWeight: '700',
              fontSize: '0.84rem',
              cursor: 'pointer'
            }}
          >
            👥 1. Clientes y Monto Vendido ({clientes.length})
          </button>
          <button
            type="button"
            onClick={() => setTab('FACTURAS')}
            style={{
              background: tab === 'FACTURAS' ? '#2563eb' : '#f1f5f9',
              color: tab === 'FACTURAS' ? '#fff' : '#334155',
              border: '1px solid #cbd5e1',
              borderRadius: '8px',
              padding: '7px 14px',
              fontWeight: '700',
              fontSize: '0.84rem',
              cursor: 'pointer'
            }}
          >
            🧾 2. Detalle de Facturas ({facturas.length})
          </button>

          {clienteFiltroId != null && (
            <span style={{ background: '#eff6ff', border: '1px solid #93c5fd', color: '#1d4ed8', borderRadius: '999px', padding: '4px 10px', fontSize: '0.76rem', fontWeight: '600', display: 'inline-flex', alignItems: 'center', gap: '6px' }}>
              Cliente: {clienteFiltroNombre}
              <button
                type="button"
                onClick={() => { setClienteFiltroId(null); setClienteFiltroNombre(''); }}
                style={{ background: 'transparent', border: 'none', color: '#1d4ed8', fontWeight: 'bold', cursor: 'pointer', padding: 0 }}
              >
                ×
              </button>
            </span>
          )}
        </div>

        {error && (
          <div style={{ background: '#fef2f2', border: '1px solid #fecaca', color: '#991b1b', borderRadius: '8px', padding: '10px', marginBottom: '12px', fontSize: '0.84rem' }}>
            ⚠️ {error}
          </div>
        )}

        {cargando ? (
          <div style={{ padding: '30px', textAlign: 'center', color: '#64748b' }}>⏳ Cargando desglose del día…</div>
        ) : tab === 'CLIENTES' ? (
          clientes.length === 0 ? (
            <div style={{ padding: '24px', textAlign: 'center', color: '#64748b' }}>No hay ventas registradas para esta fecha/filtro.</div>
          ) : (
            <div style={{ overflowX: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.86rem' }}>
                <thead>
                  <tr style={{ background: '#f8fafc', borderBottom: '2px solid #e2e8f0', color: '#475569', textAlign: 'left' }}>
                    <th style={{ padding: '9px' }}>Cliente</th>
                    <th style={{ padding: '9px' }}>RIF / C.I.</th>
                    <th style={{ padding: '9px', textAlign: 'center' }}>Facturas</th>
                    {esComercial && <th style={{ padding: '9px' }}>Niveles</th>}
                    <th style={{ padding: '9px', textAlign: 'right' }}>Total Bs.</th>
                    <th style={{ padding: '9px', textAlign: 'right' }}>Ref. USD</th>
                    <th style={{ padding: '9px', textAlign: 'center' }}>Acción</th>
                  </tr>
                </thead>
                <tbody>
                  {clientes.map((c) => {
                    const nivs = Array.isArray(c.nivelesUsados) ? c.nivelesUsados : (c.nivelesUsados?.$values || []);
                    return (
                      <tr key={c.clienteId} style={{ borderBottom: '1px solid #f1f5f9' }}>
                        <td style={{ padding: '9px', fontWeight: '600' }}>{c.clienteNombre}</td>
                        <td style={{ padding: '9px', color: '#64748b' }}>{c.clienteRif}</td>
                        <td style={{ padding: '9px', textAlign: 'center', fontWeight: '600' }}>{c.cantidadFacturas}</td>
                        {esComercial && (
                          <td style={{ padding: '9px' }}>
                            <div style={{ display: 'flex', gap: '4px', flexWrap: 'wrap' }}>
                              {nivs.map((n) => {
                                const st = COLOR_NIVEL[n] || { bg: '#e2e8f0', text: '#334155', label: n };
                                return (
                                  <span key={n} style={{ background: st.bg, color: st.text, borderRadius: '999px', padding: '1px 7px', fontSize: '0.7rem', fontWeight: '700' }}>
                                    {st.label}
                                  </span>
                                );
                              })}
                            </div>
                          </td>
                        )}
                        <td style={{ padding: '9px', textAlign: 'right', fontWeight: '700', color: '#059669' }}>{fmtBs(c.totalBs)}</td>
                        <td style={{ padding: '9px', textAlign: 'right', color: '#334155' }}>{fmtUsd(c.totalUSD)}</td>
                        <td style={{ padding: '9px', textAlign: 'center' }}>
                          <button
                            type="button"
                            onClick={() => {
                              setClienteFiltroId(c.clienteId);
                              setClienteFiltroNombre(c.clienteNombre);
                              setTab('FACTURAS');
                            }}
                            style={{ background: '#eff6ff', color: '#1d4ed8', border: '1px solid #bfdbfe', borderRadius: '6px', padding: '4px 9px', fontSize: '0.75rem', fontWeight: '600', cursor: 'pointer' }}
                          >
                            Ver facturas →
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )
        ) : facturas.length === 0 ? (
          <div style={{ padding: '24px', textAlign: 'center', color: '#64748b' }}>No hay facturas para mostrar.</div>
        ) : (
          <div style={{ display: 'grid', gap: '10px' }}>
            {facturas.map((f) => {
              const abierta = Boolean(expandidas[f.ventaId]);
              const dets = Array.isArray(f.detalles) ? f.detalles : (f.detalles?.$values || []);
              const nivs = Array.isArray(f.nivelesUsados) ? f.nivelesUsados : (f.nivelesUsados?.$values || []);
              return (
                <div key={f.ventaId} style={{ border: '1px solid #e2e8f0', borderRadius: '10px', overflow: 'hidden', background: '#fff' }}>
                  <div
                    onClick={() => toggleExpandir(f.ventaId)}
                    style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', padding: '10px 14px', background: abierta ? '#f8fafc' : '#fff', cursor: 'pointer' }}
                  >
                    <div>
                      <div style={{ fontWeight: '700', fontSize: '0.9rem', color: '#0f172a' }}>
                        {f.tipoDocumento} #{f.numeroFactura}
                        {f.numeroControl && <span style={{ fontWeight: 'normal', color: '#64748b', marginLeft: '6px' }}>· Ctrl {f.numeroControl}</span>}
                        <span style={{
                          marginLeft: '8px',
                          background: f.esDocumentoFiscal ? '#dcfce7' : '#fef3c7',
                          color: f.esDocumentoFiscal ? '#166534' : '#92400e',
                          borderRadius: '999px',
                          padding: '1px 7px',
                          fontSize: '0.68rem'
                        }}>
                          {f.esDocumentoFiscal ? 'Fiscal' : 'No Fiscal'}
                        </span>
                      </div>
                      <div style={{ fontSize: '0.78rem', color: '#64748b', marginTop: '2px' }}>
                        {fmtHora(f.fechaVenta)} · <b>{f.clienteNombre}</b> ({f.clienteRif}) · Cajero: {f.usuario} · {f.condicionPago}
                      </div>
                    </div>
                    <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
                      {esComercial && (
                        <div style={{ display: 'flex', gap: '4px' }}>
                          {nivs.map((n) => {
                            const st = COLOR_NIVEL[n] || { bg: '#e2e8f0', text: '#334155', label: n };
                            return (
                              <span key={n} style={{ background: st.bg, color: st.text, borderRadius: '999px', padding: '1px 7px', fontSize: '0.68rem', fontWeight: '700' }}>
                                {st.label}
                              </span>
                            );
                          })}
                        </div>
                      )}
                      <div style={{ textAlign: 'right' }}>
                        <div style={{ fontWeight: '800', color: '#059669', fontSize: '0.92rem' }}>{fmtBs(f.totalBs)}</div>
                        <div style={{ fontSize: '0.75rem', color: '#64748b' }}>{fmtUsd(f.totalUSD)}</div>
                      </div>
                      <span style={{ color: '#64748b', fontSize: '0.85rem' }}>{abierta ? '▴' : '▾'}</span>
                    </div>
                  </div>

                  {abierta && (
                    <div style={{ borderTop: '1px solid #e2e8f0', padding: '10px 14px', background: '#f8fafc' }}>
                      <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem' }}>
                        <thead>
                          <tr style={{ borderBottom: '1px solid #cbd5e1', color: '#475569', textAlign: 'left' }}>
                            <th style={{ padding: '5px' }}>Código</th>
                            <th style={{ padding: '5px' }}>Producto / Ítem</th>
                            <th style={{ padding: '5px' }}>Unidad</th>
                            <th style={{ padding: '5px', textAlign: 'right' }}>Cant.</th>
                            <th style={{ padding: '5px', textAlign: 'right' }}>P. Unit USD</th>
                            {esComercial && <th style={{ padding: '5px', textAlign: 'center' }}>Nivel</th>}
                            <th style={{ padding: '5px', textAlign: 'right' }}>Total Bs.</th>
                            <th style={{ padding: '5px', textAlign: 'right' }}>Total USD</th>
                          </tr>
                        </thead>
                        <tbody>
                          {dets.map((it, idx) => {
                            const st = COLOR_NIVEL[it.nivelPrecio] || { bg: '#e2e8f0', text: '#334155', label: it.nivelPrecio };
                            return (
                              <tr key={`${it.codigoProd}-${idx}`} style={{ borderBottom: '1px solid #e2e8f0' }}>
                                <td style={{ padding: '5px', color: '#64748b' }}>{it.codigoProd}</td>
                                <td style={{ padding: '5px', fontWeight: '500' }}>{it.descripcion}</td>
                                <td style={{ padding: '5px' }}>{it.unidad}</td>
                                <td style={{ padding: '5px', textAlign: 'right', fontWeight: '600' }}>{num(it.cantidad)}</td>
                                <td style={{ padding: '5px', textAlign: 'right' }}>{fmtUsd(it.precioUnitarioUSD)}</td>
                                {esComercial && (
                                  <td style={{ padding: '5px', textAlign: 'center' }}>
                                    <span style={{ background: st.bg, color: st.text, borderRadius: '999px', padding: '1px 7px', fontSize: '0.68rem', fontWeight: '700' }}>
                                      {st.label}
                                    </span>
                                    {it.autorizadoPorPrecio && (
                                      <div style={{ fontSize: '0.65rem', color: '#64748b' }}>Aut: {it.autorizadoPorPrecio}</div>
                                    )}
                                  </td>
                                )}
                                <td style={{ padding: '5px', textAlign: 'right', fontWeight: '600' }}>{fmtBs(it.totalBs)}</td>
                                <td style={{ padding: '5px', textAlign: 'right', color: '#059669' }}>{fmtUsd(it.totalUSD)}</td>
                              </tr>
                            );
                          })}
                        </tbody>
                      </table>
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </div>
    </div>
  );
}
