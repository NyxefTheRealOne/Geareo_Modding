using System.Diagnostics;
using BepInEx;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GeareoModLoader;

internal sealed class ModsMenu
{
    private enum Tab { Installed, Repository, Issues }

    private const int PageSize = 4;
    private static readonly Color Surface = new Color32(19, 26, 34, 255);
    private static readonly Color Card = new Color32(30, 40, 50, 255);
    private static readonly Color Control = new Color32(48, 62, 76, 255);
    private static readonly Color Accent = new Color32(26, 115, 93, 255);
    private static readonly Color Muted = new Color32(175, 192, 205, 255);
    private static readonly Color Notice = new Color32(255, 207, 123, 255);
    private static readonly Vector2 Center = new(.5f, .5f);
    private static readonly Vector2 Top = new(.5f, 1);
    private static readonly Vector2 Bottom = new(.5f, 0);

    private readonly ModLibrary _library;
    private readonly RectTransform _root;
    private readonly Font _font;
    private readonly List<Texture2D> _textures = new();
    private readonly Dictionary<string, Task<byte[]>> _covers = new();
    private readonly HashSet<string> _pendingCovers = new();
    private RectTransform? _overlay;
    private RectTransform? _panel;
    private RectTransform? _prompt;
    private Tab _tab;
    private int _page;
    private string? _message;
    private RepositoryMod[]? _catalog;
    private Task<RepositoryMod[]>? _catalogRequest;
    private Task? _installation;
    private RepositoryMod? _installing;
    private Task<LoaderRelease?>? _updateCheck;
    private LoaderRelease? _release;
    private Task<string>? _installerDownload;
    private bool _dismissedUpdate;

    internal ModsMenu(ModLibrary library)
    {
        _library = library;
        _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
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
            Button(_root, "Mods", new Vector2(1, 1), -89, -43, 126, 46, Control, Open, 22);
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
        if (_installation is { IsCompleted: true } installation)
        {
            _installation = null;
            if (installation.IsCompletedSuccessfully)
            {
                _library.Refresh();
                _message = $"Installed {_installing!.Name}. Enable it under Installed.";
            }
            else
                Report(installation, $"Could not install {_installing!.Name}.");
            _installing = null;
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
                    using var installer = Process.Start(new ProcessStartInfo(download.Result,
                        $"\"{gameRoot}\" {game.Id}") { UseShellExecute = true })
                        ?? throw new InvalidOperationException("The installer did not start.");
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
        _overlay = Backdrop("Mods backdrop");
        Render();
        _prompt?.SetAsLastSibling();
    }

    private void Close()
    {
        ClearPanel();
        Remove(_overlay);
        _overlay = null;
    }

    private void Render()
    {
        ClearPanel();
        var packages = _library.OrderedPackages().ToArray();
        int count = _tab switch
        {
            Tab.Repository => _catalog?.Length ?? 0,
            Tab.Issues => _library.Problems.Count,
            _ => packages.Length
        };
        int pages = Math.Max(1, (count + PageSize - 1) / PageSize);
        _page = Math.Clamp(_page, 0, pages - 1);
        _panel = Place("Mods panel", _overlay!, Center, 0, 0, 950, 650);
        Fill(_panel, Surface);
        Label(_panel, "Mods", Top, -330, -36, 210, 45, 34).fontStyle = FontStyle.Bold;
        Button(_panel, "Close", Top, 395, -36, 92, 40, Control, Close);
        Button(_panel, "Installed", Top, -376, -91, 126, 37,
            _tab == Tab.Installed ? Accent : Control, () => SwitchTab(Tab.Installed));
        Button(_panel, "Mod repo", Top, -244, -91, 126, 37,
            _tab == Tab.Repository ? Accent : Control, () => SwitchTab(Tab.Repository));
        if (_library.Problems.Count > 0 || _tab == Tab.Issues)
            Button(_panel, $"Issues ({_library.Problems.Count})", Top, -112, -91, 126, 37,
                _tab == Tab.Issues ? Accent : Control, () => SwitchTab(Tab.Issues));
        if (_tab != Tab.Repository)
            Button(_panel, "Open folder", Top, 275, -91, 125, 37, Control, OpenFolder);
        Button(_panel, "Refresh", Top, 395, -91, 92, 37, Control, Refresh)
            .interactable = _catalogRequest is null && _installation is null;

        string? status = _message ?? _library.SettingsError ??
            (_library.RestartRequired ? "Restart Geareo to apply mod changes." : null);
        if (status is not null)
            Label(_panel, status, Top, 0, -127, 878, 26, 16, Notice);

        int rows = Math.Min(PageSize, count - _page * PageSize);
        for (int i = 0; i < rows; i++)
        {
            int index = _page * PageSize + i;
            var row = Place("Mod card", _panel, Top, 0, -198 - 104 * i, 878, 94);
            Fill(row, Card);
            switch (_tab)
            {
                case Tab.Repository:
                    RenderRepositoryMod(row, _catalog![index]);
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
                Tab.Repository when _catalog is not null => "No mods in the repository.",
                Tab.Installed => "No mods installed.",
                _ => ""
            };
            Label(_panel, empty, Top, 0, -200, 878, 50, 19, Muted, TextAnchor.MiddleCenter);
        }

        if (_release is not null)
            Button(_panel, $"Update {_release.Tag}", Bottom, -358, 34, 160, 34, Accent, () => ShowUpdate());
        if (pages <= 1)
            return;
        Button(_panel, "Previous", Bottom, 206, 34, 92, 34, Control,
            () => { _page--; Render(); }).interactable = _page > 0;
        Label(_panel, $"{_page + 1} / {pages}", Bottom, 291, 34, 66, 30, 16, Muted, TextAnchor.MiddleCenter);
        Button(_panel, "Next", Bottom, 371, 34, 92, 34, Control,
            () => { _page++; Render(); }).interactable = _page < pages - 1;
    }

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
        catch (IOException ex)
        {
            Plugin.Logger.LogWarning(ex);
        }
        CardDetails(row, manifest.Name, manifest.Creator, manifest.Version, manifest.Description, cover);
        Label(row, _library.Status(package), Center, 174, 18, 253, 26, 14, Muted);
        Button(row, selection.Enabled ? "Enabled" : "Disabled", Center, 367, 19, 108, 36,
            selection.Enabled ? Accent : Control, () => Save(package, !selection.Enabled, selection.Priority));
        Label(row, $"Priority {priority}", Center, 216, -21, 100, 26, 14, Muted);
        Button(row, "Lower", Center, 280, -21, 54, 27, Control,
            () => Save(package, selection.Enabled, priority - 1), 13).interactable = priority > ModLibrary.MinPriority;
        Button(row, "Raise", Center, 339, -21, 54, 27, Control,
            () => Save(package, selection.Enabled, priority + 1), 13).interactable = priority < ModLibrary.MaxPriority;
        Button(row, "Reset", Center, 398, -21, 54, 27, Control,
            () => Save(package, selection.Enabled, null), 13).interactable = selection.Priority.HasValue;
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
        bool installed = _library.Packages.Any(package => package.Manifest.Id == mod.Id) ||
            Directory.Exists(Path.Combine(_library.Root, mod.Id));
        string caption = installed ? "Installed" : _installing == mod ? "Downloading..." : "Install";
        Button(row, caption, Center, 355, 0, 132, 38, installed ? Control : Accent,
            () => ConfirmInstall(mod)).interactable = !installed && _installation is null;
    }

