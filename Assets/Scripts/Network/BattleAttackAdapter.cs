using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Auxilia.Battle;
using UnityEngine;

public sealed class BattleAttackAdapter : IAttackGateway, IDisposable
{
    [Serializable] private class Catalog { public Definition[] items; }
    [Serializable] private class Definition { public string id; public Skill[] attacks, alternateAttacks; }
    [Serializable] private class Skill { public string name; public int cost; public Offset[] pattern; }
    [Serializable] private class Offset { public int x, y; }

    private readonly BattleConnector connector;
    private readonly string self;
    private string parsedJson;
    private readonly Dictionary<string, Definition> catalog = new();
    public event Action<AttackBoard> BoardChanged;
    public event Action<string, AttackOutcome> PendingResolved
    {
        add => connector.AttackResolved += value;
        remove => connector.AttackResolved -= value;
    }
    public BattleAttackAdapter(BattleConnector connector, string playerId)
    {
        this.connector = connector;
        self = playerId;
        connector.Data.Changed += OnChanged;
    }
    public AttackBoard ReadBoard()
    {
        var state = connector.Data.State;
        if (state == null) return null;
        string json = connector.Data.Definitions?.DefinitionsJson;
        if (parsedJson != json)
        {
            catalog.Clear();
            if (!string.IsNullOrEmpty(json))
                foreach (var def in JsonUtility.FromJson<Catalog>("{\"items\":" + json + "}").items)
                    catalog[def.id] = def;
            parsedJson = json;
        }
        var actors = state.Characters.Select(c =>
        {
            catalog.TryGetValue(c.DefinitionId, out var def);
            bool alternate = (c.Wriggling || c.CombatStance) && def?.alternateAttacks?.Length > 0;
            var skills = (alternate ? def.alternateAttacks : def?.attacks) ?? Array.Empty<Skill>();
            return new AttackActor(c.Id, c.OwnerId, c.DefinitionId, c.Hp, new Cell(c.Position.X, c.Position.Y),
                alternate, skills.Select(s => new AttackSkill(s.name, s.cost, s.pattern.Select(p => new Cell(p.x, p.y)))));
        });
        bool myTurn = state.Started && !state.Finished && state.Phase == "action" && state.TurnPlayerId == self;
        return new AttackBoard(state.MatchId, state.Revision, self, myTurn, state.Players.Count > 1 && state.Players[1].Id == self,
            actors, connector.PendingAttackId(state.MatchId));
    }
    private ulong? lastRevision;
    private string lastMatch;
    private void OnChanged(string type)
    {
        var state = connector.Data.State;
        if (state == null || (lastMatch == state.MatchId && lastRevision == state.Revision &&
            type != BattleDataForOnline.DefinitionsChangedType)) return;
        lastMatch = state.MatchId;
        lastRevision = state.Revision;
        BoardChanged?.Invoke(ReadBoard());
    }
    public Task<AttackOutcome> SubmitAsync(AttackIntent intent, CancellationToken ct) => connector.SendAttack(intent, ct);
    public void Dispose() => connector.Data.Changed -= OnChanged;
}
