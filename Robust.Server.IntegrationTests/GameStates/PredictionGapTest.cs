// Mono Start
using System.Numerics;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.GameStates;
using Robust.Client.Timing;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting;
using Is = Robust.UnitTesting.Is;

namespace Robust.Server.IntegrationTests.GameStates;

public sealed class PredictionGapTest : RobustIntegrationTest
{
    [Test]
    public async Task PingJitterNearRoundingBoundaryKeepsPredictionLead()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;
        await RunTicksSync(server, client, 10);
        await server.WaitPost(() =>
        {
            var map = server.System<SharedMapSystem>().CreateMap();
            var uid = server.EntMan.SpawnAttachedTo(null, new EntityCoordinates(map, Vector2.Zero));
            var session = server.PlayerMan.Sessions.First();
            server.PlayerMan.SetAttachedEntity(session, uid);
            server.PlayerMan.JoinGame(session);
        });
        await RunTicksSync(server, client, 20);
        var timing = client.ResolveDependency<IClientGameTiming>();
        var previous = client.CfgMan.GetCVar(CVars.NetPredictLagBias);
        var lead = await SetPing(2.06f);
        Assert.That(await SetPing(1.92f), Is.EqualTo(lead));
        var lastTarget = timing.CurTick;
        Assert.That(await SetPing(1.70f), Is.EqualTo(lead - 1));
        await client.WaitAssertion(() =>
        {
            client.CfgMan.SetCVar(CVars.NetPredictLagBias, previous);
            Assert.That(timing.CurTick, Is.EqualTo(lastTarget));
            var transforms = client.System<TransformSystem>();
            var local = client.PlayerMan.LocalEntity!.Value;
            transforms.SetLocalPosition(local, Vector2.UnitX);
            transforms.FrameUpdate(0f);
            Assert.That(client.Transform(local).LocalPosition, Is.EqualTo(Vector2.UnitX));
        });

        async Task<uint> SetPing(float ticks)
        {
            await client.WaitPost(() => client.CfgMan.SetCVar(CVars.NetPredictLagBias, ticks / timing.TickRate));
            await RunTicksSync(server, client, 1);
            return timing.CurTick.Value - timing.LastProcessedTick.Value;
        }
    }

#if DEBUG
    [Test]
    public async Task StallHoldsEndpointAndGapRestoresServerPosition()
    {
        await using var pair = await StartConnectedPair();
        var (client, server) = pair;
        await RunTicksSync(server, client, 10);
        var timing = client.ResolveDependency<IClientGameTiming>();
        var states = (ClientGameStateManager) client.ResolveDependency<IClientGameStateManager>();
        var transforms = client.System<TransformSystem>();
        NetEntity player = default;
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(CVars.NetPvsAsync, false);
            var map = server.System<SharedMapSystem>().CreateMap();
            var uid = server.EntMan.SpawnAttachedTo(null, new EntityCoordinates(map, Vector2.Zero));
            player = server.EntMan.GetNetEntity(uid);
            var session = server.PlayerMan.Sessions.First();
            server.PlayerMan.SetAttachedEntity(session, uid);
            server.PlayerMan.JoinGame(session);
        });
        await RunTicksSync(server, client, 20);
        await client.WaitRunTicks(states.GetApplicableStateCount());
        var lastReal = timing.LastRealTick;
        var local = client.EntMan.GetEntity(player);
        var xform = client.Transform(local);
        await client.WaitAssertion(() =>
        {
            Assert.That(states.PredictionNeedsResetting, Is.True);
            states.DropStates = true;
            transforms.SetLocalPosition(local, Vector2.UnitX, xform);
            Render(0.6, 0.6f);
        });
        await RunTicksSync(server, client, 3);
        await client.WaitAssertion(() =>
        {
            Assert.That(timing.LastRealTick, Is.EqualTo(lastReal));
            Render(1.2, 1f);
            Render(0.1, 1f);
            states.DropStates = false;
        });
        await RunTicksSync(server, client, 1);
        await client.WaitAssertion(() =>
        {
            Assert.That(timing.LastRealTick, Is.EqualTo(lastReal));
            Assert.That(timing.LastProcessedTick, Is.GreaterThan(lastReal));
            Assert.That(xform.LocalPosition, Is.EqualTo(Vector2.Zero));
            Assert.That(xform.NextPosition, Is.Null);
        });
        await RunTicksSync(server, client, 10);
        Assert.That(timing.LastRealTick, Is.GreaterThan(lastReal));

        void Render(double fraction, float expected)
        {
            timing.TickRemainder = timing.TickPeriod * fraction;
            transforms.FrameUpdate(0f);
            timing.TickRemainder = TimeSpan.Zero;
            Assert.That(xform.LocalPosition.X, Is.EqualTo(expected).Within(0.001));
        }
    }
#endif
}
// Mono End
