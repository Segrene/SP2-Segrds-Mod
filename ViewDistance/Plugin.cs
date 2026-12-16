using BepInEx;
using UnityEngine;

namespace Sg.ViewDistanceMod
{
    [BepInPlugin("sg.sp2.viewdistance", "ViewDistance", ViewDistance.Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private GameObject host;

        private void Awake()
        {
            host = new GameObject("SP2.ViewDistance");
            DontDestroyOnLoad(host);
            host.AddComponent<ViewDistance>();
            Logger.LogInfo("Initialized on SP2 " + Assets.Scripts.Game.Version);
        }

        private void OnDestroy()
        {
            if (host != null) Destroy(host);
        }
    }
}
