using System;
using Blackheads.Face;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Keep the Input assembly independent of Face. The same prefab also runs on
    // standalone K7 surfaces without a LoopView.
    [DisallowMultipleComponent]
    public sealed class ToolsScene : MonoBehaviour, ISessionScene
    {
        public Action RestartFor(MeshCollider surface, CharacterSession current)
        {
            var view = surface.GetComponentInParent<LoopView>();
            if (!view || view.Character != current) return null;
            return view.RestartSession;
        }
    }
}
