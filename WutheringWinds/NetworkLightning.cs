using System.Collections.Generic;
using Assets.Scripts.Craft;
using Assets.Scripts.Multiplayer;
using FishNet.Transporting;
using Sg.WutheringWindsMod.Net;
using UnityEngine;

namespace Sg.WutheringWindsMod.Net
{
    internal sealed class PilotStorm
    {
        public AircraftScript Aircraft;
        public ushort Spawn;
        float cooldown = 5, warning = -1;

        public FlashKind? Step(float rate, float dt, double roll, WutheringWindsConfig config)
        {
            cooldown -= dt;
            if (!(rate > 0))
            {
                bool cancel = warning >= 0;
                warning = -1;
                return cancel ? FlashKind.Cancel : (FlashKind?)null;
            }
            if (cooldown > 0) return null;
            if (warning < 0)
            {
                if (roll >= 1 - System.Math.Exp(-rate * dt)) return null;
                warning = config.StrikeWarningSec;
                if (warning > 0) return FlashKind.Charge;
            }
            else if ((warning -= dt) > 0) return null;
            warning = -1;
            cooldown = config.StrikeCooldownSec;
            return FlashKind.Player;
        }
    }
}

public partial class WutheringWinds
{
    readonly Dictionary<int, PilotStorm> pilotStorms = new Dictionary<int, PilotStorm>();
    readonly List<int> inactivePilots = new List<int>();
    readonly StormCellField hostField = new StormCellField();
    float pilotInterval, skyInterval = 4;

    // Use the same field window, cadence and rate for every human, including
    // the listen server. A remote pilot may be far outside the host's radar.
    void StepNetworkStorm(float dt)
    {
        if (!Synchronized || !cfg.Enabled)
        {
            pilotStorms.Clear();
            pilotInterval = 0;
            skyInterval = 4;
            return;
        }
        pilotInterval += dt;
        if (pilotInterval < 0.1f) return;
        float elapsed = Mathf.Min(pilotInterval, 0.5f);
        pilotInterval = 0;
        float time = flightLink.PhysicsTime;
        var players = Assets.Scripts.Game.Instance.NetworkGameManager.Players;
        int anchors = 0;
        Vector3 skyCenter = default;
        inactivePilots.Clear();
        foreach (int id in pilotStorms.Keys) inactivePilots.Add(id);
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (!p || p.IsNPC || p.InDesigner) continue;
            var pilot = p.FlightScenePlayer;
            if (pilot == null || pilot.IsUnloaded || pilot.IsLoadingCraft || pilot.IsRepositioning) continue;
            if (random.Next(++anchors) == 0) skyCenter = pilot.FramePosition + WeatherOffset;
            var ac = pilot.Aircraft;
            if (!ac || !ac.IsInitialized || !ac.MainCockpit || !ac.OrientedCenterOfMassRigidBodies || !(ac.NetworkAircraft is NetworkAircraftScript net) ||
                !net || net.PlayerId != p.PlayerId) continue;
            int id = p.PlayerId;
            inactivePilots.Remove(id);
            if (!pilotStorms.TryGetValue(id, out var state) || state.Aircraft != ac || state.Spawn != net.NetworkSpawnId)
                pilotStorms[id] = state = new PilotStorm { Aircraft = ac, Spawn = net.NetworkSpawnId };

            Vector3 pos = ac.Position + WeatherOffset;
            float clearance = Mathf.Min(ac.Altitude, ac.AltitudeAgl);
            float rate = 0;
            int index = -1;
            if (!ac.CriticallyDamaged && cfg.LightningEnabled && cfg.PlayerStrikeEnabled && clearance > 35)
            {
                hostField.Sync(pos, time, networkSeed, cfg);
                var sample = StormFieldSolver.Evaluate(pos, ac.Velocity, time, cfg, hostField, false,
                    Mathf.Max(0, ac.Altitude - clearance));
                rate = StormFieldSolver.ComputePlayerStrikeRatePerSecond(sample, clearance, cfg);
                index = sample.NearestCellIndex;
            }
            var kind = state.Step(rate, elapsed, random.NextDouble(), cfg);
            if (!kind.HasValue) continue;
            var cell = index >= 0 ? hostField.Cells[index] : default;
            Vector3 start = index >= 0 ? cell.AbsCenter : pos + Vector3.up * 1500;
            start.y = Mathf.Max(start.y, pos.y + 850);
            PublishFlash(new FlashV1
            {
                Kind = kind.Value, Player = id, Spawn = state.Spawn, Seed = random.Next(),
                Cell = cell.Seed, Start = start, End = pos
            });
        }
        foreach (int id in inactivePilots)
        {
            PublishFlash(new FlashV1 { Kind = FlashKind.Cancel, Player = id, Spawn = pilotStorms[id].Spawn });
            pilotStorms.Remove(id);
        }

