using System;
using Assets.Scripts.Craft;
using UnityEngine;

// Cached optional contracts. A missing or older FlightHUD leaves the native overlay active.
internal sealed class WeatherHud
{
    Action<Vector4[], float[], Vector2, float, float> radar;
    Action<Vector2, float, float> approach;
    Action clearRadar, clearGlitch;
    Action<float, float, string, string, int> glitch;
    Action<float, string, float> noise;
    Action<int, float> outage;
    Action<int> alert;
    Func<bool> handled, glitchActive;
    readonly Vector4[] echoes = new Vector4[StormCellField.MaxCells];
    readonly float[] flashes = new float[StormCellField.MaxCells];
    float nextScan;
    public bool AlertHandled => handled?.Invoke() == true;
    public bool GlitchActive => glitchActive?.Invoke() == true;

    public void Bind()
    {
        var t = Type.GetType("FlightHud, FlightHUD", false);
        if (t == null) return;
        T Find<T>(string name) where T : class
        {
            var method = t.GetMethod(name);
            return method != null && method.IsStatic ? Delegate.CreateDelegate(typeof(T), method, false) as T : null;
        }
        radar = Find<Action<Vector4[], float[], Vector2, float, float>>("SetExternalWeatherRadar");
        approach = Find<Action<Vector2, float, float>>("SetExternalWeatherApproach");
        clearRadar = Find<Action>("ClearExternalWeatherRadar");
        clearGlitch = Find<Action>("ClearExternalGlitch");
        glitch = Find<Action<float, float, string, string, int>>("TriggerExternalGlitch");
        noise = Find<Action<float, string, float>>("SetExternalStatic");
        outage = Find<Action<int, float>>("SetInstrumentOutage");
        alert = Find<Action<int>>("SetLightningAlert");
        handled = Find<Func<bool>>("get_IsLightningAlertHandled");
        glitchActive = Find<Func<bool>>("get_IsExternalHudGlitchActive");
    }

    public void RefreshRadar() => nextScan = 0;

    public void Clear()
    {
        nextScan = 0;
        clearRadar?.Invoke();
        clearGlitch?.Invoke();
        alert?.Invoke(0);
    }

    // FlightHUD treats null as a request for a default banner. Empty strings
    // keep the interference and suppress only its title and subtitle.
    public void Strike(int seed, bool showBanner) =>
        glitch?.Invoke(1f, 4.5f, showBanner ? "EMP" : "", showBanner ? "AVIONICS" : "", seed);

    public void Update(AircraftScript ac, StormCellField field, WutheringWindsConfig cfg,
        AtmosphereSample sample, int flashSeed, float flash, int phase, int seed, float age)
    {
        alert?.Invoke(phase);
        if (phase == 1 && cfg.StrikeHudGlitch) noise?.Invoke(0.23f, "", 0.12f);
        if (age < 3.2f && cfg.InstrumentOutage) outage?.Invoke(seed, age);
        if (radar == null || Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 0.12f;
        Array.Clear(echoes, 0, echoes.Length);
        float eta = -1, strength = 0;
        Vector3 pos = field.Origin, velocity = ac.Velocity;
        Vector3 relative = velocity - field.CellVelocity;
        for (int i = 0; i < field.Count; i++)
        {
            var c = field.Cells[i];
            float echo = Mathf.Lerp(0.38f, 1f, (c.Charge - 0.65f) / 0.8f) * c.Visibility * cfg.Intensity * 0.01f;
            echoes[i] = new Vector4(c.AbsCenter.x, c.AbsCenter.z, c.Radius, echo);
            flashes[i] = c.Seed == flashSeed ? flash : 0;
            if (velocity.sqrMagnitude < 225 || echo < 0.45f) continue;
            float t = StormFieldSolver.CellEntryTime(c, pos, relative);
            if (t >= 0 && (eta < 0 || t < eta)) { eta = t; strength = echo; }
        }
        Vector3 wind = sample.BaseWind;
        radar(echoes, flashes, new Vector2(wind.x, wind.z), cfg.Intensity * 0.01f, 1.5f);
        Vector3 entry = pos + velocity * eta;
        if (eta >= 0) approach?.Invoke(new Vector2(entry.x, entry.z), eta, strength);
    }
}
