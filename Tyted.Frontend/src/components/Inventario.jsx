import React, { useState, useEffect, useContext, useCallback } from 'react';
import { ConfigContext, normalizarRol } from '../Context/ConfigContext';

const ROLES_AJUSTE = ['adminempresa', 'almacencompras', 'administradorsistema', 'superadmin', 'administrador', 'comprador', 'almacen'];

const fmt = (v, dec = 2) => Number(v ?? 0).toLocaleString('es-VE', {
  minimumFractionDigits: dec,
  maximumFractionDigits: dec
});

const cardStyle = {
  background: '#1e293b',
  border: '1px solid #334155',
  borderRadius: '12px',
  padding: '16px 20px',
  marginBottom: '18px'
};

const inputStyle = {
  background: '#0f172a',
  color: '#f8fafc',
  border: '1px solid #475569',
  borderRadius: '8px',
  padding: '9px 12px',
  fontSize: '0.86rem',
  width: '100%',
  boxSizing: 'border-box'
};

const thStyle = {
  padding: '10px 10px',
  textAlign: 'left',
  fontWeight: 'bold',
  color: '#93c5fd',
  whiteSpace: 'nowrap',
  borderBottom: '1px solid #334155'
};

const tdStyle = {
  padding: '9px 10px',
  borderTop: '1px solid #1f2937',
  verticalAlign: 'middle',
  color: '#e2e8f0'
};

