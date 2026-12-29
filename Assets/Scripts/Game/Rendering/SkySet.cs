using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Radian
{
    /// <summary>The HDRI skies from ground to thin air, each with its diffuse light baked to spherical harmonics.</summary>
    public sealed class SkySet : ScriptableObject
    {
        [Serializable]
        public sealed class Sky
        {
            public Texture2D Texture;
            /// <summary>Tower height, in metres, at which this sky is fully in.</summary>
            public float Height;
            /// <summary>Exposure and grade applied to the HDRI.</summary>
            public Vector3 Tint;
            /// <summary>Turns to rotate the image so its sun sits where the scene wants it.</summary>
            public float Rotation;
            /// <summary>Direction to the sun or moon after rotation, and the light it throws on the scene.</summary>
            public Vector3 SunDirection;
            public Color SunColor;
            public float SunIntensity;
            /// <summary>27 coefficients, untinted.</summary>
            public float[] Harmonics;

            public void AddTo(ref SphericalHarmonicsL2 sum, float weight)
            {
                for (int c = 0; c < 3; c++)
                    for (int i = 0; i < 9; i++) sum[c, i] += Harmonics[c * 9 + i] * Tint[c] * weight;
            }
        }

        public Sky[] Skies;
    }
}
