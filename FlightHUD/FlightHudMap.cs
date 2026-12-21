using System;
using System.Collections.Generic;
using UnityEngine;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.StartLocations;
using Assets.Scripts.Flight.WorldObjects.Vehicles.Sea;
using Assets.Scripts.Flight.Combat;
using ITarget = Assets.Scripts.Flight.Combat.Target;
using SgModUi;

public partial class FlightHud
{
    static readonly float[] MapRanges = { 0f, 2f, 5f, 10f, 20f, 40f, 80f };
    static readonly string[] RangeNames = { "AUTO", "2", "5", "10", "20", "40", "80" };
    float automaticRange = 10f;
    ITarget autoTarget;
    float MapKm => cfg.MapRange > 0f ? cfg.MapRange : automaticRange;

    static int RangeIndex(float km)
    {
        if (km == 0f) return 0;
        int i = 1;
        while (i < MapRanges.Length - 1 && km > MapRanges[i]) i++;
        return i;
    }

    // Use horizontal distance regardless of rotation. Add a margin when zooming out to avoid toggling near a boundary.
    void AutoRange(ITarget current, Vector3 origin)
    {
        if (current == null || current.IsDead)
        {
            automaticRange = 10f;
            autoTarget = null;
            return;
        }
        float km = XZ(current.Position - origin).magnitude * 0.001f;
        float next = MapRanges[Mathf.Max(1, RangeIndex(km / 0.88f))];
        if (current != autoTarget || next >= automaticRange || km <= next * 0.76f)
            automaticRange = next;
        autoTarget = current;
    }
    static bool foldMap;
    object mapLevel;
    TerrainChart chart;
    Material mapMaterial;
    bool mapVisible, terrainFailed;
    float nextMapStarts;
    MapView map;
    struct Airport
    {
        public Vector2 Position;
        public float Heading;
        public string Name;
        public StartLocationData Deck;
        public bool Hidden;

        public void FollowDeck(Transform anchor)
        {
            Hidden = !anchor || !anchor.gameObject.activeInHierarchy;
            if (Hidden) return;
            // The start is local to the moving platform, including its rotation.
            Position = XZ(anchor.TransformPoint(Deck.Position) + Assets.Scripts.GameWorld.Instance.FloatingOriginOffset);
            Heading = (anchor.rotation * Quaternion.Euler(Deck.Rotation)).eulerAngles.y;
        }
    }
    readonly List<Airport> airports = new List<Airport>();

