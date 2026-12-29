using UnityEditor;
using UnityEngine;

namespace Radian.EditorTools
{
    /// <summary>Import settings for the generated models and textures, applied automatically on import.</summary>
    public sealed class AssetRules : AssetPostprocessor
    {
        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith("Assets/Resources/Models/")) return;
            var m = (ModelImporter)assetImporter;
            m.isReadable = true;                     // meshes are combined and widened at runtime
            m.importAnimation = m.importCameras = m.importLights = m.importBlendShapes = false;
            m.animationType = ModelImporterAnimationType.None;
            m.importTangents = ModelImporterTangents.None;
            m.meshCompression = ModelImporterMeshCompression.Off;
            m.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription; // keeps the slot names
        }

        void OnPreprocessTexture()
        {
            var t = (TextureImporter)assetImporter;
            if (assetPath.StartsWith("Assets/Resources/Skies/"))
            {
                // Lat-long HDR, sampled directly; compresses to BC6H.
                t.sRGBTexture = false;
                t.mipmapEnabled = true;
                t.maxTextureSize = 4096;
                t.wrapModeU = TextureWrapMode.Repeat;
                t.wrapModeV = TextureWrapMode.Clamp;
                t.filterMode = FilterMode.Trilinear;
                t.textureCompression = TextureImporterCompression.CompressedHQ;
                return;
            }
            if (assetPath.StartsWith("Assets/Resources/Effects/"))
            {
                // Direction, light and density, not colour. The alpha channel is data too, so leave the edges alone.
                t.sRGBTexture = false;
                t.alphaIsTransparency = false;
                t.wrapMode = TextureWrapMode.Clamp;
                t.maxTextureSize = 1024;
                t.textureCompression = TextureImporterCompression.CompressedHQ;
                return;
            }
            if (!assetPath.StartsWith("Assets/Resources/Surfaces/")) return;
            t.wrapMode = TextureWrapMode.Repeat;
            t.anisoLevel = 8;
            t.maxTextureSize = 1024;
            if (assetPath.EndsWith("_Normal.png")) t.textureType = TextureImporterType.NormalMap;
            else t.sRGBTexture = !assetPath.EndsWith("_Mask.png");
        }
    }
}
