using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Grpc.Core;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Network.V2;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Run with -batchmode -executeMethod BattleAttackSmoke.Start and an explicit local Docker URL.
// Each run creates two test users. Use a disposable Compose project/database.
public static class BattleAttackSmoke
{
    private const string Running = "Auxilia.AttackSmoke.Running";

    public static void Start()
    {
        var url = Environment.GetEnvironmentVariable("AUXILIA_SERVER_URL");
        if (!Application.isBatchMode || !Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || !endpoint.IsLoopback)
            throw new InvalidOperationException("Run in batch mode with a local test server.");
        SessionState.SetBool(Running, true);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void Listen()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Running, false))
                Run().Forget();
        };
    }

    private static async UniTask Run()
    {
        SessionState.EraseBool(Running);
        int exitCode = 1;
        var room = AssetDatabase.LoadAssetAtPath<RoomData>(AssetDatabase.GUIDToAssetPath("a95cc37ad29611442a79161eacba49db"));
        int previousRoom = room.room_id;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        try
        {
            var go = new GameObject("Local player");
            go.SetActive(false);
            var local = go.AddComponent<NetworkManager>();
            local.battleDataForOnline = ScriptableObject.CreateInstance<BattleDataForOnline>();
            go.SetActive(true);
            var peer = new GameObject("Remote player");
            Object.DontDestroyOnLoad(peer);
            var core = peer.AddComponent<NetworkClientCore>();
            core.Initialize();
            var auth = peer.AddComponent<AuthenticationConnector>();
            auth.Initialize(core, null);
            var remote = peer.AddComponent<BattleConnector>();
            remote.Initialize(core, ScriptableObject.CreateInstance<BattleDataForOnline>());

            string suffix = Guid.NewGuid().ToString("N").Substring(0, 10);
            Require(await local.Auth.SignUp("ui" + suffix, suffix) != null, "Local sign-up");
            Require(await auth.SignUp("qa" + suffix, suffix) != null, "Peer sign-up");
            bool mirrored = Environment.GetEnvironmentVariable("AUXILIA_SMOKE_SEAT") != "1";
            var host = new LobbyConnector(mirrored ? core : local.Core);
            var guest = new LobbyConnector(mirrored ? local.Core : core);
            var lobby = await host.Create("Attack smoke", ct);
            lobby = await guest.Join(lobby.RoomId, ct);
            lobby = await Command(host, lobby, RoomAction.SetReady, ct);
            lobby = await Command(guest, lobby, RoomAction.SetReady, ct);
            lobby = await Command(host, lobby, RoomAction.StartMatch, ct);
            room.room_id = (int)lobby.RoomId;
            await remote.GetGameData(room.room_id, ct);
            await local.Battle.GetGameData(room.room_id, ct);
            await remote.RegisterCharacters(new[] { "jude", "sophie", "dana" }, ct);
            Require(await remote.Ready(ct) != null, "First player can confirm before the other chooses a formation");
            await local.Battle.RegisterCharacters(new[] { "berenice", "kasuima", "shicho" }, ct);
            await local.Battle.Ready(ct);
            await UniTask.WaitUntil(() => remote.Data.State.Started && local.Battle.Data.State.Started, cancellationToken: ct);
            if (local.Battle.Data.State.TurnPlayerId == local.Core.PlayerId)
                await local.Battle.SendTurnEnd(ct);
            await UniTask.WaitUntil(() => remote.Data.State.TurnPlayerId == core.PlayerId, cancellationToken: ct);
            var opponent = remote.Data.State.Characters.Single(c => c.OwnerId == core.PlayerId && c.DefinitionId == "sophie");
            int advanceX = mirrored ? 3 : 4;
            Require(await remote.SendMove(opponent.Id, advanceX, 2, ct) != null, "Set up knockback target");
            Require(await remote.SendTurnEnd(ct) != null, "Hand turn to local player");
            await UniTask.WaitUntil(() => local.Battle.Data.State.TurnPlayerId == local.Core.PlayerId, cancellationToken: ct);
            await SceneManager.LoadSceneAsync("BattleScene");
            await UniTask.WaitUntil(() => local.Battle.Data.Definitions != null, cancellationToken: ct);
            await UniTask.NextFrame();

            var input = Object.FindFirstObjectByType<BattleInputManager>();
            // Re-entry refreshes the stream. Exercise it separately from the lost-reply case.
            if (mirrored)
            {
                input.enabled = false;
                input.enabled = true;
                await UniTask.NextFrame();
            }
            DropFirstAttackReply transport = null;
            if (!mirrored)
            {
                // With no stream and a lost success response, only the idempotent retry can confirm the attack.
                await local.Battle.StopStream();
                transport = new DropFirstAttackReply(local.Core.Channel.CreateCallInvoker());
                typeof(BattleConnector).GetField("client", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(local.Battle, transport);
            }
            var data = local.Battle.Data;
            var actor = data.State.Characters.Single(c => c.OwnerId == local.Core.PlayerId && c.DefinitionId == "berenice");
            ulong revision = data.State.Revision;
            int cost = data.State.Players.Single(p => p.Id == local.Core.PlayerId).Cost;
            var tile = new Position { X = actor.Position.X + (mirrored ? -1 : 1), Y = actor.Position.Y };
            int displayed = 0;
            var view = Object.FindFirstObjectByType<ViewManager>();
            view.skill_used += () => displayed++;
            Click(GameObject.Find("Character1").GetComponent<Button>());
            await UniTask.NextFrame();
            // Use a directional skill to check that the visible range follows the key.
            // From either player's perspective Berenice starts at screen cell (0, 4).
            Click(GameObject.Find("Attack-two").GetComponent<Button>());
            var above = GameObject.Find("Cell-0-1").transform.Find("Aim").GetComponent<Image>();
            var right = GameObject.Find("Cell-3-4").transform.Find("Aim").GetComponent<Image>();
            input.SendMessage("OnDirectionKey", Key.W);
            Require(above.enabled && !right.enabled, "W highlights the cells above the actor");
            input.SendMessage("OnDirectionKey", Key.D);
            Require(right.enabled && !above.enabled, "D replaces the upward preview with the rightward preview");
            Require(data.State.Revision == revision, "Aiming must stay local");
            Click(GameObject.Find("取消").GetComponent<Button>());
            Click(GameObject.Find("Character1").GetComponent<Button>());
            await UniTask.NextFrame();
            Click(GameObject.Find("Attack-one").GetComponent<Button>());
            var target = GameObject.Find("Cell-" + (mirrored ? 7 - tile.X : tile.X) + "-" + tile.Y).GetComponent<Button>();
            Require(target.transform.Find("Aim").GetComponent<Image>().enabled, "Target exists");
            await UniTask.NextFrame();
            Click(target);
            var confirm = GameObject.Find("決定").GetComponent<Button>();
            Click(confirm);
            confirm.onClick.Invoke(); // Repeated confirmation while the RPC is pending.
            await UniTask.WaitUntil(() => data.State.Revision > revision && remote.Data.State.Revision > revision, cancellationToken: ct);
            if (transport != null)
            {
                Require(transport.Attempts.Count == 2 && transport.Attempts[0].Equals(transport.Attempts[1]),
                    "Retry preserves command ID, revision and payload");
                local.Battle.StartStream();
            }
            foreach (var result in new[] { data, remote.Data })
            {
                Require(result.State.Revision == revision + 1, "Exactly one mutation");
                Require(result.State.TileEffects.Any(t => t.Type == "地雷" && t.Position.Equals(tile)), "Selected tile reached both clients");
                Require(result.State.Players.Single(p => p.Id == local.Core.PlayerId).Cost == cost - 10, "Confirmed cost");
            }
            Require(displayed == 1, "Single SKILL_USED notification");
            var stale = new Auxilia.Battle.AttackIntent(data.State.MatchId, revision, actor.Id, 0,
                new Auxilia.Battle.Cell(tile.X, tile.Y), new Auxilia.Battle.Cell(mirrored ? -1 : 1, 0));
            Require((await local.Battle.SendAttack(stale, ct)).Status == Auxilia.Battle.AttackStatus.Stale, "Reject old aim");

            // Push the enemy towards its starting side and compare both authoritative snapshots.
            await AttackPiece("Character2", "Attack-three", "Character5", ct);
            int pushedX = mirrored ? 1 : 6;
            bool Pushed(BattleDataForOnline snapshot) => snapshot.State.Characters.Any(c =>
                c.Id == opponent.Id && c.Position.X == pushedX && c.Position.Y == 2 && c.Hp < opponent.Hp);
            await UniTask.WaitUntil(() => Pushed(data) && Pushed(remote.Data), cancellationToken: ct);
            await UniTask.WaitUntil(() => GameObject.Find("Character5").GetComponent<RectTransform>().anchoredPosition ==
                new Vector2(-175 + (mirrored ? 7 - pushedX : pushedX) * 50, -40), cancellationToken: ct);

            // Shicho can target its own cell. The confirmed defeat must remove the board piece.
            await AttackPiece("Character3", "Attack-one", "Character3", ct);
            bool Defeated(BattleDataForOnline snapshot) => snapshot.State.Characters.Any(c =>
                c.OwnerId == local.Core.PlayerId && c.DefinitionId == "shicho" && c.Hp == 0);
            await UniTask.WaitUntil(() => Defeated(data) && Defeated(remote.Data), cancellationToken: ct);
            Require(GameObject.Find("Character3") == null, "Defeated piece hidden");
            Require(displayed == 3, "One skill notification per attack");
            if (data.State.TurnPlayerId == local.Core.PlayerId)
                await local.Battle.SendTurnEnd(ct);
            await UniTask.WaitUntil(() => remote.Data.State.TurnPlayerId == core.PlayerId, cancellationToken: ct);
            await remote.SendTurnEnd(ct);
            await UniTask.WaitUntil(() => data.State.TurnPlayerId == local.Core.PlayerId && data.State.Phase == "action", cancellationToken: ct);
            Click(GameObject.Find("Character1").GetComponent<Button>());
            Require(GameObject.Find("Attack-one") != null, "Character selected before moving");
            input.SendMessage("OnDirectionKey", Key.UpArrow);
            await UniTask.WaitUntil(() => data.State.Characters.Single(c => c.Id == actor.Id).Position.Y == actor.Position.Y - 1, cancellationToken: ct);
            Debug.Log("BATTLE_ATTACK_SMOKE_PASSED seat=" + (mirrored ? 2 : 1));
            exitCode = 0;
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            room.room_id = previousRoom;
            EditorApplication.Exit(exitCode);
        }
    }

    private static System.Threading.Tasks.Task<RoomSnapshot> Command(LobbyConnector client, RoomSnapshot snapshot, RoomAction action, CancellationToken ct)
        => client.Apply(new RoomCommand { RoomId = snapshot.RoomId, ExpectedRevision = snapshot.Revision, Action = action, Ready = true }, ct);

    private static async UniTask AttackPiece(string actor, string skill, string target, CancellationToken ct)
    {
        await UniTask.WaitUntil(() => GameObject.Find("終了").GetComponent<Button>().IsInteractable(), cancellationToken: ct);
        Click(GameObject.Find(actor).GetComponent<Button>());
        await UniTask.NextFrame();
        Click(GameObject.Find(skill).GetComponent<Button>());
        await UniTask.NextFrame(); // Newly visible controls enter the canvas raycaster on its next update.
        Click(GameObject.Find(target).GetComponent<Button>());
        Click(GameObject.Find("決定").GetComponent<Button>());
    }

    private static void Click(Button button)
    {
        Require(button.isActiveAndEnabled && button.IsInteractable(), button.name + " disabled");
        Canvas.ForceUpdateCanvases();
        var point = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
        var pointer = new PointerEventData(EventSystem.current) { position = point, button = PointerEventData.InputButton.Left };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        var target = hits.FirstOrDefault().gameObject;
        Require(target != null && target.GetComponentInParent<Button>() == button, button.name + " obscured by " + target);
        ExecuteEvents.ExecuteHierarchy(target, pointer, ExecuteEvents.pointerClickHandler);
    }
    private sealed class DropFirstAttackReply : BattleServiceV2.BattleServiceV2Client
    {
        public readonly List<ActionRequest> Attempts = new();
        public DropFirstAttackReply(CallInvoker invoker) : base(invoker) { }

        public override AsyncUnaryCall<Snapshot> ApplyAttackAsync(ActionRequest request, Metadata headers = null,
            DateTime? deadline = null, CancellationToken cancellationToken = default)
        {
            Attempts.Add(request.Clone());
            var call = base.ApplyAttackAsync(request, headers, deadline, cancellationToken);
            if (Attempts.Count > 1) return call;
            return new AsyncUnaryCall<Snapshot>(LoseReply(call.ResponseAsync), call.ResponseHeadersAsync,
                call.GetStatus, call.GetTrailers, call.Dispose);
        }

        private static async Task<Snapshot> LoseReply(Task<Snapshot> reply)
        {
            await reply;
            throw new RpcException(new Status(StatusCode.Unavailable, "Simulated response loss"));
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
