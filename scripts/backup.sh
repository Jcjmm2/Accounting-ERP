#!/bin/sh
# =========================================================================
# Backup diario y bajo demanda de PostgreSQL para el stack docker-compose
# de Tyted. Corre en el contenedor 'backup' (postgres:18-alpine + rclone).
#   - Genera /backups/<BD>_<fechaUTC>.sql.gz (chmod 644 para lectura API)
#   - Coordina señales manuales y estado JSON en /backups/ipc/
#   - Sube cada dump a r2:<S3_BUCKET>/postgres/ (Cloudflare R2) y poda
#     objetos vencidos según BACKUP_KEEP_DAYS (local) y S3_KEEP_DAYS (R2).
#   - Si BACKUP_PUSH_URL está definido (Uptime Kuma), envía ping tras ciclo OK.
# =========================================================================
set -eu

: "${PGHOST:=postgres}"
: "${PGDATABASE:=Tyted}"
: "${BACKUP_KEEP_DAYS:=7}"
: "${S3_KEEP_DAYS:=30}"
: "${S3_BUCKET:=tyted-backups}"
: "${S3_REGION:=auto}"

IPC_DIR="/backups/ipc"
LOCK_FILE="${IPC_DIR}/running.lock"
TRIGGER_FILE="${IPC_DIR}/trigger_manual"
STATUS_FILE="${IPC_DIR}/status.json"

mkdir -p /backups "${IPC_DIR}"
chmod 755 /backups
chmod 777 "${IPC_DIR}"
rm -f "${LOCK_FILE}"

trap 'rm -f "${LOCK_FILE}"' EXIT INT TERM

echo "[backup] Iniciado para ${PGHOST}/${PGDATABASE}. Retención local: ${BACKUP_KEEP_DAYS} días."

# --- Remoto rclone para Cloudflare R2 (config por variables de entorno) ---
R2_ON=0
if [ -n "${S3_ENDPOINT:-}" ] && [ -n "${S3_ACCESS_KEY_ID:-}" ] && [ -n "${S3_SECRET_ACCESS_KEY:-}" ]; then
    R2_ON=1
    export RCLONE_CONFIG_R2_TYPE=s3
    export RCLONE_CONFIG_R2_PROVIDER=Cloudflare
    export RCLONE_CONFIG_R2_ENDPOINT="${S3_ENDPOINT}"
    export RCLONE_CONFIG_R2_REGION="${S3_REGION}"
    export RCLONE_CONFIG_R2_ACCESS_KEY_ID="${S3_ACCESS_KEY_ID}"
    export RCLONE_CONFIG_R2_SECRET_ACCESS_KEY="${S3_SECRET_ACCESS_KEY}"
    # Token con permisos por objeto: sin HeadBucket (evita 401/403 en R2)
    export RCLONE_CONFIG_R2_NO_CHECK_BUCKET=true
    echo "[backup] Off-site habilitado → r2:${S3_BUCKET}/postgres/ (poda remota: ${S3_KEEP_DAYS} días)."
else
    echo "[backup] Aviso: faltan credenciales S3 (S3_ENDPOINT/S3_ACCESS_KEY_ID/S3_SECRET_ACCESS_KEY); los backups serán SOLO locales." >&2
fi

ULTIMO_RESULTADO="PENDIENTE"
ULTIMO_ARCHIVO=""
ULTIMO_TAMANO=0
ULTIMO_SUBIDO_R2="false"
ULTIMO_ERROR=""
INICIADO_UTC=""
FINALIZADO_UTC=""

sanitizar_json() {
    printf '%s' "${1:-}" | tr '\r\n\t' '   ' | sed 's/\\/\\\\/g; s/"/\\"/g'
}

epoch_a_iso() {
    date -u -d "@${1}" +%Y-%m-%dT%H:%M:%SZ 2>/dev/null || echo ""
}

escribir_estado() {
    _est="${1}"
    _orig="${2}"
    _sol="${3}"
    _prox_iso="${4}"
    _tmp="${IPC_DIR}/.status.json.tmp"

    _sol_esc="$(sanitizar_json "${_sol}")"
    _arch_esc="$(sanitizar_json "${ULTIMO_ARCHIVO}")"
    _err_esc="$(sanitizar_json "${ULTIMO_ERROR}")"

    if [ -n "${INICIADO_UTC}" ]; then _ini_json="\"${INICIADO_UTC}\""; else _ini_json="null"; fi
    if [ -n "${FINALIZADO_UTC}" ]; then _fin_json="\"${FINALIZADO_UTC}\""; else _fin_json="null"; fi
    if [ -n "${_prox_iso}" ]; then _prox_json="\"${_prox_iso}\""; else _prox_json="null"; fi
    if [ -n "${_arch_esc}" ]; then _arch_json="\"${_arch_esc}\""; else _arch_json="null"; fi
    if [ -n "${_err_esc}" ]; then _err_json="\"${_err_esc}\""; else _err_json="null"; fi

    cat > "${_tmp}" <<EOF
{
  "estado": "${_est}",
  "origen": "${_orig}",
  "solicitadoPor": "${_sol_esc}",
  "iniciadoUtc": ${_ini_json},
  "finalizadoUtc": ${_fin_json},
  "ultimoResultado": "${ULTIMO_RESULTADO}",
  "ultimoArchivo": ${_arch_json},
  "ultimoTamanoBytes": ${ULTIMO_TAMANO},
  "ultimoSubidoR2": ${ULTIMO_SUBIDO_R2},
  "ultimoMensajeError": ${_err_json},
  "proximoProgramadoUtc": ${_prox_json}
}
EOF
    chmod 644 "${_tmp}"
    mv -f "${_tmp}" "${STATUS_FILE}"
}

