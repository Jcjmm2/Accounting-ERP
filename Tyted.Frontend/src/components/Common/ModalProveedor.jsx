import { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import InputIdentificacionFiscal from './InputIdentificacionFiscal';
import SelectorCuentaContable from './SelectorCuentaContable';
import {
  normalizarMayusculas,
  descomponerDocumento,
  validarDocumentoFiscal
} from '../../Utils/identificacionFiscal';

const FORM_INICIAL = {
  codigoProv: 0,
  rif: '',
  razonsocial: '',
  direccion: '',
  contacto: '',
  telefono: '',
  email: '',
  personaISLR: 'PJD',
  esExentoIslr: false,
  esRadioemisora: false,
  condicionIva: 'Ordinario',
  porcentajeRetencionIvaHabitual: '',
  conceptoIslrSugeridoId: '',
  diasCredito: 15,
  cuentaContableCxpId: '',
  cuentaasociadaconta: '',
  activo: true
};

const personaPorPrefijo = (rif) => {
  const pref = String(rif || '').trim().toUpperCase()[0];
  return (pref === 'V' || pref === 'E') ? 'PNR' : 'PJD';
};

export default function ModalProveedor({
  abierto,
  proveedor = null,
  empresaId,
  tema = 'light',
  onCerrar,
  onGuardado
}) {
  const { API_URL, empresaActiva } = useContext(ConfigContext);
  const dark = tema === 'dark';
  const esEmpresaEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');
  const tasaRetencionEmpresa = Number(empresaActiva?.tasaRetencionIvaDefecto) || 75;

  const [formData, setFormData] = useState(FORM_INICIAL);
  const [conceptosIslr, setConceptosIslr] = useState([]);
  const [guardando, setGuardando] = useState(false);

  const editando = Boolean(proveedor?.codigoProv > 0);

  const getAuthHeaders = (json = true) => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token');
    const h = { Authorization: `Bearer ${token}` };
    if (json) h['Content-Type'] = 'application/json';
    return h;
  };

  useEffect(() => {
    if (!abierto) return;
    if (proveedor) {
      setFormData({
        codigoProv: proveedor.codigoProv || 0,
        rif: proveedor.rif || '',
        razonsocial: proveedor.razonsocial || '',
        direccion: proveedor.direccion ?? '',
        contacto: proveedor.contacto ?? '',
        telefono: proveedor.telefono ?? '',
        email: proveedor.email ?? '',
        personaISLR: proveedor.personaISLR || personaPorPrefijo(proveedor.rif),
        esExentoIslr: Boolean(proveedor.esExentoIslr),
        esRadioemisora: Boolean(proveedor.esRadioemisora),
        condicionIva: proveedor.condicionIva || 'Ordinario',
        porcentajeRetencionIvaHabitual:
          proveedor.porcentajeRetencionIvaHabitual === null || proveedor.porcentajeRetencionIvaHabitual === undefined
            ? ''
            : String(proveedor.porcentajeRetencionIvaHabitual),
        conceptoIslrSugeridoId: proveedor.conceptoIslrSugeridoId ? String(proveedor.conceptoIslrSugeridoId) : '',
        diasCredito: Number.isFinite(Number(proveedor.diasCredito)) ? Number(proveedor.diasCredito) : 15,
        cuentaContableCxpId: proveedor.cuentaContableCxpId ? String(proveedor.cuentaContableCxpId) : '',
        cuentaasociadaconta: proveedor.cuentaasociadaconta ?? '',
        activo: proveedor.activo !== false
      });
    } else {
      setFormData(FORM_INICIAL);
    }
  }, [abierto, proveedor]);

  useEffect(() => {
    if (!abierto || !empresaId) return;
    fetch(`${API_URL}/conceptos-operacionales?empresaId=${empresaId}&tipo=ISLR`, {
      headers: getAuthHeaders(false)
    })
      .then((r) => (r.ok ? r.json() : []))
      .then((d) => setConceptosIslr(Array.isArray(d) ? d : (d?.$values || [])))
      .catch(() => setConceptosIslr([]));
  }, [abierto, empresaId, API_URL]);

  if (!abierto) return null;

  const panelBg = dark ? '#1e293b' : '#ffffff';
  const textColor = dark ? '#f8fafc' : '#0f172a';
  const subText = dark ? '#94a3b8' : '#475569';
  const secBg = dark ? '#0f172a' : '#f8fafc';
  const secBorder = dark ? '#334155' : '#cbd5e1';
  const inputStyle = {
    width: '100%',
    boxSizing: 'border-box',
    padding: '8px 10px',
    borderRadius: '6px',
    border: `1px solid ${dark ? '#475569' : '#cbd5e1'}`,
    background: dark ? '#0f172a' : '#ffffff',
    color: textColor,
    fontSize: '0.86rem'
  };
  const labelStyle = {
    display: 'block',
    fontSize: '0.77rem',
    fontWeight: 700,
    color: subText,
    marginBottom: '4px'
  };

  const enviarSolicitud = async (confirmarCambioRifConHistorial = false) => {
    const razonNorm = normalizarMayusculas(formData.razonsocial);
    const dirNorm = normalizarMayusculas(formData.direccion);
    const contactoNorm = normalizarMayusculas(formData.contacto);

    if (!razonNorm) {
      alert('⚠️ La Razón Social es obligatoria.');
      return;
    }
    if (!dirNorm) {
      alert('⚠️ La Dirección Fiscal es obligatoria para emitir comprobantes de retención SENIAT (Providencia SNAT/2025/000054).');
      return;
    }
    const partes = descomponerDocumento(formData.rif, 'RIF', false);
    const validDoc = validarDocumentoFiscal({ ...partes, tipoIdentificacion: 'RIF', exigirRif: true });
    if (!validDoc.valido) {
      alert(`⚠️ ${validDoc.error}`);
      return;
    }

    const emailLimpio = String(formData.email || '').trim();
    if (emailLimpio && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(emailLimpio)) {
      alert('⚠️ El formato del correo electrónico no es válido.');
      return;
    }

    const dias = Number(formData.diasCredito);
    if (!Number.isFinite(dias) || dias < 0 || dias > 365) {
      alert('⚠️ Los días de crédito deben estar entre 0 y 365.');
      return;
    }

    const payload = {
      codigoProv: editando ? formData.codigoProv : 0,
      empresaId,
      rif: validDoc.canonico,
      razonsocial: razonNorm,
      direccion: dirNorm,
      contacto: contactoNorm || null,
      telefono: String(formData.telefono || '').trim() || null,
      email: emailLimpio || null,
      personaISLR: formData.personaISLR || personaPorPrefijo(validDoc.canonico),
      esExentoIslr: Boolean(formData.esExentoIslr),
      esRadioemisora: Boolean(formData.esRadioemisora),
      condicionIva: formData.condicionIva || 'Ordinario',
      porcentajeRetencionIvaHabitual:
        !esEmpresaEspecial && !editando
          ? null
          : (formData.porcentajeRetencionIvaHabitual === '' ? null : Number(formData.porcentajeRetencionIvaHabitual)),
      conceptoIslrSugeridoId: formData.conceptoIslrSugeridoId ? Number(formData.conceptoIslrSugeridoId) : null,
      diasCredito: dias,
      cuentaContableCxpId: formData.cuentaContableCxpId ? Number(formData.cuentaContableCxpId) : null,
      cuentaasociadaconta: String(formData.cuentaasociadaconta || '').trim() || null,
      activo: formData.activo !== false,
      confirmarCambioRifConHistorial
    };

    setGuardando(true);
    try {
      const res = await fetch(
        editando ? `${API_URL}/Proveedores/${formData.codigoProv}` : `${API_URL}/Proveedores`,
        {
          method: editando ? 'PUT' : 'POST',
          headers: getAuthHeaders(true),
          body: JSON.stringify(payload)
        }
      );

      const data = await res.json().catch(() => null);
      if (res.status === 409 && data?.requiereConfirmacionSupervisor && !confirmarCambioRifConHistorial) {
        setGuardando(false);
        if (window.confirm(`⚠️ ${data.message}\n\n¿Desea confirmar la corrección del RIF como Administrador?`)) {
          await enviarSolicitud(true);
        }
        return;
      }

      if (!res.ok) {
        alert(`❌ ${data?.message || 'No se pudo guardar el proveedor.'}`);
        return;
      }

      const guardado = data || payload;
      alert(editando ? '✅ Proveedor actualizado correctamente.' : '✅ Proveedor registrado correctamente.');
      onGuardado?.(guardado);
    } catch (err) {
      console.error('Error guardando proveedor:', err);
      alert('❌ Error de conexión guardando proveedor.');
    } finally {
      setGuardando(false);
    }
  };

  const manejarRifCambio = (res) => {
    const rifNuevo = res.valido ? res.canonico : res.rawCanonicoParcial;
    const pref = String(rifNuevo || res.prefijo || '').toUpperCase()[0];
    setFormData((prev) => {
      const curPersona = prev.personaISLR;
      let nextPersona = curPersona;
      if (pref === 'V' || pref === 'E') {
        if (!curPersona || curPersona === 'PJD' || curPersona === 'PJND') nextPersona = 'PNR';
      } else if (pref) {
        if (!curPersona || curPersona === 'PNR' || curPersona === 'PNNR') nextPersona = 'PJD';
      }
      return { ...prev, rif: rifNuevo, personaISLR: nextPersona };
    });
  };

  return (
    <div style={{
      position: 'fixed', inset: 0, background: 'rgba(2, 6, 23, 0.72)',
      display: 'flex', alignItems: 'center', justifyContent: 'center',
      zIndex: 1350, padding: '16px'
    }}>
      <div style={{
        background: panelBg, color: textColor, borderRadius: '12px',
        border: `1px solid ${secBorder}`, width: 'min(760px, 96vw)',
        maxHeight: '92vh', overflowY: 'auto', padding: '22px',
        boxShadow: '0 20px 40px rgba(0,0,0,0.4)'
      }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '14px', borderBottom: `1px solid ${secBorder}`, paddingBottom: '10px' }}>
          <h3 style={{ margin: 0, fontSize: '1.08rem' }}>
            {editando ? `✏️ Editar Proveedor #${formData.codigoProv}` : '🤝 Nuevo Proveedor (Ficha Fiscal SENIAT)'}
          </h3>
          <button type="button" onClick={onCerrar} style={{ background: 'transparent', border: 'none', color: subText, fontSize: '1.2rem', cursor: 'pointer', fontWeight: 700 }}>✕</button>
        </div>

        <form onSubmit={(e) => { e.preventDefault(); enviarSolicitud(false); }} style={{ display: 'grid', gap: '14px' }}>
          {/* SECCIÓN 1: IDENTIDAD SENIAT */}
          <div style={{ background: secBg, border: `1px solid ${secBorder}`, borderRadius: '10px', padding: '14px' }}>
            <div style={{ fontSize: '0.78rem', fontWeight: 800, color: dark ? '#34d399' : '#0f766e', marginBottom: '10px', textTransform: 'uppercase' }}>
              1. Identidad Fiscal SENIAT
            </div>
            <div style={{ display: 'grid', gap: '10px' }}>
              <InputIdentificacionFiscal
                label="RIF (Módulo 11 obligatorio) *"
                value={formData.rif}
                tipoIdentificacion="RIF"
                permitirSoloCedula={false}
                tema={tema}
                onChange={manejarRifCambio}
              />
              <div>
                <label style={labelStyle}>Razón Social / Nombre Completo *</label>
                <input
                  type="text"
                  required
                  value={formData.razonsocial}
                  onChange={(e) => setFormData((prev) => ({ ...prev, razonsocial: e.target.value.toUpperCase() }))}
                  onBlur={(e) => setFormData((prev) => ({ ...prev, razonsocial: normalizarMayusculas(e.target.value) }))}
                  placeholder="EJ: DROGUERÍA CENTRAL, C.A."
                  style={inputStyle}
                />
              </div>
              <div>
                <label style={labelStyle}>
                  Dirección Fiscal * <small style={{ fontWeight: 500 }}>(Requisito Providencia SNAT/2025/000054 en Comprobante Ret. IVA)</small>
                </label>
                <input
                  type="text"
                  required
                  value={formData.direccion}
                  onChange={(e) => setFormData((prev) => ({ ...prev, direccion: e.target.value.toUpperCase() }))}
                  onBlur={(e) => setFormData((prev) => ({ ...prev, direccion: normalizarMayusculas(e.target.value) }))}
                  placeholder="AV. PRINCIPAL, EDIF..., CIUDAD, ESTADO"
                  style={inputStyle}
                />
              </div>
              <div>
                <label style={labelStyle}>Persona de Contacto</label>
                <input
                  type="text"
                  value={formData.contacto}
                  onChange={(e) => setFormData((prev) => ({ ...prev, contacto: e.target.value.toUpperCase() }))}
                  onBlur={(e) => setFormData((prev) => ({ ...prev, contacto: normalizarMayusculas(e.target.value) }))}
                  placeholder="NOMBRE DEL CONTACTO / EJECUTIVO"
                  style={inputStyle}
                />
              </div>
            </div>
          </div>

          {/* SECCIÓN 2: PERFIL TRIBUTARIO (IVA / ISLR) */}
          <div style={{ background: secBg, border: `1px solid ${secBorder}`, borderRadius: '10px', padding: '14px' }}>
            <div style={{ fontSize: '0.78rem', fontWeight: 800, color: dark ? '#60a5fa' : '#1d4ed8', marginBottom: '10px', textTransform: 'uppercase' }}>
              2. Perfil Tributario (IVA / ISLR Decreto 1.808)
            </div>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))', gap: '10px' }}>
              <div>
                <label style={labelStyle}>Tipo de Persona (ISLR) *</label>
                <select
                  value={formData.personaISLR}
                  onChange={(e) => setFormData((prev) => ({ ...prev, personaISLR: e.target.value }))}
                  style={inputStyle}
                >
                  <option value="PNR">PNR — Persona Natural Residente</option>
                  <option value="PNNR">PNNR — Persona Natural No Residente</option>
                  <option value="PJD">PJD — Persona Jurídica Domiciliada</option>
                  <option value="PJND">PJND — Persona Jurídica No Domiciliada</option>
                </select>
              </div>
              <div>
                <label style={labelStyle}>Condición frente al IVA</label>
                <select
                  value={formData.condicionIva}
                  onChange={(e) => setFormData((prev) => ({ ...prev, condicionIva: e.target.value }))}
                  style={inputStyle}
                >
                  <option value="Ordinario">Contribuyente Ordinario</option>
                  <option value="Especial">Contribuyente Especial</option>
                  <option value="Formal">Contribuyente Formal</option>
                  <option value="EntePublico">Ente Público / Exento</option>
                </select>
              </div>
              {esEmpresaEspecial && (
                <div>
                  <label style={labelStyle}>% Retención IVA Habitual</label>
                  <select
                    value={formData.porcentajeRetencionIvaHabitual}
                    onChange={(e) => setFormData((prev) => ({ ...prev, porcentajeRetencionIvaHabitual: e.target.value }))}
                    style={inputStyle}
                  >
                    <option value="">Según regla de la empresa ({tasaRetencionEmpresa}%)</option>
                    <option value="0">0% — Excluido Art. 3 / No retener</option>
                    <option value="75">75% — General SPE</option>
                    <option value="100">100% — Especial / Omisión deberes</option>
                  </select>
                </div>
              )}
              <div>
                <label style={labelStyle}>Concepto ISLR Sugerido (Decreto 1.808)</label>
                <select
                  value={formData.conceptoIslrSugeridoId}
                  onChange={(e) => setFormData((prev) => ({ ...prev, conceptoIslrSugeridoId: e.target.value }))}
                  style={inputStyle}
                >
                  <option value="">— Sin predeterminar —</option>
                  {conceptosIslr.map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.codigoInterno ? `${c.codigoInterno} · ` : ''}[{c.codigoSeniat || 'S/C'}] {c.nombreConcepto} ({c.tipoPersona} · {c.esTarifa2 ? 'Tarifa 2' : `${c.porcentajeRetencion}%`})
                    </option>
                  ))}
                </select>
              </div>
              <div style={{ gridColumn: '1 / -1', display: 'flex', gap: '18px', flexWrap: 'wrap', paddingTop: '6px' }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: '7px', fontSize: '0.8rem', fontWeight: 700, color: formData.esExentoIslr ? '#fbbf24' : textColor, cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    checked={Boolean(formData.esExentoIslr)}
                    onChange={(e) => setFormData((prev) => ({ ...prev, esExentoIslr: e.target.checked }))}
                  />
                  🛡️ Exento de retención ISLR (entes públicos, fundaciones calificadas, bancos locales)
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '7px', fontSize: '0.8rem', fontWeight: 700, color: formData.esRadioemisora ? '#38bdf8' : textColor, cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    checked={Boolean(formData.esRadioemisora)}
                    onChange={(e) => setFormData((prev) => ({ ...prev, esRadioemisora: e.target.checked }))}
                  />
                  📻 Radioemisora (alícuota especial 3% PUB-04 en publicidad)
                </label>
              </div>
            </div>
          </div>

          {/* SECCIÓN 3: CONTACTO, CRÉDITO Y CONTABILIDAD */}
          <div style={{ background: secBg, border: `1px solid ${secBorder}`, borderRadius: '10px', padding: '14px' }}>
            <div style={{ fontSize: '0.78rem', fontWeight: 800, color: dark ? '#fbbf24' : '#b45309', marginBottom: '10px', textTransform: 'uppercase' }}>
              3. Contacto, Crédito y Cuenta Contable CxP
            </div>
            <div style={{ display: 'grid', gridTemplateColumns: '2fr 1fr 1fr', gap: '10px', marginBottom: '10px' }}>
              <div>
                <label style={labelStyle}>Correo Electrónico (Envío comprobantes)</label>
                <input
                  type="email"
                  value={formData.email}
                  onChange={(e) => setFormData((prev) => ({ ...prev, email: e.target.value }))}
                  placeholder="administracion@proveedor.com"
                  style={inputStyle}
                />
              </div>
              <div>
                <label style={labelStyle}>Teléfono</label>
                <input
                  type="text"
                  value={formData.telefono}
                  onChange={(e) => setFormData((prev) => ({ ...prev, telefono: e.target.value }))}
                  placeholder="0414-0000000"
                  style={inputStyle}
                />
              </div>
              <div>
                <label style={labelStyle}>Días Crédito</label>
                <input
                  type="number"
                  min="0"
                  max="365"
                  value={formData.diasCredito}
                  onChange={(e) => setFormData((prev) => ({ ...prev, diasCredito: e.target.value }))}
                  style={inputStyle}
                />
              </div>
            </div>
            <div>
              <label style={labelStyle}>Cuenta Contable CxP específica (opcional — vacío usa cuenta SISTEMA PROVEEDORES)</label>
              <SelectorCuentaContable
                empresaId={empresaId}
                API_URL={API_URL}
                getAuthHeaders={getAuthHeaders}
                value={formData.cuentaContableCxpId}
                onChange={(ctaId, ctaObj) => setFormData((prev) => ({
                  ...prev,
                  cuentaContableCxpId: ctaId ? String(ctaId) : '',
                  cuentaasociadaconta: ctaObj?.codigoCuenta || ''
                }))}
                placeholder="— Cuenta general PROVEEDORES (Conceptos SISTEMA) —"
                compacto={true}
              />
            </div>
          </div>

          <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end', marginTop: '4px' }}>
            <button type="button" onClick={onCerrar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px 18px', fontWeight: 700, cursor: 'pointer' }}>
              Cancelar
            </button>
            <button type="submit" disabled={guardando} style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px 22px', fontWeight: 700, cursor: guardando ? 'wait' : 'pointer', opacity: guardando ? 0.65 : 1 }}>
              {guardando ? '⏳ Guardando…' : (editando ? '💾 Actualizar Proveedor' : '💾 Guardar Proveedor')}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
