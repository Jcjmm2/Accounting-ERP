import { useState, useMemo } from 'react';

const escaparCsv = (val) => {
  const s = String(val ?? '');
  if (s.includes(';') || s.includes('"') || s.includes('\n') || s.includes('\r')) {
    return `"${s.replace(/"/g, '""')}"`;
  }
  return s;
};

const dividirLineaCsv = (linea, sep) => {
  const out = [];
  let cur = '';
  let inQuotes = false;
  for (let i = 0; i < linea.length; i += 1) {
    const ch = linea[i];
    if (ch === '"') {
      if (inQuotes && linea[i + 1] === '"') { cur += '"'; i += 1; }
      else inQuotes = !inQuotes;
    } else if (ch === sep && !inQuotes) {
      out.push(cur);
      cur = '';
    } else {
      cur += ch;
    }
  }
  out.push(cur);
  return out;
};

async function extraerCodigosDeArchivo(file, sepRaw, prefijoRaw) {
  if (!file) return [];
  try {
    const texto = (await file.text()).replace(/^\uFEFF/, '');
    const sep = sepRaw === '\\t' ? '\t' : (sepRaw || ';');
    const lineas = texto.split(/\r?\n/).filter((l) => l.trim().length > 0);
    if (lineas.length < 2) return [];
    const headers = dividirLineaCsv(lineas[0], sep).map((h) => h.trim().toLowerCase());
    const idx = headers.findIndex((h) => h === 'codigoprod' || h === 'codigo' || h === 'código');
    if (idx < 0) return [];
    const prefijo = String(prefijoRaw || '').trim().toUpperCase();
    const setCod = new Set();
    for (let i = 1; i < lineas.length; i += 1) {
      const cols = dividirLineaCsv(lineas[i], sep);
      let cod = String(cols[idx] || '').trim().toUpperCase();
      if (!cod) continue;
      if (prefijo && !cod.startsWith(prefijo)) cod = `${prefijo}${cod}`;
      setCod.add(cod);
    }
    return Array.from(setCod);
  } catch {
    return [];
  }
}

