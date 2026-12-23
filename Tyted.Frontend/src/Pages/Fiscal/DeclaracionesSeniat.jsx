import { useState, useContext, useEffect, useCallback, useMemo } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fiscalApi, mensajeErrorApi } from '../../Services/Fiscal/FiscalApi';
import { generarComprobanteArcPdf } from '../../Utils/comprobanteArcPdf';

const MESES = [
  'Enero', 'Febrero', 'Marzo', 'Abril', 'Mayo', 'Junio',
  'Julio', 'Agosto', 'Septiembre', 'Octubre', 'Noviembre', 'Diciembre'
];

const inputChico = {
  background: '#0f172a', color: '#fff', border: '1px solid #475569',
  borderRadius: '6px', padding: '8px 10px', fontSize: '0.85rem'
};

const th = { padding: '8px 6px', textAlign: 'left', fontWeight: 'bold', whiteSpace: 'nowrap' };
const td = { padding: '8px 6px' };

const relleno = (n) => String(n).padStart(2, '0');
const formatearMonto = (valor) => Number(valor || 0).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

const fechaCorta = (iso) => {
  if (!iso) return '—';
  const fecha = new Date(iso);
  if (Number.isNaN(fecha.getTime())) return '—';
  return `${relleno(fecha.getDate())}/${relleno(fecha.getMonth() + 1)}/${fecha.getFullYear()}`;
};

const extraerTerminalRif = (rif) => {
  const digitos = String(rif || '').replace(/[^0-9]/g, '');
  return digitos.length > 0 ? digitos[digitos.length - 1] : '—';
};

