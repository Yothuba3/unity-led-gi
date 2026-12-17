using System;
using UnityEngine;

namespace Suiro
{
    /// <summary>
    /// One LED surface. Mesh UV0 indexes the media canvas; UV1 contains panel metres.
    /// The inspector material holds authored playback settings. There is no automatic
    /// capture, RT allocation, lighting or feedback into another rendering system.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer), typeof(MeshFilter))]
    public sealed class SuiroDisplay : MonoBehaviour
    {
        public string exhibit;
        public string media;

        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int Mode = Shader.PropertyToID("_Mode");
        static readonly int Scroll = Shader.PropertyToID("_Scroll");

        MeshRenderer screen;
        MeshFilter filter;
        Material original;
        Material instance;

        public Renderer Renderer => screen ? screen : (screen = GetComponent<MeshRenderer>());
        public Mesh Mesh => (filter ? filter : (filter = GetComponent<MeshFilter>())).sharedMesh;
        public Material Material => Renderer.sharedMaterial;

        /// <summary>Source of the current material, before UV animation and emission scaling.</summary>
        public Texture Texture => Material ? Material.GetTexture(BaseMap) : null;

        /// <summary>
        /// Supply a 2D texture or RenderTexture in Play Mode. By default the feed is
        /// already animated, so disable the artwork motion and keep the gain and tint.
        /// The input texture remains owned by the caller. Pass null to restore the artwork.
        /// </summary>
        public void SetFeed(Texture source, bool keepMotion = false)
        {
            if (!source)
            {
                ClearFeed();
                return;
            }
            if (!Application.isPlaying)
                throw new InvalidOperationException("SetFeed is for Play Mode. Edit the material for a persistent change.");
            if (source.dimension != UnityEngine.Rendering.TextureDimension.Tex2D)
                throw new ArgumentException("Expected a two-dimensional texture.", nameof(source));

            if (!instance || Renderer.sharedMaterial != instance)
            {
                ClearFeed();
                original = Material;
                if (!original || !original.HasProperty(BaseMap))
                    throw new InvalidOperationException("A Suiro/LED material must be assigned first.");
                instance = new Material(original) { hideFlags = HideFlags.DontSave };
                Renderer.sharedMaterial = instance;
            }
            instance.SetTexture(BaseMap, source);
            instance.SetFloat(Mode, keepMotion ? original.GetFloat(Mode) : 0f);
            instance.SetVector(Scroll, keepMotion ? original.GetVector(Scroll) : Vector4.zero);
        }

        /// <summary>Restore the shared material without releasing the caller's texture.</summary>
        public void ClearFeed()
        {
            if (!instance) return;
            if (screen && screen.sharedMaterial == instance) screen.sharedMaterial = original;
            if (Application.isPlaying) Destroy(instance);
            else DestroyImmediate(instance);
            instance = null;
            original = null;
        }

        /// <summary>
        /// Explicit GPU copy of the animated, tinted and gain-scaled canvas at the
        /// shader's current _Time. Use a linear floating-point destination, e.g.
        /// ARGBHalf. This is UV0 space, before the physical dots, joints and mesh cutouts.
        /// No readback. Call from a rendering context where the frame time is current.
        /// </summary>
        public void BlitFrame(RenderTexture destination)
        {
            if (!destination) throw new ArgumentNullException(nameof(destination));
            if (destination == Texture)
                throw new ArgumentException("Source and destination cannot be the same texture.", nameof(destination));
            var material = Material;
            int pass = material ? material.FindPass("MediaCanvas") : -1;
            if (pass < 0) throw new InvalidOperationException("Missing Suiro/LED MediaCanvas pass.");

            var previous = RenderTexture.active;
            try
            {
                // The pass reads _BaseMap directly. It has no dependency on _MainTex.
                Graphics.Blit(null, destination, material, pass);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        void OnDestroy() => ClearFeed();
    }
}
