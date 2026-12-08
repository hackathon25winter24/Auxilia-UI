using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Auxilia.Battle;

internal static class Program
{
    private static readonly Cell Origin = new Cell(3, 2);
    private static readonly AttackSkill Beam = new AttackSkill("Beam", 10, new[] { new Cell(1, 0), new Cell(2, 0) });

    private sealed class Gateway : IAttackGateway
    {
        public int Calls;
        public AttackIntent Sent;
        public TaskCompletionSource<AttackOutcome> Reply = new();
        public Task<AttackOutcome> SubmitAsync(AttackIntent intent, CancellationToken ct)
        {
            Calls++;
            Sent = intent;
            return Reply.Task;
        }
    }

    private static AttackBoard Board(ulong revision, bool turn = true, bool alternate = false, bool definitions = true,
        string pending = null, string self = "owner", string match = "match")
    {
        var actor = new AttackActor("piece", "owner", "unit", 10, Origin, alternate,
            definitions ? new[] { Beam } : Array.Empty<AttackSkill>());
        return new AttackBoard(match, revision, self, turn, false, new[] { actor }, pending);
    }

    private static async Task Main()
    {
        FourDirectionsAndBoardEdges();
        SelectionFollowsState();
        TargetTracksBoardChanges();
        await RejectionReopensSelection();
        await ConfirmOnceAndReconcile();
        Console.WriteLine("Attack flow checks passed.");
    }

    private static void FourDirectionsAndBoardEdges()
    {
        var directions = new[] { new Cell(1, 0), new Cell(0, 1), new Cell(-1, 0), new Cell(0, -1) };
        var expected = new[] { new Cell(5, 3), new Cell(2, 4), new Cell(1, 1), new Cell(4, 0) };
        for (int i = 0; i < directions.Length; i++)
            Check(AttackPattern.Project(Origin, new[] { new Cell(2, 1) }, directions[i], 8, 5).Single().Equals(expected[i]), "rotation");
        Check(AttackPattern.Project(new Cell(6, 0), Beam.Pattern, directions[0], 8, 5).Single().Equals(new Cell(7, 0)), "clip");
    }

    private static void SelectionFollowsState()
    {
        var useCase = new AttackUseCase(new Gateway());
        useCase.UpdateBoard(Board(1, self: "spectator"));
        useCase.SelectActor("piece");
        Check(useCase.Current.Actor == null, "spectator");
        useCase.UpdateBoard(Board(2, definitions: false));
        useCase.SelectActor("piece");
        useCase.SelectSkill(0);
        Check(useCase.Current.Skill == -1, "definitions unavailable");
        useCase.UpdateBoard(Board(2));
        useCase.SelectSkill(0);
        Check(useCase.Current.Candidates.Count == 2 && !useCase.Current.CanConfirm, "definitions arrived");
        useCase.UpdateBoard(Board(1, turn: false));
        Check(useCase.Current.Skill == 0, "old revision");
        useCase.UpdateBoard(Board(3, alternate: true));
        Check(useCase.Current.Actor == null, "form changed");
    }

    private static void TargetTracksBoardChanges()
    {
        var useCase = new AttackUseCase(new Gateway());
        void PlacePiece(int x, ulong revision)
        {
            var actor = new AttackActor("piece", "owner", "unit", 10, new Cell(x, 0), false, new[] { Beam });
            useCase.UpdateBoard(new AttackBoard("match", revision, "owner", true, false, new[] { actor }, null));
        }

        PlacePiece(5, 1);
        useCase.SelectActor("piece");
        useCase.SelectSkill(0);
        useCase.SelectTarget(new Cell(7, 0));
        PlacePiece(6, 2);
        Check(useCase.Current.Candidates.Count == 1 && useCase.Current.Target.Equals(new Cell(7, 0)), "single target");
        PlacePiece(7, 3);
        Check(useCase.Current.Candidates.Count == 0 && !useCase.Current.CanConfirm, "all targets out of bounds");
        useCase.Cancel();
        Check(useCase.Current.Actor == null, "cancel clears selection");
    }

    private static async Task RejectionReopensSelection()
    {
        foreach (var status in new[] { AttackStatus.Rejected, AttackStatus.Stale })
        {
            var gateway = new Gateway();
            var useCase = new AttackUseCase(gateway);
            useCase.UpdateBoard(Board(5));
            useCase.SelectActor("piece");
            useCase.SelectSkill(0);
            useCase.SelectTarget(new Cell(4, 2));
            gateway.Reply.SetResult(new AttackOutcome(status, "cmd", "select again"));
            await useCase.ConfirmAsync(default);
            Check(!useCase.Current.Busy && useCase.Current.Actor == null && useCase.Current.Message == "select again", "rejection");
            useCase.SelectActor("piece");
            Check(useCase.Current.Actor != null, "can select again");
        }
    }

    private static async Task ConfirmOnceAndReconcile()
    {
        var gateway = new Gateway();
        var useCase = new AttackUseCase(gateway);
        useCase.UpdateBoard(Board(7));
        useCase.SelectActor("piece");
        useCase.SelectSkill(0);
        useCase.SetFacing(new Cell(0, -1));
        Check(useCase.Current.Candidates.SequenceEqual(new[] { new Cell(3, 1), new Cell(3, 0) }), "preview");
        Check(gateway.Calls == 0, "aim stays local");
        useCase.SelectTarget(new Cell(3, 0));
        Task first = useCase.ConfirmAsync(default);
        await useCase.ConfirmAsync(default);
        Check(gateway.Calls == 1 && gateway.Sent.Target.Equals(new Cell(3, 0)) && gateway.Sent.Revision == 7, "fixed intent");
        useCase.UpdateBoard(Board(8, turn: false, pending: "cmd"));
        Check(useCase.Current.Busy && useCase.Current.Actor == null, "turn changed while sending");
        gateway.Reply.SetResult(new AttackOutcome(AttackStatus.Unknown, "cmd", "retrying"));
        await first;
        var applied = new AttackOutcome(AttackStatus.Applied, "cmd", "");
        useCase.UpdateBoard(Board(9));
        Check(useCase.Current.Busy, "unrelated revision cannot acknowledge command");
        useCase.ResolvePending("other", applied);
        useCase.ResolvePending("match", new AttackOutcome(AttackStatus.Applied, "other", ""));
        Check(useCase.Current.Busy, "ignore unrelated acknowledgements");
        useCase.ResolvePending("match", applied);
        Check(!useCase.Current.Busy, "matched acknowledgement");
        useCase.UpdateBoard(Board(9, pending: "another"));
        Check(useCase.Current.Busy, "scene re-entry");
        useCase.UpdateBoard(Board(1, match: "next"));
        Check(!useCase.Current.Busy && useCase.Current.Actor == null, "new match");
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
