#nullable enable
namespace Tyted.API.Services;

/// <summary>
/// Catálogo estático del Decreto N° 1.808 (retenciones de ISLR) para la matriz tridimensional
/// (Tipo de Sujeto × Concepto de Retención × Unidad Tributaria vigente por fecha).
/// </summary>
public static class CatalogoIslr
{
    /// <summary>Unidad Tributaria por DEFECTO (siembra/fallback si no hay fila histórica vigente).</summary>
    public const decimal UnidadTributariaDefault = 43m;

    private const decimal FactorBaseMinimaUt = 83.3334m;

    /// <summary>Umbral mínimo de base imponible (Bs.) para PN-R: 83,3334 × UT vigente.</summary>
    public static decimal CalcularBaseMinimaBs(decimal unidadTributaria)
        => Math.Round(FactorBaseMinimaUt * unidadTributaria, 2, MidpointRounding.AwayFromZero);

    /// <summary>Factor directo en UT del sustraendo: 0,833334 (1%) o 2,500002 (3%).</summary>
    public static decimal ObtenerFactorSustraendoUt(decimal porcentaje, bool aplicaSustraendo, string? tipoPersona)
    {
        var sujeto = NormalizarTipoSujeto(tipoPersona);
        if (!aplicaSustraendo || sujeto != "PNR" || porcentaje <= 0m) return 0m;
        return Math.Round(FactorBaseMinimaUt * (porcentaje / 100m), 6, MidpointRounding.AwayFromZero);
    }

    /// <summary>Sustraendo = 83,3334 × UT vigente × (% / 100) (redondeado a 2 decimales).</summary>
    public static decimal CalcularSustraendo(decimal porcentaje, decimal unidadTributaria)
        => Math.Round(FactorBaseMinimaUt * unidadTributaria * (porcentaje / 100m), 2, MidpointRounding.AwayFromZero);

    /// <summary>Normaliza guiones y espacios en tipos de sujeto: PN-R → PNR, PN-NR → PNNR, PJ-D → PJD, PJ-ND → PJND.</summary>
    public static string NormalizarTipoSujeto(string? raw)
    {
        var norm = (raw ?? "PNR").Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
        return norm switch
        {
            "PNR" or "PNNR" or "PJD" or "PJND" => norm,
            _ => norm
        };
    }

    /// <summary>
    /// Fila de la matriz Decreto 1.808: código interno, código SENIAT 3 dígitos (nullable hasta configurar si no existe en catálogo oficial),
    /// descripción, tipo sujeto normalizado (PNR/PNNR/PJD/PJND), % base imponible, tarifa %, Tarifa 2 (PJND), sustraendo, factor UT y control NA.
    /// </summary>
    public record FilaIslr(
        string? CodigoInterno,
        string? Codigo,
        string Nombre,
        string TipoPersona,
        decimal PorcentajeBase,
        decimal Porcentaje,
        bool EsTarifa2,
        bool AplicaSustraendo,
        decimal FactorSustraendoUt,
        bool PermiteControlNA = false);

