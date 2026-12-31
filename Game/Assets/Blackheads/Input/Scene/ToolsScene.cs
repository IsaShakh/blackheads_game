using System;
using Blackheads.Face;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Keep the Input assembly independent of Face. The same prefab also runs on
    // standalone K7 surfaces without a LoopView.
    [DisallowMultipleComponent]
    public sealed class ToolsScene : MonoBehaviour, ISessionScene, IFaceShapeSource
    {
        public Shape[] ReadShapes(TextAsset export, string meshVersion, Mesh mesh) =>
            new SkinCatalog(export,meshVersion,mesh).Shapes();

        public Action RestartFor(MeshCollider surface, CharacterSession current)
        {
            var view = surface.GetComponentInParent<LoopView>();
            if (!view || view.Character != current) return null;
            return view.RestartSession;
        }
    }
}
