using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GeareoModLoader;

internal sealed partial class ModsMenu
{
    private static readonly Color Surface = new Color(.05f, .05f, .05f, .96f);
    private static readonly Color Card = new Color32(30, 26, 22, 248);
    private static readonly Color CardBorder = new Color32(112, 90, 67, 255);
    private static readonly Color Control = new Color(0, 0, 0, .494f);
    private static readonly Color Accent = new Color32(93, 66, 37, 255);
    private static readonly Color Danger = new Color32(79, 40, 35, 255);
    private static readonly Color Brass = new Color(.886f, .753f, .604f, 1f);
    private static readonly Color Cream = new Color(1f, .937f, .85f, 1f);
    private static readonly Color Muted = new Color32(203, 185, 163, 255);
    private static readonly Color Notice = new Color32(255, 207, 123, 255);

    private Image Frame(RectTransform rect, Color face, Color edge)
    {
        var image = Fill(rect, face);
        if (_art.TryGetValue("grp_ui_rect_quat_fill", out var fill))
        {
            image.sprite = fill;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 2.25f;
        }
        if (_art.TryGetValue("grp_ui_rect_quat_outline_4", out var outline))
        {
            var border = Rect("Border", rect);
            border.anchorMin = Vector2.zero;
            border.anchorMax = Vector2.one;
            border.offsetMin = border.offsetMax = Vector2.zero;
            var trim = Fill(border, edge);
            trim.sprite = outline;
            trim.type = Image.Type.Sliced;
            trim.pixelsPerUnitMultiplier = 2.25f;
            trim.raycastTarget = false;
        }
        return image;
    }

    private bool Icon(RectTransform parent, string name, Vector2 anchor, float x, float y, float size, Color color)
    {
        if (!_art.TryGetValue("grp_ui_icon_" + name, out var sprite))
            return false;
        var icon = Fill(Place("Icon", parent, anchor, x, y, size, size), color);
        icon.sprite = sprite;
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        return true;
    }

    private Button Button(RectTransform parent, string title, Vector2 anchor,
        float x, float y, float width, float height, Color background, Action action,
        int fontSize = 16, string? icon = null)
    {
        var rect = Place(title, parent, anchor, x, y, width, height);
        var image = Frame(rect, background, background == Danger ? new Color32(222, 155, 139, 255) : Brass);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.highlightedColor = new Color(1f, .93f, .82f, 1f);
        colors.pressedColor = new Color(.77f, .65f, .53f, 1f);
        colors.disabledColor = new Color(.7f, .66f, .61f, .7f);
        button.colors = colors;
        button.onClick.AddListener(action);

        float iconSize = Math.Min(22, height - 12);
        bool hasIcon = icon is not null && Icon(rect, icon, new Vector2(0, .5f), 9 + iconSize / 2, 0, iconSize, Cream);
        float inset = hasIcon ? iconSize + 13 : 4;
        Label(rect, title, Center, (inset - 5) / 2, 0, width - inset - 5, height, fontSize,
            alignment: TextAnchor.MiddleCenter);
        return button;
    }

    private Toggle EnableToggle(RectTransform row, bool enabled, Action<bool> onChanged)
    {
        string title = enabled ? "Enabled" : "Disabled";
        var rect = Place(title, row, Center, 169, 5, 113, 30);
        var track = Place("Switch track", rect, Center, -34, 0, 40, 22);
        var fill = Frame(track, enabled ? Accent : Control, enabled ? Brass : CardBorder);
        Fill(rect, Color.clear);

        var thumb = Fill(Place("Switch thumb", track, Center, enabled ? 9 : -9, 0, 15, 15),
            enabled ? Cream : Muted);
        if (_art.TryGetValue("grp_ui_circle_fill", out var circle))
            thumb.sprite = circle;
        thumb.raycastTarget = false;
        Label(rect, title, Center, 22, 0, 69, 30, 15, enabled ? Cream : Muted);

        var toggle = rect.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = fill;
        toggle.SetIsOnWithoutNotify(enabled);
        toggle.onValueChanged.AddListener(onChanged);
        return toggle;
    }

    private Button DeleteButton(RectTransform row, ModPackage package, float x, float y)
    {
        var rect = Place($"Delete {package.Manifest.Name}", row, Center, x, y, 34, 30);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = Frame(rect, Danger, CardBorder);
        if (!Icon(rect, "trash", Center, 0, 0, 17, Cream))
            Label(rect, "Del", Center, 0, 0, 34, 30, 13, alignment: TextAnchor.MiddleCenter);
        button.onClick.AddListener((Action)(() => ConfirmDelete(package)));
        return button;
    }

    private void SearchBox(RectTransform parent, string placeholder, string value, Action<string> onChanged)
    {
        var rect = Place(placeholder, parent, Top, 65, -91, 214, 37);
        var background = Frame(rect, Control, Brass);
        var viewport = Place("Text viewport", rect, Center, 0, 0, 190, 33);
        viewport.gameObject.AddComponent<RectMask2D>();

        var text = Place("Query", viewport, Center, 0, 0, 190, 33).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = _font ?? TMP_Settings.defaultFontAsset;
        text.fontSize = 16;
        text.color = Cream;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        text.richText = false;

        var hint = Place("Placeholder", viewport, Center, 0, 0, 190, 33).gameObject.AddComponent<TextMeshProUGUI>();
        hint.font = text.font;
        hint.fontSize = 16;
        hint.color = Muted;
        hint.alignment = text.alignment;
        hint.raycastTarget = false;
        hint.text = placeholder;

        var input = rect.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = background;
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = hint;
        input.richText = false;
        input.customCaretColor = true;
        input.caretColor = Cream;
        input.selectionColor = new Color(.56f, .40f, .25f, .9f);
        input.characterLimit = 120;
        input.SetTextWithoutNotify(value);
        input.onValueChanged.AddListener(onChanged);
    }

    private void Label(RectTransform parent, string value, Vector2 anchor, float x, float y,
        float width, float height, int fontSize, Color? color = null,
        TextAnchor alignment = TextAnchor.MiddleLeft, bool bold = false)
    {
        var rect = Place("Label", parent, anchor, x, y, width, height);
        if (_font is null)
        {
            var fallback = rect.gameObject.AddComponent<Text>();
            fallback.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            fallback.fontSize = fontSize;
            fallback.alignment = alignment;
            fallback.color = color ?? Cream;
            fallback.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            fallback.raycastTarget = false;
            fallback.supportRichText = false;
            fallback.text = value;
            return;
        }
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = _font;
        text.fontSize = fontSize;
        text.fontStyle = bold ? TMPro.FontStyles.Bold : TMPro.FontStyles.Normal;
        text.alignment = alignment == TextAnchor.MiddleCenter ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
        text.color = color ?? Cream;
        text.raycastTarget = false;
        text.richText = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.text = value;
    }
}