    public static readonly FilaIslr[] Completar =
    {
        // HONORARIOS PROFESIONALES NO MERCANTILES (Art. 9, Num. 1)
        new("HON-01", "002", "Honorarios Profesionales No Mercantiles", "PNR", 100m, 3m, false, true, 2.500002m),
        new("HON-02", "003", "Honorarios Profesionales No Mercantiles", "PNNR", 90m, 34m, false, false, 0m),
        new("HON-03", "004", "Honorarios Profesionales No Mercantiles", "PJD", 100m, 5m, false, false, 0m),
        new("HON-04", null,  "Honorarios Profesionales No Mercantiles (Tarifa 2)", "PJND", 90m, 0m, true, false, 0m),
        new(null,     "006", "Honorarios Profesionales Mancomunados No Mercantiles", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "007", "Honorarios Profesionales Mancomunados No Mercantiles", "PNNR", 90m, 34m, false, false, 0m),
        new(null,     "008", "Honorarios Profesionales Mancomunados No Mercantiles", "PJD", 100m, 5m, false, false, 0m),
        new(null,     "010", "Honorarios a Jinetes, Veterinarios, Preparadores o Entrenadores", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "011", "Honorarios a Jinetes, Veterinarios, Preparadores o Entrenadores", "PNNR", 90m, 34m, false, false, 0m),
        new(null,     "012", "Honorarios pagados por Clínicas, Hospitales, Bufetes, Colegios Profesionales", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "013", "Honorarios pagados por Clínicas, Hospitales, Bufetes, Colegios Profesionales", "PNNR", 90m, 34m, false, false, 0m),

        // COMISIONES (Num. 2 y 3)
        new("COM-01", "014", "Comisiones por venta de bienes inmuebles", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "015", "Comisiones por venta de bienes inmuebles", "PNNR", 100m, 34m, false, false, 0m),
        new("COM-03", "016", "Comisiones por venta de bienes inmuebles", "PJD", 100m, 5m, false, false, 0m),
        new(null,     "018", "Otras Comisiones (distintas a remuneraciones accesorias)", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "019", "Otras Comisiones (distintas a remuneraciones accesorias)", "PNNR", 100m, 34m, false, false, 0m),
        new(null,     "020", "Otras Comisiones (distintas a remuneraciones accesorias)", "PJD", 100m, 5m, false, false, 0m),

        // INTERESES (Num. 4)
        new("INT-01", "024", "Intereses pagados por concepto de préstamos y créditos", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "025", "Intereses pagados por concepto de préstamos y créditos", "PNNR", 95m, 34m, false, false, 0m),
        new("INT-03", "026", "Intereses pagados por concepto de préstamos y créditos", "PJD", 100m, 5m, false, false, 0m),

        // SERVICIOS TECNOLÓGICOS, ASISTENCIA TÉCNICA Y REGALÍAS (Num. 8, 9, 10)
        // Corregido: código 038 corresponde a PJND al 50% de base con Tarifa N° 2 (no PJD 34%).
        new("TEC-02", "038", "Servicios Tecnológicos prestados desde el exterior", "PJND", 50m, 0m, true, false, 0m),
        new("AST-02", null,  "Asistencia técnica prestada desde el exterior", "PJND", 30m, 0m, true, false, 0m),
        new("REG-02", null,  "Regalías y demás participaciones análogas", "PJND", 90m, 0m, true, false, 0m),

        // CONTRATISTAS / SERVICIOS EN GENERAL (Num. 11)
        new("CON-01", "053", "Contratistas y subcontratistas — obras y servicios", "PNR", 100m, 1m, false, true, 0.833334m),
        new("CON-02", "054", "Contratistas y subcontratistas — obras y servicios", "PNNR", 100m, 34m, false, false, 0m),
        new("CON-03", "055", "Contratistas y subcontratistas — obras y servicios", "PJD", 100m, 2m, false, false, 0m),
        new("CON-04", null,  "Contratistas y subcontratistas — obras y servicios (Tarifa 2)", "PJND", 100m, 0m, true, false, 0m),

        // ARRENDAMIENTO DE BIENES INMUEBLES (Num. 12)
        new("ARI-01", "057", "Arrendamiento de Bienes Inmuebles", "PNR", 100m, 3m, false, true, 2.500002m),
        new("ARI-02", "058", "Arrendamiento de Bienes Inmuebles", "PNNR", 100m, 34m, false, false, 0m),
        new("ARI-03", "059", "Arrendamiento de Bienes Inmuebles", "PJD", 100m, 5m, false, false, 0m),
        new("ARI-04", null,  "Arrendamiento de Bienes Inmuebles (Tarifa 2)", "PJND", 100m, 0m, true, false, 0m),

        // ARRENDAMIENTO DE BIENES MUEBLES (Num. 13)
        new("ARM-01", "061", "Arrendamiento de Bienes Muebles", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "062", "Arrendamiento de Bienes Muebles", "PNNR", 100m, 34m, false, false, 0m),
        new("ARM-03", "063", "Arrendamiento de Bienes Muebles", "PJD", 100m, 5m, false, false, 0m),

        // FLETES Y GASTOS DE TRANSPORTE NACIONAL (Num. 15)
        new("FLT-01", "071", "Fletes y Gastos de Transporte Nacional", "PNR", 100m, 1m, false, true, 0.833334m),
        new("FLT-02", "072", "Fletes y Gastos de Transporte Nacional", "PJD", 100m, 3m, false, false, 0m),

        // PAGOS DE EMPRESAS DE SEGURO (Num. 16)
        new("SEG-01", "073", "Pagos de aseguradoras (talleres/clínicas/corredores)", "PNR", 100m, 3m, false, true, 2.500002m),
        new("SEG-02", "074", "Pagos de aseguradoras (talleres/clínicas/corredores)", "PJD", 100m, 5m, false, false, 0m),

        // ADQUISICIÓN DE FONDOS DE COMERCIO
        new("FDC-01", "079", "Adquisición de Fondos de Comercio", "PNR", 100m, 3m, false, true, 2.500002m),
        new(null,     "080", "Adquisición de Fondos de Comercio", "PNNR", 100m, 34m, false, false, 0m),
        new("FDC-02", "081", "Adquisición de Fondos de Comercio", "PJD", 100m, 5m, false, false, 0m),

        // PUBLICIDAD Y PROPAGANDA (incluye alícuota especial radioemisoras 3%)
        new("PUB-01", "083", "Servicios de Publicidad y Propaganda", "PNR", 100m, 3m, false, true, 2.500002m),
        new("PUB-03", "084", "Servicios de Publicidad y Propaganda (medios generales)", "PJD", 100m, 5m, false, false, 0m),
        new("PUB-04", null,  "Publicidad y propaganda — empresas emisoras de radio", "PJD", 100m, 3m, false, false, 0m),

        // NÓMINA / SUELDOS Y SALARIOS (preparados en catálogo; control NA habilitado para futuro módulo nómina)
        new("SAL-01", null,  "Sueldos, salarios y remuneraciones similares (AR-I)", "PNR", 100m, 0m, false, false, 0m, PermiteControlNA: true),
        new("SAL-02", null,  "Sueldos, salarios y remuneraciones similares", "PNNR", 100m, 34m, false, false, 0m, PermiteControlNA: true),
    };
}
