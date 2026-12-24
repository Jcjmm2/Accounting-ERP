using System.Globalization;
using System.Text;
using Tyted.FiscalAgent.Models;

namespace Tyted.FiscalAgent.Services;

public static class TfhkaProtocol
{
    public const byte STX = 0x02;
    public const byte ETX = 0x03;
    public const byte ENQ = 0x05;
    public const byte ACK = 0x06;
    public const byte NAK = 0x15;
    public const byte LF = 0x0A;

    /// <summary>Calcula el LRC (XOR) de los bytes de datos hasta ETX (0x03) inclusive.</summary>
    public static byte CalcularLrc(ReadOnlySpan<byte> payloadIncluyendoEtx)
    {
        byte lrc = 0;
        for (int i = 0; i < payloadIncluyendoEtx.Length; i++)
            lrc ^= payloadIncluyendoEtx[i];
        return lrc;
    }

    /// <summary>Construye la trama TFHKA completa: STX + ASCII + ETX + LRC.</summary>
    public static byte[] ConstruirTrama(string comando)
    {
        ArgumentException.ThrowIfNullOrEmpty(comando);
        var ascii = Encoding.ASCII.GetBytes(comando);
        var trama = new byte[ascii.Length + 3];
        trama[0] = STX;
        Buffer.BlockCopy(ascii, 0, trama, 1, ascii.Length);
        trama[ascii.Length + 1] = ETX;
        trama[ascii.Length + 2] = CalcularLrc(trama.AsSpan(1, ascii.Length + 1));
        return trama;
    }

    /// <summary>Valida el encapsulado STX..ETX..LRC y devuelve el payload interior sin STX, ETX ni LRC.</summary>
    public static bool IntentarExtraerPayload(ReadOnlySpan<byte> trama, out byte[] payload)
    {
        payload = [];
        if (trama.Length < 4 || trama[0] != STX || trama[^2] != ETX)
            return false;

        var esperado = CalcularLrc(trama[1..^1]);
        if (esperado != trama[^1])
            return false;

        payload = trama[1..^2].ToArray();
        return true;
    }

    /// <summary>Desenvuelve la trama descartando STX, ETX y LRC (even si viene sin validar LRC para lecturas flexibles).</summary>
    public static byte[] DesenvolverPayload(ReadOnlySpan<byte> buffer)
    {
        int start = buffer.Length > 0 && buffer[0] == STX ? 1 : 0;
        var slice = buffer[start..];
        int etxIdx = slice.IndexOf(ETX);
        if (etxIdx >= 0)
            slice = slice[..etxIdx];
        return slice.ToArray();
    }

    public static EnqEstado ParsearEnq(byte status, byte error)
    {
        bool modoFiscal = (status & 0x20) != 0;
        int subEstado = status & 0x0F;
        bool ocupada = (status & 0x08) != 0;
        bool docAbierto = (subEstado & 0x07) == 0x01;
        bool docNoFiscalAbierto = (subEstado & 0x07) == 0x02;
        bool hayError = error != 0x40 && error != 0x00;
        bool enEspera = !ocupada && !docAbierto && !docNoFiscalAbierto && !hayError;
        bool sinPapel = error == 0x41 || error == 0x42;
        bool tapaAbierta = error == 0x42 || error == 0x4A;

        string descEstado = status switch
        {
            0x60 => "Modo Fiscal en espera",
            0x61 => "Modo Fiscal con documento fiscal abierto",
            0x62 => "Modo Fiscal con documento no fiscal abierto",
            0x40 => "No Fiscal en espera",
            _ when ocupada => "Impresora fiscal ocupada",
            _ => modoFiscal ? "Modo Fiscal activo" : "Estado desconocido"
        };

        string descError = error switch
        {
            0x40 => "Sin error",
            0x41 => "Sin papel / fin de rollo",
            0x42 => "Tapa abierta o error mecánico de papel",
            0x43 => "Error en secuencia de comando o estado fiscal inválido",
            0x48 => "Error de memoria fiscal",
            0x50 => "Comando inválido en estado actual",
            0x54 => "Memoria de auditoría o fiscal llena",
            _ => $"Código error 0x{error:X2}"
        };

        return new EnqEstado
        {
            ModoFiscal = modoFiscal,
            EnEspera = enEspera,
            DocumentoAbierto = docAbierto,
            DocumentoNoFiscalAbierto = docNoFiscalAbierto,
            ImpresoraOcupada = ocupada,
            HayError = hayError,
            SinPapel = sinPapel,
            TapaAbierta = tapaAbierta,
            StatusByte = status,
            ErrorByte = error,
            DescripcionEstado = descEstado,
            DescripcionError = descError
        };
    }

