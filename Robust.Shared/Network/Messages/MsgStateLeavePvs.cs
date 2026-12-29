using System.Collections.Generic;
using Lidgren.Network;
using Robust.Shared.GameObjects;
using System.IO; // Mono
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

#nullable disable

namespace Robust.Shared.Network.Messages;

/// <summary>
///     Message containing a list of entities that have left a clients view.
/// </summary>
/// <remarks>
///     These messages are only sent if PVS is enabled. These messages are sent separately from the main game state.
/// </remarks>
public sealed class MsgStateLeavePvs : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Entity;

    public List<NetEntity> Entities = new();
    public List<NetEntity> ChunkEntities = new();
    public GameTick Tick;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        // Mono Start
        Tick = new GameTick(ReadValue(buffer));
        ReadEntities(buffer, Entities);
        ReadEntities(buffer, ChunkEntities);
    }

    private static uint ReadValue(NetIncomingMessage buffer)
    {
        var start = buffer.PositionInBytes;
        if (!buffer.ReadVariableUInt32(out var value) || buffer.PositionInBytes - start > 5)
            throw new InvalidDataException();
        return value;
    }

    private static void ReadEntities(NetIncomingMessage buffer, List<NetEntity> entities)
    {
        var count = (int) ReadValue(buffer);
        buffer.AssertAtLeastSize(count);
        entities.Clear();
        entities.EnsureCapacity(count);
        var id = 0;
        for (var i = 0; i < count; i++)
        {
            var delta = ReadValue(buffer);
            id = unchecked(id + ((int) (delta >> 1) ^ -(int) (delta & 1)));
            entities.Add(new NetEntity(id));
        }
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.WriteVariableUInt32(Tick.Value);
        WriteEntities(buffer, Entities);
        WriteEntities(buffer, ChunkEntities);
    }

    private static void WriteEntities(NetOutgoingMessage buffer, List<NetEntity> entities)
    {
        buffer.WriteVariableUInt32((uint) entities.Count);
        var previous = 0;
        foreach (var entity in entities)
        {
            buffer.WriteVariableInt32(unchecked(entity.Id - previous));
            previous = entity.Id;
        }
    }
    // Mono End

    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableUnordered;
}
