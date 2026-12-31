#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Blackheads.Session;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed partial class EpisodeReplayTests
    {
        [TestCase("mixed"),TestCase("08-both"),TestCase("direct-blade"),TestCase("collect"),TestCase("background"),Timeout(600000)]
        public void ReplayPreparedLayout(string name)
        {
            const string root="Assets/Blackheads/Face/Variant02/";
            var profile=UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
            var shapes=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(root+"SkinShapes.json");
            var cloth=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Blackheads/Face/Tissue/Sheet.bytes");
            string[] expected=null;
            foreach(bool omit in new[]{false,true})
            foreach(int rate in new[]{30,60})
            {
                Begin("V1-"+name,rate,omit);
                Prepare(true);
                camera.orthographic=false;
                camera.farClipPlane=.4f;
                camera.transform.SetPositionAndRotation(Vector3.back*.116f,Quaternion.identity);
                camera.fieldOfView=60;
                var source=profile.CreateSession(surface,router);
                driver.Bind(input,source,surface,camera,source.Layout.Support);
                driver.SetCorrection(Vector2.zero,1);
                var examples=new ExampleLayouts(driver,profile,shapes,sheet:cloth);
                var result=examples.Open(name);
                Assert.IsTrue(result.Valid,result.Reason);
                live=driver.Character;
                placed=examples.Prepared.Sites.ToArray();
                Capture(name);
                if (name=="background")
                {
                    Assert.AreEqual(6,placed.Length);
                    Assert.IsTrue(placed.All(s=>!s.Active));
                    Hold(Tool.Loop,Px(0),0,1);
                    Assert.IsEmpty(Session.Transitions);
                }
                foreach (var route in examples.Prepared.Proofs)
                {
                    var site=placed.Single(s=>s.Id==route.Id);
                    Assert.IsTrue(live.SelectZone(site.Zone));
                    Assert.AreEqual(now,driver.Now,1e-9);
                    foreach(var step in route.Steps)
                    {
                        var view=step.Frame.View.inverse;
                        camera.transform.SetPositionAndRotation(view.GetColumn(3),
                            Quaternion.LookRotation(-view.GetColumn(2),view.GetColumn(1)));
                        camera.fieldOfView=2*Mathf.Atan(1/step.Frame.Projection.m11)*Mathf.Rad2Deg;
                        double start=now;
                        driver.Record("view",start);
                        Select(step.Tool);
                        foreach(var group in step.Samples.GroupBy(t=>t.At))
                        {
                            foreach(var t in group) Send(t.Phase,start+t.At,t.Px,t.Id);
                            To(start+group.Key);
                        }
                        To(start+step.Seconds+.35);
                    }
                }
                int total=placed.Count(s=>s.Active);
                var owner=name switch { "collect"=>Owner.Tissue,"direct-blade"=>Owner.Tray,_=>Owner.Landed };
                Assert.AreEqual((total,owner==Owner.Landed ? 0 : total,0),Totals,driver.LastRejection);
                Assert.IsTrue(State.Parts.All(p=>p.Owner==owner));
                Assert.AreEqual(total==0 ? 0 : 1,Session.Transitions.Count(t=>t.Event==EventKind.Completed));
                var timeline=Finish();
                expected ??= timeline;
                CollectionAssert.AreEqual(expected,timeline);
            }
        }
    }
}
#endif
