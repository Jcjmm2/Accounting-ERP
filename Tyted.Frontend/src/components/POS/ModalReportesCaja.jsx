import { useState, useEffect, useContext, useCallback, useMemo } from 'react';
import { ConfigContext, esRolSupervisor } from '../../Context/ConfigContext';
import { fmt2, fmtBs, infoMetodo, num, obtenerMetodosPagoEmpresa } from '../../Utils/posCore';
import {
  imprimirReporteCaja80mm,
  imprimirReporteCajaCarta,
  descargarPdfReporteCaja,
  exportarCsvReporteCaja,
  formatearMetodoPagoDocumento
} from '../../Utils/reportesCajaPrint';

const C = {
  bg: '#0b1220',
  panel: '#1e293b',
  panel2: '#0f172a',
  border: '#334155',
  text: '#e2e8f0',
  mute: '#94a3b8',
  azul: '#60a5fa',
  verde: '#34d399',
  ambar: '#fbbf24',
  rojo: '#f87171',
  morado: '#a78bfa'
};

const NIVELES = [
  { id: 'RESUMEN', titulo: '1. Resumen General', desc: 'Solo Facturado + Métodos de Pago' },
  { id: 'PRODUCTOS', titulo: '2. Métodos + Productos', desc: 'Facturado + Métodos + Consolidado productos' },
  { id: 'DOCUMENTOS', titulo: '3. Por Factura / Ticket', desc: 'Facturado + Métodos + Documentos y ref.' },
  { id: 'COMPLETO', titulo: '4. Auditoría Completa', desc: 'Todo: Métodos + Productos + Ítems + Arqueo' }
];

const fechaVenIso = (diasOffset = 0) => {
  const d = new Date(Date.now() + diasOffset * 86400000);
  return d.toLocaleDateString('en-CA', { timeZone: 'America/Caracas' });
};

const fmtFechaHora = (v) => {
  if (!v) return '—';
  const d = new Date(v);
  if (Number.isNaN(d.getTime())) return String(v);
  return d.toLocaleString('es-VE', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });
};

const cargarPrefs = (empresaId) => {
  const def = {
    nivel: 'RESUMEN',
    formato: '80MM',
    agruparPorCategoria: false,
    incluirAnulados: true,
    incluirArqueo: false,
    incluirFirmas: true,
    filtroFiscal: 'TODOS'
  };
  try {
    const raw = localStorage.getItem(`tyted_reportes_caja_cfg_${empresaId}`);
    if (!raw) return def;
    return { ...def, ...JSON.parse(raw) };
  } catch {
    return def;
  }
};

