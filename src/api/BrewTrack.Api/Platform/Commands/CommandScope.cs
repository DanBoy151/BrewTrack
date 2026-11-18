using System.Text.Json.Nodes;

namespace BrewTrack.Api.Platform.Commands;

/// <summary>What a handler is given: the command id, the time, a way to record audit rows and a way to raise warnings.</summary>
public sealed class CommandScope(Guid commandId, string commandName, DateTimeOffset at, IAuditStore store)
{
    private readonly List<Warning> _warnings = [];

    public Guid CommandId { get; } = commandId;

    public string CommandName { get; private set; } = commandName;

    public DateTimeOffset At { get; } = at;

    /// <summary>Set when this command reverses another (an undo, or a redo which is an undo of an undo).</summary>
    public Guid? UndoOf { get; private set; }

    public IReadOnlyList<Warning> Warnings => _warnings;

    public void Warn(Warning warning) => _warnings.Add(warning);

    public void MarkAsUndoOf(Guid targetCommandId) => UndoOf = targetCommandId;

    /// <summary>Writes one audit row. All rows from one command share the command id.</summary>
    public void Record(string entityType, Guid entityId, string action, JsonNode? before, JsonNode? after) =>
        store.Add(new AuditRecord(0, At, CommandId, UndoOf, CommandName, entityType, entityId, action, before, after));
}
