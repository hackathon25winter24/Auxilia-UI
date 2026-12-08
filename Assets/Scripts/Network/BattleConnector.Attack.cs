using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Auxilia.Battle;
using Cysharp.Threading.Tasks;
using Game.Network.V2;
using Grpc.Core;

public partial class BattleConnector
{
    private ActionRequest pendingAttack;
    public event Action<string, AttackOutcome> AttackResolved;

    public string PendingAttackId(string matchId) =>
        pendingAttack?.MatchId == matchId ? pendingAttack?.CommandId : null;

    public async Task<AttackOutcome> SendAttack(AttackIntent intent, CancellationToken ct)
    {
        int generation = roomGeneration;
        await actionLock.WaitAsync(ct);
        try
        {
            await UniTask.SwitchToMainThread(ct);
            if (generation != roomGeneration || Data.State?.MatchId != intent.MatchId || Data.State.Revision != intent.Revision)
                return new AttackOutcome(AttackStatus.Stale, null, "盤面が更新されました。選び直してください。");
            if (PendingAttackId(intent.MatchId) != null)
                return new AttackOutcome(AttackStatus.Unknown, pendingAttack.CommandId, "前の攻撃を確認中");

            var request = new ActionRequest
            {
                CommandId = Guid.NewGuid().ToString("N"),
                MatchId = intent.MatchId,
                ExpectedRevision = intent.Revision,
                CharacterId = intent.ActorId,
                AttackIndex = intent.Skill,
                Target = new Position { X = intent.Target.X, Y = intent.Target.Y },
                Direction = new Position { X = intent.Facing.X, Y = intent.Facing.Y }
            };
            pendingAttack = request;
            // Once dispatched, the connector owns reconciliation even if the scene closes.
            var lifetime = this.GetCancellationTokenOnDestroy();
            var result = await AttemptAttack(request, generation, lifetime);
            if (result.Status == AttackStatus.Unknown)
                ReconcileAttack(request, generation, lifetime).Forget();
            else
                FinishAttack(request, result);
            return result;
        }
        finally { actionLock.Release(); }
    }

    private async UniTask<AttackOutcome> AttemptAttack(ActionRequest request, int generation, CancellationToken ct)
    {
        Snapshot snapshot;
        try
        {
            using var call = client.ApplyAttackAsync(request, Headers, deadline: DateTime.UtcNow.AddSeconds(8), cancellationToken: ct);
            snapshot = await call.ResponseAsync;
        }
        catch (RpcException e)
        {
            await UniTask.SwitchToMainThread(ct);
            var confirmed = Data.Snapshot;
            if (confirmed?.State?.MatchId == request.MatchId &&
                confirmed.PresentationBatches.Any(b => b.CommandId == request.CommandId))
                return new AttackOutcome(AttackStatus.Applied, request.CommandId, "");
            switch (e.StatusCode)
            {
                case StatusCode.Aborted:
                case StatusCode.FailedPrecondition:
                case StatusCode.InvalidArgument:
                case StatusCode.PermissionDenied:
                case StatusCode.Unauthenticated:
                case StatusCode.NotFound:
                case StatusCode.AlreadyExists:
                    if (generation == roomGeneration && Data.State?.MatchId == request.MatchId)
                        await GetGameData(ct);
                    var status = e.StatusCode == StatusCode.Aborted ? AttackStatus.Stale : AttackStatus.Rejected;
                    return new AttackOutcome(status, request.CommandId, e.Status.Detail);
                default:
                    return new AttackOutcome(AttackStatus.Unknown, request.CommandId, "攻撃の結果を確認中");
            }
        }
        try { await StoreResponse(snapshot, generation, request.MatchId, ct); }
        catch (RpcException e) { await Report(e, ct); } // The attack itself was acknowledged.
        return new AttackOutcome(AttackStatus.Applied, request.CommandId, "");
    }

    private async UniTaskVoid ReconcileAttack(ActionRequest request, int generation, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await UniTask.Delay(2000, cancellationToken: ct);
                if (generation != roomGeneration || Data.State?.MatchId != request.MatchId || pendingAttack != request) return;
                var result = await AttemptAttack(request, generation, ct);
                if (result.Status == AttackStatus.Unknown) continue;
                FinishAttack(request, result);
                return;
            }
        }
        catch (OperationCanceledException) { }
    }

    private void FinishAttack(ActionRequest request, AttackOutcome result)
    {
        if (pendingAttack != request) return;
        pendingAttack = null;
        AttackResolved?.Invoke(request.MatchId, result);
    }
}