        if (anchors == 0 || !cfg.LightningEnabled || cfg.Intensity <= 0 || cfg.AmbientStrikeRate <= 0 ||
            (skyInterval -= elapsed) > 0) return;
        skyInterval = StormFieldSolver.ComputeAmbientBoltInterval(cfg, (float)random.NextDouble());
        hostField.Sync(skyCenter, time, networkSeed, cfg);
        if (hostField.Count == 0) return;
        var sky = hostField.Cells[random.Next(hostField.Count)];
        PublishFlash(new FlashV1
        {
            Kind = FlashKind.Sky, Seed = random.Next(), Cell = sky.Seed, Start = sky.AbsCenter,
            End = new Vector3(sky.AbsCenter.x + 200, 0, sky.AbsCenter.z - 530)
        });
    }

    void PublishFlash(FlashV1 message)
    {
        // A host edit may have occurred after the previous Update. Deliver
        // the corresponding settings before sending the strike on this channel.
        if (poll.Changed) SendForecast(Time.realtimeSinceStartup);
        message.Session = roomId;
        message.Serial = ++serial;
        message.Time = flightLink.PhysicsTime;
        foreach (var p in peers)
            if (RemoteGuest(p)) p.Owner.Broadcast(message, true, Channel.Reliable);
        ReceiveFlash(message);
    }

    void OnFlash(FlashV1 message, Channel channel)
    {
        if (Multiplayer && !Hosting && channel == Channel.Reliable) ReceiveFlash(message);
    }

    void ReceiveFlash(FlashV1 m)
    {
        if (m.Session != roomId || m.Serial <= lastSerial || !Synchronized || !weatherActive ||
            !cfg.Enabled || m.Kind > FlashKind.Sky || !flightLink ||
            !(Mathf.Abs(flightLink.PhysicsTime - m.Time) < 3) ||
            !(m.Start.sqrMagnitude < 1e16f && m.End.sqrMagnitude < 1e16f)) return;
        lastSerial = m.Serial;
        var player = scene.LocalPlayer;
        bool mine = player != null && !player.IsUnloaded && !player.IsRepositioning && player.Aircraft == aircraft &&
            aircraft && !aircraft.RemoteAircraft && aircraft.MainCockpit && player.NetworkPlayer &&
            player.NetworkPlayer.PlayerId == m.Player &&
            aircraft.NetworkAircraft is NetworkAircraftScript net && net && net.IsOwner && net.NetworkSpawnId == m.Spawn;
        if (m.Kind == FlashKind.Cancel || m.Kind == FlashKind.Charge)
        {
            if (mine) countdown = m.Kind == FlashKind.Cancel ? -1 :
                Mathf.Max(0, cfg.StrikeWarningSec - Mathf.Max(0, flightLink.PhysicsTime - m.Time));
            return;
        }

        bool direct = m.Kind == FlashKind.Player && mine;
        if (direct)
        {
            countdown = -1;
            // The host sees interpolated positions. Recheck local clearance
            // before applying a late hit to an aircraft that has just landed.
            if (!aircraft.CriticallyDamaged && cfg.LightningEnabled && cfg.PlayerStrikeEnabled &&
                Mathf.Min(aircraft.Altitude, aircraft.AltitudeAgl) > 35)
                ApplyPilotHit(m.Seed);
        }
        float distance = direct ? 0 : Vector3.Distance(cellField.Origin, m.End);
        if (distance > 16000 || (!direct && strokeDuration > 0 && strikeAge < 0.44f)) return;
        bool sky = m.Kind == FlashKind.Sky;
        float proximity = StormFieldSolver.ComputeThunderVolume(distance);
        float brightness = direct ? 1 : sky ? Mathf.Lerp(0.55f, 0.12f, distance / 8500f) : 0.32f + proximity * 0.68f;
        RenderBolt(m.Start, m.End, m.Cell, distance, brightness, m.Seed, !sky,
            direct || sky ? 0.56f : proximity * 0.35f / brightness);
        hud.RefreshRadar();
    }
}
