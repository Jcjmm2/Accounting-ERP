import { esFechaAnteriorAVen, fmt2, fmtBs, num } from '../../Utils/posCore';

export default function BannerRefacturacionNC({
  notaCredito,
  tasaDia,
  usarTasaHistorica,
  onChangeUsarTasaHistorica,
  esSupervisor,
  usernameSupervisor,
  onChangeUsernameSupervisor,
  claveSupervisor,
  onChangeClaveSupervisor,
  onDesvincular
}) {
  if (!notaCredito) return null;
  const tasaOrig = num(notaCredito.tasaOrigen);
  const tasaHoy = num(tasaDia);
  const fechaDifiere = esFechaAnteriorAVen(notaCredito.fechaOrigen);

  return (
    <div style={{ background: '#172554', border: '1px solid #3b82f6', borderRadius: '10px', padding: '10px 12px', marginBottom: '10px', color: '#e2e8f0', fontSize: '0.78rem' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '8px' }}>
        <div>
          <b style={{ color: '#93c5fd', fontSize: '0.86rem' }}>
            🔁 Re-facturación vinculada a NC #{notaCredito.numeroFactura}
          </b>
          <span style={{ marginLeft: '10px', color: '#cbd5e1' }}>
            Saldo en Caja: <b style={{ color: '#34d399' }}>${fmt2(notaCredito.montoUSD)} USD</b> / <b>{fmtBs(notaCredito.montoVES)} Bs.</b>
            {' '}({notaCredito.metodoPago})
          </span>
        </div>
        <button
          type="button"
          onClick={onDesvincular}
          style={{ background: '#0f172a', color: '#94a3b8', border: '1px solid #334155', borderRadius: '6px', padding: '4px 10px', cursor: 'pointer', fontSize: '0.73rem' }}
        >
          ✖ Desvincular NC
        </button>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(260px, 1fr))', gap: '8px' }}>
        <label style={{
          display: 'flex', alignItems: 'flex-start', gap: '8px', cursor: 'pointer',
          padding: '8px', borderRadius: '7px',
          background: !usarTasaHistorica ? '#052e16' : '#0f172a',
          border: '1px solid ' + (!usarTasaHistorica ? '#10b981' : '#334155')
        }}>
          <input
            type="radio"
            name={`tasa-refact-${notaCredito.ventaId}`}
            checked={!usarTasaHistorica}
            onChange={() => onChangeUsarTasaHistorica(false)}
            style={{ marginTop: '2px' }}
          />
          <div>
            <b style={{ color: '#34d399' }}>📅 Tasa BCV vigente del día ({tasaHoy.toFixed(4)} Bs./$) — Recomendado SENIAT</b>
            <div style={{ fontSize: '0.71rem', color: '#94a3b8', marginTop: '2px' }}>
              Si el pago es en divisas (EFECTIVO_USD / Zelle), la variación en Bs. contra la NC se ajusta automáticamente en Diferencial Cambiario dejando Caja en 0,00.
            </div>
          </div>
        </label>

        <label style={{
          display: 'flex', alignItems: 'flex-start', gap: '8px', cursor: 'pointer',
          padding: '8px', borderRadius: '7px',
          background: usarTasaHistorica ? '#422006' : '#0f172a',
          border: '1px solid ' + (usarTasaHistorica ? '#f59e0b' : '#334155')
        }}>
          <input
            type="radio"
            name={`tasa-refact-${notaCredito.ventaId}`}
            checked={usarTasaHistorica}
            onChange={() => onChangeUsarTasaHistorica(true)}
            style={{ marginTop: '2px' }}
          />
          <div>
            <b style={{ color: '#fbbf24' }}>🔒 Tasa Histórica del documento original ({tasaOrig.toFixed(4)} Bs./$)</b>
            <div style={{ fontSize: '0.71rem', color: '#cbd5e1', marginTop: '2px' }}>
              Recalcula el carrito en vivo a {tasaOrig.toFixed(4)} Bs./$ para cerrar Caja exactamente en 0,00 USD y 0,00 Bs.
            </div>
          </div>
        </label>
      </div>

      {usarTasaHistorica && fechaDifiere && (
        <div style={{ marginTop: '8px', background: '#451a03', border: '1px solid #f59e0b', borderRadius: '7px', padding: '8px 10px', color: '#fde68a', fontSize: '0.74rem' }}>
          <div style={{ fontWeight: 'bold', marginBottom: esSupervisor ? '0' : '6px' }}>
            ⚠️ Advertencia tributaria: La fecha del documento original difiere de hoy (BCV). Usar tasa histórica requiere autorización de Supervisor{esSupervisor ? ' (autorizado por tu rol Admin)' : ''}.
          </div>
          {!esSupervisor && (
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
              <input
                value={usernameSupervisor}
                onChange={(e) => onChangeUsernameSupervisor(e.target.value)}
                placeholder="Usuario Supervisor (opcional)"
                style={{ background: '#0f172a', color: '#e2e8f0', border: '1px solid #78350f', borderRadius: '5px', padding: '5px 8px', fontSize: '0.74rem' }}
              />
              <input
                type="password"
                value={claveSupervisor}
                onChange={(e) => onChangeClaveSupervisor(e.target.value)}
                placeholder="Clave de Supervisor *"
                style={{ background: '#0f172a', color: '#e2e8f0', border: '1px solid #78350f', borderRadius: '5px', padding: '5px 8px', fontSize: '0.74rem' }}
              />
            </div>
          )}
        </div>
      )}
    </div>
  );
}
