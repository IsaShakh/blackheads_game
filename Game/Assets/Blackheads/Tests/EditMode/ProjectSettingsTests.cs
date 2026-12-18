using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Blackheads.Tests
{
    public class ProjectSettingsTests
    {
        [Test]
        public void MobileOrientationIsPortrait()
        {
            Assert.That(PlayerSettings.defaultInterfaceOrientation, Is.EqualTo(UIOrientation.Portrait));
        }

        [Test]
        public void MobileRenderersUseUniversalForward()
        {
            var pipeline = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            Assert.That(pipeline, Is.Not.Null);
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.EqualTo(pipeline));

            Assert.That(pipeline.rendererDataList.Length, Is.Positive);
            foreach (var data in pipeline.rendererDataList)
            {
                var renderer = data as UniversalRendererData;
                Assert.That(renderer, Is.Not.Null);
                Assert.That(renderer.renderingMode, Is.EqualTo(RenderingMode.Forward));
            }
        }
    }
}
