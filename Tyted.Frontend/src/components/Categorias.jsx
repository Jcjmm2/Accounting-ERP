import React, { useState, useEffect, useContext, useCallback } from 'react';
import { ConfigContext, normalizarRol } from '../Context/ConfigContext';

const ROLES_EDICION = ['adminempresa', 'almacencompras', 'administradorsistema', 'superadmin', 'administrador', 'comprador', 'almacen'];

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
  fontSize: '0.88rem',
  width: '100%',
  boxSizing: 'border-box'
};

const thStyle = {
  padding: '11px 12px',
  textAlign: 'left',
  fontWeight: 'bold',
  color: '#93c5fd',
  whiteSpace: 'nowrap',
  borderBottom: '1px solid #334155'
};

const tdStyle = {
  padding: '10px 12px',
  borderTop: '1px solid #1f2937',
  verticalAlign: 'middle',
  color: '#e2e8f0'
};

const Categorias = () => {
  const { API_URL, empresaActiva, rolEnEmpresaActiva, user } = useContext(ConfigContext);

  const empresaId = Number(empresaActiva?.id ?? 0);
  const perfilEmpresa = String(empresaActiva?.tipoPerfil || 'CONTABLE').toUpperCase();
  const rolUsuario = normalizarRol(rolEnEmpresaActiva || user?.rol).toLowerCase();
  const puedeEditar = ROLES_EDICION.includes(rolUsuario);

  const [categorias, setCategorias] = useState([]);
  const [conteoPorCategoria, setConteoPorCategoria] = useState({});
  const [busqueda, setBusqueda] = useState('');
  const [nombre, setNombre] = useState('');
  const [porcentaje, setPorcentaje] = useState('');
  const [editando, setEditando] = useState(null);
  const [loading, setLoading] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [error, setError] = useState(null);

  const getAuthHeaders = useCallback(() => ({
    'Content-Type': 'application/json',
    'Authorization': `Bearer ${localStorage.getItem('token')}`
  }), []);

  const cargarDatos = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      setLoading(true);
      setError(null);
      const [resCat, resProd] = await Promise.all([
        fetch(`${API_URL}/Categorias?empresaId=${empresaId}`, { headers: getAuthHeaders() }),
        fetch(`${API_URL}/Productos?empresaId=${empresaId}`, { headers: getAuthHeaders() })
      ]);

      if (resCat.status === 401) {
        setError('Sesión expirada o no autorizada.');
        return;
      }

      if (resCat.ok) {
        const dataCat = await resCat.json();
        setCategorias(Array.isArray(dataCat) ? dataCat : (dataCat?.$values || []));
      } else {
        setError('No se pudieron cargar las categorías.');
      }

      if (resProd.ok) {
        const dataProd = await resProd.json();
        const listaProd = Array.isArray(dataProd) ? dataProd : (dataProd?.$values || []);
        const conteo = {};
        listaProd.forEach((p) => {
          const cid = Number(p.idCategoria || 0);
          conteo[cid] = (conteo[cid] || 0) + 1;
        });
        setConteoPorCategoria(conteo);
      }
    } catch {
      setError('Error al conectar con el servidor.');
    } finally {
      setLoading(false);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  useEffect(() => {
    setEditando(null);
    setNombre('');
    setPorcentaje('');
    cargarDatos();
  }, [cargarDatos]);

  const limpiarFormulario = () => {
    setEditando(null);
    setNombre('');
    setPorcentaje('');
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    if (!puedeEditar || empresaId <= 0) return;
    if (!nombre.trim()) {
      alert('⚠️ Indique el nombre de la categoría.');
      return;
    }

    const url = editando ? `${API_URL}/Categorias/${editando}` : `${API_URL}/Categorias`;
    const method = editando ? 'PUT' : 'POST';

    const categoriaObj = {
      idCategoria: editando || 0,
      empresaId,
      nombre: nombre.trim().toUpperCase(),
      porcentajeMargen: Number(porcentaje || 0)
    };

    try {
      setGuardando(true);
      const res = await fetch(url, {
        method,
        headers: getAuthHeaders(),
        body: JSON.stringify(categoriaObj)
      });

      const txt = await res.text();
      let data = {};
      try { data = txt ? JSON.parse(txt) : {}; } catch { data = { message: txt }; }

      if (res.ok) {
        limpiarFormulario();
        await cargarDatos();
      } else {
        alert(`❌ ${data.message || 'No se pudo guardar la categoría.'}`);
      }
    } catch {
      alert('❌ Error de conexión al guardar.');
    } finally {
      setGuardando(false);
    }
  };

  const eliminarCategoria = async (cat) => {
    if (!puedeEditar) return;
    if (!window.confirm(`¿Eliminar la categoría "${cat.nombre}"?`)) return;

    try {
      const res = await fetch(`${API_URL}/Categorias/${cat.idCategoria}`, {
        method: 'DELETE',
        headers: getAuthHeaders()
      });

      if (res.ok) {
        await cargarDatos();
      } else {
        const txt = await res.text();
        let data = {};
        try { data = txt ? JSON.parse(txt) : {}; } catch { data = { message: txt }; }
        alert(`⚠️ ${data.message || 'No se pudo eliminar la categoría.'}`);
      }
    } catch {
      alert('❌ Error de conexión.');
    }
  };

  const prepararEdicion = (cat) => {
    setEditando(cat.idCategoria);
    setNombre(cat.nombre || '');
    setPorcentaje(cat.porcentajeMargen ?? 0);
  };

  if (perfilEmpresa === 'CONTABLE') {
    return (
      <div style={{ padding: '24px', color: '#e2e8f0' }}>
        <div style={{ ...cardStyle, border: '1px solid #f59e0b', background: '#1e293b' }}>
          <h3 style={{ margin: '0 0 6px 0', color: '#fbbf24' }}>📁 Categorías de Productos y Servicios</h3>
          <p style={{ margin: 0, color: '#cbd5e1', fontSize: '0.9rem' }}>
            Este módulo operativo pertenece a empresas con perfil <b>ERP Clínica / Inventario</b>. En empresas con perfil <b>CONTABLE</b> utilice <b>Conceptos Operacionales</b> y los libros fiscales de Compras/Ventas.
          </p>
        </div>
      </div>
    );
  }

  const categoriasFiltradas = categorias.filter((c) =>
    String(c.nombre || '').toLowerCase().includes(busqueda.trim().toLowerCase())
  );

  const margenPromedio = categorias.length > 0
    ? (categorias.reduce((s, c) => s + Number(c.porcentajeMargen || 0), 0) / categorias.length)
    : 0;

  return (
    <div style={{ padding: '24px', color: '#e2e8f0', minHeight: '80vh' }}>
      <div style={{ ...cardStyle, display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px' }}>
        <div>
          <h2 style={{ margin: '0 0 4px 0', color: '#38bdf8', fontSize: '1.25rem' }}>
            📁 Categorías de Productos y Márgenes
          </h2>
          <span style={{ color: '#94a3b8', fontSize: '0.84rem' }}>
            🏢 <b style={{ color: '#60a5fa' }}>{empresaActiva?.razonSocial || empresaActiva?.nombre || '—'}</b>
            {' · '}Parámetros de rentabilidad por familia para cálculo de precios
            {!puedeEditar && <b style={{ color: '#fbbf24' }}> · Solo lectura ({rolEnEmpresaActiva || user?.rol})</b>}
          </span>
        </div>
        <button
          type="button"
          onClick={cargarDatos}
          disabled={loading}
          style={{
            background: '#334155', color: '#fff', border: 'none', borderRadius: '8px',
            padding: '9px 14px', cursor: loading ? 'wait' : 'pointer', fontWeight: 'bold'
          }}
        >
          {loading ? '⏳ Cargando…' : '🔄 Refrescar'}
        </button>
      </div>

      {/* KPIs */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(180px, 1fr))', gap: '12px', marginBottom: '18px' }}>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Total Categorías</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#38bdf8' }}>{categorias.length}</div>
        </div>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Margen Promedio Sugerido</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#34d399' }}>{margenPromedio.toFixed(2)}%</div>
        </div>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Ítems Clasificados</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#fbbf24' }}>
            {Object.values(conteoPorCategoria).reduce((a, b) => a + b, 0)}
          </div>
        </div>
      </div>

      {/* Formulario de alta/edición */}
      {puedeEditar && (
        <form onSubmit={handleSubmit} style={cardStyle}>
          <div style={{ fontSize: '0.88rem', fontWeight: 'bold', color: editando ? '#fbbf24' : '#34d399', marginBottom: '10px' }}>
            {editando ? `✏️ Editando categoría #${editando}` : '➕ Nueva categoría'}
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '2fr 1fr auto', gap: '12px', alignItems: 'end' }}>
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', color: '#94a3b8', marginBottom: '4px' }}>
                Nombre de la Categoría *
              </label>
              <input
                type="text"
                placeholder="Ej. ANTIBIÓTICOS, CONSULTAS MÉDICAS, MATERIAL DESCARTABLE"
                value={nombre}
                onChange={(e) => setNombre(e.target.value)}
                style={inputStyle}
                required
              />
            </div>
            <div>
              <label style={{ display: 'block', fontSize: '0.75rem', color: '#94a3b8', marginBottom: '4px' }}>
                % Margen Sugerido (sobre costo)
              </label>
              <input
                type="number"
                step="0.01"
                min="0"
                max="999.99"
                placeholder="30.00"
                value={porcentaje}
                onChange={(e) => setPorcentaje(e.target.value)}
                style={inputStyle}
              />
            </div>
            <div style={{ display: 'flex', gap: '8px' }}>
              <button
                type="submit"
                disabled={guardando}
                style={{
                  padding: '9px 18px',
                  background: editando ? '#d97706' : '#059669',
                  color: '#fff',
                  border: 'none',
                  borderRadius: '8px',
                  cursor: guardando ? 'wait' : 'pointer',
                  fontWeight: 'bold'
                }}
              >
                {guardando ? '⏳…' : (editando ? '💾 Actualizar' : '➕ Agregar')}
              </button>
              {editando && (
                <button
                  type="button"
                  onClick={limpiarFormulario}
                  style={{
                    background: '#475569',
                    color: '#fff',
                    border: 'none',
                    borderRadius: '8px',
                    padding: '9px 14px',
                    cursor: 'pointer'
                  }}
                >
                  Cancelar
                </button>
              )}
            </div>
          </div>
        </form>
      )}

      {/* Buscador y tabla */}
      <div style={cardStyle}>
        <div style={{ marginBottom: '14px' }}>
          <input
            type="text"
            placeholder="🔍 Filtrar categorías por nombre..."
            value={busqueda}
            onChange={(e) => setBusqueda(e.target.value)}
            style={inputStyle}
          />
        </div>

        {error && <p style={{ color: '#f87171', marginBottom: '12px' }}>❌ {error}</p>}

        {loading ? (
          <div style={{ textAlign: 'center', padding: '30px', color: '#94a3b8' }}>⏳ Cargando categorías…</div>
        ) : categoriasFiltradas.length === 0 ? (
          <div style={{ textAlign: 'center', padding: '28px', color: '#94a3b8', border: '1px dashed #334155', borderRadius: '8px' }}>
            No hay categorías registradas que coincidan con el filtro.
          </div>
        ) : (
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.88rem' }}>
              <thead>
                <tr style={{ background: '#0f172a' }}>
                  <th style={thStyle}>ID</th>
                  <th style={thStyle}>Categoría</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>% Margen Defecto</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Ítems Asociados</th>
                  {puedeEditar && <th style={{ ...thStyle, textAlign: 'center' }}>Acciones</th>}
                </tr>
              </thead>
              <tbody>
                {categoriasFiltradas.map((cat) => {
                  const totalItems = conteoPorCategoria[cat.idCategoria] || 0;
                  return (
                    <tr key={cat.idCategoria}>
                      <td style={{ ...tdStyle, fontFamily: 'monospace', color: '#94a3b8' }}>#{cat.idCategoria}</td>
                      <td style={{ ...tdStyle, fontWeight: 'bold' }}>{cat.nombre}</td>
                      <td style={{ ...tdStyle, textAlign: 'right', color: '#34d399', fontWeight: 'bold' }}>
                        {Number(cat.porcentajeMargen || 0).toFixed(2)}%
                      </td>
                      <td style={{ ...tdStyle, textAlign: 'right' }}>
                        <span style={{
                          background: totalItems > 0 ? '#1e3a5f' : '#1f2937',
                          color: totalItems > 0 ? '#93c5fd' : '#94a3b8',
                          padding: '2px 9px',
                          borderRadius: '999px',
                          fontSize: '0.78rem',
                          fontWeight: 'bold'
                        }}>
                          {totalItems}
                        </span>
                      </td>
                      {puedeEditar && (
                        <td style={{ ...tdStyle, textAlign: 'center', whiteSpace: 'nowrap' }}>
                          <button
                            type="button"
                            onClick={() => prepararEdicion(cat)}
                            title="Editar categoría y margen"
                            style={{ padding: '5px 10px', background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', cursor: 'pointer', marginRight: '6px' }}
                          >
                            ✏️
                          </button>
                          <button
                            type="button"
                            onClick={() => eliminarCategoria(cat)}
                            disabled={totalItems > 0}
                            title={totalItems > 0 ? 'Tiene ítems asociados' : 'Eliminar categoría'}
                            style={{
                              padding: '5px 10px',
                              background: '#dc2626',
                              color: '#fff',
                              border: 'none',
                              borderRadius: '6px',
                              cursor: totalItems > 0 ? 'not-allowed' : 'pointer',
                              opacity: totalItems > 0 ? 0.45 : 1
                            }}
                          >
                            🗑️
                          </button>
                        </td>
                      )}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};

export default Categorias;
