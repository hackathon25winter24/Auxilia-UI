using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The supplied command artwork is a 600 x 700 plate. Slice its background,
// icons and bevels so character and skill names always come from the match.
public sealed class BattleCommandPopup
{
    private readonly RectTransform panel;
    private readonly Texture2D artwork;
    private readonly TMP_Text title;
    private const float Scale = .32f;
    private float side;
    private Vector2 pieceCenter;
    private Vector2 previousCanvasSize;

    public BattleCommandPopup(RectTransform panel, Texture2D artwork, TMP_FontAsset font)
    {
        this.panel = panel;
        this.artwork = artwork;
        panel.sizeDelta = new Vector2(600, 700) * Scale;
        panel.GetComponent<Image>().enabled = false;
        panel.SetAsLastSibling();
        var background = new GameObject("Command backdrop", typeof(RectTransform)).GetComponent<RectTransform>();
        background.SetParent(panel, false);
        background.SetAsFirstSibling();
        background.sizeDelta = panel.sizeDelta;
        Slice(background, new Rect(0, 0, 43, 700), new Rect(0, 0, 43, 700));
        Slice(background, new Rect(43, 0, 514, 700), new Rect(43, 141, 514, 14));
        Slice(background, new Rect(557, 0, 43, 700), new Rect(557, 0, 43, 700));
        title = Text(panel, font, new Rect(18, 12, 564, 128));
        title.outlineWidth = .22f;
        title.outlineColor = new Color32(68, 70, 76, 255);
    }

    public TMP_Text StyleRow(Button button, int row, TMP_FontAsset font)
    {
        int top = new[] { 158, 282, 406, 530 }[row];
        var rect = (RectTransform)button.transform;
        rect.SetParent(panel, false);
        Place(rect, new Rect(58, top, 484, 92));
        button.image.sprite = null;
        button.image.color = Color.clear;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        Slice(rect, new Rect(0, 0, 132, 92), new Rect(58, top, 132, 92));
        Slice(rect, new Rect(132, 0, 304, 92), new Rect(489, top, 5, 92));
        Slice(rect, new Rect(436, 0, 48, 92), new Rect(494, top, 48, 92));
        return Text(rect, font, new Rect(125, 4, 348, 81));
    }

    public void Show(string name, Vector2 center, float boardSide, RectTransform canvas)
    {
        title.text = name;
        side = boardSide;
        pieceCenter = center;
        previousCanvasSize = Vector2.zero;
        PlaceBesidePiece(canvas.rect.size);
    }

    public void PlaceBesidePiece(Vector2 canvasSize)
    {
        if (!panel.gameObject.activeInHierarchy || canvasSize == previousCanvasSize || canvasSize.x <= 0 || canvasSize.y <= 0) return;
        previousCanvasSize = canvasSize;
        const float halfCell = 25;
        const float gap = 4;
        float nearEdge = pieceCenter.x + side * (halfCell + gap);
        float space = canvasSize.x / 2 - side * nearEdge - gap;
        float scale = Mathf.Min(1, space / panel.sizeDelta.x, (canvasSize.y - 2 * gap) / panel.sizeDelta.y);
        panel.localScale = Vector3.one * scale;
        Vector2 halfPanel = panel.sizeDelta * (scale / 2);
        float verticalLimit = Mathf.Max(0, canvasSize.y / 2 - halfPanel.y - gap);
        panel.anchoredPosition = new Vector2(nearEdge + side * halfPanel.x, Mathf.Clamp(pieceCenter.y, -verticalLimit, verticalLimit));
    }

    private void Slice(RectTransform parent, Rect destination, Rect source)
    {
        var image = new GameObject("Artwork", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        image.transform.SetParent(parent, false);
        Place(image.rectTransform, destination);
        image.texture = artwork;
        image.uvRect = new Rect(source.x / 600, 1 - source.yMax / 700, source.width / 600, source.height / 700);
        image.raycastTarget = false;
    }

    private static TMP_Text Text(RectTransform parent, TMP_FontAsset font, Rect bounds)
    {
        var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        label.transform.SetParent(parent, false);
        Place(label.rectTransform, bounds);
        label.raycastTarget = false;
        label.font = font;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 8;
        label.fontSizeMax = 16;
        return label;
    }

    private static void Place(RectTransform rect, Rect bounds)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(bounds.x, -bounds.y) * Scale;
        rect.sizeDelta = bounds.size * Scale;
    }
}