    public static EstadoS1 ParsearS1(ReadOnlySpan<byte> frameOrPayload)
    {
        var payload = DesenvolverPayload(frameOrPayload);
        var texto = Encoding.ASCII.GetString(payload);
        var campos = texto.Split('\n');

        // Remover campo final vacío producido por 0x0A justo antes de ETX
        int len = campos.Length;
        while (len > 0 && campos[len - 1].Length == 0)
            len--;

        var lista = campos[..len].ToList();
        if (lista.Count > 0)
        {
            if (lista[0].Equals("S1", StringComparison.Ordinal))
                lista.RemoveAt(0);
            else if (lista[0].StartsWith("S1", StringComparison.Ordinal))
                lista[0] = lista[0][2..];
        }

        if (lista.Count < 16)
            throw new FormatException($"Respuesta S1 incompleta: se esperaban 16 campos y se recibieron {lista.Count}.");

        var rif = lista[12].Trim();
        return new EstadoS1
        {
            Cajero = lista[0].Trim(),
            VentasDiariasTotalesBs = ParsearMontoCentavos(lista[1]),
            UltimaFactura = lista[2].Trim(),
            FacturasHoy = ParsearEntero(lista[3]),
            UltimaND = lista[4].Trim(),
            NotasDebitoHoy = ParsearEntero(lista[5]),
            UltimaNC = lista[6].Trim(),
            NotasCreditoHoy = ParsearEntero(lista[7]),
            UltimoNoFiscal = lista[8].Trim(),
            NoFiscalesHoy = ParsearEntero(lista[9]),
            ContadorReportesAuditoria = ParsearEntero(lista[10]),
            UltimoZ = ParsearEntero(lista[11]),
            Rif = rif,
            RifNormalizado = NormalizarRif(rif),
            Serial = lista[13].Trim().ToUpperInvariant(),
            HoraEquipo = FormatearHora(lista[14].Trim()),
            FechaEquipo = FormatearFecha(lista[15].Trim())
        };
    }

    public static EstadoS2 ParsearS2(ReadOnlySpan<byte> frameOrPayload)
    {
        var payload = DesenvolverPayload(frameOrPayload);
        var texto = Encoding.ASCII.GetString(payload);
        var campos = texto.Split('\n');

        int len = campos.Length;
        while (len > 0 && campos[len - 1].Length == 0)
            len--;

        var lista = campos[..len].ToList();
        if (lista.Count > 0)
        {
            if (lista[0].Equals("S2", StringComparison.Ordinal))
                lista.RemoveAt(0);
            else if (lista[0].StartsWith("S2", StringComparison.Ordinal))
                lista[0] = lista[0][2..];
        }

        if (lista.Count < 7)
            throw new FormatException($"Respuesta S2 incompleta: se esperaban 7 campos y se recibieron {lista.Count}.");

        return new EstadoS2
        {
            SubtotalBaseBs = ParsearMontoCentavos(lista[0]),
            IvaBs = ParsearMontoCentavos(lista[1]),
            TotalConIgtfProyectadoBs = ParsearMontoCentavos(lista[2]),
            EstadoCondicion = lista[3].Trim(),
            TotalConIvaBs = ParsearMontoCentavos(lista[4]),
            CantidadPagos = ParsearEntero(lista[5]),
            CantidadItems = ParsearEntero(lista[6])
        };
    }

