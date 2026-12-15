using BepInEx;
using UnityEngine;

namespace Sg.AceCameraMod
{
    [BepInPlugin("sg.sp2.acecamera", "AceCamera", AceCamera.Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private GameObject host;
        private void Awake()
        {
            host = new GameObject("SP2.AceCamera");
            DontDestroyOnLoad(host);
            host.AddComponent<AceCamera>();
            Logger.LogInfo("Initialized on SP2 " + Assets.Scripts.Game.Version);
        }

        private void OnDestroy()
        {
            if (host != null) Destroy(host);
        }
    }
}