    private void CardDetails(RectTransform row, string name, string? creator, string version,
        string? description, byte[]? cover)
    {
        var image = Place("Cover", row, Center, -366, 0, 122, 74);
        Fill(image, Control);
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
        else
            Label(image, name[..1].ToUpperInvariant(), Center, 0, 0, 122, 74, 30, Muted, TextAnchor.MiddleCenter);

        Label(row, name, Center, -110, 23, 366, 25, 20).fontStyle = FontStyle.Bold;
        if (!string.IsNullOrWhiteSpace(creator))
            Label(row, $"By {creator}", Center, -175, 1, 236, 19, 14, Muted);
        Label(row, $"v{version}", Center, 9, 1, 120, 19, 14, Muted);
        if (!string.IsNullOrWhiteSpace(description))
            Label(row, description, Center, -100, -23, 386, 29, 13, Muted);
    }

    private void SwitchTab(Tab tab)
    {
        _tab = tab;
        _page = 0;
        _message = null;
        if (tab == Tab.Repository && _catalog is null)
            _catalogRequest ??= ModRepository.LoadCatalog();
        Render();
    }

    private void Refresh()
    {
        _message = null;
        _library.Refresh();
        if (_tab == Tab.Repository)
            _catalogRequest ??= ModRepository.LoadCatalog();
        Render();
    }

    private void ConfirmInstall(RepositoryMod mod)
    {
        Prompt($"Install {mod.Name}?", $"This mod by {mod.Creator} runs code when enabled.", "Install", () =>
        {
            ClosePrompt();
            _installing = mod;
            _installation = ModRepository.Install(mod, _library.Root);
            _message = null;
            Render();
        }, "Cancel", ClosePrompt);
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
            }, "Later", () => { _dismissedUpdate = true; ClosePrompt(); }, !downloading);
    }

    private void Prompt(string title, string message, string action, Action confirm,
        string cancel, Action dismiss, bool interactive = true)
    {
        ClosePrompt();
        _prompt = Backdrop(title);
        var panel = Place("Confirmation", _prompt, Center, 0, 0, 610, 235);
        Fill(panel, Surface);
        Label(panel, title, Top, 0, -54, 538, 60, 25).fontStyle = FontStyle.Bold;
        Label(panel, message, Top, 0, -113, 538, 48, 17, Muted);
        Button(panel, cancel, Bottom, 109, 49, 118, 40, Control, dismiss).interactable = interactive;
        Button(panel, action, Bottom, 239, 49, 118, 40, Accent, confirm).interactable = interactive;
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
        Fill(backdrop, new Color32(5, 9, 14, 215));
        return backdrop;
    }

    private void ClearPanel()
    {
        Remove(_panel);
        _panel = null;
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

    private Button Button(RectTransform parent, string title, Vector2 anchor,
        float x, float y, float width, float height, Color background, Action action, int fontSize = 16)
    {
        var rect = Place(title, parent, anchor, x, y, width, height);
        var image = Fill(rect, background);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);
        Label(rect, title, new Vector2(.5f, .5f), 0, 0, width - 6, height, fontSize,
            alignment: TextAnchor.MiddleCenter);
        return button;
    }

    private Text Label(RectTransform parent, string value, Vector2 anchor, float x, float y,
        float width, float height, int fontSize, Color? color = null, TextAnchor alignment = TextAnchor.MiddleLeft)
    {
        var rect = Place("Label", parent, anchor, x, y, width, height);
        var text = rect.gameObject.AddComponent<Text>();
        text.font = _font;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = color ?? Color.white;
        text.raycastTarget = false;
        text.supportRichText = false;
        text.text = value;
        return text;
    }
}
