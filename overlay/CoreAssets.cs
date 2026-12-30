using System.Reflection;
using System.Text;

namespace v2rayN;

/// <summary>
/// Makes the portable build self-contained while leaving the upstream core
/// discovery and update code unchanged. Existing files are kept so the
/// original core updater can install newer versions in the normal way.
/// </summary>
internal static class CoreAssets
{
    private const string ResourceMarker = ".Link.Bin.";

    internal static void Ensure()
    {
        try
        {
            var assembly = typeof(CoreAssets).Assembly;
            var resources = assembly.GetManifestResourceNames();
            var manifestName = resources.FirstOrDefault(name =>
                name.EndsWith(ResourceMarker + "manifest.txt", StringComparison.OrdinalIgnoreCase));
            if (manifestName is null)
            {
                return;
            }

            using var manifestStream = assembly.GetManifestResourceStream(manifestName);
            if (manifestStream is null)
            {
                return;
            }

            using var reader = new StreamReader(manifestStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var root = Path.Combine(AppContext.BaseDirectory, "bin");
            while (reader.ReadLine() is { } line)
            {
                var relative = line.Trim().Replace('\\', '/');
                if (relative.Length == 0 || relative.StartsWith('#') || Path.IsPathRooted(relative) || relative.Contains("..", StringComparison.Ordinal))
                {
                    continue;
                }

                var resourceSuffix = ResourceMarker + relative.Replace('/', '.');
                var resourceName = resources.FirstOrDefault(name =>
                    name.EndsWith(resourceSuffix, StringComparison.OrdinalIgnoreCase));
                if (resourceName is null)
                {
                    continue;
                }

                var target = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(target) && new FileInfo(target).Length > 0)
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var input = assembly.GetManifestResourceStream(resourceName);
                if (input is null)
                {
                    continue;
                }

                using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read);
                input.CopyTo(output);
            }
        }
        catch (Exception ex)
        {
            // Asset extraction must never prevent the upstream application from
            // opening. The log gives portable users a useful diagnostic.
            try
            {
                var log = Path.Combine(AppContext.BaseDirectory, "core-assets.log");
                File.AppendAllText(log, $"{DateTime.UtcNow:O} {ex}\r\n", Encoding.UTF8);
            }
            catch
            {
                // Ignore secondary logging failures during application startup.
            }
        }
    }
}
