using System.Collections;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Flight;
using Assets.Scripts.Multiplayer;
using FishNet.Connection;
using FishNet.Transporting;
using HarmonyLib;
using Sg.WutheringWindsMod.Net;
using UnityEngine;

public sealed partial class SmokeTest
{
    void WeatherVotes()
    {
        var c = WutheringWindsConfig.CreateDefault();
        var poll = new WeatherVote(23);
        object a = new object(), b = new object(), d = new object();
        GuestV1 Msg(int choice) => new GuestV1 { Session = 23, Round = 1, Choice = choice };
        poll.Join(1, a);
        poll.Join(2, b);
        poll.Join(3, d);
        poll.Receive(1, a, Msg(-1), 1, true);
        poll.Receive(2, b, Msg(-1), 1, true);
        poll.Tick(1, c);
        Require(!poll.Ready && !poll.Receive(1, a, Msg(3), 1, true), "Mixed room");
        poll.Receive(3, d, Msg(-1), 1, true);
        poll.Tick(1, c);
        Require(poll.Ready && !poll.Receive(0, null, Msg(3), 1, true) &&
            !poll.Receive(1, b, Msg(3), 1, true) && !poll.Receive(1, a, Msg(16), 1, true) &&
            !poll.Receive(1, a, Msg(3), 1, false), "Host, identity, range and disabled checks");
        Require(poll.Receive(1, a, Msg(3), 1, true) && !poll.Receive(1, a, Msg(8), 2, true) &&
            poll.Receive(2, b, Msg(3), 2, true) && poll.Receive(3, d, Msg(8), 3, true), "One vote per guest");
        poll.Tick(13, c);
        Require(!poll.Ready && poll.Voting && c.Preset == 2, "Heartbeat expiry or early result");
        poll.Receive(1, a, Msg(-1), 29, true);
        poll.Receive(2, b, Msg(-1), 29, true);
        poll.Receive(3, d, Msg(-1), 29, true);
        poll.Tick(31, c);
        Require(poll.Ready && !poll.Voting && c.Preset == 3, "Automatic majority");
        var vote = Msg(8);
        vote.Round = 2;
        Require(!poll.Receive(1, a, vote, 32, true), "Vote cooldown");
        poll.Receive(1, a, Msg(-1), 92, true);
        poll.Receive(2, b, Msg(-1), 92, true);
        poll.Receive(3, d, Msg(-1), 92, true);
        Require(!poll.Receive(1, a, Msg(8), 92, true) && poll.Receive(1, a, vote, 92, true) &&
            poll.Receive(2, b, vote, 92, true), "Round number");
        poll.Leave(2);
        poll.Tick(122, c);
        Require(c.Preset == 3 && poll.Snapshot(1, 42, 122, c).Winner == -1, "Departed votes and no majority");

        var first = new PilotStorm();
        var second = new PilotStorm();
        c.StrikeWarningSec = 1;
        foreach (var pilot in new[] { first, second })
        {
            Require(pilot.Step(1, 1, 0, c) == null && pilot.Step(0.1f, 4.5f, 0, c) == FlashKind.Charge,
                "Human spawn protection and charge");
            Require(pilot.Step(0, 1, 0, c) == FlashKind.Cancel, "Human descent cancellation");
            Require(pilot.Step(0.1f, 1, 0, c) == FlashKind.Charge && pilot.Step(0.1f, 1, 1, c) == FlashKind.Player &&
                pilot.Step(0.1f, 1, 0, c) == null, "Human impact and cooldown");
        }
        Logger.LogInfo("Weather vote, mixed lobby, timeout and equal pilot rules passed");
    }

    static WutheringWinds.WeatherRole testRole;
    static bool UseWeatherRole(ref WutheringWinds.WeatherRole __result)
    {
        __result = testRole;
        return false;
    }

