using UnityEngine;
using UnityEngine.Rendering;
using Assets.Scripts.Flight.Cameras;

public partial class WutheringWinds
{
    int motionSampleFrame = -1;
    Vector3 gustSmoothed;
    float turbShakeSmoothed, strikeShakeAmp;
    Camera shaken;
    StormVolumePass volume;
    bool volumeFailed;
    bool GlassActive => volume != null && volume.Glass.Active;
    bool VolumeActive => cfg.CloudQuality > 0 && cfg.Intensity > 0 && volume != null && volume.LastDraw >= Time.frameCount - 1;
    Quaternion beforeShake;

    // Optional AceCamera pull contract. A read claims this frame only. Use a pure pose
    // offset so repeated fixed/render callbacks cannot accumulate view drift.
    public static Vector3 SampleCameraMotion(Quaternion view)
    {
        var owner = instance;
        if (owner == null || !owner.isActiveAndEnabled || !owner.cfg.Enabled || !owner.weatherActive
            || owner.aircraft == null || owner.cfg.CameraShake <= 0.5f || Time.timeScale <= 0f) return Vector3.zero;
        owner.motionSampleFrame = Time.frameCount;
        Vector3 local = Quaternion.Inverse(view) * owner.gustSmoothed;
        Vector3 sway = new Vector3(-local.y * 0.032f, local.x * 0.025f, -local.x * 0.042f);
        return owner.ShakeDegrees() + Vector3.ClampMagnitude(sway, 1.1f) * (owner.cfg.CameraShake * 0.01f);
    }

    Vector3 ShakeDegrees()
    {
        float amp = (turbShakeSmoothed * 0.42f + strikeShakeAmp * 1.15f) * (cfg.CameraShake * 0.01f);
        if (amp < 0.004f) return Vector3.zero;
        float t = simTime;
        return new Vector3(Mathf.PerlinNoise(t * 24f, 1.7f) - 0.5f,
            Mathf.PerlinNoise(3.3f, t * 22f) - 0.5f,
            (Mathf.PerlinNoise(t * 19f, 9.1f) - 0.5f) * 1.4f) * (2f * amp);
    }

    void SubscribeCamera(bool enable)
    {
        if (enable)
        {
            RenderPipelineManager.beginCameraRendering += BeginView;
            RenderPipelineManager.endCameraRendering += EndView;
        }
        else
        {
            RenderPipelineManager.beginCameraRendering -= BeginView;
            RenderPipelineManager.endCameraRendering -= EndView;
            EndView(default, shaken);
        }
    }

    void BeginView(ScriptableRenderContext context, Camera cam)
    {
        if (!weatherActive || cam == null || cam.stereoEnabled ||
            CameraManagerScript.Instance == null || cam != CameraManagerScript.Instance.MainCamera) return;
        if (motionSampleFrame != Time.frameCount)
        {
            shaken = cam;
            beforeShake = cam.transform.rotation;
            cam.transform.rotation = beforeShake * Quaternion.Euler(SampleCameraMotion(beforeShake));
        }
        Vector3 eye = cam.transform.position + WeatherOffset;
        Vector3 wind = rainCoverage > 0 && RainAlpha > 0f ? WindAt(eye, surfaceStockWind) : Vector3.zero;
        UpdateRain(cam, eye, wind);
        bool glass = cockpit && cfg.CanopyRain && cfg.RefractDrops && RainAlpha > 0f && rainCoverage > 0.005f;
        if (!glass) volume?.Glass.Clear();
        if ((!glass && cfg.CloudQuality == 0) || cfg.Intensity <= 0 || volumeFailed || cam.orthographic) return;
        try
        {
            if (volume == null) volume = new StormVolumePass(rainRenderer, bolts, lineInk);
            if (cfg.CloudQuality > 0)
                volume.Enqueue(cam, eye, cfg, FieldAt(eye), flashSeed, flashPoint, skyFlash, darkness, viewAbove);
            if (glass)
            {
                var sun = RenderSettings.sun;
                float daylight = sun ? Mathf.Sqrt(Mathf.Clamp01(sun.intensity)) : 0.83f;
                float light = Mathf.Lerp(0.86f, 0.29f, darkness) * Mathf.Lerp(0.15f, 1, daylight);
                volume.Glass.Enqueue(cam, rainCoverage, RainAlpha, aircraft.Velocity - wind, light + skyFlash);
            }
        }
        catch (System.Exception e)
        {
            volumeFailed = true;
            Debug.LogWarning("[WutheringWinds] Using particle clouds: " + e);
        }
    }

    void EndView(ScriptableRenderContext context, Camera cam)
    {
        if (cam == null || shaken != cam) return;
        cam.transform.rotation = beforeShake;
        shaken = null;
    }
}
