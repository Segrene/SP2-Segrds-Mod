using System;
using System.Collections.Generic;
using UnityEngine;

// All positions and sizes are in screen heights. A single mesh draws only the
// wet pixels and the glass pass samples a private, unmodified copy of the world.
internal sealed class CanopyDrops : IDisposable
{
    const int Capacity = 480;
    struct Bead
    {
        public Vector2 Position, Velocity;
        public float Radius, Age, Life, Mobility;
    }
    readonly Bead[] beads = new Bead[Capacity];
    readonly List<Vector3> vertices = new List<Vector3>(Capacity * 4);
    readonly List<Vector4> shape = new List<Vector4>(Capacity * 4);
    readonly List<Vector4> axes = new List<Vector4>(Capacity * 4);
    readonly List<int> indices = new List<int>(Capacity * 6);
    readonly System.Random random = new System.Random(78237);
    float spawn;
    int count;
    Mesh mesh;

    public bool Visible => count > 0;
    public Mesh Geometry { get { return mesh; } }
    public void Clear() { count = 0; spawn = 0f; }

    public void Dispose()
    {
        if (mesh != null) UnityEngine.Object.Destroy(mesh);
        mesh = null;
        Clear();
    }

    float Next() { return (float)random.NextDouble(); }

    public void Step(float dt, float rain, float alpha, float aspect, Vector3 air, Vector3 gravity)
    {
        if (mesh == null)
        {
            mesh = new Mesh { name = "WW_Glass", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
        }
        if (dt <= 0f) return;
        dt = Mathf.Min(dt, 0.10f);
        float speed = Mathf.Clamp01(air.magnitude / 230f);
        float wet = Mathf.Clamp(rain, 0f, 2f);
        spawn += dt * (100f + 230f * speed) * aspect * wet;
        while (spawn >= 1f && count < Capacity)
        {
            spawn--;
            float s = Next();
            var p = new Vector2((Next() - 0.5f) * aspect, Next() - 0.5f);
            if (p.sqrMagnitude < 0.0324f && Next() < 0.65f) continue;
            beads[count++] = new Bead
            {
                Position = p, Radius = 0.00125f + s * s * 0.0082f,
                Life = Mathf.Lerp(1.4f, 0.48f, speed) * (0.64f + Next()),
                // Surface tension pins fine spray until the slipstream is strong.
                Mobility = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.32f - speed * 0.2f, 1f, s))
            };
        }
        spawn = Mathf.Min(spawn, 1f);
        vertices.Clear();
        shape.Clear();
        axes.Clear();
        indices.Clear();
        Vector2 slide = new Vector2(gravity.x, gravity.y) * 0.024f - new Vector2(air.x,air.y) * 0.0024f;
        for (int i = count - 1; i >= 0; i--)
        {
            Bead b = beads[i];
            b.Age += dt;
            Vector2 flow = slide + (b.Position + Vector2.up * 0.08f) * (speed * 3.6f);
            b.Velocity = Vector2.Lerp(b.Velocity, flow * b.Mobility, 1f - Mathf.Exp(-dt * 8f));
            b.Position += dt * b.Velocity;
            if (b.Age >= b.Life || Mathf.Abs(b.Position.x) > aspect * 0.5f + 0.07f || Mathf.Abs(b.Position.y) > 0.57f)
            {
                beads[i] = beads[--count];
                continue;
            }
            beads[i] = b;
            float opacity = Mathf.Clamp01(b.Age * 19f) * Mathf.Clamp01((b.Life - b.Age) * 6f) * Mathf.Clamp01(wet * 4f);
            float velocity = b.Velocity.magnitude;
            Vector2 axis = velocity < 0.0001f ? Vector2.down : b.Velocity / velocity;
            Vector2 side = new Vector2(axis.y, -axis.x);
            float tail = 1.3f + Mathf.Min(18f, velocity * 0.063f / b.Radius);
            Vector4 data = new Vector4(axis.x, axis.y, 1f / tail, opacity * 0.90f * alpha);
            int start = vertices.Count;
            for (int j = 0; j < 4; j++)
            {
                float x = (j & 1) == 0 ? -1.16f : 1.16f;
                float y = j < 2 ? -tail - 0.3f : 1.4f;
                Vector2 p = b.Position + (x * side + y * axis) * b.Radius;
                vertices.Add(new Vector3(2f * p.x / aspect, 2f * p.y, b.Radius));
                shape.Add(new Vector4(x, y, side.x, side.y));
                axes.Add(data);
            }
            indices.Add(start); indices.Add(start + 1); indices.Add(start + 2);
            indices.Add(start + 2); indices.Add(start + 1); indices.Add(start + 3);
        }
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, shape);
        mesh.SetUVs(1, axes);
        mesh.SetTriangles(indices, 0, false);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 4f);
    }
}
