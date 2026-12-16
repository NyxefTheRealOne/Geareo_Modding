using System.Text.Json;

namespace GeareoModLoader;

internal sealed partial class ModLibrary
{
    private sealed record PendingChange(string Folder, string Version, bool Update);
    private string ChangesRoot => Path.Combine(Root, ".changes");

    internal bool IsPending(ModPackage package) =>
        Directory.Exists(Path.Combine(ChangesRoot, package.Manifest.Id));

    internal bool NeedsRestart(ModPackage package) => _attempted.ContainsKey(package.Manifest.Id);

    internal async Task QueueChange(ModPackage package, RepositoryMod? update)
    {
        Directory.CreateDirectory(ChangesRoot);
        RejectLink(ChangesRoot);
        string staging = Path.Combine(ChangesRoot, "." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            if (update is not null)
                await ModRepository.StagePackage(update, Path.Combine(staging, "replacement")).ConfigureAwait(false);
            var change = new PendingChange(Path.GetFileName(package.Directory), package.Manifest.Version, update is not null);
            File.WriteAllText(Path.Combine(staging, "change.json"), JsonSerializer.Serialize(change));
            Directory.Move(staging, Path.Combine(ChangesRoot, package.Manifest.Id));
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private void ApplyPendingChanges()
    {
        if (!Directory.Exists(ChangesRoot))
            return;
        try
        {
            RejectLink(ChangesRoot);
            foreach (string folder in Directory.GetDirectories(ChangesRoot))
            {
                string id = Path.GetFileName(folder);
                if (IsValidId(id))
                    ApplyChange(id);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex);
        }
    }

    internal bool ApplyChange(string id)
    {
        string work = Path.Combine(ChangesRoot, id);
        try
        {
            RejectLink(ChangesRoot);
            RejectLink(work);
            var change = JsonSerializer.Deserialize<PendingChange>(File.ReadAllText(Path.Combine(work, "change.json")));
            if (change is null || string.IsNullOrEmpty(change.Folder) ||
                Path.GetFileName(change.Folder) != change.Folder || change.Folder is "." or ".." or ".changes" or ".downloads")
                throw new InvalidDataException("Invalid package change.");

            string destination = Path.Combine(Root, change.Folder);
            string backup = Path.Combine(work, "previous");
            string replacement = Path.Combine(work, "replacement");
            if (!Directory.Exists(backup))
            {
                RejectLink(destination);
                var current = ReadManifest(destination);
                if (current.Id != id || current.Version != change.Version)
                    throw new InvalidDataException("The installed mod changed since this action was scheduled.");
                if (change.Update)
                    ValidateReplacement(replacement, id, change.Version);
                Directory.Move(destination, backup);
            }

            try
            {
                RejectLink(backup);
                if (change.Update && Directory.Exists(replacement))
                {
                    ValidateReplacement(replacement, id, change.Version);
                    Directory.Move(replacement, destination);
                }
                else if (!change.Update && _selection.ContainsKey(id))
                {
                    var next = new Dictionary<string, ModSelection>(_selection, StringComparer.Ordinal);
                    next.Remove(id);
                    SaveSelections(next);
                }
            }
            catch
            {
                if (!Directory.Exists(destination))
                    Directory.Move(backup, destination);
                throw;
            }

            // Publish completion before removing the backup so an interrupted cleanup cannot repeat the change.
            string completed = Path.Combine(ChangesRoot, ".completed-" + Guid.NewGuid().ToString("N"));
            Directory.Move(work, completed);
            try { Directory.Delete(completed, recursive: true); }
            catch (Exception ex) { _log.LogWarning(ex); }
            _changeErrors.Remove(id);
            return true;
        }
        catch (Exception ex)
        {
            _changeErrors[id] = $"Could not apply the package change for {id}. See the BepInEx log.";
            _log.LogError(ex);
            return false;
        }
    }

    private static void ValidateReplacement(string directory, string id, string previousVersion)
    {
        RejectLink(directory);
        var replacement = ReadManifest(directory);
        if (replacement.Id != id || !ModRepository.IsNewer(replacement.Version, previousVersion))
            throw new InvalidDataException("The staged package is not a newer version of the installed mod.");
    }

    private static void RejectLink(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Package changes cannot use linked directories: {directory}");
    }
}