    // East and north on the map correspond to right and up in GL pixels. Apply the origin offset only to global positions.
    static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);
    struct MapView
    {
        public Vector2 Center, Player, East, North;
        public float Half, Radius, Scale;

        public Vector2 Rotate(Vector2 v) => East * v.x + North * v.y;
        public Vector2 Offset(Vector2 v) => Center + Rotate(v) * (Half / Radius);
        public Vector2 Direction(float degrees)
        {
            float a = degrees * Mathf.Deg2Rad;
            return Rotate(new Vector2(Mathf.Sin(a), Mathf.Cos(a)));
        }
        public bool Contains(Vector2 pixel, float margin)
        {
            Vector2 d = pixel - Center;
            return Mathf.Abs(d.x) <= Half - margin && Mathf.Abs(d.y) <= Half - margin;
        }
        public Vector2 Uv(Vector2 corner, Vector2 origin, float span)
        {
            Vector2 delta = new Vector2(Vector2.Dot(corner, East), Vector2.Dot(corner, North));
            return Vector2.one * 0.5f + (Player - origin + delta * Radius) / span;
        }
    }

    void ClearMap()
    {
        mapVisible = false;
        if (chart != null && chart.Texture != null) Destroy(chart.Texture);
        if (mapMaterial != null) Destroy(mapMaterial);
        chart = null;
        mapMaterial = null;
        mapLevel = null;
        autoTarget = null;
        automaticRange = 10f;
        terrainFailed = false;
        nextMapStarts = 0f;
        airports.Clear();
    }

    void UpdateMap()
    {
        if (!haveData || cockpitT == null)
        {
            if (mapLevel != null && !InLevel()) ClearMap();
            return;
        }
        bool activeMap = cfg.Minimap && common.HudOn && cfg.Visible;
        if (!activeMap && !worldOpen) return;
        object level = FlightSceneScript.Instance;
        if (!ReferenceEquals(mapLevel, level))
        {
            ClearMap();
            mapLevel = level;
        }
        float now = Time.realtimeSinceStartup;
        if ((cfg.MapAirports || worldOpen) && now >= nextMapStarts)
        {
            nextMapStarts = now + 30f;
            ReadAirports();
        }
        if (cfg.MapAirports || worldOpen) TrackAirports();
        if (!activeMap) return;
        try
        {
            if (cfg.MapRange == 0f) AutoRange(VisibleTarget(ac.TargetingSystem?.CurrentTrackedTarget), cockpitT.position);
            else autoTarget = null;
        }
        catch (Exception) { AutoRange(null, Vector3.zero); }
        if (terrainFailed) return;
        try
        {
            if (chart == null) chart = new TerrainChart();
            var world = Assets.Scripts.GameWorld.Instance;
            chart.Tick(XZ(ac.GlobalPosition), MapKm * 1000f, world.FloatingOriginOffset,
                world.FloatingOriginSeaLevel, now);
        }
        catch (MissingReferenceException) { ClearMap(); }
        catch (Exception e)
        {
            terrainFailed = true;
            Show("Map terrain unavailable: " + e.GetType().Name);
        }
    }

    void ReadAirports()
    {
        airports.Clear();

        var manager = FlightSceneScript.Instance.StartLocationManager;
        var locations = manager?.Locations;
        if (locations == null) return;
        foreach (var site in locations)
        {
            if (site == null) continue;
            string name = site.DisplayName ?? "";
            if (site.IsDynamicLocation)
            {
                if (string.IsNullOrEmpty(site.DynamicLocationId) || site.LocationType == StartLocationType.Custom ||
                    site.LocationType == StartLocationType.Temp || site.StartOnGround == false ||
                    name.IndexOf("Approach", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var platform = manager.GetDynamicLocation(site.DynamicLocationId);
                if (!platform)
                {
                    nextMapStarts = Mathf.Min(nextMapStarts, Time.realtimeSinceStartup + 2f);
                    continue;
                }
                if (!site.IsRunwayTakeoff && !platform.GetComponentInParent<AircraftCarrierScript>() &&
                    name.IndexOf("Catapult", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var deck = new Airport { Deck = site, Name = string.IsNullOrWhiteSpace(name) ? "DECK" : name.ToUpperInvariant() };
                airports.Add(deck);
                continue;
            }
            // SP2 0.7.10 omits isRunwayTakeoff on the default map, including Cochran.
            if (!site.IsRunwayTakeoff)
            {
                if (site.LocationType == StartLocationType.Custom ||
                    site.LocationType == StartLocationType.Temp ||
                    name.IndexOf("Helipad", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Approach", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if ((site.Id ?? "").IndexOf("Airport", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("Airfield", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("Runway", StringComparison.OrdinalIgnoreCase) < 0) continue;
            }
            name = string.IsNullOrWhiteSpace(name) ? "RWY" : name.Replace(" Airport", "").Replace(" Airfield", "").Replace(" Station", "");
            airports.Add(new Airport { Position = XZ(site.Position), Heading = site.Rotation.y, Name = name.ToUpperInvariant() });
        }
    }

    void TrackAirports()
    {
        var manager = FlightSceneScript.Instance.StartLocationManager;
        for (int i = 0; i < airports.Count; i++)
        {
            var site = airports[i];
            if (site.Deck == null) continue;
            string id = site.Deck.DynamicLocationId;
            var platform = string.IsNullOrEmpty(id) ? null : manager?.GetDynamicLocation(id);
            site.FollowDeck(platform && !manager.IsDynamicLocationUnavailable(id) ? platform.transform : null);
            airports[i] = site;
        }
    }

    void LayoutMap(Vector2 player)
    {
        float angle = (cfg.MapHeadingUp ? heading : 0f) * Mathf.Deg2Rad;
        float h = Mathf.Min(110f * S * cfg.MapSize, Mathf.Min(H * 0.18f, W * 0.2f));
        float padding = Mathf.Min(W, H) * 0.055f;
        float extra = BarHeight(h) + 4f * h / 110f;
        float margin = Mathf.Max(h, Mathf.Min(W * 0.4f, 93f));
        float x = Mathf.Clamp(W * 0.5f - H * cfg.ColSpread - 52f * S, padding + margin, W - padding - margin);
        float y = ColumnY + 168f * S + h;
        if (y + h + extra > H - padding) y = ColumnY - 48f * S - h - extra;
        y = Mathf.Clamp(y, padding + h, H - padding - h - extra);
        map = new MapView {
            Center = G(x, y), Player = player, Half = h, Scale = h / 110f, Radius = MapKm * 1000f,
            East = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)),
            North = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle))
        };
    }

    void BuildMap(Color color)
    {
        LayoutMap(XZ(ac.GlobalPosition));
        mapVisible = true;
        DrawMapFrame(color);
        if (!GameUi.HiddenByButton) DrawRangeBar(color);
        if (cfg.MapAirports) DrawAirports();
        if (cfg.MapTraffic) DrawMapTraffic();
        if (cfg.MapWxr) DrawMapWeatherVectors();
        DrawOwnship();
    }

    void DrawMapBackground()
    {
        if (mapMaterial == null)
            mapMaterial = new Material(Canvas.GetDefaultCanvasMaterial()) { hideFlags = HideFlags.HideAndDontSave };
        bool ready = !terrainFailed && chart != null && chart.Covers(map.Player, map.Radius);
        mapMaterial.mainTexture = ready ? chart.Texture : Texture2D.whiteTexture;
        if (!mapMaterial.SetPass(0)) return;
        GL.PushMatrix();
        GL.LoadPixelMatrix(0f, W, 0f, H);
        float mapGlitch = ExternalGlitchLevel;
        if (mapGlitch > 0.01f)
        {
            DrawGlitchedMapTerrain(ready, mapGlitch);
        }
        else
        {
            GL.Begin(GL.QUADS);
            GL.Color(ready ? Color.white : (Color)TerrainChart.Ocean);
            ChartCorner(new Vector2(-1, -1), ready);
            ChartCorner(new Vector2(-1, 1), ready);
            ChartCorner(new Vector2(1, 1), ready);
            ChartCorner(new Vector2(1, -1), ready);
            GL.End();
        }
        if (cfg.MapWxr) DrawMapWeatherBackground();
        if (mapGlitch > 0.01f) DrawMapDigitalGlitchOverlay(mapGlitch);
        Rect bar = RangeBar();
        mapMaterial.mainTexture = Texture2D.whiteTexture;
        if (!GameUi.HiddenByButton && mapMaterial.SetPass(0))
        {
            GL.Begin(GL.QUADS);
            GL.Color((Color)TerrainChart.Ocean);
            GL.Vertex3(bar.xMin, H - bar.yMax, 0);
            GL.Vertex3(bar.xMin, H - bar.yMin, 0);
            GL.Vertex3(bar.xMax, H - bar.yMin, 0);
            GL.Vertex3(bar.xMax, H - bar.yMax, 0);
            GL.End();
        }
        GL.PopMatrix();
    }

    void ChartCorner(Vector2 corner, bool ready)
    {
        Vector2 uv = ready ? map.Uv(corner, chart.Center, chart.Span) : Vector2.zero;
        Vector2 p = map.Center + corner * map.Half;
        GL.TexCoord2(uv.x, uv.y);
        GL.Vertex3(p.x, p.y, 0f);
    }

    void DrawMapFrame(Color color)
    {
        Vector2 center = map.Center;
        float h = map.Half, s = map.Scale, w = Mathf.Max(1f, s);
        Color faint = color;
        faint.a *= 0.38f;
        Box(center.x - h, H - center.y - h, center.x + h, H - center.y + h, w, faint);
        Circle(center, h * 0.5f, w, faint, false, true, true);
        for (int i = 0; i < 4; i++)
        {
            Vector2 up = smallCircle[i * 4], right = new Vector2(up.y, -up.x);
            Vector2 edge = center + up * h;
            Line(edge - right * h, edge - right * (h - 15f * s), 2f * s, color, false);
            Line(edge + right * h, edge + right * (h - 15f * s), 2f * s, color, false);
            for (int tick = -3; tick <= 3; tick++)
            {
                Vector2 p = edge + right * (tick * h * 0.25f);
                Line(p, p - up * ((tick == 0 ? 8f : 4f) * s), w, faint, false);
            }
        }
        int size = Mathf.Max(9, Mathf.RoundToInt(13f * s));
        Label(center + new Vector2(-h + 9f * s, -h + 13f * s), MapKm.ToString("0.#", IC) + " km",
            size, TextAnchor.MiddleLeft, color, false);
        Vector2 north = map.North;
        Vector2 arrow = center + north * (h - 8f * s);
        Line(arrow - north * (7f * s), arrow, 2f * s, Color.white, false);
        Label(arrow - north * (16f * s), "N", size, TextAnchor.MiddleCenter, Color.white, false);
    }

    static float BarHeight(float half) => Mathf.Max(21f, half * 0.22f);

    Rect RangeBar()
    {
        float half = Mathf.Max(map.Half, Mathf.Min(W * 0.4f, 93f));
        return new Rect(map.Center.x - half, H - map.Center.y + map.Half + 4f * map.Scale,
            half * 2f, BarHeight(map.Half));
    }

    Rect RangeCell(int i)
    {
        Rect bar = RangeBar();
        float unit = bar.width / 8f;
        return new Rect(bar.x + i * unit, bar.y, unit, bar.height);
    }

    bool MapButtonsActive() => !GameUi.HiddenByButton && !worldOpen && cfg.Minimap && HudVisible() && !win.Open &&
        !GameUi.DialogOpen && !GameMenuOpen();

    void MapInput()
    {
        if (GUI.Button(RangeCell(MapRanges.Length), GUIContent.none, GUIStyle.none))
        {
            OpenPlanner();
            return;
        }
        for (int i = 0; i < MapRanges.Length; i++)
        {
            if (GUI.Button(RangeCell(i), GUIContent.none, GUIStyle.none) && cfg.MapRange != MapRanges[i])
            {
                cfg.MapRange = MapRanges[i];
                MarkDirty();
            }
        }
    }

    void DrawRangeBar(Color ink)
    {
        float w = Mathf.Max(1f, map.Scale);
        Color faint = ink;
        faint.a *= 0.46f;
        Rect bar = RangeBar();
        Box(bar.xMin, bar.yMin, bar.xMax, bar.yMax, w, faint);
        for (int i = 0; i <= MapRanges.Length; i++)
        {
            Rect cell = RangeCell(i);
            bool world = i == MapRanges.Length;
            bool selected = !world && cfg.MapRange == MapRanges[i];
            if (i > 0) Line(G(cell.x, cell.yMin), G(cell.x, cell.yMax), w, faint, false);
            if (selected) Box(cell.xMin, cell.yMin, cell.xMax, cell.yMax, 1.65f * w, ink);
            Label(G(cell.center.x, cell.center.y), world ? "W" : i == 0 ? "A" : RangeNames[i], Mathf.RoundToInt(cell.height * 0.55f),
                TextAnchor.MiddleCenter, world ? RouteInk : selected ? Color.white : ink, false, cell.width - 4f * w);
        }
    }

    void DrawOwnship()
    {
        Vector2 up = map.Direction(heading), right = new Vector2(up.y, -up.x), p = map.Center;
        float s = map.Scale;
        Vector2 tip = p + up * (10f * s), tail = p - up * (3f * s);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Vector2 wing = p + (right * (6f * sign) - up * 7f) * s;
            Line(tip, wing, 2.3f * s, Color.white, false);
            Line(wing, tail, 2.3f * s, Color.white, false);
        }
    }

    readonly List<Rect> runwayLabels = new List<Rect>();
    void DrawAirports()
    {
        float s = map.Scale;
        Color ink = new Color(0.48f, 0.92f, 1f);
        runwayLabels.Clear();
        foreach (var site in airports)
        {
            if (site.Hidden) continue;
            Vector2 p = map.Offset(site.Position - map.Player);
            if (!map.Contains(p, 9f * s)) continue;
            Vector2 along = map.Direction(site.Heading), side = new Vector2(along.y, -along.x);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector2 end = p + side * (2f * s * sign);
                Line(end - along * (6f * s), end + along * (6f * s), 1.4f * s, ink, false);
            }
            float dy = (p.y < map.Center.y ? -15f : 15f) * s;
            if (Mathf.Abs(p.y + dy - map.Center.y) > map.Half - 26f * s) dy = -dy;
            float limit = map.Half - 42f * s;
            Vector2 text = new Vector2(Mathf.Clamp(p.x, map.Center.x - limit, map.Center.x + limit), p.y + dy);
            var box = new Rect(text.x - 37 * s, text.y - 7 * s, 74 * s, 14 * s);
            bool overlap = false;
            foreach (var other in runwayLabels) if (box.Overlaps(other)) { overlap = true; break; }
            if (overlap) continue;
            runwayLabels.Add(box);
            Label(text, site.Name, Mathf.Max(8, Mathf.RoundToInt(11f * s)), TextAnchor.MiddleCenter, ink, false, 74f * s);
        }
    }
    void DrawMapTraffic()
    {
        try
        {
            var system = ac.TargetingSystem;
            if (system == null || system.Targets == null) return;
            var current = system.CurrentTrackedTarget;
            foreach (var tracked in system.Targets)
            {
                if (tracked == current) continue;
                var item = VisibleTarget(tracked);
                if (item != null) MapSymbol(item, false);
            }
            var selected = VisibleTarget(current);
            if (selected != null) MapSymbol(selected, true);
        }
        catch (MissingReferenceException) { }
        catch (InvalidOperationException) { }
        catch (NullReferenceException) { }
    }

    void MapSymbol(ITarget item, bool selected)
    {
        Vector3 delta = item.Position - cockpitT.position;
        float range = item.MaxVisibleRange;
        if (range > 0f && delta.sqrMagnitude > range * range) return;
        Vector2 p = map.Offset(XZ(delta));
        float s = map.Scale, r = (selected ? 5f : 3.5f) * s;
        Color c = selected ? new Color(1f, 0.78f, 0.22f) : cfg.Color;
        if (!map.Contains(p, 8f * s))
        {
            if (!selected) return;
            Vector2 d = (p - map.Center).normalized;
            Vector2 tip = map.Center + d * ((map.Half - 4f * s) / Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)));
            Vector2 side = new Vector2(d.y, -d.x) * r;
            Line(tip, tip - d * (8f * s) + side, 2f * s, c, false);
            Line(tip, tip - d * (8f * s) - side, 2f * s, c, false);
            return;
        }
        if (item.TargetType == TargetType.Air)
        {
            Vector2 up = map.Rotate(XZ(item.Velocity)).normalized;
            if (up.sqrMagnitude < 0.5f) up = Vector2.up;
            Vector2 side = new Vector2(up.y, -up.x) * r;
            Line(p + up * r, p - up * r + side, 1.7f * s, c, false);
            Line(p + up * r, p - up * r - side, 1.7f * s, c, false);
        }
        else if (item.TargetType == TargetType.Ground)
            Box(p.x - r, H - p.y - r, p.x + r, H - p.y + r, 1.4f * s, c);
        else Dot(p, 4f * s, c, false);
        if (selected) Circle(p, 8f * s, 1.3f * s, c, false, false);
    }
}
