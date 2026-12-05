import './fiscalFormStyles.css';

export const labelFiscal = {
  display: 'block',
  fontSize: '0.75rem',
  fontWeight: 600,
  color: '#94a3b8',
  marginBottom: '6px',
  whiteSpace: 'nowrap',
  overflow: 'hidden',
  textOverflow: 'ellipsis'
};

export const controlFiscal = {
  width: '100%',
  height: '38px',
  boxSizing: 'border-box',
  background: '#0f172a',
  color: '#f8fafc',
  border: '1px solid #334155',
  borderRadius: '8px',
  padding: '0 10px',
  fontSize: '0.84rem',
  outline: 'none'
};

export const grid12 = {
  display: 'grid',
  gridTemplateColumns: 'repeat(12, minmax(0, 1fr))',
  gap: '12px',
  alignItems: 'end'
};

export const botonIconoInline = {
  height: '38px',
  minWidth: '38px',
  display: 'inline-flex',
  alignItems: 'center',
  justifyContent: 'center',
  borderRadius: '8px',
  border: 'none',
  cursor: 'pointer',
  fontWeight: 'bold'
};

export const barraPieFormulario = {
  borderTop: '1px solid #334155',
  paddingTop: '14px',
  marginTop: '14px',
  display: 'flex',
  justifyContent: 'space-between',
  alignItems: 'center',
  flexWrap: 'wrap',
  gap: '12px'
};
