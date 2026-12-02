import { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

// =============================================================================
// ControlCaja.jsx — Apertura, Caja Chica, Reportes X/Z y Arqueo/Cierre de caja.
// Vive en archivo SEPARADO de FacturacionClinica.jsx: la facturación solo
// consulta el estado y bloquea Finalizar Venta (F10) si la caja está cerrada.
//
// ENDPOINTS DE CAJA (bajo /Ventas):
//   GET  /Ventas/estado-caja           -> bool (turno abierto del usuario)
//   POST /Ventas/abrir-caja            -> AbrirCajaDto (USD + Bs + cuenta 1.1.1.*)
//   GET  /Ventas/reporte-diario        -> ReporteCajaDTO (corte de turno)
//   GET  /Ventas/reporte-z             -> ReporteCajaDTO (corte del día, Art. 10 LIVA)
//   POST /Ventas/movimiento-caja       -> alta de ingreso/egreso de caja chica
//   GET  /Ventas/movimientos-caja      -> listado del turno
//   POST /Ventas/consultar-cuadre-caja -> arqueo físico vs. teórico (incl. PUNTO_VENTA/ZELLE)
//   POST /Ventas/cerrar-caja           -> cierre definitivo + cuenta 1.1.1.*
// =============================================================================

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const round2 = (v) => Math.round(num(v) * 100) / 100;
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

const C = {
  bg: '#0b1220', panel: '#1e293b', panel2: '#0f172a', border: '#334155',
  text: '#e2e8f0', mute: '#94a3b8', dim: '#64748b',
  azul: '#60a5fa', verde: '#34d399', ambar: '#fbbf24', rojo: '#f87171', morado: '#a78bfa'
};

const inputEstilo = {
  background: C.panel2, color: C.text, border: '1px solid ' + C.border,
  borderRadius: '6px', padding: '7px 10px', fontSize: '0.85rem', outline: 'none', boxSizing: 'border-box'
};

const bEstilo = (bg) => ({
  background: bg, color: '#0b1220', border: 'none', borderRadius: '6px',
  padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem'
});

// Categorías físicas que el backend arquea (POST /Ventas/consultar-cuadre-caja).
// Nota: Facturación Clínica emite PUNTO_VENTA y ZELLE; el backend hoy los
// consolida en BDV/Bancamiga hasta exponer el desglose por método de la clínica.
const CAMPOS_ARQUEO = [
  { campo: 'efectivoUSD', label: 'Efectivo USD ($)' },
  { campo: 'efectivoVES', label: 'Efectivo Bolívares (Bs)' },
  { campo: 'pagoMovil', label: 'Pago Móvil (Bs)' },
  { campo: 'puntoBDV', label: 'Punto de Venta BDV (Bs)' },
  { campo: 'puntoBancamiga', label: 'Punto Bancamiga (Bs)' },
  { campo: 'puntoVenta', label: 'Punto de Venta Clínica (Bs)' },
  { campo: 'zelle', label: 'Zelle (Bs)' },
  { campo: 'metal', label: 'Otros / Metal ($)' }
];

const PESTANAS = [
  { id: 'apertura', label: '🔑 Apertura' },
  { id: 'movimientos', label: '💸 Caja Chica' },
  { id: 'reporte', label: '📊 Reporte X (Turno)' },
  { id: 'reportez', label: '🗓️ Reporte Z (Día)' },
  { id: 'arqueo', label: '🔒 Arqueo y Cierre' }
];

export default function ControlCaja({ abierto, onClose, onEstadoCajaChange }) {
  const { tasa, API_URL, empresaActiva, user } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);
  const token = localStorage.getItem('token') || sessionStorage.getItem('token');
  const headers = () => ({ 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + token });

  const [cajaAbierta, setCajaAbierta] = useState(false);
  const [pestana, setPestana] = useState('apertura');
  const [cargando, setCargando] = useState(false);

  // Apertura
  const [fondoUSD, setFondoUSD] = useState('');
  const [fondoVES, setFondoVES] = useState('');
  const [cuentaAperturaId, setCuentaAperturaId] = useState('');

  // Reporte X
  const [reporte, setReporte] = useState(null);

  // Arqueo / cierre
  const [cuentasCaja, setCuentasCaja] = useState([]);
  const [declarado, setDeclarado] = useState({ efectivoUSD: '', efectivoVES: '', pagoMovil: '', puntoBDV: '', puntoBancamiga: '', puntoVenta: '', zelle: '', metal: '' });
  const [cuentaCierreId, setCuentaCierreId] = useState('');
  const [observaciones, setObservaciones] = useState('');
  const [resultadoCuadre, setResultadoCuadre] = useState(null);
  const [cerrado, setCerrado] = useState(false);

  // Reporte Z (diario) y movimientos de caja chica
  const [reporteZ, setReporteZ] = useState(null);
  const [movimientos, setMovimientos] = useState([]);
  const [nuevoMov, setNuevoMov] = useState({ tipo: 'EGRESO', montoUSD: '', montoVES: '', concepto: '' });

  const cargarDatos = async () => {
    try {
      const [estadoRes, reporteRes, reporteZRes, movsRes, ctasRes] = await Promise.all([
        fetch(API_URL + '/Ventas/estado-caja', { headers: headers() }),
        fetch(API_URL + '/Ventas/reporte-diario', { headers: headers() }),
        fetch(API_URL + '/Ventas/reporte-z', { headers: headers() }),
        fetch(API_URL + '/Ventas/movimientos-caja', { headers: headers() }),
        fetch(API_URL + '/contabilidad/cuentas?empresaId=' + empresaId, { headers: headers() })
      ]);
      setCajaAbierta(estadoRes.ok ? Boolean(await estadoRes.json()) : false);
      if (reporteRes.ok) {
        const d = await reporteRes.json();
        setReporte(Array.isArray(d) ? d[0] : d);
      }
      if (reporteZRes.ok) {
        const d = await reporteZRes.json();
        setReporteZ(Array.isArray(d) ? d[0] : d);
      }
      if (movsRes.ok) {
        const d = await movsRes.json();
        setMovimientos(Array.isArray(d) ? d : (d?.$values || []));
      }
      if (ctasRes.ok) {
        const d = await ctasRes.json();
        const lista = Array.isArray(d) ? d : (d?.$values || []);
        setCuentasCaja(lista.filter((c) => String(c.codigoCuenta || '').startsWith('1.1.1')));
      }
    } catch (e) {
      console.error('Error cargando control de caja', e);
    }
  };

  useEffect(() => {
    if (!abierto) return;
    setCerrado(false);
    setResultadoCuadre(null);
    setObservaciones('');
    setDeclarado({ efectivoUSD: '', efectivoVES: '', pagoMovil: '', puntoBDV: '', puntoBancamiga: '', puntoVenta: '', zelle: '', metal: '' });
    cargarDatos();
  }, [abierto]);

  const abrirCaja = async () => {
    const fondoUSDn = num(fondoUSD);
    const fondoVESn = num(fondoVES);
    if (fondoUSDn <= 0 && fondoVESn <= 0) { alert('Indique un fondo inicial mayor a 0 (USD y/o Bs).'); return; }
    setCargando(true);
    try {
      const payload = {
        montoInicialUSD: fondoUSDn,
        montoInicialVES: fondoVESn,
        cuentaContableId: cuentaAperturaId ? Number(cuentaAperturaId) : null
      };
      const r = await fetch(API_URL + '/Ventas/abrir-caja', { method: 'POST', headers: headers(), body: JSON.stringify(payload) });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      setCajaAbierta(true);
      if (onEstadoCajaChange) onEstadoCajaChange(true);
      setFondoUSD(''); setFondoVES(''); setCuentaAperturaId('');
      setPestana('reporte');
      alert('Turno de caja abierto correctamente.');
      cargarDatos();
    } catch { alert('Error de conexión al abrir la caja.'); }
    finally { setCargando(false); }
  };

  const verificarCuadre = async () => {
    setCargando(true);
    try {
      const payload = {
        usuario: user?.username || '',
        efectivoUSDDeclarado: num(declarado.efectivoUSD),
        efectivoVESDeclarado: num(declarado.efectivoVES),
        pagoMovilDeclarado: num(declarado.pagoMovil),
        bdvDeclarado: num(declarado.puntoBDV),
        bancamigaDeclarado: num(declarado.puntoBancamiga),
        puntoVentaDeclarado: num(declarado.puntoVenta),
        zelleDeclarado: num(declarado.zelle),
        metalDeclarado: num(declarado.metal),
        cuentaContableId: cuentaCierreId ? Number(cuentaCierreId) : null,
        observaciones: observaciones
      };
      const r = await fetch(API_URL + '/Ventas/consultar-cuadre-caja', { method: 'POST', headers: headers(), body: JSON.stringify(payload) });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      setResultadoCuadre(await r.json());
    } catch { alert('Error de conexión al verificar el cuadre.'); }
    finally { setCargando(false); }
  };

  const cerrarCaja = async () => {
    if (!window.confirm('¿Cerrar el turno definitivamente? Se registrará el cuadre actual.')) return;
    setCargando(true);
    try {
      const payload = {
        usuario: user?.username || '',
        efectivoUSDDeclarado: num(declarado.efectivoUSD),
        pagoMovilDeclarado: num(declarado.pagoMovil),
        observaciones: observaciones || 'Cierre de turno — Facturación Clínica',
        cuentaContableId: cuentaCierreId ? Number(cuentaCierreId) : null
      };
      const r = await fetch(API_URL + '/Ventas/cerrar-caja', { method: 'POST', headers: headers(), body: JSON.stringify(payload) });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      setCajaAbierta(false);
      setCerrado(true);
      if (onEstadoCajaChange) onEstadoCajaChange(false);
      alert('Caja cerrada exitosamente.');
    } catch { alert('Error de conexión al cerrar la caja.'); }
    finally { setCargando(false); }
  };

  const registrarMovimiento = async () => {
    const montoUSD = num(nuevoMov.montoUSD);
    const montoVES = num(nuevoMov.montoVES);
    if (montoUSD <= 0 && montoVES <= 0) { alert('Indique el monto del movimiento (USD y/o Bs).'); return; }
    if (!nuevoMov.concepto.trim()) { alert('Indique el concepto del movimiento.'); return; }
    setCargando(true);
    try {
      const r = await fetch(API_URL + '/Ventas/movimiento-caja', {
        method: 'POST', headers: headers(),
        body: JSON.stringify({ tipo: nuevoMov.tipo, montoUSD, montoVES, concepto: nuevoMov.concepto.trim() })
      });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      setNuevoMov({ tipo: 'EGRESO', montoUSD: '', montoVES: '', concepto: '' });
      cargarDatos();
    } catch { alert('Error de conexión al registrar el movimiento.'); }
    finally { setCargando(false); }
  };

  if (!abierto) return null;

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 250 }}>
      <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '18px', width: '680px', maxWidth: '94vw', maxHeight: '90vh', overflowY: 'auto', color: C.text }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px' }}>
          <h3 style={{ margin: 0, color: C.azul, fontSize: '1rem' }}>🏦 Control de Caja</h3>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
            <span style={{ fontSize: '0.75rem', fontWeight: 'bold', color: cajaAbierta ? C.verde : C.rojo }}>
              {cajaAbierta ? '🔓 Turno abierto' : '🔒 Turno cerrado'}
            </span>
            <button onClick={onClose} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '5px 10px', cursor: 'pointer' }}>Cerrar</button>
          </div>
        </div>

        <div style={{ display: 'flex', gap: '6px', marginBottom: '12px', flexWrap: 'wrap' }}>
          {PESTANAS.map((t) => (
            <button key={t.id} onClick={() => setPestana(t.id)}
              style={{ background: pestana === t.id ? C.verde : C.panel2, color: pestana === t.id ? '#0b1220' : C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '6px 10px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.78rem' }}>
              {t.label}
            </button>
          ))}
        </div>

        {pestana === 'apertura' && (
          <div>
            {cajaAbierta ? (
              <div style={{ padding: '20px', textAlign: 'center', color: C.verde }}>🔓 El turno ya está abierto para <b>{user?.username}</b>.</div>
            ) : (
              <div style={{ display: 'grid', gap: '10px' }}>
                <div>
                  <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Fondo inicial USD ($)</label>
                  <input type="number" step="0.01" min="0" value={fondoUSD} onChange={(e) => setFondoUSD(e.target.value)} style={{ ...inputEstilo, width: '100%' }} placeholder="0.00" />
                </div>
                <div>
                  <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Fondo inicial Bolívares (Bs)</label>
                  <input type="number" step="0.01" min="0" value={fondoVES} onChange={(e) => setFondoVES(e.target.value)} style={{ ...inputEstilo, width: '100%' }} placeholder="0.00" />
                </div>
                <div>
                  <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Cuenta Caja/Banco (1.1.1.*)</label>
                  <select value={cuentaAperturaId} onChange={(e) => setCuentaAperturaId(e.target.value)} style={{ ...inputEstilo, width: '100%' }}>
                    <option value="">— Caja por defecto —</option>
                    {cuentasCaja.map((c) => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                  </select>
                  <div style={{ fontSize: '0.68rem', color: C.dim, marginTop: '4px' }}>
                    El fondo en USD y Bs se guarda por separado; la cuenta 1.1.1.* queda registrada también en la apertura.
                  </div>
                </div>
                <button onClick={abrirCaja} disabled={cargando} style={{ ...bEstilo(C.verde), width: '100%' }}>
                  {cargando ? 'ABRIENDO…' : '🔑 INICIAR OPERACIONES'}
                </button>
              </div>
            )}
          </div>
        )}
        {pestana === 'movimientos' && (
          <div>
            <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.azul, marginBottom: '8px' }}>Movimientos de caja chica del turno</div>
            {movimientos.length === 0 ? (
              <div style={{ fontSize: '0.75rem', color: C.dim, marginBottom: '10px' }}>Sin movimientos registrados.</div>
            ) : (
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem', marginBottom: '10px' }}>
                <thead>
                  <tr style={{ color: C.mute, textAlign: 'left' }}>
                    <th style={{ padding: '4px' }}>Tipo</th>
                    <th style={{ padding: '4px' }}>Concepto</th>
                    <th style={{ padding: '4px', textAlign: 'right' }}>USD</th>
                    <th style={{ padding: '4px', textAlign: 'right' }}>Bs</th>
                  </tr>
                </thead>
                <tbody>
                  {movimientos.map((m) => (
                    <tr key={m.id} style={{ borderTop: '1px solid ' + C.border }}>
                      <td style={{ padding: '4px', color: m.tipo === 'INGRESO' ? C.verde : C.rojo }}>{m.tipo}</td>
                      <td style={{ padding: '4px' }}>{m.concepto || ''}</td>
                      <td style={{ padding: '4px', textAlign: 'right' }}>${fmt2(m.montoUSD)}</td>
                      <td style={{ padding: '4px', textAlign: 'right' }}>{fmtBs(m.montoVES)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}

            <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'grid', gap: '8px' }}>
              <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
                <select value={nuevoMov.tipo} onChange={(e) => setNuevoMov((p) => ({ ...p, tipo: e.target.value }))} style={{ ...inputEstilo, width: '130px' }}>
                  <option value="EGRESO">Egreso</option>
                  <option value="INGRESO">Ingreso</option>
                </select>
                <input type="number" step="0.01" min="0" value={nuevoMov.montoUSD} onChange={(e) => setNuevoMov((p) => ({ ...p, montoUSD: e.target.value }))} style={{ ...inputEstilo, width: '110px' }} placeholder="USD" />
                <input type="number" step="0.01" min="0" value={nuevoMov.montoVES} onChange={(e) => setNuevoMov((p) => ({ ...p, montoVES: e.target.value }))} style={{ ...inputEstilo, width: '110px' }} placeholder="Bs" />
              </div>
              <input value={nuevoMov.concepto} onChange={(e) => setNuevoMov((p) => ({ ...p, concepto: e.target.value }))} style={{ ...inputEstilo, width: '100%' }} placeholder="Concepto (ej: compra de insumos de limpieza)" />
              <button onClick={registrarMovimiento} disabled={cargando} style={{ ...bEstilo(C.verde), width: '100%' }}>
                {cargando ? 'GUARDANDO…' : '➕ Registrar movimiento'}
              </button>
            </div>
          </div>
        )}
        {pestana === 'reporte' && (
          <div>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
              <span style={{ fontSize: '0.78rem', color: C.mute }}>Corte desde la apertura del turno · tasa {fmtBs(num(tasa))} Bs/$</span>
              <button onClick={cargarDatos} style={bEstilo(C.azul)}>🔄 Refrescar</button>
            </div>
            <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))', gap: '8px', marginBottom: '10px' }}>
              <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido USD</div><div style={{ fontWeight: 'bold' }}>${fmt2(reporte?.totalVendidoUSD)}</div></div>
              <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido Bs</div><div style={{ fontWeight: 'bold' }}>{fmtBs(reporte?.totalVendidoVES)}</div></div>
              <div><div style={{ fontSize: '0.68rem', color: C.mute }}>IVA USD</div><div style={{ fontWeight: 'bold' }}>${fmt2(reporte?.totalIVAUSD)}</div></div>
              <div><div style={{ fontSize: '0.68rem', color: C.mute }}>N° de ventas</div><div style={{ fontWeight: 'bold' }}>{num(reporte?.cantidadVentas)}</div></div>
            </div>

            <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.azul, marginBottom: '6px' }}>Cuadre por método de pago</div>
            {Array.isArray(reporte?.desgloseMetodos) && reporte.desgloseMetodos.length > 0 ? (
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem' }}>
                <thead>
                  <tr style={{ color: C.mute, textAlign: 'left' }}>
                    <th style={{ padding: '4px' }}>Método</th>
                    <th style={{ padding: '4px', textAlign: 'right' }}>USD</th>
                    <th style={{ padding: '4px', textAlign: 'right' }}>Bs</th>
                  </tr>
                </thead>
                <tbody>
                  {reporte.desgloseMetodos.map((m, i) => (
                    <tr key={i} style={{ borderTop: '1px solid ' + C.border }}>
                      <td style={{ padding: '4px' }}>{m.metodo}</td>
                      <td style={{ padding: '4px', textAlign: 'right' }}>${fmt2(m.montoUSD)}</td>
                      <td style={{ padding: '4px', textAlign: 'right' }}>{fmtBs(m.montoVES)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ) : (
              <div style={{ fontSize: '0.75rem', color: C.dim }}>Sin desglose por método en el turno.</div>
            )}

            {Array.isArray(reporte?.topProductos) && reporte.topProductos.length > 0 && (
              <>
                <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.azul, margin: '10px 0 6px' }}>Top productos</div>
                {reporte.topProductos.map((p, i) => (
                  <div key={i} style={{ display: 'flex', justifyContent: 'space-between', padding: '3px 0', borderBottom: '1px solid ' + C.border, fontSize: '0.78rem' }}>
                    <span>{p.descripcion}</span>
                    <span style={{ color: C.mute }}>{num(p.cantidadVendida)} und · <b>${fmt2(p.totalRecaudadoUSD)}</b></span>
                  </div>
                ))}
              </>
            )}

            <div style={{ fontSize: '0.68rem', color: C.dim, marginTop: '10px', lineHeight: '1.4' }}>
              Pendiente de backend: reporte Z (corte diario), egresos de caja chica y separación de ingresos propios vs. honorarios médicos de terceros (Art. 10 LIVA).
            </div>
          </div>
        )}
        {pestana === 'reportez' && (
          <div>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
              <span style={{ fontSize: '0.78rem', color: C.mute }}>Corte Z del día · {reporteZ?.fecha ? new Date(reporteZ.fecha).toLocaleDateString('es-VE') : ''}</span>
              <button onClick={cargarDatos} style={bEstilo(C.azul)}>🔄 Refrescar</button>
            </div>
            <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '8px', marginBottom: '10px' }}>
              <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido USD</div><div style={{ fontWeight: 'bold' }}>${fmt2(reporteZ?.totalVendidoUSD)}</div></div>
              <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido Bs</div><div style={{ fontWeight: 'bold' }}>{fmtBs(reporteZ?.totalVendidoVES)}</div></div>
              <div><div style={{ fontSize: '0.68rem', color: C.mute }}>N° de ventas</div><div style={{ fontWeight: 'bold' }}>{num(reporteZ?.cantidadVentas)}</div></div>
            </div>

            <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.azul, marginBottom: '6px' }}>Separación Art. 10 LIVA</div>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem', marginBottom: '10px' }}>
              <thead>
                <tr style={{ color: C.mute, textAlign: 'left' }}>
                  <th style={{ padding: '4px' }}>Concepto</th>
                  <th style={{ padding: '4px', textAlign: 'right' }}>USD</th>
                  <th style={{ padding: '4px', textAlign: 'right' }}>Bs</th>
                </tr>
              </thead>
              <tbody>
                <tr style={{ borderTop: '1px solid ' + C.border }}>
                  <td style={{ padding: '4px' }}>Ingresos propios</td>
                  <td style={{ padding: '4px', textAlign: 'right' }}>${fmt2(reporteZ?.ingresosPropiosUSD)}</td>
                  <td style={{ padding: '4px', textAlign: 'right' }}>{fmtBs(reporteZ?.ingresosPropiosVES)}</td>
                </tr>
                <tr style={{ borderTop: '1px solid ' + C.border }}>
                  <td style={{ padding: '4px', color: C.morado }}>Honorarios de terceros</td>
                  <td style={{ padding: '4px', textAlign: 'right', color: C.morado }}>${fmt2(reporteZ?.honorariosTercerosUSD)}</td>
                  <td style={{ padding: '4px', textAlign: 'right', color: C.morado }}>{fmtBs(reporteZ?.honorariosTercerosVES)}</td>
                </tr>
              </tbody>
            </table>
          </div>
        )}
        {pestana === 'arqueo' && (
          <div>
            {cerrado ? (
              <div style={{ padding: '24px', textAlign: 'center' }}>
                <div style={{ fontSize: '2rem' }}>✅</div>
                <h3 style={{ color: C.verde, margin: '8px 0' }}>Cierre exitoso</h3>
                <p style={{ color: C.mute }}>El turno ha sido cerrado y registrado.</p>
                <button onClick={onClose} style={bEstilo(C.azul)}>Volver</button>
              </div>
            ) : (
              <>
                <div style={{ display: 'grid', gap: '8px', marginBottom: '10px' }}>
                  {CAMPOS_ARQUEO.map((c) => (
                    <div key={c.campo} style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                      <label style={{ flex: 1, fontSize: '0.75rem', color: C.mute }}>{c.label}</label>
                      <input type="number" step="0.01" min="0" value={declarado[c.campo]} onChange={(e) => setDeclarado((p) => ({ ...p, [c.campo]: e.target.value }))} style={{ ...inputEstilo, width: '150px' }} placeholder="0.00" />
                    </div>
                  ))}
                </div>

                <div style={{ marginBottom: '10px' }}>
                  <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Cuenta Caja/Banco (1.1.1.*) para el cierre</label>
                  <select value={cuentaCierreId} onChange={(e) => setCuentaCierreId(e.target.value)} style={{ ...inputEstilo, width: '100%' }}>
                    <option value="">— Caja por defecto —</option>
                    {cuentasCaja.map((c) => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                  </select>
                </div>

                {resultadoCuadre ? (
                  <div style={{ background: C.panel2, border: '1px solid ' + (String(resultadoCuadre.estado).toLowerCase() === 'cuadrado' ? C.verde : C.rojo), borderRadius: '8px', padding: '10px', marginBottom: '10px' }}>
                    <div style={{ fontWeight: 'bold', color: String(resultadoCuadre.estado).toLowerCase() === 'cuadrado' ? C.verde : C.rojo, marginBottom: '6px' }}>
                      {String(resultadoCuadre.estado).toUpperCase()}
                    </div>
                    <div style={{ display: 'grid', gridTemplateColumns: '1fr auto', gap: '3px', fontSize: '0.75rem' }}>
                      <span>Dif. USD:</span><span>{fmt2(resultadoCuadre.diferenciaUSD)} $</span>
                      <span>Dif. Bs:</span><span>{fmt2(resultadoCuadre.diferenciaVES)} Bs</span>
                      <span>Dif. Pago Móvil:</span><span>{fmt2(resultadoCuadre.diferenciaPM)} Bs</span>
                      <span>Dif. BDV:</span><span>{fmt2(resultadoCuadre.diferenciaBDV)} Bs</span>
                      <span>Dif. Bancamiga:</span><span>{fmt2(resultadoCuadre.diferenciaBancamiga)} Bs</span>
                      <span>Dif. Punto Venta:</span><span>{fmt2(resultadoCuadre.diferenciaPuntoVenta)} Bs</span>
                      <span>Dif. Zelle:</span><span>{fmt2(resultadoCuadre.diferenciaZelle)} Bs</span>
                      <span>Dif. Otros:</span><span>{fmt2(resultadoCuadre.diferenciaMetal)} $</span>
                    </div>
                    <div style={{ fontSize: '0.72rem', color: C.mute, marginTop: '6px' }}>{resultadoCuadre.mensaje}</div>
                  </div>
                ) : (
                  <button onClick={verificarCuadre} disabled={cargando} style={{ ...bEstilo(C.azul), width: '100%', marginBottom: '10px' }}>
                    {cargando ? 'VERIFICANDO…' : '📊 VERIFICAR CUADRE'}
                  </button>
                )}

                <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Observaciones</label>
                <textarea value={observaciones} onChange={(e) => setObservaciones(e.target.value)} style={{ ...inputEstilo, width: '100%', minHeight: '56px' }} placeholder="Billetes rotos, sobrantes, etc." />

                {resultadoCuadre && (
                  <button onClick={cerrarCaja} disabled={cargando} style={{ ...bEstilo(C.rojo), width: '100%', marginTop: '10px' }}>
                    {cargando ? 'CERRANDO…' : '🔒 FINALIZAR Y CERRAR TURNO'}
                  </button>
                )}
              </>
            )}
          </div>
        )}
      </div>
    </div>
  );
}