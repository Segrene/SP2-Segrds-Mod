using System;
using System.Runtime.CompilerServices;
using FishNet.Broadcast;
using FishNet.Serializing;
using UnityEngine;

[assembly: InternalsVisibleTo("SP2Smoke")]

namespace Sg.WutheringWindsMod.Net
{
    // FishNet derives the broadcast key from the full type name. Change the
    // suffix on incompatible layouts. No code generation runs on BepInEx DLLs.
    internal struct GuestV1 : IBroadcast
    {
        public int Session, Round, Choice; // -1 acknowledges a host snapshot.
    }

    internal struct ForecastV1 : IBroadcast
    {
        public int Session, Seed, Round, Guests, Choice, Winner;
        public bool Ready, Voting;
        public float Seconds;
        public byte[] Votes;
        public WutheringWindsConfig Config;
    }

    internal enum FlashKind : byte { Charge, Cancel, Player, Ai, Sky }

    internal struct FlashV1 : IBroadcast
    {
        public int Session, Serial, Player, Seed, Cell;
        public ushort Spawn;
        public FlashKind Kind;
        public float Time;
        public Vector3 Start, End;
    }

    internal static class WeatherWire
    {
        public static void Register()
        {
            GenericWriter<GuestV1>.SetWrite((w, m) =>
            {
                w.WriteInt32Unpacked(m.Session);
                w.WriteInt32Unpacked(m.Round);
                w.WriteInt32Unpacked(m.Choice);
            });
            GenericReader<GuestV1>.SetRead(r => new GuestV1
            {
                Session = r.ReadInt32Unpacked(), Round = r.ReadInt32Unpacked(), Choice = r.ReadInt32Unpacked()
            });
            GenericWriter<ForecastV1>.SetWrite(WriteForecast);
            GenericReader<ForecastV1>.SetRead(ReadForecast);
            GenericWriter<FlashV1>.SetWrite((w, m) =>
            {
                w.WriteInt32Unpacked(m.Session);
                w.WriteInt32Unpacked(m.Serial);
                w.WriteUInt8Unpacked((byte)m.Kind);
                w.WriteInt32Unpacked(m.Player);
                w.WriteUInt16(m.Spawn);
                w.WriteInt32Unpacked(m.Seed);
                w.WriteInt32Unpacked(m.Cell);
                w.WriteSingle(m.Time);
                w.WriteVector3(m.Start);
                w.WriteVector3(m.End);
            });
            GenericReader<FlashV1>.SetRead(r => new FlashV1
            {
                Session = r.ReadInt32Unpacked(), Serial = r.ReadInt32Unpacked(), Kind = (FlashKind)r.ReadUInt8Unpacked(),
                Player = r.ReadInt32Unpacked(), Spawn = r.ReadUInt16(), Seed = r.ReadInt32Unpacked(),
                Cell = r.ReadInt32Unpacked(), Time = r.ReadSingle(), Start = r.ReadVector3(), End = r.ReadVector3()
            });
        }

        static void WriteForecast(Writer w, ForecastV1 m)
        {
            w.WriteInt32Unpacked(m.Session);
            w.WriteInt32Unpacked(m.Seed);
            w.WriteInt32Unpacked(m.Round);
            w.WriteInt32(m.Guests);
            w.WriteInt32(m.Choice);
            w.WriteInt32(m.Winner);
            w.WriteBoolean(m.Ready);
            w.WriteBoolean(m.Voting);
            w.WriteSingle(m.Seconds);
            w.WriteUInt8Array(m.Votes, 0, 16);
            new Settings(w, null).Transfer(m.Config);
        }

        static ForecastV1 ReadForecast(Reader r)
        {
            var m = new ForecastV1
            {
                Session = r.ReadInt32Unpacked(), Seed = r.ReadInt32Unpacked(), Round = r.ReadInt32Unpacked(),
                Guests = r.ReadInt32(), Choice = r.ReadInt32(), Winner = r.ReadInt32(), Ready = r.ReadBoolean(),
                Voting = r.ReadBoolean(), Seconds = r.ReadSingle(), Votes = r.ReadUInt8ArrayAllocated(16),
                Config = new WutheringWindsConfig()
            };
            var settings = new Settings(null, r);
            settings.Transfer(m.Config);
            if (!settings.Valid || !(m.Seconds >= 0 && m.Seconds <= 61) || m.Votes?.Length != 16 ||
                m.Guests < 0 || m.Guests > 255 || m.Choice < -1 || m.Choice >= 16 || m.Winner < -1 || m.Winner >= 16)
                return default;
            m.Config.Clamp();
            return m;
        }