export default function ModalImportarProductosCsv({
  abierto,
  onCerrar,
  empresaId,
  API_URL,
  conceptosVenta = [],
  onImportado,
  onImprimirEtiquetasImportados
}) {
  const [archivo, setArchivo] = useState(null);
  const [modo, setModo] = useState('UPSERT');
  const [autoCrearCategorias, setAutoCrearCategorias] = useState(true);
  const [autoCrearUnidades, setAutoCrearUnidades] = useState(true);
  const [preciosIncluyenIva, setPreciosIncluyenIva] = useState(false);
  const [prefijoCodigo, setPrefijoCodigo] = useState('');
  const [conceptoVentaDefectoId, setConceptoVentaDefectoId] = useState('');

  const [cargandoPreview, setCargandoPreview] = useState(false);
  const [confirmando, setConfirmando] = useState(false);
  const [resultado, setResultado] = useState(null);
  const [importacionExitosa, setImportacionExitosa] = useState(null);
  const [filtroTabla, setFiltroTabla] = useState('TODOS'); // 'TODOS' | 'ERRORES' | 'ADVERTENCIAS'
  const [errorMsg, setErrorMsg] = useState('');

  const conceptosIngresos = useMemo(() => {
    const ing = conceptosVenta.filter((c) => {
      const cta = String(c.cuentaContable || '').trim();
      return !cta.startsWith('2.1') && !cta.startsWith('21');
    });
    return ing.length > 0 ? ing : conceptosVenta;
  }, [conceptosVenta]);

  if (!abierto) return null;

  const ejecutarEndpoint = async (dryRun) => {
    if (!archivo) {
      setErrorMsg('Seleccione un archivo .csv, .tsv o .txt antes de continuar.');
      return;
    }
    setErrorMsg('');
    if (dryRun) setCargandoPreview(true);
    else setConfirmando(true);

    try {
      const form = new FormData();
      form.append('archivo', archivo);
      form.append('dryRun', String(dryRun));
      form.append('modo', modo);
      form.append('autoCrearCategorias', String(autoCrearCategorias));
      form.append('autoCrearUnidades', String(autoCrearUnidades));
      form.append('preciosIncluyenIva', String(preciosIncluyenIva));
      if (prefijoCodigo.trim()) form.append('prefijoCodigo', prefijoCodigo.trim().toUpperCase());
      if (conceptoVentaDefectoId) form.append('conceptoVentaDefectoId', String(conceptoVentaDefectoId));

      const res = await fetch(`${API_URL}/Productos/importar-csv?empresaId=${empresaId}&dryRun=${dryRun}`, {
        method: 'POST',
        headers: {
          'Authorization': `Bearer ${localStorage.getItem('token')}`
        },
        body: form
      });

      const data = await res.json().catch(() => ({}));
      if (!res.ok && !(data && Array.isArray(data.errores))) {
        setErrorMsg(data?.message || `Error HTTP ${res.status} procesando archivo.`);
        return;
      }

      setResultado(data);
      if (dryRun) {
        setImportacionExitosa(null);
      }
      if (!dryRun && res.ok && data?.valido) {
        const codigos = await extraerCodigosDeArchivo(archivo, data.separadorDetectado || resultado?.separadorDetectado, prefijoCodigo);
        setImportacionExitosa({
          nuevos: data.nuevos || 0,
          actualizados: data.actualizados || 0,
          omitidos: data.omitidos || 0,
          codigos
        });
        await onImportado?.();
      }
    } catch (e) {
      setErrorMsg(`Error de conexión: ${e?.message || ''}`);
    } finally {
      setCargandoPreview(false);
      setConfirmando(false);
    }
  };

  const descargarErroresCsv = () => {
    if (!resultado?.errores?.length) return;
    const colsExtras = new Set();
    resultado.errores.forEach((er) => {
      if (er.filaOriginal) {
        Object.keys(er.filaOriginal).forEach((k) => colsExtras.add(k));
      }
    });
    const extras = Array.from(colsExtras);
    const header = ['Fila', 'CodigoProd', 'Campo', 'MensajeError', ...extras].map(escaparCsv).join(';');
    const lines = resultado.errores.map((er) => {
      const base = [er.fila, er.codigoProd, er.campo, er.mensaje];
      const orig = extras.map((k) => er.filaOriginal?.[k] ?? '');
      return [...base, ...orig].map(escaparCsv).join(';');
    });
    const blob = new Blob(['\uFEFF' + [header, ...lines].join('\r\n')], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `errores_importacion_productos_${empresaId}.csv`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  };

  const filasIncidencias = [];
  if (resultado) {
    if (filtroTabla !== 'ADVERTENCIAS') {
      (resultado.errores || []).forEach((er, idx) => {
        filasIncidencias.push({
          key: `e-${idx}`,
          tipo: 'ERROR',
          fila: er.fila,
          codigoProd: er.codigoProd || '—',
          campo: er.campo || '—',
          mensaje: er.mensaje
        });
      });
    }
    if (filtroTabla !== 'ERRORES') {
      (resultado.advertencias || []).forEach((ad, idx) => {
        filasIncidencias.push({
          key: `a-${idx}`,
          tipo: 'ADVERTENCIA',
          fila: ad.fila,
          codigoProd: ad.codigoProd || '—',
          campo: 'Validación',
          mensaje: ad.mensaje
        });
      });
    }
  }

  const cardStyle = { background: '#0f172a', border: '1px solid #334155', borderRadius: '8px', padding: '12px', marginBottom: '12px' };
  const inputStyle = { background: '#1e293b', color: '#f8fafc', border: '1px solid #475569', borderRadius: '7px', padding: '7px 10px', fontSize: '0.83rem', width: '100%', boxSizing: 'border-box' };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.78)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1100, padding: '16px' }}>
      <div style={{ background: '#1e293b', border: '1px solid #334155', borderRadius: '12px', width: '100%', maxWidth: '880px', maxHeight: '92vh', overflowY: 'auto', padding: '20px 24px', color: '#e2e8f0' }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '14px' }}>
          <div>
            <h3 style={{ margin: 0, color: '#38bdf8' }}>📥 Importación Masiva de Productos (CSV / TSV)</h3>
            <small style={{ color: '#94a3b8' }}>
              Paso 1: seleccione archivo y valide en modo vista previa (`dryRun`) · Paso 2: confirme carga transaccional (el stock físico no se altera).
            </small>
          </div>
          <button type="button" onClick={onCerrar} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '5px 10px', cursor: 'pointer' }}>✕</button>
        </div>

        {/* Paso 1 */}
        <div style={cardStyle}>
          <div style={{ display: 'grid', gridTemplateColumns: '1.5fr 1fr 1fr', gap: '10px', marginBottom: '10px' }}>
            <div>
              <label style={{ display: 'block', fontSize: '0.74rem', color: '#94a3b8', marginBottom: '4px' }}>Archivo (.csv, .tsv o .txt) *</label>
              <input
                type="file"
                accept=".csv,.tsv,.txt,text/csv,text/tab-separated-values"
                onChange={(e) => {
                  setArchivo(e.target.files?.[0] || null);
                  setResultado(null);
                  setImportacionExitosa(null);
                  setErrorMsg('');
                }}
                style={{ ...inputStyle, padding: '5px' }}
              />
            </div>
            <div>
              <label style={{ display: 'block', fontSize: '0.74rem', color: '#94a3b8', marginBottom: '4px' }}>Modo de Importación</label>
              <select value={modo} onChange={(e) => { setModo(e.target.value); setResultado(null); }} style={inputStyle}>
                <option value="UPSERT">Crear y Actualizar (Upsert)</option>
                <option value="SOLO_NUEVOS">Solo Crear Nuevos</option>
              </select>
            </div>
            <div>
              <label style={{ display: 'block', fontSize: '0.74rem', color: '#94a3b8', marginBottom: '4px' }}>Prefijo de código (opcional)</label>
              <input
                value={prefijoCodigo}
                onChange={(e) => { setPrefijoCodigo(e.target.value.toUpperCase()); setResultado(null); }}
                placeholder="Ej. NAV-"
                style={inputStyle}
              />
            </div>
          </div>

          <div style={{ display: 'grid', gridTemplateColumns: '1.2fr 1.8fr', gap: '10px', alignItems: 'center', marginBottom: '10px' }}>
            <div>
              <label style={{ display: 'block', fontSize: '0.74rem', color: '#94a3b8', marginBottom: '4px' }}>Concepto de Venta por defecto (si viene vacío)</label>
              <select value={conceptoVentaDefectoId} onChange={(e) => { setConceptoVentaDefectoId(e.target.value); setResultado(null); }} style={inputStyle}>
                <option value="">Automático (primer concepto 4.1.* de la empresa)</option>
                {conceptosIngresos.map((c) => (
                  <option key={c.id} value={c.id}>{c.nombreMostrar || c.nombreConcepto} ({c.cuentaContable})</option>
                ))}
              </select>
            </div>
            <div style={{ display: 'flex', flexDirection: 'column', gap: '5px', fontSize: '0.8rem', paddingTop: '10px' }}>
              <label style={{ display: 'flex', alignItems: 'center', gap: '7px', cursor: 'pointer' }}>
                <input type="checkbox" checked={autoCrearCategorias} onChange={(e) => { setAutoCrearCategorias(e.target.checked); setResultado(null); }} />
                Auto-crear categorías faltantes en la empresa
              </label>
              <label style={{ display: 'flex', alignItems: 'center', gap: '7px', cursor: 'pointer' }}>
                <input type="checkbox" checked={autoCrearUnidades} onChange={(e) => { setAutoCrearUnidades(e.target.checked); setResultado(null); }} />
                Auto-crear unidades de medida faltantes (MAYÚSCULAS)
              </label>
              <label style={{ display: 'flex', alignItems: 'center', gap: '7px', cursor: 'pointer', color: '#fde68a' }}>
                <input type="checkbox" checked={preciosIncluyenIva} onChange={(e) => { setPreciosIncluyenIva(e.target.checked); setResultado(null); }} />
                Los precios del archivo incluyen IVA (desglosar a base imponible)
              </label>
            </div>
          </div>

          <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
            <button
              type="button"
              disabled={!archivo || cargandoPreview}
              onClick={() => ejecutarEndpoint(true)}
              style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: archivo ? 'pointer' : 'not-allowed', fontWeight: 'bold', opacity: archivo ? 1 : 0.6 }}
            >
              {cargandoPreview ? '⏳ Validando archivo…' : '🔍 Validar y Previsualizar'}
            </button>
          </div>
        </div>

        {errorMsg && (
          <div style={{ background: '#450a0a', border: '1px solid #ef4444', borderRadius: '8px', padding: '10px', color: '#fecaca', fontSize: '0.84rem', marginBottom: '12px' }}>
            ❌ {errorMsg}
          </div>
        )}

        {importacionExitosa && (
          <div style={{ background: '#052e16', border: '1px solid #10b981', borderRadius: '8px', padding: '14px', marginBottom: '12px', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
            <div style={{ fontSize: '0.86rem', color: '#d1fae5' }}>
              <b>✅ Importación completada:</b> {importacionExitosa.nuevos} nuevo(s), {importacionExitosa.actualizados} actualizado(s), {importacionExitosa.omitidos} omitido(s).
            </div>
            <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
              {importacionExitosa.codigos.length > 0 && onImprimirEtiquetasImportados && (
                <button
                  type="button"
                  onClick={() => {
                    const cods = importacionExitosa.codigos;
                    setImportacionExitosa(null);
                    onCerrar();
                    onImprimirEtiquetasImportados(cods);
                  }}
                  style={{ background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '8px', padding: '8px 14px', cursor: 'pointer', fontWeight: 'bold' }}
                >
                  🏷️ Imprimir etiquetas de los recién importados ({importacionExitosa.codigos.length})
                </button>
              )}
              <button
                type="button"
                onClick={() => { setImportacionExitosa(null); onCerrar(); }}
                style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '8px', padding: '8px 14px', cursor: 'pointer', fontWeight: 'bold' }}
              >
                Cerrar
              </button>
            </div>
          </div>
        )}

        {/* Paso 2: Vista Previa */}
        {resultado && !importacionExitosa && (
          <div style={cardStyle}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '10px', flexWrap: 'wrap', gap: '8px' }}>
              <strong style={{ color: '#93c5fd' }}>
                Vista Previa · Separador: <code>{resultado.separadorDetectado}</code> · Filas: {resultado.totalFilas} · Productos: {resultado.totalProductos}
              </strong>
              {resultado.errores?.length > 0 && (
                <button
                  type="button"
                  onClick={descargarErroresCsv}
                  style={{ background: '#b45309', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 11px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold' }}
                >
                  ⬇️ Descargar filas con error (.csv)
                </button>
              )}
            </div>

            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(120px, 1fr))', gap: '8px', marginBottom: '12px' }}>
              <div style={{ background: '#1e293b', border: '1px solid #10b981', borderRadius: '7px', padding: '8px 10px' }}>
                <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>Nuevos</small>
                <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: '#34d399' }}>{resultado.nuevos}</div>
              </div>
              <div style={{ background: '#1e293b', border: '1px solid #3b82f6', borderRadius: '7px', padding: '8px 10px' }}>
                <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>Actualizados</small>
                <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: '#60a5fa' }}>{resultado.actualizados}</div>
              </div>
              <div style={{ background: '#1e293b', border: '1px solid #475569', borderRadius: '7px', padding: '8px 10px' }}>
                <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>Categorías nuevas</small>
                <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: '#c084fc' }}>{resultado.categoriasACrear?.length || 0}</div>
              </div>
              <div style={{ background: '#1e293b', border: '1px solid #f59e0b', borderRadius: '7px', padding: '8px 10px' }}>
                <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>Advertencias</small>
                <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: '#fbbf24' }}>{resultado.advertencias?.length || 0}</div>
              </div>
              <div style={{ background: '#1e293b', border: `1px solid ${(resultado.errores?.length || 0) > 0 ? '#ef4444' : '#10b981'}`, borderRadius: '7px', padding: '8px 10px' }}>
                <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>Errores bloqueantes</small>
                <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: (resultado.errores?.length || 0) > 0 ? '#f87171' : '#34d399' }}>
                  {resultado.errores?.length || 0}
                </div>
              </div>
            </div>

            {(resultado.categoriasACrear?.length > 0 || resultado.unidadesACrear?.length > 0) && (
              <div style={{ fontSize: '0.77rem', color: '#cbd5e1', marginBottom: '10px', background: '#1e293b', padding: '8px 10px', borderRadius: '6px' }}>
                {resultado.categoriasACrear?.length > 0 && (
                  <div>📂 Categorías a crear: <b>{resultado.categoriasACrear.join(', ')}</b></div>
                )}
                {resultado.unidadesACrear?.length > 0 && (
                  <div>⚖️ Unidades a crear: <b>{resultado.unidadesACrear.join(', ')}</b></div>
                )}
              </div>
            )}

            {((resultado.errores?.length || 0) > 0 || (resultado.advertencias?.length || 0) > 0) && (
              <>
                <div style={{ display: 'flex', gap: '6px', marginBottom: '8px' }}>
                  {['TODOS', 'ERRORES', 'ADVERTENCIAS'].map((f) => (
                    <button
                      key={f}
                      type="button"
                      onClick={() => setFiltroTabla(f)}
                      style={{
                        background: filtroTabla === f ? '#3b82f6' : '#334155',
                        color: '#fff', border: 'none', borderRadius: '6px', padding: '4px 10px', cursor: 'pointer', fontSize: '0.75rem', fontWeight: 'bold'
                      }}
                    >
                      {f === 'TODOS' ? 'Todos' : (f === 'ERRORES' ? `Errores (${resultado.errores?.length || 0})` : `Advertencias (${resultado.advertencias?.length || 0})`)}
                    </button>
                  ))}
                </div>

                <div style={{ maxHeight: '240px', overflowY: 'auto', border: '1px solid #334155', borderRadius: '6px', marginBottom: '12px' }}>
                  <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem' }}>
                    <thead>
                      <tr style={{ background: '#1e293b', textAlign: 'left', color: '#93c5fd' }}>
                        <th style={{ padding: '7px' }}>Tipo</th>
                        <th style={{ padding: '7px' }}>Fila</th>
                        <th style={{ padding: '7px' }}>Código</th>
                        <th style={{ padding: '7px' }}>Campo</th>
                        <th style={{ padding: '7px' }}>Detalle</th>
                      </tr>
                    </thead>
                    <tbody>
                      {filasIncidencias.map((inc) => (
                        <tr key={inc.key} style={{ borderTop: '1px solid #1f2937' }}>
                          <td style={{ padding: '6px 7px', fontWeight: 'bold', color: inc.tipo === 'ERROR' ? '#f87171' : '#fbbf24' }}>
                            {inc.tipo === 'ERROR' ? '❌ Error' : '⚠️ Aviso'}
                          </td>
                          <td style={{ padding: '6px 7px' }}>{inc.fila}</td>
                          <td style={{ padding: '6px 7px', fontFamily: 'monospace' }}>{inc.codigoProd}</td>
                          <td style={{ padding: '6px 7px' }}>{inc.campo}</td>
                          <td style={{ padding: '6px 7px' }}>{inc.mensaje}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </>
            )}

            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '10px' }}>
              <button type="button" onClick={onCerrar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold' }}>
                Cancelar
              </button>
              <button
                type="button"
                disabled={(resultado.errores?.length || 0) > 0 || confirmando || (resultado.nuevos + resultado.actualizados) === 0}
                onClick={() => ejecutarEndpoint(false)}
                style={{
                  background: '#059669',
                  color: '#fff',
                  border: 'none',
                  borderRadius: '8px',
                  padding: '9px 18px',
                  cursor: (resultado.errores?.length || 0) === 0 ? 'pointer' : 'not-allowed',
                  fontWeight: 'bold',
                  opacity: (resultado.errores?.length || 0) === 0 && (resultado.nuevos + resultado.actualizados) > 0 ? 1 : 0.45
                }}
              >
                {confirmando ? '⏳ Importando…' : '✅ Confirmar e Importar'}
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
