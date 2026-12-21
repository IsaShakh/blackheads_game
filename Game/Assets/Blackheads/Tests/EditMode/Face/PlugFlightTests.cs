using System.Globalization;
using System.IO;
using Blackheads.Face;
using NUnit.Framework;
using UnityEngine;

namespace Blackheads.Tests
{
    public class PlugFlightTests
    {
        [Test]
        public void LandingDataMatchesTheAcceptedNose()
        {
            var path = Path.Combine(Application.dataPath,"Blackheads/Face/Bindings.json");
            StringAssert.Contains(PlugFlight.MeshHash,File.ReadAllText(path));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ReferenceSupportAndImpactPivot(int id)
        {
            var row = File.ReadAllLines(Path.Combine(Application.dataPath,
                "../../experiments/nose/tissue/plug/supports.csv"))[id].Split(',');
            float Metres(int i) => float.Parse(row[i],CultureInfo.InvariantCulture);
            var expected = new Vector3(Metres(2),Metres(3),Metres(4));
            var flight = PlugFlight.For(id);
            Assert.That((flight.Support-expected).magnitude,Is.LessThan(1e-8f));
            var start = flight.Root+Vector3.back*.0005f;
            Pose Sample(float t) => flight.Evaluate(t,start,Vector3.back);
            var hit = Sample(PlugFlight.Touch);
            var arm = Quaternion.Inverse(flight.Rest)*(expected-flight.Root);
            Assert.That(Quaternion.Angle(hit.rotation,flight.Rest),Is.EqualTo(4).Within(.002));
            float previous = float.MaxValue;
            for (int k = 0; k <= 32; k++)
            {
                var pose = Sample(Mathf.Lerp(PlugFlight.Touch,PlugFlight.Stop,k/32f));
                Assert.That((pose.position+pose.rotation*arm-expected).magnitude,Is.LessThan(.0000001f));
                float remaining = Vector3.Distance(pose.position,flight.Root);
                Assert.That(remaining,Is.LessThanOrEqualTo(previous+1e-8f));
                previous = remaining;
            }
            Assert.That(Sample(2).position,Is.EqualTo(flight.Root));
        }
    }
}
