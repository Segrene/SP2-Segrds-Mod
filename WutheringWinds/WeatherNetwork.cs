using System.Collections.Generic;
using Assets.Scripts.Flight;
using Assets.Scripts.Multiplayer;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using Sg.WutheringWindsMod.Net;
using UnityEngine;

public partial class WutheringWinds
{
    FlightSceneNetworkScript flightLink;
    NetworkManager transport;
    WutheringWindsConfig personal;
    WeatherVote poll;
    ForecastV1 forecast;
    readonly List<NetworkPlayerScript> peers = new List<NetworkPlayerScript>();
    int networkSeed, roomId, serial, lastSerial;
    float nextSync, receivedAt;
    bool Multiplayer => personal != null;
    bool Hosting => poll != null;
    bool CanEdit => !Multiplayer || (Hosting && !poll.Voting);
    bool Synchronized => Hosting ? poll.Ready :
        forecast.Ready && Time.realtimeSinceStartup - receivedAt < 10;

    internal enum WeatherRole { Solo, Host, Guest }

    static WeatherRole Role(FlightSceneNetworkScript link, NetworkGameManager game)
    {
        if (!link.IsServerStarted) return WeatherRole.Guest;
        if (game.SteamLobbyManager?.IsInLobby == true || game.RemotePlayers.Count != 0) return WeatherRole.Host;
        return WeatherRole.Solo;
    }

    // Keep the connection alive across aircraft changes, even while WW is
    // disabled or the host has no local craft loaded.
    void UpdateNetwork()
    {
        var flight = FlightSceneScript.Instance;
        var link = flight != null ? flight.FlightSceneNetwork : null;
        var game = Assets.Scripts.Game.Instance?.NetworkGameManager;
        if (!ready || link == null || !link.IsClientStarted || game == null ||
            !game.NetworkManager || !game.NetworkManager.IsClientStarted || Role(link, game) == WeatherRole.Solo)
        {
            EndNetwork();
            return;
        }
        bool server = Role(link, game) == WeatherRole.Host;
        if (flightLink != link || transport != game.NetworkManager || Hosting != server ||
            networkSeed != game.RandomSeed)
        {
            EndNetwork();
            StopFlight();
            if (saveAt >= 0) { saveAt = -1; SaveConfig(); }
            personal = cfg;
            cfg = personal.Clone();
            flightLink = link;
            transport = game.NetworkManager;
            networkSeed = game.RandomSeed;
            WeatherWire.Register();
            if (server)
            {
                roomId = random.Next(1, int.MaxValue);
                poll = new WeatherVote(roomId);
                transport.ServerManager.RegisterBroadcast<GuestV1>(OnGuest, true);
            }
            else
            {
                cfg.Enabled = false;
                cfg.ShowButton = true;
                transport.ClientManager.RegisterBroadcast<ForecastV1>(OnForecast);
                transport.ClientManager.RegisterBroadcast<FlashV1>(OnFlash);
            }
            ResetNetworkMenu();
        }
        float now = Time.realtimeSinceStartup;
        if (!Hosting)
        {
            if (forecast.Config != null && now - receivedAt >= 10)
            {
                forecast = default;
                cfg.Enabled = false;
            }
            return;
        }

        var players = game.RemotePlayers;
        for (int i = peers.Count - 1; i >= 0; --i)
        {
            var peer = peers[i];
            if (peer && game.GetPlayer(peer.PlayerId) == peer && RemoteGuest(peer)) continue;
            poll.Leave(peer.PlayerId);
            peers.RemoveAt(i);
        }
        for (int i = 0; i < players.Count; ++i)
        {
            var p = players[i];
            if (!RemoteGuest(p) || peers.Contains(p)) continue;
            peers.Add(p);
            poll.Join(p.PlayerId, p);
        }
        poll.Tick(now, cfg);
        if (poll.Changed || now >= nextSync) SendForecast(now);
    }

    void SendForecast(float now)
    {
        SetForecast(poll.Snapshot(-1, networkSeed, now, cfg));
        foreach (var p in peers)
            if (RemoteGuest(p))
                p.Owner.Broadcast(poll.Snapshot(p.PlayerId, networkSeed, now, cfg), true, Channel.Reliable);
        poll.Changed = false;
        nextSync = now + 2;
    }

    static bool RemoteGuest(NetworkPlayerScript p) => p && !p.IsNPC && !p.IsLocal && !p.IsServerPlayer &&
        p.Owner != null && p.Owner.IsActive && p.Owner.IsAuthenticated && !p.Owner.IsLocalClient;

    void OnGuest(NetworkConnection sender, GuestV1 message, Channel channel)
    {
        if (!Hosting || sender == null || sender.IsLocalClient || !sender.IsAuthenticated ||
            !sender.IsActive || channel != Channel.Reliable) return;
        foreach (var p in peers)
        {
            if (!RemoteGuest(p) || !p.OwnerMatches(sender)) continue;
            poll.Receive(p.PlayerId, p, message, Time.realtimeSinceStartup, cfg.Enabled);
            return;
        }
    }

    void OnForecast(ForecastV1 message, Channel channel)
    {
        if (!Multiplayer || Hosting || !transport || !transport.IsClientStarted || channel != Channel.Reliable ||
            message.Config == null || message.Seed != networkSeed || message.Session <= 0) return;
        if (roomId != message.Session)
        {
            StopFlight();
            roomId = message.Session;
            lastSerial = 0;
        }
        SetForecast(message);
        CopyInterface(cfg, message.Config);
        cfg = message.Config;
        SendChoice(-1);
    }

    void SetForecast(ForecastV1 message)
    {
        if (!forecast.Voting && message.Voting)
            Show(Hosting ? "Guest weather vote in progress" : "Weather vote open in WW");
        else if (forecast.Voting && !message.Voting)
            Show(message.Winner < 0 ? "Weather unchanged: no majority" :
                "Weather vote passed: " + WutheringWindsConfig.PresetNames[message.Winner]);
        receivedAt = Time.realtimeSinceStartup;
        forecast = message;
    }

    void SendChoice(int choice)
    {
        if (!Multiplayer || Hosting || !ready || !transport || !transport.IsClientStarted || forecast.Config == null) return;
        transport.ClientManager.Broadcast(new GuestV1 { Session = roomId, Round = forecast.Round, Choice = choice },
            Channel.Reliable);
    }

    void EndNetwork()
    {
        if (!Multiplayer) return;
        StopFlight();
        stock.Restore();
        if (transport)
        {
            if (Hosting && transport.ServerManager)
                transport.ServerManager.UnregisterBroadcast<GuestV1>(OnGuest);
            if (!Hosting && transport.ClientManager)
            {
                transport.ClientManager.UnregisterBroadcast<ForecastV1>(OnForecast);
                transport.ClientManager.UnregisterBroadcast<FlashV1>(OnFlash);
            }
        }
        peers.Clear();
        pilotStorms.Clear();
        pilotInterval = 0;
        skyInterval = 4;
        transport = null;
        flightLink = null;
        poll = null;
        forecast = default;
        serial = lastSerial = roomId = 0;
        nextSync = 0;
        cfg = personal;
        personal = null;
        ResetNetworkMenu();
    }
}
