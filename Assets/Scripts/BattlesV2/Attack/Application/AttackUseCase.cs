using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Auxilia.Battle
{
    public sealed class AttackPreview
    {
        public readonly AttackActor Actor;
        public readonly int Skill;
        public readonly Cell Facing;
        public readonly Cell? Target;
        public readonly IReadOnlyList<Cell> Candidates;
        public readonly bool Busy;
        public readonly string Message;
        public bool CanConfirm => !Busy && Target.HasValue;
        internal AttackPreview(AttackActor actor, int skill, Cell facing, Cell? target, IReadOnlyList<Cell> cells, bool busy, string message)
        {
            Actor = actor;
            Skill = skill;
            Facing = facing;
            Target = target;
            Candidates = cells;
            Busy = busy;
            Message = message;
        }
    }

    public sealed class AttackUseCase
    {
        private readonly IAttackGateway gateway;
        private AttackBoard board;
        private AttackActor actor;
        private int skill = -1;
        private Cell facing;
        private Cell? target;
        private IReadOnlyList<Cell> candidates = Array.Empty<Cell>();
        private bool sending;
        private string pending, message;
        public AttackPreview Current => new AttackPreview(actor, skill, facing, target, candidates, sending || pending != null, message);
        public event Action<AttackPreview> PreviewChanged;
        public AttackUseCase(IAttackGateway gateway) { this.gateway = gateway; }

        public void UpdateBoard(AttackBoard next)
        {
            bool sameMatch = board != null && board.MatchId == next.MatchId;
            if (sameMatch && next.Revision < board.Revision) return;
            if (!sameMatch)
            {
                ClearSelection();
                sending = false;
                message = null;
            }
            board = next;
            pending = next.PendingCommandId ?? (sameMatch ? pending : null);
            var latest = board.Actors.FirstOrDefault(c => c.Id == actor?.Id);
            if (!board.MyTurn || latest == null || latest.Hp <= 0 || latest.Owner != board.Self ||
                latest.Alternate != actor.Alternate || latest.Definition != actor.Definition) ClearSelection();
            else
            {
                actor = latest;
                UpdateRange();
            }
            Publish();
        }

        public void SelectActor(string id)
        {
            if (Current.Busy || board?.MyTurn != true) return;
            var selected = board.Actors.FirstOrDefault(c => c.Id == id && c.Hp > 0 && c.Owner == board.Self);
            if (selected == null) return;
            ClearSelection();
            actor = selected;
            facing = new Cell(board.SecondPlayer ? -1 : 1, 0);
            message = null;
            Publish();
        }

        public void SelectSkill(int index)
        {
            if (Current.Busy || actor == null || index < 0 || index >= actor.Skills.Count) return;
            skill = index;
            target = null;
            UpdateRange();
            Publish();
        }
        public void SetFacing(Cell unit)
        {
            if (Current.Busy || skill < 0 || !unit.IsDirection) return;
            facing = unit;
            UpdateRange();
            Publish();
        }
        public void SelectTarget(Cell cell)
        {
            if (Current.Busy || !candidates.Contains(cell)) return;
            target = cell;
            Publish();
        }
        public void Cancel()
        {
            if (Current.Busy) return;
            ClearSelection();
            message = null;
            Publish();
        }
        private void UpdateRange()
        {
            if (skill < 0 || skill >= actor.Skills.Count)
            {
                skill = -1;
                target = null;
                candidates = Array.Empty<Cell>();
                return;
            }
            candidates = AttackPattern.Project(actor.Position, actor.Skills[skill].Pattern, facing, AttackBoard.Width, AttackBoard.Height);
            if (candidates.Count == 1) target = candidates[0];
            else if (target.HasValue && !candidates.Contains(target.Value)) target = null;
        }
        private void ClearSelection()
        {
            actor = null;
            skill = -1;
            target = null;
            candidates = Array.Empty<Cell>();
        }

        public async Task ConfirmAsync(CancellationToken ct)
        {
            if (!Current.CanConfirm) return;
            var intent = new AttackIntent(board.MatchId, board.Revision, actor.Id, skill, target.Value, facing);
            sending = true;
            Publish();
            try
            {
                var result = await gateway.SubmitAsync(intent, ct);
                if (board.MatchId != intent.MatchId) return;
                pending = result.Status == AttackStatus.Unknown ? result.CommandId : null;
                ClearSelection();
                message = result.Message;
            }
            finally
            {
                if (board.MatchId == intent.MatchId) { sending = false; Publish(); }
            }
        }
        public void ResolvePending(string matchId, AttackOutcome outcome)
        {
            if (board?.MatchId != matchId || pending == null || pending != outcome.CommandId) return;
            pending = null;
            message = outcome.Message;
            ClearSelection();
            Publish();
        }
        private void Publish() => PreviewChanged?.Invoke(Current);
    }
}
