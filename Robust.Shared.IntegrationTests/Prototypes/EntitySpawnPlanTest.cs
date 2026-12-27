// Mono Start
using System.Numerics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Server;

namespace Robust.Shared.IntegrationTests.Prototypes;

[TestFixture]
internal sealed class EntitySpawnPlanTest
{
    private const string Prototype = "SpawnPlanTest";

    private static ISimulation CreateSimulation()
    {
        return RobustServerSimulation.NewSimulation()
            .RegisterDependencies(deps => deps.Register<IGameTiming, GameTiming>(true))
            .RegisterComponents(factory =>
            {
                factory.RegisterClass<SpawnPlanMarkerComponent>();
                factory.RegisterClass<SpawnPlanExtraComponent>();
            })
            .RegisterPrototypes(prototypes => prototypes.LoadString("""
                - type: entity
                  id: SpawnPlanTest
                  components:
                  - type: SpawnPlanMarker
                    value: 42
                """))
            .InitializeInstance();
    }

    [Test]
    public void WarmSpawnsConstructAndInjectBeforeAdd()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        var factory = sim.Resolve<IComponentFactory>();
        var prototype = sim.Resolve<IPrototypeManager>().Index<EntityPrototype>(Prototype);
        prototype.Components.Add("SpawnPlanExtra", new(new SpawnPlanExtraComponent()));
        var clocks = new List<IGameTiming>();
        entities.ComponentAdded += args =>
        {
            if (args.BaseArgs.Component is SpawnPlanExtraComponent extra)
                clocks.Add(extra.Timing);
        };