ejecutar_respaldo() {
    _origen="${1:-AUTOMATICO}"
    _solicitado="${2:-sistema}"
    _prox_ts="${3:-0}"
    _prox_iso="$(epoch_a_iso "${_prox_ts}")"

    if [ -f "${LOCK_FILE}" ]; then
        echo "[backup] Lock activo encontrado en ${LOCK_FILE}; omitiendo disparo duplicado." >&2
        return 0
    fi

    echo "${_origen}|${_solicitado}|$(date -u +%Y-%m-%dT%H:%M:%SZ)" > "${LOCK_FILE}"
    chmod 644 "${LOCK_FILE}"

    INICIADO_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    FINALIZADO_UTC=""
    escribir_estado "RUNNING" "${_origen}" "${_solicitado}" "${_prox_iso}"

    _nombre_archivo="${PGDATABASE}_$(date -u +%Y%m%dT%H%M%SZ).sql.gz"
    archivo="/backups/${_nombre_archivo}"
    temporal="/backups/.${PGDATABASE}_parcial.sql"
    ok_ciclo=1
    subido_r2="false"
    msg_err=""

    # Dump a temporal y compresión SOLO si pg_dump tuvo éxito
    if pg_dump --no-owner -f "${temporal}" && gzip -f "${temporal}" && [ -s "${temporal}.gz" ]; then
        mv -f "${temporal}.gz" "${archivo}"
        chmod 644 "${archivo}"
        _tamano="$(wc -c < "${archivo}" | tr -d '[:space:]')"
        echo "[backup] OK (${_origen}/${_solicitado}): ${archivo} ($(du -h "${archivo}" | cut -f1))"
    else
        echo "[backup] ERROR: pg_dump falló para ${PGDATABASE} (¿BD inaccesible?); no se sube nada." >&2
        rm -f "${temporal}" "${temporal}.gz"
        ok_ciclo=0
        _tamano=0
        msg_err="pg_dump falló para ${PGDATABASE} (BD inaccesible o error de lectura)"
    fi

    # --- Subida off-site a Cloudflare R2 --------------------------------
    if [ "${ok_ciclo}" = 1 ] && [ "${R2_ON}" = 1 ]; then
        destino="r2:${S3_BUCKET}/postgres/${_nombre_archivo}"
        if rclone copyto "${archivo}" "${destino}" --retries 3 --low-level-retries 5; then
            echo "[backup] R2 OK: ${destino}"
            subido_r2="true"
            if [ "${S3_KEEP_DAYS}" -gt 0 ] 2>/dev/null; then
                rclone delete "r2:${S3_BUCKET}/postgres/" --min-age "${S3_KEEP_DAYS}d" \
                    || echo "[backup] Aviso: no se pudo podar en R2" >&2
            fi
        else
            echo "[backup] R2 ERROR: fallo al subir ${_nombre_archivo}; el dump local queda conservado." >&2
            ok_ciclo=0
            msg_err="Dump local creado, pero falló la subida a Cloudflare R2 (${_nombre_archivo})"
        fi
    fi

    # Limpieza de backups locales vencidos (mtime en días)
    find /backups -maxdepth 1 -name "${PGDATABASE}_*.sql.gz" -mtime "+${BACKUP_KEEP_DAYS}" -delete 2>/dev/null || true

    # Heartbeat a Uptime Kuma solo si TODO el ciclo salió bien
    if [ "${ok_ciclo}" = 1 ] && [ -n "${BACKUP_PUSH_URL:-}" ]; then
        if wget -q -O /dev/null "${BACKUP_PUSH_URL}" 2>/dev/null; then
            echo "[backup] Ping de estado enviado (Uptime Kuma)."
        else
            echo "[backup] Aviso: no se pudo enviar el ping de estado (Uptime Kuma)" >&2
        fi
    fi

    FINALIZADO_UTC="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    if [ "${ok_ciclo}" = 1 ]; then
        ULTIMO_RESULTADO="OK"
        ULTIMO_ARCHIVO="${_nombre_archivo}"
        ULTIMO_TAMANO="${_tamano:-0}"
        ULTIMO_SUBIDO_R2="${subido_r2}"
        ULTIMO_ERROR=""
    else
        ULTIMO_RESULTADO="ERROR"
        if [ "${_tamano:-0}" -gt 0 ] 2>/dev/null; then
            ULTIMO_ARCHIVO="${_nombre_archivo}"
            ULTIMO_TAMANO="${_tamano}"
        fi
        ULTIMO_SUBIDO_R2="${subido_r2}"
        ULTIMO_ERROR="${msg_err}"
    fi

    rm -f "${LOCK_FILE}"
    escribir_estado "IDLE" "${_origen}" "${_solicitado}" "${_prox_iso}"
}

proximo_ts=$(( $(date +%s) + 86400 ))
escribir_estado "IDLE" "AUTOMATICO" "sistema" "$(epoch_a_iso "${proximo_ts}")"

# Primer respaldo automático al arrancar
ejecutar_respaldo "AUTOMATICO" "sistema" "${proximo_ts}"

while true; do
    sleep 5

    if [ -f "${TRIGGER_FILE}" ]; then
        solicitante="$(head -n 1 "${TRIGGER_FILE}" 2>/dev/null | tr -dc 'A-Za-z0-9._@ -' | cut -c1-80)"
        [ -z "${solicitante}" ] && solicitante="AdministradorSistema"
        rm -f "${TRIGGER_FILE}"
        ejecutar_respaldo "MANUAL" "${solicitante}" "${proximo_ts}"
        continue
    fi

    ahora="$(date +%s)"
    if [ "${ahora}" -ge "${proximo_ts}" ]; then
        proximo_ts=$(( ahora + 86400 ))
        ejecutar_respaldo "AUTOMATICO" "sistema" "${proximo_ts}"
    fi
done