        // Fixed wire order. Never transfer local UI position, keys or config text.
        sealed class Settings
        {
            readonly Writer writer;
            readonly Reader reader;
            public bool Valid = true;
            public Settings(Writer w, Reader r) { writer = w; reader = r; }
            void Field(ref bool x)
            {
                if (writer != null) writer.WriteBoolean(x);
                else x = reader.ReadBoolean();
            }
            void Field(ref int x)
            {
                if (writer != null) writer.WriteInt32(x);
                else x = reader.ReadInt32();
            }
            void Field(ref float x)
            {
                if (writer != null) writer.WriteSingle(x);
                else
                {
                    x = reader.ReadSingle();
                    if (float.IsInfinity(x) || float.IsNaN(x)) Valid = false;
                }
            }

            public void Transfer(WutheringWindsConfig c)
            {
                Field(ref c.SeaFog);
                Field(ref c.Enabled);
                Field(ref c.ControlWeather);
                Field(ref c.Preset);
                Field(ref c.Intensity);
                Field(ref c.WindSpeedKts);
                Field(ref c.WindHeadingDeg);
                Field(ref c.AutoShiftWind);
                Field(ref c.TurbulenceStrength);
                Field(ref c.VerticalDrafts);
                Field(ref c.BuffetTorque);
                Field(ref c.CloudTurbulenceMult);
                Field(ref c.CloudQuality);
                Field(ref c.Clouds3DEnabled);
                Field(ref c.StormTower);
                Field(ref c.TowerCount);
                Field(ref c.CloudCellCount);
                Field(ref c.CloudBaseAltM);
                Field(ref c.CloudTopAltM);
                Field(ref c.CloudRadiusM);
                Field(ref c.CloudDeckEnabled);
                Field(ref c.CloudDeckBaseAltM);
                Field(ref c.CloudDeckTopAltM);
                Field(ref c.CloudDeckDensity);
                Field(ref c.CloudWhiteout);
                Field(ref c.SkyStormOverride);
                Field(ref c.StormFogBoost);
                Field(ref c.RainEnabled);
                Field(ref c.LocalShowers);
                Field(ref c.RainIntensity);
                Field(ref c.RainOpacity);
                Field(ref c.CanopyRain);
                Field(ref c.RefractDrops);
                Field(ref c.SuppressStockRain);
                Field(ref c.LightningEnabled);
                Field(ref c.AmbientStrikeRate);
                Field(ref c.PlayerStrikeEnabled);
                Field(ref c.AiStrikeEnabled);
                Field(ref c.PlayerStrikeRisk);
                Field(ref c.StrikeWarningSec);
                Field(ref c.StrikeJoltStrength);
                Field(ref c.ShowChargeWarning);
                Field(ref c.ShowStrikeWarning);
                Field(ref c.ShowEmpBanner);
                Field(ref c.StrikeLabelDropout);
                Field(ref c.InstrumentOutage);
                Field(ref c.DarkCloudInteriors);
                Field(ref c.StrikeHudGlitch);
                Field(ref c.StrikeTargetGlitch);
                Field(ref c.StrikeGaugeGlitch);
                Field(ref c.StrikeLockSeconds);
                Field(ref c.StrikeControlUpset);
                Field(ref c.StrikeEngineSurge);
                Field(ref c.StrikePartDamage);
                Field(ref c.StrikeDamagePct);
                Field(ref c.StrikeFtEmp);
                Field(ref c.StrikeEmpMinSec);
                Field(ref c.StrikeEmpMaxSec);
                Field(ref c.StrikeFtNoise);
                Field(ref c.StrikeCooldownSec);
                Field(ref c.AudioEnabled);
                Field(ref c.MasterVolume);
                Field(ref c.ThunderVolume);
                Field(ref c.RainWindVolume);
                Field(ref c.CameraShake);
            }
        }
    }
}
