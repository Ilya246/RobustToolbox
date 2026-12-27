// Mono Start
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Dynamics;

namespace Robust.Shared.Physics;

internal sealed class PreparedFixtures
{
    private (Vector2[] Input, PolygonShape Hull)?[] _polygons;

    private PreparedFixtures(int count)
    {
        _polygons = new (Vector2[], PolygonShape)?[count];
    }

    public static PreparedFixtures? Create(FixturesComponent source)
    {
        if (source.FixtureCount is < 1 or > 8)
            return null;

        var prepared = new PreparedFixtures(source.FixtureCount);
        var i = 0;
        foreach (var (_, fixture) in source.Fixtures)
        {
            if (fixture.Shape is PolygonShape polygon)
            {
                if (polygon.VertexCount is < 3 or > PhysicsConstants.MaxPolygonVertices)
                    return null;

                var input = polygon.Vertices.AsSpan().ToArray();
                var hull = new PolygonShape(polygon.Radius);
                if (!hull.Set(input, input.Length))
                    return null;

                prepared._polygons[i] = (input, hull);
            }
            else if (fixture.Shape is not PhysShapeCircle)
                return null;

            i++;
        }

        return prepared;
    }

    public bool TryCopy(FixturesComponent source, FixturesComponent target)
    {
        if (source.FixtureCount != _polygons.Length || target.FixtureCount != 0 || !source.Networked)
            return false;

        var i = 0;
        foreach (var (_, fixture) in source.Fixtures)
        {
            if (_polygons[i++] is { } polygon)
            {
                if (fixture.Shape is not PolygonShape shape ||
                    BitConverter.SingleToInt32Bits(shape.Radius) != BitConverter.SingleToInt32Bits(polygon.Hull.Radius) ||
                    !MemoryMarshal.AsBytes(shape.Vertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(polygon.Input.AsSpan())))
                    return false;
            }
            else if (fixture.Shape is not PhysShapeCircle)
                return false;
        }

        target.NetSyncEnabled = source.NetSyncEnabled;
        target.Fixtures.EnsureCapacity(source.FixtureCount);
        i = 0;
        foreach (var (id, fixture) in source.Fixtures)
        {
            IPhysShape shape;
            if (_polygons[i++] is { } polygon)
                shape = new PolygonShape(polygon.Hull);
            else
            {
                var circle = (PhysShapeCircle) fixture.Shape;
                shape = new PhysShapeCircle(circle.Radius, circle.Position);
            }

            target.Fixtures.Add(id, new Fixture(shape, fixture.CollisionLayer, fixture.CollisionMask,
                fixture.Hard, fixture.Density, fixture.Friction, fixture.Restitution));
        }

        return true;
    }
}
// Mono End
