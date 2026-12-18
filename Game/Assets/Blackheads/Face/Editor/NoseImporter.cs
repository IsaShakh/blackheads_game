using UnityEditor;
using UnityEngine;

namespace Blackheads.Face.Editor
{
    // Only the A0.5 handoff. Leave the project defaults and other assets alone.
    sealed class NoseImporter : AssetPostprocessor
    {
        const string Folder = "Assets/Blackheads/Face/";

        void OnPreprocessModel()
        {
            if (assetPath != Folder + "Nose.fbx") return;
            var model = (ModelImporter)assetImporter;
            model.globalScale = 1;
            model.useFileScale = true;
            model.bakeAxisConversion = false;
            model.animationType = ModelImporterAnimationType.None;
            model.importAnimation = false;
            model.importBlendShapes = false;
            model.materialImportMode = ModelImporterMaterialImportMode.None;
            model.importNormals = ModelImporterNormals.Import;
            model.importTangents = ModelImporterTangents.CalculateMikk;
            model.meshCompression = ModelImporterMeshCompression.Off;
            model.optimizeMeshPolygons = false;
            model.optimizeMeshVertices = false;
            model.weldVertices = false;
        }

        void OnPreprocessTexture()
        {
            const string maps = Folder + "Maps/";
            switch (assetPath)
            {
                case maps + "Albedo.png":
                case maps + "Normal.png":
                case maps + "Surface.png":
                case maps + "Zones.png":
                case maps + "MicroHeight.png":
                    break;
                default:
                    return;
            }
            var texture = (TextureImporter)assetImporter;
            var normal = assetPath == maps + "Normal.png";
            var micro = assetPath == maps + "MicroHeight.png";
            texture.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            texture.textureShape = TextureImporterShape.Texture2D;
            texture.convertToNormalmap = false;
            texture.flipGreenChannel = false;
            texture.sRGBTexture = assetPath == maps + "Albedo.png";
            texture.maxTextureSize = micro ? 512 : 2048;
            texture.wrapMode = micro ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            texture.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
