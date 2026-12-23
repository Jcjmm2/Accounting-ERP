import { useContext } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fmt } from './libroComprasHelpers';
import { fmtFechaCortaBcv } from './useTasaBcvPorFecha';
import { controlFiscal, grid12, labelFiscal } from '../../components/Fiscal/fiscalFormStyles';

export default function SelectorTasaYRetencionFiscal({
  fechaEmision,
  tasaHook,
  porcentajeRetencionIva,
  onChangePorcentajeRetencionIva,
  ivaTotalBs = 0,
  esCredito = false,
  onChangeEsCredito = null,
  fechaVencimiento = '',
  onChangeFechaVencimiento = null
}) {
  const { empresaActiva } = useContext(ConfigContext);
  const esEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');
  const pct = Number(porcentajeRetencionIva) || 0;
  const ivaNum = Number(ivaTotalBs) || 0;
  const montoRetenidoBs = ivaNum > 0 && pct > 0 ? Number((ivaNum * pct / 100).toFixed(2)) : 0;

  const {
    tasaBcv,
    setTasaBcv,
    infoTasaBcv,
    cargandoTasa,
    importandoBcv,
    avisoImportBcv,
    importarBcv
  } = tasaHook;

  return (
    <div style={{
      background: '#0f172a',
      border: '1px solid #334155',
      borderRadius: '10px',
      padding: '12px',
      marginBottom: '12px'
    }}>
      <div className="fiscal-grid" style={{ ...grid12, alignItems: 'start' }}>
        <div className="fiscal-span-3">
          <label style={labelFiscal}>
            Tasa BCV ({fmtFechaCortaBcv(fechaEmision)})
          </label>
          <input
            type="number"
            step="0.0001"
            min="0.0001"
            value={tasaBcv}
            onChange={(e) => setTasaBcv(e.target.value)}
            style={{ ...controlFiscal, borderColor: '#2563eb', fontWeight: 'bold' }}
          />
        </div>

        <div className="fiscal-span-4">
          <label style={labelFiscal}>Estado Tasa BCV Histórica</label>
          <div style={{ fontSize: '0.76rem', minHeight: '38px', display: 'flex', flexDirection: 'column', justifyContent: 'center', gap: '4px' }}>
            {cargandoTasa ? (
              <span style={{ color: '#94a3b8' }}>⏳ Consultando BCV del {fmtFechaCortaBcv(fechaEmision)}…</span>
            ) : infoTasaBcv?.encontrada && infoTasaBcv?.esFechaExacta ? (
              <span style={{ color: '#34d399', fontWeight: 700 }}>
                ✅ Oficial {fmtFechaCortaBcv(fechaEmision)}: {Number(infoTasaBcv.valorTasa).toFixed(4)} Bs./$
              </span>
            ) : infoTasaBcv?.encontrada ? (
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                <span style={{ color: '#fbbf24', fontWeight: 600 }}>
                  ⚠️ Previa ({fmtFechaCortaBcv(infoTasaBcv.fechaTasaAplicada)}: {Number(infoTasaBcv.valorTasa).toFixed(4)})
                </span>
                <button
                  type="button"
                  disabled={importandoBcv}
                  onClick={importarBcv}
                  style={{ background: '#d97706', color: '#fff', border: 'none', borderRadius: '6px', padding: '4px 8px', fontSize: '0.72rem', fontWeight: 'bold', cursor: 'pointer' }}
                >
                  {importandoBcv ? '⏳…' : '📥 Importar BCV'}
                </button>
              </div>
            ) : (
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                <span style={{ color: '#f87171', fontWeight: 600 }}>❌ Sin tasa registrada</span>
                <button
                  type="button"
                  disabled={importandoBcv}
                  onClick={importarBcv}
                  style={{ background: '#dc2626', color: '#fff', border: 'none', borderRadius: '6px', padding: '4px 8px', fontSize: '0.72rem', fontWeight: 'bold', cursor: 'pointer' }}
                >
                  {importandoBcv ? '⏳…' : '📥 Importar BCV'}
                </button>
              </div>
            )}
            {avisoImportBcv && <span style={{ color: '#cbd5e1', fontSize: '0.72rem' }}>{avisoImportBcv}</span>}
          </div>
        </div>

        <div className={onChangeEsCredito ? 'fiscal-span-3' : 'fiscal-span-5'}>
          <label style={labelFiscal}>
            Retención IVA {esEspecial ? '(Contribuyente Especial)' : '(Solo Contrib. Especial)'}
          </label>
          <select
            value={ivaNum <= 0 || !esEspecial ? 0 : pct}
            disabled={!esEspecial || ivaNum <= 0}
            onChange={(e) => onChangePorcentajeRetencionIva(Number(e.target.value))}
            style={{
              ...controlFiscal,
              opacity: (!esEspecial || ivaNum <= 0) ? 0.65 : 1,
              borderColor: (esEspecial && ivaNum > 0 && pct > 0) ? '#db2777' : '#334155'
            }}
          >
            <option value={0}>0% — Sin retención de IVA</option>
            <option value={75}>75% — Regla general SPE</option>
            <option value={100}>100% — Retención total IVA</option>
          </select>
          {esEspecial && (
            <div style={{ fontSize: '0.72rem', marginTop: '4px', color: ivaNum <= 0 ? '#94a3b8' : (pct > 0 ? '#f472b6' : '#fbbf24') }}>
              {ivaNum <= 0
                ? 'Documento exento (IVA 0,00 Bs.) — sin retención.'
                : pct > 0
                  ? `Retención automática al guardar: Bs. ${fmt(montoRetenidoBs)}`
                  : 'Se registrará con 0% (podrá emitirla luego o al pagar en CxP).'}
            </div>
          )}
        </div>

        {onChangeEsCredito && (
          <div className="fiscal-span-2">
            <label style={labelFiscal}>Condición de Pago</label>
            <div style={{ display: 'flex', gap: '4px' }}>
              {[
                { val: false, lbl: 'Contado' },
                { val: true, lbl: 'Crédito' }
              ].map((op) => (
                <button
                  key={String(op.val)}
                  type="button"
                  onClick={() => onChangeEsCredito(op.val)}
                  style={{
                    flex: 1,
                    height: '38px',
                    borderRadius: '8px',
                    border: '1px solid #334155',
                    cursor: 'pointer',
                    fontWeight: 'bold',
                    fontSize: '0.75rem',
                    background: esCredito === op.val ? (op.val ? '#d97706' : '#059669') : '#1e293b',
                    color: esCredito === op.val ? '#fff' : '#94a3b8'
                  }}
                >
                  {op.lbl}
                </button>
              ))}
            </div>
            {esCredito && onChangeFechaVencimiento && (
              <input
                type="date"
                value={fechaVencimiento}
                onChange={(e) => onChangeFechaVencimiento(e.target.value)}
                title="Fecha de vencimiento CxP"
                style={{ ...controlFiscal, height: '30px', marginTop: '4px', fontSize: '0.74rem' }}
              />
            )}
          </div>
        )}
      </div>
    </div>
  );
}
