using System;
using System.Linq;
using System.Threading;
using Auxilia.Battle;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class BattleInputManager : MonoBehaviour
{
    [SerializeField] private BattleBoardView view;
    [SerializeField] private ViewManager notifications;
    [SerializeField] private RoomData room;
    private BattleConnector connector;
    private BattleAttackAdapter adapter;
    private AttackUseCase attack;
    private AttackBoard board;
    private CancellationTokenSource lifetime;
    private bool moving, otherAction, leaving;

    private void Awake() => view.Initialize(this);

    private void SelectSkill(int index) => attack?.SelectSkill(index);


    private void OnEnable()
    {
        var network = NetworkManager.Instance;
        if (network == null || network.Battle == null)
        {
            view.log.text = "試合に接続してから戦闘画面を開いてください";
            return;
        }
        connector = network.Battle;
        lifetime = new CancellationTokenSource();
        adapter = new BattleAttackAdapter(connector, network.Core.PlayerId);
        attack = new AttackUseCase(adapter);
        view.PieceClicked += OnPiece;
        view.CellClicked += OnCell;
        view.SkillClicked += SelectSkill;
        view.Cancel += Cancel;
        view.Confirm += Confirm;
        view.Move += BeginMove;
        view.EndTurn += EndTurn;
        adapter.BoardChanged += ShowBoard;
        adapter.PendingResolved += attack.ResolvePending;
        attack.PreviewChanged += ShowAim;
        notifications.Initialize(connector.Data);
        notifications.PresentationReceived += view.Enqueue;
        LoadBattle(lifetime.Token).Forget();
    }
    private async UniTask LoadBattle(CancellationToken ct)
    {
        try
        {
            if (connector.Data.Snapshot?.RoomId == room.room_id) ShowBoard(adapter.ReadBoard());
            while (!ct.IsCancellationRequested)
            {
                var snapshot = await connector.GetGameData(room.room_id, ct);
                if (snapshot != null)
                {
                    ShowBoard(adapter.ReadBoard());
                    if (connector.Data.Definitions != null || await connector.GetDefinitions(ct) != null) return;
                }
                await UniTask.Delay(2000, cancellationToken: ct);
            }
        }
        catch (OperationCanceledException) { }
    }
    private void ShowBoard(AttackBoard next)
    {
        if (next == null || leaving || connector.Data.Snapshot?.RoomId != room.room_id) return;
        if (connector.Data.State.Finished)
        {
            leaving = true;
            SceneChangeManager.MoveScene(6);
            return;
        }
        if (board == null || board.Revision != next.Revision || board.MatchId != next.MatchId) moving = false;
        board = next;
        view.RenderBoard(connector.Data, board.SecondPlayer);
        attack.UpdateBoard(board);
    }
    private void ShowAim(AttackPreview preview) => view.RenderAim(preview, board?.MyTurn == true && !otherAction, moving);
    private void OnPiece(string id)
    {
        if (board == null || otherAction || moving) return;
        var actor = board.Actors.FirstOrDefault(p => p.Id == id);
        if (actor == null) return;
        if (attack.Current.Skill >= 0 && attack.Current.Candidates.Contains(actor.Position))
            attack.SelectTarget(actor.Position);
        else attack.SelectActor(id);
    }
    private void OnCell(Cell cell)
    {
        if (otherAction || attack == null) return;
        if (moving) { MoveTo(cell); return; }
        attack.SelectTarget(cell);
    }
    private void BeginMove()
    {
        if (attack?.Current.Actor == null || attack.Current.Busy || otherAction) return;
        var id = attack.Current.Actor.Id;
        moving = true;
        attack.SelectActor(id);
    }
    private void Cancel() { moving = false; attack?.Cancel(); }
    private async void Confirm()
    {
        if (attack == null || otherAction || moving) return;
        try { await attack.ConfirmAsync(lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception e) { Debug.LogException(e); }
    }
    private async void MoveTo(Cell cell)
    {
        if (attack.Current.Actor == null || board?.MyTurn != true) return;
        var ct = lifetime.Token;
        string actorId = attack.Current.Actor.Id;
        otherAction = true;
        moving = false;
        ShowAim(attack.Current);
        try { await connector.SendMove(actorId, cell.X, cell.Y, ct); }
        catch (OperationCanceledException) { }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                otherAction = false;
                attack.SelectActor(actorId);
                ShowAim(attack.Current);
            }
        }
    }
    private async void EndTurn()
    {
        if (board?.MyTurn != true || otherAction || attack.Current.Busy) return;
        var ct = lifetime.Token;
        otherAction = true;
        Cancel();
        try { await connector.SendTurnEnd(ct); }
        catch (OperationCanceledException) { }
        finally { if (!ct.IsCancellationRequested) { otherAction = false; ShowAim(attack.Current); } }
    }
    private void Update()
    {
        view.Tick();
        if (attack == null || otherAction) return;
        var keys = Keyboard.current;
        var pad = Gamepad.current?.dpad;
        if (keys?.escapeKey.wasPressedThisFrame == true) { Cancel(); return; }
        if (keys != null)
        {
            foreach (var key in DirectionKeys)
            {
                if (!keys[key].wasPressedThisFrame) continue;
                OnDirectionKey(key);
                return;
            }
        }
        if (pad?.left.wasPressedThisFrame == true) OnDirection(-1, 0);
        else if (pad?.right.wasPressedThisFrame == true) OnDirection(1, 0);
        else if (pad?.up.wasPressedThisFrame == true) OnDirection(0, -1);
        else if (pad?.down.wasPressedThisFrame == true) OnDirection(0, 1);
    }

    private static readonly Key[] DirectionKeys = {
        Key.LeftArrow, Key.A, Key.RightArrow, Key.D, Key.UpArrow, Key.W, Key.DownArrow, Key.S
    };

    private void OnDirectionKey(Key key)
    {
        switch (key)
        {
            case Key.A: case Key.LeftArrow: OnDirection(-1, 0); break;
            case Key.D: case Key.RightArrow: OnDirection(1, 0); break;
            case Key.W: case Key.UpArrow: OnDirection(0, -1); break;
            case Key.S: case Key.DownArrow: OnDirection(0, 1); break;
        }
    }

    private void OnDirection(int screenX, int screenY)
    {
        var preview = attack.Current;
        if (board?.MyTurn != true || preview.Actor == null || preview.Busy) return;
        var direction = view.ToDirection(screenX, screenY);
        if (preview.Skill >= 0)
        {
            attack.SetFacing(direction);
            return;
        }

        var position = preview.Actor.Position;
        var destination = new Cell(position.X + direction.X, position.Y + direction.Y);
        if (destination.X >= 0 && destination.X < AttackBoard.Width &&
            destination.Y >= 0 && destination.Y < AttackBoard.Height)
            MoveTo(destination);
    }

    private void OnDisable()
    {
        if (adapter == null) return;
        view.PieceClicked -= OnPiece;
        view.CellClicked -= OnCell;
        view.SkillClicked -= SelectSkill;
        view.Cancel -= Cancel;
        view.Confirm -= Confirm;
        view.Move -= BeginMove;
        view.EndTurn -= EndTurn;
        lifetime.Cancel();
        lifetime.Dispose();
        adapter.BoardChanged -= ShowBoard;
        adapter.PendingResolved -= attack.ResolvePending;
        attack.PreviewChanged -= ShowAim;
        notifications.PresentationReceived -= view.Enqueue;
        adapter.Dispose();
        adapter = null;
        attack = null;
        board = null;
        moving = otherAction = false;
        view.ClearEffects();
    }
}
