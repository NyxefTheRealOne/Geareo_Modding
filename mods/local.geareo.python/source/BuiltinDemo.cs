using UnityEngine;

namespace GeareoPython;

internal static class BuiltinDemo
{
    internal static void Install(string modDirectory)
    {
        const string title = "Python Stepper Demo";
        string source = Path.Combine(modDirectory, "builtin_projects", title);
        if (!Directory.Exists(source))
            return;

        string target = Path.Combine(Application.persistentDataPath, "projects", "_builtin", title);
        try
        {
            Directory.CreateDirectory(target);
            foreach (string file in new[] { "data.json", "thumbnail.png", "manifest.json" })
            {
                string bundled = Path.Combine(source, file);
                string installed = Path.Combine(target, file);
                if (File.Exists(installed) && File.ReadAllBytes(bundled).AsSpan().SequenceEqual(File.ReadAllBytes(installed)))
                    continue;

                string staging = installed + ".tmp";
                File.Copy(bundled, staging, overwrite: true);
                File.Move(staging, installed, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PythonCircuitsMod.Logger.LogWarning($"Could not install the Python Stepper Demo. {ex.Message}");
        }
    }
}
