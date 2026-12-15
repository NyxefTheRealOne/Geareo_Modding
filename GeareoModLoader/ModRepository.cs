using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GeareoModLoader;

internal sealed record RepositoryMod(string Id, string Name, string Version, string Creator,
    string Description, string Package, string Sha256, string? Cover);
internal sealed record LoaderRelease(string Tag, string Url, string Sha256);

internal static class ModRepository
{
    internal const string Repository = "NyxefTheRealOne/Geareo_Modding";
    internal const string Installer = "GeareoModLoader-Setup.zip";
    internal const int CoverLimit = 1024 * 1024;
    private const int PackageLimit = 32 * 1024 * 1024;
    private const string Catalog = "https://raw.githubusercontent.com/" + Repository + "/main/mods/";
    private static readonly HttpClient Http = new();
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly Regex FileName = new(@"\A[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z");

    static ModRepository() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"GeareoModLoader/{Plugin.Version}");

    internal static async Task<RepositoryMod[]> LoadCatalog()
    {
        var catalog = JsonSerializer.Deserialize<RepositoryMod[]>(
            await Download(Catalog + "catalog.json", 256 * 1024).ConfigureAwait(false), Json);
        if (catalog is null || catalog.Any(mod => mod is null || !ModLibrary.IsValidId(mod.Id) ||
            string.IsNullOrWhiteSpace(mod.Name) || string.IsNullOrWhiteSpace(mod.Version) ||
            string.IsNullOrWhiteSpace(mod.Creator) || !IsFile(mod.Package, ".zip") ||
            !IsHash(mod.Sha256) || (mod.Cover is not null && !IsFile(mod.Cover, ".png"))) ||
            catalog.Select(mod => mod.Id).Distinct().Count() != catalog.Length)
            throw new InvalidDataException("Invalid mod catalog.");
        return catalog;
    }

    internal static Task<byte[]> LoadCover(RepositoryMod mod) =>
        Download(Catalog + mod.Id + "/" + mod.Cover, CoverLimit);

    internal static async Task Install(RepositoryMod mod, string root)
    {
        byte[] zip = await Download(Catalog + mod.Id + "/" + mod.Package, PackageLimit).ConfigureAwait(false);
        Verify(zip, mod.Sha256);
        string destination = Path.Combine(root, mod.Id);
        string staging = Path.Combine(root, ".downloads", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            using var stream = new MemoryStream(zip);
            using var archive = new ZipArchive(stream);
            if (archive.Entries.Count > 256 || archive.Entries.Any(entry => entry.Length > PackageLimit) ||
                archive.Entries.Sum(entry => entry.Length) > PackageLimit)
                throw new InvalidDataException("The mod package is too large.");
            // Extract to a new directory. The framework rejects entries that escape it.
            archive.ExtractToDirectory(staging);
            var manifest = ModLibrary.ReadManifest(staging);
            if (manifest.Id != mod.Id || manifest.Version != mod.Version)
                throw new InvalidDataException("The package does not match the catalog.");
            if (mod.Cover is not null && !File.Exists(Path.Combine(staging, "cover.png")))
                File.WriteAllBytes(Path.Combine(staging, "cover.png"), await LoadCover(mod).ConfigureAwait(false));
            Directory.Move(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    internal static async Task<LoaderRelease?> CheckForUpdate()
    {
        byte[] response;
        try
        {
            response = await Download($"https://api.github.com/repos/{Repository}/releases/latest",
                512 * 1024).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        using var release = JsonDocument.Parse(response);
        var root = release.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Regex.IsMatch(tag, @"\Av?\d+\.\d+(?:\.\d+)?\z") ||
            !Version.TryParse(tag.TrimStart('v'), out var version) ||
            new Version(version.Major, version.Minor, Math.Max(0, version.Build)) <= Version.Parse(Plugin.Version))
            return null;
        string url = $"https://github.com/{Repository}/releases/download/{tag}/{Installer}";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != Installer ||
                asset.GetProperty("browser_download_url").GetString() != url ||
                !asset.TryGetProperty("digest", out var value))
                continue;
            string digest = value.GetString() ?? "";
            if (digest.StartsWith("sha256:", StringComparison.Ordinal) && IsHash(digest[7..]))
                return new LoaderRelease(tag, url, digest[7..]);
        }
        return null;
    }

    internal static async Task<string> DownloadInstaller(LoaderRelease release)
    {
        byte[] installer = await Download(release.Url, 4 * 1024 * 1024).ConfigureAwait(false);
        return StageInstaller(installer, release.Sha256);
    }

    internal static string StageInstaller(byte[] installer, string hash)
    {
        Verify(installer, hash);
        using var archive = new ZipArchive(new MemoryStream(installer));
        string directory = Path.Combine(Path.GetTempPath(), $"GeareoUpdate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        const string script = "GeareoModLoader-Setup.ps1";
        try
        {
            foreach (string name in new[] { script, "GeareoModLoader.dll" })
            {
                var entry = archive.GetEntry(name);
                if (entry is null || entry.Length is <= 0 or > 1024 * 1024)
                    throw new InvalidDataException($"The update ZIP is missing a valid {name}.");
                entry.ExtractToFile(Path.Combine(directory, name));
            }
            return Path.Combine(directory, script);
        }
        catch
        {
            Directory.Delete(directory, recursive: true);
            throw;
        }
    }

    internal static Process StartInstaller(string script, string gameRoot, int processId)
    {
        string powershell = Path.Combine(Environment.SystemDirectory,
            "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powershell) { UseShellExecute = true };
        foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass",
            "-File", script, "-UpdatePackage", "-GameDirectory", gameRoot,
            "-WaitForProcessId", processId.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(arg);
        try
        {
            return Process.Start(start) ?? throw new InvalidOperationException("The installer did not start.");
        }
        catch
        {
            Directory.Delete(Path.GetDirectoryName(script)!, recursive: true);
            throw;
        }
    }

    private static async Task<byte[]> Download(string url, int limit)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead,
            timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException("The download is too large.");
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var result = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) != 0)
        {
            if (result.Length + read > limit)
                throw new InvalidDataException("The download is too large.");
            result.Write(buffer, 0, read);
        }
        return result.ToArray();
    }

    private static bool IsFile(string? name, string extension) =>
        name is not null && FileName.IsMatch(name) && name.EndsWith(extension, StringComparison.Ordinal);

    private static bool IsHash(string? hash) =>
        hash is not null && hash.Length == 64 && hash.All(Uri.IsHexDigit);

    private static void Verify(byte[] contents, string hash)
    {
        if (!Convert.ToHexString(SHA256.HashData(contents)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The download failed its SHA-256 check.");
    }
}
