import React, { useState, useEffect, useContext, useCallback } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import ModalDetalleVentasDia from './Dashboard/ModalDetalleVentasDia';

const hoyVenIso = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Caracas' });

const COLOR_POR_NIVEL = {
  P1: { color: '#3b82f6', bg: '#eff6ff', texto: '#1d4ed8', titulo: 'Nivel 1 (P1 · Estándar)' },
  P2: { color: '#10b981', bg: '#ecfdf5', texto: '#047857', titulo: 'Nivel 2 (P2 · Mayor / Aliado)' },
  P3: { color: '#f59e0b', bg: '#fffbeb', texto: '#b45309', titulo: 'Nivel 3 (P3 · Especial)' },
  MANUAL: { color: '#ec4899', bg: '#fdf2f8', texto: '#be185d', titulo: 'Precio Manual (Autorizado)' }
};

const DonutNivelesSvg = ({ items, nivelActivo, onSelect }) => {
  const total = items.reduce((s, it) => s + Math.max(0, Number(it.totalBs || 0)), 0);
  const r = 46;
  const c = 2 * Math.PI * r;
  const segmentos = items.reduce((acc, it) => {
    const val = Math.max(0, Number(it.totalBs || 0));
    const dash = total > 0 ? (val / total) * c : 0;
    const offset = -acc.acumulado;
    acc.lista.push({ ...it, dash, offset });
    acc.acumulado += dash;
    return acc;
  }, { lista: [], acumulado: 0 }).lista;

  return (
    <svg width="136" height="136" viewBox="0 0 120 120" style={{ flexShrink: 0 }}>
      <circle cx="60" cy="60" r={r} fill="none" stroke="#e2e8f0" strokeWidth="18" />
      {total > 0 && segmentos.map((it) => {
        if (it.dash <= 0) return null;
        const meta = COLOR_POR_NIVEL[it.nivel] || COLOR_POR_NIVEL.P1;
        const sel = nivelActivo === it.nivel;
        return (
          <circle
            key={it.nivel}
            cx="60"
            cy="60"
            r={r}
            fill="none"
            stroke={meta.color}
            strokeWidth={sel ? '22' : '18'}
            strokeDasharray={`${it.dash} ${c - it.dash}`}
            strokeDashoffset={it.offset}
            transform="rotate(-90 60 60)"
            style={{ cursor: 'pointer', transition: 'stroke-width 0.15s ease' }}
            onClick={() => onSelect(it.nivel)}
          />
        );
      })}
      <text x="60" y="57" textAnchor="middle" fontSize="11" fontWeight="700" fill="#1e293b">
        {total > 0 ? '100%' : '0%'}
      </text>
      <text x="60" y="71" textAnchor="middle" fontSize="8.5" fill="#64748b">
        Niveles
      </text>
    </svg>
  );
};