    // Use Fly Solo's authenticated Yak connection. Only WW's role selection is
    // substituted. SP2, FishNet, auth, serialization and transport run normally.
    IEnumerator CheckWeatherNetwork(WutheringWinds ww, FlightScenePlayer player, WutheringWindsConfig original)
    {
        var game = Assets.Scripts.Game.Instance.NetworkGameManager;
        if (player.Aircraft.AltitudeAgl < 750)
        {
            player.Aircraft.SetVelocity(Vector3.up * 80 + Vector3.forward * 100);
            yield return new WaitForFixedUpdate();
        }
        var manager = game.NetworkManager;
        var host = manager.ServerManager;
        var client = manager.ClientManager;
        var connection = player.NetworkPlayer.Owner;
        var craft = player.Aircraft.NetworkAircraft as NetworkAircraftScript;
        Require(manager.IsHostStarted && game.RemotePlayers.Count == 0 && connection.IsLocalClient &&
            craft && craft.IsOwner && craft.PlayerId == player.NetworkPlayer.PlayerId, "Solo network identity");
        int seed = game.RandomSeed;
        int acks = 0, votes = 0;
        bool local = false;
        var room = new WeatherVote(91);
        var owner = new object();
        void Request(NetworkConnection sender, GuestV1 msg, Channel channel)
        {
            if (channel != Channel.Reliable || !sender.IsAuthenticated || msg.Session != 91) return;
            local = sender.IsLocalClient;
            if (!room.Receive(2, owner, msg, 1, true)) return;
            if (msg.Choice < 0) acks++;
            if (msg.Choice == 3 && msg.Round == 1) votes++;
        }
        var patch = new Harmony("sg.sp2.smoke.weather");
        var role = AccessTools.Method(typeof(WutheringWinds), "Role");
        testRole = WutheringWinds.WeatherRole.Host;
        patch.Patch(role, prefix: new HarmonyMethod(typeof(SmokeTest), nameof(UseWeatherRole)));
        bool listening = false;
        try
        {
            yield return new WaitForSecondsRealtime(0.4f);
            var hostPoll = Read<WeatherVote>(ww, "poll");
            Require(ww.Active && hostPoll != null && hostPoll.Ready &&
                Read<Dictionary<int, PilotStorm>>(ww, "pilotStorms").ContainsKey(craft.PlayerId), "Host pilot missing");
            var hostCfg = Read<WutheringWindsConfig>(ww, "cfg");
            var forecast = Read<ForecastV1>(ww, "forecast");
            client.Broadcast(new GuestV1 { Session = forecast.Session, Choice = 3, Round = 1 }, Channel.Reliable);
            yield return new WaitForSecondsRealtime(0.3f);
            Require(!hostPoll.Voting && original != hostCfg && hostCfg.Preset == original.Preset, "Host voted");
            // Add a synthetic remote to the vote model only. Even a host
            // hotkey or configuration reload must not alter a running vote.
            float now = Time.realtimeSinceStartup;
            hostPoll.Join(2, owner);
            hostPoll.Receive(2, owner, new GuestV1 { Session = forecast.Session, Choice = -1 }, now, true);
            hostPoll.Tick(now, hostCfg);
            Require(hostPoll.Receive(2, owner, new GuestV1 { Session = forecast.Session, Round = 1, Choice = 3 },
                now, true) && !(bool)typeof(WutheringWinds).GetProperty("CanEdit", Fields).GetValue(ww), "Host lock");
            typeof(WutheringWinds).GetMethod("LoadConfig", Fields).Invoke(ww, new object[] { false });
            Require(Read<WutheringWindsConfig>(ww, "cfg") == hostCfg, "Host reloaded during vote");
            testRole = WutheringWinds.WeatherRole.Guest;
            yield return new WaitForSecondsRealtime(0.2f);
            Require(!ww.Active && !(bool)typeof(WutheringWinds).GetProperty("CanEdit", Fields).GetValue(ww),
                "Guest edited or ran without host settings");
            host.RegisterBroadcast<GuestV1>(Request, true);
            listening = true;
            room.Join(2, owner);
            room.Receive(2, owner, new GuestV1 { Session = 91, Choice = -1 }, 0, true);
            var remote = original.Clone();
            remote.ApplyPreset(2);
            remote.StrikePartDamage = false;
            remote.StrikeJoltStrength = 0;
            remote.StrikeControlUpset = remote.StrikeEngineSurge = false;
            remote.PlayerStrikeEnabled = true;
            remote.RainOpacity = 38.5f;
            remote.StrikeFtNoise = 76;
            room.Tick(0, remote);
            connection.Broadcast(room.Snapshot(2, seed, 0, remote), true, Channel.Reliable);
            yield return new WaitForSecondsRealtime(0.6f);
            var copy = Read<WutheringWindsConfig>(ww, "cfg");
            Require(local && acks == 1 && ww.Active && copy != remote &&
                copy.Serialize("test") == remote.Serialize("test"), "FishNet settings or ACK");
            var toggle = typeof(WutheringWinds).GetMethod("ToggleMenu", Fields);
            toggle.Invoke(ww, null);
            yield return new WaitForSecondsRealtime(0.2f);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "weather-vote.png"));
            yield return new WaitForSecondsRealtime(0.2f);
            typeof(WutheringWinds).GetMethod("SendChoice", Fields).Invoke(ww, new object[] { 3 });
            yield return new WaitForSecondsRealtime(0.2f);
            Require(votes == 1 && room.Voting, "Guest could not open vote");
            connection.Broadcast(room.Snapshot(2, seed, 1, remote), true, Channel.Reliable);
            yield return new WaitForSecondsRealtime(0.2f);
            Require(Read<ForecastV1>(ww, "forecast").Choice == 3, "Guest ballot not confirmed");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, "weather-count.png"));
            yield return new WaitForSecondsRealtime(0.15f);
            toggle.Invoke(ww, null);
            room.Receive(2, owner, new GuestV1 { Session = 91, Choice = -1 }, 30, true);
            room.Tick(31, remote);
            connection.Broadcast(room.Snapshot(2, seed, 31, remote), true, Channel.Reliable);
            yield return new WaitForSecondsRealtime(0.25f);
            Require(Read<WutheringWindsConfig>(ww, "cfg").Preset == 3 &&
                Read<ForecastV1>(ww, "forecast").Winner == 3, "Vote result not applied");
            var m = new FlashV1
            {
                Session = 91, Serial = 1, Kind = FlashKind.Charge, Player = craft.PlayerId, Spawn = craft.NetworkSpawnId,
                Seed = 23456, Cell = 1234, Time = FlightSceneScript.Instance.FlightSceneNetwork.PhysicsTime,
                End = player.Aircraft.GlobalPosition - Vector3.up * GameWorld.Instance.SeaLevel.GetValueOrDefault()
            };
            m.Start = m.End + Vector3.up * 1200;
            void Send() => connection.Broadcast(m, true, Channel.Reliable);
            Send();
            yield return new WaitForSecondsRealtime(0.25f);
            Require(votes == 1 && Read<float>(ww, "countdown") > 0, "Vote or warning delivery");
            m.Kind = FlashKind.Cancel;
            m.Serial++;
            Send();
            m.Kind = FlashKind.Player;
            m.Serial++;
            m.Spawn++;
            Send();
            yield return new WaitForSecondsRealtime(0.2f);
            Require(Read<float>(ww, "countdown") < 0 && Read<float>(ww, "strikeAge") > 5 &&
                Read<int>(ww, "flashSeed") == m.Cell, "Stale spawn applied gameplay effects");
            m.Serial++;
            m.Spawn--;
            m.Player++;
            m.Cell++;
            Send();
            yield return new WaitForSecondsRealtime(0.2f);
            Require(Read<float>(ww, "strikeAge") > 5 && Read<int>(ww, "flashSeed") == m.Cell, "Observer hit");
            m.Serial++;
            m.Player--;
            m.Time = FlightSceneScript.Instance.FlightSceneNetwork.PhysicsTime;
            Logger.LogInfo("Loopback pilot clearance " + player.Aircraft.AltitudeAgl);
            Send();
            yield return new WaitForSecondsRealtime(0.25f);
            Require(Read<int>(ww, "strikeSeed") == m.Seed && Read<float>(ww, "strikeAge") < 1, "Owner missed strike");
            m.Seed++;
            Send();
            yield return new WaitForSecondsRealtime(0.2f);
            Require(Read<int>(ww, "strikeSeed") != m.Seed, "Duplicate strike");
        }
        finally
        {
            if (listening) host.UnregisterBroadcast<GuestV1>(Request);
            patch.UnpatchSelf();
        }
        yield return new WaitForSecondsRealtime(0.3f);
        Require(ww.Active && Read<WutheringWindsConfig>(ww, "cfg") == original &&
            Read<float>(ww, "ftEmpTimer") == 0 && Read<WeatherVote>(ww, "poll") == null, "Session restore");
        Logger.LogInfo("FishNet Yak host/guest forecasts, ACK, voting, strike routing, duplicate and restore checks passed");
    }
}
