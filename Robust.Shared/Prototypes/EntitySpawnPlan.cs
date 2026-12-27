using Robust.Shared.GameObjects;
using Robust.Shared.Physics; // Mono
using Robust.Shared.Serialization;

namespace Robust.Shared.Prototypes;

/// <summary>
/// Data needed to spawn a specific <see cref="EntityPrototype"/>.
/// </summary>
internal sealed class EntitySpawnPlan
{
    /// <summary>
    /// The registry this plan was built from.
    /// </summary>
    public readonly ComponentRegistry Source;

    /// <summary>
    /// Component registrations in the same order as the prototype's components.
    /// </summary>
    public readonly ComponentRegistration[] Registrations;

    /// <summary>
    /// The prototype's data for each component in the same order as the prototype's components.
    /// </summary>
    public readonly IComponent[] Data;

    /// <summary>
    /// Serialization methods for each component.
    /// </summary>
    public readonly ISerializationGenerated?[] Generated;

    public readonly bool[] NoNetSync;

    // Mono Start
    private const int PrepareAfter = 8;
    private int _serverSpawns;
    private ushort[]? _netIds;
    internal PreparedFixtures? Fixtures;

    internal bool PrepareServerSpawn()
    {
        if (_serverSpawns >= PrepareAfter || ++_serverSpawns != PrepareAfter)
            return false;

        var count = 0;
        foreach (var registration in Registrations)
        {
            if (registration.NetID != null)
                count++;
        }

        if (count > 128)
            return true;

        var ids = new ushort[count];
        var index = 0;
        foreach (var registration in Registrations)
        {
            if (registration.NetID is { } id)
                ids[index++] = id;
        }

        _netIds = ids;
        return true;
    }

    internal bool MatchesRegistry()
    {
        if (Source.Count != Registrations.Length)
            return false;

        var i = 0;
        foreach (var (name, entry) in Source)
        {
            if (Registrations[i].Name != name || Data[i] != entry.Component)
                return false;

            i++;
        }

        return true;
    }

    internal ushort[]? GetNetIds() => _netIds != null && MatchesRegistry() ? _netIds : null;

    public int NetComponentCapacity { get; private set; }

    public void RecordNetComponentCount(int count)
    {
        if (count <= Registrations.Length + 2 && count <= 128)
            NetComponentCapacity = NetComponentTable.CapacityFor(count);
    }
    // Mono End

    /// <summary>
    /// The archetype changes when spawning this prototype on a new entity.
    /// </summary>
    public int[]? ArchetypeFrom;

    /// <inheritdoc cref="ArchetypeFrom"/>
    public int[]? ArchetypeTo;

    public EntitySpawnPlan(ComponentRegistry source, IComponentFactory factory)
    {
        Source = source;
        var count = source.Count;
        Registrations = new ComponentRegistration[count];
        Data = new IComponent[count];
        Generated = new ISerializationGenerated?[count];
        NoNetSync = new bool[count];

        var i = 0;
        foreach (var (name, entry) in source)
        {
            Registrations[i] = factory.GetRegistration(name);
            Data[i] = entry.Component;
            if (entry.Component is ISerializationGenerated generated && entry.Component.GetType() == Registrations[i].Type)
                Generated[i] = generated;
            NoNetSync[i] = !entry.Component.NetSyncEnabled;
            i++;
        }
    }
}
