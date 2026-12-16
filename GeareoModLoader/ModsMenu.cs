using System.Diagnostics;
using BepInEx;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Object = UnityEngine.Object;

namespace GeareoModLoader;

internal sealed partial class ModsMenu
{
    private enum Tab { Installed, Repository, Issues }

    private const int PageSize = 4;
    private static readonly Vector2 Center = new(.5f, .5f);
    private static readonly Vector2 Top = new(.5f, 1);
    private static readonly Vector2 Bottom = new(.5f, 0);
    private readonly ModLibrary _library;
    private readonly RectTransform _root;
    private readonly TMP_FontAsset? _font;
    private readonly Dictionary<string, Sprite> _art = new(StringComparer.Ordinal);
    private readonly List<Texture2D> _textures = new();
    private readonly Dictionary<string, Task<byte[]>> _covers = new();
    private readonly HashSet<string> _pendingCovers = new();
    private RectTransform? _overlay;
    private RectTransform? _panel;
    private RectTransform? _results;
    private Button? _refreshButton;
    private string _installedSearch = "";
    private string _repositorySearch = "";
    private RectTransform? _prompt;
    private Tab _tab;
    private int _page;
    private string? _message;
    private RepositoryMod[]? _catalog;
    private Task<RepositoryMod[]>? _catalogRequest;
    private Task? _packageRequest;
    private RepositoryMod? _downloading;
    private ModPackage? _replacing;
    private Task<LoaderRelease?>? _updateCheck;
    private LoaderRelease? _release;
    private Task<string>? _installerDownload;
    private bool _dismissedUpdate;