    public static EstadoS3 ParsearS3(ReadOnlySpan<byte> frameOrPayload)
    {
        var payload = DesenvolverPayload(frameOrPayload);
        var texto = Encoding.ASCII.GetString(payload);
        var campos = texto.Split('\n');

        int len = campos.Length;
        while (len > 0 && campos[len - 1].Length == 0)
            len--;

        var lista = campos[..len].ToList();
        if (lista.Count > 0)
        {
            if (lista[0].Equals("S3", StringComparison.Ordinal))
                lista.RemoveAt(0);
            else if (lista[0].StartsWith("S3", StringComparison.Ordinal))
                lista[0] = lista[0][2..];
        }

        if (lista.Count < 4)
            throw new FormatException($"Respuesta S3 incompleta: se esperaban 4 campos y se recibieron {lista.Count}.");

        var flags = lista[3].Trim();
        return new EstadoS3
        {
            Tasa1 = ParsearTasa(lista[0].Trim()),
            Tasa2 = ParsearTasa(lista[1].Trim()),
            Tasa3 = ParsearTasa(lista[2].Trim()),
            FlagsRaw = flags,
            Flag21 = ExtraerFlag(flags, 21),
            Flag50 = ExtraerFlag(flags, 50)
        };
    }

    /// <summary>
    /// Formatea un renglón fiscal Flag 21 = "00" (precio 10 díg = 8 ent + 2 dec, cantidad 8 díg = 5 ent + 3 dec).
    /// Si precioIncluyeIva es true, descuenta la alícuota para enviar el precio unitario base SIN IVA.
    /// </summary>
    public static string FormatearComandoRenglon(
        string tipoDocumento,
        RenglonFiscalDto item,
        bool defaultPrecioIncluyeIva,
        int anchoMaximoLinea = 36)
    {
        if (item.Cantidad <= 0)
            throw new ArgumentException($"La cantidad del ítem '{item.Descripcion}' debe ser mayor a cero.");
        if (item.PrecioUnitarioBs < 0)
            throw new ArgumentException($"El precio del ítem '{item.Descripcion}' no puede ser negativo.");

        var alicuota = Math.Round(item.AlicuotaIva, 2);
        var prefijo = (tipoDocumento.ToUpperInvariant(), alicuota) switch
        {
            ("01", 0m) => " ",
            ("01", 16m) => "!",
            ("01", 8m) => "\"",
            ("01", 31m) => "#",
            ("03", 0m) => "d0",
            ("03", 16m) => "d1",
            ("03", 8m) => "d2",
            ("03", 31m) => "d3",
            ("02", 0m) => "`0",
            ("02", 16m) => "`1",
            ("02", 8m) => "`2",
            ("02", 31m) => "`3",
            _ => throw new ArgumentException($"Combinación inválida de documento ({tipoDocumento}) y alícuota IVA ({alicuota}%).")
        };

        var incluyeIva = item.PrecioIncluyeIva ?? defaultPrecioIncluyeIva;
        var precioSinIva = incluyeIva && alicuota > 0m
            ? Math.Round(item.PrecioUnitarioBs / (1m + alicuota / 100m), 2, MidpointRounding.AwayFromZero)
            : Math.Round(item.PrecioUnitarioBs, 2, MidpointRounding.AwayFromZero);

        long precioEnt = (long)Math.Round(precioSinIva * 100m, 0, MidpointRounding.AwayFromZero);
        long cantEnt = (long)Math.Round(item.Cantidad * 1000m, 0, MidpointRounding.AwayFromZero);
        var desc = SanitizarTexto(item.Descripcion, anchoMaximoLinea);
        if (string.IsNullOrEmpty(desc)) desc = "ITEM";

        return $"{prefijo}{precioEnt:0000000000}{cantEnt:00000000}{desc}";
    }

    /// <summary>Construye comando de pago total (1 + código 2 díg.) o parcial (2 + código 2 díg. + monto 12 díg.).</summary>
    public static string FormatearPagoTotal(string codigo2Dig) => $"1{NormalizarCodigoMedio(codigo2Dig)}";

    public static string FormatearPagoParcial(string codigo2Dig, decimal montoBs)
    {
        if (montoBs <= 0)
            throw new ArgumentException("El monto del pago parcial debe ser mayor a cero.");
        long centavos = (long)Math.Round(montoBs * 100m, 0, MidpointRounding.AwayFromZero);
        return $"2{NormalizarCodigoMedio(codigo2Dig)}{centavos:000000000000}";
    }

