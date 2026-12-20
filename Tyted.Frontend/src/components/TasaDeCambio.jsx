import React, { useState, useContext, useEffect } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

// Helper para extraer el mensaje real de cualquier respuesta de error de ASP.NET Core
const extraerErrorHttp = async (res, fallback) => {
    const texto = await res.text().catch(() => '');
    if (!texto) return `HTTP ${res.status} — ${fallback}`;
    try {
        const json = JSON.parse(texto);
        return (
            json?.message ||
            json?.mensaje ||
            json?.detail ||
            json?.title ||
            json?.error ||
            `HTTP ${res.status}: ${texto.slice(0, 180)}`
        );
    } catch {
        return `HTTP ${res.status}: ${texto.slice(0, 180)}`;
    }
};

const obtenerRangoTrimestreActual = () => {
    const hoy = new Date();
    const mesInicioTrimestre = Math.floor(hoy.getMonth() / 3) * 3;
    const inicio = new Date(hoy.getFullYear(), mesInicioTrimestre, 1);
    return {
        desde: inicio.toISOString().split('T')[0],
        hasta: hoy.toISOString().split('T')[0]
    };
};

const TasaDeCambio = () => {
    const { API_URL, setTasa, empresaActiva, user } = useContext(ConfigContext);
    const getAuthHeaders = () => ({
        'Content-Type': 'application/json',
        'Authorization': `Bearer ${localStorage.getItem("token")}`
    });
    
    // Estados para los valores nominales en VES que el usuario ve en la calle
    const [tasaUSDT, setTasaUSDT] = useState(""); 
    const [tasaEfectivo, setTasaEfectivo] = useState("");
    const [tasaBCV, setTasaBCV] = useState("");
    const [loading, setLoading] = useState(false);
    // Fecha Valor oficial del BCV reportada por el backend y flag de consulta
    const [fechaValorBCV, setFechaValorBCV] = useState("");
    const [consultandoBCV, setConsultandoBCV] = useState(false);
    // Flag para la importación masiva del histórico trimestral
    const [importandoHistorico, setImportandoHistorico] = useState(false);
    // Aviso visible al usuario (ok/error) tras consultar la tasa BCV
    const [avisoBCV, setAvisoBCV] = useState(null); // { tipo: 'ok' | 'error', mensaje: string }

    const rangoDefecto = obtenerRangoTrimestreActual();

    // Estados para importación histórica con rango configurable
    const [fechaDesdeHist, setFechaDesdeHist] = useState(rangoDefecto.desde);
    const [fechaHastaHist, setFechaHastaHist] = useState(rangoDefecto.hasta);
    const [avisoHistorico, setAvisoHistorico] = useState(null);

    // Consulta la tasa oficial BCV vigente desde el backend (esquiva CORS/SSL del BCV)
    const consultarTasaOficialBCV = async () => {
        setConsultandoBCV(true);
        setAvisoBCV(null);
        try {
            const res = await fetch(`${API_URL}/TasaDeCambio/bcv-vigente`, { headers: getAuthHeaders() });
            if (!res.ok) throw new Error(await extraerErrorHttp(res, "Error al consultar servicio BCV"));
            const data = await res.json();

            const valorNum = Number(data?.valor ?? 0);
            if (valorNum > 0) {
                setTasaBCV(valorNum.toFixed(4));
                setFechaValorBCV(data.fechaValor || "");
                setAvisoBCV({
                    tipo: 'ok',
                    mensaje: `Tasa obtenida (${data.fuente || 'BCV'}): Bs. ${valorNum.toFixed(4)}. Pulse «ACTUALIZAR SISTEMA» para guardarla.`
                });
            } else {
                setAvisoBCV({
                    tipo: 'error',
                    mensaje: `No se pudo obtener la tasa automática (Fuente: ${data?.fuente || 'N/A'}${data?.detalleError ? ` — ${data.detalleError}` : ''}). Ingrésela manualmente.`
                });
            }
        } catch (err) {
            console.warn("No se pudo obtener la tasa BCV automáticamente:", err);
            setAvisoBCV({
                tipo: 'error',
                mensaje: `Error de conexión al consultar BCV: ${err.message}`
            });
        } finally {
            setConsultandoBCV(false);
        }
    };

    // Auto-consulta al abrir la vista
    useEffect(() => {
        consultarTasaOficialBCV();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, []);

    // Importa en bloque las tasas BCV del rango solicitado (trimestre o personalizado)
    // evitando duplicados (el backend omite las fechas ya registradas).
    const importarHistoricoBcv = async () => {
        if (!fechaDesdeHist || !fechaHastaHist || fechaHastaHist < fechaDesdeHist) {
            setAvisoHistorico({
                tipo: 'error',
                mensaje: 'Verifique el rango de fechas: la fecha «Hasta» debe ser igual o posterior a «Desde».'
            });
            return;
        }

        setImportandoHistorico(true);
        setAvisoHistorico(null);
        try {
            const params = new URLSearchParams({ desde: fechaDesdeHist, hasta: fechaHastaHist });
            const res = await fetch(`${API_URL}/TasaDeCambio/importar-historico-bcv?${params.toString()}`, {
                method: 'POST',
                headers: getAuthHeaders(),
                body: JSON.stringify({ desde: fechaDesdeHist, hasta: fechaHastaHist })
            });

            if (!res.ok) {
                throw new Error(await extraerErrorHttp(res, "No se pudo importar el histórico BCV"));
            }

            const data = await res.json().catch(() => ({}));
            const guardadas = data.guardadas ?? data.insertadas ?? 0;
            const omitidas = data.omitidas ?? data.existentes ?? 0;
            const fuente = data.fuente ? ` · Fuente: ${data.fuente}` : '';

            setAvisoHistorico({
                tipo: 'ok',
                mensaje: `Histórico BCV sincronizado (${data.desde || fechaDesdeHist} al ${data.hasta || fechaHastaHist}): ${guardadas} tasa(s) nueva(s) guardada(s)${omitidas ? `, ${omitidas} ya existente(s)` : ''}${fuente}.`
            });
        } catch (err) {
            setAvisoHistorico({
                tipo: 'error',
                mensaje: `No se pudo importar el histórico BCV: ${err.message}`
            });
        } finally {
            setImportandoHistorico(false);
        }
    };

    const registrarSistemaTasas = async () => {
        const valUSDT = parseFloat(tasaUSDT);
        const valEfectivo = parseFloat(tasaEfectivo);
        const valBCV = parseFloat(tasaBCV);

        const tasas = [];
        if (valUSDT > 0) tasas.push({ nombre: "USDT", valor: valUSDT });
        if (valEfectivo > 0) tasas.push({ nombre: "Efectivo USD", valor: valEfectivo });
        if (valBCV > 0) tasas.push({ nombre: "BCV", valor: valBCV });

        if (tasas.length === 0) {
            return alert("Ingrese al menos una tasa (BCV o el esquema completo).");
        }

        setLoading(true);
        try {
            // La base del factor es USDT si está presente; si el usuario sólo
            // registra la tasa BCV (contador independiente), el factor es 1.00.
            const base = valUSDT > 0 ? valUSDT : null;
            const empresaId = Number(empresaActiva?.id ?? 0);
            if (empresaId <= 0) {
                alert("⚠️ Seleccione una empresa válida antes de guardar tasas.");
                return;
            }
            const usuarioActual = user?.username || 'SISTEMA';
            const perfil = String(empresaActiva?.tipoPerfil || '').toUpperCase();
            const esOperativaPos = perfil === 'ERP_CLINICA' || perfil === 'ERP_COMERCIAL';

            for (const t of tasas) {
                const factor = base ? (t.valor / base).toFixed(6) : "1";
                const res = await fetch(`${API_URL}/TasaDeCambio/registrar-nueva-tasa`, {
                    method: 'POST',
                    headers: getAuthHeaders(),
                    body: JSON.stringify({
                        empresaId,
                        valorTasa: t.valor,
                        nombreTasa: t.nombre,
                        monedaOrigen: "USD",
                        monedaDestino: "VES",
                        factorSugerido: Number(factor),
                        usuario: usuarioActual
                    })
                });
                if (!res.ok) throw new Error(await extraerErrorHttp(res, `Error guardando ${t.nombre}`));
            }

            // En ERP_CLINICA / ERP_COMERCIAL prioriza valBCV (4 decimales); en otros perfiles mantiene base || valBCV || valEfectivo
            const tasaActivaGlobal = esOperativaPos
                ? (valBCV > 0 ? Number(valBCV.toFixed(4)) : (base || valEfectivo))
                : (base || valBCV || valEfectivo);
            if (tasaActivaGlobal) {
                setTasa(tasaActivaGlobal);
                localStorage.setItem("tyted_tasa_activa", String(tasaActivaGlobal));
            }
            if (esOperativaPos && valBCV > 0) {
                window.dispatchEvent(new CustomEvent('tyted-tasa-dia-actualizada'));
            }

            const resumen = tasas
                .map(t => `${t.nombre}: ${t.valor.toFixed(4)}${base ? ` (factor ${(t.valor / base).toFixed(4)})` : ''}`)
                .join('\n');
            alert(`✅ Sistema actualizado:\n${resumen}`);

            setTasaUSDT("");
            setTasaEfectivo("");
            setTasaBCV("");
        } catch (err) {
            alert(`❌ Error al sincronizar con el servidor: ${err.message}`);
        } finally {
            setLoading(false);
        }
    };

    return (
        <div className="p-6 bg-white rounded-xl shadow-lg max-w-md mx-auto mt-10 border-t-8 border-blue-600">
            <h2 className="text-xl font-bold text-gray-800 mb-2 text-center">Actualización de Tasas</h2>
            <p className="text-xs text-gray-500 text-center mb-6">Ingrese el valor actual en VES para cada tipo de cambio</p>
            
            <div className="space-y-4">
                {/* Aviso de retroalimentación de la consulta BCV */}
                {avisoBCV && (
                    <div className={`p-3 rounded-lg text-sm font-medium border ${
                        avisoBCV.tipo === 'ok'
                            ? 'bg-green-50 border-green-200 text-green-700'
                            : 'bg-red-50 border-red-200 text-red-700'
                    }`}>
                        {avisoBCV.tipo === 'ok' ? '✅ ' : '⚠️ '}{avisoBCV.mensaje}
                    </div>
                )}

                {/* Entrada USDT */}
                <div className="p-3 bg-blue-50 rounded-lg border border-blue-200">
                    <label className="block text-[10px] font-black text-blue-600 uppercase">Tasa USDT (Base)</label>
                    <input 
                        type="number" step="0.0001" value={tasaUSDT}
                        onChange={(e) => setTasaUSDT(e.target.value)}
                        className="w-full text-2xl font-mono bg-transparent outline-none"
                        placeholder="0.00"
                    />
                </div>

                {/* Entrada Efectivo */}
                <div className="p-3 bg-green-50 rounded-lg border border-green-200">
                    <label className="block text-[10px] font-black text-green-600 uppercase">Tasa Dólar Efectivo</label>
                    <input 
                        type="number" step="0.0001" value={tasaEfectivo}
                        onChange={(e) => setTasaEfectivo(e.target.value)}
                        className="w-full text-2xl font-mono bg-transparent outline-none"
                        placeholder="0.00"
                    />
                </div>

                {/* Entrada BCV */}
                <div className="p-3 bg-orange-50 rounded-lg border border-orange-200">
                    <div className="flex items-center justify-between mb-1">
                        <label className="text-[10px] font-black text-orange-600 uppercase">
                            Tasa BCV {fechaValorBCV && `(Fecha Valor: ${fechaValorBCV})`}
                        </label>
                        <button
                            type="button"
                            onClick={consultarTasaOficialBCV}
                            disabled={consultandoBCV}
                            className="text-[10px] bg-orange-600 text-white px-2 py-0.5 rounded font-bold hover:bg-orange-700 disabled:opacity-50"
                        >
                            {consultandoBCV ? "Consultando..." : "🔄 Sincronizar BCV"}
                        </button>
                    </div>
                    <input 
                        type="number" step="0.0001" value={tasaBCV}
                        onChange={(e) => setTasaBCV(e.target.value)}
                        className="w-full text-2xl font-mono bg-transparent outline-none"
                        placeholder="0.00"
                    />
                </div>

                <button 
                    onClick={registrarSistemaTasas}
                    disabled={loading || (!tasaUSDT && !tasaEfectivo && !tasaBCV)}
                    className="w-full py-4 bg-blue-600 text-white rounded-lg font-bold hover:bg-blue-700 disabled:bg-gray-300 transition-all"
                >
                    {loading ? "PROCESANDO..." : "ACTUALIZAR SISTEMA"}
                </button>

                {/* Sección de importación histórica BCV con rango configurable */}
                <div className="p-3 bg-violet-50 rounded-lg border border-violet-200 space-y-2">
                    <label className="block text-[10px] font-black text-violet-700 uppercase">
                        Importación Histórica Oficial BCV
                    </label>
                    <div className="flex gap-2">
                        <div className="flex-1">
                            <span className="block text-[10px] text-gray-500">Desde:</span>
                            <input
                                type="date"
                                value={fechaDesdeHist}
                                onChange={(e) => setFechaDesdeHist(e.target.value)}
                                className="w-full text-xs border border-violet-200 rounded px-2 py-1 bg-white"
                            />
                        </div>
                        <div className="flex-1">
                            <span className="block text-[10px] text-gray-500">Hasta:</span>
                            <input
                                type="date"
                                value={fechaHastaHist}
                                onChange={(e) => setFechaHastaHist(e.target.value)}
                                className="w-full text-xs border border-violet-200 rounded px-2 py-1 bg-white"
                            />
                        </div>
                    </div>

                    <button
                        type="button"
                        onClick={importarHistoricoBcv}
                        disabled={importandoHistorico}
                        className="w-full py-3 bg-violet-600 text-white rounded-lg font-bold hover:bg-violet-700 disabled:opacity-50 transition-all"
                    >
                        {importandoHistorico ? "⏳ IMPORTANDO HISTÓRICO..." : "📥 Importar Histórico BCV"}
                    </button>

                    {avisoHistorico && (
                        <div className={`p-2.5 rounded text-xs font-medium border ${
                            avisoHistorico.tipo === 'ok'
                                ? 'bg-green-50 border-green-200 text-green-700'
                                : 'bg-red-50 border-red-200 text-red-700'
                        }`}>
                            {avisoHistorico.tipo === 'ok' ? '✅ ' : '❌ '}{avisoHistorico.mensaje}
                        </div>
                    )}
                </div>
            </div>
        </div>
    );
};

export default TasaDeCambio;
