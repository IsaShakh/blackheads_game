using System.Linq;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Tests
{
    public sealed class ToolZoneTests
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";

        [Test]
        public void StagePreservesOwners()
        {
            var head = new GameObject("Face02 rest");
            try
            {
                var surface = head.AddComponent<MeshCollider>();
                surface.sharedMesh = AssetDatabase.LoadAssetAtPath<GameObject>(Root+"Face02.fbx")
                    .transform.Find("Face02").GetComponent<MeshFilter>().sharedMesh;
                var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
                var live = profile.CreateSession(surface,new GestureRouter());
                Assert.That(live.Zones.Select(z => z.Id),
                    Is.EqualTo(new[]{"nose","left-cheek","right-cheek","forehead"}));
                Assert.Zero(live.Loop.InitialCount);
                Assert.IsNotEmpty(live.Zones[3].ControlPoints);
            }
            finally { Object.DestroyImmediate(head); }
        }
    }
}
