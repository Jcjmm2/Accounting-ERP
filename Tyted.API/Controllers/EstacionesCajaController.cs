#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class EstacionesCajaController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly IWebHostEnvironment _env;

        private static readonly Dictionary<string, string> MapaMediosDefecto = new(StringComparer.OrdinalIgnoreCase)
        {
            ["EFECTIVO_BS"] = "01",
            ["EFECTIVO_VES"] = "01",
            ["CHEQUE"] = "02",
            ["TARJETA_DEBITO"] = "03",
            ["PUNTO_VENTA"] = "03",
            ["PUNTO_BDV"] = "03",
            ["PUNTO_BANCAMIGA"] = "03",
            ["TARJETA_CREDITO"] = "04",
            ["BIOPAGO"] = "05",
            ["CREDITO"] = "06",
            ["TRANSFERENCIA"] = "09",
            ["TRANSFERENCIA_VES"] = "09",
            ["TRANSFERENCIA_BS"] = "09",
            ["PAGO_MOVIL"] = "09",
            ["PAGO_MOVIL_VES"] = "09",
            ["PAGO_MOVIL_BS"] = "09",
            ["DESCUENTO"] = "10",
            ["CASHEA"] = "11",
            ["EFECTIVO_USD"] = "20",
            ["ZELLE"] = "21",
            ["DIVISA_3"] = "22",
            ["DIVISA_4"] = "23",
            ["DIVISA_5"] = "24"
        };

        public EstacionesCajaController(
            TytedContext context,
            EmpresaAccessService access,
            IWebHostEnvironment env)
        {
            _context = context;
            _access = access;
            _env = env;
        }

        [HttpGet]
        public async Task<IActionResult> GetEstaciones([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var lista = await _context.EstacionesCaja
                .AsNoTracking()
                .Where(e => e.EmpresaId == empresaId)
                .OrderByDescending(e => e.Activa)
                .ThenBy(e => e.Nombre)
                .ToListAsync();

            return Ok(lista);
        }

        [HttpPost]
        public async Task<IActionResult> CrearEstacion([FromBody] UpsertEstacionCajaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "EmpresaId es obligatorio." });
            if (string.IsNullOrWhiteSpace(dto.Nombre))
                return BadRequest(new { message = "El nombre de la estación es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            var tipo = NormalizarTipoEstacion(dto.TipoEstacion);
            var codigo = string.IsNullOrWhiteSpace(dto.CodigoEstacion)
                ? $"EST-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}"
                : dto.CodigoEstacion.Trim().ToUpperInvariant();

            var duplicado = await _context.EstacionesCaja
                .AnyAsync(e => e.EmpresaId == dto.EmpresaId && e.CodigoEstacion == codigo);
            if (duplicado)
                return Conflict(new { message = $"Ya existe una estación con el código '{codigo}'." });

            var estacion = new EstacionCaja
            {
                EmpresaId = dto.EmpresaId,
                CodigoEstacion = codigo,
                Nombre = dto.Nombre.Trim(),
                TipoEstacion = tipo,
                UrlAgenteFiscal = NormalizarUrlAgente(dto.UrlAgenteFiscal),
                ApiKeyAgente = (dto.ApiKeyAgente ?? string.Empty).Trim(),
                PuertoComDetectado = NormalizarOpcional(dto.PuertoComDetectado)?.ToUpperInvariant(),
                SerialMaquinaFiscal = NormalizarOpcional(dto.SerialMaquinaFiscal)?.ToUpperInvariant(),
                Activa = dto.Activa ?? true,
                UltimaVerificacionUtc = dto.UltimaVerificacionUtc ?? DateTime.UtcNow
            };

            _context.EstacionesCaja.Add(estacion);
            await _context.SaveChangesAsync();

            return Ok(estacion);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> ActualizarEstacion(int id, [FromBody] UpsertEstacionCajaDto dto)
        {
            if (dto == null)
                return BadRequest(new { message = "Datos inválidos." });

            var estacion = await _context.EstacionesCaja.FirstOrDefaultAsync(e => e.Id == id);
            if (estacion == null)
                return NotFound(new { message = "Estación de caja no encontrada." });

            await _access.ValidarAccesoYRolAsync(User, estacion.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            if (!string.IsNullOrWhiteSpace(dto.Nombre))
                estacion.Nombre = dto.Nombre.Trim();
            if (!string.IsNullOrWhiteSpace(dto.TipoEstacion))
                estacion.TipoEstacion = NormalizarTipoEstacion(dto.TipoEstacion);
            if (!string.IsNullOrWhiteSpace(dto.UrlAgenteFiscal))
                estacion.UrlAgenteFiscal = NormalizarUrlAgente(dto.UrlAgenteFiscal);
            if (dto.ApiKeyAgente != null)
                estacion.ApiKeyAgente = dto.ApiKeyAgente.Trim();
            if (dto.PuertoComDetectado != null)
                estacion.PuertoComDetectado = NormalizarOpcional(dto.PuertoComDetectado)?.ToUpperInvariant();
            if (dto.SerialMaquinaFiscal != null)
                estacion.SerialMaquinaFiscal = NormalizarOpcional(dto.SerialMaquinaFiscal)?.ToUpperInvariant();
            if (dto.Activa.HasValue)
                estacion.Activa = dto.Activa.Value;
            estacion.UltimaVerificacionUtc = dto.UltimaVerificacionUtc ?? DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return Ok(estacion);
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> EliminarEstacion(int id)
        {
            var estacion = await _context.EstacionesCaja.FirstOrDefaultAsync(e => e.Id == id);
            if (estacion == null)
                return NotFound(new { message = "Estación de caja no encontrada." });

            await _access.ValidarAccesoYRolAsync(User, estacion.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            _context.EstacionesCaja.Remove(estacion);
            await _context.SaveChangesAsync();
            return Ok(new { ok = true, id });
        }

        [HttpGet("descargar-instalador")]
        public async Task<IActionResult> DescargarInstalador([FromQuery] int empresaId, [FromQuery] int? estacionId = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            var empresa = await _context.Empresa
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == empresaId);
            if (empresa == null)
                return NotFound(new { message = "Empresa no encontrada." });

            EstacionCaja? estacion = null;
            if (estacionId.HasValue && estacionId.Value > 0)
            {
                estacion = await _context.EstacionesCaja
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == estacionId.Value && e.EmpresaId == empresaId);
                if (estacion == null)
                    return NotFound(new { message = "La estación de caja solicitada no pertenece a esta empresa." });
            }

            var puertoCom = !string.IsNullOrWhiteSpace(estacion?.PuertoComDetectado)
                ? estacion!.PuertoComDetectado!.Trim().ToUpperInvariant()
                : (!string.IsNullOrWhiteSpace(empresa.PuertoComFiscal) ? empresa.PuertoComFiscal.Trim().ToUpperInvariant() : "COM3");

            var serialEsperado = !string.IsNullOrWhiteSpace(estacion?.SerialMaquinaFiscal)
                ? estacion!.SerialMaquinaFiscal!.Trim().ToUpperInvariant()
                : (empresa.SerialMaquinaFiscal ?? string.Empty).Trim().ToUpperInvariant();

            var apiKeyLocal = !string.IsNullOrWhiteSpace(estacion?.ApiKeyAgente)
                ? estacion!.ApiKeyAgente.Trim()
                : (empresa.ApiKeyAgenteFiscal ?? string.Empty).Trim();

            var rifEsperado = IdentificacionFiscalHelper.LimpiarParaComparacion(empresa.RIF);

            var origenes = new List<string> { "https://tyted.net", "http://localhost:5173" };
            var reqOrigin = Request?.Headers.Origin.FirstOrDefault()?.Trim().TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(reqOrigin)
                && (reqOrigin.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || reqOrigin.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase))
                && !origenes.Contains(reqOrigin, StringComparer.OrdinalIgnoreCase))
            {
                origenes.Add(reqOrigin);
            }

            var mapaMedios = ResolverMapaMedios(empresa.MapaMediosPagoFiscalJson);
            var appSettingsJson = ConstruirAppSettingsJson(puertoCom, rifEsperado, serialEsperado, apiKeyLocal, origenes, mapaMedios);

            var rootPath = !string.IsNullOrWhiteSpace(_env.ContentRootPath)
                ? _env.ContentRootPath
                : Directory.GetCurrentDirectory();
            var rutaPaqueteBase = Path.Combine(rootPath, "App_Data", "FiscalAgent", "TytedFiscalAgent-win-x64.zip");
            bool tieneBinarioBase = System.IO.File.Exists(rutaPaqueteBase);

            var salidaMs = new MemoryStream();
            using (var zipOut = new ZipArchive(salidaMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                var nombresInyectados = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "appsettings.json",
                    "Instalar-Caja.bat",
                    "Reiniciar-Agente.bat",
                    "Desinstalar-Caja.bat",
                    "LEEME.txt"
                };

                if (tieneBinarioBase)
                {
                    using var baseFs = System.IO.File.OpenRead(rutaPaqueteBase);
                    using var zipIn = new ZipArchive(baseFs, ZipArchiveMode.Read, leaveOpen: false);
                    foreach (var entry in zipIn.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name) || nombresInyectados.Contains(entry.FullName))
                            continue;

                        var nueva = zipOut.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                        using var src = entry.Open();
                        using var dst = nueva.Open();
                        await src.CopyToAsync(dst);
                    }
                }

                await EscribirEntradaTextoAsync(zipOut, "appsettings.json", appSettingsJson);
                await EscribirEntradaTextoAsync(zipOut, "Instalar-Caja.bat", ConstruirInstalarCajaBat());
                await EscribirEntradaTextoAsync(zipOut, "Reiniciar-Agente.bat", ConstruirReiniciarAgenteBat());
                await EscribirEntradaTextoAsync(zipOut, "Desinstalar-Caja.bat", ConstruirDesinstalarCajaBat());

                if (!tieneBinarioBase)
                {
                    await EscribirEntradaTextoAsync(
                        zipOut,
                        "LEEME.txt",
                        ConstruirLeemeSinBinario(empresa.RazonSocial, rifEsperado, puertoCom, rutaPaqueteBase));
                }
            }

            salidaMs.Position = 0;
            var sufijoRif = string.IsNullOrWhiteSpace(rifEsperado) ? $"emp{empresaId}" : rifEsperado;
            var fileName = $"TytedFiscalAgent-{sufijoRif}.zip";
            return File(salidaMs.ToArray(), "application/zip", fileName);
        }

        private static string NormalizarTipoEstacion(string? tipo)
            => string.Equals(tipo?.Trim(), "OFICINA", StringComparison.OrdinalIgnoreCase)
                ? "OFICINA"
                : "CAJA_FISCAL";

        private static string NormalizarUrlAgente(string? url)
        {
            var raw = (url ?? string.Empty).Trim().TrimEnd('/');
            return string.IsNullOrWhiteSpace(raw) ? "http://localhost:5180" : raw;
        }

        private static string? NormalizarOpcional(string? s)
            => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static Dictionary<string, string> ResolverMapaMedios(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new Dictionary<string, string>(MapaMediosDefecto, StringComparer.OrdinalIgnoreCase);

            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (parsed == null || parsed.Count == 0)
                    return new Dictionary<string, string>(MapaMediosDefecto, StringComparer.OrdinalIgnoreCase);

                var res = new Dictionary<string, string>(MapaMediosDefecto, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in parsed)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        var cod = kv.Value.Trim().PadLeft(2, '0');
                        if (cod != "07")
                            res[kv.Key.Trim().ToUpperInvariant()] = cod;
                    }
                }
                return res;
            }
            catch
            {
                return new Dictionary<string, string>(MapaMediosDefecto, StringComparer.OrdinalIgnoreCase);
            }
        }

        private static string ConstruirAppSettingsJson(
            string puertoCom,
            string rifEsperado,
            string serialEsperado,
            string apiKeyLocal,
            List<string> origenesPermitidos,
            Dictionary<string, string> mapaMedios)
        {
            var payload = new JsonObject
            {
                ["Logging"] = new JsonObject
                {
                    ["LogLevel"] = new JsonObject
                    {
                        ["Default"] = "Information",
                        ["Microsoft.AspNetCore"] = "Warning"
                    }
                },
                ["AllowedHosts"] = "*",
                ["Urls"] = "http://localhost:5180",
                ["FiscalPrinter"] = new JsonObject
                {
                    ["PuertoCom"] = puertoCom,
                    ["BaudRate"] = 9600,
                    ["RifEsperado"] = rifEsperado,
                    ["SerialEsperado"] = serialEsperado,
                    ["Flag21"] = "00",
                    ["PrecioIncluyeIva"] = false,
                    ["AnchoMaximoLinea"] = 36,
                    ["DryRun"] = false,
                    ["ApiKeyLocal"] = apiKeyLocal,
                    ["OrigenesPermitidos"] = new JsonArray(origenesPermitidos.Select(o => JsonValue.Create(o)).ToArray()),
                    ["ComandoTimeoutMs"] = 4000,
                    ["EsperaLargaTimeoutMs"] = 20000,
                    ["EsperaLargaPollMs"] = 300,
                    ["MapaMediosPago"] = JsonSerializer.SerializeToNode(mapaMedios)
                }
            };

            return payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        private static string ConstruirInstalarCajaBat() =>
            string.Join("\r\n",
                "@echo off",
                "setlocal EnableExtensions",
                "pushd \"%~dp0\"",
                "",
                ":: 1. Verificar privilegios de Administrador y auto-elevar si hace falta",
                "net session >nul 2>&1",
                "if %errorlevel% neq 0 (",
                "    echo Solicitando permisos de Administrador para instalar el Agente Fiscal...",
                "    powershell -NoProfile -ExecutionPolicy Bypass -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"",
                "    exit /b",
                ")",
                "",
                "set \"INSTALL_DIR=C:\\TytedFiscalAgent\"",
                "set \"SVC_NAME=TytedFiscalAgent\"",
                "",
                "echo ============================================================",
                "echo   INSTALADOR TYRED FISCAL AGENT (FISCATE HKA80)",
                "echo ============================================================",
                "",
                ":: 2. Detener y limpiar servicio previo si existe",
                "sc.exe query \"%SVC_NAME%\" >nul 2>&1",
                "if %errorlevel% equ 0 (",
                "    echo Deteniendo servicio previo %SVC_NAME%...",
                "    sc.exe stop \"%SVC_NAME%\" >nul 2>&1",
                "    timeout /t 2 /nobreak >nul",
                "    sc.exe delete \"%SVC_NAME%\" >nul 2>&1",
                "    timeout /t 1 /nobreak >nul",
                ")",
                "",
                ":: 3. Copiar archivos a C:\\TytedFiscalAgent",
                "if not exist \"%INSTALL_DIR%\" mkdir \"%INSTALL_DIR%\"",
                "xcopy /E /I /Y \"%~dp0*\" \"%INSTALL_DIR%\\\" >nul",
                "",
                "if not exist \"%INSTALL_DIR%\\Tyted.FiscalAgent.exe\" (",
                "    echo [ADVERTENCIA] No se encontro Tyted.FiscalAgent.exe en el paquete.",
                "    echo Copie el ejecutable compilado Tyted.FiscalAgent.exe a \"%INSTALL_DIR%\" y vuelva a ejecutar Instalar-Caja.bat.",
                "    pause",
                "    exit /b 1",
                ")",
                "",
                ":: 4. Registrar servicio de Windows con inicio automatico y recuperacion ante fallos",
                "sc.exe create \"%SVC_NAME%\" binPath= \"\\\"%INSTALL_DIR%\\Tyted.FiscalAgent.exe\\\"\" start= auto DisplayName= \"Tyted Agente Impresora Fiscal HKA80\"",
                "sc.exe description \"%SVC_NAME%\" \"Servicio puente local de Tyted ERP para impresora fiscal HKA80 en http://localhost:5180\"",
                "sc.exe failure \"%SVC_NAME%\" reset= 86400 actions= restart/5000/restart/10000/restart/30000",
                "sc.exe start \"%SVC_NAME%\"",
                "",
                ":: 5. Verificar servicio en http://localhost:5180/api/fiscal/estado",
                "echo Verificando arranque de http://localhost:5180/api/fiscal/estado ...",
                "timeout /t 2 /nobreak >nul",
                "powershell -NoProfile -ExecutionPolicy Bypass -Command \"try { $r = Invoke-WebRequest -UseBasicParsing -Uri 'http://localhost:5180/api/fiscal/estado' -TimeoutSec 5; Write-Host ('[OK] Agente activo HTTP ' + $r.StatusCode) -ForegroundColor Green } catch { Write-Host '[AVISO] El servicio arranco pero la impresora aun no responde o requiere autodetectar COM en /diagnostico.' -ForegroundColor Yellow }\"",
                "",
                ":: 6. Crear accesos directos en Escritorio",
                "powershell -NoProfile -ExecutionPolicy Bypass -Command \"$desk = [Environment]::GetFolderPath('CommonDesktopDirectory'); if (-not (Test-Path $desk)) { $desk = [Environment]::GetFolderPath('Desktop') }; $ws = New-Object -ComObject WScript.Shell; $s1 = $ws.CreateShortcut((Join-Path $desk 'Estado Impresora Fiscal.lnk')); $s1.TargetPath = 'http://localhost:5180/diagnostico'; $s1.Save(); $s2 = $ws.CreateShortcut((Join-Path $desk 'Reiniciar Agente Fiscal.lnk')); $s2.TargetPath = 'C:\\TytedFiscalAgent\\Reiniciar-Agente.bat'; $s2.WorkingDirectory = 'C:\\TytedFiscalAgent'; $s2.Save()\"",
                "",
                "echo Instalacion completada. Puede abrir http://localhost:5180/diagnostico o volver a Tyted ERP.",
                "pause",
                "exit /b 0",
                "");

        private static string ConstruirReiniciarAgenteBat() =>
            string.Join("\r\n",
                "@echo off",
                "net session >nul 2>&1",
                "if %errorlevel% neq 0 (",
                "    powershell -NoProfile -ExecutionPolicy Bypass -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"",
                "    exit /b",
                ")",
                "sc.exe stop TytedFiscalAgent",
                "timeout /t 2 /nobreak >nul",
                "sc.exe start TytedFiscalAgent",
                "echo Agente Fiscal reiniciado.",
                "timeout /t 2 /nobreak >nul",
                "");

        private static string ConstruirDesinstalarCajaBat() =>
            string.Join("\r\n",
                "@echo off",
                "net session >nul 2>&1",
                "if %errorlevel% neq 0 (",
                "    powershell -NoProfile -ExecutionPolicy Bypass -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"",
                "    exit /b",
                ")",
                "sc.exe stop TytedFiscalAgent >nul 2>&1",
                "timeout /t 2 /nobreak >nul",
                "sc.exe delete TytedFiscalAgent",
                "echo Servicio TytedFiscalAgent desinstalado.",
                "pause",
                "");

        private static string ConstruirLeemeSinBinario(string razonSocial, string rif, string puertoCom, string rutaBase) =>
            string.Join("\r\n",
                "TYTED FISCAL AGENT - PAQUETE DE CONFIGURACION DE CAJA",
                "======================================================",
                $"Empresa: {razonSocial} ({rif})",
                $"Puerto COM inicial: {puertoCom}",
                "",
                "NOTA: El servidor web aun no contiene el ejecutable base compilado en:",
                $"  {rutaBase}",
                "",
                "Para generar el paquete completo ejecutable desde el repositorio:",
                "  pwsh -File scripts/publicar-agente-fiscal.ps1",
                "",
                "O copie manualmente los archivos publicados de Tyted.FiscalAgent (win-x64,",
                "incluyendo Tyted.FiscalAgent.exe) en esta misma carpeta descomprimida",
                "y luego haga clic derecho en Instalar-Caja.bat -> Ejecutar como administrador.",
                "");

        private static async Task EscribirEntradaTextoAsync(ZipArchive zip, string nombre, string contenido)
        {
            var entry = zip.CreateEntry(nombre, CompressionLevel.Optimal);
            using var stream = entry.Open();
            var bytes = Encoding.UTF8.GetBytes(contenido);
            await stream.WriteAsync(bytes, 0, bytes.Length);
        }
    }

    public class UpsertEstacionCajaDto
    {
        public int EmpresaId { get; set; }
        public string? CodigoEstacion { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string? TipoEstacion { get; set; }
        public string? UrlAgenteFiscal { get; set; }
        public string? ApiKeyAgente { get; set; }
        public string? PuertoComDetectado { get; set; }
        public string? SerialMaquinaFiscal { get; set; }
        public bool? Activa { get; set; }
        public DateTime? UltimaVerificacionUtc { get; set; }
    }
}