    /// <summary>
    /// Translitera tildes y ñ a ASCII imprimible (32..126), elimina caracteres de control y trunca.
    /// </summary>
    public static string SanitizarTexto(string? texto, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(texto)) return string.Empty;

        var pre = texto
            .Replace('ñ', 'n').Replace('Ñ', 'N')
            .Replace('ü', 'u').Replace('Ü', 'U');

        var decomposed = pre.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (c >= 32 && c <= 126) sb.Append(c);
            else if (char.IsWhiteSpace(c)) sb.Append(' ');
        }

        var colapsado = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return maxLen > 0 && colapsado.Length > maxLen ? colapsado[..maxLen] : colapsado;
    }

    public static string NormalizarRif(string? rif)
    {
        if (string.IsNullOrWhiteSpace(rif)) return string.Empty;
        var chars = rif.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    public static string FormatearFechaDdMmYy(string? fechaInput)
    {
        if (string.IsNullOrWhiteSpace(fechaInput))
            throw new ArgumentException("La fecha del documento afectado es obligatoria.");

        var trim = fechaInput.Trim();
        if (DateTime.TryParseExact(trim, ["dd-MM-yy", "dd/MM/yy", "yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return dt.ToString("dd-MM-yy", CultureInfo.InvariantCulture);
        }
        if (DateTime.TryParse(trim, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            return dt.ToString("dd-MM-yy", CultureInfo.InvariantCulture);

        throw new ArgumentException($"Formato de fecha inválido: '{fechaInput}'. Use dd-MM-yy o YYYY-MM-DD.");
    }

    public static string FormatearNumeroFactura8Digitos(string? numero)
    {
        var limpio = new string((numero ?? string.Empty).Where(char.IsDigit).ToArray());
        if (string.IsNullOrEmpty(limpio))
            throw new ArgumentException($"Número de factura afectada inválido: '{numero}'.");
        return limpio.Length > 8 ? limpio[^8..] : limpio.PadLeft(8, '0');
    }

    private static string NormalizarCodigoMedio(string codigo)
    {
        var dig = new string((codigo ?? string.Empty).Where(char.IsDigit).ToArray());
        if (dig.Length == 0 || dig.Length > 2)
            throw new ArgumentException($"Código de medio de pago fiscal inválido: '{codigo}'.");
        return dig.PadLeft(2, '0');
    }

    private static TasaFiscalInfo ParsearTasa(string raw)
    {
        if (raw.Length < 5)
            return new TasaFiscalInfo { Raw = raw, TipoIva = '2', Porcentaje = 0m };
        char tipo = raw[0];
        decimal pct = long.TryParse(raw[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v / 100m
            : 0m;
        return new TasaFiscalInfo { Raw = raw, TipoIva = tipo, Porcentaje = pct };
    }

    private static string ExtraerFlag(string flags, int indice)
    {
        int start = indice * 2;
        return flags.Length >= start + 2 ? flags.Substring(start, 2) : "00";
    }

    private static decimal ParsearMontoCentavos(string raw)
    {
        var s = raw.Trim();
        if (s.Length == 0) return 0m;
        bool negativo = s.StartsWith('-');
        var digitos = new string(s.Where(char.IsDigit).ToArray());
        if (!long.TryParse(digitos, NumberStyles.None, CultureInfo.InvariantCulture, out var centavos))
            return 0m;
        decimal val = centavos / 100m;
        return negativo ? -val : val;
    }

    private static int ParsearEntero(string raw)
    {
        var digitos = new string((raw ?? string.Empty).Where(char.IsDigit).ToArray());
        return int.TryParse(digitos, NumberStyles.None, CultureInfo.InvariantCulture, out var val) ? val : 0;
    }

    private static string FormatearHora(string hhmmss)
    {
        if (hhmmss.Length == 6 && hhmmss.All(char.IsDigit))
            return $"{hhmmss[..2]}:{hhmmss[2..4]}:{hhmmss[4..6]}";
        return hhmmss;
    }

    private static string FormatearFecha(string ddmmyy)
    {
        if (ddmmyy.Length == 6 && ddmmyy.All(char.IsDigit))
            return $"{ddmmyy[..2]}/{ddmmyy[2..4]}/20{ddmmyy[4..6]}";
        return ddmmyy;
    }
}
