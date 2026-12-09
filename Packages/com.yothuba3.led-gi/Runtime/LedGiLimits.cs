using UnityEngine;

/// <summary>Value limits shared by the LED GI components. Used to keep serialized values valid, whichever way they were set.</summary>
public static class LedGiLimits
{
    public const int MaxResolution = 512;
    public const int MaxTiles = 256;
    public const float MinSize = 0.01f;

    /// <summary>Volume resolution: 1 to MaxResolution voxels along each axis.</summary>
    public static Vector3Int Resolution(Vector3Int value)
    {
        return new Vector3Int(Mathf.Clamp(value.x, 1, MaxResolution), Mathf.Clamp(value.y, 1, MaxResolution), Mathf.Clamp(value.z, 1, MaxResolution));
    }

    /// <summary>Volume size: at least MinSize meters along each axis.</summary>
    public static Vector3 Size(Vector3 value)
    {
        return new Vector3(Finite(Mathf.Max(value.x, MinSize), 1f), Finite(Mathf.Max(value.y, MinSize), 1f), Finite(Mathf.Max(value.z, MinSize), 1f));
    }

    public static Vector3Int Clamp(Vector3Int value, int min, int max)
    {
        return new Vector3Int(Mathf.Clamp(value.x, min, max), Mathf.Clamp(value.y, min, max), Mathf.Clamp(value.z, min, max));
    }

    public static Vector4 Saturate(Vector4 value)
    {
        return new Vector4(Mathf.Clamp01(value.x), Mathf.Clamp01(value.y), Mathf.Clamp01(value.z), Mathf.Clamp01(value.w));
    }

    /// <summary>Replaces NaN and infinity, which a text field or a script can produce, with a fallback.</summary>
    public static float Finite(float value, float fallback)
    {
        return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
    }

    public static Vector3 Finite(Vector3 value)
    {
        return new Vector3(Finite(value.x, 0f), Finite(value.y, 0f), Finite(value.z, 0f));
    }

    /// <summary>At least min, with NaN and infinity replaced by the fallback.</summary>
    public static float AtLeast(float value, float min, float fallback)
    {
        return Mathf.Max(Finite(value, fallback), min);
    }

    /// <summary>Returns the value when it is one of the allowed ones, otherwise the fallback.</summary>
    public static int OneOf(int value, int[] allowed, int fallback)
    {
        return System.Array.IndexOf(allowed, value) >= 0 ? value : fallback;
    }
}
