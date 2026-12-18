using System.Reflection;

namespace VeilWindow.Services;

/// <summary>
/// Single source of truth for the application version: version.txt.
/// The file is embedded as a resource at build time, and also drives the
/// assembly/exe version through VeilWindow.csproj. Falls back to the assembly
/// version (which is itself derived from version.txt) if the resource is missing.
/// </summary>
public static class VersionInfo
{
    private const string ResourceSuffix = "version.txt";

    public static string Display
    {
        get
        {
            var assembly = Assembly.GetExecutingAssembly();

            foreach (var name in assembly.GetManifestResourceNames())
            {
                if (!name.EndsWith(ResourceSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;

                using var stream = assembly.GetManifestResourceStream(name);
                if (stream is null) continue;

                using var reader = new StreamReader(stream);
                var text = reader.ReadToEnd().Trim();
                if (text.Length > 0) return text;
            }

            var version = assembly.GetName().Version;
            return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }
}
