using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Auxilia.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Inspector bindings belong to BattleScene. Input and drawing use the same screen-to-board transform.
[Serializable]
public sealed class BattleBoardView
{
    public RectTransform canvas, piecesRoot, skillPanel;
    public Button[] pieces, skillButtons;
    public Texture2D commandArtwork;
    private BattleCommandPopup popup;
    public TMP_Text[] hpLabels, costs, names, baseHp;
    public Slider[] hpBars, baseBars;
    public Image[] portraits;
    public TMP_Text log, clock;
    public Slider turnClock;
    public CharacterData art;
    public ConstGridData tiles;

    private readonly Image[,] highlights = new Image[AttackBoard.Width, AttackBoard.Height];
    private readonly Image[,] backgrounds = new Image[AttackBoard.Width, AttackBoard.Height];
    private string[] pieceIds;
    private TMP_Text[] pieceLabels;
    private readonly List<Coroutine> moves = new();
    private readonly Queue<Game.Network.V2.PresentationEvent> events = new();
    private RectTransform targetCursor;
    private MonoBehaviour host;
    private bool mirrored;
    private TMP_Text[] skillLabels;
    private Button confirm, cancel, endTurn, moveButton;
    private float nextEvent;
    private string instruction;
    private readonly Dictionary<string, string> displayNames = new();
    private DateTimeOffset deadline;
    public event Action<Cell> CellClicked;
    public event Action<int> SkillClicked;
    public event Action Confirm, Cancel, EndTurn, Move;

