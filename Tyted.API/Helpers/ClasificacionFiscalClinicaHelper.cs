using System;
using System.Collections.Generic;

namespace Tyted.API.Helpers
{
    public static class ClasificacionFiscalClinicaHelper
    {
        public static readonly HashSet<string> CategoriasPermitidas = new(StringComparer.OrdinalIgnoreCase)
        {
            "IMG_LAB",
            "ATENCION_CLINICA",
            "MEDICAMENTOS",
            "HOSPEDAJE",
            "COMIDA",
            "HONORARIOS_TERCEROS",
            "GRAVADOS_OTROS"
        };

        public static bool EsCategoriaValida(string? categoria)
        {
            if (string.IsNullOrWhiteSpace(categoria)) return false;
            return CategoriasPermitidas.Contains(categoria.Trim());
        }

        public static string? NormalizarCategoria(string? categoria)
        {
            if (string.IsNullOrWhiteSpace(categoria)) return null;
            var norm = categoria.Trim().ToUpperInvariant();
            return CategoriasPermitidas.Contains(norm) ? norm : null;
        }

        public static (string CategoriaFiscalClinica, bool EsInsumoDescartable) Resolver(
            string? categoriaExplicita,
            bool? esDescartableExplicito,
            string? naturalezaItem,
            decimal porcentajeIva,
            bool esServicio)
        {
            var nat = (naturalezaItem ?? (esServicio ? "SERVICIO" : "PRODUCTO")).Trim().ToUpperInvariant();
            if (nat == "HONORARIO")
                return ("HONORARIOS_TERCEROS", false);

            var catNorm = NormalizarCategoria(categoriaExplicita);
            if (catNorm != null)
            {
                if (catNorm == "HONORARIOS_TERCEROS")
                    return ("HONORARIOS_TERCEROS", false);

                if (porcentajeIva > 0m && catNorm != "COMIDA" && catNorm != "GRAVADOS_OTROS")
                    return ("GRAVADOS_OTROS", false);

                var descartable = catNorm == "ATENCION_CLINICA" && nat == "PRODUCTO"
                    ? (esDescartableExplicito ?? true)
                    : (esDescartableExplicito ?? false);
                return (catNorm, descartable);
            }

            if (nat == "HOSPEDAJE")
                return ("HOSPEDAJE", false);

            if (nat == "COMIDA")
                return ("COMIDA", false);

            if (porcentajeIva > 0m)
                return ("GRAVADOS_OTROS", false);

            if (nat == "SERVICIO" || esServicio)
                return ("ATENCION_CLINICA", false);

            return ("ATENCION_CLINICA", esDescartableExplicito ?? true);
        }
    }
}
