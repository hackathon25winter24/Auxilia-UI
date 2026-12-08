using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Auxilia.Battle
{
    public sealed class AttackSkill
    {
        public string Name { get; }
        public int Cost { get; }
        public IReadOnlyList<Cell> Pattern { get; }
        public AttackSkill(string name, int cost, IEnumerable<Cell> pattern)
        {
            Name = name;
            Cost = cost;
            Pattern = Array.AsReadOnly(pattern.ToArray());
        }
    }

    public sealed class AttackActor
    {
        public readonly string Id, Owner, Definition;
        public readonly int Hp;
        public readonly Cell Position;
        public readonly bool Alternate;
        public IReadOnlyList<AttackSkill> Skills { get; }
        public AttackActor(string id, string owner, string definition, int hp, Cell position, bool alternate, IEnumerable<AttackSkill> skills)
        {
            Id = id;
            Owner = owner;
            Definition = definition;
            Hp = hp;
            Position = position;
            Alternate = alternate;
            Skills = Array.AsReadOnly(skills.ToArray());
        }
    }

    public sealed class AttackBoard
    {
        public const int Width = 8, Height = 5;
        public readonly string MatchId, Self, PendingCommandId;
        public readonly ulong Revision;
        public readonly bool MyTurn, SecondPlayer;
        public IReadOnlyList<AttackActor> Actors { get; }
        public AttackBoard(string matchId, ulong revision, string self, bool myTurn, bool secondPlayer,
            IEnumerable<AttackActor> actors, string pendingCommandId)
        {
            MatchId = matchId;
            Revision = revision;
            Self = self;
            MyTurn = myTurn;
            SecondPlayer = secondPlayer;
            Actors = Array.AsReadOnly(actors.ToArray());
            PendingCommandId = pendingCommandId;
        }
    }

    public sealed class AttackIntent
    {
        public readonly string MatchId, ActorId;
        public readonly ulong Revision;
        public readonly int Skill;
        public readonly Cell Target, Facing;
        public AttackIntent(string match, ulong revision, string actor, int skill, Cell target, Cell facing)
        {
            MatchId = match;
            Revision = revision;
            ActorId = actor;
            Skill = skill;
            Target = target;
            Facing = facing;
        }
    }

    public enum AttackStatus { Applied, Rejected, Stale, Unknown }
    public readonly struct AttackOutcome
    {
        public readonly AttackStatus Status;
        public readonly string CommandId, Message;
        public AttackOutcome(AttackStatus status, string id, string message)
        {
            Status = status;
            CommandId = id;
            Message = message;
        }
    }
    public interface IAttackGateway
    {
        Task<AttackOutcome> SubmitAsync(AttackIntent intent, CancellationToken ct);
    }
}
