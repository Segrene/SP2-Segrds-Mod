using System;
using System.Collections.Generic;

namespace Sg.WutheringWindsMod.Net
{
    // The roster comes from SP2, never from a guest packet. Only an active
    // authenticated remote human connection can be enrolled by the server.
    internal sealed class WeatherVote
    {
        sealed class Guest
        {
            public object Identity;
            public float LastAck = float.NegativeInfinity;
            public int Choice = -1;
        }

        readonly Dictionary<int, Guest> guests = new Dictionary<int, Guest>();
        readonly byte[] counts = new byte[16];
        readonly int session;
        float deadline;
        int round = 1, winner = -1;
        public bool Voting { get; private set; }
        public bool Ready { get; private set; }
        public bool Changed = true;
        public int Count => guests.Count;

        public WeatherVote(int session) { this.session = session; }

        public void Join(int id, object identity)
        {
            if (guests.TryGetValue(id, out var old) && ReferenceEquals(identity, old.Identity)) return;
            Leave(id);
            guests.Add(id, new Guest { Identity = identity });
            Ready = false;
            Changed = true;
        }

        public void Leave(int id)
        {
            if (!guests.TryGetValue(id, out var g)) return;
            if (g.Choice >= 0) counts[g.Choice]--;
            guests.Remove(id);
            Changed = true;
        }

        public bool Receive(int id, object identity, GuestV1 msg, float now, bool enabled)
        {
            if (msg.Session != session || !guests.TryGetValue(id, out var g) ||
                !ReferenceEquals(g.Identity, identity)) return false;
            if (msg.Choice == -1)
            {
                g.LastAck = now;
                return true;
            }
            if (!enabled || !Ready || now - g.LastAck > 10 || msg.Round != round ||
                msg.Choice < 0 || msg.Choice >= counts.Length || g.Choice >= 0 ||
                (Voting ? now >= deadline : now < deadline)) return false;
            if (!Voting)
            {
                deadline = now + 30;
                winner = -1;
                Voting = true;
            }
            g.Choice = msg.Choice;
            counts[g.Choice]++;
            Changed = true;
            return true;
        }

        public void Tick(float now, WutheringWindsConfig config)
        {
            bool ready = true;
            foreach (var g in guests.Values)
                if (now - g.LastAck > 10) ready = false;
            if (ready != Ready) Changed = true;
            Ready = ready;

            if (!Voting || (now < deadline && guests.Count > 0)) return;
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] > guests.Count / 2) winner = i;
            if (winner >= 0) config.ApplyPreset(winner);
            foreach (var g in guests.Values) g.Choice = -1;
            Array.Clear(counts, 0, counts.Length);
            Voting = false;
            deadline = now + 60;
            round++;
            Changed = true;
        }

        public ForecastV1 Snapshot(int id, int seed, float now, WutheringWindsConfig config)
        {
            return new ForecastV1
            {
                Config = config, Session = session, Seed = seed, Guests = guests.Count,
                Round = round, Ready = Ready, Voting = Voting, Votes = counts,
                Seconds = Math.Max(0, deadline - now), Winner = winner,
                Choice = guests.TryGetValue(id, out var g) ? g.Choice : -1
            };
        }
    }
}
