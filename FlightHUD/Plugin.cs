using BepInEx;
using UnityEngine;

namespace Sg.FlightHUDMod
{
    [BepInPlugin("sg.sp2.flighthud", "FlightHUD", FlightHud.Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private GameObject host;
        private void Awake()
        {
            host = new GameObject("SP2.FlightHUD");
            DontDestroyOnLoad(host);
            host.AddComponent<FlightHud>();
            Logger.LogInfo("Initialized on SP2 " + Assets.Scripts.Game.Version);
        }

        private void OnDestroy()
        {
            if (host != null) Destroy(host);
        }
    }
}
