using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    public sealed class SkinParts : System.IDisposable
    {
        internal (PartState State,MeshRenderer Renderer)[] Bodies => System.Array.Empty<(PartState,MeshRenderer)>();
        internal SkinParts(LoopView loop,NoseLayout.Target target,Shape shape,int id) {}
        public void Restore(in Snapshot current) {}
        public void Dispose() {}
    }
}
