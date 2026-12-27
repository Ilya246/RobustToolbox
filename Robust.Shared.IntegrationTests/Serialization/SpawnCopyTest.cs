// Mono Start
using NUnit.Framework;
using Robust.Shared.IoC;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Robust.UnitTesting.Shared.Serialization;

internal sealed partial class SpawnCopyTest : OurSerializationTest
{
    [DataDefinition]
    public sealed partial class Value : ISerializationHooks
    {
        [DataField] public int Number;
        public int Hooks;

        void ISerializationHooks.AfterDeserialization() => Hooks++;
    }

    [DataDefinition]
    public sealed partial class Wrapper
    {
        [DataField] public Value Nested = new();
        [DataField] public List<Value> Values = new();
    }

    private sealed class Creator : ITypeCopyCreator<Value>, ITypeCopyCreator<Value[]>
    {
        public Value CreateCopy(ISerializationManager serializationManager, Value source, IDependencyCollection dependencies,
            SerializationHookContext hookCtx, ISerializationContext? context = null) => new() { Number = source.Number + 1 };

        public Value[] CreateCopy(ISerializationManager serializationManager, Value[] source, IDependencyCollection dependencies,
            SerializationHookContext hookCtx, ISerializationContext? context = null) => [..source];
    }

    [Test]
    public void LateRegistrationAndNestedHooks()
    {
        var context = new EntityDiffContext(Serialization);
        var provider = context.SerializerProvider;
        var source = new Wrapper { Nested = new Value { Number = 17 }, Values = [new Value { Number = 7 }] };
        var ordinary = Serialization.CreateCopy(source, context, notNullableOverride: true);
        Assert.That(ordinary.Nested.Number, Is.EqualTo(17));
        Assert.That(ordinary.Nested.Hooks, Is.EqualTo(1));
        Assert.That(ordinary.Values[0], Is.Not.SameAs(source.Values[0]));
        Assert.That(provider.TryGetCopierOrCreator<Value[]>(out _, out _), Is.False);

        var creator = new Creator();
        provider.RegisterSerializer(creator);
        provider.RegisterSerializer(typeof(ListSerializers<>));
        Assert.That(provider.TryGetCopierOrCreator<Value[]>(out _, out var arrayCreator), Is.True);
        Assert.That(arrayCreator, Is.SameAs(creator));
        Assert.That(provider.TryGetCopierOrCreator<List<Value>>(out var copier, out _), Is.True);
        Assert.That(copier, Is.TypeOf<ListSerializers<Value>>());
        var copy = Serialization.CreateCopy(source, context, notNullableOverride: true);
        Assert.That(copy.Nested.Number, Is.EqualTo(18));
        Assert.That(copy.Nested.Hooks, Is.EqualTo(1));
        Assert.That(copy.Values[0].Number, Is.EqualTo(7));
        Assert.That(copy.Values[0].Hooks, Is.EqualTo(1));
        Assert.That(Serialization.CreateCopy(source, context, skipHook: true, notNullableOverride: true).Nested.Hooks, Is.Zero);
        Assert.That(Serialization.CreateCopy(source, notNullableOverride: true).Nested.Number, Is.EqualTo(17));
    }
}
// Mono End
