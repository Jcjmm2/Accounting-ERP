import { useState, useEffect } from 'react';
import {
  PREFIJOS_FISCALES,
  PREFIJOS_SOLO_RIF,
  calcularDvRif,
  descomponerDocumento,
  validarDocumentoFiscal
} from '../../Utils/identificacionFiscal';

/**
 * Input estandarizado de RIF / Cédula venezolana con validación SENIAT Módulo 11.
 */
export default function InputIdentificacionFiscal({
  value = '',
  tipoIdentificacion = 'RIF',
  onChange,
  permitirSoloCedula = false,
  permitirClienteEventual = false,
  disabled = false,
  tema = 'light',
  label = null
}) {
  const [partes, setPartes] = useState(() =>
    descomponerDocumento(value, tipoIdentificacion, permitirSoloCedula)
  );

  // Sincroniza cuando el padre cambia externamente el documento (ej. al abrir edición o limpiar)
  useEffect(() => {
    const actualCanon = partes.tipoIdentificacion === 'CI'
      ? `${partes.prefijo}${partes.numero}`
      : `${partes.prefijo}${partes.numero ? partes.numero.padStart(8, '0') : ''}${partes.dv}`;
    const extLimpio = String(value ?? '').replace(/[\s.-]/g, '').toUpperCase();
    const extTipo = String(tipoIdentificacion || 'RIF').toUpperCase();
    if (extLimpio !== actualCanon || (permitirSoloCedula && !PREFIJOS_SOLO_RIF.includes(partes.prefijo) && extTipo !== partes.tipoIdentificacion)) {
      setPartes(descomponerDocumento(value, tipoIdentificacion, permitirSoloCedula));
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value, tipoIdentificacion]);

  const emitir = (sigPartes) => {
    setPartes(sigPartes);
    const res = validarDocumentoFiscal({
      tipoIdentificacion: sigPartes.tipoIdentificacion,
      prefijo: sigPartes.prefijo,
      numero: sigPartes.numero,
      dv: sigPartes.dv,
      exigirRif: !permitirSoloCedula,
      permitirClienteEventual
    });
    if (typeof onChange === 'function') {
      onChange({
        ...res,
        rawCanonicoParcial: sigPartes.tipoIdentificacion === 'CI'
          ? `${sigPartes.prefijo}${sigPartes.numero}`
          : `${sigPartes.prefijo}${sigPartes.numero}${sigPartes.dv}`
      });
    }
  };

  const puedeElegirCi = permitirSoloCedula && !PREFIJOS_SOLO_RIF.includes(partes.prefijo);
  const modoActual = puedeElegirCi && partes.tipoIdentificacion === 'CI' ? 'CI' : 'RIF';

  const validacion = validarDocumentoFiscal({
    tipoIdentificacion: modoActual,
    prefijo: partes.prefijo,
    numero: partes.numero,
    dv: partes.dv,
    exigirRif: !permitirSoloCedula,
    permitirClienteEventual
  });

  const handleNumeroChange = (rawInput) => {
    const val = String(rawInput ?? '').toUpperCase();
    // Si pega un RIF completo con letra o guion (ej. J-29931833-7 / V057002669), lo descompone
    if (/^[VEJGPC]/i.test(val.trim()) || /^\d+-\d$/.test(val.trim())) {
      const textoConPref = /^[VEJGPC]/i.test(val.trim()) ? val.trim() : `${partes.prefijo}-${val.trim()}`;
      const desc = descomponerDocumento(textoConPref, modoActual, permitirSoloCedula);
      emitir(desc);
      return;
    }
    const soloDigitos = val.replace(/\D/g, '').slice(0, 8);
    emitir({ ...partes, tipoIdentificacion: modoActual, numero: soloDigitos });
  };

  const oscuro = tema === 'dark';
  const estiloCtrl = oscuro
    ? {
        background: '#0b1220',
        color: '#e2e8f0',
        border: '1px solid #334155',
        borderRadius: '6px',
        padding: '7px 8px',
        fontSize: '0.82rem',
        boxSizing: 'border-box'
      }
    : {
        background: '#ffffff',
        color: '#0f172a',
        border: '1px solid #cbd5e1',
        borderRadius: '8px',
        padding: '8px 9px',
        fontSize: '0.85rem',
        boxSizing: 'border-box'
      };

  const dvCalculadoCi = (modoActual === 'CI' && partes.numero.length >= 6 && ['V', 'E'].includes(partes.prefijo))
    ? calcularDvRif(partes.prefijo, partes.numero)
    : null;

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '5px' }}>
      {(label || puedeElegirCi) && (
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '6px', flexWrap: 'wrap' }}>
          {label && (
            <span style={{ fontSize: '0.72rem', fontWeight: 700, color: oscuro ? '#94a3b8' : '#475569' }}>
              {label}
            </span>
          )}
          {puedeElegirCi && !disabled && (
            <div style={{ display: 'inline-flex', borderRadius: '6px', overflow: 'hidden', border: `1px solid ${oscuro ? '#334155' : '#cbd5e1'}` }}>
              {[
                { val: 'RIF', txt: 'RIF' },
                { val: 'CI', txt: 'Solo Cédula (CI)' }
              ].map((op) => {
                const activo = modoActual === op.val;
                return (
                  <button
                    key={op.val}
                    type="button"
                    onClick={() => emitir({
                      ...partes,
                      tipoIdentificacion: op.val,
                      dv: op.val === 'CI' ? '' : partes.dv
                    })}
                    style={{
                      padding: '2px 8px',
                      fontSize: '0.68rem',
                      fontWeight: 700,
                      border: 'none',
                      cursor: 'pointer',
                      background: activo ? '#2563eb' : (oscuro ? '#1e293b' : '#f1f5f9'),
                      color: activo ? '#ffffff' : (oscuro ? '#94a3b8' : '#475569')
                    }}
                  >
                    {op.txt}
                  </button>
                );
              })}
            </div>
          )}
        </div>
      )}

      <div style={{ display: 'flex', gap: '6px', alignItems: 'center' }}>
        <select
          value={partes.prefijo}
          disabled={disabled}
          aria-label="Prefijo fiscal"
          onChange={(e) => {
            const np = e.target.value;
            const nuevoTipo = PREFIJOS_SOLO_RIF.includes(np) ? 'RIF' : modoActual;
            emitir({ ...partes, prefijo: np, tipoIdentificacion: nuevoTipo });
          }}
          style={{ ...estiloCtrl, width: '64px', fontWeight: 'bold', textAlign: 'center', flexShrink: 0 }}
        >
          {PREFIJOS_FISCALES.map((p) => (
            <option key={p} value={p}>{p}</option>
          ))}
        </select>

        <input
          type="text"
          inputMode="numeric"
          disabled={disabled}
          value={partes.numero}
          onChange={(e) => handleNumeroChange(e.target.value)}
          placeholder={modoActual === 'CI' ? '16222200' : '05700266'}
          style={{
            ...estiloCtrl,
            flex: 1,
            minWidth: 0,
            fontFamily: 'monospace',
            letterSpacing: '0.04em',
            borderColor: (partes.numero && !validacion.valido) ? '#ef4444' : estiloCtrl.borderColor
          }}
        />

        {modoActual === 'RIF' && (
          <>
            <span style={{ color: oscuro ? '#64748b' : '#94a3b8', fontWeight: 'bold' }}>-</span>
            <input
              type="text"
              inputMode="numeric"
              maxLength={1}
              disabled={disabled}
              aria-label="Dígito verificador"
              value={partes.dv}
              onChange={(e) => emitir({
                ...partes,
                tipoIdentificacion: 'RIF',
                dv: e.target.value.replace(/\D/g, '').slice(0, 1)
              })}
              placeholder="DV"
              style={{
                ...estiloCtrl,
                width: '48px',
                textAlign: 'center',
                fontWeight: 'bold',
                fontFamily: 'monospace',
                flexShrink: 0,
                borderColor: (partes.numero && !validacion.valido) ? '#ef4444' : estiloCtrl.borderColor
              }}
            />
          </>
        )}
      </div>

      {partes.numero && !validacion.valido && (
        <div style={{
          background: oscuro ? '#450a0a' : '#fef2f2',
          border: '1px solid #ef4444',
          color: oscuro ? '#fecaca' : '#991b1b',
          borderRadius: '6px',
          padding: '6px 8px',
          fontSize: '0.72rem',
          lineHeight: 1.35,
          display: 'flex',
          flexDirection: 'column',
          gap: '4px'
        }}>
          <span>⚠️ {validacion.error}</span>
          {!disabled && modoActual === 'RIF' && validacion.dvSugerido != null && (
            <button
              type="button"
              onClick={() => emitir({ ...partes, tipoIdentificacion: 'RIF', dv: String(validacion.dvSugerido) })}
              style={{
                alignSelf: 'flex-start',
                background: '#dc2626',
                color: '#fff',
                border: 'none',
                borderRadius: '5px',
                padding: '3px 8px',
                fontSize: '0.7rem',
                fontWeight: 'bold',
                cursor: 'pointer'
              }}
              title="Verifique contra el comprobante físico del SENIAT antes de confirmar"
            >
              Usar DV {validacion.dvSugerido} (verificar en comprobante)
            </button>
          )}
        </div>
      )}

      {partes.numero && validacion.valido && (
        <div style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          gap: '6px',
          flexWrap: 'wrap',
          fontSize: '0.7rem',
          color: oscuro ? '#34d399' : '#15803d'
        }}>
          <span>✅ {validacion.formateado}</span>
          {!disabled && modoActual === 'CI' && dvCalculadoCi != null && (
            <button
              type="button"
              onClick={() => emitir({
                ...partes,
                tipoIdentificacion: 'RIF',
                dv: String(dvCalculadoCi)
              })}
              style={{
                background: 'transparent',
                border: `1px solid ${oscuro ? '#334155' : '#cbd5e1'}`,
                color: oscuro ? '#93c5fd' : '#2563eb',
                borderRadius: '5px',
                padding: '2px 7px',
                fontSize: '0.67rem',
                cursor: 'pointer'
              }}
            >
              Convertir a RIF ({partes.prefijo}-{partes.numero.padStart(8, '0')}-{dvCalculadoCi})
            </button>
          )}
        </div>
      )}
    </div>
  );
}
