using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

[assembly: AssemblyTitle("Geareo Mod Loader Setup")]
[assembly: AssemblyProduct("Geareo Mod Loader")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

internal static class Setup
{
    private const string Title = "Geareo Mod Loader Setup";
    private const string BootstrapUrl = "https://builds.bepinex.dev/projects/bepinex_be/793/" +
        "BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip";
    private const string BootstrapHash = "5b63d7d0e92a2448ccd13b738ff95ff1cc1026c6d718555d4df8e6c824953ac4";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            string root = args.Length > 0 ? args[0] : ChooseGameFolder();
            if (root == null)
                return 0;
            root = Path.GetFullPath(root);
            if (!IsGameFolder(root))
                throw new InvalidOperationException("Select the folder containing geareo.exe and geareo_Data.");
            if (args.Length == 2)
                WaitForGame(int.Parse(args[1]));
            if (GameIsRunning())
                throw new InvalidOperationException("Close Geareo before running setup.");
            Install(root);
            if (args.Length == 0)
                MessageBox.Show("Mod Loader installed. Start Geareo and select Mods.", Title,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static bool IsGameFolder(string root)
    {
        return File.Exists(Path.Combine(root, "geareo.exe")) &&
            Directory.Exists(Path.Combine(root, "geareo_Data"));
    }

    private static string ChooseGameFolder()
    {
        using (var dialog = new FolderBrowserDialog())
        {
            dialog.Description = "Select the Geareo folder containing geareo.exe.";
            dialog.ShowNewFolderButton = false;
            string steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                @"Steam\steamapps\common\Geareo");
            if (IsGameFolder(steam))
                dialog.SelectedPath = steam;
            return dialog.ShowDialog() == DialogResult.OK ? dialog.SelectedPath : null;
        }
    }

    private static void WaitForGame(int pid)
    {
        Process game;
        try { game = Process.GetProcessById(pid); }
        catch (ArgumentException) { return; }
        using (game)
        {
            if (game.ProcessName.Equals("geareo", StringComparison.OrdinalIgnoreCase) && !game.WaitForExit(60000))
                throw new InvalidOperationException("Geareo is still running. Close it and run setup again.");
        }
    }

    private static bool GameIsRunning()
    {
        var games = Process.GetProcessesByName("geareo");
        foreach (Process game in games)
            game.Dispose();
        return games.Length > 0;
    }

    private static void Install(string root)
    {
        string loader = Path.Combine(root, @"BepInEx\plugins\GeareoModLoader\GeareoModLoader.dll");
        var added = new List<string>();
        try
        {
            if (!File.Exists(Path.Combine(root, @"BepInEx\core\BepInEx.Unity.IL2CPP.dll")))
                InstallBootstrap(root, added);
            Directory.CreateDirectory(Path.GetDirectoryName(loader));
            string staging = loader + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("Loader"))
                using (Stream file = File.Create(staging))
                    payload.CopyTo(file);
                if (File.Exists(loader))
                    File.Replace(staging, loader, null);
                else
                    File.Move(staging, loader);
            }
            finally
            {
                File.Delete(staging);
            }
        }
        catch
        {
            foreach (string file in added)
                File.Delete(file);
            throw;
        }
    }

    private static void InstallBootstrap(string root, List<string> added)
    {
        string staging = Path.Combine(Path.GetTempPath(), "GeareoBepInEx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            string zip = Path.Combine(staging, "bepinex.zip");
            string contents = Path.Combine(staging, "contents");
            using (var web = new WebClient())
                web.DownloadFile(BootstrapUrl, zip);
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(zip))
            {
                string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (!hash.Equals(BootstrapHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("BepInEx download failed its SHA-256 check.");
            }
            ZipFile.ExtractToDirectory(zip, contents);
            var files = new List<KeyValuePair<string, string>>();
            foreach (string source in Directory.GetFiles(contents, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(root, source.Substring(contents.Length + 1));
                if (File.Exists(target))
                    throw new IOException("An existing file blocks BepInEx setup. " + target);
                files.Add(new KeyValuePair<string, string>(source, target));
            }
            foreach (var file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.Value));
                using (var output = new FileStream(file.Value, FileMode.CreateNew, FileAccess.Write))
                {
                    added.Add(file.Value);
                    using (var input = File.OpenRead(file.Key))
                        input.CopyTo(output);
                }
            }
        }
        finally
        {
            Directory.Delete(staging, true);
        }
    }
}