const Inventario = () => {
  const { API_URL, tasa, empresaActiva, rolEnEmpresaActiva, user } = useContext(ConfigContext);

  const empresaId = Number(empresaActiva?.id ?? 0);
  const tasaCambio = Number(tasa) || 0;
  const perfilEmpresa = String(empresaActiva?.tipoPerfil || 'CONTABLE').toUpperCase();
  const rolUsuario = normalizarRol(rolEnEmpresaActiva || user?.rol).toLowerCase();
  const puedeAjustar = ROLES_AJUSTE.includes(rolUsuario);

  const getAuthHeaders = useCallback(() => ({
    'Content-Type': 'application/json',
    'Authorization': `Bearer ${localStorage.getItem('token')}`
  }), []);

  const [productos, setProductos] = useState([]);
  const [categorias, setCategorias] = useState([]);
  const [lotes, setLotes] = useState([]);
  const [movimientos, setMovimientos] = useState([]);
  const [productoSeleccionado, setProductoSeleccionado] = useState(null);
  const [loading, setLoading] = useState(true);

  const [vista, setVista] = useState('stock'); // 'stock' | 'lotes' | 'toma'
  const [busqueda, setBusqueda] = useState('');
  const [filtroCategoria, setFiltroCategoria] = useState('');
  const [soloCriticos, setSoloCriticos] = useState(false);

  const [mostrarModalAjuste, setMostrarModalAjuste] = useState(false);
  const [unidadesProducto, setUnidadesProducto] = useState([]);
  const [guardandoAjuste, setGuardandoAjuste] = useState(false);
  const [formAjuste, setFormAjuste] = useState({
    cantidad: '',
    idUnidad: '',
    tipo: 'Entrada',
    concepto: ''
  });

  const [inventarioMasivo, setInventarioMasivo] = useState({});
  const [guardandoMasivo, setGuardandoMasivo] = useState(false);

  const cargarLotes = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      const res = await fetch(`${API_URL}/Inventario/lotes?empresaId=${empresaId}`, { headers: getAuthHeaders() });
      if (res.ok) {
        const data = await res.json();
        setLotes(Array.isArray(data) ? data : (data?.$values || []));
      }
    } catch (e) {
      console.error('Error cargando lotes:', e);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  const cargarInventario = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      setLoading(true);
      const [resProd, resCat] = await Promise.all([
        fetch(`${API_URL}/Productos?empresaId=${empresaId}&soloInventariables=true`, { headers: getAuthHeaders() }),
        fetch(`${API_URL}/Categorias?empresaId=${empresaId}`, { headers: getAuthHeaders() })
      ]);

      if (resProd.status === 401) {
        alert('Sesión expirada. Por favor inicie sesión nuevamente.');
        return;
      }
      if (resProd.ok) {
        const data = await resProd.json();
        setProductos(Array.isArray(data) ? data : (data?.$values || []));
      }
      if (resCat.ok) {
        const dataCat = await resCat.json();
        setCategorias(Array.isArray(dataCat) ? dataCat : (dataCat?.$values || []));
      }
    } catch (error) {
      console.error('Error al cargar inventario:', error);
    } finally {
      setLoading(false);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  useEffect(() => {
    setProductoSeleccionado(null);
    setMovimientos([]);
    setInventarioMasivo({});
    if (empresaId > 0) {
      cargarInventario();
      cargarLotes();
    }
  }, [empresaId, cargarInventario, cargarLotes]);

  const verKardex = async (producto) => {
    setProductoSeleccionado(producto);
    setMovimientos([]);
    try {
      const res = await fetch(
        `${API_URL}/Inventario/movimientos/${encodeURIComponent(producto.codigoProd)}?empresaId=${empresaId}`,
        { headers: getAuthHeaders() }
      );
      if (res.ok) {
        const data = await res.json();
        setMovimientos(Array.isArray(data) ? data : (data?.$values || []));
      }
    } catch (error) {
      console.error('Error al cargar movimientos:', error);
    }
  };

  const abrirAjuste = (producto) => {
    if (!puedeAjustar) return;
    const unidades = producto.unidadesDeVenta?.$values || producto.unidadesDeVenta || [];
    if (unidades.length === 0) {
      alert('⚠️ Este producto no tiene unidades de venta configuradas.');
      return;
    }
    setProductoSeleccionado(producto);
    setUnidadesProducto(unidades);
    setFormAjuste({
      cantidad: '',
      idUnidad: unidades[0].idProductoUnidad,
      tipo: 'Entrada',
      concepto: ''
    });
    setMostrarModalAjuste(true);
  };

  const enviarAjuste = async () => {
    if (!puedeAjustar) return;
    if (!(Number(formAjuste.cantidad) > 0) || !formAjuste.idUnidad) {
      alert('⚠️ Ingrese una cantidad mayor a cero y seleccione una unidad.');
      return;
    }

    const payload = {
      codigoProd: productoSeleccionado.codigoProd,
      idUnidadMedida: parseInt(formAjuste.idUnidad, 10),
      cantidad: parseFloat(formAjuste.cantidad),
      tipoMovimiento: formAjuste.tipo,
      concepto: formAjuste.concepto.trim() || 'Ajuste Manual'
    };

    try {
      setGuardandoAjuste(true);
      const res = await fetch(`${API_URL}/Inventario/ajuste?empresaId=${empresaId}`, {
        method: 'POST',
        headers: getAuthHeaders(),
        body: JSON.stringify(payload)
      });

      if (res.ok) {
        alert('✅ Ajuste realizado con éxito.');
        setMostrarModalAjuste(false);
        await Promise.all([cargarInventario(), cargarLotes()]);
        if (productoSeleccionado) await verKardex(productoSeleccionado);
      } else {
        const txt = await res.text();
        let data = {};
        try { data = txt ? JSON.parse(txt) : {}; } catch { data = { message: txt }; }
        alert(`❌ ${data.message || 'No se pudo procesar el ajuste.'}`);
      }
    } catch (error) {
      console.error('Error de red:', error);
      alert('❌ Error de conexión con el servidor.');
    } finally {
      setGuardandoAjuste(false);
    }
  };

  const enviarAjusteMasivo = async () => {
    if (!puedeAjustar) return;
    const codigosConCambios = Object.keys(inventarioMasivo).filter(
      (cod) => inventarioMasivo[cod] !== '' && !Number.isNaN(Number(inventarioMasivo[cod]))
    );
    if (codigosConCambios.length === 0) {
      alert('⚠️ No ha ingresado ningún conteo físico.');
      return;
    }
    if (!window.confirm(`¿Procesar ajustes de toma física para ${codigosConCambios.length} ítem(s)?`)) return;

    const payload = [];
    for (const codigo of codigosConCambios) {
      const conteoFisico = Number(inventarioMasivo[codigo]);
      const producto = productos.find((p) => p.codigoProd === codigo);
      if (!producto) continue;

      const diferencia = conteoFisico - Number(producto.stockActual || 0);
      if (Math.abs(diferencia) <= 0.0001) continue;

      const unidades = producto.unidadesDeVenta?.$values || producto.unidadesDeVenta || [];
      const unidadBase = unidades.find((u) => Number(u.cantidadEquivalente) === 1) || unidades[0];
      if (!unidadBase) continue;

      payload.push({
        codigoProd: codigo,
        idUnidadMedida: unidadBase.idProductoUnidad,
        cantidad: Math.abs(diferencia),
        tipoMovimiento: diferencia > 0 ? 'Entrada' : 'Salida',
        concepto: 'Toma de Inventario Masiva'
      });
    }

    if (payload.length === 0) {
      alert('ℹ️ Los conteos ingresados coinciden con el sistema. No hay diferencias que ajustar.');
      return;
    }

    try {
      setGuardandoMasivo(true);
      const res = await fetch(`${API_URL}/Inventario/ajuste-masivo?empresaId=${empresaId}`, {
        method: 'POST',
        headers: getAuthHeaders(),
        body: JSON.stringify(payload)
      });

      if (res.ok) {
        alert('✅ Toma física procesada e inventario actualizado.');
        setInventarioMasivo({});
        setVista('stock');
        await Promise.all([cargarInventario(), cargarLotes()]);
      } else {
        const txt = await res.text();
        alert(`❌ Error al guardar: ${txt}`);
      }
    } catch {
      alert('❌ Error de conexión con el servidor.');
    } finally {
      setGuardandoMasivo(false);
    }
  };

  if (perfilEmpresa === 'CONTABLE') {
    return (
      <div style={{ padding: '24px', color: '#e2e8f0' }}>
        <div style={{ ...cardStyle, border: '1px solid #f59e0b' }}>
          <h3 style={{ margin: '0 0 6px 0', color: '#fbbf24' }}>📦 Inventario y Kardex</h3>
          <p style={{ margin: 0, color: '#cbd5e1', fontSize: '0.9rem' }}>
            Este módulo de existencias físicas y lotes FEFO aplica al perfil operativo <b>ERP Clínica</b>. Las empresas con perfil <b>CONTABLE</b> operan sin control de stock ni kardex desde los Libros Fiscales.
          </p>
        </div>
      </div>
    );
  }

  // KPIs financieros y alertas operativas
  const valorTotalUSD = productos.reduce(
    (sum, p) => sum + (Math.max(0, Number(p.stockActual || 0)) * Number(p.costoUnitarioBase || 0)),
    0
  );
  const valorTotalBs = valorTotalUSD * tasaCambio;
  const itemsCriticos = productos.filter((p) => Number(p.stockActual || 0) <= Number(p.stockMinimo || 0)).length;
  const lotesAlerta = lotes.filter((l) => {
    if (!l.fechaVencimiento) return false;
    const dias = Math.ceil((new Date(l.fechaVencimiento) - new Date()) / 86400000);
    return dias <= 60;
  }).length;

  const termino = busqueda.trim().toLowerCase();
  const productosFiltrados = productos.filter((p) => {
    const coincideTexto = !termino
      || String(p.descripcion || '').toLowerCase().includes(termino)
      || String(p.codigoProd || '').toLowerCase().includes(termino)
      || String(p.codigoBarras || '').toLowerCase().includes(termino);
    const coincideCategoria = !filtroCategoria || String(p.idCategoria) === String(filtroCategoria);
    const esCritico = Number(p.stockActual || 0) <= Number(p.stockMinimo || 0);
    const coincideCritico = !soloCriticos || esCritico;
    return coincideTexto && coincideCategoria && coincideCritico;
  });

  const lotesFiltrados = lotes.filter((l) =>
    !termino
    || String(l.descripcion || '').toLowerCase().includes(termino)
    || String(l.codigoProd || '').toLowerCase().includes(termino)
    || String(l.numeroLote || '').toLowerCase().includes(termino)
  );

  const esModoMasivo = vista === 'toma' && puedeAjustar;

  return (
    <div style={{ padding: '24px', color: '#e2e8f0', minHeight: '80vh' }}>
      {/* Cabecera */}
      <div style={{ ...cardStyle, display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px' }}>
        <div>
          <h2 style={{ margin: '0 0 4px 0', color: '#38bdf8', fontSize: '1.25rem' }}>
            📦 Inventario Valorizado, Kardex y Lotes FEFO
          </h2>
          <span style={{ color: '#94a3b8', fontSize: '0.84rem' }}>
            🏢 <b style={{ color: '#60a5fa' }}>{empresaActiva?.razonSocial || empresaActiva?.nombre || '—'}</b>
            {' · '}Tasa BCV: <b style={{ color: '#fbbf24' }}>{tasaCambio > 0 ? `${fmt(tasaCambio)} Bs./$` : 'Sin tasa'}</b>
            {!puedeAjustar && <b style={{ color: '#fbbf24' }}> · Vista Financiera / Auditoría (solo lectura)</b>}
          </span>
        </div>
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
          <button
            type="button"
            onClick={() => setVista('stock')}
            style={{
              background: vista === 'stock' ? '#2563eb' : '#334155',
              color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
            }}
          >
            📊 Stock y Valorización
          </button>
          <button
            type="button"
            onClick={() => { setVista('lotes'); cargarLotes(); }}
            style={{
              background: vista === 'lotes' ? '#7c3aed' : '#334155',
              color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
            }}
          >
            💊 Lotes FEFO ({lotes.length})
          </button>
          {puedeAjustar && (
            <button
              type="button"
              onClick={() => { setProductoSeleccionado(null); setVista(vista === 'toma' ? 'stock' : 'toma'); }}
              style={{
                background: vista === 'toma' ? '#d97706' : '#334155',
                color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
              }}
            >
              📝 Toma Física Masiva
            </button>
          )}
          <button
            type="button"
            onClick={() => { cargarInventario(); cargarLotes(); }}
            disabled={loading}
            style={{
              background: '#0f766e', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '9px 14px', cursor: loading ? 'wait' : 'pointer', fontWeight: 'bold'
            }}
          >
            {loading ? '⏳…' : '🔄 Refrescar'}
          </button>
        </div>
      </div>

      {/* KPIs Financieros y Operativos */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(190px, 1fr))', gap: '12px', marginBottom: '18px' }}>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Valor Inventario (USD)</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#34d399' }}>${fmt(valorTotalUSD)}</div>
          <div style={{ fontSize: '0.74rem', color: '#94a3b8' }}>
            {tasaCambio > 0 ? `≈ Bs. ${fmt(valorTotalBs)}` : 'Configure tasa para Bs.'}
          </div>
        </div>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Ítems Inventariables</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#38bdf8' }}>{productos.length}</div>
        </div>
        <div
          onClick={() => { setVista('stock'); setSoloCriticos((v) => !v); }}
          style={{
            background: soloCriticos ? '#450a0a' : '#0f172a',
            border: `1px solid ${itemsCriticos > 0 ? '#ef4444' : '#334155'}`,
            borderRadius: '10px', padding: '12px 16px', cursor: 'pointer'
          }}
          title="Clic para filtrar ítems en stock crítico"
        >
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Stock Crítico / Agotado</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: itemsCriticos > 0 ? '#f87171' : '#34d399' }}>
            {itemsCriticos}
          </div>
          <div style={{ fontSize: '0.72rem', color: '#fca5a5' }}>{soloCriticos ? 'Filtro activo (clic para quitar)' : 'Clic para filtrar'}</div>
        </div>
        <div
          onClick={() => { setVista('lotes'); cargarLotes(); }}
          style={{
            background: '#0f172a',
            border: `1px solid ${lotesAlerta > 0 ? '#f59e0b' : '#334155'}`,
            borderRadius: '10px', padding: '12px 16px', cursor: 'pointer'
          }}
        >
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Lotes por Vencer (≤ 60d) / Vencidos</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: lotesAlerta > 0 ? '#fbbf24' : '#34d399' }}>
            {lotesAlerta}
          </div>
        </div>
      </div>

      {/* Filtros */}
      <div style={{ ...cardStyle, display: 'grid', gridTemplateColumns: '2fr 1fr auto', gap: '12px', alignItems: 'center' }}>
        <input
          type="text"
          placeholder="🔍 Buscar por código, descripción, código de barras o lote..."
          value={busqueda}
          onChange={(e) => setBusqueda(e.target.value)}
          style={inputStyle}
        />
        <select
          value={filtroCategoria}
          onChange={(e) => setFiltroCategoria(e.target.value)}
          style={inputStyle}
        >
          <option value="">Todas las categorías</option>
          {categorias.map((c) => (
            <option key={c.idCategoria} value={c.idCategoria}>{c.nombre}</option>
          ))}
        </select>
        <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', fontSize: '0.84rem', whiteSpace: 'nowrap' }}>
          <input type="checkbox" checked={soloCriticos} onChange={(e) => setSoloCriticos(e.target.checked)} />
          Solo stock crítico
        </label>
      </div>

      {/* VISTA: LOTES FEFO */}
      {vista === 'lotes' ? (
        <div style={cardStyle}>
          <h3 style={{ margin: '0 0 12px 0', color: '#c4b5fd' }}>💊 Control de Lotes y Fechas de Vencimiento (FEFO)</h3>
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.86rem' }}>
              <thead>
                <tr style={{ background: '#0f172a' }}>
                  <th style={thStyle}>Código</th>
                  <th style={thStyle}>Medicamento / Insumo</th>
                  <th style={thStyle}>N° Lote</th>
                  <th style={thStyle}>Vencimiento</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Costo Unit. ($)</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Disponible (Und.)</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Valor Lote ($)</th>
                </tr>
              </thead>
              <tbody>
                {lotesFiltrados.length === 0 ? (
                  <tr>
                    <td colSpan="7" style={{ ...tdStyle, textAlign: 'center', color: '#94a3b8', padding: '24px' }}>
                      No hay lotes con stock disponible.
                    </td>
                  </tr>
                ) : lotesFiltrados.map((l) => {
                  const dias = l.fechaVencimiento ? Math.ceil((new Date(l.fechaVencimiento) - new Date()) / 86400000) : null;
                  const colorVenc = dias === null ? '#94a3b8' : dias <= 0 ? '#f87171' : dias <= 60 ? '#fbbf24' : '#34d399';
                  const valorLote = Number(l.stockDisponible || 0) * Number(l.costoUnitarioUSD || 0);
                  return (
                    <tr key={l.id}>
                      <td style={{ ...tdStyle, fontFamily: 'monospace' }}>{l.codigoProd}</td>
                      <td style={{ ...tdStyle, fontWeight: 'bold' }}>{l.descripcion}</td>
                      <td style={tdStyle}><code style={{ background: '#0f172a', padding: '2px 6px', borderRadius: '4px' }}>{l.numeroLote}</code></td>
                      <td style={{ ...tdStyle, color: colorVenc, fontWeight: 'bold' }}>
                        {l.fechaVencimiento
                          ? `${new Date(l.fechaVencimiento).toLocaleDateString('es-VE')} (${dias <= 0 ? 'VENCIDO' : `${dias} días`})`
                          : 'Sin vencimiento'}
                      </td>
                      <td style={{ ...tdStyle, textAlign: 'right' }}>${fmt(l.costoUnitarioUSD)}</td>
                      <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 'bold' }}>{fmt(l.stockDisponible)}</td>
                      <td style={{ ...tdStyle, textAlign: 'right', color: '#34d399', fontWeight: 'bold' }}>${fmt(valorLote)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      ) : (
        <div style={{ display: 'grid', gridTemplateColumns: (!esModoMasivo && productoSeleccionado) ? '1.35fr 1fr' : '1fr', gap: '18px', alignItems: 'start' }}>
          {/* TABLA PRINCIPAL DE STOCK Y VALORIZACIÓN */}
          <div style={cardStyle}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px' }}>
              <h3 style={{ margin: 0, color: esModoMasivo ? '#fbbf24' : '#93c5fd' }}>
                {esModoMasivo ? '📝 Toma Física Masiva de Inventario' : '📊 Existencias y Costos'}
              </h3>
              <span style={{ fontSize: '0.78rem', color: '#94a3b8' }}>{productosFiltrados.length} ítem(s)</span>
            </div>

            {loading ? (
              <div style={{ textAlign: 'center', padding: '32px', color: '#94a3b8' }}>⏳ Cargando inventario…</div>
            ) : (
              <div style={{ overflowX: 'auto' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.85rem' }}>
                  <thead>
                    <tr style={{ background: '#0f172a' }}>
                      <th style={thStyle}>Código</th>
                      <th style={thStyle}>Descripción</th>
                      <th style={{ ...thStyle, textAlign: 'right' }}>Stock</th>
                      <th style={{ ...thStyle, textAlign: 'right' }}>Mín.</th>
                      {!esModoMasivo && <th style={{ ...thStyle, textAlign: 'right' }}>Costo ($)</th>}
                      {!esModoMasivo && <th style={{ ...thStyle, textAlign: 'right' }}>Valor ($)</th>}
                      {!esModoMasivo && <th style={thStyle}>Estado</th>}
                      {esModoMasivo && <th style={{ ...thStyle, background: '#2d1e0f', color: '#fbbf24' }}>Conteo Físico</th>}
                      {esModoMasivo && <th style={{ ...thStyle, textAlign: 'right' }}>Diferencia</th>}
                      {!esModoMasivo && <th style={{ ...thStyle, textAlign: 'center' }}>Acciones</th>}
                    </tr>
                  </thead>
                  <tbody>
                    {productosFiltrados.length === 0 ? (
                      <tr>
                        <td colSpan="8" style={{ ...tdStyle, textAlign: 'center', color: '#94a3b8', padding: '24px' }}>
                          No se encontraron productos inventariables.
                        </td>
                      </tr>
                    ) : productosFiltrados.map((p) => {
                      const stock = Number(p.stockActual || 0);
                      const minimo = Number(p.stockMinimo || 0);
                      const costo = Number(p.costoUnitarioBase || 0);
                      const valorUsd = Math.max(0, stock) * costo;
                      const agotado = stock <= 0;
                      const bajo = stock > 0 && stock <= minimo;

                      const conteoRaw = inventarioMasivo[p.codigoProd];
                      const tieneConteo = conteoRaw !== undefined && conteoRaw !== '';
                      const diferencia = tieneConteo ? (Number(conteoRaw) - stock) : 0;

                      return (
                        <tr key={p.codigoProd} style={{ background: productoSeleccionado?.codigoProd === p.codigoProd ? '#172554' : 'transparent' }}>
                          <td style={{ ...tdStyle, fontFamily: 'monospace' }}>
                            <code style={{ background: '#0f172a', padding: '2px 6px', borderRadius: '4px' }}>{p.codigoProd}</code>
                          </td>
                          <td style={tdStyle}>
                            <b>{p.descripcion}</b>
                            {p.categoria?.nombre && (
                              <span style={{ display: 'block', fontSize: '0.73rem', color: '#94a3b8' }}>
                                {p.categoria.nombre}
                              </span>
                            )}
                          </td>
                          <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 'bold', color: agotado ? '#f87171' : bajo ? '#fbbf24' : '#f8fafc' }}>
                            {fmt(stock)}
                          </td>
                          <td style={{ ...tdStyle, textAlign: 'right', color: '#94a3b8' }}>{fmt(minimo)}</td>
                          {!esModoMasivo && (
                            <td style={{ ...tdStyle, textAlign: 'right' }}>${fmt(costo)}</td>
                          )}
                          {!esModoMasivo && (
                            <td style={{ ...tdStyle, textAlign: 'right', color: '#34d399', fontWeight: 'bold' }}>
                              ${fmt(valorUsd)}
                            </td>
                          )}
                          {!esModoMasivo && (
                            <td style={tdStyle}>
                              <span style={{
                                padding: '2px 8px', borderRadius: '999px', fontSize: '0.72rem', fontWeight: 'bold',
                                background: agotado ? '#450a0a' : bajo ? '#451a03' : '#064e3b',
                                color: agotado ? '#fca5a5' : bajo ? '#fcd34d' : '#6ee7b7'
                              }}>
                                {agotado ? 'Agotado' : bajo ? 'Bajo Stock' : 'Óptimo'}
                              </span>
                            </td>
                          )}
                          {esModoMasivo && (
                            <>
                              <td style={{ ...tdStyle, background: '#1c150c' }}>
                                <input
                                  type="number"
                                  step="0.01"
                                  placeholder="0.00"
                                  value={conteoRaw ?? ''}
                                  onChange={(e) => setInventarioMasivo({
                                    ...inventarioMasivo,
                                    [p.codigoProd]: e.target.value
                                  })}
                                  style={{ ...inputStyle, width: '100px', padding: '6px 8px' }}
                                />
                              </td>
                              <td style={{
                                ...tdStyle,
                                textAlign: 'right',
                                fontWeight: 'bold',
                                color: !tieneConteo ? '#64748b' : diferencia < 0 ? '#f87171' : diferencia > 0 ? '#34d399' : '#94a3b8'
                              }}>
                                {tieneConteo ? `${diferencia > 0 ? '+' : ''}${fmt(diferencia)}` : '—'}
                              </td>
                            </>
                          )}
                          {!esModoMasivo && (
                            <td style={{ ...tdStyle, textAlign: 'center', whiteSpace: 'nowrap' }}>
                              <button
                                type="button"
                                onClick={() => verKardex(p)}
                                title="Ver Kardex financiero"
                                style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '5px 9px', cursor: 'pointer', marginRight: '5px' }}
                              >
                                📋
                              </button>
                              {puedeAjustar && (
                                <button
                                  type="button"
                                  onClick={() => abrirAjuste(p)}
                                  title="Ajuste manual de stock"
                                  style={{ background: '#d97706', color: '#fff', border: 'none', borderRadius: '6px', padding: '5px 9px', cursor: 'pointer' }}
                                >
                                  ⚙️
                                </button>
                              )}
                            </td>
                          )}
                        </tr>
                      );
                    })}
                  </tbody>
                </table>

                {esModoMasivo && (
                  <div style={{ marginTop: '16px', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
                    <span style={{ fontSize: '0.82rem', color: '#94a3b8' }}>
                      * Se generará un movimiento Kardex (Entrada o Salida) por cada diferencia detectada respecto al stock del sistema.
                    </span>
                    <button
                      type="button"
                      onClick={enviarAjusteMasivo}
                      disabled={guardandoMasivo}
                      style={{
                        background: '#059669', color: '#fff', border: 'none', borderRadius: '8px',
                        padding: '10px 18px', cursor: guardandoMasivo ? 'wait' : 'pointer', fontWeight: 'bold'
                      }}
                    >
                      {guardandoMasivo ? '⏳ Procesando…' : '💾 Aplicar Toma Física'}
                    </button>
                  </div>
                )}
              </div>
            )}
          </div>

          {/* PANEL KARDEX */}
          {!esModoMasivo && productoSeleccionado && (
            <div style={cardStyle}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px' }}>
                <div>
                  <h3 style={{ margin: 0, color: '#38bdf8' }}>📋 Kardex: {productoSeleccionado.codigoProd}</h3>
                  <span style={{ fontSize: '0.78rem', color: '#94a3b8' }}>{productoSeleccionado.descripcion}</span>
                </div>
                <button
                  type="button"
                  onClick={() => setProductoSeleccionado(null)}
                  style={{ border: 'none', background: '#334155', color: '#fff', borderRadius: '6px', padding: '4px 9px', cursor: 'pointer' }}
                >
                  ✕
                </button>
              </div>

              <div style={{ maxHeight: '460px', overflowY: 'auto' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem' }}>
                  <thead style={{ position: 'sticky', top: 0, background: '#0f172a' }}>
                    <tr>
                      <th style={thStyle}>Fecha</th>
                      <th style={thStyle}>Tipo</th>
                      <th style={{ ...thStyle, textAlign: 'right' }}>Cant.</th>
                      <th style={{ ...thStyle, textAlign: 'right' }}>Costo ($)</th>
                      <th style={thStyle}>Concepto</th>
                    </tr>
                  </thead>
                  <tbody>
                    {movimientos.length === 0 ? (
                      <tr>
                        <td colSpan="5" style={{ ...tdStyle, textAlign: 'center', color: '#94a3b8', padding: '18px' }}>
                          No hay movimientos registrados en el kardex.
                        </td>
                      </tr>
                    ) : movimientos.map((m, idx) => {
                      const esEntrada = String(m.tipo || '').toUpperCase().startsWith('ENTRADA');
                      return (
                        <tr key={m.id || idx}>
                          <td style={tdStyle}>{new Date(m.fecha).toLocaleDateString('es-VE')}</td>
                          <td style={{ ...tdStyle, fontWeight: 'bold', color: esEntrada ? '#34d399' : '#f87171' }}>
                            {esEntrada ? '➕' : '➖'} {m.tipo}
                          </td>
                          <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 'bold' }}>{fmt(m.cantidad)}</td>
                          <td style={{ ...tdStyle, textAlign: 'right', color: '#cbd5e1' }}>${fmt(m.costoUnitarioUSD)}</td>
                          <td style={tdStyle}>
                            {m.concepto}
                            {m.numeroLote && <span style={{ display: 'block', fontSize: '0.72rem', color: '#a78bfa' }}>Lote: {m.numeroLote}</span>}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </div>
      )}

      {/* MODAL DE AJUSTE INDIVIDUAL */}
      {mostrarModalAjuste && (
        <div style={{
          position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.65)',
          display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1000, padding: '16px'
        }}>
          <div style={{ ...cardStyle, width: '100%', maxWidth: '430px', marginBottom: 0 }}>
            <h3 style={{ margin: '0 0 12px 0', color: '#fbbf24' }}>⚙️ Ajustar Stock: {productoSeleccionado?.descripcion}</h3>

            <div style={{ display: 'grid', gap: '12px' }}>
              <div>
                <label style={{ display: 'block', fontSize: '0.78rem', color: '#94a3b8', marginBottom: '4px' }}>Tipo de Movimiento</label>
                <select
                  value={formAjuste.tipo}
                  onChange={(e) => setFormAjuste({ ...formAjuste, tipo: e.target.value })}
                  style={inputStyle}
                >
                  <option value="Entrada">📥 Entrada (Suma al stock)</option>
                  <option value="Salida">📤 Salida (Resta del stock)</option>
                </select>
              </div>

              <div>
                <label style={{ display: 'block', fontSize: '0.78rem', color: '#94a3b8', marginBottom: '4px' }}>Unidad de Medida</label>
                <select
                  value={formAjuste.idUnidad}
                  onChange={(e) => setFormAjuste({ ...formAjuste, idUnidad: e.target.value })}
                  style={inputStyle}
                >
                  {unidadesProducto.map((u) => (
                    <option key={u.idProductoUnidad} value={u.idProductoUnidad}>
                      {u.nombreUnidad} (Equiv: {u.cantidadEquivalente})
                    </option>
                  ))}
                </select>
              </div>

              <div>
                <label style={{ display: 'block', fontSize: '0.78rem', color: '#94a3b8', marginBottom: '4px' }}>Cantidad</label>
                <input
                  type="number"
                  step="0.01"
                  min="0.01"
                  value={formAjuste.cantidad}
                  onChange={(e) => setFormAjuste({ ...formAjuste, cantidad: e.target.value })}
                  style={inputStyle}
                />
              </div>

              <div>
                <label style={{ display: 'block', fontSize: '0.78rem', color: '#94a3b8', marginBottom: '4px' }}>Concepto</label>
                <input
                  type="text"
                  placeholder="Ej: Vencimiento, Rotura, Conteo físico"
                  value={formAjuste.concepto}
                  onChange={(e) => setFormAjuste({ ...formAjuste, concepto: e.target.value })}
                  style={inputStyle}
                />
              </div>
            </div>

            <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end', marginTop: '18px' }}>
              <button
                type="button"
                onClick={() => setMostrarModalAjuste(false)}
                style={{ padding: '9px 16px', background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', cursor: 'pointer' }}
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={enviarAjuste}
                disabled={guardandoAjuste}
                style={{ padding: '9px 18px', background: '#059669', color: '#fff', border: 'none', borderRadius: '8px', cursor: guardandoAjuste ? 'wait' : 'pointer', fontWeight: 'bold' }}
              >
                {guardandoAjuste ? '⏳ Guardando…' : '💾 Aplicar Ajuste'}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};

export default Inventario;
