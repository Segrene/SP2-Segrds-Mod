using Assets.Scripts.Environment;
using Assets.Scripts.Flight;
using UnityEngine;
using WaveHarmonic.Crest;
using WaveHarmonic.Crest.Internal;

// ViewDistance owns its fog and cloud multipliers. Only change game weather inputs.
internal sealed class StockWeather
{
    FlightSceneScript scene;
    VolumetricEnvironment environment;
    WaterRenderer water;
    bool dynamicWeather, host;
    float weather, target, waves, direction, speed, bottom, top;

    public void Apply(FlightSceneScript flight, WutheringWindsConfig cfg, float time)
    {
        var env = flight.Environment as VolumetricEnvironment;
        var ocean = ManagerBehaviour<WaterRenderer>.Instance;
        bool server = flight.FlightSceneNetwork.IsServerStarted;
        if (!cfg.ControlWeather || env == null || env != environment || water != ocean || server != host)
            Restore();
        if (!cfg.ControlWeather || env == null) return;
        if (environment == null)
        {
            scene = flight;
            environment = env;
            host = server;
            weather = env.WeatherValue;
            target = env.TargetWeatherValue;
            bottom = env.CloudBottomHeight;
            top = env.CloudTopHeight;
            dynamicWeather = env.DynamicWeatherEnabled;
            waves = env.WaveIntensity;
            water = ocean;
            if (water != null) { direction = water.WindDirection; speed = water.WindSpeed; }
        }
        Vector3 wind = StormFieldSolver.FreeWind(time, cfg) * 0.9f;
        if (water != null && water.WindZone == null && wind.sqrMagnitude > 0.01f)
            water.WindDirection = Mathf.Atan2(wind.z, wind.x) * Mathf.Rad2Deg;
        if (!host) return;
        // The stock lightning generator switches on above 2.5. Stay below that
        // threshold so a visible bolt, its thunder and gameplay share one source.
        float overcast = cfg.RainEnabled ? 2.48f : 2f;
        float value = cfg.SkyStormOverride ? overcast : cfg.Clouds3DEnabled ? 0.6f : 0;
        if (cfg.Preset == WutheringWindsConfig.PresetSeaFog) value = -cfg.SeaFog * 0.01f;
        value *= Mathf.Clamp01(cfg.Intensity * 0.01f);
        env.DynamicWeatherEnabled = false;
        env.TargetWeatherValue = env.WeatherValue = value;
        float low = cfg.CloudDeckEnabled ? cfg.CloudDeckBaseAltM : cfg.CloudBaseAltM;
        float high = cfg.CloudDeckEnabled ? cfg.CloudDeckTopAltM : cfg.CloudTopAltM;
        if (env.CloudTopHeight != high) env.CloudTopHeight = high;
        if (env.CloudBottomHeight != low) env.CloudBottomHeight = low;
        if (water != null && water.WindZone == null)
            env.WaveIntensity = Mathf.Clamp(wind.magnitude * 3.6f, 0f, 100f);
    }

    public void Restore()
    {
        if (environment == null) return;
        if (water != null && water.WindZone == null) water.WindDirection = direction;
        if (host && scene != null && scene.FlightSceneNetwork != null && scene.FlightSceneNetwork.IsServerStarted
            && scene == FlightSceneScript.Instance && scene.Environment == environment)
        {
            environment.DynamicWeatherEnabled = dynamicWeather;
            environment.WeatherValue = weather;
            environment.TargetWeatherValue = target;
            environment.CloudBottomHeight = bottom;
            environment.CloudTopHeight = top;
            environment.WaveIntensity = waves;
            if (water != null && water.WindZone == null) water.WindSpeed = speed;
        }
        environment = null;
        scene = null;
        water = null;
    }
}
