/**
 * Banner de alerta para colisiones de facturas duplicadas en Compras y Gastos.
 */
export default function AlertaDuplicadoFiscal({
  verificando = false,
  estadoDuplicado = null,
  confirmarMaquinaDistinta = false,
  onToggleConfirmarMaquinaDistinta
}) {
  if (verificando) {
    return (
      <div style={{
        background: '#1e293b',
        border: '1px solid #475569',
        color: '#94a3b8',
        padding: '7px 11px',
        borderRadius: '8px',
        fontSize: '0.76rem',
        marginBottom: '12px'
      }}>
        🔍 Verificando si el N° de factura / control ya fue registrado para este proveedor…
      </div>
    );
  }

  if (!estadoDuplicado?.existeExacto && !estadoDuplicado?.esAlertaMismoNumeroDistintoControl) {
    return null;
  }

  if (estadoDuplicado.existeExacto) {
    return (
      <div style={{
        background: '#450a0a',
        border: '1px solid #ef4444',
        color: '#fecaca',
        padding: '10px 13px',
        borderRadius: '8px',
        fontSize: '0.8rem',
        marginBottom: '12px',
        fontWeight: 600,
        lineHeight: 1.45
      }}>
        {estadoDuplicado.mensaje}
      </div>
    );
  }

  return (
    <div style={{
      background: '#422006',
      border: '1px solid #f59e0b',
      color: '#fde68a',
      padding: '10px 13px',
      borderRadius: '8px',
      fontSize: '0.79rem',
      marginBottom: '12px',
      lineHeight: 1.45
    }}>
      <div style={{ fontWeight: 600, marginBottom: '6px' }}>{estadoDuplicado.mensaje}</div>
      {typeof onToggleConfirmarMaquinaDistinta === 'function' && (
        <label style={{ display: 'inline-flex', alignItems: 'center', gap: '7px', cursor: 'pointer', color: '#fef3c7', fontWeight: 'bold' }}>
          <input
            type="checkbox"
            checked={confirmarMaquinaDistinta}
            onChange={(e) => onToggleConfirmarMaquinaDistinta(e.target.checked)}
          />
          Confirmo que corresponde a otra máquina/caja fiscal distinta y deseo continuar
        </label>
      )}
    </div>
  );
}
