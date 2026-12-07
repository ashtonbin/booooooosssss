#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Redline.Editor
{
    public sealed class CarTextureImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            bool emblem = assetPath == "Assets/Redline/Resources/HellcatEmblem.png";
            if (assetPath != "Assets/Redline/Resources/ChargerBlackPink.png" && !emblem) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.isReadable = true;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = true;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = emblem ? 1024 : 4096;
        }
    }
}
#endif
