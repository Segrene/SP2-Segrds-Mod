using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class StormBundle
{
    const int Size = 64;

    // The asset is baked once per project. Integer periods divide the volume
    // resolution, and wrapping each lattice coordinate keeps all faces seamless.
    static float Lattice(int x, int y, int z, int period)
    {
        int mask = period - 1;
        uint h = unchecked((uint)((x & mask) * 73856093 ^ (y & mask) * 19349663 ^ (z & mask) * 83492791 ^ period * 15731));
        h = unchecked((h ^ (h >> 16)) * 0x7feb352du);
        h = unchecked((h ^ (h >> 15)) * 0x846ca68bu);
        return ((h ^ (h >> 16)) & 65535) / 65535f;
    }

    static float Smooth(float x) { return x * x * (3f - 2f * x); }

    static float Noise(Vector3 p, int n)
    {
        p *= n;
        int x = (int)p.x, y = (int)p.y, z = (int)p.z;
        float u = Smooth(p.x - x), v = Smooth(p.y - y), w = Smooth(p.z - z);
        float lo = Mathf.Lerp(
            Mathf.Lerp(Lattice(x,y,z,n), Lattice(x+1,y,z,n), u),
            Mathf.Lerp(Lattice(x,y+1,z,n), Lattice(x+1,y+1,z,n), u), v);
        float hi = Mathf.Lerp(
            Mathf.Lerp(Lattice(x,y,z+1,n), Lattice(x+1,y,z+1,n), u),
            Mathf.Lerp(Lattice(x,y+1,z+1,n), Lattice(x+1,y+1,z+1,n), u), v);
        return Mathf.Lerp(lo, hi, w);
    }

    static Texture3D BakeNoise()
    {
        byte[] pixels = new byte[Size * Size * Size];
        int i = 0;
        for (int z = 0; z < Size; z++)
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    var p = new Vector3(x, y, z) / Size;
                    float value = 0.55f * Noise(p, 4) + 0.26f * Noise(p, 8) + 0.13f * Noise(p, 16) + 0.06f * Noise(p, 32);
                    pixels[i++] = (byte)(Mathf.Clamp01((value - 0.5f) * 1.7f + 0.5f) * 255);
                }
        var tex = new Texture3D(Size, Size, Size, TextureFormat.R8, false);
        tex.name = "WW_Density";
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;
        tex.SetPixelData(pixels, 0);
        tex.Apply(false, false);
        return tex;
    }

    public static void Build()
    {
        const string shaderPath = "Assets/Storm.shader";
        const string densityPath = "Assets/Density.asset";
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
        if (!shader || ShaderUtil.ShaderHasError(shader)) throw new Exception("Invalid weather shader");
        if (!AssetDatabase.LoadAssetAtPath<Texture3D>(densityPath))
            AssetDatabase.CreateAsset(BakeNoise(), densityPath);
        AssetDatabase.SaveAssets();
        Directory.CreateDirectory("Output");
        var build = new AssetBundleBuild {
            assetBundleName = "storm.bundle",
            assetNames = new[] { shaderPath, densityPath }
        };
        var result = BuildPipeline.BuildAssetBundles("Output", new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64);
        if (!result || ShaderUtil.ShaderHasError(shader)) throw new Exception("Failed to build weather bundle");
        Debug.Log("SP2 weather bundle built");
    }
}