export default function ModalReportesCaja({
  abierto,
  onCerrar,
  sesionInicialId = null
}) {
  const { API_URL, empresaActiva, rolEnEmpresaActiva, user } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);
  const esSupervisor = esRolSupervisor(rolEnEmpresaActiva || empresaActiva?.rolEnEmpresa || user?.rol, user?.rol);
  const { metodosActivos } = useMemo(() => obtenerMetodosPagoEmpresa(empresaActiva), [empresaActiva]);

  const [tab, setTab] = useState('SESION'); // 'SESION' | 'RANGO'
  const [desde, setDesde] = useState(() => fechaVenIso(-7));
  const [hasta, setHasta] = useState(() => fechaVenIso(0));
  const [usuarioFiltro, setUsuarioFiltro] = useState(() => (esSupervisor ? '' : (user?.username || '')));
  const [soloCerradas, setSoloCerradas] = useState(false);

  const [sesiones, setSesiones] = useState([]);
  const [cargandoSesiones, setCargandoSesiones] = useState(false);
  const [sesionSelId, setSesionSelId] = useState(sesionInicialId ? Number(sesionInicialId) : null);

  const [prefs, setPrefs] = useState(() => cargarPrefs(empresaId));
  const [reporte, setReporte] = useState(null);
  const [cargandoReporte, setCargandoReporte] = useState(false);
  const [error, setError] = useState('');

  const authHeaders = useCallback(() => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    return { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) };
  }, []);

  useEffect(() => {
    if (empresaId > 0) setPrefs(cargarPrefs(empresaId));
  }, [empresaId]);

  useEffect(() => {
    if (!empresaId) return;
    try {
      localStorage.setItem(`tyted_reportes_caja_cfg_${empresaId}`, JSON.stringify(prefs));
    } catch { /* ignore */ }
  }, [empresaId, prefs]);

  useEffect(() => {
    if (!abierto) return;
    if (!esSupervisor && user?.username) {
      setUsuarioFiltro(user.username);
    }
    if (sesionInicialId) {
      setTab('SESION');
      setSesionSelId(Number(sesionInicialId));
    }
  }, [abierto, sesionInicialId, esSupervisor, user?.username]);

  const cargarSesiones = useCallback(async () => {
    if (!empresaId || !API_URL) return;
    setCargandoSesiones(true);
    setError('');
    try {
      const qs = new URLSearchParams({
        empresaId: String(empresaId),
        desde,
        hasta,
        soloCerradas: String(Boolean(soloCerradas))
      });
      if (usuarioFiltro.trim()) qs.set('usuario', usuarioFiltro.trim());
      const res = await fetch(`${API_URL}/Ventas/sesiones-caja?${qs.toString()}`, { headers: authHeaders() });
      if (!res.ok) {
        const body = await res.json().catch(() => null);
        throw new Error(body?.message || `HTTP ${res.status}`);
      }
      const data = await res.json();
      const lista = Array.isArray(data) ? data : (data?.$values || []);
      setSesiones(lista);
      if (!sesionSelId && lista.length > 0 && !sesionInicialId) {
        setSesionSelId(lista[0].id);
      }
    } catch (e) {
      setError(e?.message || 'Error consultando sesiones de caja.');
      setSesiones([]);
    } finally {
      setCargandoSesiones(false);
    }
  }, [empresaId, API_URL, desde, hasta, soloCerradas, usuarioFiltro, authHeaders, sesionSelId, sesionInicialId]);

  const cargarReporte = useCallback(async () => {
    if (!empresaId || !API_URL) return;
    if (tab === 'SESION' && !sesionSelId) {
      setReporte(null);
      return;
    }
    setCargandoReporte(true);
    setError('');
    try {
      const qs = new URLSearchParams({
        empresaId: String(empresaId),
        nivel: prefs.nivel,
        incluirFiscales: String(prefs.filtroFiscal !== 'NO_FISCALES'),
        incluirNoFiscales: String(prefs.filtroFiscal !== 'FISCALES')
      });
      if (tab === 'SESION' && sesionSelId) {
        qs.set('cajaSesionId', String(sesionSelId));
      } else {
        qs.set('desde', desde);
        qs.set('hasta', hasta);
        if (!esSupervisor && user?.username) qs.set('usuario', user.username);
        else if (usuarioFiltro.trim()) qs.set('usuario', usuarioFiltro.trim());
      }
      const res = await fetch(`${API_URL}/Ventas/reporte-cierre-caja?${qs.toString()}`, { headers: authHeaders() });
      if (!res.ok) {
        const body = await res.json().catch(() => null);
        throw new Error(body?.message || `HTTP ${res.status}`);
      }
      const json = await res.json();
      setReporte(json);
    } catch (e) {
      setError(e?.message || 'Error generando reporte de cierre.');
      setReporte(null);
    } finally {
      setCargandoReporte(false);
    }
  }, [empresaId, API_URL, tab, sesionSelId, prefs.nivel, prefs.filtroFiscal, desde, hasta, esSupervisor, user?.username, usuarioFiltro, authHeaders]);

  useEffect(() => {
    if (!abierto) return;
    if (tab === 'SESION') cargarSesiones();
  }, [abierto, tab, cargarSesiones]);

  useEffect(() => {
    if (!abierto) return;
    cargarReporte();
  }, [abierto, cargarReporte]);

  const usuariosUnicos = useMemo(() => {
    const set = new Set();
    if (user?.username) set.add(user.username);
    sesiones.forEach((s) => { if (s.usuario) set.add(s.usuario); });
    return Array.from(set).sort();
  }, [sesiones, user?.username]);

  if (!abierto) return null;

  const resFact = reporte?.resumenFacturado || {};
  const metodos = Array.isArray(reporte?.metodosPago) ? reporte.metodosPago : (reporte?.metodosPago?.$values || []);
  const productos = Array.isArray(reporte?.productosVendidos) ? reporte.productosVendidos : (reporte?.productosVendidos?.$values || []);
  const docsRaw = Array.isArray(reporte?.documentos) ? reporte.documentos : (reporte?.documentos?.$values || []);
  const documentos = prefs.incluirAnulados ? docsRaw : docsRaw.filter((d) => !d.isAnulada);
  const totalCobradoNetoBs = metodos.reduce((s, m) => s + num(m.montoBs), 0);
  const totalCobradoNetoUsd = metodos.reduce((s, m) => s + num(m.montoUSD), 0);

  const opcionesPrint = {
    ...prefs,
    empresa: empresaActiva,
    metodosActivos
  };

  const cambiarNivel = (nuevoNivel) => {
    setPrefs((prev) => ({
      ...prev,
      nivel: nuevoNivel,
      incluirArqueo: nuevoNivel === 'COMPLETO' ? true : (nuevoNivel === 'RESUMEN' ? false : prev.incluirArqueo)
    }));
  };

  const inputSt = {
    background: C.panel2,
    color: C.text,
    border: '1px solid ' + C.border,
    borderRadius: '6px',
    padding: '6px 9px',
    fontSize: '0.8rem'
  };

  const btnSt = (bg, fg = '#0b1220') => ({
    background: bg,
    color: fg,
    border: 'none',
    borderRadius: '6px',
    padding: '7px 12px',
    fontWeight: 'bold',
    fontSize: '0.78rem',
    cursor: 'pointer'
  });

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.75)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1150, padding: '12px' }}>
      <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '16px 18px', width: '1060px', maxWidth: '97vw', maxHeight: '92vh', overflowY: 'auto', color: C.text }}>
        {/* Cabecera */}
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '10px', flexWrap: 'wrap', marginBottom: '12px' }}>
          <div>
            <h3 style={{ margin: 0, color: C.azul, fontSize: '1.08rem' }}>📊 Reportes y Reimpresión de Cierres de Caja</h3>
            <div style={{ fontSize: '0.74rem', color: C.mute }}>
              {empresaActiva?.razonSocial || empresaActiva?.nombre} · Usuario: <b>{user?.username}</b> {!esSupervisor && '(solo turnos propios)'}
            </div>
          </div>
          <button type="button" onClick={onCerrar} style={btnSt('#475569', '#fff')}>Cerrar</button>
        </div>

        {/* Pestañas de origen */}
        <div style={{ display: 'flex', gap: '8px', marginBottom: '12px', flexWrap: 'wrap' }}>
          <button
            type="button"
            onClick={() => setTab('SESION')}
            style={btnSt(tab === 'SESION' ? C.azul : C.panel2, tab === 'SESION' ? '#0b1220' : C.mute)}
          >
            🧾 Reimprimir Cierre por Usuario
          </button>
          {esSupervisor && (
            <button
              type="button"
              onClick={() => { setTab('RANGO'); setDesde(fechaVenIso(0)); setHasta(fechaVenIso(0)); }}
              style={btnSt(tab === 'RANGO' ? C.azul : C.panel2, tab === 'RANGO' ? '#0b1220' : C.mute)}
            >
              📅 Consolidado por Rango / Día
            </button>
          )}
        </div>

        {/* Filtros de origen */}
        <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', marginBottom: '12px' }}>
          <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', alignItems: 'end' }}>
            <div>
              <label style={{ display: 'block', fontSize: '0.7rem', color: C.mute, marginBottom: '3px' }}>Desde</label>
              <input type="date" value={desde} onChange={(e) => setDesde(e.target.value)} style={inputSt} />
            </div>
            <div>
              <label style={{ display: 'block', fontSize: '0.7rem', color: C.mute, marginBottom: '3px' }}>Hasta</label>
              <input type="date" value={hasta} onChange={(e) => setHasta(e.target.value)} style={inputSt} />
            </div>
            <div>
              <label style={{ display: 'block', fontSize: '0.7rem', color: C.mute, marginBottom: '3px' }}>Usuario / Cajero</label>
              <select
                value={usuarioFiltro}
                disabled={!esSupervisor}
                onChange={(e) => setUsuarioFiltro(e.target.value)}
                style={inputSt}
              >
                {esSupervisor && <option value="">Todos los usuarios</option>}
                {usuariosUnicos.map((u) => <option key={u} value={u}>{u}</option>)}
              </select>
            </div>

            {tab === 'SESION' ? (
              <>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', fontSize: '0.78rem', paddingBottom: '6px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={soloCerradas} onChange={(e) => setSoloCerradas(e.target.checked)} />
                  Solo cierres cerrados
                </label>
                <button type="button" onClick={cargarSesiones} style={btnSt(C.verde)}>
                  {cargandoSesiones ? '⏳' : '🔍 Buscar Sesiones'}
                </button>
              </>
            ) : (
              <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                <button type="button" onClick={() => { setDesde(fechaVenIso(0)); setHasta(fechaVenIso(0)); }} style={btnSt('#334155', '#fff')}>Hoy</button>
                <button type="button" onClick={() => { setDesde(fechaVenIso(-1)); setHasta(fechaVenIso(-1)); }} style={btnSt('#334155', '#fff')}>Ayer</button>
                <button type="button" onClick={() => { setDesde(fechaVenIso(-6)); setHasta(fechaVenIso(0)); }} style={btnSt('#334155', '#fff')}>Últimos 7 días</button>
                <button type="button" onClick={cargarReporte} style={btnSt(C.verde)}>🔄 Consultar</button>
              </div>
            )}
          </div>

          {tab === 'SESION' && (
            <div style={{ marginTop: '10px', maxHeight: '150px', overflowY: 'auto', borderTop: '1px solid ' + C.border, paddingTop: '8px' }}>
              {sesiones.length === 0 ? (
                <div style={{ fontSize: '0.78rem', color: C.mute }}>No se encontraron sesiones de caja en el rango indicado.</div>
              ) : (
                <div style={{ display: 'grid', gap: '5px' }}>
                  {sesiones.map((s) => {
                    const sel = Number(sesionSelId) === Number(s.id);
                    return (
                      <div
                        key={s.id}
                        onClick={() => setSesionSelId(s.id)}
                        style={{
                          display: 'flex',
                          justifyContent: 'space-between',
                          alignItems: 'center',
                          flexWrap: 'wrap',
                          gap: '8px',
                          padding: '6px 10px',
                          borderRadius: '6px',
                          cursor: 'pointer',
                          background: sel ? 'rgba(96, 165, 250, 0.16)' : C.panel,
                          border: `1px solid ${sel ? C.azul : C.border}`,
                          fontSize: '0.78rem'
                        }}
                      >
                        <div>
                          <b>#{s.id} · {s.usuario}</b> · {fmtFechaHora(s.fechaApertura)} → {s.fechaCierre ? fmtFechaHora(s.fechaCierre) : 'En curso'}
                        </div>
                        <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                          <span style={{
                            padding: '1px 7px',
                            borderRadius: '999px',
                            fontSize: '0.68rem',
                            fontWeight: 'bold',
                            background: s.isAbierta ? 'rgba(16,185,129,0.18)' : 'rgba(148,163,184,0.18)',
                            color: s.isAbierta ? C.verde : C.text
                          }}>
                            {s.isAbierta ? 'ABIERTA' : 'CERRADA'}
                          </span>
                          <span style={{ color: C.mute }}>{s.cantidadDocumentos} doc(s)</span>
                          <b style={{ color: C.verde }}>Bs. {fmtBs(s.totalFacturadoBs)}</b>
                          <span style={{ color: C.mute }}>($ {fmt2(s.totalFacturadoUSD)})</span>
                        </div>
                      </div>
                    );
                  })}
                </div>
              )}
            </div>
          )}
        </div>

        {/* Selector de Nivel de Detalle */}
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))', gap: '8px', marginBottom: '10px' }}>
          {NIVELES.map((n) => {
            const activo = prefs.nivel === n.id;
            return (
              <label
                key={n.id}
                style={{
                  background: activo ? 'rgba(96, 165, 250, 0.15)' : C.panel2,
                  border: `1px solid ${activo ? C.azul : C.border}`,
                  borderRadius: '8px',
                  padding: '8px 10px',
                  cursor: 'pointer',
                  display: 'flex',
                  alignItems: 'flex-start',
                  gap: '7px'
                }}
              >
                <input
                  type="radio"
                  name="nivelReporteCaja"
                  checked={activo}
                  onChange={() => cambiarNivel(n.id)}
                  style={{ marginTop: '3px' }}
                />
                <div>
                  <div style={{ fontWeight: 'bold', fontSize: '0.8rem', color: activo ? C.azul : C.text }}>{n.titulo}</div>
                  <div style={{ fontSize: '0.7rem', color: C.mute }}>{n.desc}</div>
                </div>
              </label>
            );
          })}
        </div>

        {/* Opciones personalizables */}
        <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap', alignItems: 'center', fontSize: '0.76rem', marginBottom: '12px', background: C.panel2, padding: '8px 10px', borderRadius: '8px', border: '1px solid ' + C.border }}>
          {(prefs.nivel === 'PRODUCTOS' || prefs.nivel === 'COMPLETO') && (
            <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
              <input type="checkbox" checked={prefs.agruparPorCategoria} onChange={(e) => setPrefs((p) => ({ ...p, agruparPorCategoria: e.target.checked }))} />
              Agrupar productos por categoría
            </label>
          )}
          <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
            <input type="checkbox" checked={prefs.incluirAnulados} onChange={(e) => setPrefs((p) => ({ ...p, incluirAnulados: e.target.checked }))} />
            Incluir sección de anulados
          </label>
          <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
            <input type="checkbox" checked={prefs.incluirArqueo} onChange={(e) => setPrefs((p) => ({ ...p, incluirArqueo: e.target.checked }))} />
            Incluir resumen de arqueo/diferencias
          </label>
          <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
            <input type="checkbox" checked={prefs.incluirFirmas} onChange={(e) => setPrefs((p) => ({ ...p, incluirFirmas: e.target.checked }))} />
            Mostrar línea de firmas
          </label>
          <select value={prefs.filtroFiscal} onChange={(e) => setPrefs((p) => ({ ...p, filtroFiscal: e.target.value }))} style={{ ...inputSt, marginLeft: 'auto', padding: '4px 8px' }}>
            <option value="TODOS">Todos (Fiscales + No Fiscales)</option>
            <option value="NO_FISCALES">Solo Tickets No Fiscales</option>
            <option value="FISCALES">Solo Documentos Fiscales</option>
          </select>
        </div>

        {error && (
          <div style={{ background: 'rgba(239,68,68,0.18)', border: '1px solid rgba(239,68,68,0.45)', color: '#fecaca', padding: '8px 10px', borderRadius: '6px', marginBottom: '10px', fontSize: '0.8rem' }}>
            ⚠️ {error}
          </div>
        )}

        {/* Vista previa en vivo */}
        {cargandoReporte ? (
          <div style={{ padding: '24px', textAlign: 'center', color: C.mute }}>⏳ Generando vista previa del cierre…</div>
        ) : reporte ? (
          <div style={{ display: 'grid', gap: '12px', marginBottom: '14px' }}>
            {/* KPIs */}
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(190px, 1fr))', gap: '8px' }}>
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '9px' }}>
                <div style={{ fontSize: '0.7rem', color: C.mute }}>Total Facturado</div>
                <div style={{ fontSize: '1.02rem', fontWeight: 'bold', color: C.verde }}>Bs. {fmtBs(resFact.totalFacturadoBs)}</div>
                <div style={{ fontSize: '0.72rem', color: C.mute }}>Ref. ${fmt2(resFact.totalFacturadoUSD)} · IGTF Bs. {fmtBs(resFact.igtfBs)}</div>
              </div>
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '9px' }}>
                <div style={{ fontSize: '0.7rem', color: C.mute }}>Total Cobrado Neto</div>
                <div style={{ fontSize: '1.02rem', fontWeight: 'bold', color: C.azul }}>Bs. {fmtBs(totalCobradoNetoBs)}</div>
                <div style={{ fontSize: '0.72rem', color: C.mute }}>Ref. ${fmt2(totalCobradoNetoUsd)} · Vuelto Bs. {fmtBs(resFact.totalVueltoBs)}</div>
              </div>
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '9px' }}>
                <div style={{ fontSize: '0.7rem', color: C.mute }}>Crédito / Mixto / Anticipos</div>
                <div style={{ fontSize: '1.02rem', fontWeight: 'bold', color: C.ambar }}>${fmt2(resFact.totalCreditoFinanciadoUSD)}</div>
                <div style={{ fontSize: '0.72rem', color: C.mute }}>Bs. {fmtBs(resFact.totalCreditoFinanciadoBs)} · Ant. ${fmt2(resFact.totalAnticiposAplicadosUSD)}</div>
              </div>
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '9px' }}>
                <div style={{ fontSize: '0.7rem', color: C.mute }}>Documentos</div>
                <div style={{ fontSize: '1.02rem', fontWeight: 'bold', color: C.text }}>{resFact.cantidadValidas ?? 0} Válido(s)</div>
                <div style={{ fontSize: '0.72rem', color: C.mute }}>Fisc: {resFact.cantidadFiscales ?? 0} · NF: {resFact.cantidadNoFiscales ?? 0} · Anul: {resFact.cantidadAnuladas ?? 0}</div>
              </div>
            </div>

            {/* Métodos de Pago */}
            <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px' }}>
              <div style={{ fontWeight: 'bold', fontSize: '0.82rem', color: C.azul, marginBottom: '6px' }}>💳 Desglose por Métodos de Pago</div>
              {metodos.length === 0 ? (
                <div style={{ fontSize: '0.78rem', color: C.mute }}>Sin cobros directos registrados.</div>
              ) : (
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.76rem' }}>
                  <thead>
                    <tr style={{ borderBottom: '1px solid ' + C.border, color: C.mute, textAlign: 'left' }}>
                      <th style={{ padding: '4px' }}>Método</th>
                      <th style={{ padding: '4px' }}>Moneda</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Ops</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Monto Original</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Equiv. Bs.</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Equiv. USD</th>
                    </tr>
                  </thead>
                  <tbody>
                    {metodos.map((mp) => (
                      <tr key={mp.codigo} style={{ borderBottom: '1px solid rgba(51,65,85,0.45)' }}>
                        <td style={{ padding: '4px', fontWeight: 'bold' }}>{infoMetodo(mp.codigo, metodosActivos)?.label || mp.codigo}</td>
                        <td style={{ padding: '4px' }}>{mp.moneda}</td>
                        <td style={{ padding: '4px', textAlign: 'right' }}>{mp.cantidadOperaciones}</td>
                        <td style={{ padding: '4px', textAlign: 'right', color: C.verde }}>
                          {mp.moneda === 'USD' ? `$${fmt2(mp.montoOriginal)}` : `Bs. ${fmtBs(mp.montoOriginal)}`}
                        </td>
                        <td style={{ padding: '4px', textAlign: 'right' }}>Bs. {fmtBs(mp.montoBs)}</td>
                        <td style={{ padding: '4px', textAlign: 'right' }}>${fmt2(mp.montoUSD)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>

            {/* Productos Vendidos */}
            {(prefs.nivel === 'PRODUCTOS' || prefs.nivel === 'COMPLETO') && (
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', maxHeight: '220px', overflowY: 'auto' }}>
                <div style={{ fontWeight: 'bold', fontSize: '0.82rem', color: C.verde, marginBottom: '6px' }}>📦 Productos Vendidos ({productos.length})</div>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.75rem' }}>
                  <thead>
                    <tr style={{ borderBottom: '1px solid ' + C.border, color: C.mute, textAlign: 'left' }}>
                      <th style={{ padding: '4px' }}>Código</th>
                      <th style={{ padding: '4px' }}>Descripción</th>
                      <th style={{ padding: '4px' }}>Categoría</th>
                      <th style={{ padding: '4px' }}>Unidad</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Cant.</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Total Bs.</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>USD</th>
                    </tr>
                  </thead>
                  <tbody>
                    {productos.map((p, i) => (
                      <tr key={`${p.codigoProd}-${p.unidad}-${i}`} style={{ borderBottom: '1px solid rgba(51,65,85,0.45)' }}>
                        <td style={{ padding: '4px' }}>{p.codigoProd}</td>
                        <td style={{ padding: '4px' }}>{p.descripcion}</td>
                        <td style={{ padding: '4px', color: C.mute }}>{p.categoria}</td>
                        <td style={{ padding: '4px' }}>{p.unidad}</td>
                        <td style={{ padding: '4px', textAlign: 'right', fontWeight: 'bold' }}>{num(p.cantidadTotal)}</td>
                        <td style={{ padding: '4px', textAlign: 'right' }}>Bs. {fmtBs(p.totalBs)}</td>
                        <td style={{ padding: '4px', textAlign: 'right', color: C.verde }}>${fmt2(p.totalUSD)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            {/* Documentos */}
            {(prefs.nivel === 'DOCUMENTOS' || prefs.nivel === 'COMPLETO') && (
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', maxHeight: '220px', overflowY: 'auto' }}>
                <div style={{ fontWeight: 'bold', fontSize: '0.82rem', color: C.morado, marginBottom: '6px' }}>🧾 Documentos ({documentos.length})</div>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.75rem' }}>
                  <thead>
                    <tr style={{ borderBottom: '1px solid ' + C.border, color: C.mute, textAlign: 'left' }}>
                      <th style={{ padding: '4px' }}>Fecha</th>
                      <th style={{ padding: '4px' }}>Documento</th>
                      <th style={{ padding: '4px' }}>Tipo</th>
                      <th style={{ padding: '4px' }}>Cliente</th>
                      <th style={{ padding: '4px' }}>Cajero</th>
                      <th style={{ padding: '4px' }}>Condición</th>
                      <th style={{ padding: '4px' }}>Método de Pago</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Total Bs.</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>USD</th>
                    </tr>
                  </thead>
                  <tbody>
                    {documentos.map((d) => {
                      const mpInfo = formatearMetodoPagoDocumento(d, metodosActivos);
                      return (
                        <tr key={d.ventaId} style={{ borderBottom: '1px solid rgba(51,65,85,0.45)', opacity: d.isAnulada ? 0.65 : 1 }}>
                          <td style={{ padding: '4px', whiteSpace: 'nowrap' }}>{fmtFechaHora(d.fechaVenta)}</td>
                          <td style={{ padding: '4px', fontWeight: 'bold', whiteSpace: 'nowrap' }}>
                            {d.tipoDocumento} {d.numeroFactura} {d.isAnulada && <span style={{ color: C.rojo }}>[ANULADA]</span>}
                          </td>
                          <td style={{ padding: '4px' }}>{d.esDocumentoFiscal ? 'Fiscal' : 'No Fiscal'}</td>
                          <td style={{ padding: '4px' }}>{d.clienteNombre}</td>
                          <td style={{ padding: '4px' }}>{d.usuario}</td>
                          <td style={{ padding: '4px' }}>{d.condicionPago}</td>
                          <td style={{ padding: '4px', maxWidth: '230px' }}>
                            <div>{mpInfo.texto}</div>
                            {mpInfo.referencias && (
                              <div style={{ fontSize: '0.68rem', color: C.mute }}>Ref: {mpInfo.referencias}</div>
                            )}
                          </td>
                          <td style={{ padding: '4px', textAlign: 'right', whiteSpace: 'nowrap' }}>Bs. {fmtBs(d.totalBs)}</td>
                          <td style={{ padding: '4px', textAlign: 'right', whiteSpace: 'nowrap' }}>${fmt2(d.totalUSD)}</td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}

            {/* Arqueo */}
            {prefs.incluirArqueo && reporte?.arqueo && (
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', fontSize: '0.76rem' }}>
                <div style={{ fontWeight: 'bold', color: C.ambar, marginBottom: '4px' }}>🔒 Arqueo de Sesión #{reporte.arqueo.cajaSesionId}</div>
                <div>
                  Fondo Inicial: <b>${fmt2(reporte.arqueo.montoInicialUSD)}</b> / <b>Bs. {fmtBs(reporte.arqueo.montoInicialBs)}</b>
                  {reporte.arqueo.montoCierreEfectivoUSD != null && (
                    <> · Efectivo USD Declarado: <b>${fmt2(reporte.arqueo.montoCierreEfectivoUSD)}</b> (Dif: <b>${fmt2(reporte.arqueo.diferenciaEfectivoUSD)}</b>)</>
                  )}
                </div>
                {reporte.arqueo.observacionesCierre && <div style={{ color: C.mute, marginTop: '3px' }}>Obs: {reporte.arqueo.observacionesCierre}</div>}
              </div>
            )}
          </div>
        ) : (
          <div style={{ padding: '20px', textAlign: 'center', color: C.mute }}>Seleccione una sesión o rango para previsualizar el reporte.</div>
        )}

        {/* Botones de salida */}
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', justifyContent: 'flex-end', borderTop: '1px solid ' + C.border, paddingTop: '12px' }}>
          <button type="button" disabled={!reporte} onClick={() => imprimirReporteCaja80mm(reporte, opcionesPrint)} style={btnSt(C.ambar)}>
            🖨️ Imprimir 80 mm
          </button>
          <button type="button" disabled={!reporte} onClick={() => imprimirReporteCajaCarta(reporte, opcionesPrint)} style={btnSt(C.azul)}>
            📄 Imprimir Carta
          </button>
          <button type="button" disabled={!reporte} onClick={() => descargarPdfReporteCaja(reporte, opcionesPrint)} style={btnSt(C.morado)}>
            ⬇️ Descargar PDF
          </button>
          <button type="button" disabled={!reporte} onClick={() => exportarCsvReporteCaja(reporte, opcionesPrint)} style={btnSt(C.verde)}>
            📊 Exportar CSV
          </button>
        </div>
      </div>
    </div>
  );
}
