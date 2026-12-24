using Microsoft.AspNetCore.Mvc;

namespace Tyted.FiscalAgent.Controllers;

[ApiController]
public class DiagnosticoController : ControllerBase
{
    [HttpGet("/diagnostico")]
    [Produces("text/html")]
    public ContentResult Index()
    {
        const string html = """
<!doctype html>
<html lang="es">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>Tyted · Diagnóstico Impresora Fiscal HKA80</title>
  <style>
    :root { color-scheme: dark; font-family: system-ui, -apple-system, Segoe UI, Roboto, sans-serif; }
    body { margin: 0; padding: 24px; background: #0f172a; color: #f8fafc; }
    .card { max-width: 820px; margin: 0 auto; background: #1e293b; border: 1px solid #334155; border-radius: 12px; padding: 20px; box-shadow: 0 10px 30px rgba(0,0,0,.35); }
    h1 { margin: 0 0 6px 0; font-size: 1.25rem; color: #38bdf8; }
    .sub { color: #94a3b8; font-size: 0.88rem; margin-bottom: 16px; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 10px; margin-bottom: 16px; }
    .kpi { background: #0f172a; border: 1px solid #334155; border-radius: 8px; padding: 10px 12px; }
    .kpi small { display: block; color: #94a3b8; font-size: 0.72rem; text-transform: uppercase; }
    .kpi strong { font-size: 0.98rem; color: #f8fafc; }
    .actions { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 14px; }
    button { border: 0; border-radius: 7px; padding: 9px 14px; font-weight: 600; cursor: pointer; font-size: 0.86rem; color: #fff; }
    .btn-blue { background: #2563eb; }
    .btn-teal { background: #0d9488; }
    .btn-green { background: #16a34a; }
    .btn-amber { background: #d97706; }
    .key-bar { display: flex; gap: 8px; align-items: center; margin-bottom: 14px; font-size: 0.82rem; color: #cbd5e1; }
    input { background: #0f172a; color: #f8fafc; border: 1px solid #475569; border-radius: 6px; padding: 6px 10px; font-size: 0.84rem; }
    pre { background: #020617; border: 1px solid #334155; border-radius: 8px; padding: 12px; overflow: auto; font-size: 0.78rem; color: #e2e8f0; max-height: 280px; }
    .ok { color: #34d399; }
    .bad { color: #f87171; }
  </style>
</head>
<body>
  <div class="card">
    <h1>Tyted Fiscal Agent · Diagnóstico FISCAT HKA80</h1>
    <div class="sub">Panel local de verificación y soporte técnico (<code>http://localhost:5180/diagnostico</code>)</div>

    <div class="key-bar">
      <label for="apiKey">X-Fiscal-Key (solo si configuró clave):</label>
      <input id="apiKey" type="password" placeholder="Opcional" />
    </div>

    <div class="actions">
      <button class="btn-blue" onclick="actualizarEstado()">Actualizar Estado</button>
      <button class="btn-teal" onclick="autodetectar()">Autodetectar Puerto COM</button>
      <button class="btn-green" onclick="imprimirPrueba()">Ticket No Fiscal de Prueba</button>
      <button class="btn-amber" onclick="destrabar()">Destrabar Documento Abierto (7)</button>
    </div>

    <div class="grid" id="kpis">
      <div class="kpi"><small>Puerto COM</small><strong id="kCom">-</strong></div>
      <div class="kpi"><small>RIF / Serial</small><strong id="kRif">-</strong></div>
      <div class="kpi"><small>Última Factura / Z</small><strong id="kFac">-</strong></div>
      <div class="kpi"><small>Papel / Tapa / Abierto</small><strong id="kFlags">-</strong></div>
    </div>

    <div id="msg" style="margin-bottom:10px; font-size:0.86rem;"></div>
    <pre id="raw">Consultando estado de la impresora fiscal...</pre>
  </div>

  <script>
    function headers() {
      const h = { 'Content-Type': 'application/json' };
      const k = document.getElementById('apiKey').value.trim();
      if (k) h['X-Fiscal-Key'] = k;
      return h;
    }
    async function callApi(url, method = 'GET', body = null) {
      const res = await fetch(url, { method, headers: headers(), body: body ? JSON.stringify(body) : undefined });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) throw new Error(data.message || ('HTTP ' + res.status));
      return data;
    }
    function setMsg(txt, ok = true) {
      const el = document.getElementById('msg');
      el.className = ok ? 'ok' : 'bad';
      el.textContent = txt;
    }
    async function actualizarEstado() {
      try {
        const d = await callApi('/api/fiscal/estado');
        document.getElementById('kCom').textContent = (d.puertoCom || '-') + (d.dryRun ? ' (DryRun)' : '');
        document.getElementById('kRif').textContent = (d.s1?.rif || '-') + ' · ' + (d.s1?.serial || '-');
        document.getElementById('kFac').textContent = (d.s1?.ultimaFactura || '-') + ' / Z#' + (d.s1?.ultimoZ ?? '-');
        const flags = [
          d.enq?.sinPapel ? 'SIN PAPEL' : 'Papel OK',
          d.enq?.tapaAbierta ? 'TAPA ABIERTA' : 'Tapa OK',
          d.enq?.documentoAbierto ? 'DOC ABIERTO' : 'Reposo'
        ];
        document.getElementById('kFlags').textContent = flags.join(' · ');
        document.getElementById('raw').textContent = JSON.stringify(d, null, 2);
        setMsg('Impresora conectada correctamente.', true);
      } catch (e) {
        setMsg('Error consultando estado: ' + e.message, false);
        document.getElementById('raw').textContent = e.message;
      }
    }
    async function autodetectar() {
      try {
        setMsg('Buscando impresora fiscal en puertos COM...', true);
        const d = await callApi('/api/fiscal/autodetectar-com', 'POST', { aplicarSiEncuentra: true });
        document.getElementById('raw').textContent = JSON.stringify(d, null, 2);
        if (d.encontrado) {
          setMsg('Impresora detectada en ' + d.puertoCom + ' (Serial ' + d.serial + ').', true);
          await actualizarEstado();
        } else {
          setMsg(d.message || 'No se detectó impresora fiscal.', false);
        }
      } catch (e) {
        setMsg('Error en autodetección: ' + e.message, false);
      }
    }
    async function imprimirPrueba() {
      try {
        const d = await callApi('/api/fiscal/documento-no-fiscal', 'POST', {
          lineas: ['TYTED ERP - PRUEBA DE CONEXION', 'ESTACION DE CAJA FISCAL HKA80', 'FECHA: ' + new Date().toLocaleString('es-VE')]
        });
        document.getElementById('raw').textContent = JSON.stringify(d, null, 2);
        setMsg('Ticket no fiscal impreso correctamente.', true);
      } catch (e) {
        setMsg('Error imprimiendo ticket de prueba: ' + e.message, false);
      }
    }
    async function destrabar() {
      try {
        const d = await callApi('/api/fiscal/anular-abierto', 'POST', {});
        document.getElementById('raw').textContent = JSON.stringify(d, null, 2);
        setMsg('Comando 7 ejecutado.', true);
        await actualizarEstado();
      } catch (e) {
        setMsg('Error destrabando documento: ' + e.message, false);
      }
    }
    actualizarEstado();
  </script>
</body>
</html>
""";
        return Content(html, "text/html; charset=utf-8");
    }
}