export default function DeclaracionesSeniat() {
  const { empresaActiva, periodoActivo, rolEnEmpresaActiva } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);
  const rif = empresaActiva?.rif || 'RIF';
  const esContribuyenteEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');
  const rolNorm = String(rolEnEmpresaActiva || '').trim().toLowerCase();
  const puedeReabrirPeriodo = rolNorm === 'administradorsistema' || rolNorm === 'adminempresa';

  const [pestana, setPestana] = useState('MENSUAL'); // 'MENSUAL' | 'ARC'
  const [anio, setAnio] = useState(() => Number(periodoActivo?.anio) || new Date().getFullYear());
  const [mes, setMes] = useState(() => Number(periodoActivo?.mes) || new Date().getMonth() + 1);
  const [quincena, setQuincena] = useState(1);

  const [retIva, setRetIva] = useState([]);
  const [retIslr, setRetIslr] = useState([]);
  const [cargando, setCargando] = useState(false);
  const [descargando, setDescargando] = useState(null);

  // Pre-validación y cierre mensual ISLR
  const [validacionXml, setValidacionXml] = useState(null);
  const [validandoXml, setValidandoXml] = useState(false);
  const [fechaDeclaracionInput, setFechaDeclaracionInput] = useState(() => new Date().toISOString().slice(0, 10));
  const [planillaPagoInput, setPlanillaPagoInput] = useState('');
  const [procesandoCierre, setProcesandoCierre] = useState(false);

  // Comprobante Anual AR-C
  const [anioArc, setAnioArc] = useState(() => Number(periodoActivo?.anio) || new Date().getFullYear());
  const [busquedaArc, setBusquedaArc] = useState('');
  const [beneficiariosArc, setBeneficiariosArc] = useState([]);
  const [cargandoArc, setCargandoArc] = useState(false);
  const [generandoArcRif, setGenerandoArcRif] = useState(null);
  const [detalleArcVista, setDetalleArcVista] = useState(null);

  // Sincroniza con el periodo contable activo cuando cambia.
  useEffect(() => {
    if (Number(periodoActivo?.anio) > 0) {
      setAnio(Number(periodoActivo.anio));
      setAnioArc(Number(periodoActivo.anio));
    }
    if (Number(periodoActivo?.mes) > 0) setMes(Number(periodoActivo.mes));
  }, [periodoActivo?.anio, periodoActivo?.mes]);

  const periodoAAAAMM = `${String(anio).padStart(4, '0')}${relleno(mes)}`;

  const prevalidarXml = useCallback(async () => {
    if (!empresaId) { setValidacionXml(null); return; }
    setValidandoXml(true);
    try {
      const res = await fiscalApi.validarXmlIslr({ empresaId, periodo: periodoAAAAMM, anio, mes });
      setValidacionXml(res);
    } catch (error) {
      console.error('Error pre-validando XML ISLR:', error);
      alert(`❌ No se pudo pre-validar el período ISLR:\n${mensajeErrorApi(error)}`);
    } finally {
      setValidandoXml(false);
    }
  }, [empresaId, periodoAAAAMM, anio, mes]);

  // Previsualización de las retenciones que entrarán en cada archivo.
  const cargarPrevisualizacion = useCallback(async () => {
    if (!empresaId) { setRetIva([]); setRetIslr([]); setValidacionXml(null); return; }
    setCargando(true);
    const ultimoDia = new Date(anio, mes, 0).getDate();
    const inicio = `${anio}-${relleno(mes)}-01`;
    const fin = `${anio}-${relleno(mes)}-${relleno(ultimoDia)}`;
    try {
      const [iva, isl, valXml] = await Promise.all([
        fiscalApi.getRetencionesIva({ empresaId, fechaInicio: inicio, fechaFin: fin }),
        fiscalApi.getRetencionesIslr({ empresaId, fechaInicio: inicio, fechaFin: fin }),
        fiscalApi.validarXmlIslr({ empresaId, periodo: periodoAAAAMM, anio, mes }).catch(() => null)
      ]);
      const listaIva = Array.isArray(iva) ? iva : (iva?.$values || []);
      const listaIslr = (Array.isArray(isl) ? isl : (isl?.$values || []))
        .filter((r) => (r.estado || 'Emitida') === 'Emitida' && Number(r.montoRetenidoBs || 0) > 0);
      setRetIva(listaIva.filter((r) => {
        const dia = new Date(r.fechaRetencion).getDate();
        return quincena === 1 ? dia <= 15 : dia >= 16;
      }));
      setRetIslr(listaIslr);
      setValidacionXml(valXml);
    } catch (error) {
      console.error('Error cargando previsualización de declaraciones:', error);
      alert(`❌ No se pudieron cargar las retenciones del periodo:\n${mensajeErrorApi(error)}`);
    } finally {
      setCargando(false);
    }
  }, [empresaId, anio, mes, quincena, periodoAAAAMM]);

  useEffect(() => { cargarPrevisualizacion(); }, [cargarPrevisualizacion]);

  const cargarBeneficiariosArc = useCallback(async () => {
    if (!empresaId || pestana !== 'ARC') return;
    setCargandoArc(true);
    try {
      const res = await fiscalApi.getBeneficiariosArc({ empresaId, anio: anioArc });
      const arr = Array.isArray(res) ? res : (res?.$values || []);
      setBeneficiariosArc(arr);
    } catch (error) {
      console.error('Error cargando beneficiarios AR-C:', error);
      alert(`❌ No se pudo cargar el listado AR-C:\n${mensajeErrorApi(error)}`);
    } finally {
      setCargandoArc(false);
    }
  }, [empresaId, anioArc, pestana]);

  useEffect(() => { cargarBeneficiariosArc(); }, [cargarBeneficiariosArc]);

  const totalIvaRetenido = retIva.reduce((suma, r) => suma + Number(r.montoRetenidoBs || 0), 0);
  const totalIslrRetenido = retIslr.reduce((suma, r) => suma + Number(r.montoRetenidoBs || 0), 0);

  const ultimoDiaMes = new Date(anio, mes, 0).getDate();
  const etiquetaMes = `${MESES[(mes - 1 + 12) % 12]} ${anio}`;
  const rangoTxt = quincena === 1
    ? `01/${relleno(mes)}/${anio} al 15/${relleno(mes)}/${anio}`
    : `16/${relleno(mes)}/${anio} al ${relleno(ultimoDiaMes)}/${relleno(mes)}/${anio}`;

  const hayContexto = Boolean(empresaId);
  const estadoPeriodoIslr = validacionXml?.estadoPeriodo || (retIslr.length === 0 ? 'SIN_MOVIMIENTO' : 'PENDIENTE');
  const periodoDeclarado = estadoPeriodoIslr === 'DECLARADA';

  // Indicador de plazo legal (Ordinario: 10 días continuos del mes siguiente; SPE: Terminal RIF)
  const semaforoPlazoIslr = useMemo(() => {
    if (periodoDeclarado) {
      return {
        colorFondo: '#064e3b',
        colorBorde: '#10b981',
        colorTexto: '#a7f3d0',
        titulo: `✅ Declarado (${fechaCorta(validacionXml?.fechaDeclaracion)})`,
        subtitulo: validacionXml?.numeroPlanillaPago
          ? `Planilla / N° Operación: ${validacionXml.numeroPlanillaPago}`
          : 'Período enterado y protegido contra anulaciones/NC retroactivas.'
      };
    }

    if (esContribuyenteEspecial) {
      const terminal = extraerTerminalRif(rif);
      return {
        colorFondo: '#312e81',
        colorBorde: '#818cf8',
        colorTexto: '#e0e7ff',
        titulo: `⭐ Sujeto Pasivo Especial · Terminal RIF: ${terminal}`,
        subtitulo: 'Verifique la fecha exacta de enteramiento en el Calendario de Sujetos Pasivos Especiales SENIAT según el último dígito del RIF.'
      };
    }

    const vencimiento = new Date(anio, mes, 10, 23, 59, 59); // mes es 1-based => día 10 del mes siguiente
    const hoy = new Date();
    const hoyInicio = new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate());
    const diffDias = Math.ceil((vencimiento.getTime() - hoyInicio.getTime()) / (1000 * 60 * 60 * 24));
    const fechaVencFmt = `${relleno(vencimiento.getDate())}/${relleno(vencimiento.getMonth() + 1)}/${vencimiento.getFullYear()}`;

    if (diffDias < 0) {
      return {
        colorFondo: '#7f1d1d',
        colorBorde: '#ef4444',
        colorTexto: '#fecaca',
        titulo: `🔴 Plazo Vencido (vencía el ${fechaVencFmt})`,
        subtitulo: `Han transcurrido ${Math.abs(diffDias)} día(s) desde el límite de los 10 días continuos (Art. 21 Dec. 1.808).`
      };
    }
    if (diffDias <= 3) {
      return {
        colorFondo: '#78350f',
        colorBorde: '#f59e0b',
        colorTexto: '#fde68a',
        titulo: `🟡 Próximo a vencer (vence el ${fechaVencFmt} · en ${diffDias} día${diffDias === 1 ? '' : 's'})`,
        subtitulo: 'Contribuyente Ordinario: 10 días continuos del mes siguiente.'
      };
    }
    return {
      colorFondo: '#064e3b',
      colorBorde: '#34d399',
      colorTexto: '#bbf7d0',
      titulo: `🟢 Vigente (vence el ${fechaVencFmt} · faltan ${diffDias} días)`,
      subtitulo: 'Contribuyente Ordinario: 10 días continuos del mes siguiente.'
    };
  }, [periodoDeclarado, validacionXml?.fechaDeclaracion, validacionXml?.numeroPlanillaPago, esContribuyenteEspecial, rif, anio, mes]);

  const leerErrorBlob = async (error) => {
    if (error?.response?.data instanceof Blob) {
      try {
        const json = JSON.parse(await error.response.data.text());
        if (Array.isArray(json.errores) && json.errores.length > 0) {
          return `${json.message}\n- ${json.errores.map((e) => e.mensaje || e).join('\n- ')}`;
        }
        return json.message || json.title || 'El backend rechazó la petición.';
      } catch {
        /* fallback */
      }
    }
    return mensajeErrorApi(error);
  };

  const dispararDescarga = (blob, nombre) => {
    const url = URL.createObjectURL(blob);
    const enlace = document.createElement('a');
    enlace.href = url;
    enlace.download = nombre;
    document.body.appendChild(enlace);
    enlace.click();
    enlace.remove();
    URL.revokeObjectURL(url);
  };

  const descargarTxt = async () => {
    setDescargando('txt');
    try {
      const { blob, nombre } = await fiscalApi.descargarTxtIva({ empresaId, anio, mes, quincena });
      dispararDescarga(blob, nombre || `RetIVA_${rif}_${periodoAAAAMM}_Q${quincena}.txt`);
    } catch (error) {
      console.error('Error generando el TXT de IVA:', error);
      alert(`❌ No se pudo generar el TXT de IVA:\n${await leerErrorBlob(error)}`);
    } finally {
      setDescargando(null);
    }
  };

  const descargarXml = async () => {
    setDescargando('xml');
    try {
      const { blob, nombre } = await fiscalApi.descargarXmlIslr({ empresaId, anio, mes, periodo: periodoAAAAMM });
      dispararDescarga(blob, nombre || `RetISLR_${rif}_${periodoAAAAMM}.xml`);
    } catch (error) {
      console.error('Error generando el XML de ISLR:', error);
      alert(`❌ No se pudo generar el XML de ISLR:\n${await leerErrorBlob(error)}`);
    } finally {
      setDescargando(null);
    }
  };

  const handleCerrarPeriodoIslr = async () => {
    if (!hayContexto || procesandoCierre) return;
    const sinMovimiento = retIslr.length === 0;
    const msgConfirm = sinMovimiento
      ? `¿Desea marcar el período ${etiquetaMes} (${periodoAAAAMM}) como DECLARADA SIN MOVIMIENTO?`
      : `¿Confirma marcar ${retIslr.length} comprobante(s) de ${etiquetaMes} (${periodoAAAAMM}) por Bs. ${formatearMonto(totalIslrRetenido)} como DECLARADA / ENTERADA?\n\nUna vez cerrado, no se permitirán anulaciones ni NC/ND retroactivas de ISLR salvo reapertura por un Supervisor.`;
    if (!window.confirm(msgConfirm)) return;

    setProcesandoCierre(true);
    try {
      const res = await fiscalApi.cerrarPeriodoIslr({
        empresaId,
        periodo: periodoAAAAMM,
        anio,
        mes,
        fechaDeclaracion: fechaDeclaracionInput ? `${fechaDeclaracionInput}T12:00:00` : null,
        numeroPlanillaPago: planillaPagoInput.trim() || null,
        confirmarSinMovimiento: sinMovimiento
      });
      alert(`✅ ${res?.message || 'Período marcado como DECLARADA.'}`);
      await cargarPrevisualizacion();
    } catch (error) {
      alert(`❌ No se pudo cerrar el período:\n${mensajeErrorApi(error)}`);
    } finally {
      setProcesandoCierre(false);
    }
  };

  const handleReabrirPeriodoIslr = async () => {
    if (!hayContexto || !puedeReabrirPeriodo || procesandoCierre) return;
    const motivo = window.prompt(
      `Reapertura de ${etiquetaMes} (${periodoAAAAMM}) para Declaración Sustitutiva.\nIndique el motivo obligatorio para bitácora de auditoría:`
    );
    if (!motivo || !motivo.trim()) return;

    setProcesandoCierre(true);
    try {
      const res = await fiscalApi.reabrirPeriodoIslr({
        empresaId,
        periodo: periodoAAAAMM,
        anio,
        mes,
        motivo: motivo.trim()
      });
      alert(`🔓 ${res?.message || 'Período reabierto a PENDIENTE.'}`);
      await cargarPrevisualizacion();
    } catch (error) {
      alert(`❌ No se pudo reabrir el período:\n${mensajeErrorApi(error)}`);
    } finally {
      setProcesandoCierre(false);
    }
  };

  const handleGenerarArcPdf = async (rifBeneficiario, soloPrevisualizar = false) => {
    if (!empresaId || !rifBeneficiario) return;
    setGenerandoArcRif(rifBeneficiario);
    try {
      const detalle = await fiscalApi.getDetalleArc({ empresaId, anio: anioArc, rif: rifBeneficiario });
      setDetalleArcVista(detalle);
      if (!soloPrevisualizar) {
        generarComprobanteArcPdf(detalle);
      }
    } catch (error) {
      alert(`❌ Error consultando detalle AR-C:\n${mensajeErrorApi(error)}`);
    } finally {
      setGenerandoArcRif(null);
    }
  };

  const beneficiariosFiltrados = useMemo(() => {
    const q = busquedaArc.trim().toLowerCase();
    if (!q) return beneficiariosArc;
    return beneficiariosArc.filter((b) =>
      String(b.rif || '').toLowerCase().includes(q)
      || String(b.nombreRazonSocial || '').toLowerCase().includes(q)
    );
  }, [beneficiariosArc, busquedaArc]);

  const xmlListoParaDescargar = hayContexto
    && !validandoXml
    && validacionXml?.valido === true
    && Number(validacionXml?.totalRegistros || retIslr.length) > 0;

  return (
    <div style={{ padding: '24px', color: '#e2e8f0', minHeight: '80vh' }}>
      {/* Cabecera */}
      <div style={{
        display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px',
        background: '#1e293b', padding: '16px 20px', borderRadius: '12px', border: '1px solid #334155', marginBottom: '16px'
      }}>
        <div>
          <h2 style={{ margin: '0 0 4px 0', color: '#f87171', fontSize: '1.2rem' }}>📄 Declaraciones SENIAT & Comprobante AR-C</h2>
          <span style={{ color: '#94a3b8', fontSize: '0.85rem' }}>
            🏢 <b style={{ color: '#60a5fa' }}>{empresaActiva?.razonSocial || empresaActiva?.nombre || '—'}</b>
            {' · '}RIF <b>{rif}</b>
            {' · '}Perfil: <b>{esContribuyenteEspecial ? 'Contribuyente Especial' : 'Ordinario'}</b>
          </span>
        </div>

        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
          <button
            type="button"
            onClick={() => setPestana('MENSUAL')}
            style={{
              background: pestana === 'MENSUAL' ? '#2563eb' : '#0f172a',
              color: '#fff', border: '1px solid #334155', borderRadius: '8px',
              padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.85rem'
            }}
          >
            📑 Declaraciones IVA e ISLR
          </button>
          <button
            type="button"
            onClick={() => setPestana('ARC')}
            style={{
              background: pestana === 'ARC' ? '#059669' : '#0f172a',
              color: '#fff', border: '1px solid #334155', borderRadius: '8px',
              padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.85rem'
            }}
          >
            📄 Comprobante Anual AR-C
          </button>
        </div>
      </div>

      {!hayContexto && (
        <div style={{ background: '#1e293b', border: '1px solid #f59e0b', color: '#fcd34d', padding: '16px', borderRadius: '10px', marginBottom: '18px' }}>
          ⚠️ Seleccione una empresa en el menú lateral para generar sus declaraciones.
        </div>
      )}

      {pestana === 'MENSUAL' ? (
        <>
          {/* Selector de periodo */}
          <div style={{
            display: 'flex', gap: '12px', alignItems: 'flex-end', flexWrap: 'wrap',
            background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '14px 16px', marginBottom: '18px'
          }}>
            <div>
              <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Año</label>
              <br />
              <input
                type="number" min={2000} max={2100} value={anio}
                onChange={(e) => setAnio(Number(e.target.value))}
                style={{ ...inputChico, width: '110px' }}
              />
            </div>
            <div>
              <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Mes</label>
              <br />
              <select value={mes} onChange={(e) => setMes(Number(e.target.value))} style={{ ...inputChico, width: '150px' }}>
                {MESES.map((nombre, i) => <option key={nombre} value={i + 1}>{nombre}</option>)}
              </select>
            </div>
            <div>
              <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Quincena del TXT de IVA</label>
              <br />
              <div style={{ display: 'flex', gap: '6px' }}>
                {[1, 2].map((q) => (
                  <button
                    key={q}
                    onClick={() => setQuincena(q)}
                    style={{
                      background: quincena === q ? '#3b82f6' : '#1e293b',
                      color: quincena === q ? '#fff' : '#94a3b8',
                      border: '1px solid #334155', borderRadius: '8px',
                      padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem'
                    }}
                  >
                    {q === 1 ? '1ª (1-15)' : `2ª (16-${ultimoDiaMes})`}
                  </button>
                ))}
              </div>
            </div>
            <span style={{ color: '#64748b', fontSize: '0.78rem', paddingBottom: '8px' }}>
              Período XML: <b style={{ color: '#93c5fd' }}>{etiquetaMes} ({periodoAAAAMM})</b>
              {' · '}Rango TXT IVA: <b style={{ color: '#93c5fd' }}>{rangoTxt}</b>
            </span>
          </div>

          {/* --- PANEL 1: TXT DE RETENCIONES DE IVA (QUINCENAL) --- */}
          <div style={{ background: '#1e293b', border: '1px solid #334155', borderRadius: '12px', padding: '18px 20px', marginBottom: '18px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '12px' }}>
              <div>
                <h3 style={{ margin: '0 0 2px 0', color: '#34d399', fontSize: '1rem' }}>📒 TXT — Retenciones de IVA (quincenal, Forma 99035)</h3>
                <span style={{ color: '#94a3b8', fontSize: '0.8rem' }}>
                  16 columnas separadas por tabulador · <b>{retIva.length}</b> comprobante{retIva.length === 1 ? '' : 's'} en {rangoTxt}
                  {' · '}Total retenido: <b style={{ color: '#86efac' }}>Bs. {formatearMonto(totalIvaRetenido)}</b>
                </span>
              </div>
              <button
                onClick={descargarTxt}
                disabled={!hayContexto || Boolean(descargando)}
                title="Descargar el TXT listo para cargar en el Portal Fiscal (se declara incluso sin retenciones: pago cero)"
                style={{
                  background: '#1d4ed8', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px 16px',
                  cursor: hayContexto && !descargando ? 'pointer' : 'not-allowed', fontWeight: 'bold',
                  opacity: hayContexto && !descargando ? 1 : 0.6
                }}
              >
                {descargando === 'txt' ? '⏳ Generando…' : '⬇️ Descargar TXT (IVA quincenal)'}
              </button>
            </div>

            {cargando ? (
              <div style={{ textAlign: 'center', padding: '20px', color: '#94a3b8' }}>⏳ Cargando previsualización…</div>
            ) : retIva.length === 0 ? (
              <div style={{ background: '#0f172a', border: '1px dashed #475569', padding: '18px', textAlign: 'center', borderRadius: '8px', color: '#94a3b8', fontSize: '0.82rem', lineHeight: '1.5' }}>
                Sin retenciones de IVA en esta quincena. El art. 15 de la Providencia SNAT/2025/000054 obliga a presentar la
                declaración <b>aunque sea en pago cero</b>: el botón de descarga sigue habilitado y generará un archivo sin
                líneas de detalle.
              </div>
            ) : (
              <div style={{ overflowX: 'auto' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem' }}>
                  <thead>
                    <tr style={{ background: '#0f172a', color: '#93c5fd' }}>
                      <th style={th}>N° Comprobante</th>
                      <th style={th}>Fecha</th>
                      <th style={th}>RIF Proveedor</th>
                      <th style={th}>Factura</th>
                      <th style={th}>Control</th>
                      <th style={{ ...th, textAlign: 'right' }}>Base Imponible</th>
                      <th style={{ ...th, textAlign: 'right' }}>IVA Retenido</th>
                    </tr>
                  </thead>
                  <tbody>
                    {retIva.slice(0, 100).map((r) => (
                      <tr key={r.id} style={{ borderTop: '1px solid #1f2937' }}>
                        <td style={td}>{r.numeroComprobante}</td>
                        <td style={td}>{fechaCorta(r.fechaRetencion)}</td>
                        <td style={td}>{r.proveedorRif || '—'}</td>
                        <td style={td}>{r.numeroFactura || '—'}</td>
                        <td style={td}>{r.numeroControl || '—'}</td>
                        <td style={{ ...td, textAlign: 'right' }}>{formatearMonto(r.baseImponibleBs)}</td>
                        <td style={{ ...td, textAlign: 'right' }}>{formatearMonto(r.montoRetenidoBs)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                {retIva.length > 100 && (
                  <div style={{ color: '#64748b', fontSize: '0.75rem', marginTop: '6px' }}>
                    Mostrando los primeros 100 de {retIva.length} comprobantes (el archivo los incluye todos).
                  </div>
                )}
              </div>
            )}
          </div>

          {/* --- PANEL 2: XML DE RETENCIONES DE ISLR + PRE-VALIDACIÓN + CIERRE MENSUAL --- */}
          <div style={{ background: '#1e293b', border: '1px solid #334155', borderRadius: '12px', padding: '18px 20px', marginBottom: '18px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', flexWrap: 'wrap', gap: '12px', marginBottom: '14px' }}>
              <div>
                <h3 style={{ margin: '0 0 4px 0', color: '#60a5fa', fontSize: '1.05rem' }}>
                  🗂️ XML — Declaración Mensual ISLR ({periodoAAAAMM} · Compras + Gastos + Médicos)
                </h3>
                <span style={{ color: '#94a3b8', fontSize: '0.8rem' }}>
                  <b>{retIslr.length}</b> comprobante{retIslr.length === 1 ? '' : 's'} vigentes en {etiquetaMes}
                  {' · '}Base total: <b>Bs. {formatearMonto(validacionXml?.totalBaseBs ?? 0)}</b>
                  {' · '}Total retenido: <b style={{ color: '#86efac' }}>Bs. {formatearMonto(totalIslrRetenido)}</b>
                </span>
              </div>

              {/* Indicador de plazo legal */}
              <div style={{
                background: semaforoPlazoIslr.colorFondo,
                border: `1px solid ${semaforoPlazoIslr.colorBorde}`,
                color: semaforoPlazoIslr.colorTexto,
                padding: '8px 12px', borderRadius: '8px', maxWidth: '460px', fontSize: '0.78rem'
              }}>
                <div style={{ fontWeight: 'bold', marginBottom: '2px' }}>{semaforoPlazoIslr.titulo}</div>
                <div style={{ opacity: 0.92 }}>{semaforoPlazoIslr.subtitulo}</div>
              </div>
            </div>

            {/* FLUJO GUIADO EN 3 PASOS */}
            <div style={{
              display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(250px, 1fr))', gap: '12px',
              background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '14px', marginBottom: '14px'
            }}>
              {/* Paso 1 */}
              <div style={{ display: 'flex', flexDirection: 'column', justifyContent: 'space-between', gap: '8px' }}>
                <div>
                  <div style={{ fontSize: '0.76rem', color: '#93c5fd', fontWeight: 'bold' }}>PASO 1 · AUDITORÍA XSD SENIAT</div>
                  <div style={{ fontSize: '0.78rem', color: '#cbd5e1', marginTop: '3px' }}>
                    {validacionXml ? (
                      <>
                        Compras: <b>{validacionXml.resumenOrigenes?.compras ?? 0}</b> ·
                        Gastos: <b>{validacionXml.resumenOrigenes?.gastos ?? 0}</b> ·
                        Médicos: <b>{validacionXml.resumenOrigenes?.medicos ?? 0}</b>
                      </>
                    ) : 'Ejecute la pre-validación para auditar el período.'}
                  </div>
                </div>
                <button
                  type="button"
                  onClick={prevalidarXml}
                  disabled={!hayContexto || validandoXml}
                  style={{
                    background: '#334155', color: '#fff', border: '1px solid #60a5fa', borderRadius: '8px',
                    padding: '9px 12px', cursor: hayContexto ? 'pointer' : 'not-allowed', fontWeight: 'bold', fontSize: '0.82rem'
                  }}
                >
                  {validandoXml ? '⏳ Pre-validando…' : '🔍 Pre-validar período'}
                </button>
              </div>

              {/* Paso 2 */}
              <div style={{ display: 'flex', flexDirection: 'column', justifyContent: 'space-between', gap: '8px' }}>
                <div>
                  <div style={{ fontSize: '0.76rem', color: '#93c5fd', fontWeight: 'bold' }}>PASO 2 · DESCARGA XML OFICIAL</div>
                  <div style={{ fontSize: '0.78rem', color: '#cbd5e1', marginTop: '3px' }}>
                    {validacionXml?.valido
                      ? (retIslr.length > 0 ? '✅ Sin errores bloqueantes (UTF-8 sin BOM).' : 'Sin comprobantes que incluir en el XML.')
                      : '⛔ Corrija los errores bloqueantes para habilitar la descarga.'}
                  </div>
                </div>
                <button
                  type="button"
                  onClick={descargarXml}
                  disabled={!xmlListoParaDescargar || Boolean(descargando)}
                  style={{
                    background: xmlListoParaDescargar ? '#1d4ed8' : '#1e293b',
                    color: '#fff', border: '1px solid #334155', borderRadius: '8px', padding: '9px 12px',
                    cursor: xmlListoParaDescargar && !descargando ? 'pointer' : 'not-allowed',
                    fontWeight: 'bold', fontSize: '0.82rem',
                    opacity: xmlListoParaDescargar && !descargando ? 1 : 0.55
                  }}
                >
                  {descargando === 'xml' ? '⏳ Generando…' : '⬇️ Descargar XML SENIAT'}
                </button>
              </div>

              {/* Paso 3 */}
              <div style={{ display: 'flex', flexDirection: 'column', justifyContent: 'space-between', gap: '8px' }}>
                <div>
                  <div style={{ fontSize: '0.76rem', color: '#93c5fd', fontWeight: 'bold' }}>PASO 3 · CIERRE / ENTERAMIENTO</div>
                  {!periodoDeclarado ? (
                    <div style={{ display: 'flex', gap: '6px', marginTop: '4px' }}>
                      <input
                        type="date"
                        value={fechaDeclaracionInput}
                        onChange={(e) => setFechaDeclaracionInput(e.target.value)}
                        title="Fecha de declaración / enteramiento"
                        style={{ ...inputChico, padding: '5px 6px', fontSize: '0.76rem', flex: 1 }}
                      />
                      <input
                        type="text"
                        placeholder="N° Planilla (opc.)"
                        value={planillaPagoInput}
                        onChange={(e) => setPlanillaPagoInput(e.target.value)}
                        style={{ ...inputChico, padding: '5px 6px', fontSize: '0.76rem', flex: 1 }}
                      />
                    </div>
                  ) : (
                    <div style={{ fontSize: '0.78rem', color: '#86efac', marginTop: '4px' }}>
                      Estado: <b>DECLARADA</b> · Protegido contra anulaciones.
                    </div>
                  )}
                </div>

                {!periodoDeclarado ? (
                  <button
                    type="button"
                    onClick={handleCerrarPeriodoIslr}
                    disabled={!hayContexto || procesandoCierre || validacionXml?.valido === false}
                    style={{
                      background: validacionXml?.valido === false ? '#334155' : '#059669',
                      color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 12px',
                      cursor: hayContexto && validacionXml?.valido !== false ? 'pointer' : 'not-allowed',
                      fontWeight: 'bold', fontSize: '0.82rem', opacity: validacionXml?.valido === false ? 0.5 : 1
                    }}
                  >
                    {procesandoCierre ? '⏳ Cerrando…' : '🔒 Marcar Período como Declarado / Enterado'}
                  </button>
                ) : puedeReabrirPeriodo ? (
                  <button
                    type="button"
                    onClick={handleReabrirPeriodoIslr}
                    disabled={procesandoCierre}
                    style={{
                      background: '#b45309', color: '#fff', border: 'none', borderRadius: '8px',
                      padding: '9px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem'
                    }}
                  >
                    {procesandoCierre ? '⏳ Reabriendo…' : '🔓 Reabrir (Sustitutiva)'}
                  </button>
                ) : (
                  <div style={{ fontSize: '0.75rem', color: '#94a3b8' }}>
                    Solo un Supervisor (`AdminEmpresa`) puede reabrir para Sustitutiva.
                  </div>
                )}
              </div>
            </div>

            {/* Errores / Advertencias de Pre-validación */}
            {validacionXml?.errores?.length > 0 && (
              <div style={{ background: '#450a0a', border: '1px solid #ef4444', borderRadius: '8px', padding: '12px 14px', marginBottom: '12px' }}>
                <div style={{ fontWeight: 'bold', color: '#fca5a5', fontSize: '0.85rem', marginBottom: '6px' }}>
                  ⛔ {validacionXml.errores.length} error(es) bloqueante(s) detectado(s) antes de generar XML:
                </div>
                <ul style={{ margin: 0, paddingLeft: '18px', fontSize: '0.8rem', color: '#fecaca', lineHeight: '1.5' }}>
                  {validacionXml.errores.map((e, idx) => (
                    <li key={idx}>
                      <b>[{e.origen}{e.documentoId ? ` #${e.documentoId}` : ''}]</b> {e.mensaje}
                    </li>
                  ))}
                </ul>
              </div>
            )}

            {validacionXml?.advertencias?.length > 0 && (
              <div style={{ background: '#422006', border: '1px solid #f59e0b', borderRadius: '8px', padding: '10px 14px', marginBottom: '12px', fontSize: '0.8rem', color: '#fde68a' }}>
                {validacionXml.advertencias.map((adv, idx) => <div key={idx}>⚠️ {adv}</div>)}
              </div>
            )}

            {cargando ? (
              <div style={{ textAlign: 'center', padding: '20px', color: '#94a3b8' }}>⏳ Cargando previsualización…</div>
            ) : retIslr.length === 0 ? (
              <div style={{ background: '#0f172a', border: '1px dashed #475569', padding: '18px', textAlign: 'center', borderRadius: '8px', color: '#94a3b8', fontSize: '0.82rem' }}>
                No hay retenciones de ISLR vigentes emitidas en {etiquetaMes}.
              </div>
            ) : (
              <div style={{ overflowX: 'auto' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem' }}>
                  <thead>
                    <tr style={{ background: '#0f172a', color: '#93c5fd' }}>
                      <th style={th}>N° Comprobante</th>
                      <th style={th}>Origen</th>
                      <th style={th}>Fecha</th>
                      <th style={th}>RIF Retenido</th>
                      <th style={th}>Factura / Control</th>
                      <th style={th}>Código</th>
                      <th style={{ ...th, textAlign: 'right' }}>Base Imponible</th>
                      <th style={{ ...th, textAlign: 'right' }}>%</th>
                      <th style={{ ...th, textAlign: 'right' }}>Retenido</th>
                      <th style={th}>Enteramiento</th>
                    </tr>
                  </thead>
                  <tbody>
                    {retIslr.slice(0, 100).map((r) => {
                      const orig = r.liquidacionMedicoId ? 'Médico' : (r.gastoId ? 'Gasto' : 'Compra');
                      return (
                        <tr key={r.id} style={{ borderTop: '1px solid #1f2937' }}>
                          <td style={td}>{r.numeroComprobante}</td>
                          <td style={td}>
                            <span style={{
                              background: orig === 'Médico' ? '#312e81' : (orig === 'Gasto' ? '#1e3a8a' : '#064e3b'),
                              color: '#e2e8f0', padding: '2px 7px', borderRadius: '999px', fontSize: '0.72rem', fontWeight: 'bold'
                            }}>
                              {orig}
                            </span>
                          </td>
                          <td style={td}>{fechaCorta(r.fechaRetencion)}</td>
                          <td style={td}>{r.proveedorRif || '—'}</td>
                          <td style={td}>{r.numeroFactura || '—'} / {r.numeroControl || 'NA'}</td>
                          <td style={{ ...td, fontFamily: 'monospace' }}>{r.codigoConcepto || '—'}</td>
                          <td style={{ ...td, textAlign: 'right' }}>{formatearMonto(r.baseImponibleBs)}</td>
                          <td style={{ ...td, textAlign: 'right' }}>{Number(r.porcentajeRetencion || 0)}</td>
                          <td style={{ ...td, textAlign: 'right', fontWeight: 'bold' }}>{formatearMonto(r.montoRetenidoBs)}</td>
                          <td style={td}>
                            <span style={{
                              color: r.estadoDeclaracion === 'DECLARADA' ? '#34d399' : '#fbbf24',
                              fontWeight: 'bold', fontSize: '0.74rem'
                            }}>
                              {r.estadoDeclaracion || 'PENDIENTE'}
                            </span>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}

            <div style={{ background: '#0f172a', border: '1px solid #334155', color: '#94a3b8', padding: '10px 14px', borderRadius: '8px', fontSize: '0.78rem', marginTop: '12px', lineHeight: '1.6' }}>
              📎 <b>Manual Técnico SENIAT v2.3:</b> la base imponible va <b>ENTERA</b> porque el sustraendo del Decreto 1.808
              lo aplica automáticamente el Portal Fiscal. XML generado en UTF-8 sin BOM, con punto decimal y orden XSD blindado.
            </div>
          </div>
        </>
      ) : (
        /* --- PESTAÑA 2: COMPROBANTE ANUAL AR-C (ART. 24 DECRETO 1.808) --- */
        <div style={{ background: '#1e293b', border: '1px solid #334155', borderRadius: '12px', padding: '20px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-end', flexWrap: 'wrap', gap: '12px', marginBottom: '16px' }}>
            <div>
              <h3 style={{ margin: '0 0 4px 0', color: '#34d399', fontSize: '1.05rem' }}>
                📄 Comprobante Anual de Retenciones ISLR (AR-C · Art. 24 Decreto N° 1.808)
              </h3>
              <span style={{ color: '#94a3b8', fontSize: '0.82rem' }}>
                Consolida automáticamente Proveedores y Honorarios Médicos por RIF normalizado durante todo el ejercicio fiscal.
              </span>
            </div>

            <div style={{ display: 'flex', gap: '10px', alignItems: 'flex-end', flexWrap: 'wrap' }}>
              <div>
                <label style={{ fontSize: '0.74rem', color: '#94a3b8' }}>Año Fiscal AR-C</label>
                <br />
                <input
                  type="number" min={2000} max={2100} value={anioArc}
                  onChange={(e) => { setAnioArc(Number(e.target.value)); setDetalleArcVista(null); }}
                  style={{ ...inputChico, width: '105px' }}
                />
              </div>
              <div>
                <label style={{ fontSize: '0.74rem', color: '#94a3b8' }}>Buscar RIF o Nombre</label>
                <br />
                <input
                  type="text"
                  placeholder="Ej. V12345678 o Nombre…"
                  value={busquedaArc}
                  onChange={(e) => setBusquedaArc(e.target.value)}
                  style={{ ...inputChico, width: '230px' }}
                />
              </div>
              <button
                type="button"
                onClick={cargarBeneficiariosArc}
                disabled={!hayContexto || cargandoArc}
                style={{
                  background: '#334155', color: '#fff', border: '1px solid #475569',
                  borderRadius: '6px', padding: '8px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem'
                }}
              >
                🔄 Actualizar
              </button>
            </div>
          </div>

          {cargandoArc ? (
            <div style={{ textAlign: 'center', padding: '24px', color: '#94a3b8' }}>⏳ Consolidando beneficiarios del ejercicio {anioArc}…</div>
          ) : beneficiariosFiltrados.length === 0 ? (
            <div style={{ background: '#0f172a', border: '1px dashed #475569', padding: '20px', textAlign: 'center', borderRadius: '8px', color: '#94a3b8', fontSize: '0.84rem' }}>
              No hay retenciones ISLR emitidas en el año {anioArc} para mostrar comprobantes AR-C.
            </div>
          ) : (
            <div style={{ overflowX: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                <thead>
                  <tr style={{ background: '#0f172a', color: '#93c5fd' }}>
                    <th style={th}>RIF</th>
                    <th style={th}>Nombre / Razón Social</th>
                    <th style={th}>Tipo Persona</th>
                    <th style={th}>Orígenes</th>
                    <th style={{ ...th, textAlign: 'center' }}>Comprobantes</th>
                    <th style={{ ...th, textAlign: 'right' }}>Base Anual (Bs.)</th>
                    <th style={{ ...th, textAlign: 'right' }}>ISLR Retenido (Bs.)</th>
                    <th style={{ ...th, textAlign: 'right' }}>Acciones</th>
                  </tr>
                </thead>
                <tbody>
                  {beneficiariosFiltrados.map((b) => (
                    <tr key={b.rif} style={{ borderTop: '1px solid #1f2937' }}>
                      <td style={{ ...td, fontFamily: 'monospace', fontWeight: 'bold' }}>{b.rif}</td>
                      <td style={td}>{b.nombreRazonSocial}</td>
                      <td style={td}>{b.tipoPersona}</td>
                      <td style={td}>
                        {(b.origenes || []).map((o) => (
                          <span key={o} style={{
                            background: o === 'Médico' ? '#312e81' : '#064e3b',
                            color: '#e2e8f0', padding: '2px 7px', borderRadius: '999px',
                            fontSize: '0.72rem', fontWeight: 'bold', marginRight: '4px'
                          }}>
                            {o}
                          </span>
                        ))}
                      </td>
                      <td style={{ ...td, textAlign: 'center' }}>{b.cantidadComprobantes}</td>
                      <td style={{ ...td, textAlign: 'right' }}>{formatearMonto(b.totalBaseBs)}</td>
                      <td style={{ ...td, textAlign: 'right', color: '#86efac', fontWeight: 'bold' }}>{formatearMonto(b.totalRetenidoBs)}</td>
                      <td style={{ ...td, textAlign: 'right', whiteSpace: 'nowrap' }}>
                        <button
                          type="button"
                          onClick={() => handleGenerarArcPdf(b.rif, true)}
                          disabled={generandoArcRif === b.rif}
                          style={{
                            background: '#334155', color: '#fff', border: 'none', borderRadius: '6px',
                            padding: '6px 10px', cursor: 'pointer', fontSize: '0.76rem', fontWeight: 'bold', marginRight: '6px'
                          }}
                        >
                          👁️ Ver Meses
                        </button>
                        <button
                          type="button"
                          onClick={() => handleGenerarArcPdf(b.rif, false)}
                          disabled={generandoArcRif === b.rif}
                          style={{
                            background: '#059669', color: '#fff', border: 'none', borderRadius: '6px',
                            padding: '6px 10px', cursor: 'pointer', fontSize: '0.76rem', fontWeight: 'bold'
                          }}
                        >
                          {generandoArcRif === b.rif ? '⏳…' : '🖨️ Generar AR-C (PDF)'}
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          {detalleArcVista && (
            <div style={{ marginTop: '18px', background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '16px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '10px', flexWrap: 'wrap', gap: '8px' }}>
                <div>
                  <strong style={{ color: '#60a5fa', fontSize: '0.92rem' }}>
                    Vista Mensual AR-C {detalleArcVista.anio} · {detalleArcVista.beneficiario?.nombreRazonSocial} ({detalleArcVista.beneficiario?.rif})
                  </strong>
                </div>
                <div style={{ display: 'flex', gap: '8px' }}>
                  <button
                    type="button"
                    onClick={() => generarComprobanteArcPdf(detalleArcVista)}
                    style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.78rem' }}
                  >
                    🖨️ Imprimir / Descargar PDF
                  </button>
                  <button
                    type="button"
                    onClick={() => setDetalleArcVista(null)}
                    style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 10px', cursor: 'pointer', fontSize: '0.78rem' }}
                  >
                    ✖
                  </button>
                </div>
              </div>

              <div style={{ overflowX: 'auto' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem' }}>
                  <thead>
                    <tr style={{ background: '#1e293b', color: '#93c5fd' }}>
                      <th style={th}>Mes</th>
                      <th style={{ ...th, textAlign: 'right' }}>Pagado/Abonado (Bs.)</th>
                      <th style={{ ...th, textAlign: 'center' }}>% Ret.</th>
                      <th style={{ ...th, textAlign: 'right' }}>Sustraendo (Bs.)</th>
                      <th style={{ ...th, textAlign: 'right' }}>ISLR Retenido (Bs.)</th>
                      <th style={{ ...th, textAlign: 'right' }}>Acum. Pagado (Bs.)</th>
                      <th style={{ ...th, textAlign: 'right' }}>Acum. Retenido (Bs.)</th>
                    </tr>
                  </thead>
                  <tbody>
                    {(detalleArcVista.meses || []).map((m) => (
                      <tr key={m.mes} style={{ borderTop: '1px solid #1f2937' }}>
                        <td style={td}>{m.nombreMes}</td>
                        <td style={{ ...td, textAlign: 'right' }}>{formatearMonto(m.montoPagadoAbonadoBs)}</td>
                        <td style={{ ...td, textAlign: 'center' }}>{m.porcentajePromedioODetalle}</td>
                        <td style={{ ...td, textAlign: 'right' }}>{formatearMonto(m.sustraendoBs)}</td>
                        <td style={{ ...td, textAlign: 'right', fontWeight: 'bold' }}>{formatearMonto(m.impuestoRetenidoBs)}</td>
                        <td style={{ ...td, textAlign: 'right' }}>{formatearMonto(m.acumuladoPagadoBs)}</td>
                        <td style={{ ...td, textAlign: 'right', color: '#86efac', fontWeight: 'bold' }}>{formatearMonto(m.acumuladoRetenidoBs)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </div>
      )}
    </div>
  );
}