    internal ModsMenu(ModLibrary library)
    {
        _library = library;
        _font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>()
            .FirstOrDefault(font => font.name == "Figtree-VariableFont_wght SDF");
        foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
        {
            if (sprite.name.StartsWith("grp_ui_icon_", StringComparison.Ordinal) ||
                sprite.name is "grp_ui_rect_quat_fill" or "grp_ui_rect_quat_outline_4" or "grp_ui_circle_fill")
                _art.TryAdd(sprite.name, sprite);
        }
        _root = Rect("Geareo Mods", null);
        try
        {
            var canvas = _root.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1200;
            var scaler = _root.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1400, 800);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _root.gameObject.AddComponent<GraphicRaycaster>();
            Button(_root, "Mods", new Vector2(1, 1), -89, -43, 126, 46, Control, Open, 22, "gears");
            _updateCheck = ModRepository.CheckForUpdate();
        }
        catch
        {
            Destroy();
            throw;
        }
    }

    internal void SetVisible(bool visible)
    {
        if (_root.gameObject.activeSelf == visible)
            return;
        if (!visible)
        {
            Close();
            ClosePrompt();
        }
        _root.gameObject.SetActive(visible);
    }
    internal void Destroy()
    {
        Close();
        Object.Destroy(_root.gameObject);
    }

    internal void Tick()
    {
        bool redraw = false;
        if (_catalogRequest is { IsCompleted: true } catalog)
        {
            _catalogRequest = null;
            if (catalog.IsCompletedSuccessfully)
            {
                _catalog = catalog.Result;
                _covers.Clear();
            }
            else
                Report(catalog, "Could not load the mod repository.");
            redraw = true;
        }
        if (_packageRequest is { IsCompleted: true } downloadPackage)
        {
            _packageRequest = null;
            var mod = _downloading!;
            if (!downloadPackage.IsCompletedSuccessfully)
                Report(downloadPackage, _replacing is null ? $"Could not install {mod.Name}." : $"Could not update {mod.Name}.");
            else if (_replacing is null)
            {
                _library.Refresh();
                _message = $"Installed {mod.Name}. Enable it under Installed.";
            }
            else
                FinishChange(_replacing, mod);
            _downloading = null;
            _replacing = null;
            redraw = true;
        }
        if (_updateCheck is { IsCompleted: true } check)
        {
            _updateCheck = null;
            if (check.IsCompletedSuccessfully)
                _release = check.Result;
            else if (check.Exception is not null)
                Plugin.Logger.LogWarning(check.Exception.GetBaseException());
            redraw = true;
        }
        if (_installerDownload is { IsCompleted: true } download)
        {
            _installerDownload = null;
            if (!download.IsCompletedSuccessfully)
            {
                Report(download, "Could not download the update.");
                ShowUpdate(_message);
            }
            else
            {
                try
                {
                    using var game = Process.GetCurrentProcess();
                    string gameRoot = Path.TrimEndingDirectorySeparator(Paths.GameRootPath);
                    using var installer = ModRepository.StartInstaller(download.Result, gameRoot, game.Id);
                    _dismissedUpdate = true;
                    ClosePrompt();
                    Application.Quit();
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogError(ex);
                    ShowUpdate("Could not start the installer.");
                }
            }
        }
        if (_release is not null && !_dismissedUpdate && _prompt is null)
            ShowUpdate();
        if (_overlay is not null && (redraw || _pendingCovers.Any(id => _covers[id].IsCompleted)))
            Render();
    }

    private void Open()
    {
        if (_overlay is not null)
            return;
        _library.Refresh();
        _tab = Tab.Installed;
        _page = 0;
        _message = null;
        _catalogRequest ??= ModRepository.LoadCatalog();
        _overlay = Backdrop("Mods backdrop");
        BuildPanel();
        _prompt?.SetAsLastSibling();
    }

    private void Close()
    {
        ClearPanel();
        Remove(_overlay);
        _overlay = null;
    }
    private void BuildPanel()
    {
        ClearPanel();
        _panel = Place("Mods panel", _overlay!, Center, 0, 0, 950, 650);
        Frame(_panel, Surface, Brass);
        Icon(_panel, "gears", Top, -414, -36, 31, Cream);
        Label(_panel, "Mods", Top, -284, -36, 214, 45, 34, bold: true);
        Button(_panel, "Close", Top, 395, -36, 92, 40, Control, Close, icon: "close");
        Button(_panel, "Installed", Top, -376, -91, 126, 37,
            _tab == Tab.Installed ? Accent : Control, () => SwitchTab(Tab.Installed), icon: "box");
        Button(_panel, "Mod repo", Top, -244, -91, 126, 37,
            _tab == Tab.Repository ? Accent : Control, () => SwitchTab(Tab.Repository), icon: "network");
        if (_tab != Tab.Repository)
            Button(_panel, "Open folder", Top, 257, -91, 128, 37, Control, OpenFolder, icon: "folder");
        _refreshButton = Button(_panel, "Refresh", Top, 386, -91, 110, 37, Control, Refresh, icon: "rotate");

        if (_tab != Tab.Issues)
        {
            bool installed = _tab == Tab.Installed;
            SearchBox(_panel, installed ? "Search installed mods" : "Search Mod repo",
                installed ? _installedSearch : _repositorySearch, query =>
                {
                    if (installed)
                        _installedSearch = query;
                    else
                        _repositorySearch = query;
                    _page = 0;
                    Render();
                });
        }

        Render();
    }

    private void Render()
    {
        if (_panel is null)
            return;
        ClearResults();
        _results = Rect("Search results", _panel);
        _results.anchorMin = Vector2.zero;
        _results.anchorMax = Vector2.one;
        _results.offsetMin = _results.offsetMax = Vector2.zero;
        _refreshButton!.interactable = _catalogRequest is null && _packageRequest is null;
        if (_library.Problems.Count > 0 || _tab == Tab.Issues)
            Button(_results, $"Issues ({_library.Problems.Count})", Top, -112, -91, 126, 37,
                _tab == Tab.Issues ? Accent : Control, () => SwitchTab(Tab.Issues), icon: "question_mark");

        string query = (_tab == Tab.Repository ? _repositorySearch : _installedSearch).Trim();
        var packages = _tab == Tab.Installed
            ? _library.OrderedPackages().Where(package => MatchesSearch(query, package.Manifest.Id,
                package.Manifest.Name, package.Manifest.Creator, package.Manifest.Description)).ToArray()
            : Array.Empty<ModPackage>();
        var repository = _tab == Tab.Repository && _catalog is not null
            ? _catalog.Where(mod => MatchesSearch(query, mod.Id, mod.Name, mod.Creator, mod.Description)).ToArray()
            : Array.Empty<RepositoryMod>();
        int count = _tab switch
        {
            Tab.Repository => repository.Length,
            Tab.Issues => _library.Problems.Count,
            _ => packages.Length
        };
        int pages = Math.Max(1, (count + PageSize - 1) / PageSize);
        _page = Math.Clamp(_page, 0, pages - 1);

        string? status = _message ?? _library.SettingsError ??
            (_library.RestartRequired ? "Restart Geareo to apply mod changes." : null);
        if (status is not null)
            Label(_results, status, Top, 0, -127, 878, 26, 16, Notice);

        int rows = Math.Min(PageSize, count - _page * PageSize);
        for (int i = 0; i < rows; i++)
        {
            int index = _page * PageSize + i;
            var row = Place("Mod card", _results, Top, 0, -198 - 104 * i, 878, 94);
            Frame(row, Card, CardBorder);
            switch (_tab)
            {
                case Tab.Repository:
                    RenderRepositoryMod(row, repository[index]);
                    break;
                case Tab.Issues:
                    Label(row, _library.Problems[index], Center, 0, 0, 830, 72, 17, Notice);
                    break;
                default:
                    RenderPackage(row, packages[index]);
                    break;
            }
        }
        if (count == 0)
        {
            string empty = _tab switch
            {
                Tab.Repository when _catalogRequest is not null => "Loading mods...",
                Tab.Repository when _catalog is null => "",
                Tab.Installed or Tab.Repository when query.Length > 0 => "No matching mods.",
                Tab.Repository => "No mods in the repository.",
                Tab.Installed => "No mods installed.",
                _ => ""
            };
            Label(_results, empty, Top, 0, -200, 878, 50, 19, Muted, TextAnchor.MiddleCenter);
        }

        if (_release is not null)
            Button(_results, $"Update {_release.Tag}", Bottom, -358, 34, 160, 34, Accent, () => ShowUpdate(), icon: "arrow_up");
        if (pages <= 1)
            return;
        Button(_results, "Previous", Bottom, 195, 34, 107, 34, Control,
            () => { _page--; Render(); }, icon: "arrow_left").interactable = _page > 0;
        Label(_results, $"{_page + 1} / {pages}", Bottom, 291, 34, 66, 30, 16, Muted, TextAnchor.MiddleCenter);
        Button(_results, "Next", Bottom, 371, 34, 92, 34, Control,
            () => { _page++; Render(); }, icon: "arrow_right").interactable = _page < pages - 1;
    }

    private static bool MatchesSearch(string query, string id, string name, string? creator, string? description) =>
        query.Length == 0 || id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        creator?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
        description?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

    private void RenderPackage(RectTransform row, ModPackage package)
    {
        var manifest = package.Manifest;
        var selection = _library.Selection(package);
        int priority = _library.EffectivePriority(package);
        byte[]? cover = null;
        try
        {
            var file = new FileInfo(Path.Combine(package.Directory, "cover.png"));
            if (file.Exists && file.Length <= ModRepository.CoverLimit)
                cover = File.ReadAllBytes(file.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Plugin.Logger.LogWarning(ex);
        }
        CardDetails(row, manifest.Name, manifest.Creator, manifest.Version, manifest.Description, cover);
        bool pending = _library.IsPending(package);
        bool changing = _replacing?.Manifest.Id == manifest.Id;
        bool editable = !pending && !changing;
        var update = _catalog?.FirstOrDefault(mod => mod.Id == manifest.Id && ModRepository.IsNewer(mod.Version, manifest.Version));
        string status = pending ? "Change pending restart" : changing ? "Downloading update..." :
            update is not null ? $"{_library.Status(package)} · v{update.Version} available" : _library.Status(package);
        Label(row, status, Center, 269, 31, 316, 20, 15, pending ? Notice : Muted);

        EnableToggle(row, selection.Enabled, enabled => Save(package, enabled, selection.Priority))
            .interactable = editable;
        if (update is not null && !pending)
            Button(row, "Update", Center, 283, 5, 121, 30, Accent,
                () => ConfirmDownload(update, package), 15, "arrow_up").interactable = _packageRequest is null;
        DeleteButton(row, package, 409, 5).interactable = editable;

        Label(row, $"Priority {priority}", Center, 157, -27, 90, 22, 14, Muted);
        Button(row, "Lower", Center, 229, -27, 51, 24, Control,
            () => Save(package, selection.Enabled, priority - 1), 13).interactable = editable && priority > ModLibrary.MinPriority;
        Button(row, "Raise", Center, 285, -27, 51, 24, Control,
            () => Save(package, selection.Enabled, priority + 1), 13).interactable = editable && priority < ModLibrary.MaxPriority;
        Button(row, "Reset", Center, 341, -27, 51, 24, Control,
            () => Save(package, selection.Enabled, null), 13).interactable = editable && selection.Priority.HasValue;
    }

    private void RenderRepositoryMod(RectTransform row, RepositoryMod mod)
    {
        byte[]? cover = null;
        if (mod.Cover is not null)
        {
            if (!_covers.TryGetValue(mod.Id, out var request))
                _covers[mod.Id] = request = ModRepository.LoadCover(mod);
            if (request.IsCompletedSuccessfully)
                cover = request.Result;
            else if (!request.IsCompleted)
                _pendingCovers.Add(mod.Id);
            else
                _ = request.Exception;
        }
        CardDetails(row, mod.Name, mod.Creator, mod.Version, mod.Description, cover);
        var installed = _library.Packages.FirstOrDefault(package => package.Manifest.Id == mod.Id);
        bool occupied = installed is not null || Directory.Exists(Path.Combine(_library.Root, mod.Id));
        bool canUpdate = installed is not null && ModRepository.IsNewer(mod.Version, installed.Manifest.Version);
        bool pending = installed is not null && _library.IsPending(installed);
        bool available = !pending && (canUpdate || !occupied) && _packageRequest is null;
        bool downloading = _downloading?.Id == mod.Id;
        if (pending || downloading || (occupied && !canUpdate))
        {
            string caption = pending ? "Restart pending" : downloading ? "Downloading..." : "Installed";
            var badge = Place(caption, row, Center, 331, 0, 112, 36);
            Frame(badge, Control, CardBorder).raycastTarget = false;
            Label(badge, caption, Center, 0, 0, 108, 36, 15, Muted, TextAnchor.MiddleCenter);
        }
        else
            Button(row, canUpdate ? "Update" : "Install", Center, 331, 0, 112, 36, Accent,
                () => ConfirmDownload(mod, installed), icon: canUpdate ? null : "add").interactable = available;

        if (installed is not null)
            DeleteButton(row, installed, 409, 0).interactable = !pending && !downloading;
    }

    private void CardDetails(RectTransform row, string name, string? creator, string version,
        string? description, byte[]? cover)
    {
        var image = Place("Cover", row, Center, -366, 0, 122, 74);
        Frame(image, Control, CardBorder);
        Icon(image, "box", Center, 0, 0, 36, Brass);
        if (cover is not null)
        {
            var texture = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(texture, cover, true) && texture.width > 0 && texture.height > 0)
            {
                _textures.Add(texture);
                var rect = Place("Cover art", image, Center, 0, 0,
                    Math.Min(122, 74f * texture.width / texture.height),
                    Math.Min(74, 122f * texture.height / texture.width));
                var raw = rect.gameObject.AddComponent<RawImage>();
                raw.texture = texture;
                raw.raycastTarget = false;
            }
            else
                Object.Destroy(texture);
        }

        Label(row, name, Center, -110, 23, 366, 25, 20, bold: true);
        if (!string.IsNullOrWhiteSpace(creator))
            Label(row, $"By {creator}", Center, -182, 1, 222, 19, 14, Muted);
        Label(row, $"v{version}", Center, 9, 1, 120, 19, 14, Muted);
        if (!string.IsNullOrWhiteSpace(description))
            Label(row, description, Center, -100, -25, 386, 35, 13, Muted);
    }

    private void SwitchTab(Tab tab)
    {
        if (_tab == tab)
            return;
        _tab = tab;
        _page = 0;
        _message = null;
        if (tab == Tab.Repository && _catalog is null)
            _catalogRequest ??= ModRepository.LoadCatalog();
        BuildPanel();
    }

    private void Refresh()
    {
        _message = null;
        _library.Refresh();
        _catalogRequest ??= ModRepository.LoadCatalog();
        Render();
    }

    private void ConfirmDownload(RepositoryMod mod, ModPackage? installed)
    {
        bool update = installed is not null;
        string action = update ? "Update" : "Install";
        string message = update
            ? $"Replace v{installed!.Manifest.Version} with v{mod.Version} from the Mod repo?"
            : $"This mod by {mod.Creator} runs code when enabled.";
        if (installed is not null && _library.NeedsRestart(installed))
            message += " The update applies on restart.";
        Prompt($"{action} {mod.Name}?", message, action, () =>
        {
            ClosePrompt();
            _downloading = mod;
            _replacing = installed;
            _packageRequest = installed is null ? ModRepository.Install(mod, _library.Root) : _library.QueueChange(installed, mod);
            _message = null;
            Render();
        }, "Cancel", ClosePrompt, icon: update ? "arrow_up" : "add");
    }

    private void ConfirmDelete(ModPackage package)
    {
        string message = "Remove this mod package? Mod data stored separately will be kept.";
        if (_library.NeedsRestart(package))
            message += " The mod will uninstall on restart.";
        Prompt($"Delete {package.Manifest.Name}?", message, "Delete", async () =>
        {
            ClosePrompt();
            try
            {
                await _library.QueueChange(package, null);
                FinishChange(package, null);
            }
            catch (Exception ex)
            {
                _message = $"Could not delete {package.Manifest.Name}.";
                Plugin.Logger.LogWarning(ex);
            }
            Render();
        }, "Cancel", ClosePrompt, icon: "trash", danger: true);
    }

    private void FinishChange(ModPackage package, RepositoryMod? update)
    {
        string name = package.Manifest.Name;
        if (_library.NeedsRestart(package))
            _message = update is null ? $"{name} will uninstall on restart." : $"{name} will update to v{update.Version} on restart.";
        else if (_library.ApplyChange(package.Manifest.Id))
            _message = update is null ? $"Uninstalled {name}." : $"Updated {name} to v{update.Version}.";
        else
            _message = $"Could not apply the change for {name}. See Issues.";
        _library.Refresh();
    }

    private void ShowUpdate(string? message = null)
    {
        bool downloading = _installerDownload is not null;
        Prompt($"Mod Loader {_release!.Tag} is available",
            message ?? (downloading ? "Downloading the Windows installer..." : "Install the update and close Geareo?"),
            "Update", () =>
            {
                _installerDownload = ModRepository.DownloadInstaller(_release!);
                ShowUpdate();
            }, "Later", () => { _dismissedUpdate = true; ClosePrompt(); }, !downloading, "arrow_up");
    }

    private void Prompt(string title, string message, string action, Action confirm,
        string cancel, Action dismiss, bool interactive = true, string? icon = null, bool danger = false)
    {
        ClosePrompt();
        _prompt = Backdrop(title);
        var panel = Place("Confirmation", _prompt, Center, 0, 0, 610, 235);
        Frame(panel, Surface, Brass);
        Label(panel, title, Top, 0, -54, 538, 60, 25, bold: true);
        Label(panel, message, Top, 0, -113, 538, 48, 17, Muted);
        Button(panel, cancel, Bottom, 109, 49, 118, 40, Control, dismiss).interactable = interactive;
        Button(panel, action, Bottom, 239, 49, 118, 40, danger ? Danger : Accent, confirm, icon: icon).interactable = interactive;
    }

    private void ClosePrompt()
    {
        Remove(_prompt);
        _prompt = null;
    }

    private RectTransform Backdrop(string name)
    {
        var backdrop = Rect(name, _root);
        backdrop.anchorMin = Vector2.zero;
        backdrop.anchorMax = Vector2.one;
        backdrop.offsetMin = backdrop.offsetMax = Vector2.zero;
        Fill(backdrop, new Color32(20, 15, 11, 199));
        return backdrop;
    }

    private void ClearPanel()
    {
        ClearResults();
        Remove(_panel);
        _panel = null;
        _refreshButton = null;
    }

    private void ClearResults()
    {
        Remove(_results);
        _results = null;
        _pendingCovers.Clear();
        foreach (var texture in _textures)
            Object.Destroy(texture);
        _textures.Clear();
    }

    private static void Remove(RectTransform? rect)
    {
        if (rect is null)
            return;
        rect.gameObject.SetActive(false);
        Object.Destroy(rect.gameObject);
    }

    private void Save(ModPackage package, bool enabled, int? priority)
    {
        try
        {
            _library.SetSelection(package, enabled, priority);
            _message = null;
        }
        catch (Exception ex)
        {
            _message = "Could not save your changes.";
            Plugin.Logger.LogError(ex);
        }
        Render();
    }

    private void OpenFolder()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(_library.Root) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _message = "Could not open the Mods folder.";
            Plugin.Logger.LogError(ex);
            Render();
        }
    }

    private void Report(Task task, string message)
    {
        _message = message;
        if (task.Exception is not null)
            Plugin.Logger.LogWarning(task.Exception.GetBaseException());
    }

    private static RectTransform Rect(string name, RectTransform? parent)
    {
        var go = new GameObject(name, new[] { Il2CppType.Of<RectTransform>() });
        var rect = go.transform.Cast<RectTransform>();
        if (parent is not null)
            rect.SetParent(parent, false);
        return rect;
    }

    private static RectTransform Place(string name, RectTransform parent, Vector2 anchor,
        float x, float y, float width, float height)
    {
        var rect = Rect(name, parent);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, y);
        return rect;
    }

    private static Image Fill(RectTransform rect, Color color)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        return image;
    }

}
