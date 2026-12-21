using BepInEx;
using UnityEngine;

namespace Sg.WutheringWindsMod
{
    [BepInPlugin("sg.sp2.wutheringwinds", "WutheringWinds", WutheringWinds.Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private GameObject host;

        private void Awake()
        {
            host = new GameObject("SP2.WutheringWinds");
            DontDestroyOnLoad(host);
            host.AddComponent<WutheringWinds>();
            Logger.LogInfo("Initialized on SP2 " + Assets.Scripts.Game.Version);
        }

        private void OnDestroy()
        {
            if (host != null) Destroy(host);
        }
    }
}