    public void Initialize(MonoBehaviour owner)
    {
        host = owner;
        turnClock.maxValue = 120;
        foreach (var label in canvas.GetComponentsInChildren<TMP_Text>(true)) label.raycastTarget = false;
        for (int i = 0; i < baseHp.Length; i++)
        {
            var rect = baseHp[i].rectTransform;
            rect.anchoredPosition = new Vector2(i == 0 ? -317 : 317, -190);
            rect.sizeDelta = new Vector2(145, 34);
            baseHp[i].alignment = TextAlignmentOptions.Center;
        }
        skillPanel.gameObject.SetActive(false);
        for (int x = 0; x < AttackBoard.Width; x++)
            for (int y = 0; y < AttackBoard.Height; y++)
            {
                var screen = new Cell(x, y);
                var button = ButtonAt(piecesRoot, $"Cell-{x}-{y}", Pixel(screen), new Vector2(49, 49));
                button.transform.SetAsFirstSibling();
                backgrounds[x, y] = button.image;
                button.onClick.AddListener(() => CellClicked?.Invoke(ToBoard(screen)));
                var tint = new GameObject("Aim", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                tint.transform.SetParent(button.transform, false);
                tint.rectTransform.sizeDelta = new Vector2(47, 47);
                tint.raycastTarget = false;
                tint.enabled = false;
                highlights[x, y] = tint;
            }
        targetCursor = CreateTargetCursor();
        pieceIds = new string[pieces.Length];
        pieceLabels = new TMP_Text[pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            int slot = i;
            pieces[i].onClick.AddListener(() => PieceClicked?.Invoke(pieceIds[slot]));
            pieceLabels[i] = Label(pieces[i], "");
            // Some existing character sprites face left through a negative X scale.
            pieceLabels[i].transform.localScale = new Vector3(Mathf.Sign(pieces[i].transform.localScale.x), 1, 1);
            pieces[i].gameObject.SetActive(false);
        }
        popup = new BattleCommandPopup(skillPanel, commandArtwork, log.font);
        skillLabels = new TMP_Text[skillButtons.Length];
        for (int i = 0; i < skillButtons.Length; i++)
        {
            int index = i;
            skillButtons[i].onClick.AddListener(() => SkillClicked?.Invoke(index));
            skillLabels[i] = popup.StyleRow(skillButtons[i], i, log.font);
        }
        moveButton = ButtonAt(skillPanel, "移動", Vector2.zero, Vector2.zero);
        popup.StyleRow(moveButton, 3, log.font).text = "移動";
        moveButton.onClick.AddListener(() => Move?.Invoke());
        confirm = Control("決定", -65, () => Confirm?.Invoke());
        cancel = Control("取消", 0, () => Cancel?.Invoke());
        endTurn = Control("終了", 65, () => EndTurn?.Invoke());
        confirm.gameObject.SetActive(false);
        cancel.gameObject.SetActive(false);
        confirm.interactable = moveButton.interactable = endTurn.interactable = false;
    }
    public event Action<string> PieceClicked;
    public Cell ToDirection(int x, int y) => new Cell(mirrored ? -x : x, y);
    private Cell ToBoard(Cell cell) => new Cell(mirrored ? AttackBoard.Width - 1 - cell.X : cell.X, cell.Y);
    private static Vector2 Pixel(Cell p) => new Vector2(-175 + p.X * 50, 60 - p.Y * 50);

    private RectTransform CreateTargetCursor()
    {
        var cursor = new GameObject("Target", typeof(RectTransform)).GetComponent<RectTransform>();
        cursor.SetParent(piecesRoot, false);
        cursor.sizeDelta = new Vector2(48, 48);
        // Draw above the pieces. The four borders pass pointer events through to the cell or piece.
        Border(new Vector2(-23, 0), new Vector2(2, 48));
        Border(new Vector2(23, 0), new Vector2(2, 48));
        Border(new Vector2(0, -23), new Vector2(48, 2));
        Border(new Vector2(0, 23), new Vector2(48, 2));
        cursor.gameObject.SetActive(false);
        return cursor;

        void Border(Vector2 center, Vector2 size)
        {
            var border = new GameObject("Border", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            border.transform.SetParent(cursor, false);
            border.rectTransform.anchoredPosition = center;
            border.rectTransform.sizeDelta = size;
            border.color = Color.yellow;
            border.raycastTarget = false;
        }
    }

    private Button Control(string label, float x, Action action)
    {
        var b = ButtonAt(canvas, label, new Vector2(x, 210), new Vector2(44, 30));
        Label(b, label);
        b.onClick.AddListener(() => action());
        return b;
    }
    private static Button ButtonAt(Transform root, string name, Vector2 pos, Vector2 size)
    {
        var b = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<Button>();
        b.transform.SetParent(root, false);
        var rect = (RectTransform)b.transform;
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        b.targetGraphic = b.GetComponent<Image>();
        b.image.color = new Color(.17f, .21f, .26f);
        return b;
    }
    private TMP_Text Label(Button button, string value)
    {
        var text = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.transform.SetParent(button.transform, false);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
        text.raycastTarget = false;
        text.font = log.font;
        text.fontSize = 13;
        text.enableAutoSizing = true;
        text.fontSizeMin = 8;
        text.fontSizeMax = 15;
        text.alignment = TextAlignmentOptions.Center;
        text.text = value;
        return text;
    }

    public void RenderBoard(BattleDataForOnline data, bool secondPlayer)
    {
        mirrored = secondPlayer;
        displayNames.Clear();
        foreach (var actor in data.State.Characters) displayNames[actor.Id] = actor.Name;
        foreach (var player in data.State.Players) displayNames[player.Id] = player.Name;
        var sides = mirrored ? new[] { data.player2, data.player1 } : new[] { data.player1, data.player2 };
        foreach (var routine in moves) host.StopCoroutine(routine);
        moves.Clear();
        for (int side = 0; side < sides.Length; side++)
        {
            var player = sides[side];
            names[side].text = player.player_name;
            costs[side].text = player.current_cost_remaining.ToString();
            baseHp[side].text = $"{player.base_hp}/{player.base_max_hp}";
            SetBar(baseBars[side], player.base_hp, player.base_max_hp);
            for (int i = 0; i < 3; i++)
                RenderPiece(3 * side + i, i < player.characters.Length ? player.characters[i] : null);
        }
        RenderTerrain(data);
        DateTimeOffset.TryParse(data.State.TurnDeadline, out deadline);
    }

    private void RenderPiece(int slot, CharactersBattleData character)
    {
        var button = pieces[slot];
        bool animate = character != null && character.character_id == pieceIds[slot] && button.gameObject.activeSelf;
        pieceIds[slot] = character?.character_id;
        button.gameObject.SetActive(character != null && character.now_character_hp > 0);
        hpLabels[slot].text = character == null ? "" : $"{character.now_character_hp}/{character.max_hp}";
        SetBar(hpBars[slot], character?.now_character_hp ?? 0, character?.max_hp ?? 0);

        int index = character?.unique_id ?? -1;
        var artwork = index >= 0 && index < art.characters.Length ? art.characters[index] : null;
        button.image.sprite = artwork?.default_sprite_mini;
        portraits[slot].sprite = artwork?.default_sprite_smallwindow;
        portraits[slot].enabled = portraits[slot].sprite != null;
        pieceLabels[slot].text = artwork == null ? character?.definition_id : "";
        if (!button.gameObject.activeSelf) return;

        var cell = character.now_character_position;
        var point = Pixel(ToBoard(new Cell(cell.x, cell.y)));
        var rect = (RectTransform)button.transform;
        if (animate && rect.anchoredPosition != point)
            moves.Add(host.StartCoroutine(Slide(rect, point)));
        else
            rect.anchoredPosition = point;
    }

    private void RenderTerrain(BattleDataForOnline data)
    {
        for (int x = 0; x < AttackBoard.Width; x++)
            for (int y = 0; y < AttackBoard.Height; y++)
            {
                var p = ToBoard(new Cell(x, y));
                var tile = data.uniqueGrids.FirstOrDefault(t => t.position.x == p.X && t.position.y == p.Y);
                var image = backgrounds[x, y];
                int index = tile?.gridType ?? 0;
                var prefab = index >= 0 && index < tiles.grids.Length ? tiles.grids[index].grid : null;
                image.sprite = prefab?.GetComponent<Image>()?.sprite;
                bool isBase = data.State.Bases.Any(b => b.Position.X == p.X && b.Position.Y == p.Y);
                if (tile != null && string.IsNullOrEmpty(tile.type))
                    image.color = new Color(.40f, .44f, .48f);
                else if (isBase)
                    image.color = new Color(.65f, .86f, 1f);
                else
                    image.color = tile == null ? new Color(.85f, .85f, .85f) : Color.white;
            }
    }
    private static IEnumerator Slide(RectTransform piece, Vector2 destination)
    {
        var start = piece.anchoredPosition;
        for (float t = 0; t < .15f; t += Time.unscaledDeltaTime)
        {
            piece.anchoredPosition = Vector2.Lerp(start, destination, t / .15f);
            yield return null;
        }
        piece.anchoredPosition = destination;
    }
    private static void SetBar(Slider bar, int value, int max)
    {
        bar.maxValue = Mathf.Max(max, 1);
        bar.value = value;
    }
    public void RenderAim(AttackPreview preview, bool myTurn, bool moving)
    {
        bool showCommands = preview.Actor != null && preview.Skill < 0 && !moving;
        skillPanel.gameObject.SetActive(showCommands);
        if (showCommands)
        {
            displayNames.TryGetValue(preview.Actor.Id, out var name);
            bool actorOnLeft = ToBoard(preview.Actor.Position).X < AttackBoard.Width / 2;
            popup.Show(name ?? preview.Actor.Definition, Pixel(ToBoard(preview.Actor.Position)), actorOnLeft ? 1 : -1, canvas);
        }
        confirm.gameObject.SetActive(preview.Skill >= 0);
        cancel.gameObject.SetActive(preview.Actor != null);
        for (int i = 0; i < skillButtons.Length; i++)
        {
            var skills = preview.Actor?.Skills;
            bool available = skills != null && i < skills.Count;
            skillButtons[i].interactable = available && myTurn && !preview.Busy;
            skillLabels[i].text = available ? skills[i].Name : "…";
            skillLabels[i].color = preview.Skill == i ? new Color(1, .94f, .5f) : Color.white;
        }
        for (int x = 0; x < AttackBoard.Width; x++)
            for (int y = 0; y < AttackBoard.Height; y++)
            {
                var p = ToBoard(new Cell(x, y));
                var mark = highlights[x, y];
                mark.enabled = preview.Candidates.Contains(p);
                mark.color = preview.Target.Equals(p) ? new Color(1, .82f, .12f, .8f) : new Color(1, .38f, .12f, .55f);
            }
        targetCursor.gameObject.SetActive(preview.Target.HasValue);
        if (preview.Target.HasValue) targetCursor.anchoredPosition = Pixel(ToBoard(preview.Target.Value));
        confirm.interactable = myTurn && !moving && preview.CanConfirm;
        endTurn.interactable = myTurn && !preview.Busy;
        moveButton.interactable = myTurn && !moving && preview.Actor != null && !preview.Busy;
        instruction = Instruction(preview, myTurn, moving);
        log.text = instruction;
    }

    private static string Instruction(AttackPreview preview, bool myTurn, bool moving)
    {
        if (!string.IsNullOrEmpty(preview.Message)) return preview.Message;
        if (preview.Busy) return "通信中…";
        if (!myTurn) return "相手のターン";
        if (moving) return "移動先を選択";
        if (preview.Actor == null) return "駒を選択";
        if (preview.Actor.Skills.Count == 0) return "技定義を受信中…";
        return preview.Skill < 0 ? "技を選択／方向キー・WASDで移動" : "方向キー・WASDで照準／対象を選んで決定";
    }
    public void Enqueue(Game.Network.V2.PresentationEvent change)
    {
        if (change != null) events.Enqueue(change.Clone());
    }
    public void Tick()
    {
        popup.PlaceBesidePiece(canvas.rect.size);
        if (deadline != default)
        {
            var seconds = Mathf.Max(0, (float)(deadline - DateTimeOffset.UtcNow).TotalSeconds);
            clock.text = Mathf.CeilToInt(seconds).ToString();
            turnClock.value = seconds;
        }
        if (Time.unscaledTime < nextEvent) return;
        if (events.Count == 0)
        {
            if (instruction != null) log.text = instruction;
            return;
        }
        var change = events.Dequeue();
        switch (change.Type)
        {
            case "TURN_CHANGED": SEManager.instance?.PlayStartTurnSE(); break;
            case "DAMAGED": SEManager.instance?.PlayDamageSE(); break;
            case "HEALED": SEManager.instance?.PlayHealSE(); break;
        }
        string caption = Caption(change);
        if (caption != null)
        {
            log.text = caption;
            nextEvent = Time.unscaledTime + .65f;
        }
    }
    private string Caption(Game.Network.V2.PresentationEvent change)
    {
        displayNames.TryGetValue(change.TargetId, out string target);
        displayNames.TryGetValue(change.SourceCharacterId, out string source);
        if (change.TargetKind == "BASE") target = "拠点";
        return change.Type switch
        {
            "SKILL_USED" => $"{source}　{change.SkillName}",
            "DAMAGED" => $"{target}に{Mathf.Abs(change.Amount)}ダメージ",
            "HEALED" => $"{target}のHPが{Mathf.Abs(change.Amount)}回復",
            "DEFEATED" => $"{target}が倒れた",
            "REVIVED" => $"{target}が復活",
            "MOVED" when change.Cause == "KNOCKBACK" => $"{target}が押し出された",
            "EFFECT_ADDED" => $"{target}に{change.Effect}を付与",
            "EFFECT_REMOVED" => $"{target}の{change.Effect}が解除",
            "ATTACK_BLOCKED" => $"{target}が攻撃を防いだ",
            "EFFECT_BLOCKED" => $"{target}が効果を防いだ",
            "FORM_CHANGED" => $"{target}が形態変化",
            "TILE_ADDED" => "地形が追加された",
            "TILE_REMOVED" => "地形が消滅した",
            _ => null
        };
    }

    public void ClearEffects()
    {
        foreach (var routine in moves) host.StopCoroutine(routine);
        moves.Clear();
        events.Clear();
        nextEvent = 0;
    }
}