const Dashboard = () => {
  const { API_URL, tasa, empresaActiva, contextoCargado } = useContext(ConfigContext);
  const [data, setData] = useState(null);
  const [detalleComercial, setDetalleComercial] = useState(null);
  const [fechaConsulta, setFechaConsulta] = useState(hoyVenIso);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);

  const [modalVentasAbierto, setModalVentasAbierto] = useState(false);
  const [modalNivelInicial, setModalNivelInicial] = useState(null);
  const [nivelSeleccionado, setNivelSeleccionado] = useState('P1');

  const empresaId = Number(empresaActiva?.id ?? 0);
  const esComercial = String(empresaActiva?.tipoPerfil || '').toUpperCase() === 'ERP_COMERCIAL';

  const cargarDashboard = useCallback(async (signal) => {
    if (!API_URL || !contextoCargado) return;
    if (empresaId <= 0) {
      setData(null);
      setDetalleComercial(null);
      setError(null);
      setLoading(false);
      return;
    }

    try {
      setLoading(true);
      setError(null);

      const token = localStorage.getItem('token');
      if (!token) {
        throw new Error('No se encontró un token de sesión. Inicie sesión nuevamente.');
      }

      const headers = {
        'Content-Type': 'application/json',
        'Authorization': `Bearer ${token}`
      };

      const qs = `empresaId=${empresaId}&fecha=${encodeURIComponent(fechaConsulta)}`;
      const response = await fetch(`${API_URL}/Dashboard/resumen-gerencial?${qs}`, {
        method: 'GET',
        headers,
        signal
      });

      if (response.status === 401) throw new Error('Sesión expirada o no autorizada.');
      if (!response.ok) {
        let msg = `Error del servidor: ${response.status}`;
        try {
          const errBody = await response.json();
          if (errBody?.message) msg = errBody.message;
        } catch { /* sin cuerpo JSON */ }
        if (response.status === 403 && msg.startsWith('Error del servidor:')) {
          msg = 'No tienes permisos para consultar el Dashboard de esta empresa.';
        }
        throw new Error(msg);
      }

      const result = await response.json();
      setData(result);

      const perfilResp = String(result?.tipoPerfil || empresaActiva?.tipoPerfil || '').toUpperCase();
      if (perfilResp === 'ERP_COMERCIAL') {
        const resDet = await fetch(`${API_URL}/Dashboard/ventas-dia-detalle?${qs}`, {
          method: 'GET',
          headers,
          signal
        });
        if (resDet.ok) {
          const detJson = await resDet.json();
          setDetalleComercial(detJson);
          const nivelesDet = Array.isArray(detJson?.porNivelPrecio)
            ? detJson.porNivelPrecio
            : (detJson?.porNivelPrecio?.$values || []);
          const conVentas = nivelesDet.find((n) => Number(n.totalBs || 0) > 0);
          if (conVentas) setNivelSeleccionado(conVentas.nivel);
        }
      } else {
        setDetalleComercial(null);
      }

      setError(null);
    } catch (err) {
      if (err.name === 'AbortError') return;
      console.error('Error en Dashboard:', err.message);
      setError(err.message);
    } finally {
      if (!signal?.aborted) {
        setLoading(false);
      }
    }
  }, [API_URL, contextoCargado, empresaId, fechaConsulta, empresaActiva?.tipoPerfil]);

  useEffect(() => {
    const controller = new AbortController();
    cargarDashboard(controller.signal);
    return () => controller.abort();
  }, [cargarDashboard]);

  if (loading) return <div className="modulo-container"><p>Cargando estadísticas gerenciales...</p></div>;
  if (error) return <div className="modulo-container"><p style={{ color: '#ef4444', fontWeight: 'bold' }}>⚠️ {error}</p></div>;
  if (!data) return null;

  const ventasPorMetodo = Array.isArray(data.ventasPorMetodo)
    ? data.ventasPorMetodo
    : (data.ventasPorMetodo?.$values || []);
  const topMasVendidos = Array.isArray(data.topMasVendidos)
    ? data.topMasVendidos
    : (data.topMasVendidos?.$values || []);
  const inventarioBajo = Array.isArray(data.inventarioBajo)
    ? data.inventarioBajo
    : (data.inventarioBajo?.$values || []);

  const totalVentasHoyUSD = Number(
    data.totalVentasHoyUSD ?? ventasPorMetodo.reduce((acc, curr) => acc + Number(curr.montoUSD || 0), 0)
  );
  const totalVentasHoyBs = Number(
    data.totalVentasHoyBs ?? ventasPorMetodo.reduce((acc, curr) => acc + Number(curr.montoVES || 0), 0)
  );

  const nivelesPrecioDetalle = Array.isArray(detalleComercial?.porNivelPrecio)
    ? detalleComercial.porNivelPrecio
    : (detalleComercial?.porNivelPrecio?.$values || (Array.isArray(data.ventasPorNivelPrecio) ? data.ventasPorNivelPrecio : []));

  const nivelDetalleActivo = nivelesPrecioDetalle.find((n) => n.nivel === nivelSeleccionado) || nivelesPrecioDetalle[0];
  const clientesNivelActivo = Array.isArray(nivelDetalleActivo?.clientes)
    ? nivelDetalleActivo.clientes
    : (nivelDetalleActivo?.clientes?.$values || []);

  const abrirModalVentas = (nivel = null) => {
    setModalNivelInicial(nivel);
    setModalVentasAbierto(true);
  };

  return (
    <div className="dashboard-wrapper" style={{ padding: '20px', backgroundColor: '#f8fafc', minHeight: '100vh' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px', marginBottom: '22px' }}>
        <div>
          <h2 style={{ margin: 0, color: '#1e293b', fontWeight: '800' }}>📊 Resumen Gerencial</h2>
          <small style={{ color: '#64748b' }}>
            {empresaActiva?.razonSocial || empresaActiva?.nombre} · Fecha consultada: <b>{data.fechaConsultada || fechaConsulta}</b>
          </small>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
          <input
            type="date"
            value={fechaConsulta}
            onChange={(e) => setFechaConsulta(e.target.value)}
            style={{ padding: '6px 10px', borderRadius: '8px', border: '1px solid #cbd5e1', background: '#fff', color: '#0f172a', fontSize: '0.85rem' }}
          />
          <button
            type="button"
            onClick={() => cargarDashboard()}
            style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '8px', padding: '7px 14px', fontWeight: '700', fontSize: '0.82rem', cursor: 'pointer' }}
          >
            🔄 Actualizar
          </button>
        </div>
      </div>

      {/* Tarjetas Superiores */}
      <div style={{
        display: 'grid',
        gridTemplateColumns: 'repeat(auto-fit, minmax(240px, 1fr))',
        gap: '20px',
        marginBottom: '26px'
      }}>
        <StatCard
          title={`Ventas del Día (${data.cantidadFacturasHoy ?? 0} docs)`}
          value={`${totalVentasHoyBs.toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} Bs.`}
          subValue={`Ref. $${totalVentasHoyUSD.toFixed(2)} USD · 🔍 Clic para ver clientes y facturas`}
          color="#10b981"
          interactivo
          onClick={() => abrirModalVentas(null)}
        />
        <StatCard
          title="Utilidad Bruta (Día)"
          value={`$${Number(data.utilidadBrutaDiaUSD || 0).toFixed(2)}`}
          subValue="Basado en costo base"
          color="#3b82f6"
        />
        <StatCard
          title="Capital en Inventario"
          value={`$${Number(data.valorInventarioCostoUSD || 0).toFixed(2)}`}
          subValue="Mercancía a precio de costo"
          color="#f59e0b"
        />
        <StatCard
          title="Movimientos de Tasa"
          value={data.cambiosDeTasaDelDia || '0'}
          subValue={`Tasa activa: ${Number(tasa || 0).toFixed(4)} Bs/$`}
          color="#ef4444"
        />
      </div>

      {/* Panel Exclusivo ERP_COMERCIAL: Ventas por Nivel de Precio (P1 / P2 / P3 / Manual) */}
      {esComercial && (
        <div className="modulo-container" style={{ ...tableContainerStyle, marginBottom: '20px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '14px' }}>
            <h3 style={{ ...tableTitleStyle, margin: 0, borderLeftColor: '#10b981' }}>
              🏷️ Ventas por Nivel de Precio (Comercial)
            </h3>
            <button
              type="button"
              onClick={() => abrirModalVentas(nivelSeleccionado)}
              style={{ background: '#eff6ff', color: '#1d4ed8', border: '1px solid #bfdbfe', borderRadius: '8px', padding: '6px 12px', fontSize: '0.8rem', fontWeight: '700', cursor: 'pointer' }}
            >
              🧾 Ver facturas de {nivelSeleccionado}
            </button>
          </div>

          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(310px, 1fr))', gap: '20px', alignItems: 'start' }}>
            {/* Gráfico SVG + Barras de proporción interactivas */}
            <div style={{ display: 'flex', gap: '18px', alignItems: 'center', flexWrap: 'wrap' }}>
              <DonutNivelesSvg
                items={nivelesPrecioDetalle}
                nivelActivo={nivelSeleccionado}
                onSelect={setNivelSeleccionado}
              />
              <div style={{ flex: 1, minWidth: '180px', display: 'grid', gap: '9px' }}>
                {nivelesPrecioDetalle.map((n) => {
                  const meta = COLOR_POR_NIVEL[n.nivel] || COLOR_POR_NIVEL.P1;
                  const activo = nivelSeleccionado === n.nivel;
                  return (
                    <div
                      key={n.nivel}
                      onClick={() => setNivelSeleccionado(n.nivel)}
                      style={{
                        cursor: 'pointer',
                        padding: '7px 10px',
                        borderRadius: '8px',
                        border: activo ? `1.5px solid ${meta.color}` : '1px solid #e2e8f0',
                        background: activo ? meta.bg : '#fff'
                      }}
                    >
                      <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '0.82rem', marginBottom: '4px' }}>
                        <span style={{ fontWeight: '700', color: meta.texto }}>{meta.titulo}</span>
                        <span style={{ fontWeight: '700', color: '#0f172a' }}>
                          {Number(n.porcentaje || 0).toFixed(1)}% · ${Number(n.totalUSD || 0).toFixed(2)}
                        </span>
                      </div>
                      <div style={{ height: '7px', background: '#e2e8f0', borderRadius: '999px', overflow: 'hidden' }}>
                        <div style={{ width: `${Math.min(100, Math.max(0, Number(n.porcentaje || 0)))}%`, height: '100%', background: meta.color, borderRadius: '999px' }} />
                      </div>
                      <div style={{ fontSize: '0.72rem', color: '#64748b', marginTop: '3px' }}>
                        {Number(n.totalBs || 0).toLocaleString('es-VE', { minimumFractionDigits: 2 })} Bs. · {n.cantidadClientes} cliente(s) · {n.cantidadFacturas} doc(s)
                      </div>
                    </div>
                  );
                })}
              </div>
            </div>

            {/* Desglose de Clientes por el Nivel de Precio seleccionado */}
            <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '10px', padding: '12px' }}>
              <div style={{ fontWeight: '700', fontSize: '0.88rem', color: '#1e293b', marginBottom: '8px' }}>
                👥 Clientes vendidos con {COLOR_POR_NIVEL[nivelSeleccionado]?.titulo || nivelSeleccionado}
              </div>
              {clientesNivelActivo.length === 0 ? (
                <p style={{ margin: 0, color: '#64748b', fontSize: '0.82rem' }}>
                  No hay ventas registradas en este nivel de precio para la fecha seleccionada.
                </p>
              ) : (
                <div style={{ overflowX: 'auto', maxHeight: '230px', overflowY: 'auto' }}>
                  <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                    <thead>
                      <tr style={{ borderBottom: '1px solid #cbd5e1', color: '#475569', textAlign: 'left' }}>
                        <th style={{ padding: '6px' }}>Cliente</th>
                        <th style={{ padding: '6px', textAlign: 'center' }}>Docs</th>
                        <th style={{ padding: '6px' }}>Autorizado por</th>
                        <th style={{ padding: '6px', textAlign: 'right' }}>Total Bs. / USD</th>
                      </tr>
                    </thead>
                    <tbody>
                      {clientesNivelActivo.map((c) => {
                        const auts = Array.isArray(c.autorizadores) ? c.autorizadores : (c.autorizadores?.$values || []);
                        return (
                          <tr key={c.clienteId} style={{ borderBottom: '1px solid #e2e8f0' }}>
                            <td style={{ padding: '6px' }}>
                              <div style={{ fontWeight: '600', color: '#0f172a' }}>{c.clienteNombre}</div>
                              <small style={{ color: '#64748b' }}>{c.clienteRif}</small>
                            </td>
                            <td style={{ padding: '6px', textAlign: 'center', fontWeight: '600' }}>{c.cantidadFacturas}</td>
                            <td style={{ padding: '6px', color: '#64748b', fontSize: '0.75rem' }}>{auts.length > 0 ? auts.join(', ') : '—'}</td>
                            <td style={{ padding: '6px', textAlign: 'right' }}>
                              <div style={{ fontWeight: '700', color: '#059669' }}>
                                {Number(c.totalBs || 0).toLocaleString('es-VE', { minimumFractionDigits: 2 })} Bs.
                              </div>
                              <small style={{ color: '#64748b' }}>${Number(c.totalUSD || 0).toFixed(2)}</small>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>
        </div>
      )}

      {/* Sección Inferior: Tablas y Listas */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(400px, 1fr))', gap: '20px' }}>
        {/* Métodos de Pago */}
        <div className="modulo-container" style={tableContainerStyle}>
          <h3 style={tableTitleStyle}>💰 Ventas por Método</h3>
          <table style={{ width: '100%', borderCollapse: 'collapse' }}>
            <thead>
              <tr style={{ borderBottom: '2px solid #e2e8f0' }}>
                <th align="left" style={thStyle}>Método</th>
                <th align="right" style={thStyle}>Monto USD</th>
                <th align="right" style={thStyle}>Monto Bs</th>
              </tr>
            </thead>
            <tbody>
              {ventasPorMetodo.map((v, i) => (
                <tr key={i} style={{ borderBottom: '1px solid #f1f5f9' }}>
                  <td style={tdStyle}>{String(v.metodo || '').replace(/_/g, ' ')}</td>
                  <td align="right" style={{ ...tdStyle, fontWeight: 'bold', color: '#059669' }}>${Number(v.montoUSD || 0).toFixed(2)}</td>
                  <td align="right" style={tdStyle}>{Number(v.montoVES || 0).toLocaleString('es-VE', { minimumFractionDigits: 2 })}</td>
                </tr>
              ))}
              {ventasPorMetodo.length === 0 && (
                <tr>
                  <td colSpan="3" style={{ padding: '12px', color: '#94a3b8' }}>No hay ventas registradas para esta fecha.</td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        {/* Top Productos */}
        <div className="modulo-container" style={tableContainerStyle}>
          <h3 style={tableTitleStyle}>🏆 Top 5 Más Vendidos</h3>
          {topMasVendidos.map((p, i) => (
            <div key={i} style={{ display: 'flex', justifyContent: 'space-between', padding: '12px 0', borderBottom: '1px solid #f1f5f9' }}>
              <div>
                <span style={{ color: '#64748b', marginRight: '10px' }}>#{i + 1}</span>
                <span style={{ fontWeight: '600' }}>{p.descripcion}</span>
              </div>
              <div style={{ textAlign: 'right' }}>
                <span style={{ display: 'block', fontWeight: 'bold', color: '#1e293b' }}>{p.cantidadTotal} {p.unidad || 'und.'}</span>
                <small style={{ color: '#94a3b8' }}>${Number(p.totalVendidoUSD || 0).toFixed(2)}</small>
              </div>
            </div>
          ))}
          {topMasVendidos.length === 0 && <p style={{ color: '#94a3b8', padding: '10px' }}>No hay ventas registradas.</p>}
        </div>

        {/* Inventario Crítico */}
        <div className="modulo-container" style={{ ...tableContainerStyle, gridColumn: '1 / -1' }}>
          <h3 style={tableTitleStyle}>⚠️ Alertas de Stock (Inventario Crítico)</h3>
          <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap' }}>
            {inventarioBajo.map((item, index) => (
              <div key={index} style={badgeStyle}>
                <strong>{item.descripcion}</strong>: <span style={{ color: '#ef4444', fontWeight: '800' }}>{item.stockActual}</span> / {item.stockMinimo}
              </div>
            ))}
            {inventarioBajo.length === 0 && <p style={{ color: '#059669' }}>✅ Todo el inventario está en niveles óptimos.</p>}
          </div>
        </div>
      </div>

      <ModalDetalleVentasDia
        abierto={modalVentasAbierto}
        onCerrar={() => setModalVentasAbierto(false)}
        empresaId={empresaId}
        fecha={fechaConsulta}
        nivelInicial={modalNivelInicial}
        esComercial={esComercial}
        API_URL={API_URL}
      />
    </div>
  );
};

// --- ESTILOS ---
const tableContainerStyle = { background: 'white', padding: '20px', borderRadius: '15px', boxShadow: '0 4px 6px -1px rgba(0,0,0,0.1)' };
const tableTitleStyle = { marginBottom: '15px', fontSize: '1.1rem', color: '#334155', borderLeft: '4px solid #3b82f6', paddingLeft: '10px' };
const thStyle = { padding: '12px 8px', color: '#64748b', fontSize: '0.85rem', textTransform: 'uppercase' };
const tdStyle = { padding: '12px 8px', fontSize: '0.95rem' };
const badgeStyle = { backgroundColor: '#fee2e2', color: '#991b1b', padding: '8px 12px', borderRadius: '8px', fontSize: '0.85rem', border: '1px solid #fecaca' };

const StatCard = ({ title, value, subValue, color, interactivo = false, onClick }) => (
  <div
    onClick={interactivo ? onClick : undefined}
    role={interactivo ? 'button' : undefined}
    tabIndex={interactivo ? 0 : undefined}
    onKeyDown={interactivo ? (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onClick?.(); } } : undefined}
    style={{
      background: 'white',
      padding: '22px',
      borderRadius: '15px',
      borderLeft: `6px solid ${color}`,
      boxShadow: '0 4px 6px -1px rgba(0,0,0,0.1)',
      cursor: interactivo ? 'pointer' : 'default',
      transition: 'transform 0.15s ease, box-shadow 0.15s ease'
    }}
  >
    <p style={{ margin: 0, color: '#64748b', fontSize: '0.85rem', fontWeight: '700', textTransform: 'uppercase' }}>{title}</p>
    <h3 style={{ margin: '12px 0 5px 0', fontSize: '1.6rem', color: '#1e293b' }}>{value}</h3>
    <small style={{ color: interactivo ? '#2563eb' : '#94a3b8', fontWeight: interactivo ? '700' : '500' }}>{subValue}</small>
  </div>
);

export default Dashboard;
