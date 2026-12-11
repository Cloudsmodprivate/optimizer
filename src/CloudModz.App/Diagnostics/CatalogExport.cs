using System.Globalization;
using System.IO;
using System.Text;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Optimization.Catalog;

namespace CloudModz.App.Diagnostics;

/// <summary>
/// Uso: CloudModzOptimizer.exe --catalog &lt;archivo.csv&gt;
/// Exporta la biblioteca integrada para revisión y documentación, sin abrir ventanas.
/// </summary>
public static class CatalogExport
{
    public static string? GetOutputPath(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].Equals("--catalog", StringComparison.OrdinalIgnoreCase)) continue;
            return i + 1 < args.Length ? args[i + 1] : null;
        }

        return null;
    }

    public static int Write(string path)
    {
        var catalog = TweakCatalog.Build();
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var builder = new StringBuilder();
        builder.AppendLine("Id;Nombre;Categoria;Riesgo;Perfiles;RequiereReinicio;Restricciones;Beneficio;Cambios");

        foreach (var tweak in catalog)
        {
            var profiles = tweak.Profiles.Count == 0 ? "-" : string.Join(", ", tweak.Profiles);
            var requirements = tweak.Compatibility
                .Where(c => c.Kind != RequirementKind.Always)
                .Select(c => c.Kind + "=" + c.Value)
                .ToList();
            var changes = tweak.Changes.Select(Describe).ToList();

            builder.AppendLine(string.Join(';',
                Field(tweak.Id),
                Field(tweak.Name),
                Field(tweak.CategoryLabel),
                Field(tweak.RiskLabel),
                Field(profiles),
                Field(tweak.RequiresRestart ? "Sí" : "No"),
                Field(requirements.Count == 0 ? "-" : string.Join(" | ", requirements)),
                Field(tweak.ExpectedBenefit),
                Field(string.Join(" | ", changes))));
        }

        File.WriteAllText(fullPath, builder.ToString(), new UTF8Encoding(true));
        return catalog.Count;
    }

    private static string Describe(SystemChange change) => change.Id + ": " + change.Title;

    private static string Field(string value) =>
        value.Replace(';', ',').Replace("\r", " ").Replace("\n", " ");
}