        var first = entities.CreateEntityUninitialized(Prototype);
        entities.GetComponent<SpawnPlanMarkerComponent>(first).RuntimeValues.Add(1);
        var second = entities.CreateEntityUninitialized(Prototype);
        var timing = sim.Resolve<IGameTiming>();
        Assert.That(clocks, Is.EqualTo(new[] { timing, timing }));
        Assert.That(entities.GetComponent<SpawnPlanMarkerComponent>(second).RuntimeValues, Is.Empty);
        Assert.That(factory.GetRegistration("SpawnPlanMarker").SpawnInjection, Is.EqualTo(ComponentRegistration.InjectionMode.Empty));
        Assert.That(factory.GetRegistration("SpawnPlanExtra").SpawnInjection, Is.EqualTo(ComponentRegistration.InjectionMode.Required));
        Assert.That(factory.GetRegistration("SpawnPlanMarker").SpawnConstructor, Is.Not.Null);
        Assert.That(factory.GetRegistration("SpawnPlanExtra").SpawnConstructor, Is.Null);
    }

    [Test]
    public void PreparedSpawnsKeepDeletedComponentsIsolated()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        var prototype = sim.Resolve<IPrototypeManager>().Index<EntityPrototype>(Prototype);
        var polygon = new PolygonShape(0.04f);
        polygon.SetAsBox(0.3f, 0.5f, new Vector2(0.05f, 0.1f), 0.6f);
        var fixtures = new FixturesComponent();
        fixtures.Fixtures.Add("hit", new Fixture(polygon, 1, 2, false, 3, 0.4f, 0.2f));
        fixtures.Fixtures.Add("sound", new Fixture(new PhysShapeCircle(1.5f, Vector2.One), 4, 8, false));
        prototype.Components.Add("Fixtures", new(fixtures));
        prototype.Components.Add("SpawnPlanExtra", new(new SpawnPlanExtraComponent()));
        var first = entities.CreateEntityUninitialized(Prototype);
        var expected = entities.GetComponent<FixturesComponent>(first).Fixtures["hit"];
        var expectedShape = (PolygonShape) expected.Shape;
        for (var i = 0; i < 16; i++)
            entities.DeleteEntity(entities.CreateEntityUninitialized(Prototype));
        Assert.That(prototype.CachedLoadPlan!.Fixtures, Is.Not.Null);

        var old = entities.CreateEntityUninitialized(Prototype);
        var oldNet = entities.GetNetEntity(old);
        var previous = entities.GetComponent<SpawnPlanMarkerComponent>(old);
        var oldFixtures = entities.GetComponent<FixturesComponent>(old);
        var oldShape = (PolygonShape) oldFixtures.Fixtures["hit"].Shape;
        previous.RuntimeValues.Add(1);
        entities.RemoveComponentDeferred<SpawnPlanMarkerComponent>(old);
        entities.DeleteEntity(old);
        var current = entities.CreateEntityUninitialized(Prototype);
        var marker = entities.GetComponent<SpawnPlanMarkerComponent>(current);
        var fresh = entities.GetComponent<FixturesComponent>(current);
        var hit = fresh.Fixtures["hit"];
        var shape = (PolygonShape) hit.Shape;
        oldShape.SetAsBox(10, 10);
        previous.Value = -1;
        Assert.Multiple(() =>
        {
            Assert.That(current, Is.Not.EqualTo(old));
            Assert.That(entities.GetNetEntity(current), Is.Not.EqualTo(oldNet));
            Assert.That(entities.TryGetEntity(oldNet, out _), Is.False);
            Assert.That(previous.Deleted, Is.True);
            Assert.That(marker, Is.Not.SameAs(previous));
            Assert.That(marker.Value, Is.EqualTo(42));
            Assert.That(marker.HookOwner, Is.EqualTo(current));
            Assert.That(marker.RuntimeValues, Is.Empty);
            Assert.That(entities.GetComponent<SpawnPlanExtraComponent>(current).Timing, Is.SameAs(sim.Resolve<IGameTiming>()));
            Assert.That(hit, Is.Not.SameAs(expected));
            Assert.That(hit.Equivalent(expected), Is.True);
            Assert.That(hit.Friction, Is.EqualTo(expected.Friction));
            Assert.That(hit.Restitution, Is.EqualTo(expected.Restitution));
            Assert.That(hit.Contacts, Is.Not.SameAs(expected.Contacts));
            Assert.That(shape.Vertices, Is.EqualTo(expectedShape.Vertices));
            Assert.That(shape.Normals, Is.EqualTo(expectedShape.Normals));
            Assert.That(shape.Centroid, Is.EqualTo(expectedShape.Centroid));
            Assert.That(shape.Radius, Is.EqualTo(expectedShape.Radius));
            Assert.That(shape.Vertices, Is.Not.SameAs(expectedShape.Vertices));
            Assert.That(shape.Normals, Is.Not.SameAs(expectedShape.Normals));
            Assert.That(fresh.Fixtures["sound"].Shape, Is.Not.SameAs(oldFixtures.Fixtures["sound"].Shape));
            Assert.That(fresh.Fixtures["sound"].Shape, Is.EqualTo(fixtures.Fixtures["sound"].Shape));
        });

        polygon.SetAsBox(2f, 3f);
        var changed = entities.CreateEntityUninitialized(Prototype);
        var changedShape = entities.GetComponent<FixturesComponent>(changed).Fixtures["hit"].Shape;
        var transform = new Transform(0f);
        Assert.That(changedShape.ComputeAABB(transform, 0), Is.EqualTo(polygon.ComputeAABB(transform, 0)));
        Assert.That(shape.Vertices, Is.EqualTo(expectedShape.Vertices));
    }

    [Test]
    public void ChangedFixtureKindFallsBackBeforeCopyingAnyFixtures()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        var prototype = sim.Resolve<IPrototypeManager>().Index<EntityPrototype>(Prototype);
        var fixtures = new FixturesComponent { NetSyncEnabled = false };
        fixtures.Fixtures.Add("first", new Fixture(new PhysShapeAabb(), 1, 2, true));
        fixtures.Fixtures.Add("last", new Fixture(new PhysShapeCircle(1f), 3, 4, false));
        prototype.Components.Add("Fixtures", new(fixtures));
        for (var i = 0; i < 10; i++)
            entities.CreateEntityUninitialized(Prototype);

        var edge = new EdgeShape(Vector2.Zero, Vector2.One);
        fixtures.Fixtures.Remove("last");
        fixtures.Fixtures.Add("last", new Fixture(edge, 5, 6, true));
        var target = new FixturesComponent();
        Assert.That(prototype.CachedLoadPlan!.Fixtures!.TryCopy(fixtures, target), Is.False);
        Assert.That(target.Fixtures, Is.Empty);
        Assert.That(target.NetSyncEnabled, Is.True);
        var uid = entities.CreateEntityUninitialized(Prototype);
        var copy = entities.GetComponent<FixturesComponent>(uid);
        Assert.That(copy.NetSyncEnabled, Is.False);
        Assert.That(copy.Fixtures["first"].Shape, Is.TypeOf<PolygonShape>());
        Assert.That(copy.Fixtures["last"].Shape, Is.TypeOf<EdgeShape>());
        Assert.That(copy.Fixtures["last"].Shape, Is.Not.SameAs(edge));
        Assert.That(copy.Fixtures["last"].CollisionMask, Is.EqualTo(6));
    }

    [Test]
    public void DegenerateHullIsNeverPrepared()
    {
        var shape = new PolygonShape();
        shape.SetAsBox(0.5f, 0.005f);
        var fixtures = new FixturesComponent();
        fixtures.Fixtures.Add("thin", new Fixture(shape, 1, 1, true));
        Assert.That(PreparedFixtures.Create(fixtures), Is.Null);
    }

    [Test]
    public void ReplacingAnEntryInvalidatesPreparedComponents()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        var prototype = sim.Resolve<IPrototypeManager>().Index<EntityPrototype>(Prototype);
        for (var i = 0; i < 10; i++)
            entities.CreateEntityUninitialized(Prototype);
        var previous = prototype.CachedLoadPlan;
        prototype.Components["SpawnPlanMarker"] = new(new SpawnPlanMarkerComponent { Value = 93 });
        var uid = entities.CreateEntityUninitialized(Prototype);
        Assert.That(prototype.CachedLoadPlan, Is.Not.SameAs(previous));
        Assert.That(entities.GetComponent<SpawnPlanMarkerComponent>(uid).Value, Is.EqualTo(93));
    }

    [Test]
    public void SameSizeRegistryChangeDuringAddKeepsCurrentTickMembership()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        var proto = sim.Resolve<IPrototypeManager>().Index<EntityPrototype>(Prototype);
        for (var i = 0; i < 16; i++)
            entities.CreateEntityUninitialized(Prototype);
        Assert.That(proto.CachedLoadPlan!.GetNetIds(), Is.Not.Null);
        entities.ComponentAdded += args =>
        {
            if (args.BaseArgs.Component is not SpawnPlanMarkerComponent)
                return;
            proto.Components.Remove("SpawnPlanMarker");
            proto.Components.Add("SpawnPlanExtra", new(new SpawnPlanExtraComponent()));
            entities.AddComponent<SpawnPlanExtraComponent>(args.BaseArgs.Owner);
        };
        var uid = entities.CreateEntityUninitialized(Prototype);
        Assert.That(entities.GetComponent<SpawnPlanMarkerComponent>(uid).CreationTick, Is.EqualTo(sim.Resolve<IGameTiming>().CurTick));
        Assert.That(entities.GetComponent<SpawnPlanExtraComponent>(uid).CreationTick, Is.EqualTo(GameTick.Zero));
    }

    [Test]
    public void TransientComponentDoesntInflateNextSpawn()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        entities.ComponentAdded += AddThenRemove;
        var first = entities.CreateEntityUninitialized(Prototype);
        entities.ComponentAdded -= AddThenRemove;
        var second = entities.CreateEntityUninitialized(Prototype);
        var firstNet = entities.GetComponent<MetaDataComponent>(first).NetComponents;
        var secondNet = entities.GetComponent<MetaDataComponent>(second).NetComponents;
        var natural = new Dictionary<ushort, IComponent>();
        foreach (var (id, component) in firstNet)
            natural.Add(id, component);

        Assert.That(firstNet.Capacity, Is.GreaterThan(natural.Capacity));
        Assert.That(secondNet.Keys, Is.EqualTo(firstNet.Keys));
        Assert.That(secondNet.Capacity, Is.EqualTo(natural.Capacity));

        void AddThenRemove(AddedComponentEventArgs args)
        {
            if (args.BaseArgs.Component is not SpawnPlanMarkerComponent)
                return;

            entities.AddComponent<SpawnPlanExtraComponent>(args.BaseArgs.Owner);
            entities.RemoveComponent<SpawnPlanExtraComponent>(args.BaseArgs.Owner);
        }
    }

    [Test]
    public void OnlyPrototypeComponentsHaveTicksCleared()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        var tick = sim.Resolve<IGameTiming>().CurTick;
        Assert.That(tick, Is.Not.EqualTo(GameTick.Zero));
        entities.ComponentAdded += args =>
        {
            if (args.BaseArgs.Component is SpawnPlanMarkerComponent)
                entities.AddComponent<SpawnPlanExtraComponent>(args.BaseArgs.Owner);
        };

        var first = entities.CreateEntityUninitialized(Prototype);
        for (var i = 0; i < 8; i++)
            entities.CreateEntityUninitialized(Prototype);
        var second = entities.CreateEntityUninitialized(Prototype);
        var overrides = new ComponentRegistry
        {
            ["SpawnPlanMarker"] = new(new SpawnPlanMarkerComponent { Value = 99 }),
        };
        var overridden = entities.CreateEntityUninitialized(Prototype, overrides);
        foreach (var uid in new[] { first, second, overridden })
        {
            var marker = entities.GetComponent<SpawnPlanMarkerComponent>(uid);
            var extra = entities.GetComponent<SpawnPlanExtraComponent>(uid);
            Assert.That(marker.Value, Is.EqualTo(uid == overridden ? 99 : 42));
            Assert.That(marker.CreationTick, Is.EqualTo(GameTick.Zero));
            Assert.That(marker.LastModifiedTick, Is.EqualTo(GameTick.Zero));
            Assert.That(extra.CreationTick, Is.EqualTo(tick));
            Assert.That(extra.LastModifiedTick, Is.EqualTo(tick));
        }
    }

    [Test]
    public void CapacityHintRequiresSameRegistryAndNoOverrides()
    {
        var sim = CreateSimulation();
        var entities = sim.Resolve<IEntityManager>();
        var prototype = sim.Resolve<IPrototypeManager>().Index<EntityPrototype>(Prototype);
        prototype.Components.Add("SpawnPlanExtra", new(new SpawnPlanExtraComponent()));
        var initialCapacities = new List<int>();
        entities.EntityAdded += ent => initialCapacities.Add(ent.Comp.NetComponents.Capacity);

        var first = entities.CreateEntityUninitialized(Prototype);
        var capacity = entities.GetComponent<MetaDataComponent>(first).NetComponents.Capacity;
        entities.CreateEntityUninitialized(Prototype);
        entities.CreateEntityUninitialized(Prototype, new ComponentRegistry());
        prototype.Components = new ComponentRegistry
        {
            ["SpawnPlanMarker"] = new(new SpawnPlanMarkerComponent { NetSyncEnabled = false }),
        };
        var replaced = entities.CreateEntityUninitialized(Prototype);

        Assert.That(initialCapacities, Is.EqualTo(new[] { 0, capacity, 0, 0 }));
        Assert.That(entities.HasComponent<SpawnPlanExtraComponent>(replaced), Is.False);
        Assert.That(entities.GetComponent<SpawnPlanMarkerComponent>(replaced).NetSyncEnabled, Is.False);
        Assert.That(entities.GetComponent<MetaDataComponent>(replaced).NetComponents, Has.Count.EqualTo(2));
    }
}

[NetworkedComponent]
internal sealed partial class SpawnPlanMarkerComponent : Component, ISerializationHooks
{
    [DataField] public int Value;
    public List<int> RuntimeValues = [];
    public EntityUid HookOwner;

    void ISerializationHooks.AfterDeserialization()
    {
#pragma warning disable CS0618
        HookOwner = Owner;
#pragma warning restore CS0618
    }
}

[NetworkedComponent]
internal sealed partial class SpawnPlanExtraComponent : Component
{
    [Dependency] public IGameTiming Timing = default!;
}
// Mono End
